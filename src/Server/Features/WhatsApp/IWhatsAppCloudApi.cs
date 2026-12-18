namespace Server.Features.WhatsApp;

public sealed record WhatsAppAccount(string AccessToken, string MaskedPhone, bool Coexistence, bool TemplateApproved, string? PhoneId = null, string? BusinessPhone = null);
public sealed record WhatsAppMessage(string Phone, string CustomerName, string BusinessName, string Date, string Time,
    string LinkSuffix, Guid CorrelationId, string? ServiceName = null);
public sealed record WhatsAppSendResult(string Outcome, string? ProviderId = null);

public interface IWhatsAppCloudApi
{
    Task<WhatsAppAccount?> ConnectAsync(string code, string wabaId, string phoneId, CancellationToken token);
    Task<WhatsAppAccount?> InspectAsync(string accessToken, string wabaId, string phoneId, CancellationToken token);
    Task<WhatsAppSendResult> SendAsync(string accessToken, string phoneId, WhatsAppMessage message, CancellationToken token);
    Task<bool> DisconnectAsync(string accessToken, string wabaId, CancellationToken token);
}
