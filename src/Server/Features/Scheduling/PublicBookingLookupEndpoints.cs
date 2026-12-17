using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingLookupEndpoints
{
    private const string Path = "/api/public-booking/my-appointments";
    private const int PageSize = 25;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan OwnershipWindow = TimeSpan.FromDays(30);
    private static readonly TimeSpan RecentWindow = TimeSpan.FromHours(48);

    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet(Path, ReadAsync).AllowAnonymous().RequireRateLimiting("public-booking");
        api.MapPost(Path + "/{id:guid}/cancel", (Guid id, HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            PublicAppointmentAccessEndpoints.GuardAsync(context, () =>
                PublicRequestSecurity.ExecuteAsync<PublicAppointmentAccessEndpoints.Cancel>(context, csrf, Available(context),
                    (body, token) => PublicAppointmentAccessEndpoints.CancelAsync(id, body, context, db, clock, token, lookupOnly: true))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
        api.MapPost(Path + "/forget", (HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            PublicAppointmentAccessEndpoints.GuardAsync(context, () =>
                PublicRequestSecurity.ExecuteAsync<PublicAppointmentAccessEndpoints.Session>(context, csrf, true,
                    (_, token) => ForgetAsync(context, db, clock.GetUtcNow(), token))))
            .AllowAnonymous().RequireRateLimiting("booking-verification");
    }

    internal static IResult Forbidden() => Results.Problem(statusCode: 403,
        title: "Randevularınızı görmek için telefonunuzu doğrulayın.");

    internal static bool Available(HttpContext context) => PublicBookingOtpEndpoints.IsRequired(context) &&
        PublicBookingSession.Available(context) &&
        context.RequestServices.GetRequiredService<IConfiguration>().GetValue("PublicBooking:AccessEnabled", true);

    internal static Action<DateTimeOffset> Establish(HttpContext context, AppDbContext db,
        PublicBookingQuotaKeys keys, PublicBookingOtp.Scope scope, out Action writeCookie)
    {
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var hash = Hash(context, secret);
        DateTimeOffset expires = default;
        writeCookie = () =>
        {
            var options = Options(context);
            options.Expires = expires;
            context.Response.Cookies.Append(Name(context), secret, options);
            context.Response.Headers.CacheControl = "no-store";
        };
        return now =>
        {
            expires = now + Lifetime;
            db.PublicBookingLookupSessions.Add(new()
            {
                Hash = hash,
                PhoneHash = keys.Otp(scope.TenantId, scope.Phone, scope.Session).Phone,
                PreviousPhoneHash = keys.PreviousOtp(scope.TenantId, scope.Phone, scope.Session)?.Phone,
                CreatedAt = now,
                ExpiresAt = expires
            });
        };
    }

    private static async Task<IResult> ReadAsync(HttpContext context, AppDbContext db, TimeProvider clock, int page = 1)
    {
        context.Response.Headers.CacheControl = "no-store";
        using var timeout = AppointmentEndpoints.Timeout(context);
        return await PublicAppointmentAccessEndpoints.GuardAsync(context, async () =>
        {
            if (page is < 1 or > 1000) return Results.BadRequest();
            var now = clock.GetUtcNow();
            var session = await ReadSessionAsync(context, db, now, timeout.Token);
            if (session is null) return Forbidden();
            var verified = Owned(db, session, now);
            var results = await PublicAppointmentEndpoints.Query(db, verified, now.UtcDateTime)
                .Skip((page - 1) * PageSize).Take(PageSize + 1).ToArrayAsync(timeout.Token);
            return Results.Ok(new { items = results.Take(PageSize).Select(x => x.Response()), page, hasMore = results.Length > PageSize, expiresAt = session.ExpiresAt });
        });
    }

    internal static async Task<bool> CanAccessAsync(HttpContext context, AppDbContext db, Guid id, DateTimeOffset now,
        CancellationToken token, bool locked = false)
    {
        var session = await ReadSessionAsync(context, db, now, token, locked);
        return session is not null && await Owned(db, session, now).AnyAsync(x => x == id, token);
    }

    private static IQueryable<Guid> Owned(AppDbContext db, PublicBookingLookupSession session, DateTimeOffset now) =>
        from proof in db.PublicBookingOtpChallenges.AsNoTracking()
        join appointment in db.Appointments.AsNoTracking() on (Guid?)proof.RequestKey equals (Guid?)appointment.RequestKey
        join block in db.AppointmentTimeBlocks.AsNoTracking() on appointment.Id equals block.AppointmentId
        where proof.Purpose == PublicBookingOtp.Booking && proof.ConsumedAt >= now - OwnershipWindow &&
              (proof.PhoneHash == session.PhoneHash || proof.PhoneHash == session.PreviousPhoneHash) &&
              appointment.Source == "Public" && (block.Status == "Confirmed" && block.StartsAt > now.UtcDateTime ||
                  block.Status == "Pending" && block.PendingExpiresAt >= (now - RecentWindow).UtcDateTime ||
                  block.Status == "Cancelled" && db.AppointmentAudits.Any(audit => audit.AppointmentId == appointment.Id &&
                      audit.AppointmentVersion == appointment.Version && audit.OccurredAt >= (now - RecentWindow).UtcDateTime))
        select appointment.Id;

    private static async Task<PublicBookingLookupSession?> ReadSessionAsync(HttpContext context, AppDbContext db,
        DateTimeOffset now, CancellationToken token, bool locked = false)
    {
        if (!Available(context) || !PublicRequestSecurity.Secret(context.Request.Cookies[Name(context)])) return null;
        var hash = Hash(context, context.Request.Cookies[Name(context)]!);
        var row = locked
            ? await db.PublicBookingLookupSessions.FromSqlInterpolated(
                $"SELECT * FROM \"PublicBookingLookupSessions\" WHERE \"Hash\"={hash} FOR UPDATE").SingleOrDefaultAsync(token)
            : await db.PublicBookingLookupSessions.AsNoTracking().SingleOrDefaultAsync(x => x.Hash == hash, token);
        if (row is null || row.RevokedAt is not null || row.ExpiresAt <= now) return null;
        var restore = await db.PublicBookingOtpRestoreGates.AsNoTracking().SingleOrDefaultAsync(token);
        return restore is not null && (restore.SuspendedUntil is null || restore.SuspendedUntil <= now &&
            row.CreatedAt > restore.SuspendedUntil.Value.AddHours(-24)) ? row : null;
    }

    private static async Task<IResult> ForgetAsync(HttpContext context, AppDbContext db, DateTimeOffset now, CancellationToken token)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (PublicRequestSecurity.Secret(context.Request.Cookies[Name(context)]))
        {
            var hash = Hash(context, context.Request.Cookies[Name(context)]!);
            await db.PublicBookingLookupSessions.Where(x => x.Hash == hash && x.RevokedAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAt, now), token);
        }
        context.Response.Cookies.Delete(Name(context), Options(context));
        return Results.NoContent();
    }

    private static TenantRoute Route(HttpContext context) => context.RequestServices.GetRequiredService<TenantRequest>().Route;
    private static string Name(HttpContext context) => context.Request.IsHttps ? "__Secure-FirmaMyAppointments" : "FirmaMyAppointmentsLocal";
    private static string Hash(HttpContext context, string secret) =>
        PublicRequestSecurity.Hash($"firma-randevu:my-appointments:v1:{Route(context).TenantId:N}:{secret}");
    private static CookieOptions Options(HttpContext context) => new()
    {
        Secure = context.Request.IsHttps,
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = $"/{Route(context).Slug}{Path}"
    };
}
