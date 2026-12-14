using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal static class TenantOwnerEmailProof
{
    internal static async Task ConfirmVerificationAsync(AppDbContext db, string recipient, string hash,
        DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken token)
    {
        var candidate = await (from grant in db.OwnerRecoveryEmails.AsNoTracking()
                               join user in ActiveOwners(db, recipient) on grant.OwnerId equals user.Id
                               where grant.TokenHash == hash && grant.VerifiedAt == null &&
                                   grant.ExpiresAt == expiresAt && grant.ExpiresAt > now
                               select new { Grant = grant, User = user }).SingleOrDefaultAsync(token);
        if (candidate is null || candidate.Grant.EmailHash != OwnerRecoveryEmailEndpoints.Hash(candidate.User.NormalizedEmail ?? "") ||
            candidate.Grant.StampHash != OwnerRecoveryEmailEndpoints.Hash(candidate.User.SecurityStamp ?? ""))
            throw new IdentityEmailDeliveryException(false);
    }

    internal static async Task ConfirmResetAsync(AppDbContext db, Guid grant, string recipient,
        DateTimeOffset now, CancellationToken token)
    {
        var candidate = await (from reset in db.OwnerSelfServiceResets.AsNoTracking()
                               join user in ActiveOwners(db, recipient) on reset.OwnerId equals user.Id
                               join recovery in db.OwnerRecoveryEmails on user.Id equals recovery.OwnerId
                               where reset.GrantId == grant && reset.Status == "Processing" && reset.LeaseUntil > now &&
                                   reset.ExpiresAt > now
                               select new { Reset = reset, User = user, Recovery = recovery }).SingleOrDefaultAsync(token);
        if (candidate is null || !OwnerSelfServiceResetFlow.Matches(candidate.Reset, candidate.User, candidate.Recovery))
            throw new IdentityEmailDeliveryException(false);
    }

    private static IQueryable<AppUser> ActiveOwners(AppDbContext db, string recipient) =>
        db.Users.AsNoTracking().Where(user => user.IsActive && user.EmailConfirmed && user.TwoFactorEnabled &&
            user.Email == recipient && (from membership in db.UserRoles
                                        join role in db.Roles on membership.RoleId equals role.Id
                                        where membership.UserId == user.Id && role.NormalizedName == "OWNER"
                                        select membership.UserId).Any());
}
