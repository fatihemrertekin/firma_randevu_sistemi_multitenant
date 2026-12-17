using System.Data;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Npgsql;
using Server.Features.WhatsApp;

namespace Server.Infrastructure;

internal sealed class TenantResolver(TenantRoutingSettings settings, TenantPlatformConnections platform,
    IHostApplicationLifetime? lifetime = null) : ICentralWhatsAppDatabase
{
    private static readonly Regex DatabaseFormat = new("^firma_randevu_mt_tenant_[a-z0-9_]{1,32}$", RegexOptions.NonBacktracking);
    private static readonly Regex RoleFormat = new("^mt04_runtime_[a-z0-9_]{1,32}$", RegexOptions.NonBacktracking);
    private readonly SemaphoreSlim requests = new(8, 8);
    private readonly SemaphoreSlim pending = new(32, 32);
    private readonly SemaphoreSlim platformSlots = new(2, 2);
    private readonly TenantResources<ConcurrencyLimiter> tenantSlots = new(_ => new ConcurrencyLimiter(new()
    {
        PermitLimit = 4,
        QueueLimit = 4,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst
    }));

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
        var requestAborted = http.RequestAborted;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, lifetime?.ApplicationStopping ?? default);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        try
        {
            http.RequestAborted = token;
            var product = TenantManagementEndpoints.RequiresVerification(http);
            var ownerAccess = http.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>() == TenantManagementEndpoints.OwnerAccess;
            if (!await ExecuteAsync(http.RequestServices, surface.Value, slug!, product, null,
                _ => next(http), token, ownerAccess))
                http.Response.StatusCode = 404;
        }
        catch (Exception error) when (!http.Response.HasStarted && IsUnavailable(error, requestAborted))
        {
            http.Response.StatusCode = 503;
        }
        finally { http.RequestAborted = requestAborted; }
    }

    internal async Task<bool> ExecuteAsync(IServiceProvider services, TenantSurface surface, string slug, bool product,
        Guid? expectedTenant, Func<CancellationToken, Task> action, CancellationToken token, bool ownerAccess = false)
    {
        var entered = false;
        RateLimitLease? tenantLease = null;
        var scope = services.GetRequiredService<TenantRequest>();
        if (!pending.Wait(0, token))
        {
            settings.Performance.Record("admission.rejected.pending", 0);
            throw new TenantTargetException();
        }
        try
        {
            var target = await ReadAsync(slug, token, product, ownerAccess);
            if (target is null) return false;
            if (expectedTenant is not null && target.Id != expectedTenant ||
                (product || ownerAccess) && (target.Provisioning is null || target.Provisioning == Guid.Empty) ||
                target.Id == Guid.Empty || !settings.Endpoints.TryGetValue(target.EndpointReference, out var destination) ||
                settings.ResolveCredential(target.Id, target.SecretReference) is not { } access ||
                access.TenantId != target.Id || access.Database != target.Database || access.EndpointReference != target.EndpointReference ||
                !DatabaseFormat.IsMatch(target.Database) || target.ServerId == Guid.Empty ||
                (target.SecretReference.StartsWith("mt07-", StringComparison.Ordinal)
                    ? target.Database != ProvisionedTenantCredential.Database(target.Id) ||
                      access.Role != ProvisionedTenantCredential.Runtime(target.Id) || target.ServerId != settings.ProvisionedServerId
                    : !RoleFormat.IsMatch(access.Role)) ||
                target.Revision < 1 || target.Schema != TenantDatabaseVerification.TenantMigrations.LastOrDefault())
                throw new TenantTargetException();
            var tenantSlot = tenantSlots.For(target.Id);
            var waited = false;
            using (settings.Performance.Measure("admission.tenant"))
            {
                tenantLease = tenantSlot.AttemptAcquire();
                if (!tenantLease.IsAcquired)
                {
                    tenantLease.Dispose();
                    waited = true;
                    tenantLease = await tenantSlot.AcquireAsync(cancellationToken: token);
                }
            }
            if (!tenantLease.IsAcquired)
            {
                settings.Performance.Record("admission.rejected.tenant", 0);
                throw new TenantTargetException();
            }
            using (settings.Performance.Measure("admission.global"))
            {
                if (!requests.Wait(0, token))
                {
                    waited = true;
                    await requests.WaitAsync(token);
                }
            }
            entered = true;
            pending.Release();

            if (waited)
            {
                using var timing = settings.Performance.Measure("routing.before_bind");
                await ConfirmRoutingAsync(token);
            }
            await scope.BindAsync(new TenantRoute(surface, slug, target.Id, target.Revision, target.SessionEpoch,
                target.Provisioning, target.OwnerRecovery), destination, access, token,
                async cancellation =>
                {
                    using var timing = settings.Performance.Measure("routing.revalidate");
                    await ConfirmRoutingAsync(cancellation);
                }, target.Provisioning);
            token.ThrowIfCancellationRequested();
            await action(token);
            return true;

            async Task ConfirmRoutingAsync(CancellationToken cancellation)
            {
                if (await ReadAsync(slug, cancellation, product, ownerAccess) != target ||
                    settings.ResolveCredential(target.Id, target.SecretReference) is not { } current ||
                    current.TenantId != access.TenantId || current.Database != access.Database ||
                    current.EndpointReference != access.EndpointReference || current.Role != access.Role ||
                    current.Password != access.Password)
                    throw new TenantTargetException();
            }
        }
        finally
        {
            try { await scope.DisposeAsync(); }
            finally
            {
                if (entered) requests.Release();
                else pending.Release();
                tenantLease?.Dispose();
            }
        }
    }

    internal async Task<bool> ReserveOwnerSmtpAttemptAsync(CancellationToken token)
    {
        await using var lease = await OpenPlatformAsync(token);
        var connection = lease.Connection;
        await TenantDatabaseVerification.VerifyAsync(connection, settings.Platform, TenantRoutingSettings.PlatformDatabase,
            TenantRoutingSettings.RouterRole, null, token, productPlatform: true, performance: settings.Performance);
        await using var command = new NpgsqlCommand("SELECT control.reserve_owner_smtp_attempt()", connection);
        var reserved = await command.ExecuteScalarAsync(token) is true;
        platform.EnsureCurrent();
        return reserved;
    }

    async Task<T> ICentralWhatsAppDatabase.ExecuteAsync<T>(Func<NpgsqlConnection, CancellationToken, Task<T>> action, CancellationToken token)
    {
        await using var lease = await OpenPlatformAsync(token);
        var connection = lease.Connection;
        await TenantDatabaseVerification.VerifyAsync(connection, settings.Platform, TenantRoutingSettings.PlatformDatabase,
            TenantRoutingSettings.RouterRole, null, token, productPlatform: true, performance: settings.Performance);
        var result = await action(connection, token);
        platform.EnsureCurrent();
        return result;
    }

    internal Task<string?> FindCentralWhatsAppSlugAsync(Guid tenant, CancellationToken token) =>
        ((ICentralWhatsAppDatabase)this).ExecuteAsync<string?>(async (connection, cancellation) =>
        {
            await using var command = new NpgsqlCommand("""
                SELECT "Slug" FROM control."RoutingTargets" r WHERE r."TenantId"=$1
                    AND EXISTS (SELECT FROM control."ProductRoutingTargets" p WHERE p."TenantId"=r."TenantId")
                """, connection);
            command.Parameters.AddWithValue(tenant);
            return await command.ExecuteScalarAsync(cancellation) as string;
        }, token);

    internal async Task<(Guid Id, string Slug)[]> DiscoverAsync(Guid after, CancellationToken token)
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

    internal static bool IsUnavailable(Exception exception, CancellationToken requestAborted) =>
        exception is TenantTargetException or NpgsqlException or TimeoutException ||
        exception is OperationCanceledException && !requestAborted.IsCancellationRequested;

    private async Task<Target?> ReadAsync(string? slug, CancellationToken token, bool product = false, bool ownerAccess = false)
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
        // CSRF probes need the same cookie purpose as product requests, even though they do not require a product proof.
        var readiness = ownerAccess
            ? """
                r."ProvisioningOperation", COALESCE((to_jsonb(p)->>'SessionEpoch')::bigint,0), r."Recovery"
                FROM control."OwnerAccessTargets" r LEFT JOIN control."ProductRoutingTargets" p ON p."TenantId" = r."TenantId"
                """
            : product || settings.ProvisionedEndpointReference == ProductionRuntime.EndpointReference
            ? (product ? """p."ProvisioningOperation",""" : "NULL::uuid,") + """
                COALESCE((to_jsonb(p)->>'SessionEpoch')::bigint,0), false FROM control."RoutingTargets" r
                LEFT JOIN control."ProductRoutingTargets" p ON p."TenantId" = r."TenantId"
                """
            : """NULL::uuid, 0::bigint, false FROM control."RoutingTargets" r""";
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
            reader.GetString(4), reader.GetString(5), reader.GetInt64(6), reader.IsDBNull(7) ? null : reader.GetGuid(7),
            reader.GetInt64(8), reader.GetBoolean(9));
        if (await reader.ReadAsync(token)) throw new TenantTargetException();
        platform.EnsureCurrent();
        return target;
    }

    private async Task<PlatformLease> OpenPlatformAsync(CancellationToken token)
    {
        using (settings.Performance.Measure("admission.platform"))
            await platformSlots.WaitAsync(token);
        try { return await OpenPlatformConnectionAsync(token); }
        catch
        {
            platformSlots.Release();
            throw;
        }
    }

    private async Task<PlatformLease> OpenPlatformConnectionAsync(CancellationToken token)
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
            return new(connection, settings.Performance, platformSlots);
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

    private readonly record struct PlatformLease(NpgsqlConnection Connection, TenantPerformance Performance,
        SemaphoreSlim Slots) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                using var timing = Performance.Measure("platform.close");
                await Connection.DisposeAsync();
            }
            finally { Slots.Release(); }
        }
    }

    internal async Task<IResult> ReadinessAsync(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, lifetime?.ApplicationStopping ?? default);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var entered = false;
        try
        {
            if (!pending.Wait(0, deadline.Token)) return Results.StatusCode(503);
            entered = true;
            await ReadAsync(null, deadline.Token, settings.ManagementMode);
            return Results.Ok();
        }
        catch (Exception error) when (IsUnavailable(error, http.RequestAborted)) { return Results.StatusCode(503); }
        finally { if (entered) pending.Release(); }
    }

    private sealed record Target(Guid Id, Guid ServerId, string EndpointReference, string Database, string SecretReference,
        string Schema, long Revision, Guid? Provisioning, long SessionEpoch, bool OwnerRecovery);
}
