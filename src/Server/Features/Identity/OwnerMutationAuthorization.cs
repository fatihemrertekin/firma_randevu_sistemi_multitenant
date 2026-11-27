using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class OwnerMutationAuthorization
{
    // Çağıran endpoint transaction açar. Kilit beklerken iptal edilen oturum yazamasın.
    internal static async Task<AppUser?> LockAsync(HttpContext context, AppDbContext db,
        UserManager<AppUser> users, CancellationToken token, bool checkSubscription = true)
    {
        var owner = await LockAccountAsync(context, db, users, "Owner", token);
        if (owner is not null && checkSubscription)
            await Server.Features.Subscriptions.SubscriptionAccess.EnsureWritableAsync(context, db, token);
        return owner;
    }

    internal static async Task<AppUser?> LockAccountAsync(HttpContext context, AppDbContext db,
        UserManager<AppUser> users, string role, CancellationToken token)
    {
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        db.ChangeTracker.Clear();
        var user = await db.Users.FromSqlInterpolated($"SELECT * FROM \"AspNetUsers\" WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token);
        var authorized = user is not null && user.IsActive && user.TwoFactorEnabled && context.User.HasClaim("amr", "mfa") &&
            await users.IsInRoleAsync(user, role) && !await users.IsLockedOutAsync(user) &&
            user.SecurityStamp == context.User.FindFirst(users.Options.ClaimsIdentity.SecurityStampClaimType)?.Value;
        return authorized ? user : null;
    }
}
