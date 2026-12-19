using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;

namespace Server.Infrastructure;

internal sealed class TenantWorkers(TenantResolver resolver, IServiceScopeFactory scopes, TimeProvider clock,
    AppointmentPendingWorker pending, OwnerResetDeliveryWorker owner, ILogger<TenantWorkers> logger,
    TenantRoutingSettings settings) : BackgroundService
{
    internal const string ConfigurationKey = "TenantRouting:EnableWorkers";
    private readonly Dictionary<Guid, DateTimeOffset> retryAfter = [];
    private Guid cursor;
    private DateTimeOffset nextHeartbeat;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(5);
            try { await RunPageAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (TenantResolver.IsUnavailable(error, stoppingToken))
            {
                logger.LogWarning(new EventId(12004, "TenantWorkerFault"), "Platform erişilemedi. Yeni tenant işi başlatılmadı.");
                delay = TimeSpan.FromSeconds(30);
            }
            await Task.Delay(delay, clock, stoppingToken);
        }
    }

    internal async Task RunPageAsync(CancellationToken stoppingToken)
    {
        using var discovery = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        discovery.CancelAfter(TimeSpan.FromSeconds(5));
        (Guid Id, string Slug)[] page;
        using (settings.Performance.Measure("worker.discovery"))
        {
            page = await resolver.DiscoverAsync(cursor, discovery.Token);
            if (page.Length == 0 && cursor != Guid.Empty)
            {
                cursor = Guid.Empty;
                page = await resolver.DiscoverAsync(cursor, discovery.Token);
            }
        }
        var now = clock.GetUtcNow();
        foreach (var id in retryAfter.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToArray())
            retryAfter.Remove(id);

        foreach (var (id, slug) in page)
        {
            cursor = id;
            if (retryAfter.ContainsKey(id)) continue;
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            budget.CancelAfter(TimeSpan.FromSeconds(15));
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                using var timing = settings.Performance.Measure("worker.batch");
                await resolver.ExecuteAsync(scope.ServiceProvider, TenantSurface.Panel, slug, true, id, async token =>
                {
                    var services = scope.ServiceProvider;
                    var tenant = services.GetRequiredService<TenantRequest>();
                    var db = services.GetRequiredService<AppDbContext>();
                    var runOwner = settings.RunDeliveryWorkers || services.GetService<TenantOwnerEmailOptions>()?.IsEnabled(id) == true;
                    var reminders = settings.RunDeliveryWorkers ? services.GetRequiredService<WhatsAppReminders>() : null;
                    // Only work on a verified tenant is isolated. Routing and shared service setup keep their own failure policy.
                    try
                    {
                        await TenantSessions.PurgeExpiredAsync(db, clock.GetUtcNow(), token);
                        await pending.ProcessBatchAsync(db, tenant, token, reminders);
                        if (runOwner)
                        {
                            db.ChangeTracker.Clear();
                            await owner.ProcessOneAsync(services, tenant, token);
                        }
                        if (reminders is null) return;
                        db.ChangeTracker.Clear();
                        await reminders.ProcessOneAsync(db, tenant, token);
                    }
                    catch (Exception error) when (!stoppingToken.IsCancellationRequested &&
                        error is not (OutOfMemoryException or AccessViolationException))
                    {
                        if (TenantResolver.IsUnavailable(error, stoppingToken) ||
                            error is DbUpdateException or InvalidOperationException or CryptographicException)
                        {
                            RecordKnownFault(id);
                            return;
                        }
                        BackOff(id, TimeSpan.FromMinutes(2));
                        // The exception may contain database or delivery details.
                        logger.LogError(new EventId(12004, "TenantWorkerFault"),
                            "Beklenmedik tenant worker hatası. Bu tenant işi ertelendi ve diğer tenant işleri devam edecek.");
                    }
                }, budget.Token);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested && TenantResolver.IsUnavailable(error, stoppingToken))
            {
                RecordKnownFault(id);
            }
        }
        if (page.Length < 8) cursor = Guid.Empty;
        if (settings.ProvisionedEndpointReference == ProductionRuntime.EndpointReference && now >= nextHeartbeat)
        {
            logger.LogInformation(new EventId(12003, "TenantWorkerProgress"), "Tenant worker sayfası tamamlandı.");
            nextHeartbeat = now.AddMinutes(1);
        }
    }

    private void RecordKnownFault(Guid id)
    {
        BackOff(id, TimeSpan.FromSeconds(30));
        logger.LogWarning(new EventId(12004, "TenantWorkerFault"), "Bir tenant işi tamamlanamadı. Diğer tenant işleri devam edecek.");
    }

    private void BackOff(Guid id, TimeSpan delay)
    {
        if (retryAfter.Count < 128) retryAfter[id] = clock.GetUtcNow().Add(delay);
    }
}
