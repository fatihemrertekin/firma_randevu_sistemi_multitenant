using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class ProductionOwnerHandoff
{
    private const string Provider = "FirmaRandevu.ProductionOwnerHandoff";
    private const string Initial = "Permit";
    private const string Recovery = "Recovery";
    private const string Completed = "completed";
    private const string IssuedAudit = "ManualIssued";
    private const string CompletedAudit = "ManualCompleted";
    private const string RevokedAudit = "ManualRevoked";

    private sealed record Permit(Guid Operation, Guid Approval, Guid Actor, long Revision, DateTimeOffset Expires, string Digest);
    private sealed record Proof(string? Verifier);
    private sealed record Completion(string? Verifier, string? Password, string? Challenge, string? Code);

    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            context.RequestServices.GetRequiredService<TenantSessions>().EnsureFamily(context);
            return Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken });
        });
        group.MapPost("/check", (Proof proof, HttpContext context) => RedeemAsync(context, proof.Verifier, null))
            .RequireRateLimiting("login");
        group.MapPost("/complete", (Completion request, HttpContext context) => RedeemAsync(context, request.Verifier, request))
            .RequireRateLimiting("login");
    }

    internal static async Task<bool> ApplyAsync(IServiceProvider services, Guid tenantId, Guid operation, string email,
        string? action, string? digest, Guid approval, Guid actor, long revision, CancellationToken token)
    {
        if (action == "prepare") return true;
        var recovery = action is "recover" or "revoke-recovery";
        if (recovery) operation = approval;
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var clock = services.GetRequiredService<TimeProvider>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await LockOwnerAsync(db, tenantId, token);
        if (owner is null && action == "issue" && !await db.Users.AnyAsync(token))
        {
            var roles = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            if (!await roles.RoleExistsAsync("Owner") && !(await roles.CreateAsync(new IdentityRole<Guid>("Owner"))).Succeeded)
                return false;
            owner = new AppUser { Id = tenantId, UserName = email, Email = email, EmailConfirmed = false, IsActive = false };
            if (!(await users.CreateAsync(owner)).Succeeded || !(await users.AddToRoleAsync(owner, "Owner")).Succeeded) return false;
        }
        if (owner is null || owner.NormalizedEmail != users.NormalizeEmail(email) ||
            !(await users.GetRolesAsync(owner)).SequenceEqual(["Owner"], StringComparer.Ordinal)) return false;

        var name = recovery ? Recovery : Initial;
        var receipt = await users.GetAuthenticationTokenAsync(owner, Provider, name);
        if (action == "verify")
            return receipt == CompletionReceipt(operation) && owner is
            { IsActive: true, EmailConfirmed: true, TwoFactorEnabled: true, PasswordHash: not null } &&
                await users.GetAuthenticatorKeyAsync(owner) is not null;

        var previous = Read(receipt);
        var now = clock.GetUtcNow();
        if (action is "revoke-initial" or "revoke-recovery")
        {
            if (previous is null || previous.Operation != operation || previous.Approval != approval) return false;
            if (!(await users.RemoveAuthenticationTokenAsync(owner, Provider, name)).Succeeded) return false;
            AddAudit(db, owner, previous, RevokedAudit, now);
        }
        else
        {
            if (action is not ("issue" or "renew" or "recover") || !ValidHex(digest) || approval == Guid.Empty || actor == Guid.Empty ||
                (recovery ? owner is not { IsActive: true, EmailConfirmed: true } || revision < 1
                    : owner.IsActive || owner.PasswordHash is not null || owner.TwoFactorEnabled))
                return false;

            if (previous is { } prior && prior.Operation == operation && prior.Approval == approval &&
                prior.Actor == actor && prior.Digest == digest && prior.Revision == revision)
                return prior.Expires > now;
            if (previous is not null && previous.Expires > now ||
                await db.OwnerPasswordResetAudits.AnyAsync(audit => audit.GrantId == approval, token))
                return false;
            // Pending permits from the earlier CLI are superseded. Its completed activation receipt stays valid.
            var permit = new Permit(operation, approval, actor, revision, now.AddMinutes(20), digest!);
            if (!(await users.SetAuthenticationTokenAsync(owner, Provider, name, JsonSerializer.Serialize(permit))).Succeeded)
                return false;
            AddAudit(db, owner, permit, IssuedAudit, now);
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }

    private static async Task<IResult> RedeemAsync(HttpContext http, string? verifier, Completion? request)
    {
        var services = http.RequestServices;
        if (!await AuthEndpoints.HasValidCsrfAsync(services.GetRequiredService<IAntiforgery>(), http))
            return AuthEndpoints.InvalidCsrf();
        if (!http.Request.IsHttps || !ValidHex(verifier)) return InvalidProof();

        var tenant = services.GetRequiredService<TenantRequest>();
        var route = tenant.Route;
        var db = services.GetRequiredService<AppDbContext>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var clock = services.GetRequiredService<TimeProvider>();
        var token = http.RequestAborted;
        tenant.PinIdentityConnection();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await LockOwnerAsync(db, route.TenantId, token);
        if (owner is null || !await users.IsInRoleAsync(owner, "Owner") ||
            http.User.Identity?.IsAuthenticated == true && users.GetUserId(http.User) != owner.Id.ToString())
            return InvalidProof();
        var name = route.OwnerRecovery ? Recovery : Initial;
        var permit = Read(await users.GetAuthenticationTokenAsync(owner, Provider, name));
        var now = clock.GetUtcNow();
        if (permit is null || permit.Expires <= now ||
            (route.OwnerRecovery ? !owner.IsActive || !owner.EmailConfirmed || permit.Revision != route.Revision
                : owner.IsActive || permit.Operation != route.ProvisioningOperation) ||
            !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.ASCII.GetBytes($"{route.Slug}:{verifier}")), Convert.FromHexString(permit.Digest)))
            return InvalidProof();

        var protection = services.GetRequiredService<IdentityBoundary>().Protection
            .CreateProtector("OwnerAccess.Authenticator.v1", permit.Approval.ToString("N"));
        if (request is null)
        {
            var key = users.GenerateNewAuthenticatorKey();
            return Results.Ok(new { authenticator = key, challenge = protection.Protect(key), recovery = route.OwnerRecovery });
        }

        if (request.Password is not { Length: >= 12 and <= 1024 } ||
            request.Challenge is not { Length: > 0 and <= 512 } ||
            request.Code is not { Length: 6 } || !request.Code.All(char.IsAsciiDigit))
            return InvalidProof();
        string authenticator;
        try { authenticator = protection.Unprotect(request.Challenge); }
        catch (CryptographicException) { return InvalidProof(); }
        if (route.OwnerRecovery && owner.PasswordHash is { } oldHash &&
            users.PasswordHasher.VerifyHashedPassword(owner, oldHash, request.Password) != PasswordVerificationResult.Failed)
            return Results.Problem(statusCode: 400, title: "Önceki paroladan farklı bir parola belirleyin.");

        // All Identity mutations, the audit and consumption roll back together if the TOTP or password is rejected.
        if (!(await users.SetAuthenticationTokenAsync(owner, "[AspNetUserStore]", "AuthenticatorKey", authenticator)).Succeeded ||
            !await users.VerifyTwoFactorTokenAsync(owner, TokenOptions.DefaultAuthenticatorProvider, request.Code))
            return Results.Problem(statusCode: 400, title: "Doğrulama kodu hatalı.", extensions: new Dictionary<string, object?>
            {
                ["code"] = "owner_mfa_code_invalid"
            });
        var password = route.OwnerRecovery
            ? await users.ResetPasswordAsync(owner, await users.GeneratePasswordResetTokenAsync(owner), request.Password)
            : await users.AddPasswordAsync(owner, request.Password);
        if (!password.Succeeded)
            return Results.Problem(statusCode: 400, title: "Yeni parola parola kurallarını karşılamıyor.");

        owner.IsActive = true;
        owner.EmailConfirmed = true;
        if (!(await users.SetTwoFactorEnabledAsync(owner, true)).Succeeded ||
            !(await users.SetLockoutEnabledAsync(owner, true)).Succeeded ||
            !(await users.ResetAccessFailedCountAsync(owner)).Succeeded ||
            !(await users.SetLockoutEndDateAsync(owner, null)).Succeeded ||
            !(await users.UpdateSecurityStampAsync(owner)).Succeeded)
            throw new TenantTargetException();
        var recoveryCodes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(owner, 8))?.ToArray();
        if (recoveryCodes is not { Length: 8 } ||
            !(await users.SetAuthenticationTokenAsync(owner, Provider, name, CompletionReceipt(permit.Operation))).Succeeded)
            throw new TenantTargetException();

        await db.Set<TenantSession>().Where(row => row.TenantId == route.TenantId && row.UserId == owner.Id && row.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAt, now), token);
        AddAudit(db, owner, permit, CompletedAudit, now);
        await db.SaveChangesAsync(token);
        await tenant.ConfirmCurrentAsync(token);
        await transaction.CommitAsync(token);
        return Results.Ok(new { recoveryCodes, recovery = route.OwnerRecovery });
    }

    private static Task<AppUser?> LockOwnerAsync(AppDbContext db, Guid id, CancellationToken token) =>
        db.Users.FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync(token);

    private static void AddAudit(AppDbContext db, AppUser owner, Permit permit, string kind, DateTimeOffset now) =>
        db.OwnerPasswordResetAudits.Add(new OwnerPasswordResetAudit
        {
            Id = Guid.NewGuid(),
            GrantId = permit.Approval,
            OwnerId = owner.Id,
            InstanceId = owner.Id.ToString("D"),
            OperatorReference = permit.Actor.ToString("D"),
            RequestReference = $"{permit.Operation:N}{permit.Approval:N}",
            Kind = kind,
            OccurredAt = now,
            ExpiresAt = permit.Expires
        });

    private static bool ValidHex(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitUpper);
    private static string CompletionReceipt(Guid operation) => operation.ToString("N") + ":" + Completed;
    private static IResult InvalidProof() => Results.Problem(statusCode: 400, title: "Hesap kurulum izni veya doğrulama kodu geçersiz.");

    private static Permit? Read(string? value)
    {
        if (value is not { Length: > 2 and <= 512 } || value[0] != '{') return null;
        var permit = JsonSerializer.Deserialize<Permit>(value);
        return permit is not null && ValidHex(permit.Digest) ? permit : null;
    }
}
