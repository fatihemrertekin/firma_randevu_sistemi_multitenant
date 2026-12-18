using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;
using static Server.Features.Scheduling.PublicBookingOtp;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class PublicBookingOtpTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Production", "MultiTenantProduction", true)]
    [InlineData("Production", "SyntheticManagement", true)]
    [InlineData("Staging", "SyntheticManagement", true)]
    [InlineData("Development", "SingleTenant", true)]
    [InlineData("Development", "SyntheticManagement", false)]
    public void StartupRejectsOtpOutsideEnabledSyntheticBooking(string environment, string mode, bool booking)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["TenantRouting:Mode"] = mode;
        builder.Configuration[TenantPublicBookingEndpoints.ConfigurationKey] = booking.ToString();
        builder.Configuration[PublicBookingOtpEndpoints.ConfigurationKey] = "true";
        builder.Services.AddSingleton<IBookingOtpTransport>(new FakeTransport());
        var failure = Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
        Assert.Equal("Yerel telefon doğrulaması açık sentetik rezervasyon gerektirir.", failure.Message);
    }

    [Fact]
    public async Task VerificationIsSingleUseAndConsumptionRollsBackWithTheBooking()
    {
        await using var a = new BookingTestFixture.Fixture();
        await using var b = new BookingTestFixture.Fixture();
        await PrepareAsync(a);
        await PrepareAsync(b);
        var keys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32));
        var bearer = NewScope(Guid.NewGuid(), 1);
        var other = bearer with { TenantId = Guid.NewGuid() };
        var sendId = Guid.NewGuid();
        var transport = new FakeTransport();

        await using (var db = a.Db())
        {
            Assert.Equal(SendResult.Reserved, await new PublicBookingOtp(db, keys, a.Clock).IssueAsync(bearer, sendId, transport, Token));
            var saved = await db.PublicBookingOtpChallenges.AsNoTracking().SingleAsync(Token);
            Assert.Equal(64, saved.CodeHash?.Length);
            Assert.NotEqual(bearer.Phone, saved.PhoneHash);
            Assert.NotEqual(bearer.Session, saved.SessionHash);
            Assert.Empty(await db.Appointments.ToArrayAsync(Token));
        }
        var code = transport.Codes[sendId];
        async Task<bool> Verify(BookingTestFixture.Fixture fixture, Scope scope)
        {
            await using var db = fixture.Db();
            return await new PublicBookingOtp(db, keys, fixture.Clock).VerifyAsync(scope, sendId, code, Token);
        }
        Assert.False(await Verify(b, other));
        Assert.False(await Verify(a, other));
        Assert.False(await Verify(a, bearer with { Phone = "+905000000002" }));
        Assert.False(await Verify(a, bearer with { RequestKey = Guid.NewGuid() }));
        Assert.False(await Verify(a, bearer with { Session = "copied-grant-different-browser" }));
        Assert.Single(await Task.WhenAll(Verify(a, bearer), Verify(a, bearer)), valid => valid);
        Assert.False(await Verify(a, bearer));

        async Task<bool> Consume(bool commit)
        {
            await using var db = a.Db();
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await PublicBookingQuota.LockAsync(db, Token);
            var allowed = await new PublicBookingOtp(db, keys, a.Clock).ConsumeAsync(bearer, a.Clock.Now, Token);
            await db.SaveChangesAsync(Token);
            if (commit) await transaction.CommitAsync(Token);
            return allowed;
        }
        Assert.True(await Consume(commit: false));
        Assert.Single(await Task.WhenAll(Consume(commit: true), Consume(commit: true)), allowed => allowed);
        await using var savedDb = a.Db();
        var consumed = await savedDb.PublicBookingOtpChallenges.SingleAsync(Token);
        Assert.Null(consumed.CodeHash);
        Assert.Equal(a.Clock.Now, consumed.ConsumedAt);
        await using var otherDb = b.Db();
        Assert.Empty(await otherDb.PublicBookingOtpChallenges.ToArrayAsync(Token));
    }

    [Fact]
    public async Task ResendCooldownExpiryAttemptsAndUncertainDeliverySurviveNewContexts()
    {
        await using var fixture = new BookingTestFixture.Fixture();
        await PrepareAsync(fixture);
        var keys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32));
        var transport = new FakeTransport();
        var scope = NewScope(Guid.NewGuid(), 3);
        var sendId = Guid.NewGuid();
        async Task<SendResult> Issue(Guid id, Scope target)
        {
            await using var db = fixture.Db();
            return await new PublicBookingOtp(db, keys, fixture.Clock).IssueAsync(target, id, transport, Token);
        }
        async Task<bool> Verify(Guid id, string code)
        {
            await using var db = fixture.Db();
            return await new PublicBookingOtp(db, keys, fixture.Clock).VerifyAsync(scope, id, code, Token);
        }

        transport.FailNext = true;
        await Assert.ThrowsAsync<BookingOtpDeliveryException>(() => Issue(sendId, scope));
        Assert.Equal(SendResult.Duplicate, await Issue(sendId, scope));
        Assert.Single(transport.Codes);
        Assert.Equal(SendResult.Limited, await Issue(Guid.NewGuid(), scope with { RequestKey = Guid.NewGuid(), Session = "new-browser" }));
        fixture.Clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(SendResult.Denied, await Issue(Guid.NewGuid(), scope with { Session = "wrong-browser" }));
        var secondId = Guid.NewGuid();
        Assert.Equal(SendResult.Reserved, await Issue(secondId, scope));
        Assert.False(await Verify(sendId, transport.Codes[sendId]));
        var secondCode = transport.Codes[secondId];
        var wrong = secondCode == "000000" ? "111111" : "000000";
        for (var i = 0; i < AttemptLimit; i++) Assert.False(await Verify(secondId, wrong));
        Assert.False(await Verify(secondId, secondCode));
        fixture.Clock.Now += TimeSpan.FromMinutes(1);
        var thirdId = Guid.NewGuid();
        Assert.Equal(SendResult.Reserved, await Issue(thirdId, scope));
        fixture.Clock.Now += CodeLifetime;
        Assert.False(await Verify(thirdId, transport.Codes[thirdId]));

        var expiredBeforeCount = fixture.Clock.Now;
        Assert.Equal(SendResult.Reserved, await Issue(Guid.NewGuid(), scope));
        fixture.Clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(SendResult.Reserved, await Issue(Guid.NewGuid(), scope));
        fixture.Clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(SendResult.Limited, await Issue(Guid.NewGuid(), scope with { RequestKey = Guid.NewGuid(), Session = "another-browser" }));
        fixture.Clock.Now = expiredBeforeCount + TimeSpan.FromDays(1);
        Assert.Equal(SendResult.Reserved, await Issue(Guid.NewGuid(), scope));
    }

    [Fact]
    public Task BookingHttpFlowRequiresOtpAndKeepsPendingPolicyQuotaAndReceipt() => BookingFlowAsync(browser: false);

    [Fact(Explicit = true)]
    public Task MobileChromeUsesTheRealOtpApiWithSyntheticDelivery() => BookingFlowAsync(browser: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task BookingWithoutOtpKeepsApprovalAndReceiptWithoutVerification(bool requiresApproval) =>
        BookingFlowAsync(browser: false, otpEnabled: false, requiresApproval);

    [Fact(Explicit = true)]
    public Task MobileChromeBooksAndRecoversResultsWithoutOtp() =>
        BookingFlowAsync(browser: true, otpEnabled: false, requiresApproval: false);

    private static async Task BookingFlowAsync(bool browser, bool otpEnabled = true, bool requiresApproval = true)
    {
        await using var fixture = new BookingTestFixture.Fixture();
        await PrepareAsync(fixture);
        fixture.Clock.Now = DateTimeOffset.UtcNow;
        var tenant = Guid.NewGuid();
        var transport = new FakeTransport();
        var rolePassword = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var slug = "fir53-synthetic";
        var route = new TenantRoute(TenantSurface.Booking, slug, tenant, Revision: 1);
        var credential = new TenantCredential
        {
            TenantId = tenant,
            Database = fixture.DatabaseName,
            Role = "app_user",
            Password = rolePassword,
            EndpointReference = "fir53-synthetic"
        };
        TenantEndpoint endpoint;
        await using (var db = fixture.Db())
        {
            Assert.Equal("p02_recovery", db.Database.GetDbConnection().Database);
            var address = await db.Database.SqlQueryRaw<string>(
                """SELECT host(inet_server_addr()) AS "Value" """).SingleAsync(Token);
            endpoint = new TenantEndpoint { LoopbackPort = fixture.Database.GetMappedPublicPort(5432), ServerAddress = address };
            // Yerleştirilen değerler yalnız bu geçici PostgreSQL koşusu için üretilir.
            var setup = $"""
                CREATE ROLE fir53_owner NOLOGIN;
                CREATE ROLE app_user LOGIN NOINHERIT PASSWORD '{rolePassword}';
                ALTER DATABASE p02_recovery OWNER TO fir53_owner;
                ALTER DATABASE p02_recovery SET app.tenant_id = '{tenant:D}';
                REVOKE CONNECT ON DATABASE postgres, template1 FROM PUBLIC;
                REVOKE ALL ON DATABASE p02_recovery FROM PUBLIC;
                GRANT CONNECT ON DATABASE p02_recovery TO app_user;
                GRANT USAGE ON SCHEMA public TO app_user;
                """;
            await db.Database.ExecuteSqlRawAsync(setup, Token);
            var grants = Path.Combine(OperatorTestEnvironment.RepoRoot(), "deploy", "app-user-grants.sql");
            await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(grants, Token), Token);
            Assert.True(await db.Database.SqlQueryRaw<bool>("""
                SELECT has_column_privilege('app_user','public."PublicBookingOtpChallenges"','CodeHash','UPDATE')
                   AND NOT has_column_privilege('app_user','public."PublicBookingOtpChallenges"','PhoneHash','UPDATE')
                   AND NOT has_table_privilege('app_user','public."PublicBookingOtpChallenges"','DELETE,TRUNCATE')
                   AND NOT has_any_column_privilege('app_user','public."PublicBookingOtpRestoreGate"','INSERT,UPDATE')
                   AND NOT has_function_privilege('app_user','public.quarantine_restored_booking_otp()','EXECUTE') AS "Value"
                """).SingleAsync(Token));
            (await db.BookingPolicies.SingleAsync(Token)).RequiresBusinessApproval = requiresApproval;
            await db.SaveChangesAsync(Token);
        }
        var settings = new TenantRoutingSettings
        {
            Platform = endpoint,
            PlatformPassword = rolePassword,
            Endpoints = [],
            Credentials = new() { [slug] = credential }
        };
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        using var browserKey = browser ? RSA.Create(2048) : null;
        using var browserCertificate = browserKey is null ? null : CreateBrowserCertificate(browserKey);
        if (browserCertificate is not null)
        {
            builder.Configuration["AllowedHosts"] = "randevu.firma.test;127.0.0.1;localhost";
            builder.WebHost.ConfigureKestrel(options =>
                options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(browserCertificate)));
        }
        else builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["TenantRouting:Mode"] = "SyntheticManagement";
        builder.Configuration[TenantPublicBookingEndpoints.ConfigurationKey] = "true";
        if (otpEnabled) builder.Configuration[PublicBookingOtpEndpoints.ConfigurationKey] = "true";
        var directory = Directory.CreateTempSubdirectory("fr-mt-fir53-");
        try
        {
            builder.AddTenantApplicationIdentity(settings, directory.FullName);
            builder.Services.AddScoped<TenantRequest>();
            builder.Services.AddScoped(services => services.GetRequiredService<TenantRequest>().CreateDbContext());
            builder.Services.AddSingleton<IBookingOtpTransport>(transport);
            builder.Services.AddSingleton<TimeProvider>(fixture.Clock);
            await using var app = builder.Build();
            var root = OperatorTestEnvironment.RepoRoot();
            var web = Path.Combine(root, "src", "Server", "wwwroot");
            var carrierKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            using var files = browser ? new PhysicalFileProvider(web) : null;
            if (browser)
            {
                app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
                app.MapGet($"/{slug}", () => Results.File(Path.Combine(web, "index.html"), "text/html"));
                app.MapGet($"/{slug}/sonuc/{{id:guid}}", () => Results.File(Path.Combine(web, "index.html"), "text/html"));
                app.MapGet("/fixture-otp/{sendId:guid}", (Guid sendId, HttpContext context) =>
                    PublicRequestSecurity.Equal(context.Request.Headers["X-Fixture-Key"].ToString(), carrierKey) &&
                    transport.Codes.TryGetValue(sendId, out var code) ? Results.Text(code) : Results.NotFound());
            }
            app.UseRouting();
            app.UseRateLimiter();
            app.Use(async (context, next) =>
            {
                if (TenantPublicBookingEndpoints.IsBookingApi(context))
                    await context.RequestServices.GetRequiredService<TenantRequest>().BindAsync(route, endpoint, credential, context.RequestAborted);
                await next(context);
            });
            TenantPublicBookingEndpoints.Map(app.MapGroup($"/{slug}"),
                syntheticOtp: PublicBookingOtpEndpoints.IsRequired(app.Environment, app.Configuration));
            await app.StartAsync(Token);
            if (browser)
            {
                var start = new ProcessStartInfo("node") { WorkingDirectory = root, RedirectStandardInput = true, UseShellExecute = false };
                start.ArgumentList.Add(Path.Combine(root, "tests", "Web.E2E", "fir53-booking-otp.cjs"));
                using var process = Process.Start(start) ?? throw new InvalidOperationException("Chrome doğrulaması başlatılamadı.");
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
                {
                    port = new Uri(Assert.Single(app.Urls)).Port,
                    slug,
                    carrierKey,
                    otpEnabled,
                    requiresApproval
                }));
                process.StandardInput.Close();
                try { await process.WaitForExitAsync(Token); }
                finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                Assert.Equal(0, process.ExitCode);
                if (!otpEnabled)
                {
                    await using var browserDb = fixture.Db();
                    Assert.Equal(4, await browserDb.Appointments.CountAsync(Token));
                    Assert.Equal(4, await browserDb.PublicBookingQuotaEvents.CountAsync(Token));
                    Assert.False(await browserDb.PublicBookingOtpChallenges.AnyAsync(Token));
                    Assert.False(await browserDb.WhatsAppConsents.AnyAsync(Token));
                    Assert.Empty(transport.Codes);
                }
                return;
            }
            using var client = app.GetTestClient();
            var origin = new Uri("http://localhost");
            var basePath = $"/{slug}/api/public-booking";

            async Task<HttpResponseMessage> RequestAsync(CookieContainer cookies, string path, object? body = null, string? csrf = null)
            {
                var uri = new Uri(origin, basePath + path);
                using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
                request.Headers.TryAddWithoutValidation("Cookie", cookies.GetCookieHeader(uri));
                if (body is not null)
                {
                    request.Content = JsonContent.Create(body);
                    request.Headers.Add("Origin", origin.GetLeftPart(UriPartial.Authority));
                    if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
                }
                var response = await client.SendAsync(request, Token);
                if (response.Headers.TryGetValues("Set-Cookie", out var values))
                    foreach (var value in values) cookies.SetCookies(uri, value);
                return response;
            }
            async Task<JsonElement> IntentAsync(CookieContainer cookies)
            {
                using var response = await RequestAsync(cookies, "/csrf?intent=true");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
            }
            async Task ExpectAsync(CookieContainer cookies, string path, object body, string? csrf, HttpStatusCode expected)
            {
                using var response = await RequestAsync(cookies, path, body, csrf);
                Assert.Equal(expected, response.StatusCode);
            }

            var clientCookies = new CookieContainer();
            using var catalog = await RequestAsync(clientCookies, "/catalog");
            Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
            Assert.Equal(otpEnabled, (await catalog.Content.ReadFromJsonAsync<JsonElement>(Token))
                .GetProperty("phoneVerificationRequired").GetBoolean());
            var intent = await IntentAsync(clientCookies);
            var csrf = intent.GetProperty("token").GetString();
            var startDay = AppointmentCalendar.LocalDate(fixture.Clock.Now.UtcDateTime).AddDays(2);
            var appointment = fixture.Request() with
            {
                RequestKey = intent.GetProperty("requestKey").GetGuid(),
                AccessSecret = intent.GetProperty("accessSecret").GetString()!,
                AccessGrant = intent.GetProperty("accessGrant").GetString(),
                CustomerPhone = "0 500 000 00 01",
                StartsAt = new DateTimeOffset(startDay.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(3)).ToString("O")
            };
            var send = new PublicBookingOtpEndpoints.Request(appointment.RequestKey, appointment.AccessSecret,
                appointment.AccessGrant!, Guid.NewGuid(), "0 500 000 00 01");
            var visitor = new CookieContainer();
            var visitorCsrf = (await IntentAsync(visitor)).GetProperty("token").GetString();
            if (otpEnabled)
            {
                await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Forbidden);
                await ExpectAsync(clientCookies, "/otp/send", send, null, HttpStatusCode.BadRequest);
                await ExpectAsync(clientCookies, "/otp/send", send, csrf, HttpStatusCode.Accepted);
                await ExpectAsync(clientCookies, "/otp/send", send, csrf, HttpStatusCode.Accepted);
                var verification = send with { Code = Assert.Single(transport.Codes).Value };
                await ExpectAsync(visitor, "/otp/verify", verification, visitorCsrf, HttpStatusCode.Forbidden);
                await ExpectAsync(clientCookies, "/otp/verify", verification, csrf, HttpStatusCode.NoContent);
            }
            else
            {
                await ExpectAsync(clientCookies, "/otp/send", send, csrf, HttpStatusCode.NotFound);
                await ExpectAsync(clientCookies, "/otp/verify", send with { Code = "123456" }, csrf, HttpStatusCode.NotFound);
            }
            await using (var db = fixture.Db())
            {
                db.PublicBookingBlocks.Add(new() { Phone = "+905000000001", CreatedAt = fixture.Clock.Now });
                await db.SaveChangesAsync(Token);
            }
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Conflict);
            await using (var db = fixture.Db())
            {
                Assert.Empty(await db.Appointments.ToArrayAsync(Token));
                if (otpEnabled) Assert.Null((await db.PublicBookingOtpChallenges.SingleAsync(Token)).ConsumedAt);
                db.PublicBookingBlocks.Remove(await db.PublicBookingBlocks.SingleAsync(Token));
                await db.SaveChangesAsync(Token);
            }
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Created);
            if (otpEnabled)
            {
                var limited = false;
                for (var attempt = 0; attempt < 20 && !limited; attempt++)
                {
                    using var replay = await RequestAsync(clientCookies, "/otp/send", send, csrf);
                    limited = replay.StatusCode == HttpStatusCode.TooManyRequests;
                    if (!limited) Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
                }
                Assert.True(limited);
            }
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.OK);
            await using var saved = fixture.Db();
            var row = await saved.AppointmentTimeBlocks.SingleAsync(Token);
            Assert.Equal(requiresApproval ? "Pending" : "Confirmed", row.Status);
            Assert.Equal(requiresApproval, row.PendingExpiresAt.HasValue);
            Assert.Equal("+905000000001", (await saved.Appointments.SingleAsync(Token)).CustomerPhone);
            if (otpEnabled) Assert.NotNull((await saved.PublicBookingOtpChallenges.SingleAsync(Token)).ConsumedAt);
            else
            {
                Assert.False(await saved.PublicBookingOtpChallenges.AnyAsync(Token));
                Assert.False(await saved.WhatsAppConsents.AnyAsync(Token));
                Assert.Empty(transport.Codes);
            }
            Assert.Equal(8, (await saved.PublicBookingQuotaEvents.SingleAsync(Token)).Id.Version);
            var resultPath = $"/appointments/{row.AppointmentId:D}";
            using var denied = await RequestAsync(visitor, resultPath);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var receipt = await RequestAsync(clientCookies, resultPath);
            Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
            if (!otpEnabled)
            {
                var result = await receipt.Content.ReadFromJsonAsync<JsonElement>(Token);
                var cancel = new PublicAppointmentAccessEndpoints.Cancel(result.GetProperty("version").GetGuid(), Guid.NewGuid());
                await ExpectAsync(clientCookies, resultPath + "/cancel", cancel, csrf, HttpStatusCode.OK);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    private static X509Certificate2 CreateBrowserCertificate(RSA key)
    {
        var request = new CertificateRequest("CN=randevu.firma.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("randevu.firma.test");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);
    }

    [Fact]
    public async Task RestoredProofCannotBookAndBudgetHistorySurvives()
    {
        await using var fixture = new BookingTestFixture.Fixture();
        await PrepareAsync(fixture, otpMigrationOnly: true);
        fixture.Clock.Now = DateTimeOffset.UtcNow;
        var scope = NewScope(Guid.NewGuid(), 6);
        var keys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32));
        var carrier = new FakeTransport();
        var sendId = Guid.NewGuid();
        await using (var source = fixture.Db())
        {
            var original = new PublicBookingOtp(source, keys, fixture.Clock);
            Assert.Equal(SendResult.Reserved, await original.IssueAsync(scope, sendId, carrier, Token));
            Assert.True(await original.VerifyAsync(scope, sendId, carrier.Codes[sendId], Token));
            Assert.Equal(SendResult.Reserved, await original.IssueAsync(NewScope(scope.TenantId, 7), Guid.NewGuid(), carrier, Token));
        }
        async Task Exec(params string[] arguments)
        {
            var result = await fixture.Database.ExecAsync(arguments, Token);
            Assert.Equal(0, result.ExitCode);
        }
        await Exec("pg_dump", "-U", "postgres", "-d", fixture.DatabaseName, "-Fc", "-f", "/tmp/fir53-synthetic.dump");
        await Exec("createdb", "-U", "postgres", "fir53_restore");
        await Exec("pg_restore", "-U", "postgres", "-d", "fir53_restore", "--single-transaction", "--exit-on-error", "/tmp/fir53-synthetic.dump");
        fixture.DatabaseName = "fir53_restore";
        await using var restored = fixture.Db();
        Assert.Equal(46, (await restored.Database.GetAppliedMigrationsAsync(Token)).Count());
        Assert.Equal(2, await restored.PublicBookingOtpChallenges.CountAsync(Token));
        Assert.Equal(1, await restored.PublicBookingOtpChallenges.CountAsync(x => x.VerifiedAt != null, Token));
        await restored.Database.ExecuteSqlRawAsync("SELECT public.quarantine_restored_booking_otp()", Token);
        Assert.Equal(2, await restored.PublicBookingOtpChallenges.CountAsync(Token));
        Assert.Empty(await restored.PublicBookingOtpChallenges.Where(x => x.CodeHash != null || x.VerifiedAt != null).ToArrayAsync(Token));
        var restoredOtp = new PublicBookingOtp(restored, keys, fixture.Clock);
        await Assert.ThrowsAsync<BookingOtpDeliveryException>(() => restoredOtp.IssueAsync(scope, Guid.NewGuid(), carrier, Token));
        await using (var transaction = await restored.Database.BeginTransactionAsync(Token))
        {
            await PublicBookingQuota.LockAsync(restored, Token);
            Assert.False(await restoredOtp.ConsumeAsync(scope, fixture.Clock.Now, Token));
        }
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            restored.GetService<IMigrator>().MigrateAsync("20261216212357_TenantPublicBookingAbuse", Token));
        Assert.Equal("P0001", error.SqlState);
        Assert.Equal(46, (await restored.Database.GetAppliedMigrationsAsync(Token)).Count());
    }

    [Fact]
    public async Task ConcurrentRequestsCannotSpendTheSameTenantBudget()
    {
        await using var fixture = new BookingTestFixture.Fixture();
        await PrepareAsync(fixture);
        var keys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32));
        var transport = new FakeTransport();
        var tenant = Guid.NewGuid();
        await using (var db = fixture.Db())
        {
            var seeded = keys.Otp(tenant, "+905000000000", "seed");
            db.PublicBookingOtpChallenges.AddRange(Enumerable.Range(0, TenantBudget - 1).Select(_ => new PublicBookingOtpChallenge
            {
                Id = Guid.NewGuid(),
                RequestKey = Guid.NewGuid(),
                IssuedAt = fixture.Clock.Now.AddMinutes(-5),
                PhoneHash = seeded.Phone,
                SessionHash = seeded.Session
            }));
            await db.SaveChangesAsync(Token);
        }
        async Task<SendResult> Issue(int phone)
        {
            await using var db = fixture.Db();
            return await new PublicBookingOtp(db, keys, fixture.Clock).IssueAsync(NewScope(tenant, phone), Guid.NewGuid(), transport, Token);
        }
        var results = await Task.WhenAll(Issue(1), Issue(2));
        Assert.Single(results, x => x == SendResult.Reserved);
        Assert.Single(results, x => x == SendResult.Limited);
        Assert.Single(transport.Codes);
    }

    private static Scope NewScope(Guid tenant, int number) =>
        new(tenant, Guid.NewGuid(), FormattableString.Invariant($"+9050000000{number:00}"), $"browser-{number}");

    private static async Task PrepareAsync(BookingTestFixture.Fixture fixture, bool otpMigrationOnly = false)
    {
        await fixture.StartAsync("20261216212357_TenantPublicBookingAbuse");
        await using var db = fixture.Db();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(45, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
        Assert.False(await db.Database.SqlQueryRaw<bool>(
            """SELECT to_regclass('public."PublicBookingOtpChallenges"') IS NOT NULL AS "Value" """).SingleAsync(Token));
        await db.GetService<IMigrator>().MigrateAsync(otpMigrationOnly ? "20261217134431_TenantPublicBookingOtp" : null, Token);
        Assert.Equal(otpMigrationOnly ? 46 : 48, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
    }

    private sealed class FakeTransport : IBookingOtpTransport
    {
        internal ConcurrentDictionary<Guid, string> Codes { get; } = new();
        internal bool FailNext { get; set; }

        public Task DeliverAsync(Guid tenantId, Guid sendId, string phone, string code,
            Func<CancellationToken, Task<bool>> current, CancellationToken token)
        {
            Assert.True(Codes.TryAdd(sendId, code));
            if (FailNext)
            {
                FailNext = false;
                throw new BookingOtpDeliveryException();
            }
            return Task.CompletedTask;
        }
    }
}
