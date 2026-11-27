namespace Server.Features.Scheduling;

public sealed class AppointmentReminderWorker(Server.Features.WhatsApp.WhatsAppReminders whatsapp, TimeProvider clock,
    ILogger<AppointmentReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!whatsapp.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await whatsapp.ProcessOneAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) when (error is Npgsql.NpgsqlException or Microsoft.EntityFrameworkCore.DbUpdateException or OperationCanceledException)
            { logger.LogWarning("WhatsApp hatırlatma işi tamamlanamadı; sonraki çevrimde kontrol edilecek."); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
    public Task ProcessOneAsync(CancellationToken token) => whatsapp.ProcessOneAsync(token);
}
