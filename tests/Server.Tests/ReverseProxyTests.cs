using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Server.Infrastructure;
using Xunit;

namespace Server.Tests;

public sealed class ReverseProxyTests
{
    [Theory]
    [InlineData("", "pilot.example.test")]
    [InlineData("0.0.0.0", "pilot.example.test")]
    [InlineData("172.30.42.2/24", "pilot.example.test")]
    [InlineData("172.30.42.2", "*")]
    [InlineData("172.30.42.2", "https://pilot.example.test")]
    public void InvalidTrustConfigurationStopsStartup(string proxy, string host)
    {
        var builder = Builder(proxy, host);
        Assert.Throws<InvalidOperationException>(() => builder.AddTrustedReverseProxy());
    }

    [Theory]
    [InlineData("172.30.42.2", true, true)]
    [InlineData("::ffff:172.30.42.2", true, true)]
    [InlineData("172.30.42.3", true, false)]
    [InlineData("172.30.42.2", false, false)]
    public async Task OnlyKnownSingleHopProxyCanSupplyClientAddressAndHttps(string remote, bool symmetric, bool accepted)
    {
        var builder = Builder("172.30.42.2", "pilot.example.test;localhost");
        builder.WebHost.UseTestServer();
        builder.AddTrustedReverseProxy();
        await using var app = builder.Build();
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
            return next(context);
        });
        app.UseTrustedReverseProxy();
        app.Run(context => context.Response.WriteAsync($"{context.Request.Scheme}|{context.Connection.RemoteIpAddress}|{context.Request.Host}"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://pilot.example.test/probe");
        request.Headers.Add("X-Forwarded-For", symmetric ? "198.51.100.7" : "198.51.100.7, 198.51.100.8");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "attacker.example.test");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(accepted ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        if (accepted)
        {
            Assert.Equal("https|198.51.100.7|pilot.example.test", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.True(response.Headers.Contains("Strict-Transport-Security"));
            Assert.Contains("DENY", response.Headers.GetValues("X-Frame-Options"));
        }
        using var health = await client.GetAsync("http://localhost/health/ready", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public void ExistingNonProxyInstallationsKeepTheirConfiguration()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddTrustedReverseProxy();
    }

    private static WebApplicationBuilder Builder(string proxy, string host)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ReverseProxy:Enabled"] = "true",
            ["ReverseProxy:KnownProxyIp"] = proxy,
            ["AllowedHosts"] = host
        });
        return builder;
    }
}
