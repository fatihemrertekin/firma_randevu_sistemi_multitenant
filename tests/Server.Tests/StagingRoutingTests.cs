using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Server.Infrastructure;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class StagingRoutingTests
{
    [Theory]
    [InlineData("Staging", "SingleTenant")]
    [InlineData("Development", "Staging")]
    [InlineData("Production", "Staging")]
    public void StagingAndExistingModesCannotBeMixed(string environment, string mode)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["TenantRouting:Mode"] = mode;
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, []));
    }

    [Fact]
    public void StagingCannotUseTheLegacyDatabaseOrCustomListener()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Staging });
        builder.Configuration["TenantRouting:Mode"] = TenantStaging.Mode;
        builder.Configuration["ConnectionStrings:AppDatabase"] = "Host=127.0.0.1;Port=1";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, []));
        builder.Configuration["ConnectionStrings:AppDatabase"] = null;
        builder.Configuration["Kestrel:Endpoints:Http:Url"] = "http://127.0.0.1:8081";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, []));
    }

    [Fact]
    public void StagingUsesDistinctMarkerAndFullTlsWithoutPooling()
    {
        var endpoint = new TenantEndpoint
        {
            LoopbackPort = 5432,
            ServerAddress = "172.30.50.4",
            TlsHost = "stg01-tenant-db",
            RootCertificate = "/run/staging-config/postgres-ca.crt",
            PlatformMarker = TenantStaging.PlatformMarker
        };
        using var connection = endpoint.Openable("firma_randevu_mt_platform", "operator_control_router", new string('a', 64));
        var settings = new NpgsqlConnectionStringBuilder(connection.ConnectionString);
        Assert.Equal("stg01-tenant-db", settings.Host);
        Assert.Equal(SslMode.VerifyFull, settings.SslMode);
        Assert.Equal(endpoint.RootCertificate, settings.RootCertificate);
        Assert.False(settings.Pooling);
        Assert.True(ReverseProxyExtensions.IsStagingPrivateAddress(IPAddress.Parse("172.30.50.4")));
        Assert.False(ReverseProxyExtensions.IsStagingPrivateAddress(IPAddress.Loopback));
    }
}
