using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace SubscriptionOperator;

internal sealed class OperatorSessions(OperatorIdentityDb db, UserManager<OperatorUser> users, TimeProvider clock)
{
    internal const string Provider = "FirmaRandevu.OperatorAccess";
    private const string Ticket = "fr:operator:ticket";
    private const string Epoch = "fr:operator:epoch";

    internal static Guid? UserId(ClaimsPrincipal? principal, bool challenge = false) =>
        Guid.TryParse(principal?.FindFirstValue(challenge ? ClaimTypes.Name : ClaimTypes.NameIdentifier), out var id) ? id : null;

    private IQueryable<IdentityUserToken<Guid>> Tickets(Guid id) => db.Set<IdentityUserToken<Guid>>()
        .Where(row => row.UserId == id && row.LoginProvider == Provider && (row.Name.StartsWith("app:") || row.Name.StartsWith("mfa:")));

    internal async Task<bool> ValidAsync(ClaimsPrincipal principal, OperatorUser user, bool challenge, CancellationToken token)
    {
        var name = principal.FindFirstValue(Ticket);
        if (UserId(principal, challenge) != user.Id || name is null ||
            !name.StartsWith(challenge ? "mfa:" : "app:", StringComparison.Ordinal) ||
            principal.FindFirstValue(Epoch) != user.SecurityStamp || !user.EmailConfirmed ||
            !await users.IsInRoleAsync(user, "Operator") || await users.IsLockedOutAsync(user) ||
            (challenge ? !user.TwoFactorEnabled : user.TwoFactorEnabled != principal.HasClaim("amr", "mfa"))) return false;
        var expiry = await Tickets(user.Id).Where(row => row.Name == name).Select(row => row.Value).SingleOrDefaultAsync(token);
        return long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > clock.GetUtcNow().ToUnixTimeSeconds();
    }

    internal static Task IssueApplicationAsync(CookieSigningInContext context) =>
        context.HttpContext.RequestServices.GetRequiredService<OperatorSessions>().IssueAsync(context, false);
    internal static Task IssueChallengeAsync(CookieSigningInContext context) =>
        context.HttpContext.RequestServices.GetRequiredService<OperatorSessions>().IssueAsync(context, true);

    private async Task IssueAsync(CookieSigningInContext context, bool challenge)
    {
        var principal = context.Principal;
        if (db.Database.CurrentTransaction is null || UserId(principal, challenge) is not { } id ||
            principal?.Identity is not ClaimsIdentity identity)
            throw new InvalidOperationException("Operatör bileti kimlik işlemi dışında oluşturulamaz.");
        var user = await db.Users.FindAsync([id], context.HttpContext.RequestAborted) ??
            throw new InvalidOperationException("Operatör hesabı bulunamadı.");
        var now = clock.GetUtcNow();
        var rows = await Tickets(id).ToArrayAsync(context.HttpContext.RequestAborted);
        var expired = rows.Where(row => !long.TryParse(row.Value, out var seconds) || seconds <= now.ToUnixTimeSeconds()).ToArray();
        db.RemoveRange(expired);
        if (rows.Length - expired.Length >= 64) throw new InvalidOperationException("Operatör etkin bilet sınırı dolu.");
        var name = (challenge ? "mfa:" : "app:") + Guid.NewGuid().ToString("N");
        var expiry = now.Add(challenge ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(8));
        db.Add(new IdentityUserToken<Guid>
        {
            UserId = id,
            LoginProvider = Provider,
            Name = name,
            Value = expiry.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
        });
        foreach (var claim in identity.FindAll(Ticket).Concat(identity.FindAll(Epoch)).ToArray()) identity.RemoveClaim(claim);
        identity.AddClaim(new Claim(Ticket, name));
        identity.AddClaim(new Claim(Epoch, user.SecurityStamp ?? throw new InvalidOperationException("Operatör kimlik sürümü eksik.")));
        await db.SaveChangesAsync(context.HttpContext.RequestAborted);
    }

    internal Task ConsumeChallengeAsync(OperatorUser user, ClaimsPrincipal principal, CancellationToken token) =>
        Tickets(user.Id).Where(row => row.Name == principal.FindFirstValue(Ticket)).ExecuteDeleteAsync(token);

    internal async Task InvalidateAsync(OperatorUser user, CancellationToken token)
    {
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) throw new InvalidOperationException("Operatör erişimi iptal edilemedi.");
        await Tickets(user.Id).ExecuteDeleteAsync(token);
    }

    internal async Task<T> WithUserAsync<T>(Guid id, T denied, Func<OperatorUser, CancellationToken, Task<T>> action, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        await using var transaction = await db.Database.BeginTransactionAsync(deadline.Token);
        db.ChangeTracker.Clear();
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\"={id} FOR UPDATE")
            .SingleOrDefaultAsync(deadline.Token);
        if (user is null) return denied;
        var result = await action(user, deadline.Token);
        await transaction.CommitAsync(deadline.Token);
        return result;
    }

    internal static async ValueTask<object?> FenceWriteAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method)) return await next(context);
        if (UserId(http.User) is not { } id) return Results.Unauthorized();
        var sessions = http.RequestServices.GetRequiredService<OperatorSessions>();
        // Hold the account lock until the downstream database operation commits or rolls back.
        return await sessions.WithUserAsync<object?>(id, Results.Unauthorized(), async (user, token) =>
            await sessions.ValidAsync(http.User, user, false, token) && http.User.HasClaim("amr", "mfa")
                ? await next(context) : Results.Unauthorized(), http.RequestAborted);
    }
}
