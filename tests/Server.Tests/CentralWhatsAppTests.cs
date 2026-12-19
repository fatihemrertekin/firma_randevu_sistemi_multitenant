using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Server.Infrastructure;
using Server.Tests.Support;
using SubscriptionOperator.Control;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class CentralWhatsAppTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly CentralWhatsAppSender Sender = new("111000", "222000", "synthetic-signing-key-for-fir59",
        "synthetic-verification-key-for-fir59");
    private const string Phone = "905000000001";

    [Theory]
    [InlineData(nameof(CentralWhatsAppPurpose.Pending), "firma_randevu_beklemede")]
    [InlineData(nameof(CentralWhatsAppPurpose.Confirmation), "firma_randevu_onay")]
    [InlineData(nameof(CentralWhatsAppPurpose.Cancellation), "firma_randevu_iptal")]
    [InlineData(nameof(CentralWhatsAppPurpose.Rescheduled), "firma_randevu_degisiklik")]
    [InlineData(nameof(CentralWhatsAppPurpose.Reminder24h), "firma_randevu_hatirlatma")]
    [InlineData(nameof(CentralWhatsAppPurpose.Reminder2h), "firma_randevu_hatirlatma")]
    public async Task CentralUtilitySendsOnlyVerifiedBodyComponents(string purposeName, string template)
    {
        var purpose = Enum.Parse<CentralWhatsAppPurpose>(purposeName);
        using var handler = new GraphHandler();
        using var http = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(http, new WhatsAppOptions(new ConfigurationBuilder().Build()));
        var receipt = Guid.NewGuid();
        var appointment = new WhatsAppMessage("+" + Phone, "Sentetik müşteri", "Sentetik firma", "18.12.2026", "14:35",
            "must-never-appear", Guid.NewGuid(), "Sentetik hizmet");
        var request = new CentralWhatsAppMessage(purpose, appointment.Phone, Appointment: appointment,
            PreviousDate: "17.12.2026", PreviousTime: "11:55");
        Assert.Equal("Accepted", (await api.SendCentralUtilityAsync("v24.0", "synthetic-token", Sender, receipt, request, Token)).Outcome);
        using var payload = JsonDocument.Parse(Assert.Single(handler.Bodies));
        var root = payload.RootElement;
        Assert.Equal(receipt.ToString("N"), root.GetProperty("biz_opaque_callback_data").GetString());
        Assert.Equal(Phone, root.GetProperty("to").GetString());
        var value = root.GetProperty("template");
        Assert.Equal(template, value.GetProperty("name").GetString());
        Assert.Equal("tr", value.GetProperty("language").GetProperty("code").GetString());
        var body = Assert.Single(value.GetProperty("components").EnumerateArray());
        Assert.Equal("body", body.GetProperty("type").GetString());
        var expected = purpose == CentralWhatsAppPurpose.Rescheduled
            ? new[] { "Sentetik müşteri", "Sentetik firma", "Sentetik hizmet", "17.12.2026", "11:55", "18.12.2026", "14:35" }
            : ["Sentetik müşteri", "Sentetik firma", "Sentetik hizmet", "18.12.2026", "14:35"];
        var parameters = body.GetProperty("parameters").EnumerateArray().ToArray();
        Assert.Equal(expected, parameters.Select(p => p.GetProperty("text").GetString()));
        Assert.All(parameters, p => Assert.Equal("text", p.GetProperty("type").GetString()));
        Assert.DoesNotContain(appointment.LinkSuffix, root.GetRawText());
        Assert.Equal("Failed", (await api.SendCentralUtilityAsync("v24.0", "synthetic-token", Sender, receipt,
            request with { Phone = "+905000000099" }, Token)).Outcome);
        Assert.Single(handler.Bodies);
    }

    private sealed class GraphHandler : HttpMessageHandler
    {
        internal List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://graph.facebook.com/v24.0/{Sender.PhoneId}/messages", request.RequestUri?.AbsoluteUri);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            using var payload = JsonDocument.Parse(Bodies[^1]);
            var receipt = payload.RootElement.GetProperty("biz_opaque_callback_data").GetString();
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { messages = new[] { new { id = "synthetic-" + receipt } } }) };
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("true")]
    public async Task CentralDeliveryDoesNotRequireBookingOtp(string? otpSetting)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration["TenantRouting:Mode"] = "SyntheticManagement";
        builder.Configuration[TenantPublicBookingEndpoints.ConfigurationKey] = "true";
        builder.Configuration[TenantWorkers.ConfigurationKey] = "true";
        builder.Configuration[CentralWhatsAppDispatch.ConfigurationKey] = "true";
        builder.Configuration[PublicBookingOtpEndpoints.ConfigurationKey] = otpSetting;

        Assert.True(TenantRoutingHost.SelectTenantRouting(builder, []));
        TenantRoutingHost.Add(builder, new()
        {
            Platform = new() { LoopbackPort = 12345, ServerAddress = "127.0.0.1" },
            PlatformPassword = "synthetic-unused",
            Endpoints = [],
            Credentials = []
        });
        builder.Services.AddSingleton(Sender);
        builder.Services.AddSingleton<ISyntheticCentralWhatsAppTransport>(new Carrier());
        builder.Services.AddSingleton(TimeProvider.System);
        await using var services = builder.Services.BuildServiceProvider();
        var dispatch = services.GetRequiredService<CentralWhatsAppDispatch>();
        var otpTransport = services.GetService<IBookingOtpTransport>();
        if (otpSetting == "true") Assert.Same(dispatch, otpTransport);
        else Assert.Null(otpTransport);
    }

    [Theory]
    [InlineData("Production", "MultiTenantProduction")]
    [InlineData("Production", "SyntheticManagement")]
    [InlineData("Staging", "SyntheticManagement")]
    [InlineData("Development", "SingleTenant")]
    public void CentralDeliveryRejectsNonLocalModes(string environment, string mode)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration["TenantRouting:Mode"] = mode;
        builder.Configuration[TenantPublicBookingEndpoints.ConfigurationKey] = "true";
        builder.Configuration[TenantWorkers.ConfigurationKey] = "true";
        builder.Configuration[CentralWhatsAppDispatch.ConfigurationKey] = "true";
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CentralDeliveryStillRequiresBookingAndWorkers(bool booking, bool workers)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration["TenantRouting:Mode"] = "SyntheticManagement";
        builder.Configuration[TenantPublicBookingEndpoints.ConfigurationKey] = booking.ToString();
        builder.Configuration[TenantWorkers.ConfigurationKey] = workers.ToString();
        builder.Configuration[CentralWhatsAppDispatch.ConfigurationKey] = "true";

        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectTenantRouting(builder, []));
    }

    [Fact]
    public async Task TenantAndSharedBudgetAreAtomicAndRetriesNeverReissueOrRefund()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.ConfigureAsync(daily: 3, monthlyBudget: 0.03m, tenantDaily: 2, tenantMonthlyBudget: 0.04m);
        var work = Enumerable.Range(0, 16).Select(i => (Tenant: i % 2 == 0 ? f.A : f.B, Job: Guid.NewGuid())).ToArray();
        var reservations = await Task.WhenAll(work.Select(x => f.Ledger.ReserveAsync(x.Tenant, x.Job, CentralWhatsAppPurpose.Otp, Token)));
        Assert.Equal(3, reservations.Count(x => x.HasValue));
        Assert.All(work.Zip(reservations).Where(x => x.Second.HasValue).GroupBy(x => x.First.Tenant),
            group => Assert.InRange(group.Count(), 1, 2));
        var selected = Array.FindIndex(reservations, x => x.HasValue);
        var (tenant, job) = work[selected];
        var receipt = Assert.IsType<Guid>(reservations[selected]);
        Assert.Equal(receipt, await f.Ledger.ReserveAsync(tenant, job, CentralWhatsAppPurpose.Otp, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, job, CentralWhatsAppPurpose.Cancellation, Token));
        Assert.False(await f.Ledger.StartAsync(tenant == f.A ? f.B : f.A, receipt, Token));
        Assert.Single(await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => f.Ledger.StartAsync(tenant, receipt, Token))), x => x);
        Assert.Equal(receipt, await f.Ledger.ReserveAsync(tenant, job, CentralWhatsAppPurpose.Otp, Token));
        Assert.Equal(false, await f.Ledger.AbandonAsync(tenant, receipt, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Otp, Token));
        Assert.Equal(0.03m, await f.ScalarAsync("""SELECT sum("Cost") FROM control."CentralWhatsAppDispatches";"""));
        await f.ExecuteAsync("""UPDATE control."CentralWhatsAppPolicy" SET "DailyLimit"=100 WHERE "Id"=1;""");
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Otp, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Confirmation, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Pending, Token));
        await f.ExecuteAsync("""UPDATE control."CentralWhatsAppPolicy" SET "MonthlyBudget"=100 WHERE "Id"=1;""");
        await f.ExecuteAsync("""UPDATE control."CentralWhatsAppTenantLimits" SET "DailyLimit"=100,"MonthlyBudget"=0.01;""");
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Otp, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Cancellation, Token));
        Assert.Null(await f.Ledger.ReserveAsync(tenant, Guid.NewGuid(), CentralWhatsAppPurpose.Rescheduled, Token));
        await f.InstallAsync();
        Assert.Equal(0.03m, await f.ScalarAsync("""SELECT sum("Cost") FROM control."CentralWhatsAppDispatches";"""));
        await f.ExecuteAsync("COMMENT ON DATABASE firma_randevu_mt_platform IS NULL;");
        var wrongTarget = await Assert.ThrowsAsync<PostgresException>(f.InstallAsync);
        Assert.Equal("P0001", wrongTarget.SqlState);
        Assert.Equal(true, await f.ScalarAsync("""
            SELECT NOT has_table_privilege('operator_control_router','control."CentralWhatsAppDispatches"','SELECT,INSERT,UPDATE,DELETE')
               AND NOT has_table_privilege('operator_control_router','control."CentralWhatsAppPolicy"','SELECT,UPDATE')
               AND NOT has_function_privilege('operator_control_router','control.quarantine_restored_central_whatsapp()','EXECUTE')
               AND NOT has_function_privilege('operator_control_user','control.reserve_central_whatsapp(uuid,uuid,text)','EXECUTE');
            """));
    }

    [Fact]
    public async Task AllMessagePurposesUseOneSenderAndUnknownDeliveryIsNeverRetried()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.ConfigureAsync();
        var carrier = new Carrier();
        var dispatch = new CentralWhatsAppDispatch(f.Ledger, Sender, carrier, TimeProvider.System);
        var purposes = Enum.GetValues<CentralWhatsAppPurpose>();
        foreach (var purpose in purposes)
        {
            var job = Guid.NewGuid();
            var tenant = purpose is CentralWhatsAppPurpose.Otp or CentralWhatsAppPurpose.Reminder24h ? f.A : f.B;
            var message = new CentralWhatsAppMessage(purpose, Phone);
            var result = await dispatch.SendAsync(tenant, job, message, Current, Token);
            Assert.Equal("Accepted", result.Outcome);
            Assert.Equal("Unknown", (await dispatch.SendAsync(tenant, job, message, Current, Token)).Outcome);
        }
        var restarted = new CentralWhatsAppDispatch(f.Ledger, Sender, carrier, TimeProvider.System);
        foreach (var purpose in new[] { CentralWhatsAppPurpose.Otp, CentralWhatsAppPurpose.Confirmation, CentralWhatsAppPurpose.Cancellation,
            CentralWhatsAppPurpose.Pending, CentralWhatsAppPurpose.Rescheduled })
        {
            var unknown = Guid.NewGuid();
            carrier.FailAfterStart = true;
            Assert.Equal("Unknown", (await dispatch.SendAsync(f.A, unknown, new(purpose, Phone), Current, Token)).Outcome);
            carrier.FailAfterStart = false;
            Assert.Equal("Unknown", (await restarted.SendAsync(f.A, unknown, new(purpose, Phone), Current, Token)).Outcome);
        }
        var pending = Guid.NewGuid();
        var reserved = Assert.IsType<Guid>(await f.Ledger.ReserveAsync(f.A, pending, CentralWhatsAppPurpose.Reminder2h, Token));
        Assert.Equal("Cancelled", (await dispatch.SendAsync(f.A, pending, new(CentralWhatsAppPurpose.Reminder2h, Phone),
            _ => Task.FromResult(false), Token)).Outcome);
        Assert.False(await f.Ledger.StartAsync(f.A, reserved, Token));
        Assert.Equal(purposes.Length + 5, carrier.Calls.Count);
        Assert.All(carrier.Calls, x => Assert.Equal((Sender.WabaId, Sender.PhoneId), (x.Sender.WabaId, x.Sender.PhoneId)));
        Assert.Equal(purposes.LongLength + 6, await f.ScalarAsync("""SELECT count(*) FROM control."CentralWhatsAppDispatches";"""));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task ExistingTenantWorkerDispatchesDayAndTwoHourOutboxJobsThroughOneCarrier(bool statusEvents, bool superseded, bool remainingEvents)
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.ConfigureAsync();
        using var handler = new GraphHandler();
        using var http = new HttpClient(handler);
        var carrier = new Carrier(new MetaWhatsAppCloudApi(http, new WhatsAppOptions(new ConfigurationBuilder().Build())));
        var dispatch = new CentralWhatsAppDispatch(f.Ledger, Sender, carrier, TimeProvider.System);
        var proofA = WhatsAppConsentEndpoints.UtilityProof(f.A, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)), Sender);
        var proofB = WhatsAppConsentEndpoints.UtilityProof(f.B, WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)), Sender);
        await WorkerAsync(f.A, f.ADb, 1440, proofA, proofB);
        await WorkerAsync(f.B, f.BDb, 120, proofB, proofA);
        if (remainingEvents) Assert.Equal(superseded
            ? [CentralWhatsAppPurpose.Rescheduled, CentralWhatsAppPurpose.Cancellation]
            : [CentralWhatsAppPurpose.Rescheduled, CentralWhatsAppPurpose.Pending, CentralWhatsAppPurpose.Cancellation], carrier.Calls.Select(x => x.Purpose));
        else if (superseded) Assert.Equal([CentralWhatsAppPurpose.Cancellation], carrier.Calls.Select(x => x.Purpose));
        else if (statusEvents)
            Assert.Equal([CentralWhatsAppPurpose.Confirmation, CentralWhatsAppPurpose.Cancellation,
                CentralWhatsAppPurpose.Confirmation, CentralWhatsAppPurpose.Cancellation], carrier.Calls.Select(x => x.Purpose));
        else Assert.Equal([CentralWhatsAppPurpose.Reminder24h, CentralWhatsAppPurpose.Reminder2h], carrier.Calls.Select(x => x.Purpose));
        Assert.All(carrier.Calls, x => Assert.Equal(Sender.PhoneId, x.Sender.PhoneId));
        Assert.Equal(remainingEvents ? superseded ? 2 : 3 : superseded ? 1 : statusEvents ? 4 : 2, handler.Bodies.Count);
        if (remainingEvents)
        {
            Assert.Contains("firma_randevu_degisiklik", handler.Bodies[0]);
            if (!superseded) Assert.Contains("firma_randevu_beklemede", handler.Bodies[1]);
            Assert.Contains("firma_randevu_iptal", handler.Bodies[^1]);
        }
        else if (superseded) Assert.Contains("firma_randevu_iptal", handler.Bodies[0]);
        else if (statusEvents)
        {
            Assert.Contains("firma_randevu_onay", handler.Bodies[0]);
            Assert.Contains("firma_randevu_iptal", handler.Bodies[1]);
            Assert.Contains("firma_randevu_onay", handler.Bodies[2]);
            Assert.Contains("firma_randevu_iptal", handler.Bodies[3]);
        }
        else Assert.All(handler.Bodies, body => Assert.Contains("firma_randevu_hatirlatma", body));
        var businesses = handler.Bodies.Select(body =>
        {
            using var payload = JsonDocument.Parse(body);
            Assert.Equal(Phone, payload.RootElement.GetProperty("to").GetString());
            return payload.RootElement.GetProperty("template").GetProperty("components")[0]
                .GetProperty("parameters")[1].GetProperty("text").GetString();
        }).ToArray();
        Assert.Equal(remainingEvents ? superseded ? ["Sentetik işletme fir59-a", "Sentetik işletme fir59-b"] :
            ["Sentetik işletme fir59-a", "Sentetik işletme fir59-b", "Sentetik işletme fir59-b"] : superseded ? ["Sentetik işletme fir59-a"] : statusEvents
            ? ["Sentetik işletme fir59-a", "Sentetik işletme fir59-a", "Sentetik işletme fir59-b", "Sentetik işletme fir59-b"]
            : ["Sentetik işletme fir59-a", "Sentetik işletme fir59-b"], businesses);

        async Task WorkerAsync(Guid tenant, string name, int lead, string proof, string otherProof)
        {
            var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var clock = new BookingTestFixture.Clock { Now = now };
            var generation = Guid.NewGuid();
            var slug = lead == 1440 ? "fir59-a" : "fir59-b";
            var account = new SyntheticWhatsAppAccount(tenant, slug, "66", "77", generation, Key(),
                new(tenant.ToString("D"), "66", "77", "synthetic-payment", now.AddHours(-2), now.AddDays(1),
                    0.02m, "USD", "https://developers.facebook.com/", "TR", "UTILITY"));
            var accounts = new SyntheticWhatsAppAccounts(new(Key(), Key(), [account]));
            await using var request = new TenantRequest();
            await f.BindTenantAsync(request, tenant, name, slug);
            var app = WebApplication.CreateBuilder();
            using var services = new ServiceCollection().BuildServiceProvider();
            var options = new WhatsAppOptions(app.Configuration, request, accounts);
            var worker = new WhatsAppReminders(options, new EphemeralDataProtectionProvider(), new SyntheticWhatsAppApi(request, accounts),
                services.GetRequiredService<IServiceScopeFactory>(), clock)
            { CentralDispatch = dispatch };
            await using var db = request.CreateDbContext();
            var staff = new StaffMember { Id = Guid.NewGuid(), Name = "Sentetik çalışan", Version = Guid.NewGuid() };
            var service = new ServiceDefinition
            {
                Id = Guid.NewGuid(),
                Name = "Sentetik hizmet",
                DurationMinutes = 30,
                Price = 100,
                Currency = "TRY",
                Version = Guid.NewGuid()
            };
            var appointment = new Appointment
            {
                Id = Guid.NewGuid(),
                Source = "Public",
                BookingPolicyVersion = Guid.NewGuid(),
                CustomerCancellationLeadMinutes = 120,
                RequiresBusinessApproval = false,
                RequestKey = Guid.NewGuid(),
                RequestHash = WhatsAppReminders.Hash(Key()),
                CustomerName = "Sentetik müşteri",
                CustomerPhone = "+905000000001",
                CreatedAt = now.UtcDateTime,
                Version = Guid.NewGuid()
            };
            var starts = now.AddMinutes(lead + (statusEvents ? 60 : 0));
            var manual = statusEvents && lead == 120;
            appointment.RequiresBusinessApproval = manual;
            if (remainingEvents && manual) starts = now.AddMinutes(30);
            var actor = new AppUser { Id = Guid.NewGuid(), UserName = "synthetic-staff@example.test" };
            var reassigned = new StaffMember { Id = Guid.NewGuid(), Name = "Sentetik ikinci çalışan", Version = Guid.NewGuid() };
            await using (var admin = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(name)).Options))
            {
                (await admin.BusinessProfiles.SingleAsync(Token)).Name = "Sentetik işletme " + slug;
                admin.StaffMembers.Add(staff);
                admin.ServiceDefinitions.Add(service);
                if (remainingEvents && !manual)
                {
                    admin.Users.Add(actor);
                    admin.StaffMembers.Add(reassigned);
                }
                await admin.SaveChangesAsync(Token);
            }
            db.Appointments.Add(appointment);
            db.AppointmentTimeBlocks.Add(new()
            {
                AppointmentId = appointment.Id,
                StaffMemberId = staff.Id,
                ServiceDefinitionId = service.Id,
                StaffName = staff.Name,
                ServiceName = service.Name,
                Price = 100,
                Currency = "TRY",
                DurationMinutes = 30,
                StartsAt = starts.UtcDateTime,
                EndsAt = starts.UtcDateTime.AddMinutes(30),
                OccupiedStartsAt = starts.UtcDateTime,
                OccupiedEndsAt = starts.UtcDateTime.AddMinutes(30),
                Status = manual ? "Pending" : "Confirmed",
                PendingExpiresAt = manual ? now.UtcDateTime.AddMinutes(30) : null
            });
            // Hatırlatma regresyonunda oluşturma olayı önceki sürüme aittir.
            db.AppointmentAudits.Add(new()
            {
                Id = Guid.NewGuid(),
                AppointmentId = appointment.Id,
                AppointmentVersion = statusEvents ? appointment.Version : Guid.NewGuid(),
                Kind = "PublicCreated",
                OccurredAt = now.UtcDateTime
            });
            db.WhatsAppConsentChallenges.Add(new()
            {
                AppointmentId = appointment.Id,
                Generation = generation,
                PhoneHash = WhatsAppReminders.Hash(appointment.CustomerPhone),
                TokenHash = WhatsAppReminders.Hash(proof),
                ProtectedToken = worker.ProtectChallenge(appointment.Id, generation, proof),
                CreatedAt = now.AddMinutes(-1),
                ExpiresAt = now.AddMinutes(14)
            });
            var settings = await db.WhatsAppSettings.SingleAsync(Token);
            settings.Enabled = true;
            settings.Status = "Connected";
            settings.Generation = generation;
            settings.Version = Guid.NewGuid();
            settings.WabaId = account.WabaId;
            settings.PhoneId = account.PhoneId;
            settings.Coexistence = true;
            settings.TemplateApproved = true;
            settings.MonthlyCostLimit = 10m;
            settings.ProtectedToken = worker.Protect(account.Token);
            settings.CostAcceptedAt = now.AddHours(-1);
            settings.AcceptedRateVersion = WhatsAppReminders.RateVersion(account.Review);
            await db.SaveChangesAsync(Token);
            if (remainingEvents && !manual) await MoveAsync(timeChanged: true);
            await SyncAsync();
            Assert.False(await db.WhatsAppJobs.AnyAsync(Token));
            await worker.ProcessOneAsync(db, request, Token);
            Assert.DoesNotContain(carrier.Calls, call => call.Purpose == (lead == 1440
                ? CentralWhatsAppPurpose.Reminder24h : CentralWhatsAppPurpose.Reminder2h));

            Assert.Equal(401, await ConsentWebhook(proof, Phone, signatureValid: false));
            Assert.Equal(409, await ConsentWebhook(proof, Phone, phoneId: "999000"));
            Assert.Equal(200, await ConsentWebhook(otherProof, Phone));
            Assert.Equal(200, await ConsentWebhook(tenant.ToString("N") + otherProof[32..], Phone));
            Assert.Equal(200, await ConsentWebhook(proof, "905000000099"));
            Assert.False(await db.WhatsAppConsents.AnyAsync(Token));
            Assert.Equal(200, await ConsentWebhook(proof, Phone));
            Assert.Equal(200, await ConsentWebhook(proof, Phone));
            var consent = await db.WhatsAppConsents.SingleAsync(Token);
            Assert.Equal(WhatsAppConsentEndpoints.UtilityTextVersion, consent.TextVersion);
            Assert.True(WhatsAppConsentEndpoints.Allows(consent, CentralWhatsAppPurpose.Confirmation));
            var reminderOnly = new WhatsAppConsent
            {
                TextVersion = WhatsAppConsentEndpoints.TextVersion,
                Source = consent.Source,
                VerifiedAt = consent.VerifiedAt
            };
            Assert.True(WhatsAppConsentEndpoints.Allows(reminderOnly, CentralWhatsAppPurpose.Reminder24h));
            Assert.All(new[] { CentralWhatsAppPurpose.Confirmation, CentralWhatsAppPurpose.Cancellation,
                CentralWhatsAppPurpose.Pending, CentralWhatsAppPurpose.Rescheduled }, purpose =>
                Assert.False(WhatsAppConsentEndpoints.Allows(reminderOnly, purpose)));
            if (remainingEvents)
            {
                if (manual)
                {
                    Assert.Single(await db.WhatsAppJobs.Where(x => x.Kind == "Pending").ToArrayAsync(Token));
                    if (!superseded) await worker.ProcessOneAsync(db, request, Token);
                    clock.Now = starts.AddSeconds(1);
                    if (superseded) await worker.ProcessOneAsync(db, request, Token);
                    var expiry = new AppointmentPendingWorker(services.GetRequiredService<IServiceScopeFactory>(), clock,
                        app.Configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<AppointmentPendingWorker>.Instance);
                    Assert.Equal(1, await expiry.ProcessBatchAsync(db, request, Token, worker));
                    Assert.Equal(0, await expiry.ProcessBatchAsync(db, request, Token, worker));
                    Assert.Equal("Cancelled", (await db.AppointmentTimeBlocks.SingleAsync(Token)).Status);
                    Assert.Equal("Expired", (await db.AppointmentAudits.OrderByDescending(x => x.OccurredAt).FirstAsync(Token)).Kind);
                    await worker.ProcessOneAsync(db, request, Token);
                    var expiryJob = await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Cancellation", Token);
                    Assert.Equal("Accepted", expiryJob.Status);
                    Assert.Equal(starts, expiryJob.DueAt);
                    var pendingJob = await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Pending", Token);
                    Assert.Equal(superseded ? "Expired" : "Accepted", pendingJob.Status);
                    Assert.Equal(superseded ? 1 : 2, await db.WhatsAppAttempts.CountAsync(Token));
                    if (!superseded)
                    {
                        // Aynı numara ikinci randevu için izin değildir. Gecikmiş sona erme de yeni gönderim üretmez.
                        var unconsented = await SeedExpiredAsync(withConsent: false);
                        var stale = await SeedExpiredAsync(withConsent: true);
                        Assert.Equal(2, await expiry.ProcessBatchAsync(db, request, Token, worker));
                        Assert.All(await db.AppointmentTimeBlocks.Where(x => x.AppointmentId == unconsented || x.AppointmentId == stale).ToArrayAsync(Token),
                            x => Assert.Equal("Cancelled", x.Status));
                        Assert.False(await db.WhatsAppJobs.AnyAsync(x => x.AppointmentId == unconsented || x.AppointmentId == stale, Token));
                        await worker.ProcessOneAsync(db, request, Token);
                        Assert.Equal(2, await db.WhatsAppAttempts.CountAsync(Token));
                    }
                }
                else
                {
                    Assert.Single(await db.WhatsAppJobs.Where(x => x.Kind == "Rescheduled").ToArrayAsync(Token));
                    var previous = (await db.AppointmentTimeBlocks.AsNoTracking().SingleAsync(Token)).StartsAt;
                    await MoveAsync(timeChanged: true);
                    var latest = (await db.AppointmentTimeBlocks.AsNoTracking().SingleAsync(Token)).StartsAt;
                    await worker.ProcessOneAsync(db, request, Token);
                    Assert.Single(await db.WhatsAppJobs.Where(x => x.Kind == "Rescheduled" && x.Status == "Accepted").ToArrayAsync(Token));
                    Assert.Single(await db.WhatsAppJobs.Where(x => x.Kind == "Rescheduled" && x.Status == "Cancelled").ToArrayAsync(Token));
                    using var payload = JsonDocument.Parse(handler.Bodies[^1]);
                    var fields = payload.RootElement.GetProperty("template").GetProperty("components")[0].GetProperty("parameters");
                    var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
                    var oldLocal = TimeZoneInfo.ConvertTimeFromUtc(previous, zone);
                    var newLocal = TimeZoneInfo.ConvertTimeFromUtc(latest, zone);
                    Assert.Equal(oldLocal.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), fields[3].GetProperty("text").GetString());
                    Assert.Equal(oldLocal.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), fields[4].GetProperty("text").GetString());
                    Assert.Equal(newLocal.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), fields[5].GetProperty("text").GetString());
                    Assert.Equal(newLocal.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), fields[6].GetProperty("text").GetString());
                    await MoveAsync(timeChanged: false);
                    await worker.ProcessOneAsync(db, request, Token);
                    Assert.Equal(2, await db.WhatsAppJobs.CountAsync(x => x.Kind == "Rescheduled", Token));
                    Assert.Equal(1, await db.WhatsAppAttempts.CountAsync(Token));
                }
                await using var migration = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(name)).Options);
                var refused = await Assert.ThrowsAsync<PostgresException>(() => migration.GetService<IMigrator>()
                    .MigrateAsync("20261218223746_TenantWhatsAppStatusJobs", Token));
                Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
                Assert.Equal(49, (await migration.Database.GetAppliedMigrationsAsync(Token)).Count());
                return;
            }
            if (statusEvents)
            {
                if (manual)
                {
                    Assert.Equal("Pending", Assert.Single(await db.WhatsAppJobs.ToArrayAsync(Token)).Kind);
                    await TransitionAsync("Confirmed");
                    Assert.Equal("Cancelled", (await db.WhatsAppJobs.SingleAsync(x => x.Kind == "Pending", Token)).Status);
                }
                else Assert.DoesNotContain(await db.WhatsAppJobs.ToArrayAsync(Token), x => x.Kind == "Pending");
                Assert.Single(await db.WhatsAppJobs.Where(x => x.Kind == "Confirmation").ToArrayAsync(Token));
                if (superseded)
                {
                    if (manual)
                    {
                        await using var tx = await db.Database.BeginTransactionAsync(Token);
                        var current = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={appointment.Id} FOR UPDATE").SingleAsync(Token);
                        await WhatsAppReminders.LockAsync(db, Token);
                        await WhatsAppReminders.RevokeConsentAsync(db, current, now, Token);
                        await db.SaveChangesAsync(Token);
                        await tx.CommitAsync(Token);
                    }
                    else await TransitionAsync("Cancelled");
                    await worker.ProcessOneAsync(db, request, Token);
                    await worker.ProcessOneAsync(db, request, Token);
                    Assert.Equal("Cancelled", (await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Confirmation", Token)).Status);
                    Assert.Equal(manual ? 0 : 1, await db.WhatsAppAttempts.CountAsync(Token));
                    if (!manual) Assert.Equal("Accepted", (await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Cancellation", Token)).Status);
                    return;
                }
                await worker.ProcessOneAsync(db, request, Token);
                Assert.Equal("Accepted", (await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Confirmation", Token)).Status);
                if (manual) clock.Now = starts.AddMinutes(-1);
                await TransitionAsync("Cancelled");
                if (manual) clock.Now = starts.AddSeconds(1);
                await worker.ProcessOneAsync(db, request, Token);
                var cancellation = await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Kind == "Cancellation", Token);
                Assert.Equal("Accepted", cancellation.Status);
                Assert.Null(cancellation.AccessHash);
                Assert.All(await db.WhatsAppJobs.AsNoTracking().Where(x => x.Kind == "Reminder").ToArrayAsync(Token), x => Assert.Equal("Cancelled", x.Status));
                await worker.ProcessOneAsync(db, request, Token);
                Assert.Equal(2, await db.WhatsAppAttempts.CountAsync(Token));
                await using var statusMigrationDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(name)).Options);
                var statusRollback = await Assert.ThrowsAsync<PostgresException>(() => statusMigrationDb.GetService<IMigrator>()
                    .MigrateAsync("20261218194451_TenantWhatsAppUtilityConsent", Token));
                Assert.Equal(PostgresErrorCodes.CheckViolation, statusRollback.SqlState);
                Assert.Equal(manual ? 49 : 48, (await statusMigrationDb.Database.GetAppliedMigrationsAsync(Token)).Count());
                return;
            }
            await worker.ProcessOneAsync(db, request, Token);
            var job = await db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.LeadMinutes == lead, Token);
            Assert.Equal("Accepted", job.Status);
            Assert.StartsWith("synthetic-", job.ProviderId);
            Assert.Null(job.AccessHash);
            await using (var transaction = await db.Database.BeginTransactionAsync(Token))
            {
                await WhatsAppReminders.RevokeConsentAsync(db, appointment, now, Token);
                await db.SaveChangesAsync(Token);
                await transaction.CommitAsync(Token);
            }
            Assert.Equal(200, await ConsentWebhook(proof, Phone));
            Assert.False(WhatsAppConsentEndpoints.Allows(await db.WhatsAppConsents.SingleAsync(Token), CentralWhatsAppPurpose.Confirmation));
            await worker.ProcessOneAsync(db, request, Token);
            await using var migrationDb = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(name)).Options);
            var rollback = await Assert.ThrowsAsync<PostgresException>(() => migrationDb.GetService<IMigrator>()
                .MigrateAsync("20261217134431_TenantPublicBookingOtp", Token));
            Assert.Equal(PostgresErrorCodes.CheckViolation, rollback.SqlState);
            // Durum işi yokken 48 geri alınabilir, v3 izin varken 47 → 46 durur.
            Assert.Equal(47, (await migrationDb.Database.GetAppliedMigrationsAsync(Token)).Count());
            await migrationDb.GetService<IMigrator>().MigrateAsync(null, Token);
            var preserved = await migrationDb.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Id == job.Id, Token);
            Assert.Equal((job.AppointmentVersion, job.LeadMinutes, job.Status, job.Attempts, job.ReservedCost, "Reminder"),
                (preserved.AppointmentVersion, preserved.LeadMinutes, preserved.Status, preserved.Attempts, preserved.ReservedCost, preserved.Kind));

            async Task MoveAsync(bool timeChanged)
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(Token);
                var current = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={appointment.Id} FOR UPDATE").SingleAsync(Token);
                var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, Token);
                var previousStart = block.StartsAt;
                var previousStaff = block.StaffMemberId;
                var previousVersion = current.Version;
                if (timeChanged)
                {
                    var start = DateTimeOffset.FromUnixTimeSeconds(new DateTimeOffset(previousStart).ToUnixTimeSeconds() / 60 * 60).AddHours(1).UtcDateTime;
                    block.StartsAt = block.OccupiedStartsAt = start;
                    block.EndsAt = block.OccupiedEndsAt = start.AddMinutes(block.DurationMinutes);
                }
                else { block.StaffMemberId = reassigned.Id; block.StaffName = reassigned.Name; }
                current.Version = Guid.NewGuid();
                var audit = new AppointmentAudit
                {
                    Id = Guid.NewGuid(),
                    AppointmentId = current.Id,
                    AppointmentVersion = current.Version,
                    ActorId = actor.Id,
                    Kind = "Moved",
                    OccurredAt = clock.Now.UtcDateTime
                };
                db.AppointmentAudits.Add(audit);
                db.AppointmentMoveCommands.Add(new()
                {
                    ActorId = actor.Id,
                    RequestKey = Guid.NewGuid(),
                    AppointmentId = current.Id,
                    ExpectedVersion = previousVersion,
                    StaffMemberId = block.StaffMemberId,
                    StartsAt = block.StartsAt,
                    PreviousStaffMemberId = previousStaff,
                    PreviousStartsAt = previousStart,
                    AuditId = audit.Id
                });
                await worker.SyncAsync(db, current, block, clock.Now, Token, statusEvent: timeChanged, timeChanged: timeChanged);
                await db.SaveChangesAsync(Token); await tx.CommitAsync(Token);
            }

            async Task<Guid> SeedExpiredAsync(bool withConsent)
            {
                var next = new Appointment
                {
                    Id = Guid.NewGuid(),
                    Version = Guid.NewGuid(),
                    Source = "Public",
                    RequestKey = Guid.NewGuid(),
                    RequestHash = WhatsAppReminders.Hash(Key()),
                    CustomerName = "Sentetik müşteri",
                    CustomerPhone = appointment.CustomerPhone,
                    CreatedAt = now.UtcDateTime,
                    BookingPolicyVersion = appointment.BookingPolicyVersion,
                    RequiresBusinessApproval = true,
                    CustomerCancellationLeadMinutes = 120
                };
                var start = starts.AddHours(withConsent ? 2 : 1).UtcDateTime;
                db.Appointments.Add(next);
                db.AppointmentTimeBlocks.Add(new()
                {
                    AppointmentId = next.Id,
                    StaffMemberId = staff.Id,
                    ServiceDefinitionId = service.Id,
                    StaffName = staff.Name,
                    ServiceName = service.Name,
                    StartsAt = start,
                    EndsAt = start.AddMinutes(30),
                    OccupiedStartsAt = start,
                    OccupiedEndsAt = start.AddMinutes(30),
                    DurationMinutes = 30,
                    Price = 100,
                    Currency = "TRY",
                    Status = "Pending",
                    PendingExpiresAt = clock.Now.UtcDateTime.AddMinutes(withConsent ? -16 : -1)
                });
                if (withConsent) db.WhatsAppConsents.Add(new()
                {
                    AppointmentId = next.Id,
                    PhoneHash = WhatsAppReminders.Hash(next.CustomerPhone),
                    TextVersion = WhatsAppConsentEndpoints.UtilityTextVersion,
                    Source = "WhatsAppWebhook",
                    AcceptedAt = now,
                    VerifiedAt = now,
                    ProviderMessageHash = WhatsAppReminders.Hash(Key()),
                    Generation = generation
                });
                await db.SaveChangesAsync(Token);
                return next.Id;
            }

            async Task TransitionAsync(string status)
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(Token);
                var current = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={appointment.Id} FOR UPDATE").SingleAsync(Token);
                var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, Token);
                current.Version = Guid.NewGuid();
                block.Status = status;
                await worker.SyncAsync(db, current, block, clock.Now, Token, statusEvent: true);
                await db.SaveChangesAsync(Token);
                await worker.SyncAsync(db, current, block, clock.Now, Token, statusEvent: true);
                await db.SaveChangesAsync(Token);
                await tx.CommitAsync(Token);
            }

            async Task<int> ConsentWebhook(string challenge, string phone, bool signatureValid = true, string? phoneId = null)
            {
                var value = new
                {
                    metadata = new { phone_number_id = phoneId ?? Sender.PhoneId },
                    contacts = new[] { new { wa_id = phone } },
                    messages = new[] { new { id = "synthetic-consent-message", from = phone, type = "text",
                        timestamp = now.ToUnixTimeSeconds().ToString(), text = new { body = "RANDEVU IZIN " + challenge } } }
                };
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    @object = "whatsapp_business_account",
                    entry = new[] { new { id = Sender.WabaId, changes = new[] { new { field = "messages", value } } } }
                });
                var context = new DefaultHttpContext();
                using var stream = new MemoryStream(bytes);
                context.Request.Body = stream;
                context.Request.Headers["X-Hub-Signature-256"] = "sha256=" + Convert.ToHexString(
                    HMACSHA256.HashData(Encoding.UTF8.GetBytes(signatureValid ? Sender.SigningKey : "wrong-key"), bytes));
                var response = await WhatsAppWebhookEndpoints.ReadCentralStatusesAsync(context, Sender,
                    (_, _, _, _) => throw new InvalidOperationException("Unexpected status"), Token,
                    async (payload, message, target) =>
                    {
                        if (target != tenant) return;
                        await WhatsAppConsentEndpoints.AcceptAsync(Sender.WabaId, Sender.PhoneId, payload, message,
                            db, worker, clock, Token, centralTenant: request);
                    });
                return Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode!.Value;
            }

            async Task SyncAsync()
            {
                await using var transaction = await db.Database.BeginTransactionAsync(Token);
                var block = await db.AppointmentTimeBlocks.SingleAsync(Token);
                await worker.SyncAsync(db, appointment, block, now.AddSeconds(-1), Token);
                await db.SaveChangesAsync(Token);
                await transaction.CommitAsync(Token);
            }
        }
    }

    [Fact]
    public async Task SignedStatusesRejectWrongSenderAndCannotCrossTenantsOrRegressDelivery()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.ConfigureAsync();
        var a = Assert.IsType<Guid>(await f.Ledger.ReserveAsync(f.A, Guid.NewGuid(), CentralWhatsAppPurpose.Reminder24h, Token));
        var b = Assert.IsType<Guid>(await f.Ledger.ReserveAsync(f.B, Guid.NewGuid(), CentralWhatsAppPurpose.Reminder2h, Token));
        Assert.True(await f.Ledger.StartAsync(f.A, a, Token));
        Assert.True(await f.Ledger.StartAsync(f.B, b, Token));
        var applied = new List<CentralWhatsAppLedger.StatusRoute>();
        async Task<int> Post(Guid receipt, string id, string status, string waba = "111000", bool signed = true)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                @object = "whatsapp_business_account",
                entry = new[] { new { id = waba, changes = new[] { new { field = "messages", value = new
                {
                    metadata = new { phone_number_id = Sender.PhoneId },
                    statuses = new[] { new { id, status, timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), biz_opaque_callback_data = receipt } }
                } } } } }
            });
            var context = new DefaultHttpContext();
            using var stream = new MemoryStream(body);
            context.Request.Body = stream;
            var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(signed ? Sender.SigningKey : "wrong-key"), body);
            context.Request.Headers["X-Hub-Signature-256"] = "sha256=" + Convert.ToHexString(signature);
            var result = await WhatsAppWebhookEndpoints.ReadCentralStatusesAsync(context, Sender, async (key, provider, next, when) =>
            {
                var route = await f.Ledger.RecordAsync(key, provider, next, when, Token);
                if (route is not null) applied.Add(route);
            }, Token);
            return Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode!.Value;
        }
        Assert.Equal(401, await Post(a, "synthetic-a", "read", signed: false));
        Assert.Equal(409, await Post(a, "synthetic-a", "read", "999000"));
        Assert.Equal(200, await Post(Guid.NewGuid(), "synthetic-unknown", "read"));
        Assert.Empty(applied);
        Assert.Equal(200, await Post(a, "synthetic-a", "read"));
        Assert.Equal(200, await Post(a, "synthetic-a", "sent"));
        Assert.Equal(200, await Post(b, "synthetic-a", "delivered"));
        Assert.Equal(200, await Post(a, "synthetic-b", "delivered"));
        Assert.Equal(200, await Post(b, "synthetic-b", "delivered"));
        Assert.Equal(3, applied.Count);
        Assert.All(applied.Take(2), x => Assert.Equal((f.A, CentralWhatsAppStatus.Read), (x.TenantId, x.Status)));
        Assert.Equal((f.B, CentralWhatsAppStatus.Delivered), (applied[2].TenantId, applied[2].Status));
    }

    [Fact]
    public async Task TenantOtpUsesCentralTransportAndRestoreKeepsTheLedgerClosed()
    {
        await using var f = new Fixture();
        await f.InitializeAsync();
        await f.ConfigureAsync();
        await using var first = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(f.ADb)).Options);
        await using var second = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(f.Connection(f.BDb)).Options);
        await first.Database.MigrateAsync(Token);
        await second.Database.MigrateAsync(Token);
        Assert.Equal(49, (await first.Database.GetAppliedMigrationsAsync(Token)).Count());
        var key = RandomNumberGenerator.GetBytes(32);
        var a = new PublicBookingOtp(first, new PublicBookingQuotaKeys(key), TimeProvider.System);
        var b = new PublicBookingOtp(second, new PublicBookingQuotaKeys(key), TimeProvider.System);
        var firstScope = new PublicBookingOtp.Scope(f.A, Guid.NewGuid(), Phone, "synthetic-session");
        var secondScope = firstScope with { TenantId = f.B };
        var sharedId = Guid.NewGuid();
        var carrier = new Carrier();
        var dispatch = new CentralWhatsAppDispatch(f.Ledger, Sender, carrier, TimeProvider.System);
        Assert.Equal(PublicBookingOtp.SendResult.Reserved, await a.IssueAsync(firstScope, sharedId, dispatch, Token));
        Assert.False(await b.VerifyAsync(secondScope, sharedId, "000000", Token));
        Assert.Equal(PublicBookingOtp.SendResult.Reserved, await b.IssueAsync(secondScope, sharedId, dispatch, Token));
        Assert.Equal(2, carrier.Calls.Select(x => x.Receipt).Distinct().Count());
        var backupJob = Guid.NewGuid();
        var pending = Assert.IsType<Guid>(await f.Ledger.ReserveAsync(f.A, backupJob, CentralWhatsAppPurpose.Confirmation, Token));
        await f.RestoreAsync();
        var restoredDb = new Database(f.Connection("fir59_restored", "operator_control_router"));
        var restored = new CentralWhatsAppLedger(restoredDb);
        Assert.False(await restored.StartAsync(f.A, pending, Token));
        Assert.Null(await restored.ReserveAsync(f.A, Guid.NewGuid(), CentralWhatsAppPurpose.Otp, Token));
        Assert.Equal(3L, await f.ScalarAsync("""SELECT count(*) FROM control."CentralWhatsAppDispatches";""", "fir59_restored"));
        Assert.Equal(true, await f.ScalarAsync("""
            SELECT NOT "Enabled" AND "ResumeAfter">clock_timestamp() FROM control."CentralWhatsAppPolicy" WHERE "Id"=1;
            """, "fir59_restored"));
        Assert.Equal(4L, await f.ScalarAsync("""SELECT count(*) FROM control."__EFMigrationsHistory";""", "fir59_restored"));
        await f.ExecuteAsync("REVOKE EXECUTE ON FUNCTION control.reserve_central_whatsapp(uuid,uuid,text) FROM operator_control_router;",
            "fir59_restored");
        var closed = new CentralWhatsAppDispatch(restored, Sender, carrier, TimeProvider.System);
        Assert.NotEqual("Accepted", (await closed.SendAsync(f.A, Guid.NewGuid(), new(CentralWhatsAppPurpose.Otp, Phone), Current, Token)).Outcome);
        Assert.Equal(2, carrier.Calls.Count);
    }

    private static string Key() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private static Task<bool> Current(CancellationToken _) => Task.FromResult(true);

    private sealed class Carrier(MetaWhatsAppCloudApi? api = null) : ISyntheticCentralWhatsAppTransport
    {
        internal ConcurrentQueue<(CentralWhatsAppSender Sender, Guid Receipt, CentralWhatsAppPurpose Purpose)> Calls { get; } = new();
        internal bool FailAfterStart { get; set; }

        public Task<WhatsAppSendResult> SendAsync(CentralWhatsAppSender sender, Guid receipt, CentralWhatsAppMessage message,
            CancellationToken token)
        {
            Calls.Enqueue((sender, receipt, message.Purpose));
            if (FailAfterStart) throw new IOException("Synthetic acknowledgement lost.");
            return api?.SendCentralUtilityAsync("v24.0", "synthetic-token", sender, receipt, message, token) ??
                Task.FromResult(new WhatsAppSendResult("Accepted", "synthetic-" + receipt.ToString("N")));
        }
    }

    private sealed class Database(string connection) : ICentralWhatsAppDatabase
    {
        public async Task<T> ExecuteAsync<T>(Func<NpgsqlConnection, CancellationToken, Task<T>> action, CancellationToken token)
        {
            await using var db = new NpgsqlConnection(connection);
            await db.OpenAsync(token);
            return await action(db, token);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private const string Platform = "firma_randevu_mt_platform";
        private readonly Testcontainers.PostgreSql.PostgreSqlContainer db = IdentityTestEnvironment.RecoveryDatabase();
        private readonly string password = Key();
        internal Guid A { get; } = Guid.NewGuid();
        internal Guid B { get; } = Guid.NewGuid();
        internal string ADb => "firma_randevu_mt_tenant_" + A.ToString("N");
        internal string BDb => "firma_randevu_mt_tenant_" + B.ToString("N");
        internal CentralWhatsAppLedger Ledger { get; private set; } = null!;

        internal string Connection(string database, string? role = null)
        {
            var connection = new NpgsqlConnectionStringBuilder(db.GetConnectionString())
            {
                Host = "127.0.0.1",
                Database = database,
                Pooling = false
            };
            Assert.Equal(db.GetMappedPublicPort(5432), connection.Port);
            if (role is not null) { connection.Username = role; connection.Password = password; }
            return connection.ConnectionString;
        }

        internal async Task InitializeAsync()
        {
            await db.StartAsync(Token);
            var actual = await db.ExecAsync(["psql", "-X", "-U", "postgres", "-d", "p02_recovery", "-Atc", "SELECT current_database();"], Token);
            Assert.Equal("p02_recovery", actual.Stdout.Trim());
            await ExecuteAsync($"""
                CREATE ROLE operator_control_owner NOLOGIN;
                CREATE ROLE operator_control_migrator LOGIN PASSWORD '{password}';
                CREATE ROLE operator_control_router LOGIN NOINHERIT PASSWORD '{password}';
                CREATE ROLE operator_control_user NOLOGIN;
                GRANT operator_control_owner TO operator_control_migrator;
                """, "p02_recovery");
            await ExecuteAsync($"CREATE DATABASE {Platform} OWNER operator_control_owner;", "p02_recovery");
            await ExecuteAsync($"CREATE DATABASE {ADb};", "p02_recovery");
            await ExecuteAsync($"CREATE DATABASE {BDb};", "p02_recovery");
            await ExecuteAsync($"REVOKE ALL ON DATABASE postgres,template1,p02_recovery,{Platform},{ADb},{BDb} FROM PUBLIC;", "p02_recovery");
            await ExecuteAsync($"""
                ALTER DATABASE {Platform} SET app.platform_instance='firma-randevu-mt-platform';
                COMMENT ON DATABASE {Platform} IS 'fir59-synthetic-local-fixture';
                CREATE SCHEMA control AUTHORIZATION operator_control_owner;
                GRANT CONNECT ON DATABASE {Platform} TO operator_control_router;
                GRANT USAGE ON SCHEMA control TO operator_control_router;
                """);
            var options = new DbContextOptionsBuilder<OperatorControlDb>();
            OperatorControlDb.Configure(options, Connection(Platform));
            await using var context = new OperatorControlDb(options.Options);
            await context.Database.MigrateAsync(Token);
            Assert.Equal(4, (await context.Database.GetAppliedMigrationsAsync(Token)).Count());
            await ExecuteAsync("""GRANT SELECT ON control."__EFMigrationsHistory" TO operator_control_owner,operator_control_router;""");
            await InstallAsync();
            var address = Assert.IsType<string>(await ScalarAsync("SELECT host(inet_server_addr());"));
            var platform = new TenantRoutingSettings
            {
                Platform = new() { LoopbackPort = db.GetMappedPublicPort(5432), ServerAddress = address },
                PlatformPassword = password,
                Endpoints = [],
                Credentials = new()
            };
            Ledger = new(new TenantResolver(platform, new TenantPlatformConnections(platform)));
            Assert.Null(await Ledger.ReserveAsync(A, Guid.NewGuid(), CentralWhatsAppPurpose.Otp, Token));
        }

        internal async Task InstallAsync()
        {
            var script = await File.ReadAllTextAsync(Path.Combine(OperatorTestEnvironment.RepoRoot(),
                "tests", "Deployment", "fixtures", "synthetic-central-whatsapp.sql"), Token);
            await ExecuteAsync(script, role: "operator_control_migrator");
        }

        internal async Task ConfigureAsync(int daily = 100, decimal monthlyBudget = 10m, int tenantDaily = 50, decimal tenantMonthlyBudget = 5m)
        {
            await ExecuteAsync("""INSERT INTO control."CentralWhatsAppPolicy" VALUES (1,true,NULL,$1,$2,'synthetic-rate',0.01,0.02);""",
                args: [daily, monthlyBudget]);
            await ExecuteAsync("""INSERT INTO control."CentralWhatsAppTenantLimits" VALUES ($1,$2,$3),($4,$2,$3);""",
                args: [A, tenantDaily, tenantMonthlyBudget, B]);
        }

        internal async Task BindTenantAsync(TenantRequest scope, Guid tenant, string name, string slug)
        {
            await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Connection(name)).Options);
            await context.Database.MigrateAsync(Token);
            var role = "mt04_runtime_" + tenant.ToString("N");
            var owner = "fir59_owner_" + tenant.ToString("N");
            await ExecuteAsync($"""
                CREATE ROLE {owner} NOLOGIN;
                CREATE ROLE {role} LOGIN NOINHERIT PASSWORD '{password}';
                ALTER DATABASE {name} OWNER TO {owner};
                ALTER DATABASE {name} SET app.tenant_id='{tenant:D}';
                REVOKE ALL ON DATABASE {name} FROM PUBLIC;
                GRANT CONNECT ON DATABASE {name} TO {role};
                GRANT USAGE ON SCHEMA public TO {role};
                GRANT SELECT ON public."__EFMigrationsHistory" TO {role};
                """, name);
            var script = await File.ReadAllTextAsync(Path.Combine(OperatorTestEnvironment.RepoRoot(), "deploy", "app-user-grants.sql"), Token);
            await ExecuteAsync(script.Replace("app_user", role, StringComparison.Ordinal), name);
            var address = Assert.IsType<string>(await ScalarAsync("SELECT host(inet_server_addr());", name));
            var endpoint = new TenantEndpoint { LoopbackPort = db.GetMappedPublicPort(5432), ServerAddress = address };
            var access = new TenantCredential { TenantId = tenant, Database = name, Role = role, Password = password, EndpointReference = "local-fir59" };
            await scope.BindAsync(new(TenantSurface.Booking, slug, tenant, 1), endpoint, access, Token, _ => Task.CompletedTask);
        }

        internal async Task RestoreAsync()
        {
            await ExecAsync("pg_dump", "-U", "postgres", "-d", Platform, "-Fc", "-f", "/tmp/fir59-synthetic.dump");
            await ExecAsync("createdb", "-U", "postgres", "fir59_restored");
            await ExecAsync("pg_restore", "-U", "postgres", "-d", "fir59_restored", "--single-transaction", "--exit-on-error", "/tmp/fir59-synthetic.dump");
            await ExecuteAsync("SELECT control.quarantine_restored_central_whatsapp();", "fir59_restored");
        }

        private async Task ExecAsync(params string[] args) => Assert.Equal(0, (await db.ExecAsync(args, Token)).ExitCode);

        internal async Task ExecuteAsync(string sql, string database = Platform, string? role = null, params object[] args)
        {
            await using var connection = new NpgsqlConnection(Connection(database, role));
            await connection.OpenAsync(Token);
            await using var command = new NpgsqlCommand(sql, connection);
            foreach (var arg in args) command.Parameters.AddWithValue(arg);
            await command.ExecuteNonQueryAsync(Token);
        }

        internal async Task<object?> ScalarAsync(string sql, string database = Platform)
        {
            await using var connection = new NpgsqlConnection(Connection(database));
            await connection.OpenAsync(Token);
            await using var command = new NpgsqlCommand(sql, connection);
            return await command.ExecuteScalarAsync(Token);
        }

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
