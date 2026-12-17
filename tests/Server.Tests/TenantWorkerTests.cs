using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using MimeKit;
using Server.Features.Identity;
using Server.Features.WhatsApp;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantWorkerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Webhook = "/api/whatsapp-reminders/webhook";
    internal static string Key() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    private static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    [Theory]
    [InlineData("Production", "SyntheticManagement", true)]
    [InlineData("Development", "SingleTenant", false)]
    [InlineData("Development", "SyntheticManagement", false)]
    public void WorkersRequireDevelopmentManagementAndBooking(string environment, string mode, bool booking)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TenantRouting:Mode"] = mode,
            [TenantWorkers.ConfigurationKey] = "true",
            [TenantPublicBookingEndpoints.ConfigurationKey] = booking.ToString()
        });
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Fact]
    public void ProviderIdentifiersCannotBeSharedAcrossTenants()
    {
        var a = Account(new(Guid.NewGuid(), "mt05a-a", Guid.NewGuid()), "201", "301", DateTimeOffset.UtcNow);
        var b = Account(new(Guid.NewGuid(), "mt05a-b", Guid.NewGuid()), "202", "302", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => new SyntheticWhatsAppAccounts(new(Key(), Key(), [a, b with { WabaId = a.WabaId, Review = b.Review with { WabaId = a.WabaId } }])));
        Assert.Throws<InvalidOperationException>(() => new SyntheticWhatsAppAccounts(new(Key(), Key(), [a, b with { PhoneId = a.PhoneId, Review = b.Review with { PhoneId = a.PhoneId } }])));
        Assert.Null(new SyntheticWhatsAppAccounts(new(Key(), Key(), [a, b])).Find(a.WabaId, b.PhoneId));
    }

    [Fact(Explicit = true)]
    public async Task TwoProvisionedTenantWorkersShareVerifiedRoutingAcrossPendingConsentDispatchAndOwnerMail()
    {
        var input = JsonSerializer.Deserialize<Fixture>(await Console.In.ReadLineAsync(Token)
            ?? throw new InvalidOperationException("Workers fixture required."), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(Guid.TryParseExact(input.Run, "N", out _));
        Assert.True(input.PgPort is > 1024 and <= 65535 && input.PgPort is not (8080 or 9080 or 9092 or 56432));
        Assert.InRange(input.Tenants.Length, 2, 3);
        Assert.Equal(new[] { "mt05a-a", "mt05a-b", "mt05a-c" }.Take(input.Tenants.Length), input.Tenants.Select(x => x.Slug));
        Assert.Equal(input.Tenants.Length, input.Tenants.Select(x => x.Tenant).Distinct().Count());
        var root = OperatorTestEnvironment.RepoRoot();
        var work = Path.Combine(root, ".local", $"mt05a-{input.Run}");
        ProvisionedTenantCredential.CheckPrivateDirectory(work);
        var local = TenantRoutingHost.LoadLocal(work);
        Assert.Equal(work, TenantRoutingHost.ProjectRoot(work));
        Assert.Equal(input.PgPort, local.Platform.LoopbackPort);
        await new MtTemporaryPostgres(input.Run, input.Container, input.ImageId, input.PgPort).VerifyAsync(local.Platform, Token);
        var clock = new Clock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60 * 60));
        var a = Account(input.Tenants[0], "201", "301", clock.Now);
        var b = Account(input.Tenants[1], "202", "302", clock.Now);
        var c = input.Tenants.Length == 3 ? Account(input.Tenants[2], "203", "303", clock.Now) : null;
        var profile = new SyntheticWhatsAppProfile(Key(), Key(), c is null ? [a, b] : [a, b, c]);
        var settings = new TenantRoutingSettings
        {
            Platform = local.Platform,
            PlatformPassword = local.PlatformPassword,
            Endpoints = local.Endpoints,
            Credentials = local.Credentials,
            ProvisionedCredentialsDirectory = local.ProvisionedCredentialsDirectory,
            SyntheticWhatsApp = profile
        };
        var keys = Path.Combine(work, ".local", "mt", "mt04b", "workers-keys");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TenantRouting:Mode"] = "SyntheticManagement",
            [TenantWorkers.ConfigurationKey] = "true",
            [TenantPublicBookingEndpoints.ConfigurationKey] = "true",
            ["WhatsApp:Enabled"] = "true",
            ["IdentityEmail:Mode"] = "Smtp"
        });
        using var web = new PhysicalFileProvider(Path.Combine(root, "src", "Server", "wwwroot"));
        builder.Environment.WebRootFileProvider = web;
        builder.Logging.ClearProviders();
        builder.AddTrustedReverseProxy();
        TenantRoutingHost.Add(builder, settings);
        builder.AddTenantApplicationIdentity(settings, keys);
        builder.Services.AddSingleton<TimeProvider>(clock);
        foreach (var scheme in new[] { IdentityConstants.ApplicationScheme, IdentityConstants.TwoFactorUserIdScheme })
            builder.Services.Configure<CookieAuthenticationOptions>(scheme, options => options.TimeProvider = clock);
        builder.Services.AddSingleton<SwitchableEmailTransport>();
        builder.Services.AddSingleton<IIdentityEmailTransport>(services => services.GetRequiredService<SwitchableEmailTransport>());
        // Drive each real coordinator page explicitly for deterministic clock changes and assertions.
        var hosted = Assert.Single(builder.Services, entry => entry.ServiceType == typeof(IHostedService) &&
            entry.ImplementationType == typeof(TenantWorkers));
        builder.Services.Remove(hosted);
        builder.Services.AddSingleton<TenantWorkers>();
        await using var app = builder.Build();
        TenantRoutingHost.Map(app, tenantIdentity: true, tenantManagement: true);
        await app.StartAsync(Token);

        var target = settings.Endpoints[ProvisionedTenantCredential.LocalEndpoint];
        Assert.Equal(input.PgPort, target.LoopbackPort);
        await using var connectionA = target.Openable(ProvisionedTenantCredential.Database(a.TenantId), "postgres", input.AdminPassword);
        await using var connectionB = target.Openable(ProvisionedTenantCredential.Database(b.TenantId), "postgres", input.AdminPassword);
        await using var connectionC = c is null ? null : target.Openable(ProvisionedTenantCredential.Database(c.TenantId), "postgres", input.AdminPassword);
        await using var dbA = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionA).Options);
        await using var dbB = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionB).Options);
        await using var dbC = connectionC is null ? null : new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionC).Options);
        AppDbContext[] databases = dbC is null ? [dbA, dbB] : [dbA, dbB, dbC];
        var pending = Guid.NewGuid();
        var future = Guid.NewGuid();
        var confirmed = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var aSecret = await Seed(dbA, input.Tenants[0], a, keys, clock.Now, pending, future, confirmed, ownerId);
        var bSecret = await Seed(dbB, input.Tenants[1], b, keys, clock.Now, pending, future, confirmed, ownerId);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
        { BaseAddress = new(Assert.Single(app.Urls)), Timeout = TimeSpan.FromSeconds(15) };
        var consentA = $"/{a.Slug}/api/public-booking/appointments/{confirmed}/whatsapp-consent";
        var consentB = $"/{b.Slug}/api/public-booking/appointments/{confirmed}/whatsapp-consent";
        var csrfA = await Csrf(client, TenantRoutePath.BookingHost, $"/{a.Slug}/api/public-booking/csrf");
        var csrfB = await Csrf(client, TenantRoutePath.BookingHost, $"/{b.Slug}/api/public-booking/csrf");
        using (var rejected = await Send(client, TenantRoutePath.BookingHost, consentB, bearer: aSecret))
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        var challengeA = await Challenge(client, consentA, aSecret, csrfA);
        var challengeB = await Challenge(client, consentB, bSecret, csrfB);
        var entries = new List<object> { ConsentEntry(a, challengeA, clock.Now), ConsentEntry(b, challengeB, clock.Now) };
        if (dbC is not null && c is not null)
        {
            var secret = await Seed(dbC, input.Tenants[2], c, keys, clock.Now, pending, future, confirmed, ownerId);
            var csrf = await Csrf(client, TenantRoutePath.BookingHost, $"/{c.Slug}/api/public-booking/csrf");
            var challenge = await Challenge(client, $"/{c.Slug}/api/public-booking/appointments/{confirmed}/whatsapp-consent", secret, csrf);
            entries.Add(ConsentEntry(c, challenge, clock.Now));
        }
        var body = new { @object = "whatsapp_business_account", entry = entries };
        Assert.Equal(HttpStatusCode.Unauthorized, await Hook(client, body, Key()));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await Hook(client, new { padding = new string('x', 65537) }, profile.SigningKey));
        Assert.Equal(HttpStatusCode.BadRequest, await Hook(client, new { entry = Array.Empty<string>() }, profile.SigningKey));
        Assert.Equal(HttpStatusCode.Conflict, await Hook(client, new
        {
            @object = "whatsapp_business_account",
            entry = new[] { ConsentEntry(a with { PhoneId = b.PhoneId }, challengeA, clock.Now) }
        }, profile.SigningKey));
        Assert.Equal(0, await dbA.WhatsAppConsents.CountAsync(Token));
        Assert.Equal(0, await dbB.WhatsAppConsents.CountAsync(Token));
        Assert.Equal(HttpStatusCode.OK, await Hook(client, new
        { @object = "whatsapp_business_account", entry = new[] { ConsentEntry(b, challengeA, clock.Now) } }, profile.SigningKey));
        Assert.Equal(0, await dbB.WhatsAppConsents.CountAsync(Token));
        Assert.Equal(HttpStatusCode.OK, await Hook(client, body, profile.SigningKey));
        Assert.Equal(HttpStatusCode.OK, await Hook(client, body, profile.SigningKey));
        var commonJobId = Guid.NewGuid();
        foreach (var db in databases)
        {
            Assert.Equal(1, await db.WhatsAppJobs.Where(x => x.LeadMinutes == 1440)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Id, commonJobId), Token));
            Assert.NotNull(await db.WhatsAppConsents.Select(x => x.VerifiedAt).SingleAsync(Token));
            Assert.Equal(2, await db.WhatsAppJobs.CountAsync(Token));
        }
        foreach (var account in profile.Accounts)
        {
            var auth = $"/isletme/{account.Slug}/api/auth";
            var csrf = await Csrf(client, TenantRoutePath.PanelHost, auth + "/csrf");
            using var request = await Send(client, TenantRoutePath.PanelHost, auth + "/password-reset-request",
                new { email = "owner-mt05a@example.test" }, csrf);
            Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        }
        var coordinator = app.Services.GetRequiredService<TenantWorkers>();
        await coordinator.RunPageAsync(Token);
        var transport = app.Services.GetRequiredService<SyntheticIdentityEmailTransport>();
        var messages = new Dictionary<string, (Uri Link, string Id)>();
        while (transport.TryTake(out var mail))
        {
            Assert.Equal("owner-mt05a@example.test", mail.Recipient);
            var address = new Uri(Assert.Single(mail.Body.Split('\n'), line => line.StartsWith("http://", StringComparison.Ordinal)).Trim());
            Assert.Equal(TenantRoutePath.PanelHost, address.Host);
            Assert.Equal(client.BaseAddress.Port, address.Port);
            messages.Add(address.AbsolutePath.Split('/')[2], (address, mail.MessageId));
        }
        Assert.Equal(input.Tenants.Length, messages.Count);
        Assert.Equal(messages.Count, messages.Values.Select(message => message.Id).Distinct().Count());
        clock.Now = clock.Now.AddMinutes(10).AddSeconds(1);
        await coordinator.RunPageAsync(Token);
        await coordinator.RunPageAsync(Token);
        foreach (var db in databases)
        {
            Assert.Equal("Cancelled", await db.AppointmentTimeBlocks.Where(x => x.AppointmentId == pending).Select(x => x.Status).SingleAsync(Token));
            Assert.Equal("Pending", await db.AppointmentTimeBlocks.Where(x => x.AppointmentId == future).Select(x => x.Status).SingleAsync(Token));
            Assert.Equal(1, await db.AppointmentAudits.CountAsync(x => x.AppointmentId == pending && x.Kind == "Expired", Token));
            Assert.Equal(1, await db.IdentityEmailQuotas.Select(x => x.Attempts).SingleAsync(Token));
            Assert.True(await db.Users.Where(x => x.Id == ownerId).Select(x => x.TwoFactorEnabled).SingleAsync(Token));
            Assert.Equal(1, await db.WhatsAppAttempts.CountAsync(Token));
            Assert.Equal("Accepted", await db.WhatsAppJobs.Where(x => x.LeadMinutes == 1440).Select(x => x.Status).SingleAsync(Token));
        }
        var job = await dbA.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.LeadMinutes == 1440, Token);
        var provider = job.ProviderId ?? throw new InvalidOperationException("Synthetic send missing.");
        Assert.Equal(commonJobId, job.Id);
        Assert.Equal(provider, await dbB.WhatsAppJobs.Where(x => x.Id == commonJobId).Select(x => x.ProviderId).SingleAsync(Token));
        var statusBody = new { @object = "whatsapp_business_account", entry = new[] { StatusEntry(a, provider, clock.Now, "read") } };
        Assert.Equal(HttpStatusCode.OK, await Hook(client, statusBody, profile.SigningKey));
        Assert.Equal(HttpStatusCode.OK, await Hook(client, statusBody, profile.SigningKey));
        Assert.Equal(1, await dbA.WhatsAppDeliveryEvents.CountAsync(Token));
        Assert.Equal("Read", await dbA.WhatsAppJobs.Where(x => x.Id == job.Id).Select(x => x.Status).SingleAsync(Token));
        Assert.Equal(0, await dbB.WhatsAppDeliveryEvents.CountAsync(Token));
        var ring = TenantIdentityKeys.CreateTenantRing(keys, a.TenantId);
        var reminderToken = ring.CreateProtector("WhatsApp.ReminderAccess.v1", a.TenantId.ToString("D"), job.Id.ToString("D"))
            .Unprotect(job.ProtectedAccess!);
        var password = await AssertResetAsync(client, messages[a.Slug].Link, a, b);
        if (input.Browser)
        {
            var session = await OwnerSessionAsync(app.Services, client, a, password);
            var recoveryLink = await RecoveryLinkAsync(dbA, client, a, session, transport, clock.Now);
            using var reminder = await Send(client, TenantRoutePath.PanelHost,
                $"/isletme/{a.Slug}/api/appointments/{confirmed}/reminder", csrf: (session, ""));
            Assert.Equal(HttpStatusCode.OK, reminder.StatusCode);
            var details = await reminder.Content.ReadFromJsonAsync<JsonElement>(Token);
            Assert.Equal("WhatsApp", details.GetProperty("channel").GetString());
            Assert.True(details.GetProperty("consentAccepted").GetBoolean());
            await BrowserAsync(root, new
            {
                input.Run,
                Port = client.BaseAddress.Port,
                Consent = $"/{a.Slug}/sonuc/{confirmed}#erisim={aSecret}",
                Reminder = $"/{a.Slug}/hatirlatma/{job.Id}#{reminderToken}",
                Reset = messages[a.Slug].Link.PathAndQuery + messages[a.Slug].Link.Fragment,
                Settings = $"/isletme/{a.Slug}/yonetim/isletme/whatsapp-hatirlatmalari",
                Appointment = $"/isletme/{a.Slug}/yonetim/randevular/{confirmed}",
                Verification = recoveryLink.PathAndQuery + recoveryLink.Fragment,
                OwnerCookies = session.Split("; ")
            });
            Assert.NotNull(await dbA.OwnerRecoveryEmails.Select(x => x.VerifiedAt).SingleAsync(Token));
        }
        var cPassword = c is null ? null : await AssertResetAsync(client, messages[c.Slug].Link, c, b);
        using (var revoke = await Send(client, TenantRoutePath.BookingHost, consentA, new { accepted = false, textVersion = WhatsAppConsentEndpoints.TextVersion }, csrfA, aSecret))
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Hook(client, body, profile.SigningKey));
        Assert.NotNull(await dbA.WhatsAppConsents.Select(x => x.RevokedAt).SingleAsync(Token));
        Assert.Null(await dbB.WhatsAppConsents.Select(x => x.RevokedAt).SingleAsync(Token));
        clock.Now = clock.Now.AddHours(22);
        await coordinator.RunPageAsync(Token);
        Assert.Equal(1, await dbA.WhatsAppAttempts.CountAsync(Token));
        Assert.Equal(2, await dbB.WhatsAppAttempts.CountAsync(Token));
        string? cSession = null;
        if (dbC is not null && c is not null && cPassword is not null)
        {
            Assert.Equal(2, await dbC.WhatsAppAttempts.CountAsync(Token));
            Assert.Null(await dbC.WhatsAppConsents.Select(x => x.RevokedAt).SingleAsync(Token));
            cSession = await OwnerSessionAsync(app.Services, client, c, cPassword);
        }

        // Pause an already started synthetic delivery, then change A's routing revision while the session holds admission.
        var aAuth = $"/isletme/{a.Slug}/api/auth";
        var recovery = await dbA.OwnerRecoveryEmails.SingleAsync(Token);
        recovery.StampHash = OwnerRecoveryEmailEndpoints.Hash(await dbA.Users.Select(x => x.SecurityStamp!).SingleAsync(Token));
        await dbA.SaveChangesAsync(Token);
        var newCsrf = await Csrf(client, TenantRoutePath.PanelHost, aAuth + "/csrf");
        using (var request = await Send(client, TenantRoutePath.PanelHost, aAuth + "/password-reset-request",
            new { email = "owner-mt05a@example.test" }, newCsrf))
            Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);

        var lostLease = await dbB.OwnerSelfServiceResets.SingleAsync(Token);
        lostLease.Status = "Processing";
        lostLease.ProtectedPayload = "synthetic-abandoned-outbox";
        lostLease.ExpiresAt = clock.Now.AddMinutes(20);
        lostLease.LeaseUntil = clock.Now.AddSeconds(-1);
        lostLease.LeaseId = Guid.NewGuid();
        await dbB.SaveChangesAsync(Token);
        dbB.ChangeTracker.Clear();

        var gate = app.Services.GetRequiredService<SwitchableEmailTransport>();
        gate.Block = true;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(Token);
        budget.CancelAfter(TimeSpan.FromSeconds(12));
        var cycle = coordinator.RunPageAsync(budget.Token);
        try
        {
            await gate.Started.Task.WaitAsync(budget.Token);
            await using var platform = settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase, "postgres", input.AdminPassword);
            await platform.OpenAsync(budget.Token);
            await using (var transition = await platform.BeginTransactionAsync(budget.Token))
            {
                await using var maintenance = new Npgsql.NpgsqlCommand("""
                    UPDATE control."Installations" SET "Status"='Maintenance', "Version"=$2 WHERE "Id"=$1
                    """, platform, transition);
                maintenance.Parameters.AddWithValue(a.TenantId);
                maintenance.Parameters.AddWithValue(Guid.NewGuid());
                Assert.Equal(1, await maintenance.ExecuteNonQueryAsync(budget.Token));

                // MT08B closes new runtime sessions in the same transaction as the platform update.
                var runtime = ProvisionedTenantCredential.Runtime(a.TenantId);
                await using var limit = new Npgsql.NpgsqlCommand($"ALTER ROLE {runtime} CONNECTION LIMIT 0", platform, transition);
                await limit.ExecuteNonQueryAsync(budget.Token);
                await transition.CommitAsync(budget.Token);
            }
            Assert.True(await AdmissionHeld(dbA));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await Hook(client, statusBody, profile.SigningKey));
            using var bStillAvailable = await Send(client, TenantRoutePath.BookingHost, consentB, bearer: bSecret);
            Assert.Equal(HttpStatusCode.OK, bStillAvailable.StatusCode);
            if (c is not null && cSession is not null)
            {
                using var cStillAvailable = await Send(client, TenantRoutePath.PanelHost,
                    $"/isletme/{c.Slug}/api/auth/me", csrf: (cSession, ""));
                Assert.Equal(HttpStatusCode.OK, cStillAvailable.StatusCode);
            }
        }
        finally { gate.Release.TrySetResult(); await cycle; }
        Assert.False(await AdmissionHeld(dbA));
        Assert.Equal("Delivered", await dbA.OwnerSelfServiceResets.Select(x => x.Status).SingleAsync(Token));
        Assert.True(transport.TryTake(out _));
        var reconciled = await dbB.OwnerSelfServiceResets.AsNoTracking().SingleAsync(Token);
        Assert.Equal(OwnerSelfServiceResetFlow.UncertainDeliveryStatus, reconciled.Status);
        Assert.Null(reconciled.ProtectedPayload);
        Assert.Null(reconciled.LeaseId);
        Assert.False(transport.TryTake(out _));
        await coordinator.RunPageAsync(Token);
        Assert.False(transport.TryTake(out _));

        // A newer request can arrive while the previous grant is already at the transport.
        var bAuth = $"/isletme/{b.Slug}/api/auth";
        var bCsrf = await Csrf(client, TenantRoutePath.PanelHost, bAuth + "/csrf");
        using (var request = await Send(client, TenantRoutePath.PanelHost, bAuth + "/password-reset-request",
            new { email = "owner-mt05a@example.test" }, bCsrf))
            Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
        var older = await dbB.OwnerSelfServiceResets.AsNoTracking().SingleAsync(Token);
        Assert.Equal("Pending", older.Status);
        gate.Arm();
        using var replacementBudget = CancellationTokenSource.CreateLinkedTokenSource(Token);
        replacementBudget.CancelAfter(TimeSpan.FromSeconds(12));
        var olderDelivery = coordinator.RunPageAsync(replacementBudget.Token);
        Guid replacementGrant;
        try
        {
            await gate.Started.Task.WaitAsync(replacementBudget.Token);
            clock.Now = clock.Now.AddMinutes(1).AddSeconds(1);
            bCsrf = await Csrf(client, TenantRoutePath.PanelHost, bAuth + "/csrf");
            using var request = await Send(client, TenantRoutePath.PanelHost, bAuth + "/password-reset-request",
                new { email = "owner-mt05a@example.test" }, bCsrf);
            Assert.Equal(HttpStatusCode.Accepted, request.StatusCode);
            replacementGrant = await dbB.OwnerSelfServiceResets.Select(x => x.GrantId).SingleAsync(Token);
            Assert.NotEqual(older.GrantId, replacementGrant);
        }
        finally { gate.Release.TrySetResult(); await olderDelivery; }
        var pendingReplacement = await dbB.OwnerSelfServiceResets.AsNoTracking().SingleAsync(Token);
        Assert.Equal(replacementGrant, pendingReplacement.GrantId);
        Assert.Equal("Pending", pendingReplacement.Status);
        Assert.Equal(0, pendingReplacement.Attempts);
        Assert.NotNull(pendingReplacement.ProtectedPayload);
        Assert.True(transport.TryTake(out var oldDelivery));
        await coordinator.RunPageAsync(Token);
        Assert.Equal("Delivered", await dbB.OwnerSelfServiceResets.Select(x => x.Status).SingleAsync(Token));
        Assert.True(transport.TryTake(out var replacementDelivery));
        Assert.NotEqual(oldDelivery.MessageId, replacementDelivery.MessageId);
        Assert.False(transport.TryTake(out _));
    }

    internal static Task<bool> AdmissionHeld(AppDbContext db) => db.Database.SqlQueryRaw<bool>("""
        SELECT EXISTS (SELECT 1 FROM pg_locks WHERE locktype='advisory' AND classid=70808 AND objid=1
            AND database = (SELECT oid FROM pg_database WHERE datname=current_database())) AS "Value"
        """).SingleAsync(Token);

    private static async Task<string> AssertResetAsync(HttpClient client, Uri link, SyntheticWhatsAppAccount a,
        SyntheticWhatsAppAccount b)
    {
        var resetToken = Uri.UnescapeDataString(link.Fragment.Split('=', 2)[1]);
        var password = "Synthetic!9" + Key();
        foreach (var account in new[] { b, a })
        {
            var auth = $"/isletme/{account.Slug}/api/auth";
            var csrf = await Csrf(client, TenantRoutePath.PanelHost, auth + "/csrf");
            using var result = await Send(client, TenantRoutePath.PanelHost, auth + "/reset-password",
                new { token = resetToken, newPassword = password, confirmPassword = password }, csrf);
            Assert.Equal(account == a ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, result.StatusCode);
        }
        return password;
    }

    private static async Task<string> OwnerSessionAsync(IServiceProvider services, HttpClient client,
        SyntheticWhatsAppAccount account, string password)
    {
        await using var scope = services.CreateAsyncScope();
        string? recovery = null;
        Assert.True(await services.GetRequiredService<TenantResolver>().ExecuteAsync(scope.ServiceProvider,
            TenantSurface.Panel, account.Slug, true, account.TenantId, async work =>
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.SingleAsync(work);
                recovery = Assert.Single(await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 1) ?? []);
            }, Token));
        Assert.NotNull(recovery);
        var endpoint = $"/isletme/{account.Slug}/api/auth";
        var csrf = await Csrf(client, TenantRoutePath.PanelHost, endpoint + "/csrf");
        using var login = await Send(client, TenantRoutePath.PanelHost, endpoint + "/login",
            new { email = "owner-mt05a@example.test", password }, csrf);
        Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
        var pending = CookiePairs(login).Where(x => !x.EndsWith('=')).ToArray();
        var selector = Assert.Single(pending, x => x.StartsWith(TenantIdentitySession.SelectorCookie + "=", StringComparison.Ordinal));
        var family = Assert.Single(csrf.Cookie.Split("; "), cookie => cookie.StartsWith("FirmaRandevu.MT06C.Family.", StringComparison.Ordinal));
        var challenge = string.Join("; ", pending.Append(family));
        using var afterLogin = await Send(client, TenantRoutePath.PanelHost, endpoint + "/csrf", csrf: (challenge, ""));
        Assert.Equal(HttpStatusCode.OK, afterLogin.StatusCode);
        var proof = (await afterLogin.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString()!;
        using var mfa = await Send(client, TenantRoutePath.PanelHost, endpoint + "/mfa/recovery-login",
            new { code = recovery }, (string.Join("; ", CookiePairs(afterLogin).Append(challenge)), proof));
        Assert.Equal(HttpStatusCode.NoContent, mfa.StatusCode);
        return string.Join("; ", CookiePairs(mfa).Where(x => !x.EndsWith('=')).Append(selector).Append(family));
    }

    private static IEnumerable<string> CookiePairs(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]);

    private static async Task<Uri> RecoveryLinkAsync(AppDbContext db, HttpClient client, SyntheticWhatsAppAccount account,
        string session, SyntheticIdentityEmailTransport transport, DateTimeOffset now)
    {
        var record = await db.OwnerRecoveryEmails.SingleAsync(Token);
        record.VerifiedAt = null;
        record.RequestedAt = now.AddMinutes(-2);
        record.ExpiresAt = now.AddMinutes(28);
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();

        var endpoint = $"/isletme/{account.Slug}/api/auth";
        using var response = await Send(client, TenantRoutePath.PanelHost, endpoint + "/csrf", csrf: (session, ""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString()!;
        var csrf = string.Join("; ", CookiePairs(response).Append(session));
        using var request = await Send(client, TenantRoutePath.PanelHost, endpoint + "/recovery-email/request", new { }, (csrf, token));
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        Assert.True(transport.TryTake(out var message));
        var link = new Uri(Assert.Single(message.Body.Split('\n'), line => line.StartsWith("http://", StringComparison.Ordinal)).Trim());
        Assert.Equal($"/isletme/{account.Slug}/eposta-dogrula", link.AbsolutePath);
        return link;
    }

    private static async Task BrowserAsync(string root, object browserFixture)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(75));
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.Combine(root, "tests", "Web.E2E", "whatsapp-reminders.cjs"));
        start.ArgumentList.Add("tenant-view");
        using var browser = Process.Start(start) ?? throw new InvalidOperationException("Chrome runner unavailable.");
        var errors = browser.StandardError.ReadToEndAsync(deadline.Token);
        var output = browser.StandardOutput.ReadToEndAsync(deadline.Token);
        await browser.StandardInput.WriteAsync(JsonSerializer.Serialize(browserFixture, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        browser.StandardInput.Close();
        try
        {
            await browser.WaitForExitAsync(deadline.Token);
            var stage = await output;
            Assert.True(browser.ExitCode == 0, stage + await errors);
        }
        finally { if (!browser.HasExited) browser.Kill(entireProcessTree: true); }
    }

    internal static SyntheticWhatsAppAccount Account(Target target, string waba, string phone, DateTimeOffset now) =>
        new(target.Tenant, target.Slug, waba, phone, Guid.NewGuid(), Key(),
            new(target.Tenant.ToString("D"), waba, phone, "synthetic-payment", now.AddMinutes(-1), now.AddDays(5),
                0.1m, "TRY", "https://developers.facebook.com/", "TR", "UTILITY"));

    internal static async Task<string> Seed(AppDbContext db, Target target, SyntheticWhatsAppAccount account, string keys,
        DateTimeOffset now, Guid expired, Guid future, Guid confirmed, Guid ownerId)
    {
        var marker = await db.Database.SqlQueryRaw<string>("""
            SELECT current_database() || '/' || current_setting('app.tenant_id', true) || '/' ||
                current_setting('app.mt07_operation_id', true) AS "Value"
            """).SingleAsync(Token);
        Assert.Equal($"{ProvisionedTenantCredential.Database(target.Tenant)}/{target.Tenant:D}/{target.Operation:D}", marker);
        Assert.Equal(TenantDatabaseVerification.TenantMigrations, await db.Database.GetAppliedMigrationsAsync(Token));
        await using (var updateOwner = await db.Database.BeginTransactionAsync(Token))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
            CREATE TEMP TABLE mt05c_roles ON COMMIT DROP AS SELECT * FROM "AspNetUserRoles";
            DELETE FROM "AspNetUserRoles";
            UPDATE "AspNetUsers" SET "Id"={ownerId}, "TwoFactorEnabled"=true;
            INSERT INTO "AspNetUserRoles" ("UserId","RoleId") SELECT {ownerId},"RoleId" FROM mt05c_roles;
            """, Token);
            await updateOwner.CommitAsync(Token);
        }
        var owner = await db.Users.SingleAsync(Token);
        db.OwnerRecoveryEmails.Add(new OwnerRecoveryEmail
        {
            OwnerId = owner.Id,
            EmailHash = OwnerRecoveryEmailEndpoints.Hash(owner.NormalizedEmail!),
            StampHash = OwnerRecoveryEmailEndpoints.Hash(owner.SecurityStamp!),
            RequestedAt = now.AddMinutes(-2),
            ExpiresAt = now.AddMinutes(28),
            VerifiedAt = now.AddMinutes(-1)
        });
        var staff = new StaffMember { Id = Guid.NewGuid(), Name = "Sentetik çalışan", Version = Guid.NewGuid() };
        var service = new ServiceDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Sentetik hizmet",
            DurationMinutes = 30,
            Currency = "TRY",
            Version = Guid.NewGuid(),
            Price = 100
        };
        db.StaffMembers.Add(staff);
        db.ServiceDefinitions.Add(service);
        var secret = Secret();
        foreach (var (id, hours, deadline) in new[] { (expired, 2, (DateTimeOffset?)now.AddSeconds(-1)),
            (future, 50, (DateTimeOffset?)now.AddDays(2)), (confirmed, 24, (DateTimeOffset?)null) })
        {
            var start = now.UtcDateTime.AddHours(hours).AddMinutes(id == confirmed ? 10 : 0);
            db.Appointments.Add(new Appointment
            {
                Id = id,
                Source = "Public",
                BookingPolicyVersion = Guid.NewGuid(),
                CustomerCancellationLeadMinutes = 120,
                RequiresBusinessApproval = deadline is not null,
                RequestKey = Guid.NewGuid(),
                RequestHash = WhatsAppReminders.Hash(Key()),
                CustomerName = "Sentetik müşteri",
                CustomerPhone = "+905000000001",
                CreatedAt = now.AddHours(-1).UtcDateTime,
                Version = Guid.NewGuid()
            });
            db.AppointmentTimeBlocks.Add(new AppointmentTimeBlock
            {
                AppointmentId = id,
                StaffMemberId = staff.Id,
                ServiceDefinitionId = service.Id,
                StaffName = staff.Name,
                ServiceName = service.Name,
                Price = 100,
                Currency = "TRY",
                StartsAt = start,
                EndsAt = start.AddMinutes(30),
                OccupiedStartsAt = start,
                OccupiedEndsAt = start.AddMinutes(30),
                DurationMinutes = 30,
                Status = deadline is null ? "Confirmed" : "Pending",
                PendingExpiresAt = deadline?.UtcDateTime
            });
        }
        db.PublicAppointmentAccesses.Add(new PublicAppointmentAccess
        {
            AppointmentId = confirmed,
            TokenHash = WhatsAppReminders.Hash($"firma-randevu:booking:v1:{target.Tenant:D}:{confirmed:D}:access:{secret}"),
            Version = Guid.NewGuid(),
            FirstIssuedAt = now,
            ExpiresAt = now.AddDays(3)
        });
        var wa = await db.WhatsAppSettings.SingleAsync(Token);
        var ring = TenantIdentityKeys.CreateTenantRing(keys, target.Tenant);
        wa.WabaId = account.WabaId; wa.PhoneId = account.PhoneId; wa.Generation = account.Generation;
        wa.ProtectedToken = ring.CreateProtector("WhatsApp.Connection.v1", target.Tenant.ToString("D")).Protect(account.Token);
        wa.Status = "Connected"; wa.Enabled = true; wa.Coexistence = true; wa.TemplateApproved = true;
        wa.BusinessPhone = "+905000000042"; wa.MaskedPhone = "••42"; wa.Schedule = "Both";
        wa.CostAcceptedAt = now; wa.AcceptedRateVersion = WhatsAppReminders.RateVersion(account.Review);
        wa.DailyLimit = 4; wa.MonthlyLimit = 10; wa.MonthlyCostLimit = 10;
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();
        return secret;
    }

    private static async Task<(string Cookie, string Token)> Csrf(HttpClient client, string host, string path)
    {
        using var response = await Send(client, host, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (string.Join("; ", CookiePairs(response)),
            (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString()!);
    }

    private static async Task<string> Challenge(HttpClient client, string path, string bearer, (string, string) csrf)
    {
        using var response = await Send(client, TenantRoutePath.BookingHost, path + "/start", new { }, csrf, bearer);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("url").ValueKind);
        return data.GetProperty("message").GetString()!;
    }

    internal static Task<HttpResponseMessage> Send(HttpClient client, string host, string path, object? value = null,
        (string Cookie, string Token)? csrf = null, string? bearer = null) =>
        SendCore(client, host, path, value is null ? null : JsonContent.Create(value), csrf, bearer);

    private static async Task<HttpResponseMessage> SendCore(HttpClient client, string host, string path, HttpContent? content,
        (string Cookie, string Token)? csrf = null, string? bearer = null, string? signature = null)
    {
        using var request = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, path) { Content = content };
        request.Headers.Host = $"{host}:{client.BaseAddress!.Port}";
        if (content is not null) request.Headers.Add("Origin", $"http://{request.Headers.Host}");
        if (csrf is { } proof)
        {
            request.Headers.Add("Cookie", proof.Cookie);
            request.Headers.Add("X-CSRF-TOKEN", proof.Token);
        }
        if (bearer is not null) request.Headers.Authorization = new("Bearer", bearer);
        if (signature is not null) request.Headers.Add("X-Hub-Signature-256", signature);
        return await client.SendAsync(request, Token);
    }

    private static async Task<HttpStatusCode> Hook(HttpClient client, object body, string key)
    {
        var json = JsonSerializer.Serialize(body);
        var signature = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(json)));
        using var response = await SendCore(client, TenantRoutePath.BookingHost, Webhook,
            new StringContent(json, Encoding.UTF8, "application/json"), signature: signature);
        return response.StatusCode;
    }

    private static object ConsentEntry(SyntheticWhatsAppAccount account, string message, DateTimeOffset time) => new
    {
        id = account.WabaId,
        changes = new[] { new { field = "messages", value = new
        {
            metadata = new { phone_number_id = account.PhoneId }, contacts = new[] { new { wa_id = "905000000001" } },
            messages = new[] { new { from = "905000000001", id = $"synthetic-{account.WabaId}", type = "text",
                timestamp = time.ToUnixTimeSeconds().ToString(), text = new { body = message } } }
        } } }
    };
    private static object StatusEntry(SyntheticWhatsAppAccount account, string provider, DateTimeOffset time, string state) => new
    {
        id = account.WabaId,
        changes = new[] { new { field = "messages", value = new
        {
            metadata = new { phone_number_id = account.PhoneId },
            statuses = new[] { new { id = provider, status = state, timestamp = time.ToUnixTimeSeconds().ToString() } }
        } } }
    };
    internal sealed record Target(Guid Tenant, string Slug, Guid Operation);
    internal sealed record Fixture(string Run, int PgPort, string AdminPassword, Target[] Tenants, bool Browser, string Container, string ImageId);
    private sealed class SwitchableEmailTransport(SyntheticIdentityEmailTransport sink) : IIdentityEmailTransport
    {
        internal bool Block { get; set; }
        internal TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Arm()
        {
            Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Block = true;
        }

        public async Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default)
        {
            if (Block)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            await sink.SendAsync(message, cancellationToken, deadline);
        }
    }

    internal sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
