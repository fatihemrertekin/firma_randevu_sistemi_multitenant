using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Server.Infrastructure;

public static class ReverseProxyExtensions
{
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
