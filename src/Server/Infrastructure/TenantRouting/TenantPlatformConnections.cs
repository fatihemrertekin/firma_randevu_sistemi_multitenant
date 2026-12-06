using Npgsql;

namespace Server.Infrastructure;

// One process-owned pool can be bound to the staging platform router only.
internal sealed class TenantPlatformConnections : IDisposable
{
    private readonly TenantRoutingSettings settings;
    private readonly object sync = new();
    private NpgsqlDataSource? pool;

    public TenantPlatformConnections(TenantRoutingSettings settings)
    {
        this.settings = settings;
        if (settings.PlatformPoolInputsCurrent is null) return;

        var connection = settings.Platform.ConnectionSettings(TenantRoutingSettings.PlatformDatabase,
            TenantRoutingSettings.RouterRole, settings.PlatformPassword);
        if (connection.SslMode != SslMode.VerifyFull || string.IsNullOrEmpty(connection.RootCertificate)
            || !settings.PlatformPoolInputsCurrent()) throw new TenantTargetException();

        connection.Pooling = true;
        connection.MinPoolSize = 0;
        connection.MaxPoolSize = 2;
        connection.ConnectionIdleLifetime = 30;
        connection.ConnectionPruningInterval = 5;
        connection.NoResetOnClose = false;
        pool = new NpgsqlDataSourceBuilder(connection.ConnectionString) { Name = "firma.platform.router" }.Build();
    }

    internal NpgsqlConnection CreateConnection()
    {
        if (settings.PlatformPoolInputsCurrent is null)
            return settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase,
                TenantRoutingSettings.RouterRole, settings.PlatformPassword);

        lock (sync)
        {
            EnsureCurrent();
            return (pool ?? throw new TenantTargetException()).CreateConnection();
        }
    }

    internal void EnsureCurrent()
    {
        if (settings.PlatformPoolInputsCurrent is not { } inputsCurrent) return;
        lock (sync)
        {
            if (pool is null) throw new TenantTargetException();
            if (inputsCurrent()) return;
            Dispose();
            throw new TenantTargetException();
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            var retired = pool;
            pool = null;
            retired?.Dispose();
        }
    }
}
