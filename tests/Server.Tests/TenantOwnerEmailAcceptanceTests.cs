using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using Npgsql;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantOwnerEmailAcceptanceTests
{
    private const string Email = "owner-mt05a@example.test";
    private const string Password = "Synthetic-Pilot!1794";
    private const string NewPassword = "New-Synthetic-Pilot!2876";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task TwoTenantsVerifyAndResetThroughCapturedMailAndPersistentQuotas()
    {
        var input = JsonSerializer.Deserialize<TenantWorkerTests.Fixture>(await Console.In.ReadLineAsync(Token) ?? "",
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(input);
        Assert.True(Guid.TryParseExact(input.Run, "N", out _));
        Assert.Equal(new[] { "mt05a-a", "mt05a-b" }, input.Tenants.Select(tenant => tenant.Slug));
        Assert.NotEqual(input.Tenants[0].Tenant, input.Tenants[1].Tenant);
        var directory = Path.Combine(OperatorTestEnvironment.RepoRoot(), ".local", $"mt05a-{input.Run}");
        ProvisionedTenantCredential.CheckPrivateDirectory(directory);
        Assert.Equal(directory, TenantRoutingHost.ProjectRoot(directory));
        var local = TenantRoutingHost.LoadLocal(directory);
        await new MtTemporaryPostgres(input.Run, input.Container, input.ImageId, input.PgPort).VerifyAsync(local.Platform, Token);
        var settings = new TenantRoutingSettings
        {
            Platform = local.Platform,
            PlatformPassword = local.PlatformPassword,
            Endpoints = local.Endpoints,
            Credentials = local.Credentials,
            ProvisionedCredentialsDirectory = local.ProvisionedCredentialsDirectory,
            RunDeliveryWorkers = false
        };
        var keys = Path.Combine(directory, ".local", "mt", "mt04b", "owner-email-keys");
        foreach (var target in input.Tenants)
            TenantIdentityKeys.PrivateDirectory(keys, "tenants", target.Tenant.ToString("N"));
        var capture = new Capture();
        var smtp = new IdentityEmailOptions("sender@example.test", "synthetic-secret", "sender@example.test", 3);
        using var cookiesA = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
        using var cookiesB = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
        using var visitorCookies = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
        var a = input.Tenants[0];
        var b = input.Tenants[1];
        string[] codesA;
        string? keyA;
        await using (var app = await StartAsync(true))
        {
            (codesA, keyA) = await SeedAsync(app.Services, a);
            var (codesB, _) = await SeedAsync(app.Services, b);
            using var clientA = Client(app, cookiesA);
            using var clientB = Client(app, cookiesB);
            using var visitor = Client(app, visitorCookies);
            await SignInAsync(clientA, a.Slug, Password, codesA[0]);
            await SignInAsync(clientB, b.Slug, Password, codesB[0]);

            using (var forbidden = await CallAsync(clientA, a.Slug, "/recovery-email/request", new { }, false))
                Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
            capture.FailOnce = true;
            await PostAsync(clientA, a.Slug, "/recovery-email/request", new { }, HttpStatusCode.OK);
            var verify = capture.Take(a.Slug, "/eposta-dogrula", "verify-owner-email");
            await PostAsync(visitor, b.Slug, "/recovery-email/confirm", new { token = verify }, HttpStatusCode.BadRequest);
            await PostAsync(visitor, a.Slug, "/recovery-email/confirm", new { token = verify }, HttpStatusCode.NoContent);
            await PostAsync(visitor, a.Slug, "/recovery-email/confirm", new { token = verify }, HttpStatusCode.BadRequest);

            using var unknown = await CallAsync(visitor, b.Slug, "/password-reset-request", new { email = "unknown@example.test" });
            using var unverified = await CallAsync(visitor, b.Slug, "/password-reset-request", new { email = Email });
            using var queued = await CallAsync(visitor, a.Slug, "/password-reset-request", new { email = Email });
            Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
            Assert.Equal(unknown.StatusCode, unverified.StatusCode);
            Assert.Equal(unknown.StatusCode, queued.StatusCode);
            var unknownBody = await unknown.Content.ReadAsStringAsync(Token);
            Assert.Equal(unknownBody, await unverified.Content.ReadAsStringAsync(Token));
            Assert.Equal(unknownBody, await queued.Content.ReadAsStringAsync(Token));
            Assert.Empty(capture.Links);
        }

        await using (var app = await StartAsync(true))
        {
            using var oldA = Client(app, cookiesA);
            using var oldB = Client(app, cookiesB);
            using var visitor = Client(app, visitorCookies);
            capture.UncertainOnce = true;
            var coordinator = app.Services.GetRequiredService<TenantWorkers>();
            await coordinator.RunPageAsync(Token);
            var reset = capture.Take(a.Slug, "/parola-yenile", "reset-owner-password");
            await coordinator.RunPageAsync(Token);
            Assert.Empty(capture.Links);
            Assert.Equal(3, capture.Attempts);
            await InTenantAsync(app.Services, a, async (db, _) =>
            {
                Assert.Equal(3, await db.IdentityEmailQuotas.Select(quota => quota.Attempts).SingleAsync(Token));
                Assert.Equal(OwnerSelfServiceResetFlow.UncertainDeliveryStatus,
                    await db.OwnerSelfServiceResets.Select(job => job.Status).SingleAsync(Token));
            });
            await InTenantAsync(app.Services, b, async (db, _) => Assert.False(await db.OwnerSelfServiceResets.AnyAsync(Token)));
            var request = new { token = reset, newPassword = NewPassword, confirmPassword = NewPassword };
            await PostAsync(visitor, a.Slug, "/reset-password", request with { token = "X" + reset }, HttpStatusCode.BadRequest);
            await PostAsync(visitor, b.Slug, "/reset-password", request, HttpStatusCode.BadRequest);
            await PostAsync(visitor, a.Slug, "/reset-password", request, HttpStatusCode.NoContent);
            await PostAsync(visitor, a.Slug, "/reset-password", request, HttpStatusCode.BadRequest);
            using (var aSession = await CallAsync(oldA, a.Slug, "/me")) Assert.Equal(HttpStatusCode.Unauthorized, aSession.StatusCode);
            using (var bSession = await CallAsync(oldB, b.Slug, "/me")) Assert.Equal(HttpStatusCode.OK, bSession.StatusCode);
            await InTenantAsync(app.Services, a, async (db, userManager) =>
            {
                var user = await db.Users.SingleAsync(Token);
                Assert.True(user.TwoFactorEnabled);
                Assert.Equal(keyA, await userManager.GetAuthenticatorKeyAsync(user));
                Assert.Equal(codesA.Length - 1, await userManager.CountRecoveryCodesAsync(user));
            });
            await SignInAsync(visitor, a.Slug, NewPassword, codesA[1]);

            // A's uncertain delivery cannot block B, even when both Owners use the same address.
            await PostAsync(oldB, b.Slug, "/recovery-email/request", new { }, HttpStatusCode.OK);
            var verifyB = capture.Take(b.Slug, "/eposta-dogrula", "verify-owner-email");
            await PostAsync(oldB, b.Slug, "/recovery-email/confirm", new { token = verifyB }, HttpStatusCode.NoContent);
            await InTenantAsync(app.Services, b, async (db, _) =>
            {
                Assert.Equal(1, await db.IdentityEmailQuotas.ExecuteUpdateAsync(change => change.SetProperty(quota => quota.Attempts, 3), Token));
            });
            await PostAsync(oldB, b.Slug, "/password-reset-request", new { email = Email }, HttpStatusCode.Accepted);
            await coordinator.RunPageAsync(Token);
            Assert.Equal(4, capture.Attempts);
            Assert.Empty(capture.Links);
            await InTenantAsync(app.Services, b, async (db, _) => Assert.Equal("Failed",
                await db.OwnerSelfServiceResets.Select(job => job.Status).SingleAsync(Token)));
            var rateLimited = false;
            for (var attempt = 0; attempt < 11; attempt++)
            {
                using var expectLimit = await CallAsync(oldB, b.Slug, "/password-reset-request", new { email = "unknown@example.test" });
                if (expectLimit.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    rateLimited = true;
                    break;
                }
                Assert.Equal(HttpStatusCode.Accepted, expectLimit.StatusCode);
            }
            Assert.True(rateLimited);

            await using var platform = local.Platform.Openable(TenantRoutingSettings.PlatformDatabase, "postgres", input.AdminPassword);
            await platform.OpenAsync(Token);
            await using (var check = new NpgsqlCommand("""
                SELECT "Attempts" = 4 AND
                    NOT has_table_privilege('operator_control_router', 'control."OwnerSmtpDailyAttempts"', 'SELECT, INSERT, UPDATE, DELETE') AND
                    NOT has_function_privilege('operator_control_user', 'control.reserve_owner_smtp_attempt()', 'EXECUTE')
                FROM control."OwnerSmtpDailyAttempts" WHERE "UtcDay" = (clock_timestamp() AT TIME ZONE 'UTC')::date
                """, platform)) Assert.True(await check.ExecuteScalarAsync(Token) is true);
            await using (var nearCap = new NpgsqlCommand("""
                UPDATE control."OwnerSmtpDailyAttempts" SET "Attempts" = 99
                WHERE "UtcDay" = (clock_timestamp() AT TIME ZONE 'UTC')::date
                """, platform)) Assert.Equal(1, await nearCap.ExecuteNonQueryAsync(Token));
            var resolver = app.Services.GetRequiredService<TenantResolver>();
            Assert.Single(await Task.WhenAll(resolver.ReserveOwnerSmtpAttemptAsync(Token), resolver.ReserveOwnerSmtpAttemptAsync(Token)),
                reserved => reserved);
        }

        await using (var app = await StartAsync(false))
        {
            Assert.False(await app.Services.GetRequiredService<TenantResolver>().ReserveOwnerSmtpAttemptAsync(Token));
            using var visitor = Client(app, visitorCookies);
            using var options = await CallAsync(visitor, a.Slug, "/password-reset-options");
            Assert.False((await options.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("available").GetBoolean());
            using var session = await CallAsync(visitor, a.Slug, "/me");
            Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        }

        async Task<WebApplication> StartAsync(bool enabled)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development, ContentRootPath = directory });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticManagement" });
            builder.Logging.ClearProviders();
            builder.AddTrustedReverseProxy();
            TenantRoutingHost.Add(builder, settings);
            builder.AddTenantApplicationIdentity(settings, keys);
            if (enabled)
            {
                builder.Services.AddTenantOwnerSmtp(new(smtp, input.Tenants.Select(tenant => tenant.Tenant)));
                builder.Services.AddSingleton<IIdentityEmailTransport>(capture);
            }
            builder.Services.AddSingleton<AppointmentPendingWorker>();
            builder.Services.AddSingleton<OwnerResetDeliveryWorker>();
            builder.Services.AddSingleton<TenantWorkers>();
            var application = builder.Build();
            TenantRoutingHost.Map(application, tenantIdentity: true, tenantManagement: true);
            await application.StartAsync(Token);
            return application;
        }
    }

    private static async Task<(string[] Codes, string? Key)> SeedAsync(IServiceProvider services, TenantWorkerTests.Target tenant)
    {
        string[] codes = [];
        string? key = null;
        await InTenantAsync(services, tenant, async (db, users) =>
        {
            var owner = await db.Users.SingleAsync(Token);
            Assert.Equal(Email, owner.Email);
            owner.PasswordHash = users.PasswordHasher.HashPassword(owner, Password);
            Assert.True((await users.UpdateAsync(owner)).Succeeded);
            Assert.True((await users.ResetAuthenticatorKeyAsync(owner)).Succeeded);
            Assert.True((await users.SetTwoFactorEnabledAsync(owner, true)).Succeeded);
            codes = Assert.IsAssignableFrom<IEnumerable<string>>(await users.GenerateNewTwoFactorRecoveryCodesAsync(owner, 4)).ToArray();
            key = Assert.IsType<string>(await users.GetAuthenticatorKeyAsync(owner));
        });
        return (codes, key);
    }

    private static async Task InTenantAsync(IServiceProvider services, TenantWorkerTests.Target tenant,
        Func<AppDbContext, UserManager<AppUser>, Task> operation)
    {
        await using var scope = services.CreateAsyncScope();
        Assert.True(await services.GetRequiredService<TenantResolver>().ExecuteAsync(scope.ServiceProvider, TenantSurface.Panel,
            tenant.Slug, true, tenant.Tenant, _ => operation(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>()), Token));
    }

    private static HttpClient Client(WebApplication app, HttpClientHandler handler) => new(handler, disposeHandler: false)
    { BaseAddress = new Uri(Assert.Single(app.Urls)), Timeout = TimeSpan.FromSeconds(18) };

    private static async Task<HttpResponseMessage> CallAsync(HttpClient client, string slug, string path, object? body = null, bool csrf = true)
    {
        using var message = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, $"/isletme/{slug}/api/auth{path}");
        message.Headers.Host = $"{TenantRoutePath.PanelHost}:{client.BaseAddress?.Port}";
        if (body is not null)
        {
            message.Content = JsonContent.Create(body);
            message.Headers.Add("Origin", $"http://{message.Headers.Host}");
            if (csrf)
            {
                using var proof = await CallAsync(client, slug, "/csrf");
                Assert.Equal(HttpStatusCode.OK, proof.StatusCode);
                message.Headers.Add("X-CSRF-TOKEN", (await proof.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString());
            }
        }
        return await client.SendAsync(message, Token);
    }

    private static async Task PostAsync(HttpClient client, string slug, string path, object body, HttpStatusCode expected)
    {
        using var result = await CallAsync(client, slug, path, body);
        Assert.Equal(expected, result.StatusCode);
    }

    private static async Task SignInAsync(HttpClient client, string slug, string password, string code)
    {
        await PostAsync(client, slug, "/login", new { email = Email, password }, HttpStatusCode.Accepted);
        await PostAsync(client, slug, "/mfa/recovery-login", new { code }, HttpStatusCode.NoContent);
    }

    private sealed class Capture : IIdentityEmailTransport
    {
        public ConcurrentQueue<Uri> Links { get; } = new();
        public int Attempts { get; private set; }
        public bool FailOnce { get; set; }
        public bool UncertainOnce { get; set; }

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            deadline.ThrowIfCancellationRequested();
            Attempts++;
            Assert.Equal(Email, Assert.Single(message.To.Mailboxes).Address);
            if (FailOnce)
            {
                FailOnce = false;
                throw new IdentityEmailDeliveryException(true);
            }
            var body = Assert.IsType<string>(message.TextBody);
            Links.Enqueue(new(Assert.Single(body.Split('\n'), line => line.StartsWith("https://", StringComparison.Ordinal)).Trim()));
            if (UncertainOnce)
            {
                UncertainOnce = false;
                throw new IdentityEmailDeliveryException(false, deliveryUncertain: true);
            }
            return Task.CompletedTask;
        }

        public string Take(string slug, string page, string purpose)
        {
            Assert.True(Links.TryDequeue(out var link));
            Assert.Equal(ProductionRuntime.PanelHost, link.Host);
            Assert.Equal($"/isletme/{slug}{page}", link.AbsolutePath);
            Assert.Empty(link.Query);
            Assert.StartsWith($"#{purpose}=", link.Fragment, StringComparison.Ordinal);
            return Uri.UnescapeDataString(link.Fragment[(purpose.Length + 2)..]);
        }
    }
}
