using System.Net;
using System.Security.Cryptography.X509Certificates;
using Npgsql;
using Server.Infrastructure;

namespace SubscriptionOperator;

internal sealed record OperatorStaging(IPAddress Proxy, X509Certificate2 Certificate, IPAddress? ProductionPlatformAddress = null)
{
    internal bool Production => ProductionPlatformAddress is not null;
    internal static OperatorStaging? Configure(WebApplicationBuilder builder, string[] args)
    {
        var config = builder.Configuration;
        var enabled = config.GetValue<bool>("Operator:StagingEnabled");
        var mode = config["Operator:Mode"];
        if (mode is not null || config.GetSection("MultiTenantProduction").Exists())
        {
            if (mode != ProductionRuntime.Mode || enabled ||
                config.GetSection("Operator:Coolify").Exists() || config.GetSection("Operator:CoolifySecrets").Exists() ||
                config.GetSection("SubscriptionTarget").Exists() || config.GetSection("SubscriptionTargets").Exists() ||
                config["Operator:TrustedProxy"] is not null || config["Operator:KeysDirectory"] is not null ||
                config["Operator:InstanceId"] is not null || config["Operator:PlatformInstanceId"] is not null)
                throw new InvalidOperationException("MT production Operatörü ayrı ve açık çalışma profili gerektirir.");
            var productionProxy = ProductionRuntime.Validate(builder, args);
            if (!IPAddress.TryParse(config["MultiTenantProduction:DatabaseAddress"], out var platformAddress) ||
                !IPAddress.TryParse(config["MultiTenantProduction:IdentityAddress"], out var identityAddress) ||
                !ReverseProxyExtensions.IsStagingPrivateAddress(platformAddress) ||
                !ReverseProxyExtensions.IsStagingPrivateAddress(identityAddress) ||
                platformAddress.Equals(identityAddress) || platformAddress.Equals(productionProxy) ||
                identityAddress.Equals(productionProxy))
                throw new InvalidOperationException("MT production Operatörü ayrı ve doğrulanmış DB adresleri gerektirir.");
            if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("MT production yalnız Linux ortamında çalışır.");
            var productionRoot = ProductionRuntime.ConfigurationRoot;
            var productionCa = StagingFiles.PrivateFile(productionRoot, "postgres-ca.crt");
            using var productionCaCertificate = X509Certificate2.CreateFromPem(File.ReadAllText(productionCa));
            config["AllowedHosts"] = ProductionRuntime.OperatorHost;
            config["Operator:KeysDirectory"] = ProductionRuntime.KeysRoot;
            config["Operator:InstanceId"] = ProductionRuntime.OperatorMarker;
            config["Operator:PlatformInstanceId"] = ProductionRuntime.PlatformMarker;
            config["ConnectionStrings:OperatorIdentity"] = ProductionRuntime.DatabaseConnection(
                ProductionRuntime.IdentityDatabaseHost, "firma_randevu_mt_operator", "operator_identity_user",
                StagingFiles.ReadPassword(productionRoot, "identity-password"), productionCa);
            config["ConnectionStrings:OperatorControl"] = ProductionRuntime.DatabaseConnection(
                ProductionRuntime.TenantDatabaseHost, "firma_randevu_mt_platform", "operator_control_user",
                StagingFiles.ReadPassword(productionRoot, "platform-password"), productionCa);
            builder.WebHost.ConfigureKestrel(options => options.ListenAnyIP(8080));
            builder.AddTrustedReverseProxy();
            return new(productionProxy, StagingFiles.ReadProtectionCertificate(productionRoot), platformAddress);
        }
        if (!enabled && !builder.Environment.IsStaging()) return null;
        if (!enabled || !OperatingSystem.IsLinux() || !builder.Environment.IsStaging() || args.Length != 0 ||
            !config.GetValue<bool>("ReverseProxy:Enabled") ||
            !IPAddress.TryParse(config["ReverseProxy:KnownProxyIp"], out var proxy) ||
            !ReverseProxyExtensions.IsStagingPrivateAddress(proxy) ||
            !string.IsNullOrEmpty(config["Operator:TrustedProxy"]) || config.GetSection("Operator:Coolify").Exists() ||
            config.GetSection("Operator:CoolifySecrets").Exists() || config.GetSection("SubscriptionTarget").Exists() ||
            config.GetSection("SubscriptionTargets").Exists() || config.GetSection("ConnectionStrings").Exists() ||
            config.GetSection("Kestrel:Endpoints").Exists())
            throw new InvalidOperationException("STG01 Operatör Linux ve ayrı bağlantı sözleşmesi gerekli.");
        var root = StagingFiles.PrivateDirectory(config["Staging:ConfigurationDirectory"]);
        var keys = StagingFiles.PrivateDirectory(config["Operator:KeysDirectory"]);
        var ca = StagingFiles.PrivateFile(root, "postgres-ca.crt");
        using var caCertificate = X509Certificate2.CreateFromPem(File.ReadAllText(ca));
        config["AllowedHosts"] = config.GetValue<bool>("Staging:UseTestHosts")
            ? "operator-staging.firma.test" : "operator-staging.firmarandevu.com";
        config["Operator:KeysDirectory"] = keys;
        config["Operator:InstanceId"] = "firma-randevu-staging-operator";
        config["Operator:PlatformInstanceId"] = "firma-randevu-staging-platform";
        string Connection(string host, string db, string role, string secret)
        {
            if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("STG01 yalnız Linux.");
            var connection = new NpgsqlConnectionStringBuilder
            {
                Host = host,
                Port = 5432,
                Database = db,
                Username = role,
                Password = StagingFiles.ReadPassword(root, secret),
                SslMode = SslMode.VerifyFull,
                RootCertificate = ca,
                Pooling = false
            };
            connection["GSS Encryption Mode"] = "Disable";
            return connection.ConnectionString;
        }
        config["ConnectionStrings:OperatorIdentity"] = Connection("stg01-identity-db", "firma_randevu_mt_operator",
            "operator_identity_user", "identity-password");
        config["ConnectionStrings:OperatorControl"] = Connection("stg01-tenant-db", "firma_randevu_mt_platform",
            "operator_control_user", "platform-password");
        builder.WebHost.ConfigureKestrel(options => options.ListenAnyIP(8080));
        builder.AddTrustedReverseProxy();
        return new(proxy, StagingFiles.ReadProtectionCertificate(root));
    }
}
