using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Features.WhatsApp;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

public sealed class AppointmentPendingWorker(IServiceScopeFactory scopes, TimeProvider clock, IConfiguration configuration,
    ILogger<AppointmentPendingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("AppDatabase"))) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(5);
            try { await ProcessBatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is NpgsqlException or DbUpdateException or OperationCanceledException or InvalidOperationException { InnerException: NpgsqlException })
            {
                logger.LogWarning("Bekleyen randevular okunamadı; sonraki çevrimde yeniden denenecek.");
                delay = TimeSpan.FromSeconds(30);
            }
            try { await Task.Delay(delay, clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15)); var token = timeout.Token;
        await using var scope = scopes.CreateAsyncScope();
        return await ProcessBatchAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), null, token);
    }

    internal async Task<int> ProcessBatchAsync(AppDbContext db, TenantRequest? tenant, CancellationToken token, WhatsAppReminders? reminders = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var ids = await db.AppointmentTimeBlocks.AsNoTracking().Where(item => item.Status == "Pending" && item.PendingExpiresAt <= now)
            .OrderBy(item => item.PendingExpiresAt).ThenBy(item => item.AppointmentId).Select(item => item.AppointmentId).Take(20).ToArrayAsync(token);
        var changed = 0;
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
            try { if (await ExpireAsync(db, id, reminders, token)) changed++; }
            catch (Exception error) when (error is NpgsqlException or DbUpdateException or OperationCanceledException or InvalidOperationException { InnerException: NpgsqlException })
            {
                token.ThrowIfCancellationRequested();
                if (tenant is not null) throw;
                // Hata metni bağlantı veya kişi verisi içerebilir; başarısız kayıt DB'de yeniden seçilebilir kalır.
                logger.LogWarning("Bekleyen randevu iptal edilemedi; sonraki çevrimde yeniden denenecek.");
                // A rolled-back entry must not remain tracked when the next item is processed.
            }
            finally { db.ChangeTracker.Clear(); }
        }
        return changed;
    }

    private async Task<bool> ExpireAsync(AppDbContext db, Guid id, WhatsAppReminders? reminders, CancellationToken token)
    {
        var memberId = await db.AppointmentTimeBlocks.AsNoTracking().Where(item => item.AppointmentId == id).Select(item => (Guid?)item.StaffMemberId).SingleOrDefaultAsync(token);
        if (memberId is null) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // HTTP işlemleriyle aynı parent sırası; meşgul kayıt beklenmez, sonraki çevrimde seçilir.
        if (await db.StaffMembers.FromSqlInterpolated($"SELECT * FROM \"StaffMembers\" WHERE \"Id\"={memberId.Value} FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(token) is null) return false;
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(token);
        if (appointment is null) return false;
        var block = await db.AppointmentTimeBlocks.SingleAsync(item => item.AppointmentId == id, token); var now = clock.GetUtcNow().UtcDateTime;
        if (block.StaffMemberId != memberId || block.Status != "Pending" || block.PendingExpiresAt is not { } deadline || deadline > now) return false;
        block.Status = "Cancelled"; appointment.Version = Guid.NewGuid();
        db.AppointmentAudits.Add(new() { Id = Guid.NewGuid(), AppointmentId = id, ActorId = null, AppointmentVersion = appointment.Version, OccurredAt = now, Kind = "Expired" });
        if (reminders?.CentralDispatch is not null)
            await reminders.SyncAsync(db, appointment, block, new DateTimeOffset(now), token,
                statusEvent: now < deadline.AddMinutes(15), statusDueAt: new DateTimeOffset(deadline));
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        return true;
    }
}
