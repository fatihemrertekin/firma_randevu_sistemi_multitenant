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
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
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
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Theory]
    [InlineData("Development", "SingleTenant")]
    [InlineData("Development", "Synthetic")]
    [InlineData("Development", "SyntheticIdentity")]
    [InlineData("Production", "SyntheticManagement")]
    public void BookingOptInRequiresSyntheticManagementInDevelopment(string environment, string mode)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TenantRouting:Mode"] = mode,
            [TenantPublicBookingEndpoints.ConfigurationKey] = "true"
        });
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Fact]
    public async Task RateLimitedTenantLoginDocumentCanRetryWithoutRepeatingThePasswordPost()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("fr-mt06-login-");
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticManagement" });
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
            await app.StartAsync(token);
            using var client = app.GetTestClient();
            client.DefaultRequestHeaders.Host = TenantRoutePath.PanelHost;
            for (var index = 0; index < 120; index++)
            {
                using var permitted = await client.GetAsync("/health/live", token);
                Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
            }

            using var document = await client.GetAsync("/isletme/test-a/giris", token);
            Assert.Equal(HttpStatusCode.TooManyRequests, document.StatusCode);
            Assert.Equal("text/html", document.Content.Headers.ContentType?.MediaType);
            Assert.True(document.Headers.CacheControl?.NoStore);
            Assert.InRange(document.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
            Assert.Contains(";url=?giris-tekrar=1", await document.Content.ReadAsStringAsync(token), StringComparison.Ordinal);
            Assert.False(document.Headers.Contains("Set-Cookie"));

            using var repeat = await client.GetAsync("/isletme/test-a/giris?giris-tekrar=1", token);
            Assert.Equal(HttpStatusCode.TooManyRequests, repeat.StatusCode);
            Assert.DoesNotContain("http-equiv", await repeat.Content.ReadAsStringAsync(token), StringComparison.Ordinal);

            using var post = await client.PostAsync("/isletme/test-a/api/auth/login", null, token);
            Assert.Equal(HttpStatusCode.TooManyRequests, post.StatusCode);
            Assert.Equal("", await post.Content.ReadAsStringAsync(token));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ManagementInventoryRequiresExplicitClassAndDoesNotPublishOtherSurfaces(bool kestrel, bool booking)
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("fr-mt05a-");
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
            using var files = new PhysicalFileProvider(directory.FullName);
            builder.Environment.WebRootFileProvider = files;
            var assets = Directory.CreateDirectory(Path.Combine(directory.FullName, "assets"));
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "index-Ab12.js"), "export {};", token);
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "mt-static-index-A1b2C3d4.js"), "export {};", token);
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "mt-static-index-A1b2C3d4.css"), "body {}", token);
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "mt-static-settings.module-A1b2C3d4.js"), "export {};", token);
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "mt-static-index-Ab12.js"), "export {};", token);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "index.html"), "<div id=\"root\"></div>", token);
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TenantRouting:Mode"] = "SyntheticManagement",
                [TenantPublicBookingEndpoints.ConfigurationKey] = booking.ToString()
            });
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
            Assert.Equal(booking, product.Any(endpoint => endpoint.RoutePattern.RawText == "/isletme/{slug}/api/subscription"));
            var book = endpoints.Where(endpoint =>
                endpoint.Metadata.GetMetadata<TenantManagementEndpoints>() == TenantManagementEndpoints.BookingApi).ToArray();
            string[] bookingPaths = [
                "/appointments", "/appointments/{id:guid}", "/appointments/{id:guid}/access", "/appointments/{id:guid}/cancel",
                "/appointments/{id:guid}/session", "/appointments/{id:guid}/session/forget",
                "/availability", "/catalog", "/csrf", "/staff"
            ];
            Assert.Equal(booking ? bookingPaths.Select(path => "/{slug}/api/public-booking" + path) : [],
                book.Select(endpoint => endpoint.RoutePattern.RawText).Order(StringComparer.Ordinal));
            Assert.All(book, endpoint =>
            {
                Assert.Equal(TenantSurface.Booking, endpoint.Metadata.GetMetadata<TenantSurfaceMetadata>()?.Surface);
                Assert.Equal(TenantRoutePath.BookingHost, Assert.Single(endpoint.Metadata.GetMetadata<IHostMetadata>()!.Hosts));
                Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            });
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
            using (var asset = new HttpRequestMessage(HttpMethod.Get, "/assets/index-Ab12.js"))
            {
                var host = booking ? TenantRoutePath.BookingHost : TenantRoutePath.PanelHost;
                asset.Headers.Host = kestrel ? $"{host}:{client.BaseAddress!.Port}" : host;
                using var response = await client.SendAsync(asset, token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal("export {};", await response.Content.ReadAsStringAsync(token));
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
            foreach (var host in booking ? new[] { TenantRoutePath.PanelHost, TenantRoutePath.BookingHost } : [TenantRoutePath.PanelHost])
            {
                foreach (var name in new[] { "index-A1b2C3d4.js", "index-A1b2C3d4.css", "settings.module-A1b2C3d4.js" })
                {
                    using var asset = new HttpRequestMessage(HttpMethod.Get, $"/assets/mt-static-{name}");
                    asset.Headers.Host = kestrel ? $"{host}:{client.BaseAddress!.Port}" : host;
                    using var response = await client.SendAsync(asset, token);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
                    Assert.False(response.Headers.Contains("Set-Cookie"));
                }
            }
            foreach (var (host, path, status) in new[]
            {
                (TenantRoutePath.PanelHost, "/giris", HttpStatusCode.OK),
                (TenantRoutePath.PanelHost, "/assets/mt-static-index-Ab12.js", HttpStatusCode.OK),
                (TenantRoutePath.PanelHost, "/assets/mt-static-missing-A1b2C3d4.js", HttpStatusCode.NotFound),
                ("invalid.test", "/assets/mt-static-index-A1b2C3d4.js", HttpStatusCode.NotFound)
            })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Host = kestrel && host != "invalid.test" ? $"{host}:{client.BaseAddress!.Port}" : host;
                using var response = await client.SendAsync(request, token);
                Assert.Equal(status, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
            }
            foreach (var (host, path) in new[]
            {
                (TenantRoutePath.PanelHost, "/api/not-classified"),
                (TenantRoutePath.PanelHost, "/isletme/test-a/api/not-classified"),
                (TenantRoutePath.PanelHost, "/isletme/test-a/api/inexistent"),
                (TenantRoutePath.PanelHost, "/api/services"),
                (TenantRoutePath.PanelHost, "/isletme/admin/api/services"),
                (TenantRoutePath.BookingHost, "/isletme/test-a/api/services"),
                (TenantRoutePath.BookingHost, "/api/public-booking/catalog"),
                (TenantRoutePath.BookingHost, "/admin/api/public-booking/catalog"),
                (TenantRoutePath.PanelHost, "/test-a/api/public-booking/catalog"),
                (TenantRoutePath.BookingHost, "/test-a/api/auth/csrf"),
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
