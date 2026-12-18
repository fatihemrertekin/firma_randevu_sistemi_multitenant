using Npgsql;
using Server.Features.Scheduling;

namespace Server.Features.WhatsApp;

internal enum CentralWhatsAppPurpose { Otp, Reminder24h, Reminder2h, Confirmation, Cancellation, Pending, Rescheduled }

internal enum CentralWhatsAppStatus { Unknown, Accepted, Failed, Delivered, Read }

internal sealed record CentralWhatsAppMessage(CentralWhatsAppPurpose Purpose, string Phone, string? Code = null,
    WhatsAppMessage? Appointment = null, string? PreviousDate = null, string? PreviousTime = null)
{
    // Message bodies and bearer links must never become log text.
    public override string ToString() => Purpose.ToString();
}

internal sealed record CentralWhatsAppSender(string WabaId, string PhoneId, string SigningKey, string VerifyToken)
{
    public override string ToString() => nameof(CentralWhatsAppSender);
}

internal interface ISyntheticCentralWhatsAppTransport
{
    Task<WhatsAppSendResult> SendAsync(CentralWhatsAppSender sender, Guid receipt, CentralWhatsAppMessage message, CancellationToken token);
}

internal interface ICentralWhatsAppDatabase
{
    Task<T> ExecuteAsync<T>(Func<NpgsqlConnection, CancellationToken, Task<T>> action, CancellationToken token);
}

internal sealed class CentralWhatsAppLedger(ICentralWhatsAppDatabase database)
{
    internal sealed record StatusRoute(Guid TenantId, Guid JobId, CentralWhatsAppPurpose Purpose, CentralWhatsAppStatus Status);

    private Task<object?> ScalarAsync(string sql, CancellationToken token, params object[] args) =>
        database.ExecuteAsync<object?>(async (connection, cancellation) =>
        {
            await using var command = CreateCommand(connection, sql, args);
            return await command.ExecuteScalarAsync(cancellation);
        }, token);

    private static NpgsqlCommand CreateCommand(NpgsqlConnection connection, string sql, object[] args)
    {
        var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 5 };
        foreach (var value in args) command.Parameters.AddWithValue(value);
        return command;
    }

    internal async Task<Guid?> ReserveAsync(Guid tenant, Guid job, CentralWhatsAppPurpose purpose, CancellationToken token) =>
        await ScalarAsync("SELECT control.reserve_central_whatsapp($1,$2,$3)", token, tenant, job, purpose.ToString()) is Guid id ? id : null;

    internal async Task<bool> StartAsync(Guid tenant, Guid receipt, CancellationToken token) =>
        await ScalarAsync("SELECT control.start_central_whatsapp($1,$2)", token, tenant, receipt) is true;

    internal Task<object?> AbandonAsync(Guid tenant, Guid receipt, CancellationToken token) =>
        ScalarAsync("SELECT control.abandon_central_whatsapp($1,$2)", token, tenant, receipt);

    internal Task<StatusRoute?> RecordAsync(Guid receipt, string providerId, CentralWhatsAppStatus status,
        DateTimeOffset occurred, CancellationToken token) => database.ExecuteAsync<StatusRoute?>(async (connection, cancellation) =>
        {
            await using var command = CreateCommand(connection, "SELECT * FROM control.record_central_whatsapp($1,$2,$3,$4)",
                [receipt, WhatsAppReminders.Hash(providerId), (int)status, occurred.ToUniversalTime()]);
            await using var reader = await command.ExecuteReaderAsync(cancellation);
            if (!await reader.ReadAsync(cancellation)) return null;
            return new(reader.GetGuid(0), reader.GetGuid(1), Enum.Parse<CentralWhatsAppPurpose>(reader.GetString(2)),
                (CentralWhatsAppStatus)reader.GetInt32(3));
        }, token);
}

internal sealed class CentralWhatsAppDispatch(CentralWhatsAppLedger ledger, CentralWhatsAppSender sender,
    ISyntheticCentralWhatsAppTransport transport, TimeProvider clock) : IBookingOtpTransport
{
    internal const string ConfigurationKey = "TenantRouting:EnableSyntheticCentralWhatsApp";
    internal static bool Enabled(IConfiguration config) => config.GetValue<bool>(ConfigurationKey);
    internal CentralWhatsAppSender Sender => sender;

    public async Task DeliverAsync(Guid tenantId, Guid sendId, string phone, string code,
        Func<CancellationToken, Task<bool>> current, CancellationToken token)
    {
        var sent = await SendAsync(tenantId, sendId, new(CentralWhatsAppPurpose.Otp, phone, Code: code), current, token);
        if (sent.Outcome != "Accepted") throw new BookingOtpDeliveryException();
    }

    internal async Task<WhatsAppSendResult> SendAsync(Guid tenant, Guid job, CentralWhatsAppMessage message,
        Func<CancellationToken, Task<bool>> current, CancellationToken token)
    {
        // Tenant claim is already committed. No provider call can follow an unconfirmed platform start.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var work = timeout.Token;
        try
        {
            var receipt = await ledger.ReserveAsync(tenant, job, message.Purpose, work);
            if (receipt is null) return new("Budget");
            if (!await current(work))
            {
                await ledger.AbandonAsync(tenant, receipt.Value, work);
                return new("Cancelled");
            }
            if (!await ledger.StartAsync(tenant, receipt.Value, work)) return new("Unknown");
            if (!await current(work)) return new("Cancelled");
            work.ThrowIfCancellationRequested();
            var result = await transport.SendAsync(sender, receipt.Value, message, work);
            if (result.ProviderId is not { Length: > 0 and <= 256 } providerId || result.Outcome != "Accepted")
                return new(result.Outcome == "Failed" ? "Failed" : "Unknown");
            var route = await ledger.RecordAsync(receipt.Value, providerId, CentralWhatsAppStatus.Accepted, clock.GetUtcNow(), work);
            return route is not null ? result : new("Unknown");
        }
        catch (Exception e) when (e is NpgsqlException or HttpRequestException or IOException or TimeoutException or OperationCanceledException
            or Server.Infrastructure.TenantTargetException)
        {
            return new("Unknown");
        }
    }
}
