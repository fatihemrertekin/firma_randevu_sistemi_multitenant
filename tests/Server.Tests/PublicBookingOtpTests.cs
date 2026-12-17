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

    [Fact]
    public Task LookupStopsAtThirtyDaysEvenWhenFutureBookingIsStillCancellable() =>
        BookingFlowAsync(browser: false, verifyOwnershipWindow: true);

    [Theory(Explicit = true)]
    [InlineData(320, 390)]
    [InlineData(768, 1280)]
    public Task MobileChromeUsesTheRealOtpApiWithSyntheticDelivery(int firstWidth, int secondWidth) =>
        BookingFlowAsync(browser: true, [firstWidth, secondWidth]);

    private static async Task BookingFlowAsync(bool browser, int[]? widths = null, bool verifyOwnershipWindow = false)
    {
        await using var fixture = new BookingTestFixture.Fixture();
        await PrepareAsync(fixture);
        fixture.Clock.Now = DateTimeOffset.UtcNow;
        var tenant = Guid.NewGuid();
        var transport = new FakeTransport();
        var rolePassword = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var slug = "fir53-synthetic";
        var route = new TenantRoute(TenantSurface.Booking, slug, tenant, Revision: 1);
        const string otherSlug = "fir69-other-synthetic";
        var otherRoute = new TenantRoute(TenantSurface.Booking, otherSlug, Guid.NewGuid(), Revision: 1);
        await using var otherFixture = browser || verifyOwnershipWindow ? null : new BookingTestFixture.Fixture();
        if (otherFixture is not null) await PrepareAsync(otherFixture);
        var credential = new TenantCredential
        {
            TenantId = tenant,
            Database = fixture.DatabaseName,
            Role = "app_user",
            Password = rolePassword,
            EndpointReference = "fir53-synthetic"
        };
        async Task<TenantEndpoint> SetupAsync(BookingTestFixture.Fixture target, Guid targetTenant)
        {
            await using var db = target.Db();
            Assert.Equal("p02_recovery", db.Database.GetDbConnection().Database);
            var address = await db.Database.SqlQueryRaw<string>(
                """SELECT host(inet_server_addr()) AS "Value" """).SingleAsync(Token);
            var addressEndpoint = new TenantEndpoint { LoopbackPort = target.Database.GetMappedPublicPort(5432), ServerAddress = address };
            // Yerleştirilen değerler yalnız bu geçici PostgreSQL koşusu için üretilir.
            var setup = $"""
                CREATE ROLE fir53_owner NOLOGIN;
                CREATE ROLE app_user LOGIN NOINHERIT PASSWORD '{rolePassword}';
                ALTER DATABASE p02_recovery OWNER TO fir53_owner;
                ALTER DATABASE p02_recovery SET app.tenant_id = '{targetTenant:D}';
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
                   AND NOT has_column_privilege('app_user','public."PublicBookingOtpChallenges"','Purpose','UPDATE')
                   AND has_column_privilege('app_user','public."PublicBookingLookupSessions"','RevokedAt','UPDATE')
                   AND NOT has_column_privilege('app_user','public."PublicBookingLookupSessions"','ExpiresAt','UPDATE')
                   AND NOT has_table_privilege('app_user','public."PublicBookingLookupSessions"','DELETE,TRUNCATE')
                   AND NOT has_function_privilege('app_user','public.revoke_restored_booking_lookup_sessions()','EXECUTE')
                   AND NOT has_function_privilege('app_user','public.quarantine_restored_booking_otp()','EXECUTE') AS "Value"
                """).SingleAsync(Token));
            var policy = await db.BookingPolicies.SingleAsync(Token);
            policy.RequiresBusinessApproval = !verifyOwnershipWindow;
            if (verifyOwnershipWindow) policy.HorizonDays = 60;
            await db.Database.ExecuteSqlRawAsync("""
                UPDATE public."BusinessProfiles" SET "Name"='Sentetik Randevu İşletmesi', "Phone"='+905000000080' WHERE "Id"=1
                """, Token);
            await db.SaveChangesAsync(Token);
            return addressEndpoint;
        }
        var endpoint = await SetupAsync(fixture, route.TenantId);
        var otherEndpoint = otherFixture is null ? null : await SetupAsync(otherFixture, otherRoute.TenantId);
        var otherCredential = new TenantCredential
        {
            TenantId = otherRoute.TenantId,
            Database = credential.Database,
            Role = credential.Role,
            Password = rolePassword,
            EndpointReference = otherSlug
        };
        var settings = new TenantRoutingSettings
        {
            Platform = endpoint,
            PlatformPassword = rolePassword,
            Endpoints = [],
            Credentials = new() { [slug] = credential, [otherSlug] = otherCredential }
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
        builder.Configuration[PublicBookingOtpEndpoints.ConfigurationKey] = "true";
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
                IResult Document() => Results.Content(File.ReadAllText(Path.Combine(web, "index.html"))
                    .Replace("id=\"root\"", "id=\"root\" data-booking-otp", StringComparison.Ordinal), "text/html");
                app.MapGet($"/{slug}", Document);
                app.MapGet($"/{slug}/randevularim", Document);
                app.MapGet($"/{slug}/sonuc/{{id:guid}}", Document);
                app.MapPost("/fixture-clock", (HttpContext context) =>
                {
                    if (!PublicRequestSecurity.Equal(context.Request.Headers["X-Fixture-Key"].ToString(), carrierKey))
                        return Results.NotFound();
                    fixture.Clock.Now += TimeSpan.FromMinutes(2);
                    return Results.NoContent();
                });
                app.MapGet("/fixture-otp/{sendId:guid}", (Guid sendId, HttpContext context) =>
                    PublicRequestSecurity.Equal(context.Request.Headers["X-Fixture-Key"].ToString(), carrierKey) &&
                    transport.Codes.TryGetValue(sendId, out var code) ? Results.Text(code) : Results.NotFound());
            }
            app.UseRouting();
            app.UseRateLimiter();
            app.Use(async (context, next) =>
            {
                if (TenantPublicBookingEndpoints.IsBookingApi(context))
                {
                    var request = context.RequestServices.GetRequiredService<TenantRequest>();
                    if (otherEndpoint is not null && context.Request.Path.StartsWithSegments("/" + otherSlug))
                        await request.BindAsync(otherRoute, otherEndpoint, otherCredential, context.RequestAborted);
                    else
                        await request.BindAsync(route, endpoint, credential, context.RequestAborted);
                }
                await next(context);
            });
            TenantPublicBookingEndpoints.Map(app.MapGroup($"/{slug}"), syntheticOtp: true);
            if (otherEndpoint is not null) TenantPublicBookingEndpoints.Map(app.MapGroup($"/{otherSlug}"), syntheticOtp: true);
            TenantPublicBookingEndpoints.Map(app.MapGroup("/fir69-provider-disabled"), syntheticOtp: false);
            await app.StartAsync(Token);
            if (browser)
            {
                var start = new ProcessStartInfo("node") { WorkingDirectory = root, RedirectStandardInput = true, UseShellExecute = false };
                start.ArgumentList.Add(Path.Combine(root, "tests", "Web.E2E", "fir53-booking-otp.cjs"));
                using var process = Process.Start(start) ?? throw new InvalidOperationException("Chrome doğrulaması başlatılamadı.");
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { port = new Uri(Assert.Single(app.Urls)).Port, slug, carrierKey, widths }));
                process.StandardInput.Close();
                try { await process.WaitForExitAsync(Token); }
                finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                Assert.Equal(0, process.ExitCode);
                return;
            }
            using var client = app.GetTestClient();
            var origin = new Uri("http://localhost");
            var basePath = $"/{slug}/api/public-booking";

            async Task<HttpResponseMessage> RequestAsync(CookieContainer cookies, string path, object? body = null, string? csrf = null, string? requestSlug = null)
            {
                var uri = new Uri(origin, (requestSlug is null ? basePath : $"/{requestSlug}/api/public-booking") + path);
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
            async Task<JsonElement> IntentAsync(CookieContainer cookies, string? requestSlug = null)
            {
                using var response = await RequestAsync(cookies, "/csrf?intent=true", requestSlug: requestSlug);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
            }
            async Task ExpectAsync(CookieContainer cookies, string path, object body, string? csrf, HttpStatusCode expected, string? requestSlug = null)
            {
                using var response = await RequestAsync(cookies, path, body, csrf, requestSlug);
                Assert.Equal(expected, response.StatusCode);
            }

            var clientCookies = new CookieContainer();
            var intent = await IntentAsync(clientCookies);
            var csrf = intent.GetProperty("token").GetString();
            var startDay = AppointmentCalendar.LocalDate(fixture.Clock.Now.UtcDateTime).AddDays(verifyOwnershipWindow ? 45 : 2);
            var appointment = fixture.Request() with
            {
                RequestKey = intent.GetProperty("requestKey").GetGuid(),
                AccessSecret = intent.GetProperty("accessSecret").GetString()!,
                AccessGrant = intent.GetProperty("accessGrant").GetString(),
                StartsAt = new DateTimeOffset(startDay.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(3)).ToString("O")
            };
            var send = new PublicBookingOtpEndpoints.Request(appointment.RequestKey, appointment.AccessSecret,
                appointment.AccessGrant!, Guid.NewGuid(), "0 500 000 00 01");
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Forbidden);
            await ExpectAsync(clientCookies, "/otp/send", send, null, HttpStatusCode.BadRequest);
            await ExpectAsync(clientCookies, "/otp/send", send, csrf, HttpStatusCode.Accepted);
            await ExpectAsync(clientCookies, "/otp/send", send, csrf, HttpStatusCode.Accepted);
            var verification = send with { Code = Assert.Single(transport.Codes).Value };
            var visitor = new CookieContainer();
            var visitorCsrf = (await IntentAsync(visitor)).GetProperty("token").GetString();
            await ExpectAsync(visitor, "/otp/verify", verification, visitorCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(clientCookies, "/otp/verify", verification, csrf, HttpStatusCode.NoContent);
            await using (var db = fixture.Db())
            {
                db.PublicBookingBlocks.Add(new() { Phone = "+905000000001", CreatedAt = fixture.Clock.Now });
                await db.SaveChangesAsync(Token);
            }
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Conflict);
            await using (var db = fixture.Db())
            {
                Assert.Empty(await db.Appointments.ToArrayAsync(Token));
                Assert.Null((await db.PublicBookingOtpChallenges.SingleAsync(Token)).ConsumedAt);
                db.PublicBookingBlocks.Remove(await db.PublicBookingBlocks.SingleAsync(Token));
                await db.SaveChangesAsync(Token);
            }
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.Created);
            await ExpectAsync(clientCookies, "/appointments", appointment, csrf, HttpStatusCode.OK);
            await using var saved = fixture.Db();
            var row = await saved.AppointmentTimeBlocks.SingleAsync(Token);
            Assert.Equal(verifyOwnershipWindow ? "Confirmed" : "Pending", row.Status);
            if (!verifyOwnershipWindow) Assert.NotNull(row.PendingExpiresAt);
            var bookingProof = await saved.PublicBookingOtpChallenges.AsNoTracking().SingleAsync(Token);
            Assert.NotNull(bookingProof.ConsumedAt);
            Assert.Equal(8, (await saved.PublicBookingQuotaEvents.SingleAsync(Token)).Id.Version);
            using var receipt = await RequestAsync(clientCookies, $"/appointments/{row.AppointmentId:D}");
            Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
            var booked = await saved.Appointments.AsNoTracking().SingleAsync(Token);
            var syntheticOwner = Guid.NewGuid();
            saved.Users.Add(new() { Id = syntheticOwner, UserName = "fir69-panel@example.test" });
            Guid SeedOtherAppointment(string source, Guid? actor, int offsetHours)
            {
                var id = Guid.NewGuid();
                saved.Appointments.Add(new()
                {
                    Id = id,
                    Source = source,
                    ActorId = actor,
                    RequestKey = Guid.NewGuid(),
                    RequestHash = booked.RequestHash,
                    BookingPolicyVersion = actor is null ? booked.BookingPolicyVersion : null,
                    CustomerCancellationLeadMinutes = actor is null ? booked.CustomerCancellationLeadMinutes : null,
                    RequiresBusinessApproval = actor is null ? booked.RequiresBusinessApproval : null,
                    CustomerName = booked.CustomerName,
                    CustomerPhone = booked.CustomerPhone,
                    CreatedAt = booked.CreatedAt,
                    Version = Guid.NewGuid()
                });
                saved.AppointmentTimeBlocks.Add(new()
                {
                    AppointmentId = id,
                    StaffMemberId = row.StaffMemberId,
                    ServiceDefinitionId = row.ServiceDefinitionId,
                    StaffName = row.StaffName,
                    ServiceName = row.ServiceName,
                    DurationMinutes = row.DurationMinutes,
                    Price = row.Price,
                    Currency = row.Currency,
                    Status = "Confirmed",
                    StartsAt = row.StartsAt.AddHours(offsetHours),
                    EndsAt = row.EndsAt.AddHours(offsetHours),
                    OccupiedStartsAt = row.OccupiedStartsAt.AddHours(offsetHours),
                    OccupiedEndsAt = row.OccupiedEndsAt.AddHours(offsetHours)
                });
                return id;
            }
            var oldId = SeedOtherAppointment("Public", actor: null, offsetHours: 1);
            var panelId = SeedOtherAppointment("Owner", syntheticOwner, offsetHours: 2);
            await saved.SaveChangesAsync(Token);

            const string lookup = "/my-appointments";
            using (var disabled = await RequestAsync(new(), lookup, requestSlug: "fir69-provider-disabled"))
                Assert.Equal(HttpStatusCode.NotFound, disabled.StatusCode);
            var anotherDevice = new CookieContainer();
            var lookupIntent = await IntentAsync(anotherDevice);
            var lookupCsrf = lookupIntent.GetProperty("token").GetString();
            PublicBookingOtpEndpoints.Request LookupRequest(JsonElement grant, string number) => new(
                grant.GetProperty("requestKey").GetGuid(), grant.GetProperty("accessSecret").GetString()!,
                grant.GetProperty("accessGrant").GetString()!, Guid.NewGuid(), number);
            var restore = LookupRequest(lookupIntent, "+90 500 000 00 01");
            using (var unauthorized = await RequestAsync(anotherDevice, lookup))
                Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);
            await ExpectAsync(clientCookies, lookup + "/otp/verify", verification, csrf, HttpStatusCode.Forbidden);
            var ownershipEnd = bookingProof.ConsumedAt!.Value.AddDays(30);
            fixture.Clock.Now = verifyOwnershipWindow ? ownershipEnd.AddSeconds(-1) : fixture.Clock.Now.AddMinutes(2);
            await ExpectAsync(anotherDevice, lookup + "/otp/send", restore, lookupCsrf, HttpStatusCode.Accepted);
            var lookupCode = transport.Codes[restore.SendId];
            await ExpectAsync(anotherDevice, "/otp/verify", restore with { Code = lookupCode }, lookupCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(anotherDevice, lookup + "/otp/verify",
                restore with { Code = lookupCode == "000000" ? "000001" : "000000" }, lookupCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(anotherDevice, lookup + "/otp/verify", restore with { Code = lookupCode }, lookupCsrf, HttpStatusCode.NoContent);
            await ExpectAsync(anotherDevice, lookup + "/otp/verify", restore with { Code = lookupCode }, lookupCsrf, HttpStatusCode.Forbidden);
            var copiedSession = new CookieContainer();
            var lookupUri = new Uri(origin, basePath + lookup);
            copiedSession.Add(lookupUri, anotherDevice.GetCookies(lookupUri)["FirmaMyAppointmentsLocal"]!);
            async Task<JsonElement[]> ListAsync(CookieContainer cookies, string? requestSlug = null)
            {
                using var response = await RequestAsync(cookies, lookup, requestSlug: requestSlug);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.True(response.Headers.CacheControl?.NoStore);
                var list = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
                Assert.True(list.GetProperty("expiresAt").GetDateTimeOffset() > fixture.Clock.Now);
                return list.GetProperty("items").EnumerateArray().ToArray();
            }
            var entry = Assert.Single(await ListAsync(anotherDevice));
            Assert.Equal(row.AppointmentId, entry.GetProperty("id").GetGuid());
            if (verifyOwnershipWindow)
            {
                var cancellationDeadline = entry.GetProperty("cancellationDeadline").GetDateTimeOffset();
                Assert.Equal(new DateTimeOffset(row.StartsAt).AddMinutes(-120), cancellationDeadline);
                Assert.True(cancellationDeadline > ownershipEnd.AddDays(14));
                fixture.Clock.Now = ownershipEnd;
                Assert.Equal(row.AppointmentId, Assert.Single(await ListAsync(anotherDevice)).GetProperty("id").GetGuid());
                fixture.Clock.Now = ownershipEnd.AddTicks(10);
                Assert.Empty(await ListAsync(anotherDevice));
                var cancelAfterLimit = new PublicAppointmentAccessEndpoints.Cancel(entry.GetProperty("version").GetGuid(), Guid.NewGuid());
                var longBookingCancelPath = $"{lookup}/{row.AppointmentId:D}/cancel";
                await ExpectAsync(anotherDevice, longBookingCancelPath, cancelAfterLimit, lookupCsrf, HttpStatusCode.Forbidden);

                fixture.Clock.Now = ownershipEnd.AddMinutes(2);
                var newBrowser = new CookieContainer();
                var newIntent = await IntentAsync(newBrowser);
                var newCsrf = newIntent.GetProperty("token").GetString();
                var newCode = LookupRequest(newIntent, "05000000001");
                await ExpectAsync(newBrowser, lookup + "/otp/send", newCode, newCsrf, HttpStatusCode.Accepted);
                await ExpectAsync(newBrowser, lookup + "/otp/verify",
                    newCode with { Code = transport.Codes[newCode.SendId] }, newCsrf, HttpStatusCode.NoContent);
                Assert.Empty(await ListAsync(newBrowser));
                await ExpectAsync(newBrowser, longBookingCancelPath, cancelAfterLimit, newCsrf, HttpStatusCode.Forbidden);
                Assert.Equal("Confirmed", await saved.AppointmentTimeBlocks.Where(x => x.AppointmentId == row.AppointmentId)
                    .Select(x => x.Status).SingleAsync(Token));
                return;
            }
            Assert.Equal("Pending", entry.GetProperty("status").GetString());
            Assert.False(entry.TryGetProperty("customerName", out _));
            Assert.False(entry.TryGetProperty("customerPhone", out _));
            Assert.Single(await ListAsync(anotherDevice));
            var otherTenant = new CookieContainer();
            var otherUri = new Uri(origin, $"/{otherSlug}/api/public-booking{lookup}");
            otherTenant.Add(otherUri, new Cookie("FirmaMyAppointmentsLocal",
                anotherDevice.GetCookies(lookupUri)["FirmaMyAppointmentsLocal"]!.Value, otherUri.AbsolutePath));
            using (var foreign = await RequestAsync(otherTenant, lookup, requestSlug: otherSlug))
                Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
            var otherIntent = await IntentAsync(otherTenant, otherSlug);
            var otherCsrf = otherIntent.GetProperty("token").GetString();
            var samePhone = LookupRequest(otherIntent, "05000000001");
            await ExpectAsync(otherTenant, lookup + "/otp/send", samePhone, otherCsrf, HttpStatusCode.Accepted, otherSlug);
            await ExpectAsync(otherTenant, lookup + "/otp/verify",
                samePhone with { Code = transport.Codes[samePhone.SendId] }, otherCsrf, HttpStatusCode.NoContent, otherSlug);
            Assert.Empty(await ListAsync(otherTenant, otherSlug));
            var distinctPhone = new CookieContainer();
            var distinctIntent = await IntentAsync(distinctPhone);
            var distinctCsrf = distinctIntent.GetProperty("token").GetString();
            var distinctRequest = LookupRequest(distinctIntent, "05000000002");
            await ExpectAsync(distinctPhone, lookup + "/otp/send", distinctRequest, distinctCsrf, HttpStatusCode.Accepted);
            await ExpectAsync(distinctPhone, lookup + "/otp/verify",
                distinctRequest with { Code = transport.Codes[distinctRequest.SendId] }, distinctCsrf, HttpStatusCode.NoContent);
            Assert.Empty(await ListAsync(distinctPhone));
            var cancelPath = $"{lookup}/{row.AppointmentId:D}/cancel";
            var cancel = new PublicAppointmentAccessEndpoints.Cancel(entry.GetProperty("version").GetGuid(), Guid.NewGuid());
            row.PendingExpiresAt = fixture.Clock.Now.UtcDateTime.AddMinutes(-1);
            await saved.SaveChangesAsync(Token);
            Assert.True(Assert.Single(await ListAsync(anotherDevice)).GetProperty("pendingExpiresAt").GetDateTimeOffset() < fixture.Clock.Now);
            await ExpectAsync(anotherDevice, cancelPath, cancel, lookupCsrf, HttpStatusCode.Conflict);
            row.Status = "Confirmed";
            row.PendingExpiresAt = null;
            await saved.SaveChangesAsync(Token);
            Assert.Equal("Confirmed", Assert.Single(await ListAsync(anotherDevice)).GetProperty("status").GetString());
            await ExpectAsync(anotherDevice, $"{lookup}/{oldId:D}/cancel", cancel, lookupCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(anotherDevice, $"{lookup}/{panelId:D}/cancel", cancel, lookupCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(distinctPhone, cancelPath, cancel, distinctCsrf, HttpStatusCode.Forbidden);
            await ExpectAsync(anotherDevice, cancelPath, cancel, null, HttpStatusCode.BadRequest);
            await ExpectAsync(anotherDevice, cancelPath, cancel with { Version = Guid.NewGuid() }, lookupCsrf, HttpStatusCode.Conflict);
            var requests = await Task.WhenAll(
                RequestAsync(anotherDevice, cancelPath, cancel, lookupCsrf),
                RequestAsync(anotherDevice, cancelPath, cancel, lookupCsrf));
            foreach (var response in requests)
            {
                using (response) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            Assert.Equal("Cancelled", Assert.Single(await ListAsync(anotherDevice)).GetProperty("status").GetString());
            Assert.Equal(1, await saved.AppointmentAudits.CountAsync(x => x.Kind == "PublicCancelled", Token));
            Assert.Equal("Confirmed", await saved.AppointmentTimeBlocks.Where(x => x.AppointmentId == oldId).Select(x => x.Status).SingleAsync(Token));
            await ExpectAsync(anotherDevice, lookup + "/forget", new { }, lookupCsrf, HttpStatusCode.NoContent);
            using (var revoked = await RequestAsync(copiedSession, lookup))
                Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
            fixture.Clock.Now += TimeSpan.FromMinutes(15);
            using (var expired = await RequestAsync(distinctPhone, lookup))
                Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
            var outage = new CookieContainer();
            var outageIntent = await IntentAsync(outage);
            transport.FailNext = true;
            await ExpectAsync(outage, lookup + "/otp/send", LookupRequest(outageIntent, "05000000003"),
                outageIntent.GetProperty("token").GetString(), HttpStatusCode.ServiceUnavailable);
            using (var unavailable = await RequestAsync(outage, lookup))
                Assert.Equal(HttpStatusCode.Forbidden, unavailable.StatusCode);
            var limited = false;
            for (var attempt = 0; attempt < 20 && !limited; attempt++)
            {
                using var replay = await RequestAsync(anotherDevice, lookup + "/otp/verify", restore with { Code = lookupCode }, lookupCsrf);
                limited = replay.StatusCode == HttpStatusCode.TooManyRequests;
                if (!limited) Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
            }
            Assert.True(limited);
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
        await PrepareAsync(fixture);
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
            source.PublicBookingLookupSessions.Add(new()
            {
                Hash = new string('A', 64),
                PhoneHash = new string('B', 64),
                CreatedAt = fixture.Clock.Now,
                ExpiresAt = fixture.Clock.Now.AddMinutes(15)
            });
            await source.SaveChangesAsync(Token);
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
        Assert.Equal(47, (await restored.Database.GetAppliedMigrationsAsync(Token)).Count());
        Assert.Equal(2, await restored.PublicBookingOtpChallenges.CountAsync(Token));
        Assert.Equal(1, await restored.PublicBookingOtpChallenges.CountAsync(x => x.VerifiedAt != null, Token));
        await restored.Database.ExecuteSqlRawAsync("SELECT public.quarantine_restored_booking_otp()", Token);
        await restored.Database.ExecuteSqlRawAsync("SELECT public.revoke_restored_booking_lookup_sessions()", Token);
        Assert.NotNull((await restored.PublicBookingLookupSessions.SingleAsync(Token)).RevokedAt);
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
        Assert.Equal(47, (await restored.Database.GetAppliedMigrationsAsync(Token)).Count());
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

    private static async Task PrepareAsync(BookingTestFixture.Fixture fixture)
    {
        await fixture.StartAsync("20261216212357_TenantPublicBookingAbuse");
        await using var db = fixture.Db();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(45, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
        Assert.False(await db.Database.SqlQueryRaw<bool>(
            """SELECT to_regclass('public."PublicBookingOtpChallenges"') IS NOT NULL AS "Value" """).SingleAsync(Token));
        await db.GetService<IMigrator>().MigrateAsync("20261217134431_TenantPublicBookingOtp", Token);
        Assert.Equal(46, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
        Assert.False(await db.Database.SqlQueryRaw<bool>(
            """SELECT to_regclass('public."PublicBookingLookupSessions"') IS NOT NULL AS "Value" """).SingleAsync(Token));
        await db.GetService<IMigrator>().MigrateAsync(cancellationToken: Token);
        Assert.Equal(47, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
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
