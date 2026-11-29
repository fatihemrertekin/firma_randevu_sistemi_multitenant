using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Server.Features.Identity;
using Server.Infrastructure;
using Server.Tests.Support;
using SubscriptionOperator.Control;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantManagementEndpointsTests
{
    [Fact]
    public void DeploymentAndEfUseTheSameAdditiveProductProofSql()
    {
        var options = new DbContextOptionsBuilder<OperatorControlDb>();
        OperatorControlDb.Configure(options, "Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline");
        using var db = new OperatorControlDb(options.Options);
        Assert.Equal(TenantDatabaseVerification.PlatformMigrations.Append(TenantDatabaseVerification.ProductPlatformMigration),
            db.Database.GetMigrations());
        var assembly = db.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(
            assembly.Migrations[TenantDatabaseVerification.ProductPlatformMigration], db.Database.ProviderName!);
        var proof = Assert.IsType<SqlOperation>(Assert.Single(migration.UpOperations)).Sql.ReplaceLineEndings("\n");
        var path = Path.Combine(OperatorTestEnvironment.RepoRoot(), "deploy", "operator-control", "migrations.sql");
        Assert.Contains(proof, File.ReadAllText(path).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains(proof, db.GetService<IMigrator>().GenerateScript(
            TenantDatabaseVerification.PlatformMigration, TenantDatabaseVerification.ProductPlatformMigration).ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production", false, false)]
    [InlineData("Development", true, false)]
    [InlineData("Development", false, true)]
    public void ManagementRejectsProductionLegacyDatabaseAndAlternateListener(string environment, bool legacy, bool listener)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticManagement" });
        if (legacy) builder.Configuration["ConnectionStrings:AppDatabase"] = "legacy-not-allowed";
        if (listener) builder.Configuration["Kestrel:Endpoints:Override:Url"] = "http://127.0.0.1:1";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, []));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManagementInventoryRequiresExplicitClassAndDoesNotPublishOtherSurfaces(bool kestrel)
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("fr-mt05a-");
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticManagement" });
            if (!kestrel) builder.WebHost.UseTestServer();
            builder.AddTrustedReverseProxy();
            var settings = new TenantRoutingSettings
            {
                Platform = new TenantEndpoint { LoopbackPort = 1, ServerAddress = "127.0.0.1" },
                PlatformPassword = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                Credentials = [],
                Endpoints = []
            };
            TenantRoutingHost.Add(builder, settings);
            builder.AddTenantApplicationIdentity(settings, directory.FullName);
            await using var app = builder.Build();
            TenantRoutingHost.Map(app, tenantIdentity: true, tenantManagement: true);
            var accidentalCalls = 0;
            app.MapGet("/api/not-classified", () => Interlocked.Increment(ref accidentalCalls));
            app.MapTenantSurface(TenantSurface.Panel)
                .MapGet("/api/not-classified", () => Interlocked.Increment(ref accidentalCalls));
            await app.StartAsync(token);

            var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToArray();
            var product = endpoints.Where(endpoint =>
                endpoint.Metadata.GetMetadata<TenantManagementEndpoints>() == TenantManagementEndpoints.Product).ToArray();
            Assert.NotEmpty(product);
            Assert.All(product, endpoint =>
            {
                var path = endpoint.RoutePattern.RawText!;
                Assert.StartsWith("/isletme/{slug}/api/", path);
                Assert.Equal(TenantSurface.Panel, endpoint.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface);
                Assert.Equal(TenantRoutePath.PanelHost, Assert.Single(endpoint.Metadata.GetMetadata<IHostMetadata>()!.Hosts));
                Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
                Assert.Contains(path.Split('/')[4], new[] { "auth", "staff-accounts", "staff-invitations", "staff-password-resets",
                    "business-profile", "business-hours", "booking-policy", "services", "staff-members", "appointments", "audit-log", "subscription" });
                if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
                    Assert.Contains(path, new[] { "/isletme/{slug}/api/auth/login", "/isletme/{slug}/api/auth/logout",
                        "/isletme/{slug}/api/auth/password-reset-options", "/isletme/{slug}/api/auth/password-reset-request",
                        "/isletme/{slug}/api/auth/reset-password", "/isletme/{slug}/api/auth/recovery-email/confirm",
                        "/isletme/{slug}/api/auth/mfa/status", "/isletme/{slug}/api/auth/mfa/login",
                        "/isletme/{slug}/api/auth/mfa/recovery-login", "/isletme/{slug}/api/staff-invitations/accept",
                        "/isletme/{slug}/api/staff-password-resets/complete" });
            });
            Assert.DoesNotContain(product, endpoint => endpoint.RoutePattern.RawText!.Contains("/reminder", StringComparison.Ordinal));
            Assert.DoesNotContain(product, endpoint => endpoint.RoutePattern.RawText == "/isletme/{slug}/api/subscription");
            var probe = Assert.Single(endpoints, endpoint =>
                endpoint.Metadata.GetMetadata<TenantManagementEndpoints>() == TenantManagementEndpoints.Probe);
            Assert.Equal("/isletme/{slug}/api/auth/csrf", probe.RoutePattern.RawText);

            using var client = kestrel
                ? new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                    { BaseAddress = new Uri(Assert.Single(app.Urls)) }
                : app.GetTestClient();
            using (var live = new HttpRequestMessage(HttpMethod.Get, "/health/live"))
            {
                live.Headers.Host = kestrel ? $"{TenantRoutePath.PanelHost}:{client.BaseAddress!.Port}" : TenantRoutePath.PanelHost;
                using var response = await client.SendAsync(live, token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            foreach (var (host, path) in new[]
            {
                (TenantRoutePath.PanelHost, "/api/not-classified"),
                (TenantRoutePath.PanelHost, "/isletme/test-a/api/not-classified"),
                (TenantRoutePath.PanelHost, "/isletme/test-a/api/inexistent"),
                (TenantRoutePath.PanelHost, "/api/services"),
                (TenantRoutePath.PanelHost, "/isletme/admin/api/services"),
                (TenantRoutePath.BookingHost, "/isletme/test-a/api/services"),
                ("invalid.test", "/isletme/test-a/api/services")
            })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Host = kestrel ? $"{host}:{client.BaseAddress!.Port}" : host;
                using var response = await client.SendAsync(request, token);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
            Assert.Equal(0, accidentalCalls);
        }
        finally { directory.Delete(recursive: true); }
    }
}
