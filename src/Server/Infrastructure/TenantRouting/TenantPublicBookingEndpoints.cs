using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;

namespace Server.Infrastructure;

internal static class TenantPublicBookingEndpoints
{
    internal const string ConfigurationKey = "TenantRouting:EnablePublicBooking";

    internal static void Map(RouteGroupBuilder booking, bool workers = false, bool syntheticOtp = false)
    {
        var api = booking.MapGroup("").WithMetadata(TenantManagementEndpoints.BookingApi);
        if (syntheticOtp) api.WithMetadata(new PublicBookingOtpEndpoints.Requirement());
        api.MapGet("/api/public-booking/csrf", Csrf).AllowAnonymous().RequireRateLimiting("public-booking");
        api.MapPublicBookingEndpoints();
        api.MapPublicAppointmentEndpoints();
        api.MapPublicAppointmentAccessEndpoints();
        if (syntheticOtp)
        {
            PublicBookingOtpEndpoints.Map(api);
            PublicBookingLookupEndpoints.Map(api);
        }
        if (workers)
        {
            api.MapWhatsAppConsentEndpoints();
            api.MapWhatsAppReminderViewEndpoints();
        }
    }

    internal static bool IsBookingApi(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<TenantManagementEndpoints>() == TenantManagementEndpoints.BookingApi;

    private static IResult Csrf(HttpContext context, IAntiforgery antiforgery, bool intent = false)
    {
        var token = antiforgery.GetAndStoreTokens(context).RequestToken;
        if (!intent) return Results.Ok(new { token });
        PublicBookingAbuse.EnsureSession(context);
        var requestKey = Guid.NewGuid();
        var accessSecret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var accessGrant = Grant(context).Protect(GrantContent(requestKey, accessSecret), TimeSpan.FromHours(1));
        return Results.Ok(new { token, requestKey, accessSecret, accessGrant });
    }

    internal static bool CanCreate(HttpContext context, Guid requestKey, string secret, string? grant)
    {
        if (!IsBookingApi(context)) return grant is null;
        if (grant is not { Length: > 0 and <= 512 }) return false;
        try { return PublicRequestSecurity.Equal(Grant(context).Unprotect(grant), GrantContent(requestKey, secret)); }
        catch (CryptographicException) { return false; }
    }

    private static ITimeLimitedDataProtector Grant(HttpContext context)
    {
        var tenant = context.RequestServices.GetRequiredService<TenantRequest>().Route.TenantId;
        return context.RequestServices.GetRequiredService<TenantIdentityKeys>().ForTenant(tenant)
            .CreateProtector("FirmaRandevu.PublicBooking.Create.v1").ToTimeLimitedDataProtector();
    }

    private static string GrantContent(Guid requestKey, string secret) => $"{requestKey:D}:{secret}";

    internal static string HashToken(HttpContext context, Guid id, string secret) => Hash(context, id, "access", secret);
    internal static string HashCreationProof(HttpContext context, Guid id, string secret) => Hash(context, id, "create", secret);

    private static string Hash(HttpContext context, Guid id, string purpose, string secret) =>
        PublicRequestSecurity.Hash(IsBookingApi(context)
            ? $"firma-randevu:booking:v1:{context.RequestServices.GetRequiredService<TenantRequest>().Route.TenantId:D}:{id:D}:{purpose}:{secret}"
            : secret);
}
