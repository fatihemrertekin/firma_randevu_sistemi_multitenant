using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

public static class PublicAppointmentEndpoints
{
    public sealed record Request(Guid RequestKey, string AccessSecret, Guid ServiceId, Guid ServiceVersion,
        Guid PolicyVersion, Guid StaffMemberId, string? StartsAt, string? CustomerName, string? CustomerPhone, string? AccessGrant = null);
    public sealed record Response(Guid Id, Guid Version, string ServiceName, string StaffName, DateTime StartsAt, DateTime EndsAt,
        string Price, string Currency, string Status, DateTime? PendingExpiresAt, Guid PolicyVersion,
        int CustomerCancellationLeadMinutes, bool RequiresBusinessApproval, DateTime CancellationDeadline, string? CancellationReason);

    public static void MapPublicAppointmentEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/public-booking/appointments", (HttpContext ctx, IAntiforgery csrf,
            AppDbContext db, TimeProvider clock) => PublicRequestSecurity.ExecuteAsync<Request>(ctx, csrf, true,
                (body, token) => CreateAsync(body, ctx, db, clock, token)))
        .AllowAnonymous().RequireRateLimiting("booking-verification");

    private static IResult Forbidden() => Results.Problem(statusCode: 403, title: "Doğrulama yetkisi geçersiz.");
    private static IResult Conflict() => Results.Problem(statusCode: 409, title: "Seçim değişti veya işlem anahtarı daha önce kullanıldı.");

    internal sealed record Snapshot(Guid Id, Guid Version, string ServiceName, string StaffName, DateTime StartsAt, DateTime EndsAt,
        decimal Price, string Currency, string Status, DateTime? PendingExpiresAt, Guid? PolicyVersion,
        int? CustomerCancellationLeadMinutes, bool? RequiresBusinessApproval, string? CancellationKind)
    {
        internal Response Response()
        {
            if (PolicyVersion is not { } policy || CustomerCancellationLeadMinutes is not { } minutes ||
                RequiresBusinessApproval is not { } approval) throw new InvalidOperationException("Müşteri politika snapshot'ı eksik.");
            var reason = CancellationKind switch
            {
                "Expired" => "ApprovalExpired",
                "Cancelled" or "StaffCancelled" => "BusinessCancelled",
                "PublicCancelled" => "CustomerCancelled",
                _ => null
            };
            return new(Id, Version, ServiceName, StaffName, StartsAt, EndsAt, Price.ToString("F2", CultureInfo.InvariantCulture),
                Currency, Status, PendingExpiresAt, policy, minutes, approval, StartsAt.AddMinutes(-minutes), reason);
        }
    }

    internal static IQueryable<Snapshot> Query(AppDbContext db, Guid id) => Query(db, id, null, null);

    internal static IQueryable<Snapshot> Query(AppDbContext db, IQueryable<Guid> appointments, DateTime now) =>
        Query(db, null, appointments, now);

    private static IQueryable<Snapshot> Query(AppDbContext db, Guid? id, IQueryable<Guid>? appointments, DateTime? now)
    {
        var rows = from appointment in db.Appointments.AsNoTracking()
                   join block in db.AppointmentTimeBlocks.AsNoTracking() on appointment.Id equals block.AppointmentId
                   where appointment.Source == "Public"
                   select new { appointment, block };
        if (id is { } appointmentId) rows = rows.Where(x => x.appointment.Id == appointmentId);
        if (appointments is not null) rows = rows.Where(x => appointments.Contains(x.appointment.Id));
        if (now is not null)
            rows = rows.OrderBy(x => x.block.Status == "Cancelled" || x.block.PendingExpiresAt <= now)
                .ThenBy(x => x.block.StartsAt).ThenBy(x => x.appointment.Id);
        return rows.Select(x => new Snapshot(x.appointment.Id, x.appointment.Version, x.block.ServiceName, x.block.StaffName,
            x.block.StartsAt, x.block.EndsAt, x.block.Price, x.block.Currency, x.block.Status, x.block.PendingExpiresAt,
            x.appointment.BookingPolicyVersion, x.appointment.CustomerCancellationLeadMinutes, x.appointment.RequiresBusinessApproval,
            x.block.Status == "Cancelled" ? db.AppointmentAudits.Where(audit => audit.AppointmentId == x.appointment.Id &&
                audit.AppointmentVersion == x.appointment.Version).Select(audit => audit.Kind).FirstOrDefault() : null));
    }

    internal static async Task<Response> ReadAsync(AppDbContext db, Guid id, CancellationToken token) =>
        (await Query(db, id).SingleAsync(token)).Response();

    private static async Task<IResult> CreateAsync(Request body, HttpContext ctx, AppDbContext db,
         TimeProvider clock, CancellationToken token)
    {
        if (!TryNormalize(body, out var name, out var phone, out var start, out var errors) || !PublicRequestSecurity.Secret(body.AccessSecret))
            return Results.ValidationProblem(errors.Count == 0 ? new Dictionary<string, string[]> { ["request"] = ["Geçerli randevu ve erişim kanıtı gerekli."] } : errors);
        var hash = PublicRequestSecurity.Hash(System.Text.Json.JsonSerializer.Serialize(new { body.ServiceId, body.ServiceVersion, body.PolicyVersion, body.StaffMemberId, start, name, phone, body.AccessSecret }));
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", token);
            var creation = await AppointmentCreation.LockAsync(db, body.StaffMemberId, body.ServiceId, token);
            await PublicBookingQuota.LockAsync(db, token);
            var previous = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(x => x.RequestKey == body.RequestKey, token);
            var now = clock.GetUtcNow();
            if (previous is not null)
            {
                var access = await db.PublicAppointmentAccesses.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == previous.Id, token);
                if (previous.Source != "Public" || !PublicRequestSecurity.Equal(previous.RequestHash, hash) ||
                    access is null || !PublicAppointmentAccessEndpoints.Authorized(access, TenantPublicBookingEndpoints.HashToken(ctx, previous.Id, body.AccessSecret), now))
                    return Conflict();
                var previousResponse = await ReadAsync(db, previous.Id, token);
                PublicBookingSession.Write(ctx, previous.Id, body.AccessSecret, access.ExpiresAt);
                return Results.Ok(previousResponse);
            }
            if (!TenantPublicBookingEndpoints.CanCreate(ctx, body.RequestKey, body.AccessSecret, body.AccessGrant)) return Forbidden();
            await Server.Features.Subscriptions.SubscriptionAccess.EnsureWritableAsync(ctx, db, token);
            if (creation.Policy.Version != body.PolicyVersion) return Conflict();
            var (block, invalid) = await creation.PrepareAsync(db, body.ServiceVersion, start, now.UtcDateTime,
                creation.Policy.RequiresBusinessApproval, token, waitDuringBusinessHours: TenantPublicBookingEndpoints.IsBookingApi(ctx));
            if (invalid is not null) return invalid;
            if (block is null) throw new InvalidOperationException("Randevu zaman bloğu hazırlanamadı.");
            if (await db.AppointmentTimeBlocks.AnyAsync(x => x.StaffMemberId == body.StaffMemberId && x.Status != "Cancelled" &&
                x.OccupiedStartsAt < block.OccupiedEndsAt && x.OccupiedEndsAt > block.OccupiedStartsAt, token)) return Conflict();
            var tenantBooking = TenantPublicBookingEndpoints.IsBookingApi(ctx);
            var tenantId = tenantBooking
                ? ctx.RequestServices.GetRequiredService<TenantRequest>().Route.TenantId : Guid.Empty;
            var keys = tenantBooking ? ctx.RequestServices.GetRequiredService<PublicBookingQuotaKeys>() :
                ctx.RequestServices.GetService<PublicBookingQuotaKeys>();
            var (ip, previousNetworks) = PublicBookingAbuse.Network(ctx.Connection.RemoteIpAddress);
            if (!tenantBooking)
                ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var session = tenantBooking ? PublicBookingAbuse.ReadSession(ctx) : null;
            if (PublicBookingOtpEndpoints.IsRequired(ctx) &&
                (session is null || keys is null || !await new PublicBookingOtp(db, keys, clock)
                    .ConsumeAsync(new(tenantId, body.RequestKey, phone, session), clock.GetUtcNow(), token)))
                return PublicBookingOtpEndpoints.VerificationRequired();
            if (tenantBooking && await db.PublicBookingBlocks.AnyAsync(x => x.Phone == phone, token))
                return BookingRestricted();
            var wait = await PublicBookingQuota.WaitAsync(db, keys, tenantId, phone, ip, now, token, session,
                tenantBooking ? previousNetworks : null);
            if (wait is not null)
            {
                ctx.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling((wait.Value - now).TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return Results.Problem(statusCode: 429, title: "Rezervasyon sınırına ulaşıldı. Belirtilen süreyi bekleyin.");
            }
            if (tenantBooking && await PublicBookingAbuse.AtActiveLimitAsync(db, phone, creation.Policy.RequiresBusinessApproval, now.UtcDateTime, token))
                return BookingRestricted();
            var appointment = new Appointment
            {
                Id = Guid.NewGuid(),
                Source = "Public",
                RequestKey = body.RequestKey,
                RequestHash = hash,
                CustomerName = name,
                CustomerPhone = phone,
                CreatedAt = now.UtcDateTime,
                Version = Guid.NewGuid(),
                BookingPolicyVersion = creation.Policy.Version,
                CustomerCancellationLeadMinutes = creation.Policy.CustomerCancellationLeadMinutes,
                RequiresBusinessApproval = creation.Policy.RequiresBusinessApproval
            };
            block.AppointmentId = appointment.Id;
            db.Appointments.Add(appointment); db.AppointmentTimeBlocks.Add(block);
            await AppointmentReminders.SyncAsync(ctx, db, appointment, block, now, token);
            db.AppointmentAudits.Add(new()
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                AppointmentVersion = appointment.Version,
                OccurredAt = now.UtcDateTime,
                Kind = "PublicCreated"
            });
            var accessEntry = new PublicAppointmentAccess
            {
                AppointmentId = appointment.Id,
                TokenHash = TenantPublicBookingEndpoints.HashToken(ctx, appointment.Id, body.AccessSecret),
                CreationProofHash = TenantPublicBookingEndpoints.HashCreationProof(ctx, appointment.Id, body.AccessSecret),
                FirstIssuedAt = now,
                ExpiresAt = new DateTimeOffset(block.StartsAt).AddHours(24) < now.AddDays(31) ? new DateTimeOffset(block.StartsAt).AddHours(24) : now.AddDays(31),
                Version = Guid.NewGuid()
            };
            db.PublicAppointmentAccesses.Add(accessEntry);
            if (keys is null) await PublicBookingQuota.RecordLegacyAsync(db, phone, ip, now, token);
            else PublicBookingQuota.Record(db, keys.Create(tenantId, phone, ip, session), now);
            await db.SaveChangesAsync(token);
            // İlk yanıt da PostgreSQL hassasiyetindeki kayıtlı snapshot'tan gelir.
            var response = await ReadAsync(db, appointment.Id, token);
            await transaction.CommitAsync(token);
            PublicBookingSession.Write(ctx, appointment.Id, body.AccessSecret, accessEntry.ExpiresAt);
            return Results.Json(response, statusCode: 201);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        { SqlState: "23P01", ConstraintName: "EX_AppointmentTimeBlocks_StaffTime" } or
        PostgresException { SqlState: "23505", ConstraintName: "IX_Appointments_RequestKey" })
        { return Conflict(); }
        catch (PublicBookingQuotaKeyException)
        { return Results.Problem(statusCode: 503, title: "Rezervasyon şu anda tamamlanamıyor. Daha sonra yeniden deneyin."); }
        catch (Exception exception) when (exception is PostgresException { SqlState: "55P03" } ||
            exception is InvalidOperationException { InnerException: PostgresException { SqlState: "55P03" } } ||
            exception is DbUpdateException { InnerException: PostgresException { SqlState: "55P03" } } ||
            exception is OperationCanceledException && !ctx.RequestAborted.IsCancellationRequested)
        { return Results.Problem(statusCode: 503, title: "İşlem şu anda tamamlanamıyor. Aynı isteği yeniden deneyin."); }
    }

    private static IResult BookingRestricted() => Results.Problem(statusCode: 409,
        title: "Çevrim içi rezervasyon tamamlanamadı. İşletmeyle iletişime geçin.",
        extensions: new Dictionary<string, object?> { ["code"] = "booking_request_restricted" });

    internal static bool TryNormalize(Request body, out string name, out string phone, out DateTime start,
        out Dictionary<string, string[]> errors)
    {
        name = body.CustomerName?.Trim() ?? "";
        phone = ""; start = default; errors = [];
        if (body.RequestKey == Guid.Empty || body.ServiceId == Guid.Empty || body.ServiceVersion == Guid.Empty ||
            body.PolicyVersion == Guid.Empty || body.StaffMemberId == Guid.Empty || !AppointmentRules.TryStart(body.StartsAt, out start)) return false;
        if (name is not { Length: >= 2 and <= 100 } || name.Any(char.IsControl))
            errors["customerName"] = ["Ad 2–100 karakter olmalı ve kontrol karakteri içermemeli."];
        if (!TryNormalizePhone(body.CustomerPhone, out phone))
            errors["customerPhone"] = ["Geçerli bir Türkiye cep telefonu numarası girin."];
        return errors.Count == 0;
    }

    internal static bool TryNormalizePhone(string? input, out string phone) =>
        TurkishPhone.TryNormalize(input, out phone, out _) && phone.StartsWith("+905", StringComparison.Ordinal);
}
