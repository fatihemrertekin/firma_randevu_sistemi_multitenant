using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Infrastructure;

namespace Server.Features.Identity;

public sealed class OwnerResetDeliveryWorker(IServiceScopeFactory scopes, OwnerSelfServiceResetFlow flow,
    TimeProvider clock, ILogger<OwnerResetDeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!flow.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await ProcessOneAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) when (exception is NpgsqlException or DbUpdateException or OperationCanceledException or InvalidOperationException { InnerException: NpgsqlException })
            {
                // Do not log exception text: it may include connection data or delivery secrets.
                logger.LogWarning("Owner sıfırlama kuyruğu işlenemedi; sonraki çevrimde yeniden denenecek.");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(2), clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task ProcessOneAsync(CancellationToken cancellationToken)
    {
        if (!flow.Enabled) return;
        await using var scope = scopes.CreateAsyncScope();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        await ProcessOneAsync(scope.ServiceProvider, null, timeout.Token);
    }

    internal async Task ProcessOneAsync(IServiceProvider services, TenantRequest? tenant, CancellationToken token)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
        // Expiry removes bearer material even when a worker died holding a lease.
        await db.OwnerSelfServiceResets.Where(entry => entry.ExpiresAt <= now && entry.ProtectedPayload != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.ProtectedPayload, (string?)null)
                .SetProperty(entry => entry.Status, "Expired").SetProperty(entry => entry.LeaseId, (Guid?)null)
                .SetProperty(entry => entry.LeaseUntil, (DateTimeOffset?)null), token);
        var hasTenant = tenant is not null;
        var abandonedStatus = hasTenant ? OwnerSelfServiceResetFlow.UncertainDeliveryStatus : "Failed";
        await db.OwnerSelfServiceResets.Where(entry => entry.Status == "Processing" && entry.LeaseUntil <= now &&
                (hasTenant || entry.Attempts >= 4))
            .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Status, abandonedStatus)
                .SetProperty(entry => entry.ProtectedPayload, (string?)null).SetProperty(entry => entry.LeaseId, (Guid?)null)
                .SetProperty(entry => entry.LeaseUntil, (DateTimeOffset?)null), token);
        OwnerSelfServiceReset? job;
        var leaseId = Guid.NewGuid();
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var reclaimExpiredLease = tenant is null;
            job = await db.OwnerSelfServiceResets.FromSqlInterpolated($"""
                SELECT * FROM "OwnerSelfServiceResets"
                WHERE "ProtectedPayload" IS NOT NULL AND "ExpiresAt" > {now} AND "Attempts" < 4
                AND (("Status" = 'Pending' AND "NextAttemptAt" <= {now})
                  OR ({reclaimExpiredLease} AND "Status" = 'Processing' AND "LeaseUntil" <= {now}))
                ORDER BY "NextAttemptAt" LIMIT 1 FOR UPDATE SKIP LOCKED
                """).SingleOrDefaultAsync(token);
            if (job is null) return;
            job.Status = "Processing";
            job.LeaseId = leaseId;
            job.LeaseUntil = now.AddSeconds(30);
            job.Attempts++;
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        // Sending happens outside a DB transaction. Conditional acknowledgement cannot overwrite a newer grant.
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == job.OwnerId, token);
        var email = await db.OwnerRecoveryEmails.AsNoTracking().SingleOrDefaultAsync(entry => entry.OwnerId == job.OwnerId, token);
        var delivery = services.GetRequiredService<IOwnerPasswordResetDelivery>();
        var status = "Cancelled";
        var deliveryTime = clock.GetUtcNow();
        if (owner is not null && OwnerSelfServiceResetFlow.Matches(job, owner, email) &&
            await users.IsInRoleAsync(owner, "Owner") && delivery.CanDeliver(owner.Email ?? "") &&
            await db.OwnerSelfServiceResets.AsNoTracking().AnyAsync(entry => entry.OwnerId == job.OwnerId &&
                entry.GrantId == job.GrantId && entry.LeaseId == leaseId &&
                entry.LeaseUntil > deliveryTime && entry.ExpiresAt > deliveryTime, token))
        {
            try
            {
                var envelope = services.GetRequiredService<IdentityBoundary>().Protection
                    .CreateProtector(OwnerSelfServiceResetFlow.OutboxPurpose).Unprotect(job.ProtectedPayload ?? "");
                if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
                await delivery.DeliverAsync(owner.Email ?? "", envelope, job.ExpiresAt, job.GrantId, token);
                status = "Delivered";
            }
            catch (CryptographicException) { status = "Failed"; }
            catch (TenantTargetException) when (tenant is not null) { status = "Cancelled"; }
            catch (IdentityEmailDeliveryException failure)
            {
                status = failure.DeliveryUncertain ? OwnerSelfServiceResetFlow.UncertainDeliveryStatus
                    : failure.Retryable && job.Attempts < 4 ? "Pending" : "Failed";
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (tenant is null) token.ThrowIfCancellationRequested();
                status = tenant is not null ? OwnerSelfServiceResetFlow.UncertainDeliveryStatus :
                    job.Attempts >= 4 ? "Failed" : "Pending";
            }
        }
        // Record the outcome even during shutdown, so a possibly accepted message is not retried.
        using var acknowledgement = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var retryAt = clock.GetUtcNow().AddSeconds(15 * Math.Pow(2, job.Attempts - 1));
        await db.OwnerSelfServiceResets.Where(entry => entry.OwnerId == job.OwnerId &&
            entry.GrantId == job.GrantId && entry.LeaseId == leaseId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.Status, status)
                .SetProperty(entry => entry.ProtectedPayload, status == "Pending" ? job.ProtectedPayload : null)
                .SetProperty(entry => entry.NextAttemptAt, retryAt)
                .SetProperty(entry => entry.LeaseId, (Guid?)null).SetProperty(entry => entry.LeaseUntil, (DateTimeOffset?)null), acknowledgement.Token);
    }
}
