using System.Diagnostics.Metrics;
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
    [InlineData(false, "Batch", false)]
    [InlineData(false, "PlatformPool", false)]
    [InlineData(false, "Combined", true)]
    [InlineData(true, "PlatformPool", true)]
    [InlineData(true, null, true)]
    public void StagingPoolOptInDoesNotChangeTheSyntheticExperimentGate(bool local, string? experiment, bool pool)
        => Assert.Throws<InvalidOperationException>(() => TenantStaging.ValidatePerformanceMode(local, experiment, pool));

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(false, null, true)]
    [InlineData(true, "PlatformPool", false)]
    public void SupportedModesUseSeparateOptInPaths(bool local, string? experiment, bool pool)
        => TenantStaging.ValidatePerformanceMode(local, experiment, pool);

    [Theory]
    [InlineData("Staging", "SingleTenant")]
    [InlineData("Development", "Staging")]
    [InlineData("Production", "Staging")]
    [InlineData("Staging", ProductionRuntime.Mode)]
    [InlineData("Development", ProductionRuntime.Mode)]
    public void StagingAndExistingModesCannotBeMixed(string environment, string mode)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["TenantRouting:Mode"] = mode;
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Fact]
    public void StagingCannotUseTheLegacyDatabaseOrCustomListener()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Staging });
        builder.Configuration["TenantRouting:Mode"] = TenantStaging.Mode;
        builder.Configuration["ConnectionStrings:AppDatabase"] = "Host=127.0.0.1;Port=1";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
        builder.Configuration["ConnectionStrings:AppDatabase"] = null;
        builder.Configuration["Kestrel:Endpoints:Http:Url"] = "http://127.0.0.1:8081";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Fact]
    public void ExplicitProductionProfileCannotFallBackToSingleTenant()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration["TenantRouting:Mode"] = "SingleTenant";
        Assert.False(TenantRoutingHost.SelectTenantRouting(builder, []));
        builder.Configuration["MultiTenantProduction:ConfigurationDirectory"] = ProductionRuntime.ConfigurationRoot;
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
        builder.Configuration["TenantRouting:Mode"] = ProductionRuntime.Mode;
        Assert.True(TenantRoutingHost.SelectTenantRouting(builder, []));
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, ["bootstrap-owner"]));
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

    [Fact]
    public void PerformanceHistogramIsOptInAndOnlyEmitsTheStageTag()
    {
        var observations = new List<KeyValuePair<string, object?>[]>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, active) =>
        {
            if (instrument.Meter.Name == TenantPerformance.MeterName) active.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            if (tags.Length == 1 && Equals(tags[0].Value, "test.stage")) observations.Add(tags.ToArray());
        });
        listener.Start();
        using (TenantPerformance.Disabled.Measure("test.stage")) { }
        Assert.Empty(observations);
        using (new TenantPerformance(true).Measure("test.stage")) { }
        var tag = Assert.Single(Assert.Single(observations));
        Assert.Equal("stage", tag.Key);
        Assert.Equal("test.stage", tag.Value);
    }

    [Fact]
    public void InvalidatedPlatformPoolStaysRetiredUntilProcessRestart()
    {
        var current = true;
        var endpoint = new TenantEndpoint
        {
            LoopbackPort = 5432,
            ServerAddress = "172.30.50.4",
            TlsHost = "stg01-tenant-db",
            RootCertificate = "/run/staging-config/postgres-ca.crt"
        };
        var settings = new TenantRoutingSettings
        {
            Platform = endpoint,
            PlatformPassword = new string('a', 64),
            Endpoints = [],
            Credentials = [],
            PlatformPoolInputsCurrent = () => current
        };
        using var platform = new TenantPlatformConnections(settings);
        using var connection = platform.CreateConnection();
        var actual = new NpgsqlConnectionStringBuilder(connection.ConnectionString);
        Assert.True(actual.Pooling);
        Assert.False(actual.NoResetOnClose);
        Assert.Equal(2, actual.MaxPoolSize);
        Assert.Equal(TenantRoutingSettings.PlatformDatabase, actual.Database);
        Assert.Equal(TenantRoutingSettings.RouterRole, actual.Username);
        current = false;
        Assert.Throws<TenantTargetException>(() => platform.EnsureCurrent());
        current = true;
        Assert.Throws<TenantTargetException>(() => platform.CreateConnection());
    }
}
