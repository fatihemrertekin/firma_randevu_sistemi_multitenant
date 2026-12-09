using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

namespace Server.Infrastructure;

public static class TenantSlug
{
    public const string Pattern = "^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$";
    public const string ReservedSql = "'admin','api','assets','giris','health','isletme','localhost','operator','panel','randevu','www','favicon','robots','sitemap','hatirlatma','yonetim'";
    private static readonly string[] Reserved = ReservedSql.Replace("'", "", StringComparison.Ordinal).Split(',');
    private static readonly Regex Format = new(Pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    public static bool IsValid(string value) => value.Length is >= 1 and <= 63 && Format.IsMatch(value) && !Reserved.Contains(value);
}

internal enum TenantSurface { Panel, Booking }
internal sealed record TenantSurfaceMetadata(TenantSurface Surface);

internal sealed record TenantRoute(TenantSurface Surface, string Slug, Guid TenantId, long Revision, long SessionEpoch = 0,
    Guid? ProvisioningOperation = null, bool OwnerRecovery = false);

internal static class TenantRoutePath
{
    internal const string PanelHost = "panel.firma.test";
    internal const string BookingHost = "randevu.firma.test";
    internal static readonly object IdentitySurface = new();

    internal static TenantSurface? Surface(HttpRequest request)
    {
        if (request.Headers.Host.Count != 1) return null;
        var value = request.Host.Value;
        var http = request.HttpContext;
        if (http.Items[typeof(TenantDeployment)] is TenantDeployment staging)
            return string.Equals(value, staging.PanelHost, StringComparison.OrdinalIgnoreCase) ? TenantSurface.Panel :
                string.Equals(value, staging.BookingHost, StringComparison.OrdinalIgnoreCase) ? TenantSurface.Booking : null;
        if (http.Items[IdentitySurface] is true && request.Host.Port is { } port && http.Connection.LocalPort == port &&
            http.Connection.LocalIpAddress is { } address && IPAddress.IsLoopback(address))
            value = request.Host.Host;
        return value?.ToLowerInvariant() switch
        {
            PanelHost => TenantSurface.Panel,
            BookingHost => TenantSurface.Booking,
            _ => null
        };
    }

    internal static bool IsCanonical(HttpRequest request)
    {
        var path = request.Path.Value ?? "";
        var raw = request.HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget?.Split('?', 2)[0];
        return (string.IsNullOrEmpty(raw) || string.Equals(raw, path, StringComparison.Ordinal)) &&
            !path.Contains('%') && !path.Contains('\\') && !path.Contains("//", StringComparison.Ordinal) &&
            !path.Split('/').Any(segment => segment is "." or "..") && !request.PathBase.HasValue;
    }

    internal static RouteGroupBuilder MapTenantSurface(this WebApplication app, TenantSurface surface, TenantDeployment? staging = null) =>
        app.MapGroup(surface == TenantSurface.Panel ? "/isletme/{slug}" : "/{slug}")
            .RequireHost(surface == TenantSurface.Panel ? staging?.PanelHost ?? PanelHost : staging?.BookingHost ?? BookingHost)
            .WithMetadata(new TenantSurfaceMetadata(surface));
}
