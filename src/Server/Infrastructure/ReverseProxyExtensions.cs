using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Server.Infrastructure;

public static class ReverseProxyExtensions
{
    public static bool IsStagingPrivateAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
            bytes[0] == 192 && bytes[1] == 168);
    }

    public static void UseStagingProxyPeer(this WebApplication app, IPAddress proxy) => app.Use(async (context, next) =>
    {
        var peer = context.Connection.RemoteIpAddress;
        if (peer?.IsIPv4MappedToIPv6 == true) peer = peer.MapToIPv4();
        var localProbe = peer is not null && IPAddress.IsLoopback(peer) &&
            (context.Request.Path == "/health/ready" || context.Request.Path == "/health/live");
        var forwardedHost = context.Request.Headers["X-Forwarded-Host"];
        if (!localProbe && (!proxy.Equals(peer) || forwardedHost.Count > 1 ||
            forwardedHost.Count == 1 && !string.Equals(forwardedHost[0], context.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(context);
    });

    public static void AddTrustedReverseProxy(this WebApplicationBuilder builder)
    {
        if (!builder.Configuration.GetValue<bool>("ReverseProxy:Enabled")) return;
        if (!IPAddress.TryParse(builder.Configuration["ReverseProxy:KnownProxyIp"], out var proxy) ||
            proxy.Equals(IPAddress.Any) || proxy.Equals(IPAddress.IPv6Any))
            throw new InvalidOperationException("ReverseProxy:KnownProxyIp tek bir proxy IP adresi olmalı.");
        var hosts = builder.Configuration["AllowedHosts"]?.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (hosts is null || hosts.Length == 0 || hosts.Any(host => Uri.CheckHostName(host) == UriHostNameType.Unknown))
            throw new InvalidOperationException("Reverse proxy için AllowedHosts açık host adlarından oluşmalı.");
        if (string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Otomatik forwarded headers yerine açık proxy güven listesi kullanın.");
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.RequireHeaderSymmetry = true;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            options.KnownProxies.Add(proxy);
            options.KnownProxies.Add(proxy.MapToIPv6());
        });
    }

    public static void UseTrustedReverseProxy(this WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("ReverseProxy:Enabled")) return;
        app.UseForwardedHeaders();
        app.UseHsts();
        app.Use(async (context, next) =>
        {
            // Container probes use HTTP; all product requests must arrive through TLS.
            if (!context.Request.IsHttps && context.Request.Path != "/health/live" && context.Request.Path != "/health/ready")
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers.XFrameOptions = "DENY";
            await next(context);
        });
    }
}
