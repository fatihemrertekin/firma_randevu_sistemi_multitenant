using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingSession
{
    internal static bool Available(HttpContext context) => TenantPublicBookingEndpoints.IsBookingApi(context) &&
        (context.Request.IsHttps || context.Items[typeof(TenantDeployment)] is null &&
            context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment());

    internal static string? Read(HttpContext context, Guid id)
    {
        if (!Available(context) || context.Request.Cookies[Name(context)] is not { Length: > 0 and <= 512 } value)
            return null;
        try
        {
            var secret = Protector(context, id).Unprotect(value);
            return PublicRequestSecurity.Secret(secret) ? secret : null;
        }
        catch (CryptographicException) { return null; }
    }

    internal static void Write(HttpContext context, Guid id, string secret, DateTimeOffset expiresAt)
    {
        if (!Available(context)) return;
        var options = Options(context, id);
        options.Expires = expiresAt;
        context.Response.Cookies.Append(Name(context), Protector(context, id).Protect(secret), options);
    }

    internal static IResult Forget(HttpContext context, Guid id)
    {
        if (!Available(context)) return Results.NotFound();
        context.Response.Cookies.Delete(Name(context), Options(context, id));
        return Results.Ok(new { forgotten = true });
    }

    private static string Name(HttpContext context) => context.Request.IsHttps ? "__Secure-FirmaBooking" : "FirmaBookingLocal";
    private static TenantRoute Route(HttpContext context) => context.RequestServices.GetRequiredService<TenantRequest>().Route;

    private static IDataProtector Protector(HttpContext context, Guid id) =>
        context.RequestServices.GetRequiredService<TenantIdentityKeys>().ForTenant(Route(context).TenantId)
            .CreateProtector("FirmaRandevu.PublicBooking.Result.v1", id.ToString("D"));

    private static CookieOptions Options(HttpContext context, Guid id) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = $"/{Route(context).Slug}/api/public-booking/appointments/{id:D}"
    };
}
