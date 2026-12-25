using System.Globalization;
using System.Text.Json;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public sealed class WhatsAppOptions(IConfiguration config)
{
    private readonly string? tenantInstance;
    private readonly SyntheticWhatsAppAccount? account;

    internal WhatsAppOptions(IConfiguration config, TenantRequest tenant, SyntheticWhatsAppAccounts accounts) : this(config)
    {
        tenantInstance = tenant.Route.TenantId.ToString("D");
        account = accounts.For(tenant.Route);
    }

    internal bool Synthetic => tenantInstance is not null;
    internal bool Matches(WhatsAppSettings settings) => !Synthetic ||
        account is not null && account.WabaId == settings.WabaId && account.PhoneId == settings.PhoneId &&
        account.Generation == settings.Generation;

    public bool Enabled => Synthetic ? account is not null : config.GetValue<bool>("WhatsApp:Enabled");
    public bool DispatchEnabled => Enabled && (Synthetic || config.GetValue<bool>("WhatsApp:DispatchEnabled"));
    internal bool SupportTraceLoggingEnabled => config.GetValue<bool>("WhatsApp:SupportTraceLoggingEnabled");
    public string InstanceId => tenantInstance ?? config["Auth:InstanceId"] ?? "";
    public string AppId => config["WhatsApp:AppId"] ?? "";
    public string AppSecret => config["WhatsApp:AppSecret"] ?? "";
    public string ConfigurationId => config["WhatsApp:EmbeddedSignupConfigurationId"] ?? "";
    public string BusinessId => config["WhatsApp:BusinessId"] ?? "";
    public string Version => config["WhatsApp:GraphApiVersion"] ?? "";
    public string VerifyToken => config["WhatsApp:WebhookVerifyToken"] ?? "";
    public string Template => (!Synthetic ? config["WhatsApp:TemplateName"] : null) ?? "firma_randevu_hatirlatma";
    public string Origin => config["WhatsApp:PublicOrigin"] ?? "";
    public string TimeZone => Synthetic ? "Europe/Istanbul" : config["Business:TimeZone"] ?? "Europe/Istanbul";
    public bool Configured => Synthetic ? Enabled : Enabled && InstanceId.Length > 0 && VerifyToken.Length >= 32 && Identifier(AppId) && Identifier(ConfigurationId) && Identifier(BusinessId) &&
        AppSecret.Length >= 16 && ValidGraphVersion(Version) &&
        Uri.TryCreate(Origin, UriKind.Absolute, out var origin) && origin.Scheme == "https" && origin.AbsolutePath == "/" &&
        string.IsNullOrEmpty(origin.Query) && string.IsNullOrEmpty(origin.Fragment) && string.IsNullOrEmpty(origin.UserInfo);
    public static bool Identifier(string? value) => value is { Length: > 0 and <= 32 } && value.All(char.IsAsciiDigit);
    internal static bool ValidGraphVersion(string value) => value is ['v', >= '0' and <= '9', >= '0' and <= '9', '.', '0'];

    public sealed record Review(string InstanceId, string WabaId, string PhoneId, string PaymentEvidenceReference,
        DateTimeOffset VerifiedAt, DateTimeOffset ExpiresAt, decimal MaximumUnitCost, string Currency, string RateSource,
        string? Market = null, string? Category = null);

    // Yönetici tarafından doğrulanmış hesap/tarife kaydı; panel bu dosyayı yazamaz.
    public Review? ReadReview(string? wabaId, string? phoneId, DateTimeOffset now)
    {
        var path = config["WhatsApp:ReadinessReviewFile"];
        if (!Synthetic && string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var value = account?.Review;
            if (!Synthetic)
            {
                if (new FileInfo(path!).Length > 8192) return null;
                value = JsonSerializer.Deserialize<Review>(File.ReadAllText(path!), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            // Rezervasyon sütunları dört ondalıklıdır; aşağı yuvarlama harcama tavanını aşındırmasın.
            return value is not null && value.Market == "TR" && value.Category == "UTILITY" && value.InstanceId == InstanceId && value.WabaId == wabaId && value.PhoneId == phoneId &&
                value.VerifiedAt <= now && value.VerifiedAt > now.AddDays(-31) && value.ExpiresAt > now &&
                value.ExpiresAt <= value.VerifiedAt.AddDays(31) && value.MaximumUnitCost is > 0 and <= 100 &&
                value.Currency is { Length: 3 } && value.Currency.All(char.IsAsciiLetterUpper) &&
                value.PaymentEvidenceReference is { Length: >= 8 and <= 200 } &&
                Uri.TryCreate(value.RateSource, UriKind.Absolute, out var source) && source.Scheme == "https" &&
                source.Host is "developers.facebook.com" or "business.whatsapp.com" or "whatsappbusiness.com"
                ? value with { MaximumUnitCost = decimal.Ceiling(value.MaximumUnitCost * 10000m) / 10000m } : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
