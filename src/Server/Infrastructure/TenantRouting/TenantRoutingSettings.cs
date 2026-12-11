using Server.Features.WhatsApp;
using System.Net;
using System.Text.Json;
using Npgsql;

namespace Server.Infrastructure;

internal sealed class TenantRoutingSettings
{
    internal const string PlatformDatabase = "firma_randevu_mt_platform";
    internal const string RouterRole = "operator_control_router";
    public required TenantEndpoint Platform { get; init; }
    public required string PlatformPassword { get; init; }
    public required Dictionary<string, TenantEndpoint> Endpoints { get; init; }
    public required Dictionary<string, TenantCredential> Credentials { get; init; }
    internal string? ProvisionedCredentialsDirectory { get; set; }
    internal string ProvisionedEndpointReference { get; init; } = ProvisionedTenantCredential.LocalEndpoint;
    internal Guid ProvisionedServerId { get; init; } = ProvisionedTenantCredential.LocalServerId;
    internal bool ManagementMode { get; set; }
    internal bool RunDeliveryWorkers { get; init; } = true;
    internal TenantPerformance Performance { get; set; } = TenantPerformance.Disabled;
    internal bool BatchPlatformProof { get; init; }
    internal Func<bool>? PlatformPoolInputsCurrent { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal SyntheticWhatsAppProfile? SyntheticWhatsApp { get; init; }

    internal TenantCredential? ResolveCredential(Guid tenantId, string reference)
    {
        if (!reference.StartsWith("mt07-", StringComparison.Ordinal))
            return Credentials.GetValueOrDefault(reference);
        if (ProvisionedCredentialsDirectory is not { } directory || reference != $"mt07-{tenantId:N}")
            return null;
        return ProvisionedTenantCredential.Read(directory, tenantId, ProvisionedEndpointReference);
    }

    internal static TenantRoutingSettings Load(string path) =>
        JsonSerializer.Deserialize<TenantRoutingSettings>(File.ReadAllText(path))
        ?? throw new InvalidOperationException("MT04A yerel profili geçersiz.");

    internal static void RejectInheritedPostgresSettings()
    {
        var names = new[] { "PGOPTIONS", "PGSERVICE", "PGSERVICEFILE", "PGHOST", "PGHOSTADDR", "PGPORT",
            "PGDATABASE", "PGUSER", "PGPASSWORD", "PGPASSFILE", "PGSSLMODE", "PGSSLCERT", "PGSSLKEY",
            "PGSSLROOTCERT", "PGGSSENCMODE", "PGCHANNELBINDING" };
        if (names.Any(name => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))))
            throw new InvalidOperationException("MT04A PostgreSQL ayarlarını süreç ortamından devralamaz.");
    }
}

internal sealed class TenantEndpoint
{
    public required int LoopbackPort { get; init; }
    public required string ServerAddress { get; init; }
    internal string? TlsHost { get; init; }
    internal string? RootCertificate { get; init; }
    internal string PlatformMarker { get; init; } = "firma-randevu-mt-platform";
    private (int Maximum, int IdleSeconds)? BenchmarkPool { get; init; }
    internal bool UsesBenchmarkPool => BenchmarkPool is not null;

    internal TenantEndpoint WithBenchmarkPool(bool variantB) => new()
    {
        LoopbackPort = LoopbackPort,
        ServerAddress = ServerAddress,
        BenchmarkPool = variantB ? (4, 60) : (2, 30)
    };

    internal NpgsqlConnection Openable(string database, string role, string password)
        => new(ConnectionSettings(database, role, password).ConnectionString);

    internal NpgsqlConnectionStringBuilder ConnectionSettings(string database, string role, string password)
    {
        if (LoopbackPort is < 1 or > 65535 || !IPAddress.TryParse(ServerAddress, out var address)
            || address.IsIPv4MappedToIPv6 || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || password.Length != 64 || !password.All(char.IsAsciiHexDigitLower))
            throw new TenantTargetException();

        TenantRoutingSettings.RejectInheritedPostgresSettings();
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = TlsHost ?? "127.0.0.1",
            Port = LoopbackPort,
            Database = database,
            Username = role,
            Password = password,
            SslMode = TlsHost is null ? SslMode.Disable : SslMode.VerifyFull,
            RootCertificate = RootCertificate,
            Pooling = false,
            Timeout = 3,
            CommandTimeout = 5,
            IncludeErrorDetail = false,
            ApplicationName = "firma-randevu-mt04a"
        };
        // Only the in-process benchmark can opt in. The local routing profile cannot set these values.
        if (BenchmarkPool is { } pool)
        {
            settings.Pooling = true;
            settings.MinPoolSize = 0;
            settings.MaxPoolSize = pool.Maximum;
            settings.ConnectionIdleLifetime = pool.IdleSeconds;
            settings.ConnectionPruningInterval = 10;
            settings.NoResetOnClose = false;
        }
        settings["GSS Encryption Mode"] = "Disable";
        return settings;
    }
}

internal sealed class TenantCredential
{
    public required Guid TenantId { get; init; }
    public required string Database { get; init; }
    public required string Role { get; init; }
    public required string Password { get; init; }
    public required string EndpointReference { get; init; }
}

internal sealed class TenantTargetException : Exception;
