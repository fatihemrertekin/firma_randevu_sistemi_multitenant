using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

public static class PublicAppointmentAccessEndpoints
{
    public sealed record Issue(Guid RequestKey, string? AccessSecret, bool ReplaceExisting);
    public sealed record Issued(string Token, Guid Version, DateTimeOffset ExpiresAt);
    public sealed record Cancel(Guid Version, Guid RequestKey);
    public sealed record Session;

    public static void MapPublicAppointmentAccessEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/public-booking/appointments/{id:guid}/access", (Guid id, HttpContext ctx, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            GuardAsync(ctx, () => PublicRequestSecurity.ExecuteAsync<Issue>(ctx, csrf, ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("PublicBooking:AccessEnabled", true), (body, token) => IssueAsync(id, body, ctx, db, clock, token))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
        app.MapGet("/api/public-booking/appointments/{id:guid}", (Guid id, HttpContext ctx, IConfiguration config,
            AppDbContext db, TimeProvider clock) => GuardAsync(ctx, () => ReadAsync(id, ctx, config, db, clock)))
            .AllowAnonymous().RequireRateLimiting("public-booking");
        app.MapPost("/api/public-booking/appointments/{id:guid}/session", (Guid id, HttpContext ctx, IAntiforgery csrf,
            IConfiguration config, AppDbContext db, TimeProvider clock) =>
            GuardAsync(ctx, () => PublicRequestSecurity.ExecuteAsync<Session>(ctx, csrf,
                config.GetValue("PublicBooking:AccessEnabled", true),
                (_, token) => ReadAuthorizedAsync(id, ctx, db, clock, token, establishSession: true))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
        app.MapPost("/api/public-booking/appointments/{id:guid}/session/forget", (Guid id, HttpContext ctx, IAntiforgery csrf) =>
            GuardAsync(ctx, () => PublicRequestSecurity.ExecuteAsync<Session>(ctx, csrf, true,
                (_, _) => Task.FromResult(PublicBookingSession.Forget(ctx, id)))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
        app.MapPost("/api/public-booking/appointments/{id:guid}/cancel", (Guid id, HttpContext ctx, IAntiforgery csrf,
            IConfiguration config, AppDbContext db, TimeProvider clock) =>
            GuardAsync(ctx, () => PublicRequestSecurity.ExecuteAsync<Cancel>(ctx, csrf,
                config.GetValue("PublicBooking:AccessEnabled", true),
                (body, token) => CancelAsync(id, body, ctx, db, clock, token))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
    }

    private static IResult Forbidden() => Results.Problem(statusCode: 403, title: "Randevu erişim yetkisi geçersiz veya süresi dolmuş.");
    private static IResult Conflict() => Results.Problem(statusCode: 409, title: "Randevu veya erişim değişti. Güncel sonucu yükleyin; iptal süresi dolduysa işletmeyle iletişime geçin.");

    internal static async Task<IResult> GuardAsync(HttpContext ctx, Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (Exception exception) when (exception is PostgresException { SqlState: "55P03" } ||
            exception is InvalidOperationException { InnerException: PostgresException { SqlState: "55P03" } } ||
            exception is DbUpdateException { InnerException: PostgresException { SqlState: "55P03" } } ||
            exception is OperationCanceledException && !ctx.RequestAborted.IsCancellationRequested)
        { return Results.Problem(statusCode: 503, title: "İşlem şu anda tamamlanamıyor. Aynı isteği yeniden deneyin."); }
    }

    internal static string? TokenHash(HttpContext ctx, Guid id)
    {
        var bearer = Bearer(ctx);
        return bearer is null ? null : TenantPublicBookingEndpoints.HashToken(ctx, id, bearer);
    }

    private static string? Bearer(HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization;
        return header.Count == 1 && header[0] is { Length: 50 } value && value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            && PublicRequestSecurity.Secret(value[7..]) ? value[7..] : null;
    }

    private static string? ResultToken(HttpContext ctx, Guid id) => ctx.Request.Headers.ContainsKey("Authorization")
        ? Bearer(ctx) : PublicBookingSession.Read(ctx, id);
    internal static bool Authorized(PublicAppointmentAccess? row, string? hash, DateTimeOffset now) =>
        row is not null && hash is not null && now < row.ExpiresAt && PublicRequestSecurity.Equal(row.TokenHash, hash);

    private static async Task<IResult> IssueAsync(Guid id, Issue body, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken token)
    {
        if (!PublicRequestSecurity.Secret(body.AccessSecret)) return Forbidden();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        var access = await db.PublicAppointmentAccesses.FromSqlInterpolated($"SELECT * FROM \"PublicAppointmentAccesses\" WHERE \"AppointmentId\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        var now = clock.GetUtcNow();
        if (appointment?.Source != "Public" || access is null || appointment.RequestKey != body.RequestKey || now >= access.ExpiresAt ||
            now >= access.FirstIssuedAt.AddHours(24) ||
            !PublicRequestSecurity.Equal(access.CreationProofHash, TenantPublicBookingEndpoints.HashCreationProof(ctx, id, body.AccessSecret!))) return Forbidden();
        if (!body.ReplaceExisting) return Conflict();
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        access.TokenHash = TenantPublicBookingEndpoints.HashToken(ctx, id, secret); access.Version = Guid.NewGuid();
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        return Results.Ok(new Issued(secret, access.Version, access.ExpiresAt));
    }

    private static async Task<IResult> ReadAsync(Guid id, HttpContext ctx, IConfiguration config, AppDbContext db, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        if (!config.GetValue("PublicBooking:AccessEnabled", true)) return Results.Problem(statusCode: 503, title: "Randevu erişimi şu anda kullanılamıyor.");
        return await ReadAuthorizedAsync(id, ctx, db, clock, timeout.Token);
    }

    private static async Task<IResult> ReadAuthorizedAsync(Guid id, HttpContext ctx, AppDbContext db, TimeProvider clock,
        CancellationToken token, bool establishSession = false)
    {
        if (establishSession && !PublicBookingSession.Available(ctx)) return Results.NotFound();
        var secret = establishSession ? Bearer(ctx) : ResultToken(ctx, id);
        if (secret is null) return Forbidden();
        var row = await (from access in db.PublicAppointmentAccesses.AsNoTracking()
                         where access.AppointmentId == id
                         from result in PublicAppointmentEndpoints.Query(db, id)
                         select new { Access = access, Result = result }).SingleOrDefaultAsync(token);
        if (row is null || !Authorized(row.Access, TenantPublicBookingEndpoints.HashToken(ctx, id, secret), clock.GetUtcNow()))
            return Forbidden();
        if (establishSession) PublicBookingSession.Write(ctx, id, secret, row.Access.ExpiresAt);
        return Results.Ok(row.Result.Response());
    }

    internal static async Task<IResult> CancelAsync(Guid id, Cancel body, HttpContext ctx, AppDbContext db, TimeProvider clock,
        CancellationToken token, bool lookupOnly = false)
    {
        var secret = lookupOnly ? null : ResultToken(ctx, id);
        var hash = secret is null ? null : TenantPublicBookingEndpoints.HashToken(ctx, id, secret);
        var lookup = lookupOnly && !ctx.Request.Headers.ContainsKey("Authorization") &&
            await PublicBookingLookupEndpoints.CanAccessAsync(ctx, db, id, clock.GetUtcNow(), token);
        if (hash is null && !lookup) return Forbidden();
        var access = await db.PublicAppointmentAccesses.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        if (access is null || !lookup && !Authorized(access, hash, clock.GetUtcNow())) return Forbidden();
        if (body.Version == Guid.Empty || body.RequestKey == Guid.Empty) return Results.Problem(statusCode: 400, title: "Güncel randevu sürümü ve işlem anahtarı gerekli.");
        var memberId = await db.AppointmentTimeBlocks.AsNoTracking().Where(x => x.AppointmentId == id).Select(x => x.StaffMemberId).SingleAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", token);
        if (lookup && !await PublicBookingLookupEndpoints.CanAccessAsync(ctx, db, id, clock.GetUtcNow(), token, locked: true))
            return Forbidden();
        await db.StaffMembers.FromSqlInterpolated($"SELECT * FROM \"StaffMembers\" WHERE \"Id\"={memberId} FOR UPDATE").SingleAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleAsync(token);
        access = await db.PublicAppointmentAccesses.FromSqlInterpolated($"SELECT * FROM \"PublicAppointmentAccesses\" WHERE \"AppointmentId\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        var now = clock.GetUtcNow();
        if (appointment.Source != "Public" || access is null ||
            (lookup ? !await PublicBookingLookupEndpoints.CanAccessAsync(ctx, db, id, now, token)
                : !Authorized(access, hash, now))) return Forbidden();
        if (access.CancellationRequestKey is { } previous)
            return previous == body.RequestKey && access.CancellationExpectedVersion == body.Version
                ? Results.Ok(await PublicAppointmentEndpoints.ReadAsync(db, id, token)) : Conflict();
        var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == id, token);
        if (block.StaffMemberId != memberId || appointment.Version != body.Version ||
            block.Status is not ("Pending" or "Confirmed") || now.UtcDateTime >= block.StartsAt ||
            appointment.CustomerCancellationLeadMinutes is not { } minutes || now.UtcDateTime > block.StartsAt.AddMinutes(-minutes) ||
            block.Status == "Pending" && (block.PendingExpiresAt is null || now.UtcDateTime >= block.PendingExpiresAt)) return Conflict();
        block.Status = "Cancelled";
        appointment.Version = Guid.NewGuid();
        await AppointmentReminders.SyncAsync(ctx, db, appointment, block, now, token);
        var audit = new AppointmentAudit { Id = Guid.NewGuid(), AppointmentId = id, AppointmentVersion = appointment.Version, OccurredAt = now.UtcDateTime, Kind = "PublicCancelled" };
        db.AppointmentAudits.Add(audit);
        access.CancellationRequestKey = body.RequestKey; access.CancellationExpectedVersion = body.Version; access.CancellationAuditId = audit.Id;
        access.Version = Guid.NewGuid();
        await db.SaveChangesAsync(token);
        var response = await PublicAppointmentEndpoints.ReadAsync(db, id, token);
        await transaction.CommitAsync(token);
        return Results.Ok(response);
    }
}
