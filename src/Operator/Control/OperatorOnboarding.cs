using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace SubscriptionOperator.Control;

internal static class OperatorOnboarding
{
    internal sealed record Request(Guid OperationId, Guid Version);
    internal sealed record RecoveryRequest(Guid OperationId, Guid Version, bool VerifiedRecipient);
    private sealed record RecoveryApproval(Guid OperatorId, string CorrelationId, Guid InstallationId);
    internal sealed record Entry(Guid OperatorId, string Outcome, DateTimeOffset OccurredAt, string CorrelationId);

    internal static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/installations/{id:guid}/onboarding", ReadAsync);
        group.MapPost("/installations/{id:guid}/onboarding/provision", (Guid id, Request request, HttpContext http,
            OperatorControlDb db, TimeProvider clock, CancellationToken token) => RequestAsync(id, request, http, db, clock, false, token));
        group.MapPost("/installations/{id:guid}/onboarding/activate", (Guid id, Request request, HttpContext http,
            OperatorControlDb db, TimeProvider clock, CancellationToken token) => RequestAsync(id, request, http, db, clock, true, token));
        group.MapPost("/installations/{id:guid}/onboarding/owner-recovery", ApproveRecoveryAsync);
    }

    private static async Task<IResult> ApproveRecoveryAsync(Guid id, RecoveryRequest request, HttpContext http,
        OperatorControlDb db, TimeProvider clock, CancellationToken token)
    {
        if (id == Guid.Empty || request.OperationId == Guid.Empty || request.Version == Guid.Empty || !request.VerifiedRecipient)
            return Results.BadRequest();
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor == Guid.Empty)
            return Results.Forbid();

        var operation = request.OperationId.ToString("N");
        var correlation = operation + request.Version.ToString("N");
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(70407,1)", token);
        var verified = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM control."OwnerAccessTargets" a JOIN control."Installations" i ON i."Id"=a."TenantId"
                WHERE a."TenantId"={id} AND a."Recovery" AND i."Version"={request.Version}) AS "Value"
            """).SingleAsync(token);
        if (!verified) return Results.Conflict();
        var prior = await db.Database.SqlQuery<RecoveryApproval>($"""
            SELECT "OperatorId","CorrelationId","InstallationId"
            FROM control."OwnerRecoveryApprovals" WHERE left("CorrelationId",32)={operation}
            """).SingleOrDefaultAsync(token);
        if (prior is not null)
            return prior.InstallationId == id && prior.OperatorId == actor && prior.CorrelationId == correlation
                ? Results.Accepted() : Results.Conflict();
        db.OperationAuditLogs.Add(new OperationAudit
        {
            Id = Guid.NewGuid(),
            InstallationId = id,
            OperatorId = actor,
            Operation = "MT09EOwner",
            Outcome = "Recover",
            CorrelationId = correlation,
            OccurredAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Accepted();
    }

    private static IQueryable<Entry> Entries(OperatorControlDb db, Guid id) => db.Database.SqlQuery<Entry>($"""
        SELECT "OperatorId","Outcome","OccurredAt","CorrelationId" FROM control."OnboardingHistory" WHERE "InstallationId"={id}
        """);

    private static async Task<IResult> ReadAsync(Guid id, OperatorControlDb db, CancellationToken token)
    {
        var installation = await db.Installations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, token);
        if (installation is null) return Results.NotFound();
        var events = await Entries(db, id).OrderByDescending(row => row.OccurredAt).Take(32).ToArrayAsync(token);
        var status = installation.Status == "Provisioning" && events.Any(row => row.Outcome == "Prepared")
            ? "ReadyForActivation" : installation.Status;
        return Results.Ok(new { status, installation.Version, installation.RoutingRevision, events });
    }

    private static async Task<IResult> RequestAsync(Guid id, Request request, HttpContext http, OperatorControlDb db,
        TimeProvider clock, bool activation, CancellationToken token)
    {
        if (id == Guid.Empty || request.OperationId == Guid.Empty || request.Version == Guid.Empty) return Results.BadRequest();
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Forbid();
        var operation = request.OperationId.ToString("D");
        var outcome = activation ? "Activate" : "Provision";
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(70407,1)", token);
        var installation = await db.Installations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, token);
        if (installation is null) return Results.NotFound();
        var events = await Entries(db, id).ToArrayAsync(token);
        if (events.Any(row => row.Outcome == outcome && row.CorrelationId == operation)) return Results.Accepted();
        if (installation.Version != request.Version || events.Any(row => row.Outcome == outcome) ||
            activation && (installation.Status != "Provisioning" || !events.Any(row => row.Outcome == "OwnerReady" && row.CorrelationId == operation)) ||
            !activation && (installation.Status != "Draft" || installation.Domain is not null || installation.SubscriptionTargetId is not null ||
                !await db.Servers.AnyAsync(row => row.Id == installation.ServerId && row.EnabledForProvisioning &&
                    row.PostgresEndpointReference == "mt-production", token))) return Results.Conflict();
        db.OperationAuditLogs.Add(new OperationAudit
        {
            Id = Guid.NewGuid(),
            InstallationId = id,
            OperatorId = actor,
            Operation = "MT09BRequest",
            Outcome = outcome,
            CorrelationId = operation,
            OccurredAt = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return Results.Accepted();
    }
}
