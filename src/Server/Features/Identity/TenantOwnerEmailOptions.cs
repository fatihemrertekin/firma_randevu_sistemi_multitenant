using System.Collections.Frozen;
using System.Globalization;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class TenantOwnerEmailOptions(IdentityEmailOptions smtp, IEnumerable<Guid> tenants)
{
    internal const string Section = "TenantOwnerEmail";
    internal const string RuntimeFile = "owner-smtp-settings.json";
    private readonly FrozenSet<Guid> enabledTenants = tenants.ToFrozenSet();
    internal IdentityEmailOptions Smtp { get; } = smtp;

    internal bool IsEnabled(Guid tenantId) => enabledTenants.Contains(tenantId);

    internal static TenantOwnerEmailOptions? Load(IConfiguration configuration, bool production)
    {
        var section = configuration.GetSection(Section);
        if (production && OperatingSystem.IsLinux() && Path.Exists(Path.Combine(ProductionRuntime.ConfigurationRoot, RuntimeFile)))
        {
            if (section.Exists()) throw new InvalidOperationException("Owner e-postası için tek runtime yapılandırması gerekli.");
            var path = StagingFiles.PrivateFile(ProductionRuntime.ConfigurationRoot, RuntimeFile);
            if (new FileInfo(path).Length is < 2 or > 8192)
                throw new InvalidOperationException("Owner e-posta runtime dosyası boyutu geçersiz.");
            using var stream = File.OpenRead(path);
            IConfiguration settings;
            try { settings = new ConfigurationBuilder().AddJsonStream(stream).Build(); }
            catch (FormatException) { throw new InvalidOperationException("Owner e-posta runtime dosyası sözleşmesi geçersiz."); }
            if (settings.GetChildren().Any(child => child.Key != Section) || !settings.GetSection(Section).Exists())
                throw new InvalidOperationException("Owner e-posta runtime dosyası sözleşmesi geçersiz.");
            section = settings.GetSection(Section);
        }
        if (!section.Exists()) return null;
        if (!production || !OperatingSystem.IsLinux() ||
            section.GetChildren().Any(value => value.Key is not ("Enabled" or "Tenants" or "Username" or "FromAddress" or "TenantDailyLimit" or "NotBeforeUtcDay")))
            throw new InvalidOperationException("Merkezi Owner e-postası yalnız doğrulanmış MT production profilinde yapılandırılabilir.");
        if (!IsEnabledForDay(section, DateOnly.FromDateTime(DateTime.UtcNow))) return null;

        var values = section.GetSection("Tenants").Get<string[]>() ?? [];
        var tenants = new HashSet<Guid>();
        foreach (var value in values)
        {
            if (!Guid.TryParseExact(value, "D", out var tenant) || tenant == Guid.Empty || !tenants.Add(tenant))
                throw new InvalidOperationException("Owner e-posta tenant listesi geçersiz.");
        }
        if (tenants.Count == 0)
            throw new InvalidOperationException("Owner e-postası için izin verilen tenant gerekli.");

        var secretPath = StagingFiles.PrivateFile(ProductionRuntime.ConfigurationRoot, "owner-smtp-app-password");
        var password = new FileInfo(secretPath).Length <= 18 ? File.ReadAllText(secretPath).TrimEnd('\r', '\n') : "";
        if (password.Length != 16 || !password.All(char.IsAsciiLetterOrDigit))
            throw new InvalidOperationException("Gmail uygulama parolası biçimi geçersiz.");

        var limit = 10;
        if (section["TenantDailyLimit"] is { } configuredLimit &&
            !int.TryParse(configuredLimit, NumberStyles.None, CultureInfo.InvariantCulture, out limit))
            throw new InvalidOperationException("Owner e-posta günlük kota ayarı geçersiz.");
        var smtp = new IdentityEmailOptions(section["Username"] ?? "", password, section["FromAddress"] ?? "", limit);
        return new(smtp, tenants);
    }

    internal static bool IsEnabledForDay(IConfiguration settings, DateOnly utcDay)
    {
        var enabled = false;
        if (settings["Enabled"] is { } configuredEnabled && !bool.TryParse(configuredEnabled, out enabled))
            throw new InvalidOperationException("Owner e-posta açılış ayarı geçersiz.");
        if (!enabled) return false;
        if (settings["NotBeforeUtcDay"] is not { } value) return true;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new InvalidOperationException("Owner e-postası açılış UTC günü geçersiz.");
        return utcDay >= day;
    }
}
