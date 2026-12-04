using System.Net;
using System.Security.Cryptography.X509Certificates;
using Npgsql;
using Server.Infrastructure;

namespace SubscriptionOperator;

internal sealed record OperatorStaging(IPAddress Proxy, X509Certificate2 Certificate)
{
    internal static OperatorStaging? Configure(WebApplicationBuilder builder, string[] args)
    {
        var config = builder.Configuration;
        var enabled = config.GetValue<bool>("Operator:StagingEnabled");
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
