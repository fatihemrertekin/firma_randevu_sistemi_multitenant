using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace SubscriptionOperator.Control;

internal static class OperatorLifecycle
{
    internal sealed record Change(Guid OperationId, Guid Version, string? Reason, bool Confirmed);
    internal sealed record Event(Guid OperationId, Guid OperatorId, string Outcome, string Reason, DateTimeOffset OccurredAt);

    internal static Task<bool> AvailableAsync(OperatorControlDb db, CancellationToken token) => db.Database.SqlQueryRaw<bool>("""
        SELECT to_regclass('control."LifecycleEvents"') IS NOT NULL AS "Value"
        """).SingleAsync(token);

    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/installations/{id:guid}/lifecycle", ReadAsync);
        group.MapPost("/installations/{id:guid}/lifecycle/suspend", (Guid id, Change change, HttpContext http,
            OperatorControlDb db, OperatorStaging profile, CancellationToken token) =>
            MoveAsync(id, change, http, db, profile, false, token));
        group.MapPost("/installations/{id:guid}/lifecycle/reactivate", (Guid id, Change change, HttpContext http,
            OperatorControlDb db, OperatorStaging profile, CancellationToken token) =>
            MoveAsync(id, change, http, db, profile, true, token));
    }

    private static IQueryable<Event> Events(OperatorControlDb db, Guid id) => db.Database.SqlQuery<Event>($"""
        SELECT "OperationId","OperatorId","Outcome","Reason","OccurredAt" FROM control."LifecycleEvents"
        WHERE "InstallationId"={id}
        """);

    private static async Task<IResult> ReadAsync(Guid id, OperatorControlDb db, CancellationToken token)
    {
        if (!await AvailableAsync(db, token)) return Results.NotFound();
        var installation = await db.Installations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, token);
        if (installation is null) return Results.NotFound();
        var events = await Events(db, id).OrderByDescending(row => row.OccurredAt).Take(20).ToArrayAsync(token);
        return Results.Ok(new { installation.Status, installation.Version, events });
    }

    private static async Task<IResult> MoveAsync(Guid id, Change change, HttpContext http, OperatorControlDb db,
        OperatorStaging profile, bool reactivate, CancellationToken token)
    {
        var reason = change.Reason?.Trim();
        if (id == Guid.Empty || !change.Confirmed || change.OperationId == Guid.Empty || change.Version == Guid.Empty ||
            reason is not { Length: >= 1 and <= 300 } || reason.Any(char.IsControl))
            return Results.BadRequest();
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor == Guid.Empty)
            return Results.Forbid();
        if (!await AvailableAsync(db, token)) return Results.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(70407,1)", token);
        var replay = await Events(db, id).AnyAsync(row => row.OperationId == change.OperationId, token);
        AppDbContext? drain = null;
        try
        {
            if (reactivate && !replay)
            {
                var provisioning = await db.Database.SqlQuery<Guid>($"""
                    SELECT p."ProvisioningOperation" AS "Value" FROM control."SuspendedFinanceTargets" p
                    JOIN control."Installations" i ON i."Id"=p."TenantId" JOIN control."Servers" s ON s."Id"=i."ServerId"
                    WHERE i."Id"={id} AND i."Version"={change.Version} AND i."ObservedSchemaVersion"={ProductionRuntime.SubscriptionSchema}
                    AND s."PostgresEndpointReference"='mt-production'
                    AND (SELECT count(*) FROM control."Servers" WHERE "PostgresEndpointReference"='mt-production')=1
                    """).SingleOrDefaultAsync(token);
                if (provisioning == Guid.Empty) return Results.Conflict();
                // Holding the same tenant gate as HTTP and workers proves an earlier admission has drained.
                drain = await ProductionRuntime.OpenSubscriptionDatabaseAsync(profile.ProductionPlatformAddress!, id, provisioning,
                    token, exclusiveAdmission: true);
            }
            var outcome = reactivate ? "Reactivated" : "Suspended";
            var applied = await db.Database.SqlQuery<bool>($"""
                SELECT control.move_business_lifecycle({id},{actor},{change.OperationId},{change.Version},{outcome},{reason}) AS "Value"
                """).SingleAsync(token);
            if (!applied) return Results.Conflict();
            await transaction.CommitAsync(token);
            // Finishing the client connection can precede PostgreSQL clearing a session lock.
            // Confirm release on the same connection before reporting that the tenant is open.
            if (drain is not null && !await drain.Database.SqlQueryRaw<bool>("""
                    SELECT pg_advisory_unlock(70808,1) AS "Value"
                    """).SingleAsync(token))
                throw new InvalidOperationException("İşletme bakım kilidinin bırakıldığı doğrulanamadı.");
            return Results.NoContent();
        }
        finally
        {
            if (drain is not null) await drain.DisposeAsync();
        }
    }
}
