using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Server.Features.Identity;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantOwnerEmailProofTests
{
    [Fact]
    public async Task DeliveryRequiresCurrentRecipientOwnerRoleGrantAndLease()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = IdentityTestEnvironment.RecoveryDatabase();
        await postgres.StartAsync(cancellation);
        var seeded = await IdentityTestEnvironment.CreateRecoveryAppAsync(postgres.GetConnectionString());
        await using var app = seeded.App;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var owner = await db.Users.SingleAsync(user => user.Id == seeded.OwnerId, cancellation);
        var recipient = Assert.IsType<string>(owner.Email);
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var hash = OwnerRecoveryEmailEndpoints.Hash("synthetic-verification");
        var grant = Guid.NewGuid();
        var recovery = new OwnerRecoveryEmail
        {
            OwnerId = owner.Id,
            EmailHash = OwnerRecoveryEmailEndpoints.Hash(Assert.IsType<string>(owner.NormalizedEmail)),
            StampHash = OwnerRecoveryEmailEndpoints.Hash(Assert.IsType<string>(owner.SecurityStamp)),
            TokenHash = hash,
            RequestedAt = now,
            ExpiresAt = now.AddMinutes(30)
        };
        var reset = new OwnerSelfServiceReset
        {
            OwnerId = owner.Id,
            GrantId = grant,
            EmailHash = recovery.EmailHash,
            StampHash = recovery.StampHash,
            ProtectedPayload = "synthetic-payload",
            RequestedAt = now,
            ExpiresAt = now.AddMinutes(30),
            NextAttemptAt = now,
            Status = "Processing",
            Attempts = 1,
            LeaseId = Guid.NewGuid(),
            LeaseUntil = now.AddSeconds(30)
        };
        db.AddRange(recovery, reset);
        await db.SaveChangesAsync(cancellation);
        await TenantOwnerEmailProof.ConfirmVerificationAsync(db, recipient, hash, recovery.ExpiresAt, now, cancellation);
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmVerificationAsync(
            db, "other@example.test", hash, recovery.ExpiresAt, now, cancellation));
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmVerificationAsync(
            db, recipient, hash, recovery.ExpiresAt, recovery.ExpiresAt, cancellation));
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmResetAsync(
            db, grant, recipient, now, cancellation));

        recovery.VerifiedAt = now;
        recovery.TokenHash = null;
        await db.SaveChangesAsync(cancellation);
        await TenantOwnerEmailProof.ConfirmResetAsync(db, grant, recipient, now, cancellation);
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmResetAsync(
            db, grant, recipient, now.AddSeconds(30), cancellation));
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmVerificationAsync(
            db, recipient, hash, recovery.ExpiresAt, now, cancellation));

        // Rotating the registered address invalidates the old proof even if Owner and MFA remain enabled.
        owner.Email = "new-owner@example.test";
        owner.NormalizedEmail = users.NormalizeEmail(owner.Email);
        await db.SaveChangesAsync(cancellation);
        foreach (var address in new[] { recipient, owner.Email })
            await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmResetAsync(
                db, grant, address, now, cancellation));

        owner.Email = recipient;
        owner.NormalizedEmail = users.NormalizeEmail(recipient);
        Assert.True((await users.RemoveFromRoleAsync(owner, "Owner")).Succeeded);
        await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => TenantOwnerEmailProof.ConfirmResetAsync(
            db, grant, recipient, now, cancellation));
    }
}
