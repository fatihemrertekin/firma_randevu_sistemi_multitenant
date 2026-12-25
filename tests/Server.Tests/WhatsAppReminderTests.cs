using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;
using static Server.Tests.Support.StaffTestSupport;
using static Server.Tests.Support.TestAccounts;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class WhatsAppReminderTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Endpoint = "/api/whatsapp-reminders";
    internal sealed class FakeMeta : IWhatsAppCloudApi
    {
        public ConcurrentQueue<WhatsAppMessage> Sent { get; } = new();
        public int Inspections;
        public bool Coexistence = true, TemplateApproved = true, InvalidToken, ConnectFails;
        public bool DisconnectFails { get; set; }
        public bool InspectionUnavailable { get; set; }
        public Func<CancellationToken, Task<WhatsAppSendResult>> SendResult = _ => Task.FromResult(new WhatsAppSendResult("Accepted", "wamid.synthetic"));
        public Task<WhatsAppAccount?> ConnectAsync(string code, string waba, string phone, CancellationToken token) =>
            Task.FromResult<WhatsAppAccount?>(ConnectFails || waba != "200" || phone is not ("300" or "") ? null : new("synthetic-access-token", "+90 ••• ••• •• 42", Coexistence, TemplateApproved, "300", "+905000000042"));
        public Task<WhatsAppAccount?> InspectAsync(string access, string waba, string phone, CancellationToken token)
        { Interlocked.Increment(ref Inspections); if (InspectionUnavailable) throw new HttpRequestException("synthetic unavailable"); return Task.FromResult<WhatsAppAccount?>(InvalidToken ? null : new(access, "+90 ••• ••• •• 42", Coexistence, TemplateApproved)); }
        public async Task<WhatsAppSendResult> SendAsync(string access, string phone, WhatsAppMessage message, CancellationToken token)
        { Sent.Enqueue(message); return await SendResult(token); }
        public Task<bool> DisconnectAsync(string access, string waba, CancellationToken token) => Task.FromResult(!DisconnectFails);
    }
    internal sealed class Fixture(BookingTestFixture.Fixture? booking = null) : IAsyncDisposable
    {
        public BookingTestFixture.Fixture Base { get; } = booking ?? new() { AccessEnabled = true };
        public FakeMeta Meta { get; } = new();
        public string ReviewPath { get; } = Path.Combine(Path.GetTempPath(), "whatsapp-review-" + Guid.NewGuid() + ".json");
        public string InstanceId { get; } = "whatsapp-test-" + Guid.NewGuid().ToString("N");
        public string? AuthCookie { get; private set; }
        public bool Feature = true, Dispatch = true;
        public string Zone = "Europe/Istanbul";
        public WhatsAppReminders Reminders => Base.App.Services.GetRequiredService<WhatsAppReminders>();
        public async Task Start(string? migration = null)
        {
            await Base.StartAsync(migration);
            await File.WriteAllTextAsync(ReviewPath, JsonSerializer.Serialize(new WhatsAppOptions.Review(InstanceId, "200", "300", "synthetic-payment-review",
                Base.Clock.Now, Base.Clock.Now.AddDays(30), 0.05m, "USD", "https://whatsappbusiness.com/products/platform-pricing/", "TR", "UTILITY")), Token);
            Base.App = Base.App.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Auth:InstanceId"] = InstanceId,
                    ["WhatsApp:Enabled"] = Feature.ToString(),
                    ["WhatsApp:DispatchEnabled"] = Dispatch.ToString(),
                    ["WhatsApp:AppId"] = "100",
                    ["WhatsApp:AppSecret"] = "synthetic-app-secret-32-characters",
                    ["WhatsApp:EmbeddedSignupConfigurationId"] = "101",
                    ["WhatsApp:BusinessId"] = "102",
                    ["WhatsApp:GraphApiVersion"] = "v25.0",
                    ["WhatsApp:PublicOrigin"] = "https://synthetic.example",
                    ["WhatsApp:ReadinessReviewFile"] = ReviewPath,
                    ["WhatsApp:WebhookVerifyToken"] = "synthetic-webhook-verify-32-characters",
                    ["Business:TimeZone"] = Zone
                }));
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton<IWhatsAppCloudApi>(Meta);
                    // Test factory config'i startup'tan sonra eklenir; production env'deki firma DP ayrımını açıkça kur.
                    services.AddDataProtection().SetApplicationName(InstanceId);
                });
            });
        }
        public async Task<HttpClient> Owner()
        {
            using var scope = Base.App.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("Owner"))).Succeeded);
            var owner = new AppUser { UserName = Email, Email = Email, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(owner, Password)).Succeeded); Assert.True((await users.AddToRoleAsync(owner, "Owner")).Succeeded);
            Assert.True((await users.ResetAuthenticatorKeyAsync(owner)).Succeeded); Assert.True((await users.SetTwoFactorEnabledAsync(owner, true)).Succeeded);
            var client = Base.Client(); client.DefaultRequestHeaders.Remove("Origin"); client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority)); await PasswordStepAsync(client);
            using var login = await PostAsync(client, "/api/auth/mfa/login", new { code = GenerateAuthenticatorCode((await users.GetAuthenticatorKeyAsync(owner))!) }, await GetCsrfAsync(client));
            Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
            AuthCookie = string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0]));
            return client;
        }
        public async Task<HttpResponseMessage> Post(HttpClient client, string path, object body) => await PostAsync(client, path, body, await GetCsrfAsync(client));
        public async Task<JsonElement> Read(HttpClient owner)
        { using var response = await owner.GetAsync(Endpoint + "/", Token); Assert.Equal(HttpStatusCode.OK, response.StatusCode); return await response.Content.ReadFromJsonAsync<JsonElement>(Token); }
        public async Task Relogin(HttpClient client)
        {
            using var scope = Base.App.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var owner = (await users.FindByEmailAsync(Email))!;
            await PasswordStepAsync(client); await CompleteMfaAsync(client, (await users.GetAuthenticatorKeyAsync(owner))!);
        }
        public async Task Connect(HttpClient owner, string phoneHint = "300")
        {
            var before = await Read(owner);
            using var start = await Post(owner, Endpoint + "/connect/start", new { version = before.GetProperty("version").GetGuid() });
            Assert.Equal(HttpStatusCode.OK, start.StatusCode); var session = await start.Content.ReadFromJsonAsync<JsonElement>(Token);
            using var complete = await Post(owner, Endpoint + "/connect/complete", new { version = session.GetProperty("version").GetGuid(), state = session.GetProperty("state").GetString(), code = "synthetic-code", wabaId = "200", phoneId = phoneHint });
            Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        }
        public async Task Enable(HttpClient owner, bool enabled = true, string schedule = "Both")
        {
            var current = await Read(owner);
            using var response = await Post(owner, Endpoint + "/settings", new WhatsAppEndpoints.SettingsRequest(current.GetProperty("version").GetGuid(), enabled, schedule, 100, 2000, 10, true, current.GetProperty("rateVersion").GetString()));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
        public async Task<AppointmentEndpoints.AppointmentResponse> Book(HttpClient owner, bool consent = true, string start = "2026-10-19T12:00:00+03:00")
        {
            using var response = await Post(owner, "/api/appointments/", new AppointmentEndpoints.CreateRequest(Guid.NewGuid(), Base.ServiceId, Base.ServiceVersion, Base.StaffId, start, "Sentetik müşteri", "05000000001"));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var appointment = (await response.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token))!;
            if (consent)
            {
                await using var db = Base.Db();
                db.WhatsAppConsents.Add(new()
                {
                    AppointmentId = appointment.Id,
                    PhoneHash = WhatsAppReminders.Hash(Assert.IsType<string>(appointment.CustomerPhone)),
                    AcceptedAt = Base.Clock.Now,
                    Source = "WhatsAppWebhook",
                    TextVersion = WhatsAppConsentEndpoints.TextVersion,
                    VerifiedAt = Base.Clock.Now,
                    ProviderMessageHash = WhatsAppReminders.Hash(Guid.NewGuid().ToString()),
                    Generation = (await db.WhatsAppSettings.SingleAsync(Token)).Generation
                });
                await db.SaveChangesAsync(Token);
            }
            return appointment;
        }
        public Task Work() => Reminders.ProcessOneAsync(Token);
        public async Task Due()
        { await Work(); await using var db = Base.Db(); Base.Clock.Now = await db.WhatsAppJobs.MinAsync(x => x.DueAt, Token); }
        public async Task<HttpResponseMessage> Webhook(Guid jobId, string state, string waba = "200", string phone = "300",
            bool signed = true, string providerId = "wamid.synthetic", object[]? errors = null)
        {
            var value = new
            {
                metadata = new { phone_number_id = phone },
                statuses = new[] { new { id = providerId, status = state, timestamp = Base.Clock.Now.ToUnixTimeSeconds().ToString(),
                    biz_opaque_callback_data = jobId.ToString("N"), errors } }
            };
            var payload = JsonSerializer.Serialize(new
            {
                @object = "whatsapp_business_account",
                entry = new[] { new { id = waba, changes = new[] { new { field = "messages", value } } } }
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint + "/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            if (signed) request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("synthetic-app-secret-32-characters"), Encoding.UTF8.GetBytes(payload))));
            using var client = Base.Client(); return await client.SendAsync(request, Token);
        }
        public async ValueTask DisposeAsync() { await Base.DisposeAsync(); File.Delete(ReviewPath); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledFeatureOrUnconnectedOwnerNeverCallsMeta(bool feature)
    {
        await using var f = new Fixture { Feature = feature }; await f.Start(); using var owner = await f.Owner();
        var state = await f.Read(owner); Assert.False(state.GetProperty("enabled").GetBoolean());
        await f.Book(owner); await f.Work(); Assert.Empty(f.Meta.Sent); Assert.Equal(0, f.Meta.Inspections);
        await using var db = f.Base.Db(); Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("unsupported")]
    [InlineData("failure")]
    [InlineData("template")]
    [InlineData("waba-only")]
    public async Task ConnectionIsServerVerifiedAndCannotEnableBeforeAllGates(string scenario)
    {
        await using var f = new Fixture(); f.Meta.Coexistence = scenario != "unsupported"; f.Meta.ConnectFails = scenario == "failure"; f.Meta.TemplateApproved = scenario != "template";
        await f.Start(); using var owner = await f.Owner(); await f.Connect(owner, scenario == "waba-only" ? "" : "300"); var state = await f.Read(owner);
        Assert.False(state.GetProperty("enabled").GetBoolean()); Assert.DoesNotContain("synthetic-access-token", state.GetRawText());
        Assert.Equal(scenario is "success" or "waba-only", state.GetProperty("ready").GetBoolean());
        File.Delete(f.ReviewPath); state = await f.Read(owner);
        using var response = await f.Post(owner, Endpoint + "/settings", new WhatsAppEndpoints.SettingsRequest(state.GetProperty("version").GetGuid(), true, "Both", 10, 100, 10, true));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode); Assert.Empty(f.Meta.Sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConsentRequiredAndTwoWorkersNeverDuplicate(bool consent)
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner, consent);
        await f.Work();
        if (!consent) { Assert.Empty(f.Meta.Sent); await using var empty = f.Base.Db(); Assert.Empty(await empty.WhatsAppJobs.ToArrayAsync(Token)); return; }
        await f.Due(); await Task.WhenAll(f.Work(), f.Work()); await f.Work();
        Assert.Single(f.Meta.Sent); await using var db = f.Base.Db(); Assert.Equal(2, await db.WhatsAppJobs.CountAsync(Token)); Assert.Single(await db.WhatsAppAttempts.ToArrayAsync(Token));
        Assert.Equal("12:00", f.Meta.Sent.Single().Time); Assert.Equal("19.10.2026", f.Meta.Sent.Single().Date);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("disconnect")]
    [InlineData("cancel")]
    [InlineData("token")]
    [InlineData("revoke")]
    public async Task EveryStopGateCancelsPendingAndKeepsConnectionIndependent(string gate)
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); var appointment = await f.Book(owner); await f.Due();
        await f.Relogin(owner);
        if (gate == "disable") { await f.Enable(owner, false); Assert.NotNull((await f.Read(owner)).GetProperty("maskedPhone").GetString()); }
        if (gate == "disconnect") { var s = await f.Read(owner); using var response = await f.Post(owner, Endpoint + "/disconnect", new { version = s.GetProperty("version").GetGuid() }); Assert.Equal(HttpStatusCode.OK, response.StatusCode); }
        if (gate == "cancel") { using var response = await f.Post(owner, $"/api/appointments/{appointment.Id}/cancel", new { version = appointment.Version, requestKey = Guid.NewGuid() }); Assert.Equal(HttpStatusCode.OK, response.StatusCode); }
        if (gate == "token") f.Meta.InvalidToken = true;
        if (gate == "revoke") { using var response = await f.Post(owner, $"/api/appointments/{appointment.Id}/reminder/disable", new { version = appointment.Version }); Assert.Equal(HttpStatusCode.NoContent, response.StatusCode); }
        await f.Work(); Assert.Empty(f.Meta.Sent); await using var db = f.Base.Db(); Assert.DoesNotContain(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.Status is "Pending" or "Processing");
    }

    [Theory]
    [InlineData("Unknown", 1)]
    [InlineData("TemporaryFailure", 3)]
    [InlineData("Failed", 1)]
    [InlineData("InvalidToken", 1)]
    public async Task OnlyDefiniteRejectionCanRetryWithFinitePersistentAttempts(string outcome, int calls)
    {
        await using var f = new Fixture(); f.Meta.SendResult = _ => Task.FromResult(new WhatsAppSendResult(outcome));
        await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner); await f.Due();
        for (var i = 0; i < 5; i++) { await f.Work(); f.Base.Clock.Now = f.Base.Clock.Now.AddSeconds(60); }
        Assert.Equal(calls, f.Meta.Sent.Count); await using var db = f.Base.Db(); Assert.Equal(calls, await db.WhatsAppAttempts.CountAsync(Token));
    }

    [Fact]
    public async Task SignedDuplicateOutOfOrderWebhookAndOtherBusinessCannotRewriteDelivery()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner); await f.Due(); await f.Work();
        var job = f.Meta.Sent.Single().CorrelationId;
        // PostgreSQL başlangıç anı alt-saniye, Meta webhook'u tam saniye olabilir.
        await using (var precision = f.Base.Db()) { var row = await precision.WhatsAppJobs.SingleAsync(x => x.Id == job, Token); row.StartedAt = row.StartedAt!.Value.AddMilliseconds(400); await precision.SaveChangesAsync(Token); }
        using var unsigned = await f.Webhook(job, "delivered", signed: false); Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        using var foreign = await f.Webhook(job, "delivered", waba: "999"); Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        using var delivered = await f.Webhook(job, "delivered"); using var duplicate = await f.Webhook(job, "delivered"); using var late = await f.Webhook(job, "sent");
        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode); Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode); Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        await using var db = f.Base.Db(); Assert.Equal("Delivered", (await db.WhatsAppJobs.SingleAsync(x => x.Id == job, Token)).Status); Assert.Equal(2, await db.WhatsAppDeliveryEvents.CountAsync(Token));
    }

    [Fact]
    public async Task AnonymousPasswordOnlyCsrfAndCrossInstanceCookieAreRejected()
    {
        await using var a = new Fixture(); await using var b = new Fixture(); await a.Start(); await b.Start();
        using var owner = await a.Owner(); using var anonymous = b.Base.Client();
        using var read = await anonymous.GetAsync(Endpoint + "/", Token); Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
        using var passwordOnly = a.Base.Client(); await PasswordStepAsync(passwordOnly);
        using var withoutMfa = await passwordOnly.GetAsync(Endpoint + "/", Token); Assert.Equal(HttpStatusCode.Unauthorized, withoutMfa.StatusCode);
        using (var scope = a.Base.App.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            Assert.True(await roles.RoleExistsAsync("Staff"));
            var staff = new AppUser { UserName = StaffEmail, Email = StaffEmail, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(staff, Password)).Succeeded); Assert.True((await users.AddToRoleAsync(staff, "Staff")).Succeeded);
        }
        using var staffClient = a.Base.Client();
        using var staffLogin = await a.Post(staffClient, "/api/auth/login", new { email = StaffEmail, password = Password }); Assert.Equal(HttpStatusCode.NoContent, staffLogin.StatusCode);
        foreach (var path in new[] { Endpoint + "/", Endpoint + "/history" })
        { using var denied = await staffClient.GetAsync(path, Token); Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode); }
        foreach (var path in new[] { "/connect/start", "/connect/complete", "/settings", "/disconnect" })
        { using var denied = await a.Post(staffClient, Endpoint + path, new { }); Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode); }
        using var noCsrf = await owner.PostAsJsonAsync(Endpoint + "/connect/start", new { version = (await a.Read(owner)).GetProperty("version").GetGuid() }, Token); Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
        foreach (var path in new[] { Endpoint + "/", Endpoint + "/history" })
        {
            using var foreignRequest = new HttpRequestMessage(HttpMethod.Get, path); foreignRequest.Headers.Add("Cookie", a.AuthCookie);
            using var foreignRead = await anonymous.SendAsync(foreignRequest, Token); Assert.Equal(HttpStatusCode.Unauthorized, foreignRead.StatusCode);
        }
        // İki kurulumun DB ve koruma amaçları ayrı; B'de A'nın kaydı yoktur.
        await a.Connect(owner); await using var db = b.Base.Db(); Assert.Null((await db.WhatsAppSettings.SingleAsync(Token)).ProtectedToken);
        Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token)); Assert.Empty(b.Meta.Sent);
        Assert.Null(b.Reminders.Unprotect(a.Reminders.Protect("synthetic-cross-instance-secret")));
        var booking = await WhatsAppConsentProofTests.Book(a); using var guest = booking.Guest;
        anonymous.DefaultRequestHeaders.Authorization = guest.DefaultRequestHeaders.Authorization;
        using var foreignConsent = await anonymous.GetAsync($"/api/public-booking/appointments/{booking.Result.Id}/whatsapp-consent", Token);
        Assert.Equal(HttpStatusCode.Forbidden, foreignConsent.StatusCode);
        using var bOwner = await b.Owner(); var ownHistory = await bOwner.GetFromJsonAsync<JsonElement>(Endpoint + "/history", Token);
        Assert.Empty(ownHistory.GetProperty("items").EnumerateArray());
        Assert.Null((await b.Read(bOwner)).GetProperty("maskedPhone").GetString());
    }

    [Fact]
    public async Task CustomerAccessConsentIsOptInRevocableAndCannotBeRegranted()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        var appointment = await f.Book(owner, false); var secret = new string('a', 43);
        await using (var db = f.Base.Db())
        {
            db.PublicAppointmentAccesses.Add(new() { AppointmentId = appointment.Id, TokenHash = PublicRequestSecurity.Hash(secret), Version = Guid.NewGuid(), FirstIssuedAt = f.Base.Clock.Now, ExpiresAt = f.Base.Clock.Now.AddDays(3) });
            await db.SaveChangesAsync(Token);
        }
        using var guest = f.Base.Client(); guest.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        var path = $"/api/public-booking/appointments/{appointment.Id}/whatsapp-consent";
        using var before = await guest.GetAsync(path, Token); Assert.False((await before.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("accepted").GetBoolean());
        using var grant = await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(true, "whatsapp-appointment-v1")); Assert.Equal(HttpStatusCode.Conflict, grant.StatusCode);
        await using (var db = f.Base.Db())
        {
            Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token));
            db.WhatsAppConsents.Add(new()
            {
                AppointmentId = appointment.Id,
                PhoneHash = WhatsAppReminders.Hash(Assert.IsType<string>(appointment.CustomerPhone)),
                AcceptedAt = f.Base.Clock.Now,
                Source = "WhatsAppWebhook",
                TextVersion = WhatsAppConsentEndpoints.TextVersion,
                VerifiedAt = f.Base.Clock.Now,
                ProviderMessageHash = WhatsAppReminders.Hash("synthetic-proof"),
                Generation = (await db.WhatsAppSettings.SingleAsync(Token)).Generation
            });
            await db.SaveChangesAsync(Token);
        }
        f.Base.App.Services.GetRequiredService<IConfiguration>()["WhatsApp:Enabled"] = "false";
        using var revoke = await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(false, "whatsapp-appointment-v1")); Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        f.Base.App.Services.GetRequiredService<IConfiguration>()["WhatsApp:Enabled"] = "true";
        using var replay = await f.Post(guest, path, new WhatsAppEndpoints.ConsentRequest(true, "whatsapp-appointment-v1")); Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        await f.Work(); Assert.Empty(f.Meta.Sent);
    }

    [Fact]
    public async Task MoveCancelsOldJobsAndReturningToSameTimeDoesNotRecreateThem()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); var appointment = await f.Book(owner); await f.Work();
        using var move = await f.Post(owner, $"/api/appointments/{appointment.Id}/move", new AppointmentMoveEndpoints.Request(appointment.Version, Guid.NewGuid(), f.Base.StaffId, "2026-10-19T14:00:00+03:00"));
        Assert.Equal(HttpStatusCode.OK, move.StatusCode); var moved = (await move.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token))!;
        using var back = await f.Post(owner, $"/api/appointments/{appointment.Id}/move", new AppointmentMoveEndpoints.Request(moved.Version, Guid.NewGuid(), f.Base.StaffId, "2026-10-19T12:00:00+03:00"));
        Assert.Equal(HttpStatusCode.OK, back.StatusCode); await f.Work();
        await using var db = f.Base.Db(); Assert.Equal(4, await db.WhatsAppJobs.CountAsync(Token)); Assert.All(await db.WhatsAppJobs.ToArrayAsync(Token), x => Assert.Equal("Cancelled", x.Status));
    }

    [Fact]
    public async Task StaffMovePreservesSentHistoryAndReassignmentKeepsOnlyTheNewSchedule()
    {
        await using var fixture = new Fixture();
        await fixture.Start();
        using var owner = await fixture.Owner();
        using var scope = fixture.Base.App.Services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync("Staff")) Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("Staff"))).Succeeded);
        using var staff = fixture.Base.App.CreateClient();
        staff.DefaultRequestHeaders.Add("Origin", staff.BaseAddress!.GetLeftPart(UriPartial.Authority));
        const string email = "reminder-mover@example.test";
        await InviteWithPermissionsAsync(owner, staff, email, ["AppointmentRead", "AppointmentReschedule", "AppointmentReassign"]);
        var key = await EnableStaffMfaAsync(staff, email);
        await fixture.Connect(owner);
        await fixture.Enable(owner);
        var appointment = await fixture.Book(owner);
        var path = $"/api/appointments/{appointment.Id}/move";
        await fixture.Due();
        await fixture.Work();
        Assert.Single(fixture.Meta.Sent);
        await LoginStaffMfaAsync(staff, email, key);

        const string newStart = "2026-10-19T14:00:00+03:00";
        var change = new AppointmentMoveEndpoints.Request(appointment.Version, Guid.NewGuid(), fixture.Base.StaffId, newStart);
        await using var db = fixture.Base.Db();
        var before = await db.WhatsAppJobs.AsNoTracking().ToArrayAsync(Token);
        var processed = Assert.Single(before, job => job.Status == "Accepted");
        using var move = await fixture.Post(staff, path, change);
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        var moved = Assert.IsType<AppointmentEndpoints.AppointmentResponse>(await move.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token));
        using var replay = await fixture.Post(staff, path, change);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var target = new StaffMember { Id = Guid.NewGuid(), Name = "Yedek personel", Version = Guid.NewGuid() };
        db.StaffMembers.Add(target);
        db.StaffServiceAssignments.Add(new() { StaffMemberId = target.Id, ServiceDefinitionId = fixture.Base.ServiceId });
        db.StaffWorkingDays.AddRange(Enumerable.Range(0, 7).Select(day => new StaffWorkingDay
        {
            StaffMemberId = target.Id,
            Day = day,
            OpensAtMinute = 540,
            ClosesAtMinute = 1200
        }));
        await db.SaveChangesAsync(Token);
        using var reassign = await fixture.Post(staff, path, new AppointmentMoveEndpoints.Request(moved.Version, Guid.NewGuid(), target.Id, newStart));
        Assert.Equal(HttpStatusCode.OK, reassign.StatusCode);
        var reassigned = Assert.IsType<AppointmentEndpoints.AppointmentResponse>(await reassign.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token));
        var jobs = await db.WhatsAppJobs.AsNoTracking().ToArrayAsync(Token);
        Assert.Equal(4, jobs.Length);
        Assert.Equal("Accepted", jobs.Single(job => job.Id == processed.Id).Status);
        Assert.Single(jobs, job => job.StartsAt.UtcDateTime == appointment.StartsAt && job.Status == "Cancelled");
        var pending = jobs.Where(job => job.Status == "Pending").OrderBy(job => job.DueAt).ToArray();
        Assert.Equal(new[] { 1440, 120 }, pending.Select(job => job.LeadMinutes));
        Assert.All(pending, job =>
        {
            Assert.Equal(reassigned.StartsAt, job.StartsAt.UtcDateTime);
            Assert.Equal(reassigned.Version, job.AppointmentVersion);
        });
        fixture.Base.Clock.Now = pending[0].DueAt;
        fixture.Meta.SendResult = _ => Task.FromResult(new WhatsAppSendResult("Accepted", "wamid.synthetic.rescheduled"));
        await Task.WhenAll(fixture.Work(), fixture.Work());
        Assert.Equal(new[] { "12:00", "14:00" }, fixture.Meta.Sent.Select(message => message.Time));
        Assert.Equal(2, await db.WhatsAppAttempts.CountAsync(Token));
    }

    [Fact]
    public async Task InFlightCancellationAndCrashLeaseNeverResendUnknown()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); var appointment = await f.Book(owner); await f.Due();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Meta.SendResult = async token => { entered.SetResult(); await release.Task.WaitAsync(token); throw new HttpRequestException("synthetic reply lost"); };
        var worker = f.Work(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await f.Relogin(owner);
        using var cancel = await f.Post(owner, $"/api/appointments/{appointment.Id}/cancel", new AppointmentStatusEndpoints.Request(appointment.Version, Guid.NewGuid())); Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        release.SetResult(); await worker; await f.Work(); Assert.Single(f.Meta.Sent);
        await using var db = f.Base.Db(); Assert.Contains(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.Status == "Unknown");
        Assert.DoesNotContain(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.Status is "Pending" or "Processing");
    }

    [Fact]
    public async Task PersistentCostCeilingAndRestoreCannotReactivateSending()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner);
        await using (var db = f.Base.Db()) { var s = await db.WhatsAppSettings.SingleAsync(Token); s.MonthlyCostLimit = 0.01m; await db.SaveChangesAsync(Token); }
        await f.Due(); await f.Work(); Assert.Empty(f.Meta.Sent);
        await using (var db = f.Base.Db())
        {
            Assert.Contains(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.Status == "Budget");
            await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../deploy/Invalidate-RestoredPublicAccess.sql")), Token), Token);
            var settings = await db.WhatsAppSettings.SingleAsync(Token); Assert.False(settings.Enabled); Assert.Null(settings.ProtectedToken);
            Assert.NotNull((await db.WhatsAppConsents.SingleAsync(Token)).RevokedAt);
        }
        await f.Work(); Assert.Empty(f.Meta.Sent);
    }

    [Fact]
    public async Task MigrationIsRepeatableEmptyDownWorksAndPopulatedDownRejectsDataLoss()
    {
        await using var f = new Fixture { Feature = false }; await f.Start(BookingTestFixture.BeforeSmsCleanup);
        await using (var db = f.Base.Db())
        {
            await db.GetService<IMigrator>().MigrateAsync(BookingTestFixture.BeforeSmsCleanup, Token);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261028232456_SubscriptionRecords", Token);
            await db.GetService<IMigrator>().MigrateAsync(BookingTestFixture.BeforeSmsCleanup, Token);
            Assert.False((await db.WhatsAppSettings.SingleAsync(Token)).Enabled);
        }
        // Tarihsel şema, güncel sender modelindeki Kind sütunundan önceye aittir.
        // Eski iş biçimini doğrudan fixture şemasına yaz, sonra gerçek migration zincirini çalıştır.
        using var owner = await f.Owner(); var appointment = await f.Book(owner, consent: false);
        await using var final = f.Base.Db();
        var block = await final.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, Token);
        var generation = await final.WhatsAppSettings.Select(x => x.Generation).SingleAsync(Token);
        foreach (var lead in WhatsAppReminders.Leads("Both"))
        {
            var due = block.StartsAt.AddMinutes(-lead);
            await final.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "WhatsAppJobs" ("Id", "AppointmentId", "AppointmentVersion", "Generation", "StartsAt", "LeadMinutes",
                    "DueAt", "NextAttemptAt", "Status", "Attempts", "ReservedCost")
                VALUES ({Guid.NewGuid()}, {appointment.Id}, {appointment.Version}, {generation}, {block.StartsAt}, {lead},
                    {due}, {due}, 'Pending', 0, 0)
                """, Token);
        }
        await Assert.ThrowsAnyAsync<Exception>(() => final.GetService<IMigrator>().MigrateAsync("20261028232456_SubscriptionRecords", Token));
        Assert.Equal(2, await final.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"WhatsAppJobs\"").SingleAsync(Token));
        await final.Database.MigrateAsync(Token);
        var jobs = await final.WhatsAppJobs.AsNoTracking().ToArrayAsync(Token);
        Assert.Equal(2, jobs.Length);
        Assert.All(jobs, job => Assert.Equal("Reminder", job.Kind));
        await BookingTestFixture.AssertNoLegacySchemaAsync(final);
    }

    [Fact]
    public async Task AppointmentInstantAndTemplateUseBusinessZoneAcrossDst()
    {
        await using var f = new Fixture { Zone = "Europe/Berlin" }; await f.Start(); using var owner = await f.Owner();
        await f.Connect(owner); await f.Enable(owner); await f.Book(owner, start: "2026-10-25T12:00:00+03:00"); await f.Due(); await f.Work();
        var sent = Assert.Single(f.Meta.Sent); Assert.Equal("25.10.2026", sent.Date); Assert.Equal("10:00", sent.Time);
        await using var db = f.Base.Db(); var job = await db.WhatsAppJobs.SingleAsync(x => x.Id == sent.CorrelationId, Token);
        Assert.Equal(TimeSpan.FromHours(24), job.StartsAt - job.DueAt);
    }

    [Fact]
    public async Task RestrictedDatabaseRoleCannotDeleteHistoryOrForgeConsent()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner); await f.Due();
        await using (var db = f.Base.Db())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE ROLE app_user LOGIN PASSWORD 'SyntheticApp!123'; GRANT USAGE ON SCHEMA public TO app_user", Token);
            await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../deploy/app-user-grants.sql")), Token), Token);
        }
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(f.Base.Database.GetConnectionString()) { Username = "app_user", Password = "SyntheticApp!123" }.ConnectionString;
        await using var restrictedApp = f.Base.App.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:AppDatabase"] = connection })));
        await restrictedApp.Services.GetRequiredService<WhatsAppReminders>().ProcessOneAsync(Token);
        Assert.Single(f.Meta.Sent);
        await using var limited = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        Assert.Equal(2, await limited.WhatsAppJobs.CountAsync(Token));
        foreach (var sql in new[] { "DELETE FROM \"WhatsAppJobs\"", "TRUNCATE \"WhatsAppAttempts\"", "UPDATE \"WhatsAppConsents\" SET \"PhoneHash\"=repeat('A',64)",
            "UPDATE \"WhatsAppJobs\" SET \"Generation\"=gen_random_uuid()", "UPDATE \"WhatsAppAttempts\" SET \"ReservedCost\"=0" })
            Assert.Equal("42501", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() => limited.Database.ExecuteSqlRawAsync(sql, Token))).SqlState);
        await limited.Database.ExecuteSqlRawAsync("UPDATE \"WhatsAppConsents\" SET \"RevokedAt\"=clock_timestamp()", Token);
    }

    [Fact]
    public async Task OneTimeStateRejectsReplayAndFailedDisconnectKeepsLocalSendingOff()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner();
        var initial = await f.Read(owner);
        using var start = await f.Post(owner, Endpoint + "/connect/start", new { version = initial.GetProperty("version").GetGuid() });
        var session = await start.Content.ReadFromJsonAsync<JsonElement>(Token);
        var body = new WhatsAppEndpoints.ConnectRequest(session.GetProperty("version").GetGuid(), session.GetProperty("state").GetString()!, "synthetic-code", "200", "300");
        using var first = await f.Post(owner, Endpoint + "/connect/complete", body); Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var replay = await f.Post(owner, Endpoint + "/connect/complete", body); Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        await f.Enable(owner); await f.Book(owner); await f.Work(); f.Meta.DisconnectFails = true;
        using var disconnect = await f.Post(owner, Endpoint + "/disconnect", new { version = (await f.Read(owner)).GetProperty("version").GetGuid() });
        Assert.False((await disconnect.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("remoteDisconnected").GetBoolean());
        await f.Work(); await using var db = f.Base.Db(); var settings = await db.WhatsAppSettings.SingleAsync(Token);
        Assert.False(settings.Enabled); Assert.Null(settings.ProtectedToken); Assert.All(await db.WhatsAppJobs.ToArrayAsync(Token), x => Assert.Equal("Cancelled", x.Status));
    }

    [Fact]
    public async Task ChangedTariffCannotUseOwnersPreviouslyDisplayedCostAcceptance()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner);
        var displayed = await f.Read(owner);
        var review = JsonSerializer.Deserialize<WhatsAppOptions.Review>(await File.ReadAllTextAsync(f.ReviewPath, Token))!;
        await File.WriteAllTextAsync(f.ReviewPath, JsonSerializer.Serialize(review with { MaximumUnitCost = 0.07m }), Token);
        using var rejected = await f.Post(owner, Endpoint + "/settings", new WhatsAppEndpoints.SettingsRequest(displayed.GetProperty("version").GetGuid(), true, "Both", 100, 2000, 10, true, displayed.GetProperty("rateVersion").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.False((await f.Read(owner)).GetProperty("enabled").GetBoolean()); await f.Enable(owner);
        await f.Book(owner); await f.Due(); await f.Relogin(owner);
        await File.WriteAllTextAsync(f.ReviewPath, JsonSerializer.Serialize(review with { MaximumUnitCost = 0.09m }), Token);
        await f.Work(); Assert.Empty(f.Meta.Sent);
        Assert.False((await f.Read(owner)).GetProperty("ready").GetBoolean());
        await f.Enable(owner, false); await f.Enable(owner);
        await using var db = f.Base.Db();
        Assert.Equal((await f.Read(owner)).GetProperty("rateVersion").GetString(), (await db.WhatsAppSettings.SingleAsync(Token)).AcceptedRateVersion);
    }

    [Fact]
    public async Task TransientInspectionOutageWaitsWithoutDisconnectingOrSending()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); await f.Book(owner); await f.Due();
        f.Meta.InspectionUnavailable = true; await f.Work(); Assert.Empty(f.Meta.Sent);
        await using (var db = f.Base.Db())
        {
            Assert.True((await db.WhatsAppSettings.SingleAsync(Token)).Enabled);
            Assert.Contains(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.NextAttemptAt == f.Base.Clock.Now.AddSeconds(30));
        }
        var calls = f.Meta.Inspections; await f.Work(); Assert.Equal(calls, f.Meta.Inspections);
        f.Meta.InspectionUnavailable = false; f.Base.Clock.Now = f.Base.Clock.Now.AddSeconds(30); await f.Work(); Assert.Single(f.Meta.Sent);
    }

    [Fact]
    public async Task ExpandingScheduleKeepsExistingPendingLeadAndAddsOnlyTheMissingOne()
    {
        await using var f = new Fixture(); await f.Start(); using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner, schedule: "Day"); await f.Book(owner); await f.Work();
        await f.Enable(owner, schedule: "Both"); await f.Work();
        await using var db = f.Base.Db(); var jobs = await db.WhatsAppJobs.ToArrayAsync(Token);
        Assert.Equal(2, jobs.Length); Assert.All(jobs, x => Assert.Equal("Pending", x.Status)); Assert.Equal(new[] { 120, 1440 }, jobs.Select(x => x.LeadMinutes).Order().ToArray());
    }

    [Fact]
    public async Task RealBrowserUsesActualApiAndResponsiveSettingsWithoutSyntheticTabs()
    {
        // CI'da yalnız isteğe bağlı görsel kapı; yerelde açıkça seçilerek çalıştırılır.
        if (Environment.GetEnvironmentVariable("WHATSAPP_BROWSER_ACCEPTANCE") != "1") return;
        await using var f = new Fixture(); await f.Start(); f.Base.App.UseKestrel(0);
        using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner); var first = await f.Book(owner); await f.Work();
        var guest = await f.Book(owner, false, "2026-10-19T14:00:00+03:00");
        var guestSecret = new string('g', 43); var viewSecret = new string('v', 43); Guid viewId;
        await using (var seed = f.Base.Db())
        {
            var publicAppointment = await seed.Appointments.SingleAsync(x => x.Id == guest.Id, Token);
            publicAppointment.Source = "Public"; publicAppointment.ActorId = null; publicAppointment.BookingPolicyVersion = f.Base.PolicyVersion;
            publicAppointment.CustomerCancellationLeadMinutes = 60; publicAppointment.RequiresBusinessApproval = false;
            (await seed.BusinessProfiles.SingleAsync(Token)).Name = "Sentetik Kuaför";
            seed.PublicAppointmentAccesses.Add(new() { AppointmentId = guest.Id, TokenHash = PublicRequestSecurity.Hash(guestSecret), Version = Guid.NewGuid(), FirstIssuedAt = f.Base.Clock.Now, ExpiresAt = f.Base.Clock.Now.AddDays(3) });
            var job = await seed.WhatsAppJobs.FirstAsync(x => x.AppointmentId == first.Id, Token); viewId = job.Id;
            job.AccessHash = WhatsAppReminders.Hash(viewSecret); await seed.SaveChangesAsync(Token);
        }
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var info = new System.Diagnostics.ProcessStartInfo("node") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("tests/Web.E2E/whatsapp-reminders.cjs");
        info.Environment["WHATSAPP_TEST_ORIGIN"] = owner.BaseAddress!.GetLeftPart(UriPartial.Authority);
        info.Environment["WHATSAPP_TEST_COOKIE"] = f.AuthCookie;
        info.Environment["WHATSAPP_GUEST_APPOINTMENT"] = guest.Id.ToString(); info.Environment["WHATSAPP_GUEST_TOKEN"] = guestSecret;
        info.Environment["WHATSAPP_VIEW_JOB"] = viewId.ToString(); info.Environment["WHATSAPP_VIEW_TOKEN"] = viewSecret;
        using var process = System.Diagnostics.Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync(Token); var error = process.StandardError.ReadToEndAsync(Token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token); timeout.CancelAfter(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        Assert.True(process.ExitCode == 0, (await output) + (await error));
        await using var db = f.Base.Db(); var settings = await db.WhatsAppSettings.SingleAsync(Token);
        Assert.False(settings.Enabled); Assert.NotNull(settings.ProtectedToken); Assert.Empty(f.Meta.Sent);
    }
}
