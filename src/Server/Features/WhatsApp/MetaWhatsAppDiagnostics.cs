using System.Text.Json;

namespace Server.Features.WhatsApp;

internal sealed partial class MetaWhatsAppDiagnostics(ILoggerFactory factory, bool supportTraceEnabled)
{
    internal const string EventCategory = "FirmaRandevu.WhatsApp";
    internal const string SupportCategory = "FirmaRandevu.WhatsApp.MetaSupport";
    private readonly ILogger events = factory.CreateLogger(EventCategory);
    private readonly ILogger support = factory.CreateLogger(SupportCategory);

    internal void LocalRejection(string purpose, Guid correlation) =>
        LocalRejected(events, purpose, correlation);

    internal void TransportFailure(string purpose, Guid correlation) =>
        TransportFailed(events, purpose, correlation);

    internal void RejectedByMeta(string purpose, Guid correlation, int httpStatus, JsonElement? error)
    {
        var code = Number(error, "code");
        var subcode = Number(error, "error_subcode");
        HttpRejected(events, purpose, correlation, httpStatus, code, subcode, Description(code));

        // The trace comes only from the exact Meta HTTP response. Keep it out of normal events.
        if (supportTraceEnabled && support.IsEnabled(LogLevel.Debug) && code is not null &&
            error is { ValueKind: JsonValueKind.Object } obj &&
            obj.TryGetProperty("fbtrace_id", out var item) && item.ValueKind == JsonValueKind.String &&
            item.GetString() is { Length: >= 6 and <= 64 } trace && char.IsAsciiLetter(trace[0]) &&
            trace.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            MetaTrace(support, correlation, trace);
    }

    internal void SignedFailure(string purpose, Guid correlation, JsonElement status)
    {
        var error = status.ValueKind == JsonValueKind.Object &&
            status.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array &&
            errors.GetArrayLength() > 0 ? errors[0] : (JsonElement?)null;
        var code = Number(error, "code");
        WebhookFailed(events, purpose, correlation, code, Number(error, "error_subcode"), Description(code));
    }

    private static int? Number(JsonElement? error, string field) =>
        error is { ValueKind: JsonValueKind.Object } obj &&
        obj.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var code) && code is > 0 and <= 10_000_000 ? code : null;

    private static string Description(int? code) => code switch
    {
        100 or 131009 => "Geçersiz istek parametresi.",
        190 => "Erişim belirteci geçersiz veya süresi dolmuş.",
        130429 => "Gönderim hız sınırı aşıldı.",
        131026 => "Mesaj teslim edilemedi.",
        131037 => "Meta 555 gönderici numarasının onaylı görünen adı yok.",
        131042 => "WhatsApp ödeme yöntemiyle ilgili hata.",
        131047 => "Yeniden etkileşim için şablon gerekli.",
        132000 => "Şablon parametre sayısı uyuşmuyor.",
        132001 => "Şablon veya dil bulunamadı ya da şablon onaysız.",
        132005 => "Şablon metni uzunluk sınırını aşıyor.",
        132012 => "Şablon parametre biçimi uyuşmuyor.",
        132015 => "Şablon duraklatılmış.",
        132016 => "Şablon devre dışı.",
        null => "Meta yanıtında ayrıştırılabilir hata kodu yok.",
        _ => "Açıklama için Meta hata kataloğuna bakın."
    };

    [LoggerMessage(7100, LogLevel.Warning, "WhatsApp yerel gönderim doğrulaması reddedildi. Purpose={Purpose} CorrelationId={CorrelationId}")]
    private static partial void LocalRejected(ILogger logger, string purpose, Guid correlationId);

    [LoggerMessage(7101, LogLevel.Warning, "WhatsApp gönderiminde HTTP yanıtı alınamadı. Purpose={Purpose} CorrelationId={CorrelationId}")]
    private static partial void TransportFailed(ILogger logger, string purpose, Guid correlationId);

    [LoggerMessage(7102, LogLevel.Warning, "Meta gönderimi reddetti. Purpose={Purpose} CorrelationId={CorrelationId} HttpStatus={HttpStatus} MetaCode={MetaCode} MetaSubcode={MetaSubcode} Description={Description}")]
    private static partial void HttpRejected(ILogger logger, string purpose, Guid correlationId, int httpStatus,
        int? metaCode, int? metaSubcode, string description);

    [LoggerMessage(7103, LogLevel.Warning, "İmzalı Meta teslimat hatası eşleşti. Purpose={Purpose} CorrelationId={CorrelationId} MetaCode={MetaCode} MetaSubcode={MetaSubcode} Description={Description}")]
    private static partial void WebhookFailed(ILogger logger, string purpose, Guid correlationId,
        int? metaCode, int? metaSubcode, string description);

    [LoggerMessage(7104, LogLevel.Debug, "Meta destek izi. CorrelationId={CorrelationId} FbtraceId={FbtraceId}")]
    private static partial void MetaTrace(ILogger logger, Guid correlationId, string fbtraceId);
}
