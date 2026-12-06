using System.Net;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Server.Features.WhatsApp;
using Server.Features.Identity;

namespace Server.Infrastructure;

internal sealed record TenantStaging(string PanelHost, string BookingHost, IPAddress Proxy, string KeysRoot,
    X509Certificate2 Certificate, TenantRoutingSettings Routing)
{
    internal const string Mode = "Staging";
    internal const string PlatformMarker = "firma-randevu-staging-platform";
    internal const string ExperimentKey = "Staging:PerformanceExperiment";

    internal static TenantStaging Load(WebApplicationBuilder builder)
    {
        if (!OperatingSystem.IsLinux() || !builder.Environment.IsStaging())
            throw new InvalidOperationException("STG01 yalnız Linux Staging ortamında çalışır.");
        var configuration = builder.Configuration;
        var local = configuration.GetValue<bool>("Staging:UseTestHosts");
        var experiment = configuration[ExperimentKey];
        if (!string.IsNullOrEmpty(experiment) && (!local || experiment is not ("Batch" or "PlatformPool" or "Combined")))
            throw new InvalidOperationException("Performans deneyi yalnız sentetik Linux test hostlarında çalışır.");
        var panel = local ? "panel-staging.firma.test" : "panel-staging.firmarandevu.com";
        var booking = local ? "randevu-staging.firma.test" : "randevu-staging.firmarandevu.com";
        if (!IPAddress.TryParse(configuration["ReverseProxy:KnownProxyIp"], out var proxy) || !ReverseProxyExtensions.IsStagingPrivateAddress(proxy) ||
            !configuration.GetValue<bool>("ReverseProxy:Enabled") ||
            !IPAddress.TryParse(configuration["Staging:DatabaseAddress"], out var address) || !ReverseProxyExtensions.IsStagingPrivateAddress(address) ||
            proxy.Equals(address) ||
            configuration.GetValue<bool>("WhatsApp:Enabled") || configuration.GetValue<bool>("WhatsApp:DispatchEnabled") ||
            configuration.GetValue<bool>("OwnerPasswordReset:LocalEnabled") ||
            configuration["IdentityEmail:Mode"] is not (null or "Disabled") ||
            !string.IsNullOrEmpty(configuration["IdentityEmail:Smtp:Host"]))
            throw new InvalidOperationException("STG01 ağ ve sentetik sağlayıcı sözleşmesi geçersiz.");

        var root = StagingFiles.PrivateDirectory(configuration["Staging:ConfigurationDirectory"]);
        var keys = StagingFiles.PrivateDirectory(configuration["Staging:KeysDirectory"]);
        var credentials = Path.Combine(root, "credentials");
        ProvisionedTenantCredential.CheckPrivateDirectory(credentials);
        var password = StagingFiles.ReadPassword(root, "platform-password");
        var ca = StagingFiles.PrivateFile(root, "postgres-ca.crt");
        using var caCertificate = X509Certificate2.CreateFromPem(File.ReadAllText(ca));
        var synthetic = configuration.GetValue<bool>(TenantWorkers.ConfigurationKey) &&
            File.Exists(Path.Combine(root, "synthetic-whatsapp.json"))
            ? JsonSerializer.Deserialize<SyntheticWhatsAppProfile>(
                File.ReadAllText(StagingFiles.PrivateFile(root, "synthetic-whatsapp.json")))
            : null;
        var certificate = StagingFiles.ReadProtectionCertificate(root);
        var endpoint = new TenantEndpoint
        {
            LoopbackPort = 5432,
            ServerAddress = address.ToString(),
            TlsHost = "stg01-tenant-db",
            RootCertificate = ca,
            PlatformMarker = PlatformMarker
        };
        configuration["AllowedHosts"] = $"{panel};{booking}";
        return new(panel, booking, proxy, keys, certificate, new TenantRoutingSettings
        {
            Platform = endpoint,
            PlatformPassword = password,
            Endpoints = new() { [ProvisionedTenantCredential.LocalEndpoint] = endpoint },
            Credentials = new(),
            SyntheticWhatsApp = synthetic,
            ProvisionedCredentialsDirectory = credentials,
            BatchPlatformProof = experiment is "Batch" or "Combined",
            PlatformPoolInputsCurrent = experiment is "PlatformPool" or "Combined"
                ? PinPlatformInputs(configuration, root, ca, password) : null,
            ManagementMode = true
        });
    }

    [SupportedOSPlatform("linux")]
    private static Func<bool> PinPlatformInputs(IConfiguration configuration, string root, string ca, string password)
    {
        var expectedCa = ReadCertificateHash(ca);
        var address = configuration["Staging:DatabaseAddress"];
        var experiment = configuration[ExperimentKey];
        return () =>
        {
            try
            {
                return configuration["Staging:ConfigurationDirectory"] == root &&
                    configuration["Staging:DatabaseAddress"] == address && configuration[ExperimentKey] == experiment &&
                    configuration.GetValue<bool>("Staging:UseTestHosts") &&
                    StagingFiles.PrivateDirectory(root) == root &&
                    StagingFiles.ReadPassword(root, "platform-password") == password &&
                    CryptographicOperations.FixedTimeEquals(expectedCa,
                        ReadCertificateHash(StagingFiles.PrivateFile(root, "postgres-ca.crt")));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return false;
            }
        };
    }

    private static byte[] ReadCertificateHash(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is < 1 or > 65_536) throw new InvalidOperationException("STG01 PostgreSQL CA boyutu geçersiz.");
        return SHA256.HashData(file);
    }
}
