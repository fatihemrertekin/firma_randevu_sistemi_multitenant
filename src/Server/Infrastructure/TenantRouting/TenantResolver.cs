using System.Data;
using System.Text.RegularExpressions;
using Npgsql;

namespace Server.Infrastructure;

internal sealed class TenantResolver(TenantRoutingSettings settings, TenantPlatformConnections platform)
{
    private static readonly Regex DatabaseFormat = new("^firma_randevu_mt_tenant_[a-z0-9_]{1,32}$", RegexOptions.NonBacktracking);
    private static readonly Regex RoleFormat = new("^mt04_runtime_[a-z0-9_]{1,32}$", RegexOptions.NonBacktracking);
    private readonly SemaphoreSlim requests = new(8, 8);
    private readonly TenantResources<SemaphoreSlim> tenantSlots = new(_ => new SemaphoreSlim(4, 4));

    internal async Task UseAsync(HttpContext http, RequestDelegate next)
    {
        var surface = TenantRoutePath.Surface(http.Request);
        var endpointSurface = http.GetEndpoint()?.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface;
        var slug = http.Request.RouteValues["slug"] as string;
        if (surface is null ||
            (endpointSurface is not null && (surface != endpointSurface || slug is null || !TenantSlug.IsValid(slug) ||
                surface == TenantSurface.Panel && !http.Request.Path.StartsWithSegments("/isletme", StringComparison.Ordinal))))
        {
            http.Response.StatusCode = 404;
            return;
        }
        if (endpointSurface is null)
        {
            await next(http);
            return;
        }

        http.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        try
        {
            var product = TenantManagementEndpoints.RequiresVerification(http);
            if (!await ExecuteAsync(http.RequestServices, surface.Value, slug!, product, null,
                _ => next(http), token))
                http.Response.StatusCode = 404;
        }
        catch (Exception error) when (!http.Response.HasStarted && IsUnavailable(error, http.RequestAborted))
        {
            http.Response.StatusCode = 503;
        }
    }

    internal async Task<bool> ExecuteAsync(IServiceProvider services, TenantSurface surface, string slug, bool product,
        Guid? expectedTenant, Func<CancellationToken, Task> action, CancellationToken token)
    {
        var entered = false;
        SemaphoreSlim? acquiredTenantSlot = null;
        var scope = services.GetRequiredService<TenantRequest>();
        try
        {
            using (settings.Performance.Measure("admission.global"))
                await requests.WaitAsync(token);
            entered = true;
            var target = await ReadAsync(slug, token, product);
            if (target is null) return false;
            if (expectedTenant is not null && target.Id != expectedTenant ||
                product && (target.Provisioning is null || target.Provisioning == Guid.Empty) ||
                target.Id == Guid.Empty || !settings.Endpoints.TryGetValue(target.EndpointReference, out var destination) ||
                settings.ResolveCredential(target.Id, target.SecretReference) is not { } access ||
                access.TenantId != target.Id || access.Database != target.Database || access.EndpointReference != target.EndpointReference ||
                !DatabaseFormat.IsMatch(target.Database) || target.ServerId == Guid.Empty ||
                (target.SecretReference.StartsWith("mt07-", StringComparison.Ordinal)
                    ? target.Database != ProvisionedTenantCredential.Database(target.Id) ||
                      access.Role != ProvisionedTenantCredential.Runtime(target.Id) || target.ServerId != ProvisionedTenantCredential.LocalServerId
                    : !RoleFormat.IsMatch(access.Role)) ||
                target.Revision < 1 || target.Schema != TenantDatabaseVerification.TenantMigrations.LastOrDefault())
                throw new TenantTargetException();
            var tenantSlot = tenantSlots.For(target.Id);
            using (settings.Performance.Measure("admission.tenant"))
                await tenantSlot.WaitAsync(token);
            acquiredTenantSlot = tenantSlot;
            await scope.BindAsync(new TenantRoute(surface, slug, target.Id, target.Revision), destination, access, token,
                async cancellation =>
                {
                    using var timing = settings.Performance.Measure("routing.revalidate");
                    if (await ReadAsync(slug, cancellation, product) != target ||
                        settings.ResolveCredential(target.Id, target.SecretReference)?.Password != access.Password)
                        throw new TenantTargetException();
                }, target.Provisioning);
            await action(token);
            return true;
        }
        finally
        {
            try { await scope.DisposeAsync(); }
            finally
            {
                acquiredTenantSlot?.Release();
                if (entered) requests.Release();
            }
        }
    }

    internal async Task<(Guid Id, string Slug)[]> DiscoverAsync(Guid after, CancellationToken token)
    {
        using (settings.Performance.Measure("admission.global"))
            await requests.WaitAsync(token);
        try
        {
            await using var lease = await OpenPlatformAsync(token);
            var connection = lease.Connection;
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            await TenantDatabaseVerification.VerifyAsync(connection, settings.Platform, TenantRoutingSettings.PlatformDatabase,
                TenantRoutingSettings.RouterRole, null, token, productPlatform: true, performance: settings.Performance,
                batchTransaction: settings.BatchPlatformProof ? transaction : null);
            using var routing = settings.Performance.Measure("platform.routing");
            await using var command = new NpgsqlCommand("""
                SELECT r."TenantId", r."Slug"
                FROM control."RoutingTargets" r
                WHERE r."TenantId" > $1 AND EXISTS (
                    SELECT 1 FROM control."ProductRoutingTargets" p WHERE p."TenantId" = r."TenantId"
                )
                ORDER BY r."TenantId" LIMIT 8
                """, connection, transaction);
            command.Parameters.AddWithValue(after);
            await using var reader = await command.ExecuteReaderAsync(token);
            var page = new List<(Guid, string)>();
            while (await reader.ReadAsync(token)) page.Add((reader.GetGuid(0), reader.GetString(1)));
            platform.EnsureCurrent();
            return page.ToArray();
        }
        finally { requests.Release(); }
    }

    internal static bool IsUnavailable(Exception exception, CancellationToken requestAborted) =>
        exception is TenantTargetException or NpgsqlException or TimeoutException ||
        exception is OperationCanceledException && !requestAborted.IsCancellationRequested;

    private async Task<Target?> ReadAsync(string? slug, CancellationToken token, bool product = false)
    {
        await using var lease = await OpenPlatformAsync(token);
        var connection = lease.Connection;
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await TenantDatabaseVerification.VerifyAsync(connection, settings.Platform, TenantRoutingSettings.PlatformDatabase,
            TenantRoutingSettings.RouterRole, null, token, productPlatform: settings.ManagementMode,
            performance: settings.Performance, batchTransaction: settings.BatchPlatformProof ? transaction : null);
        const string routingSql = """
            SELECT r."TenantId", r."ServerId", r."PostgresEndpointReference", r."DatabaseName", r."RuntimeSecretReference",
                r."ObservedSchemaVersion", r."RoutingRevision",
            """;
        var readiness = product
            ? """
               p."ProvisioningOperation" FROM control."RoutingTargets" r
               LEFT JOIN control."ProductRoutingTargets" p ON p."TenantId" = r."TenantId"
               """
            : """NULL::uuid FROM control."RoutingTargets" r""";
        using var timing = settings.Performance.Measure("platform.routing");
        await using var command = new NpgsqlCommand(routingSql + "\n" + readiness +
            """ WHERE $1 IS NULL OR r."Slug" = $1 LIMIT 2""", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = (object?)slug ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token) || slug is null)
        {
            platform.EnsureCurrent();
            return null;
        }
        var target = new Target(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetString(5), reader.GetInt64(6), reader.IsDBNull(7) ? null : reader.GetGuid(7));
        if (await reader.ReadAsync(token)) throw new TenantTargetException();
        platform.EnsureCurrent();
        return target;
    }

    private async Task<PlatformLease> OpenPlatformAsync(CancellationToken token)
    {
        using var acquisition = settings.Performance.Measure("platform.acquire");
        var connection = platform.CreateConnection();
        try
        {
            if (settings.PlatformPoolInputsCurrent is null && !settings.Platform.UsesBenchmarkPool)
            {
                using var physical = settings.Performance.Measure("platform.physical_open");
                await connection.OpenAsync(token);
            }
            else await connection.OpenAsync(token);
            platform.EnsureCurrent();
            return new(connection, settings.Performance);
        }
        catch (ObjectDisposedException) when (settings.PlatformPoolInputsCurrent is not null)
        {
            await connection.DisposeAsync();
            throw new TenantTargetException();
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private readonly record struct PlatformLease(NpgsqlConnection Connection, TenantPerformance Performance) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            using var timing = Performance.Measure("platform.close");
            await Connection.DisposeAsync();
        }
    }

    internal async Task<IResult> ReadinessAsync(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        if (!await requests.WaitAsync(0, deadline.Token)) return Results.StatusCode(503);
        try { await ReadAsync(null, deadline.Token, settings.ManagementMode); return Results.Ok(); }
        catch (Exception error) when (IsUnavailable(error, http.RequestAborted)) { return Results.StatusCode(503); }
        finally { requests.Release(); }
    }

    private sealed record Target(Guid Id, Guid ServerId, string EndpointReference, string Database, string SecretReference,
        string Schema, long Revision, Guid? Provisioning);
}
