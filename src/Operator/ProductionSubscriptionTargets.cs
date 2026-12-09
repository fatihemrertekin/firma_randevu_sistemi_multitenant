using System.Data;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;
using SubscriptionOperator.Control;

namespace SubscriptionOperator;

internal sealed class ProductionSubscriptionTargets(OperatorControlDb platform, OperatorStaging profile)
{
    private const string Endpoint = "mt-production";

    internal async Task<(int Total, SubscriptionTargets.Choice[] Items)> ListAsync(string? search, int page, CancellationToken token)
    {
        await VerifyPlatformAsync(token);
        var rows = await EligibleAsync(token);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            rows = rows.Where(row => EF.Functions.ILike(row.DisplayName, "%" + term + "%") ||
                EF.Functions.ILike(row.Code, "%" + term + "%") || row.Id.ToString() == search.Trim());
        }
        var total = await rows.CountAsync(token);
        var found = await rows.OrderBy(row => row.DisplayName).ThenBy(row => row.Id)
            .Skip((page - 1) * 12).Take(12).Select(row => new SubscriptionTargets.Choice(row.Id.ToString(), row.DisplayName))
            .ToArrayAsync(token);
        return (total, found);
    }

    internal async Task<SubscriptionTarget?> FindAsync(string id, CancellationToken token)
    {
        if (!Guid.TryParseExact(id, "D", out var tenant) || tenant == Guid.Empty || tenant.ToString("D") != id)
            return null;
        await VerifyPlatformAsync(token);
        // The scoped platform transaction holds this lock through the tenant commit. Lifecycle changes take it exclusively.
        await platform.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await platform.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock_shared(70407,1)", token);
        var row = await (await EligibleAsync(token)).SingleOrDefaultAsync(item => item.Id == tenant, token);
        if (row is null) return null;
        var database = "firma_randevu_mt_tenant_" + tenant.ToString("N");
        if (row.DatabaseName != database || row.RuntimeSecretReference != "mt07-" + tenant.ToString("N") ||
            row.Revision <= 0 || row.Provisioning == Guid.Empty || row.Schema != ProductionRuntime.SubscriptionSchema)
            throw new InvalidOperationException("Mali hedef kanıtı uyuşmuyor.");
        return new SubscriptionTarget(id, row.DisplayName, row.Status, row.Revision, cancellation =>
            ProductionRuntime.OpenSubscriptionDatabaseAsync(profile.ProductionPlatformAddress!, tenant, row.Provisioning, cancellation));
    }

    private async Task<IQueryable<Placement>> EligibleAsync(CancellationToken token)
    {
        var lifecycle = await OperatorLifecycle.AvailableAsync(platform, token);
        const string select = """
        SELECT i."Id", i."Code", i."DisplayName", i."Status", i."DatabaseName", i."RuntimeSecretReference",
            i."ObservedSchemaVersion" AS "Schema", i."RoutingRevision" AS "Revision", p."ProvisioningOperation" AS "Provisioning"
        FROM control."Installations" i
        JOIN control."Servers" s ON s."Id" = i."ServerId"
        JOIN
        """;
        const string filter = """
         p ON p."TenantId" = i."Id"
        WHERE i."RoutingMode" = 'CentralPath' AND s."PostgresEndpointReference" = {0}
          AND (SELECT count(*) FROM control."Servers" WHERE "PostgresEndpointReference" = {0}) = 1
        """;
        const string active = select + " " + """control."ProductRoutingTargets" """ + " " + filter;
        const string activeAndSuspended = select + " " + """
            (SELECT "TenantId","ProvisioningOperation" FROM control."ProductRoutingTargets"
            UNION ALL SELECT "TenantId","ProvisioningOperation" FROM control."SuspendedFinanceTargets")
            """ + " " + filter;
        return platform.Database.SqlQueryRaw<Placement>(lifecycle ? activeAndSuspended : active, Endpoint);
    }

    private async Task VerifyPlatformAsync(CancellationToken token)
    {
        if (!await platform.VerifyTargetAsync(ProductionRuntime.PlatformMarker, token, profile.ProductionPlatformAddress))
            throw new InvalidOperationException("Mali platform hedefi doğrulanamadı.");
    }

    private sealed record Placement(Guid Id, string Code, string DisplayName, string Status, string DatabaseName,
        string RuntimeSecretReference, string Schema, long Revision, Guid Provisioning);
}
