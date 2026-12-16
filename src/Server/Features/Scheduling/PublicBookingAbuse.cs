using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingAbuse
{
    // These are pilot limits for public bookings only. Staff and Owner bookings are unaffected.
    internal const int ActiveLimit = 3;

    internal static (string Network, string[] PreviousForms) Network(IPAddress? address)
    {
        if (address is null) return ("unknown", []);
        var exact = address.ToString();
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return (address.ToString(), [address.MapToIPv6().ToString()]);
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        var network = new IPAddress(bytes) + "/64";
        return (network, [exact, new IPAddress(address.GetAddressBytes()).ToString()]);
    }

    internal static async Task<bool> AtActiveLimitAsync(AppDbContext db, string phone, bool manual,
        DateTime utcNow, CancellationToken token)
    {
        var active = from appointment in db.Appointments.AsNoTracking()
                     join block in db.AppointmentTimeBlocks.AsNoTracking() on appointment.Id equals block.AppointmentId
                     where appointment.Source == "Public" && appointment.CustomerPhone == phone &&
                         (block.Status == "Confirmed" && block.EndsAt > utcNow ||
                          block.Status == "Pending" && block.StartsAt > utcNow && block.PendingExpiresAt > utcNow)
                     select block.Status;
        if (manual && await active.AnyAsync(status => status == "Pending", token)) return true;
        return await active.Take(ActiveLimit).CountAsync(token) == ActiveLimit;
    }

    internal static string? ReadSession(HttpContext context)
    {
        if (!PublicBookingSession.Available(context) || context.Request.Cookies[CookieName(context)] is not { Length: > 0 and <= 512 } cookie)
            return null;
        try
        {
            var value = Protector(context).Unprotect(cookie);
            return PublicRequestSecurity.Secret(value) ? value : null;
        }
        catch (CryptographicException) { return null; }
    }

    internal static void EnsureSession(HttpContext context)
    {
        if (!PublicBookingSession.Available(context) || ReadSession(context) is not null) return;
        var lifetime = TimeSpan.FromHours(24);
        var id = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        context.Response.Cookies.Append(CookieName(context), Protector(context).Protect(id, lifetime), new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = $"/{Route(context).Slug}/api/public-booking",
            MaxAge = lifetime
        });
    }

    private static string CookieName(HttpContext context) => context.Request.IsHttps ? "__Secure-FirmaBookingClient" : "FirmaBookingClientLocal";
    private static TenantRoute Route(HttpContext context) => context.RequestServices.GetRequiredService<TenantRequest>().Route;

    private static ITimeLimitedDataProtector Protector(HttpContext context) =>
        context.RequestServices.GetRequiredService<TenantIdentityKeys>().ForTenant(Route(context).TenantId)
            .CreateProtector("FirmaRandevu.PublicBooking.AbuseSession.v1").ToTimeLimitedDataProtector();
}
