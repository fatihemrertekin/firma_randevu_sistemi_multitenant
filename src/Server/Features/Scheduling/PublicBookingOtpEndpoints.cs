using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingOtpEndpoints
{
    internal const string ConfigurationKey = "TenantRouting:EnableSyntheticBookingOtp";

    internal sealed class Requirement;

    internal sealed record Request(Guid RequestKey, string AccessSecret, string AccessGrant, Guid SendId,
        string? CustomerPhone, string? Code = null);

    internal static bool IsRequired(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && configuration["TenantRouting:Mode"] == "SyntheticManagement" &&
        configuration.GetValue<bool>(ConfigurationKey);

    internal static bool IsRequired(HttpContext context) => TenantPublicBookingEndpoints.IsBookingApi(context) &&
        context.GetEndpoint()?.Metadata.GetMetadata<Requirement>() is not null;

    internal static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/api/public-booking/otp/send", (HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            Execute(context, csrf, db, clock, send: true)).AllowAnonymous().RequireRateLimiting("booking-otp");
        api.MapPost("/api/public-booking/otp/verify", (HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            Execute(context, csrf, db, clock, send: false)).AllowAnonymous().RequireRateLimiting("booking-otp");
        api.MapPost("/api/public-booking/my-appointments/otp/send", (HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            Execute(context, csrf, db, clock, send: true, recovery: true)).AllowAnonymous().RequireRateLimiting("booking-otp");
        api.MapPost("/api/public-booking/my-appointments/otp/verify", (HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            Execute(context, csrf, db, clock, send: false, recovery: true)).AllowAnonymous().RequireRateLimiting("booking-otp");
    }

    private static Task<IResult> Execute(HttpContext context, IAntiforgery csrf, AppDbContext db, TimeProvider clock, bool send, bool recovery = false)
    {
        return PublicRequestSecurity.ExecuteAsync<Request>(context, csrf,
            recovery ? PublicBookingLookupEndpoints.Available(context) : IsRequired(context), async (body, token) =>
        {
            if (body.RequestKey == Guid.Empty || body.SendId == Guid.Empty || !PublicRequestSecurity.Secret(body.AccessSecret) ||
                !PublicAppointmentEndpoints.TryNormalizePhone(body.CustomerPhone, out var phone) ||
                !send && (body.Code is not { Length: 6 } || !body.Code.All(char.IsAsciiDigit)))
                return Results.Problem(statusCode: 400, title: "Telefon doğrulama isteği geçersiz.");
            if (!TenantPublicBookingEndpoints.CanCreate(context, body.RequestKey, body.AccessSecret, body.AccessGrant) ||
                PublicBookingAbuse.ReadSession(context) is not { } session)
                return VerificationRequired();

            var tenant = context.RequestServices.GetRequiredService<TenantRequest>();
            var scope = new PublicBookingOtp.Scope(tenant.Route.TenantId, body.RequestKey, phone, session,
                recovery ? PublicBookingOtp.MyAppointments : PublicBookingOtp.Booking);
            var keys = context.RequestServices.GetRequiredService<PublicBookingQuotaKeys>();
            var otp = new PublicBookingOtp(db, keys, clock);
            try
            {
                if (!send)
                {
                    if (body.Code is not { } code) return VerificationRequired();
                    Action? write = null;
                    var establish = recovery ? PublicBookingLookupEndpoints.Establish(context, db, keys, scope, out write) : null;
                    if (!await otp.VerifyAsync(scope, body.SendId, code, token, establish)) return VerificationRequired();
                    write?.Invoke();
                    return Results.NoContent();
                }
                var transport = context.RequestServices.GetService<IBookingOtpTransport>();
                if (transport is null) return Unavailable();
                var result = await otp.IssueAsync(scope, body.SendId, transport, token, tenant.ConfirmCurrentAsync);
                if (result is PublicBookingOtp.SendResult.Reserved or PublicBookingOtp.SendResult.Duplicate)
                {
                    var saved = await db.PublicBookingOtpChallenges.FindAsync([body.SendId], token);
                    if (saved is null) return Unavailable();
                    return Results.Accepted(value: new
                    {
                        expiresAt = saved.IssuedAt + PublicBookingOtp.CodeLifetime,
                        resendAt = saved.IssuedAt + PublicBookingOtp.ResendDelay
                    });
                }
                return result switch
                {
                    PublicBookingOtp.SendResult.Limited => Results.Problem(statusCode: 429,
                        title: "Telefon doğrulama sınırına ulaşıldı. Daha sonra yeniden deneyin."),
                    _ => VerificationRequired()
                };
            }
            catch (Exception error) when (error is BookingOtpDeliveryException or PublicBookingQuotaKeyException or
                PostgresException { SqlState: "55P03" } ||
                error is OperationCanceledException && !context.RequestAborted.IsCancellationRequested)
            {
                return Unavailable();
            }
        });
    }

    internal static IResult VerificationRequired() => Results.Problem(statusCode: 403,
        title: "Telefon doğrulaması geçersiz veya süresi dolmuş.",
        extensions: new Dictionary<string, object?> { ["code"] = "booking_phone_verification_required" });

    private static IResult Unavailable() => Results.Problem(statusCode: 503,
        title: "Telefon doğrulaması şu anda tamamlanamıyor.");
}
