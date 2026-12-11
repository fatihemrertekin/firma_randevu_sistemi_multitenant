using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Server.Infrastructure;

public static class ProductionRuntime
{
    public const string Mode = "MultiTenantProduction";
    public const string ConfigurationRoot = "/run/mt-production-config";
    public const string KeysRoot = "/run/mt-production-keys";
    public const string TenantDatabaseHost = "mt-production-tenant-db";
    public const string IdentityDatabaseHost = "mt-production-identity-db";
    public const string PlatformMarker = "firma-randevu-production-platform";
    public const string OperatorMarker = "firma-randevu-production-operator";
    public const string PanelHost = "panel.firmarandevu.com";
    public const string BookingHost = "randevu.firmarandevu.com";
    public const string OperatorHost = "operator.firmarandevu.com";
    internal const string EndpointReference = "mt-production";
    public static string SubscriptionSchema => TenantDatabaseVerification.TenantMigrations[^1];

    public static async Task<AppDbContext> OpenSubscriptionDatabaseAsync(IPAddress address, Guid tenant, Guid provisioning,
        CancellationToken token, bool exclusiveAdmission = false)
    {
        if (!OperatingSystem.IsLinux() || !ReverseProxyExtensions.IsStagingPrivateAddress(address) || tenant == Guid.Empty ||
            provisioning == Guid.Empty) throw new InvalidOperationException("Mali PostgreSQL hedefi doğrulanamadı.");
        var suffix = tenant.ToString("N");
        var database = "firma_randevu_mt_tenant_" + suffix;
        var role = "mt09_finance_" + suffix;
        var endpoint = new TenantEndpoint
        {
            LoopbackPort = 5432,
            ServerAddress = address.ToString(),
            TlsHost = TenantDatabaseHost,
            RootCertificate = StagingFiles.PrivateFile(ConfigurationRoot, "postgres-ca.crt")
        };
        var password = StagingFiles.ReadPassword(ConfigurationRoot, "finance-" + suffix);
        var connection = endpoint.Openable(database, role, password);
        try
        {
            await connection.OpenAsync(token);
            await TenantDatabaseVerification.VerifyAsync(connection, endpoint, database, role, tenant, token, provisioning);
            await using (var guard = new NpgsqlCommand("""
                SELECT CASE WHEN $1 THEN pg_try_advisory_lock(70808, 1) ELSE pg_try_advisory_lock_shared(70808, 1) END
                    AND has_table_privilege('public."SubscriptionPeriods"', 'SELECT')
                    AND has_table_privilege('public."SubscriptionPeriods"', 'INSERT')
                    AND has_column_privilege('public."SubscriptionPeriods"', 'Version', 'UPDATE')
                    AND has_table_privilege('public."SubscriptionPayments"', 'SELECT')
                    AND has_table_privilege('public."SubscriptionPayments"', 'INSERT')
                    AND NOT has_any_column_privilege('public."SubscriptionPayments"', 'UPDATE')
                    AND NOT EXISTS (SELECT FROM pg_attribute a
                        WHERE a.attrelid = 'public."SubscriptionPeriods"'::regclass AND a.attnum > 0
                          AND NOT a.attisdropped AND a.attname <> 'Version' AND has_column_privilege(a.attrelid, a.attnum, 'UPDATE'))
                    AND NOT EXISTS (SELECT FROM pg_class c JOIN pg_namespace s ON s.oid = c.relnamespace
                        WHERE s.nspname = 'public' AND c.relkind IN ('r','p','v','m','f') AND
                          (has_table_privilege(c.oid, 'DELETE,TRUNCATE,TRIGGER,REFERENCES,MAINTAIN') OR
                           c.relname NOT IN ('SubscriptionPeriods','SubscriptionPayments') AND
                           (has_any_column_privilege(c.oid, 'INSERT,UPDATE,REFERENCES') OR
                            c.relname <> '__EFMigrationsHistory' AND has_any_column_privilege(c.oid, 'SELECT'))))
                """, connection))
            {
                guard.Parameters.AddWithValue(exclusiveAdmission);
                if (await guard.ExecuteScalarAsync(token) is not true) throw new TenantTargetException();
            }
            return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection, contextOwnsConnection: true).Options);
        }
        catch (Exception error)
        {
            await connection.DisposeAsync();
            if (error is TenantTargetException) throw new InvalidOperationException("Mali PostgreSQL hedefi doğrulanamadı.");
            throw;
        }
    }

    public static void ObserveResponses(WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("FirmaRandevu.ProductionHttp");
        app.Use(async (context, next) =>
        {
            context.Response.OnCompleted(() =>
            {
                var status = context.Response.StatusCode;
                if (status >= 500)
                    logger.LogWarning(new EventId(12001, "HttpServerError"), "HTTP sunucu hatası {StatusCode}.", status);
                else if (status == 429)
                    logger.LogInformation(new EventId(12002, "HttpRateLimit"), "HTTP hız sınırı uygulandı.");
                return Task.CompletedTask;
            });
            await next(context);
        });
    }

    public static IPAddress Validate(WebApplicationBuilder builder, string[] args)
    {
        var config = builder.Configuration;
        if (!OperatingSystem.IsLinux() || !builder.Environment.IsProduction() || args.Length != 0 ||
            Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") is not (null or "Production") ||
            Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") is not (null or "Production") ||
            config.GetSection("Staging").Exists() || config.GetValue<bool>("Operator:StagingEnabled") ||
            config.GetSection("MultiTenantProduction").GetChildren().Any(section => section.Key is not
                ("ConfigurationDirectory" or "KeysDirectory" or "DatabaseAddress" or "IdentityAddress" or "EnablePlatformPool")) ||
            config.GetSection("ConnectionStrings").Exists() || config.GetSection("Kestrel:Endpoints").Exists() ||
            config["URLS"] is not null || config["HTTPS_PORTS"] is not null ||
            config["MultiTenantProduction:ConfigurationDirectory"] != ConfigurationRoot ||
            config["MultiTenantProduction:KeysDirectory"] != KeysRoot ||
            !config.GetValue<bool>("ReverseProxy:Enabled") ||
            !IPAddress.TryParse(config["ReverseProxy:KnownProxyIp"], out var proxy) ||
            !ReverseProxyExtensions.IsStagingPrivateAddress(proxy) ||
            config.GetValue<bool>("WhatsApp:Enabled") || config.GetValue<bool>("WhatsApp:DispatchEnabled") ||
            config.GetValue<bool>("OwnerPasswordReset:LocalEnabled") ||
            config["IdentityEmail:Mode"] is not (null or "Disabled") || config.GetSection("IdentityEmail:Smtp").Exists() ||
            config.GetValue<bool>("TenantRouting:EnableWorkers") || config.GetValue<bool>("TenantRouting:PerformanceMetrics") ||
            config.GetValue<bool>("MultiTenantProduction:EnablePlatformPool") ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_STARTUP_HOOKS")))
            throw new InvalidOperationException("MT production Linux, ayrı mount ve kapalı test/sağlayıcı seçenekleri gerektirir.");

        TenantRoutingSettings.RejectInheritedPostgresSettings();
        _ = StagingFiles.PrivateDirectory(ConfigurationRoot);
        _ = StagingFiles.PrivateDirectory(KeysRoot);
        if (Path.Exists(Path.Combine(ConfigurationRoot, TenantStaging.PlatformPoolPermit)) ||
            File.Exists(Path.Combine(ConfigurationRoot, "synthetic-whatsapp.json")))
            throw new InvalidOperationException("MT production staging izin veya sentetik sağlayıcı dosyası kabul etmez.");
        return proxy;
    }

    public static string DatabaseConnection(string host, string database, string role, string secret, string ca)
    {
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = 5432,
            Database = database,
            Username = role,
            Password = secret,
            SslMode = SslMode.VerifyFull,
            RootCertificate = ca,
            Pooling = false
        };
        connection["GSS Encryption Mode"] = "Disable";
        return connection.ConnectionString;
    }
}

internal sealed record TenantDeployment(string PanelHost, string BookingHost, IPAddress Proxy, string KeysRoot,
    System.Security.Cryptography.X509Certificates.X509Certificate2 Certificate, TenantRoutingSettings Routing,
    bool Production = false)
{
    internal static TenantDeployment LoadProduction(WebApplicationBuilder builder, string[] args)
    {
        var config = builder.Configuration;
        var proxy = ProductionRuntime.Validate(builder, args);
        if (!IPAddress.TryParse(config["MultiTenantProduction:DatabaseAddress"], out var address) ||
            !ReverseProxyExtensions.IsStagingPrivateAddress(address) || address.Equals(proxy) ||
            !config.GetValue<bool>(TenantPublicBookingEndpoints.ConfigurationKey))
            throw new InvalidOperationException("MT production ayrı PostgreSQL endpoint ve rezervasyon sözleşmesi gerektirir.");

        var root = ProductionRuntime.ConfigurationRoot;
        if (!OperatingSystem.IsLinux()) throw new InvalidOperationException("MT production yalnız Linux ortamında çalışır.");
        var serverIdPath = StagingFiles.PrivateFile(root, "server-id");
        var serverIdValue = new FileInfo(serverIdPath).Length <= 38 ? File.ReadAllText(serverIdPath).TrimEnd('\r', '\n') : "";
        if (!Guid.TryParseExact(serverIdValue, "D", out var serverId) || serverId == Guid.Empty ||
            serverIdValue != serverId.ToString("D"))
            throw new InvalidOperationException("MT production doğrulanmış sunucu kimliği gerektirir.");
        var credentials = StagingFiles.PrivateDirectory(Path.Combine(root, "credentials"));
        var ca = StagingFiles.PrivateFile(root, "postgres-ca.crt");
        using var caCertificate = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(File.ReadAllText(ca));
        var endpoint = new TenantEndpoint
        {
            LoopbackPort = 5432,
            ServerAddress = address.ToString(),
            TlsHost = ProductionRuntime.TenantDatabaseHost,
            RootCertificate = ca,
            PlatformMarker = ProductionRuntime.PlatformMarker
        };
        config["AllowedHosts"] = $"{ProductionRuntime.PanelHost};{ProductionRuntime.BookingHost}";
        return new(ProductionRuntime.PanelHost, ProductionRuntime.BookingHost, proxy, ProductionRuntime.KeysRoot,
            StagingFiles.ReadProtectionCertificate(root), new TenantRoutingSettings
            {
                Platform = endpoint,
                PlatformPassword = StagingFiles.ReadPassword(root, "platform-password"),
                Endpoints = new() { [ProductionRuntime.EndpointReference] = endpoint },
                Credentials = new(),
                ProvisionedCredentialsDirectory = credentials,
                ProvisionedEndpointReference = ProductionRuntime.EndpointReference,
                ProvisionedServerId = serverId,
                RunDeliveryWorkers = false,
                ManagementMode = true
            }, Production: true);
    }
}
