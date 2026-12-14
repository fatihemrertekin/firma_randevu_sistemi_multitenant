using System.Collections.Frozen;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class TenantOwnerEmailOptions(IdentityEmailOptions smtp, IEnumerable<Guid> tenants)
{
    internal const string Section = "TenantOwnerEmail";
    private readonly FrozenSet<Guid> enabledTenants = tenants.ToFrozenSet();
    internal IdentityEmailOptions Smtp { get; } = smtp;

    internal bool IsEnabled(Guid tenantId) => enabledTenants.Contains(tenantId);

    internal static TenantOwnerEmailOptions? Load(IConfiguration configuration, bool production)
    {
        var section = configuration.GetSection(Section);
        if (!section.Exists()) return null;
        if (!production || !OperatingSystem.IsLinux() ||
            section.GetChildren().Any(value => value.Key is not ("Enabled" or "Tenants" or "Username" or "FromAddress" or "TenantDailyLimit")))
            throw new InvalidOperationException("Merkezi Owner e-postası yalnız doğrulanmış MT production profilinde yapılandırılabilir.");
        if (!section.GetValue<bool>("Enabled")) return null;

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

        var smtp = new IdentityEmailOptions(section["Username"] ?? "", password, section["FromAddress"] ?? "",
            section.GetValue("TenantDailyLimit", 10));
        return new(smtp, tenants);
    }
}
