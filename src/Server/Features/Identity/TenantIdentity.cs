using System.Collections.Frozen;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Server.Infrastructure;

namespace Server.Features.Identity;

public sealed class IdentityBoundary(IConfiguration configuration, IDataProtectionProvider globalProtection, IServiceProvider services)
{
    private TenantIdentityKeys? Keys => services.GetService<TenantIdentityKeys>();
    internal TenantRoute? Route => Keys is null ? null : services.GetRequiredService<TenantRequest>().Route;
    internal string? InstanceId => Route?.TenantId.ToString("D") ?? configuration["Auth:InstanceId"];
    internal IDataProtectionProvider Protection => Keys is { } keys
        ? keys.ForTenant(services.GetRequiredService<TenantRequest>().Route.TenantId)
        : globalProtection;

    internal string HashInvitation(string token) => OwnerRecoveryEmailEndpoints.Hash(
        Route is { } tenant ? $"staff-invitation:v1\n{tenant.TenantId:D}\n{token}" : token);

    internal ValueTask<RateLimitLease> AcquireAsync(Guid account, string purpose, CancellationToken token) =>
        Route is { } tenant
            ? services.GetRequiredService<PartitionedRateLimiter<(Guid, Guid, string)>>()
                .AcquireAsync((tenant.TenantId, account, purpose), cancellationToken: token)
            : services.GetRequiredService<PartitionedRateLimiter<Guid>>().AcquireAsync(account, cancellationToken: token);
}

internal sealed class TenantIdentityKeys(string root, IEnumerable<Guid> tenants, bool provisioned = false,
    X509Certificate2? certificate = null)
{
    private readonly FrozenSet<Guid> initial = tenants.ToFrozenSet();
    private readonly TenantResources<Lazy<IDataProtectionProvider>> rings = new(id => new(() => CreateTenantRing(root, id, certificate)));

    internal static IDataProtectionProvider CreateTenantRing(string root, Guid id, X509Certificate2? certificate = null) =>
        DataProtectionProvider.Create(PrivateDirectory(root, "tenants", id.ToString("N")), builder =>
            ConfigureRing(builder, $"FirmaRandevu.MT04B.Tenant.{id:D}", certificate));

    internal static void ConfigureRing(IDataProtectionBuilder builder, string application, X509Certificate2? certificate = null)
    {
        builder.SetApplicationName(application);
        if (certificate is not null)
            builder.ProtectKeysWithCertificate(certificate).UnprotectKeysWithAnyCertificate(certificate);
        else if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
    }

    internal IDataProtectionProvider ForTenant(Guid id)
    {
        if (!initial.Contains(id))
        {
            var directory = Path.Combine(root, "tenants", id.ToString("N"));
            if (!provisioned || !Directory.Exists(directory)) throw new TenantTargetException();
            ProvisionedTenantCredential.CheckPrivateDirectory(directory);
        }
        return rings.For(id).Value;
    }

    internal static DirectoryInfo PrivateDirectory(string root, params string[] segments)
    {
        var target = new DirectoryInfo(Path.Combine([root, .. segments]));
        for (var current = target; current is not null; current = current.Parent)
            if (current.LinkTarget is not null || current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("MT04B anahtar dizini yönlendirilemez.");
        if (OperatingSystem.IsWindows()) target.Create();
        else
        {
            Directory.CreateDirectory(target.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if ((File.GetUnixFileMode(target.FullName) &
                (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                 UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new InvalidOperationException("MT04B anahtar dizini özel olmalı.");
        }
        return target;
    }
}

internal sealed class TenantDefaultTokenProvider(IdentityBoundary boundary, IOptions<DataProtectionTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AppUser>> logger)
    : DataProtectorTokenProvider<AppUser>(boundary.Protection, options, logger);

internal sealed class TenantAntiforgery : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context)
    {
        var route = context.RequestServices.GetRequiredService<TenantRequest>().Route;
        if (route.Surface == TenantSurface.Booking) return $"{route.TenantId:D}:booking:anonymous";
        var tenant = route.TenantId;
        var phase = context.User.Identity?.IsAuthenticated == true ? "account" : "anonymous";
        var family = context.RequestServices.GetRequiredService<TenantSessions>().AntiforgeryFamily(context);
        return $"{tenant:D}:{phase}:{family:D}:{TenantIdentitySession.Incoming(context)}";
    }

    public bool ValidateAdditionalData(HttpContext context, string additionalData) =>
        string.Equals(GetAdditionalData(context), additionalData, StringComparison.Ordinal);
}

internal static class TenantIdentitySession
{
    internal const string TenantClaim = "fr:tenant";
    internal const string SessionClaim = "fr:browser-session";
    internal const string SelectorCookie = "FirmaRandevu.MT04B.Active";
    internal static readonly object Starting = new();
    private static readonly object Issued = new();
    private const string RememberKey = "fr:remember";

    internal static string? Incoming(HttpContext context) => context.Request.Cookies.TryGetValue(SelectorCookie, out var value) &&
        value.Length == 43 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? value : null;

    internal static bool Matches(HttpContext context, ClaimsPrincipal? principal)
    {
        var id = context.RequestServices.GetRequiredService<TenantRequest>().Route.TenantId.ToString("D");
        return Incoming(context) is { } session && Exactly(principal, TenantClaim, id) && Exactly(principal, SessionClaim, session);
    }

    private static bool Exactly(ClaimsPrincipal? principal, string type, string expected)
    {
        var claims = principal?.FindAll(type).Take(2).ToArray();
        return claims is { Length: 1 } && claims[0].Value == expected;
    }

    internal static void Stamp(CookieSigningInContext context)
    {
        var http = context.HttpContext;
        var tenant = http.RequestServices.GetRequiredService<TenantRequest>().Route.TenantId;
        var session = Incoming(http);
        if (http.Items[Starting] is bool remember)
        {
            if (http.Items[Issued] is not string issued)
            {
                issued = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
                http.Items[Issued] = issued;
                var selector = issued;
                http.Response.OnStarting(() =>
                {
                    if (http.Response.StatusCode is >= 200 and < 300)
                        http.Response.Cookies.Append(SelectorCookie, selector, new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = http.Request.IsHttps,
                            SameSite = SameSiteMode.Strict,
                            Path = "/",
                            MaxAge = TimeSpan.FromHours(12)
                        });
                    return Task.CompletedTask;
                });
            }
            session = issued;
            if (context.Scheme.Name == IdentityConstants.TwoFactorUserIdScheme)
                context.Properties.Items[RememberKey] = remember ? "1" : "0";
        }
        if (session is null || context.Principal is null) throw new TenantTargetException();
        Replace(context.Principal, TenantClaim, tenant.ToString("D"));
        Replace(context.Principal, SessionClaim, session);
    }

    internal static async Task<bool> RememberAfterMfaAsync(HttpContext context, bool legacyValue)
    {
        if (context.RequestServices.GetService<TenantIdentityKeys>() is null) return legacyValue;
        var challenge = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
        return challenge.Succeeded && challenge.Properties?.Items.TryGetValue(RememberKey, out var remember) == true && remember == "1";
    }

    internal static void CopyClaims(ClaimsPrincipal source, ClaimsPrincipal target)
    {
        foreach (var type in new[] { TenantClaim, SessionClaim, TenantSessions.FamilyClaim, TenantSessions.IdClaim, TenantSessions.VersionClaim })
            if (source.FindFirstValue(type) is { } value) Replace(target, type, value);
    }

    internal static void Replace(ClaimsPrincipal principal, string type, string value)
    {
        foreach (var current in principal.Identities)
            foreach (var claim in current.FindAll(type).ToArray())
                current.RemoveClaim(claim);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(type, value));
    }

    // A late response can only write the verified tenant's cookie. The selector changes only on explicit password login.
    internal sealed class TenantCookieManager : ICookieManager
    {
        private readonly ChunkingCookieManager cookies = new();
        private static string Scoped(TenantRoute tenant, string key) => $"{key}.{tenant.TenantId:N}";

        public string? GetRequestCookie(HttpContext context, string key) =>
            context.RequestServices.GetRequiredService<TenantRequest>().BoundRoute is { Surface: TenantSurface.Panel } tenant
                ? cookies.GetRequestCookie(context, Scoped(tenant, key)) : null;
        public void AppendResponseCookie(HttpContext context, string key, string? value, CookieOptions options) =>
            cookies.AppendResponseCookie(context, Scoped(context.RequestServices.GetRequiredService<TenantRequest>().Route, key), value, options);
        public void DeleteCookie(HttpContext context, string key, CookieOptions options) =>
            cookies.DeleteCookie(context, Scoped(context.RequestServices.GetRequiredService<TenantRequest>().Route, key), options);
    }
}

internal sealed class TenantTicketFormat(TenantIdentityKeys keys, IHttpContextAccessor context, string scheme)
    : ISecureDataFormat<AuthenticationTicket>
{
    private TicketDataFormat? Current => context.HttpContext?.RequestServices.GetRequiredService<TenantRequest>().BoundRoute is { } route
        ? new TicketDataFormat(Protector(route))
        : null;

    private IDataProtector Protector(TenantRoute route)
    {
        var protector = keys.ForTenant(route.TenantId).CreateProtector("FirmaRandevu.TenantCookie.v1", scheme);
        return route.SessionEpoch == 0 ? protector : protector.CreateProtector(route.SessionEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public string Protect(AuthenticationTicket data) => Protect(data, null);
    public string Protect(AuthenticationTicket data, string? purpose) =>
        (Current ?? throw new TenantTargetException()).Protect(data, purpose);
    public AuthenticationTicket? Unprotect(string? protectedText) => Unprotect(protectedText, null);
    public AuthenticationTicket? Unprotect(string? protectedText, string? purpose) => Current?.Unprotect(protectedText, purpose);
}

internal sealed class DisabledTenantDelivery : IOwnerEmailVerificationDelivery, IOwnerPasswordResetDelivery
{
    public bool CanDeliver(string email) => false;
    public Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("MT04B sağlayıcı teslimi kapalı.");
    public Task DeliverAsync(string email, string token, DateTimeOffset expiresAt, Guid deliveryId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("MT04B sağlayıcı teslimi kapalı.");
}
