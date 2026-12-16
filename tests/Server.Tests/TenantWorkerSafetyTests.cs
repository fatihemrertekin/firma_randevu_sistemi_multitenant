using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Server.Features.Identity;
using Server.Features.WhatsApp;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;
using static Server.Tests.TenantWorkerTests;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantWorkerSafetyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Panel = TenantRoutePath.PanelHost;

    [Fact(Explicit = true)]
    public async Task HostedLifecycleAndWhatsAppAdmissionFailuresUseOnlyDisposableTenantDatabases()
    {
        var input = JsonSerializer.Deserialize<Fixture>(await Console.In.ReadLineAsync(Token)
            ?? throw new InvalidOperationException("WorkerSafety fixture required."), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(Guid.TryParseExact(input.Run, "N", out _) && input.Run != Guid.Empty.ToString("N"));
        Assert.Equal(new[] { "mt05a-a", "mt05a-b" }, input.Tenants.Select(x => x.Slug));
        var work = Path.Combine(OperatorTestEnvironment.RepoRoot(), ".local", $"mt05a-{input.Run}");
        ProvisionedTenantCredential.CheckPrivateDirectory(work);
        Assert.Equal(work, TenantRoutingHost.ProjectRoot(work));
        var local = TenantRoutingHost.LoadLocal(work);
        var container = new MtTemporaryPostgres(input.Run, input.Container, input.ImageId, input.PgPort);
        await container.VerifyAsync(local.Platform, Token);
        Assert.Equal(input.Run, await container.ExecuteSqlAsync("postgres", "SELECT current_setting('app.mt05c_fixture', true);", Token));
        await using (var route = local.Platform.Openable(TenantRoutingSettings.PlatformDatabase, TenantRoutingSettings.RouterRole, local.PlatformPassword))
        {
            await route.OpenAsync(Token);
            await TenantDatabaseVerification.VerifyAsync(route, local.Platform, TenantRoutingSettings.PlatformDatabase,
                TenantRoutingSettings.RouterRole, null, Token, productPlatform: true);
        }

        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60 * 60);
        var clock = new Clock(start);
        var a = Account(input.Tenants[0], "251", "351", start);
        var b = Account(input.Tenants[1], "252", "352", start);
        var settings = new TenantRoutingSettings
        {
            Platform = local.Platform,
            PlatformPassword = local.PlatformPassword,
            Endpoints = local.Endpoints,
            Credentials = local.Credentials,
            ProvisionedCredentialsDirectory = local.ProvisionedCredentialsDirectory,
            SyntheticWhatsApp = new SyntheticWhatsAppProfile(Key(), Key(), [a, b])
        };
        var keys = Path.Combine(work, ".local", "mt", "mt04b", "worker-safety-keys");
        await using var dbA = AdminDb(settings, input, a);
        await using var dbB = AdminDb(settings, input, b);
        var pending = Guid.NewGuid();
        var future = Guid.NewGuid();
        var confirmed = Guid.NewGuid();
        var owner = Guid.NewGuid();
        await Seed(dbA, input.Tenants[0], a, keys, clock.Now, pending, future, confirmed, owner);
        await Seed(dbB, input.Tenants[1], b, keys, clock.Now, pending, future, confirmed, owner);
        await dbB.AppointmentTimeBlocks.Where(x => x.AppointmentId == pending)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.PendingExpiresAt, start.UtcDateTime.AddHours(2)), Token);
        var bPending = await Footprint(dbB);
        var dispatch = new DispatchProbe();
        var autoJob = await AddJob(dbA, a, clock, confirmed);
        clock.Now = start.AddMinutes(10);

        // The disabled host runs a real request with the same verified routing profile.
        await using (var off = CreateHost(settings, keys, clock, dispatch, enabled: false, hosted: false))
        {
            await off.StartAsync(Token);
            using var client = Client(off);
            await Expect(client, $"/isletme/{a.Slug}/api/worker-proof", HttpStatusCode.OK);
            Assert.DoesNotContain(off.Services.GetServices<IHostedService>(), service => service is TenantWorkers);
            Assert.Equal("Pending", await BlockStatus(dbA, pending));
            Assert.Equal("Pending", (await Job(dbA, autoJob)).Status);
        }

        Console.WriteLine("WorkerSafety automatic lifecycle");
        dispatch.Arm(autoJob, hold: true);
        await using (var automatic = CreateHost(settings, keys, clock, dispatch, enabled: true, hosted: true))
        {
            await automatic.StartAsync(Token);
            Assert.Single(automatic.Services.GetServices<IHostedService>(), service => service is TenantWorkers);
            Assert.Equal(BackgroundServiceExceptionBehavior.StopHost,
                automatic.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HostOptions>>().Value.BackgroundServiceExceptionBehavior);
            await dispatch.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
            try
            {
                Assert.Equal("Cancelled", await BlockStatus(dbA, pending));
                Assert.Equal(1, await dbA.AppointmentAudits.CountAsync(x => x.AppointmentId == pending && x.Kind == "Expired", Token));
                Assert.True(await AdmissionHeld(dbA));
                Assert.Equal(bPending, await Footprint(dbB));
            }
            finally { await automatic.StopAsync(Token); }
            Assert.True(dispatch.Cancelled.Task.IsCompletedSuccessfully);
        }
        Assert.Equal("Unknown", (await Job(dbA, autoJob)).Status);
        await AssertDrained(dbA, a);
        Assert.Equal(bPending, await Footprint(dbB));

        await using var beforeRestart = CreateHost(settings, keys, clock, dispatch, enabled: true, hosted: false);
        await beforeRestart.StartAsync(Token);

        Console.WriteLine("WorkerSafety provider accepted and acknowledgement connection lost");
        clock.Now = start.AddMinutes(45);
        var uncertain = await AddJob(dbA, a, clock);
        dispatch.Arm(uncertain, afterAcceptance: async token =>
        {
            await AlterLimit(settings, input, Runtime(a), 0, token);
            await using var admin = settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase, "postgres", input.AdminPassword);
            await admin.OpenAsync(token);
            await using var command = new NpgsqlCommand("""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity
                WHERE datname=$1 AND usename=$2 AND pid<>pg_backend_pid()
                """, admin);
            command.Parameters.AddWithValue(ProvisionedTenantCredential.Database(a.TenantId));
            command.Parameters.AddWithValue(Runtime(a));
            await using var reader = await command.ExecuteReaderAsync(token);
            Assert.True(await reader.ReadAsync(token));
            Assert.True(reader.GetBoolean(0));
            Assert.False(await reader.ReadAsync(token));
        });
        try { await beforeRestart.Services.GetRequiredService<TenantWorkers>().RunPageAsync(Token); }
        finally { await AlterLimit(settings, input, Runtime(a), -1, Token); }
        Assert.True(dispatch.Accepted.Task.IsCompletedSuccessfully);
        Assert.Equal(1, dispatch.Count(uncertain));
        var outstanding = await Job(dbA, uncertain);
        Assert.Equal("Processing", outstanding.Status);
        Assert.NotNull(outstanding.LeaseId);
        Assert.Equal("Started", (await Attempt(dbA, uncertain)).Outcome);
        clock.Now = outstanding.LeaseUntil!.Value.AddSeconds(1);
        // A fresh host has no old cursor, scopes or in-memory delivery state.
        await beforeRestart.StopAsync(Token);
        await using (var restarted = CreateHost(settings, keys, clock, dispatch, enabled: true, hosted: true))
        {
            await restarted.StartAsync(Token);
            using var reconcile = CancellationTokenSource.CreateLinkedTokenSource(Token);
            reconcile.CancelAfter(TimeSpan.FromSeconds(10));
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while ((await Job(dbA, uncertain)).Status == "Processing")
                await timer.WaitForNextTickAsync(reconcile.Token);
            await restarted.StopAsync(Token);
        }
        using var faults = new WorkerFaultLog();
        await using var app = CreateHost(settings, keys, clock, dispatch, enabled: true, hosted: false, faults: faults);
        await app.StartAsync(Token);
        using var http = Client(app);
        var coordinator = app.Services.GetRequiredService<TenantWorkers>();
        var locks = app.Services.GetRequiredService<HttpHolds>();
        await coordinator.RunPageAsync(Token);
        var reconciled = await Job(dbA, uncertain);
        Assert.Equal("Unknown", reconciled.Status);
        Assert.Null(reconciled.LeaseId);
        Assert.Null(reconciled.ProviderId);
        Assert.Equal(outstanding.ReservedCost, reconciled.ReservedCost);
        Assert.Equal(1, dispatch.Count(uncertain));
        Assert.Equal(bPending, await Footprint(dbB));
        await AssertDrained(dbA, a);

        Console.WriteLine("WorkerSafety unexpected tenant failure, backoff and next tenant");
        clock.Now = clock.Now.AddMinutes(31);
        var failedAt = clock.Now;
        var unexpected = await AddJob(dbA, a, clock);
        var unaffected = await AddJob(dbB, b, clock);
        await dbB.WhatsAppJobs.Where(x => x.Id == unaffected).ExecuteUpdateAsync(update =>
            update.SetProperty(x => x.NextAttemptAt, failedAt.AddSeconds(30)), Token);
        dispatch.Arm(unexpected, afterAcceptance: _ => throw new NotSupportedException("fixture-private-marker"));
        await coordinator.RunPageAsync(Token);
        Assert.True(dispatch.Accepted.Task.IsCompletedSuccessfully);
        var fault = Assert.Single(faults.Entries);
        Assert.Equal(LogLevel.Error, fault.Level);
        Assert.Null(fault.Exception);
        Assert.DoesNotContain("fixture-private-marker", fault.Message, StringComparison.Ordinal);
        Assert.Equal("Processing", (await Job(dbA, unexpected)).Status);
        Assert.Equal("Started", (await Attempt(dbA, unexpected)).Outcome);
        await AssertDrained(dbA, a);

        clock.Now = failedAt.AddSeconds(75);
        await coordinator.RunPageAsync(Token);
        Assert.Equal("Processing", (await Job(dbA, unexpected)).Status);
        Assert.Equal("Accepted", (await Job(dbB, unaffected)).Status);
        Assert.Equal(1, dispatch.Count(unaffected));
        await Expect(http, $"/isletme/{b.Slug}/api/worker-proof", HttpStatusCode.OK);

        clock.Now = failedAt.AddMinutes(2);
        await coordinator.RunPageAsync(Token);
        var failedJob = await Job(dbA, unexpected);
        Assert.Equal("Unknown", failedJob.Status);
        Assert.Null(failedJob.LeaseId);
        Assert.Equal(1, dispatch.Count(unexpected));
        Assert.Single(faults.Entries);
        bPending = await Footprint(dbB);

        Console.WriteLine("WorkerSafety database failures");
        clock.Now = start.AddHours(2).AddMinutes(1);
        await dbA.AppointmentTimeBlocks.Where(x => x.AppointmentId == future)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.PendingExpiresAt, clock.Now.UtcDateTime), Token);
        var aBefore = await Footprint(dbA);
        // Refuse real platform router connections while leaving the administrative control path available.
        await AlterLimit(settings, input, TenantRoutingSettings.RouterRole, 0, Token);
        try
        {
            await Assert.ThrowsAsync<PostgresException>(() => coordinator.RunPageAsync(Token));
            Assert.Equal(aBefore, await Footprint(dbA));
            Assert.Equal(bPending, await Footprint(dbB));
        }
        finally { await AlterLimit(settings, input, TenantRoutingSettings.RouterRole, -1, Token); }

        await AlterLimit(settings, input, Runtime(a), 0, Token);
        try
        {
            await coordinator.RunPageAsync(Token);
            Assert.Equal(aBefore, await Footprint(dbA));
            Assert.Equal("Cancelled", await BlockStatus(dbB, pending));
            await Expect(http, $"/isletme/{b.Slug}/api/worker-proof", HttpStatusCode.OK);
        }
        finally { await AlterLimit(settings, input, Runtime(a), -1, Token); }

        Console.WriteLine("WorkerSafety shared slots and in-flight WhatsApp drain");
        clock.Now = clock.Now.AddMinutes(1);
        var flying = await AddJob(dbA, a, clock);
        dispatch.Arm(flying, hold: true);
        var runFlying = coordinator.RunPageAsync(Token);
        try
        {
            await dispatch.Started.Task.WaitAsync(TimeSpan.FromSeconds(8), Token);
            await VerifySharedSlots(http, locks, app.Services.GetRequiredService<TenantResolver>(), a, b);
            Assert.True(await AdmissionHeld(dbA));
            await Maintenance(settings, input, a);
            var credential = settings.ResolveCredential(a.TenantId, $"mt07-{a.TenantId:N}")!;
            await using var denied = settings.Platform.Openable(credential.Database, credential.Role, credential.Password);
            var error = await Assert.ThrowsAsync<PostgresException>(() => denied.OpenAsync(Token));
            Assert.Equal(PostgresErrorCodes.TooManyConnections, error.SqlState);
            Assert.True(await AdmissionHeld(dbA));
            await Expect(http, $"/isletme/{a.Slug}/api/worker-proof", HttpStatusCode.NotFound);
            await Expect(http, $"/isletme/{b.Slug}/api/worker-proof", HttpStatusCode.OK);
        }
        finally { dispatch.Release.TrySetResult(); await runFlying; }
        Assert.Equal(1, dispatch.Count(flying));
        Assert.Equal("Accepted", (await Job(dbA, flying)).Status);
        Assert.Equal("Accepted", (await Attempt(dbA, flying)).Outcome);
        await AssertDrained(dbA, a);
        await AssertDrained(dbB, b);
        var aDrained = await Footprint(dbA);
        await coordinator.RunPageAsync(Token);
        Assert.Equal(aDrained, await Footprint(dbA));
        Assert.Equal(1, dispatch.Count(flying));

        // Scope B is still admitted. Cancellation before a claim cannot change the outbox.
        var consentRace = await AddJob(dbB, b, clock);
        dispatch.Arm(consentRace);
        using (var cancelledBeforeClaim = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            await cancelledBeforeClaim.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.RunPageAsync(cancelledBeforeClaim.Token));
        }
        Assert.Equal("Pending", (await Job(dbB, consentRace)).Status);
        Assert.Equal(0, dispatch.Count(consentRace));
        using (var claimBeforeRevoke = new ClaimGate(ProvisionedTenantCredential.Database(b.TenantId), consentRace))
        {
            var afterClaim = Task.Run(() => coordinator.RunPageAsync(Token), Token);
            try
            {
                await claimBeforeRevoke.Committed.Task.WaitAsync(TimeSpan.FromSeconds(8), Token);
                var claimedJob = await Job(dbB, consentRace);
                Assert.Equal("Processing", claimedJob.Status);
                Assert.Equal(1, await dbB.WhatsAppConsents.Where(entry => entry.AppointmentId == claimedJob.AppointmentId)
                    .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.RevokedAt, clock.Now), Token));
            }
            finally { claimBeforeRevoke.Continue.TrySetResult(); await afterClaim; }
        }
        Assert.Equal("Cancelled", (await Job(dbB, consentRace)).Status);
        Assert.Equal("Cancelled", (await Attempt(dbB, consentRace)).Outcome);
        Assert.Equal(0, dispatch.Count(consentRace));

        clock.Now = clock.Now.AddMinutes(31);
        var oldGeneration = await AddJob(dbB, b, clock);
        dispatch.Arm(oldGeneration);
        Assert.Equal(1, await dbB.WhatsAppSettings.ExecuteUpdateAsync(update => update
            .SetProperty(entry => entry.Generation, Guid.NewGuid()).SetProperty(entry => entry.Version, Guid.NewGuid()), Token));
        try
        {
            await coordinator.RunPageAsync(Token);
            Assert.Equal("Cancelled", (await Job(dbB, oldGeneration)).Status);
            Assert.Equal(0, dispatch.Count(oldGeneration));
        }
        finally
        {
            await dbB.WhatsAppSettings.ExecuteUpdateAsync(update => update
                .SetProperty(entry => entry.Generation, b.Generation).SetProperty(entry => entry.Version, Guid.NewGuid()), Token);
        }

        Console.WriteLine("WorkerSafety cancellation after claim and before provider send");
        clock.Now = clock.Now.AddMinutes(31);
        var cancelledBeforeSend = await AddJob(dbB, b, clock);
        dispatch.Arm(cancelledBeforeSend);
        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token))
        using (var claimBeforeCancellation = new ClaimGate(ProvisionedTenantCredential.Database(b.TenantId), cancelledBeforeSend))
        {
            var processing = Task.Run(() => coordinator.RunPageAsync(cancellation.Token), Token);
            try
            {
                await claimBeforeCancellation.Committed.Task.WaitAsync(TimeSpan.FromSeconds(8), Token);
                Assert.Equal("Processing", (await Job(dbB, cancelledBeforeSend)).Status);
                await cancellation.CancelAsync();
            }
            finally
            {
                claimBeforeCancellation.Continue.TrySetResult();
                try { await processing; }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            }
        }
        Assert.Equal("Unknown", (await Job(dbB, cancelledBeforeSend)).Status);
        Assert.Equal("Unknown", (await Attempt(dbB, cancelledBeforeSend)).Outcome);
        Assert.Equal(0, dispatch.Count(cancelledBeforeSend));
        await AssertDrained(dbB, b);

        Console.WriteLine("WorkerSafety claim committed before maintenance and no provider send");
        clock.Now = clock.Now.AddMinutes(31);
        var stopped = await AddJob(dbB, b, clock);
        dispatch.Arm(stopped);
        using var claim = new ClaimGate(ProvisionedTenantCredential.Database(b.TenantId), stopped);
        var blocked = Task.Run(() => coordinator.RunPageAsync(Token), Token);
        try
        {
            await claim.Committed.Task.WaitAsync(TimeSpan.FromSeconds(8), Token);
            var processing = await Job(dbB, stopped);
            Assert.Equal("Processing", processing.Status);
            Assert.NotNull(processing.LeaseId);
            Assert.Equal(0.1m, processing.ReservedCost);
            Assert.Equal("Started", (await Attempt(dbB, stopped)).Outcome);
            await Maintenance(settings, input, b);
        }
        finally { claim.Continue.TrySetResult(); await blocked; }
        Assert.Equal(0, dispatch.Count(stopped));
        var cancelled = await Job(dbB, stopped);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Null(cancelled.LeaseId);
        Assert.Null(cancelled.ProviderId);
        Assert.Equal(0.1m, cancelled.ReservedCost);
        var reservation = await Attempt(dbB, stopped);
        Assert.Equal("Cancelled", reservation.Outcome);
        Assert.Equal(0.1m, reservation.ReservedCost);
        Assert.Equal(aDrained, await Footprint(dbA));
        await AssertDrained(dbA, a);
        await AssertDrained(dbB, b);
    }

    private static WebApplication CreateHost(TenantRoutingSettings settings, string keys, Clock clock, DispatchProbe probe,
        bool enabled, bool hosted, WorkerFaultLog? faults = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TenantRouting:Mode"] = "SyntheticManagement",
            [TenantWorkers.ConfigurationKey] = enabled.ToString(),
            [TenantPublicBookingEndpoints.ConfigurationKey] = "true"
        });
        builder.Logging.ClearProviders();
        if (faults is not null) builder.Logging.AddProvider(faults);
        builder.AddTrustedReverseProxy();
        TenantRoutingHost.Add(builder, settings);
        builder.AddTenantApplicationIdentity(settings, keys);
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(probe);
        builder.Services.AddSingleton<HttpHolds>();
        if (enabled)
        {
            builder.Services.AddScoped<SyntheticWhatsAppApi>();
            builder.Services.AddScoped<IWhatsAppCloudApi, GateProvider>();
            if (!hosted)
            {
                var worker = Assert.Single(builder.Services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(TenantWorkers));
                builder.Services.Remove(worker);
                builder.Services.AddSingleton<TenantWorkers>();
            }
        }

        var app = builder.Build();
        var holds = app.Services.GetRequiredService<HttpHolds>();
        app.Use(async (http, next) =>
        {
            if (http.Request.Query.TryGetValue("slot", out var key) && holds.Cases.TryGetValue(key.ToString(), out var hold))
            {
                var transport = http.RequestAborted;
                using var request = CancellationTokenSource.CreateLinkedTokenSource(transport);
                http.RequestAborted = request.Token;
                hold.Disconnect = request.Cancel;
                hold.Arrived.TrySetResult();
                try { await next(http); }
                finally
                {
                    if (request.IsCancellationRequested) hold.Aborted.TrySetResult();
                    http.RequestAborted = transport;
                    hold.Finished.TrySetResult();
                }
            }
            else await next(http);
        });
        TenantRoutingHost.Map(app, tenantIdentity: true, tenantManagement: true);
        var endpoints = app.MapTenantSurface(TenantSurface.Panel).WithMetadata(TenantManagementEndpoints.Product).AllowAnonymous();
        endpoints.MapGet("/api/worker-proof", async (HttpContext context, AppDbContext db) =>
        {
            _ = await db.BusinessProfiles.Select(row => row.Id).SingleAsync(context.RequestAborted);
            if (context.Request.Query.TryGetValue("slot", out var key) && holds.Cases.TryGetValue(key.ToString(), out var hold))
            {
                hold.Entered.TrySetResult();
                await hold.Release.Task.WaitAsync(context.RequestAborted);
            }
            return Results.Ok();
        });
        return app;
    }

    private sealed class WorkerFaultLog : ILoggerProvider, ILogger
    {
        internal List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => categoryName == typeof(TenantWorkers).FullName
            ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (eventId.Id == 12004) Entries.Add((logLevel, exception, formatter(state, exception)));
        }
    }

    private static HttpClient Client(WebApplication app) => new(new SocketsHttpHandler { UseProxy = false, UseCookies = false })
    { BaseAddress = new Uri(Assert.Single(app.Urls)), Timeout = TimeSpan.FromSeconds(15) };

    private static async Task Expect(HttpClient http, string path, HttpStatusCode expected)
    {
        using var response = await Send(http, Panel, path);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task VerifySharedSlots(HttpClient http, HttpHolds holds, TenantResolver resolver,
        SyntheticWhatsAppAccount a, SyntheticWhatsAppAccount b)
    {
        var slots = (TenantResources<ConcurrencyLimiter>)typeof(TenantResolver)
            .GetField("tenantSlots", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(resolver)!;
        var tenant = slots.For(a.TenantId);
        var active = new List<(Hold Hold, CancellationTokenSource Cancel, Task<HttpResponseMessage> Response)>();
        async Task Open(string slug, string name, bool waitForEntry)
        {
            var hold = new Hold();
            Assert.True(holds.Cases.TryAdd(name, hold));
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var message = new HttpRequestMessage(HttpMethod.Get, $"/isletme/{slug}/api/worker-proof?slot={name}");
            message.Headers.Host = $"{Panel}:{http.BaseAddress!.Port}";
            async Task<HttpResponseMessage> Request()
            {
                using (message) return await http.SendAsync(message, cancel.Token);
            }
            active.Add((hold, cancel, Request()));
            await (waitForEntry ? hold.Entered : hold.Arrived).Task.WaitAsync(TimeSpan.FromSeconds(4), Token);
        }
        try
        {
            for (var i = 0; i < 3; i++) await Open(a.Slug, $"a{i}", waitForEntry: true);
            for (var i = 0; i < 3; i++) await Open(b.Slug, $"b{i}", waitForEntry: true);
            await Expect(http, "/health/ready", HttpStatusCode.OK);

            await Open(a.Slug, "a-queued", waitForEntry: false);
            var queued = active[^1];
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            while (tenant.GetStatistics()!.CurrentQueuedCount != 1)
                await Task.Delay(TimeSpan.FromMilliseconds(25), deadline.Token);
            Assert.False(queued.Hold.Entered.Task.IsCompleted);
            await Open(b.Slug, "b3", waitForEntry: true);
            Assert.False(queued.Hold.Entered.Task.IsCompleted);
            await Expect(http, "/health/ready", HttpStatusCode.OK);
            await CancelAsync(queued);
            await CancelAsync(active[^1]);
            await Expect(http, $"/isletme/{b.Slug}/api/worker-proof", HttpStatusCode.OK);
        }
        finally
        {
            foreach (var entry in active) entry.Hold.Release.TrySetResult();
            foreach (var entry in active)
            {
                try { using var response = await entry.Response; Assert.Equal(HttpStatusCode.OK, response.StatusCode); }
                catch (OperationCanceledException) when (entry.Cancel.IsCancellationRequested) { }
                finally { entry.Cancel.Dispose(); }
            }
        }
        await Expect(http, "/health/ready", HttpStatusCode.OK);
    }

    private static async Task CancelAsync((Hold Hold, CancellationTokenSource Cancel, Task<HttpResponseMessage> Response) entry)
    {
        entry.Cancel.Cancel();
        if (!entry.Hold.Finished.Task.IsCompleted) entry.Hold.Disconnect!();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => entry.Response);
        await entry.Hold.Aborted.Task.WaitAsync(TimeSpan.FromSeconds(4), Token);
        await entry.Hold.Finished.Task.WaitAsync(TimeSpan.FromSeconds(4), Token);
    }

    private static AppDbContext AdminDb(TenantRoutingSettings settings, Fixture input, SyntheticWhatsAppAccount account) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(settings.Platform.Openable(
            ProvisionedTenantCredential.Database(account.TenantId), "postgres", input.AdminPassword), contextOwnsConnection: true).Options);

    private static string Runtime(SyntheticWhatsAppAccount account) => ProvisionedTenantCredential.Runtime(account.TenantId);

    private static async Task AlterLimit(TenantRoutingSettings settings, Fixture input, string role, int limit, CancellationToken token)
    {
        Assert.True(role == TenantRoutingSettings.RouterRole || input.Tenants.Any(x => ProvisionedTenantCredential.Runtime(x.Tenant) == role));
        await using var connection = settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase, "postgres", input.AdminPassword);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand($"ALTER ROLE {role} CONNECTION LIMIT {limit}", connection);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task Maintenance(TenantRoutingSettings settings, Fixture input, SyntheticWhatsAppAccount account)
    {
        await using var connection = settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase, "postgres", input.AdminPassword);
        await connection.OpenAsync(Token);
        await using var tx = await connection.BeginTransactionAsync(Token);
        await using var status = new NpgsqlCommand("""
            UPDATE control."Installations" SET "Status"='Maintenance', "Version"=$2 WHERE "Id"=$1 AND "Status"='Active'
            """, connection, tx);
        status.Parameters.AddWithValue(account.TenantId);
        status.Parameters.AddWithValue(Guid.NewGuid());
        Assert.Equal(1, await status.ExecuteNonQueryAsync(Token));
        await using var limit = new NpgsqlCommand($"ALTER ROLE {Runtime(account)} CONNECTION LIMIT 0", connection, tx);
        await limit.ExecuteNonQueryAsync(Token);
        await tx.CommitAsync(Token);
    }

    private static async Task<Guid> AddJob(AppDbContext db, SyntheticWhatsAppAccount account, Clock clock, Guid? existing = null)
    {
        var lead = existing is null ? 120 : 1440;
        var start = existing is null ? clock.Now.AddMinutes(lead) :
            new DateTimeOffset(await db.AppointmentTimeBlocks.Where(x => x.AppointmentId == existing).Select(x => x.StartsAt).SingleAsync(Token));
        var appointment = existing is null
            ? new Appointment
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
                CreatedAt = clock.Now.UtcDateTime,
                Version = Guid.NewGuid()
            }
            : await db.Appointments.SingleAsync(x => x.Id == existing, Token);
        if (existing is null)
        {
            var staff = await db.StaffMembers.SingleAsync(Token);
            var service = await db.ServiceDefinitions.SingleAsync(Token);
            db.Appointments.Add(appointment);
            db.AppointmentTimeBlocks.Add(new AppointmentTimeBlock
            {
                AppointmentId = appointment.Id,
                StaffMemberId = staff.Id,
                ServiceDefinitionId = service.Id,
                StaffName = staff.Name,
                ServiceName = service.Name,
                Price = 100,
                Currency = "TRY",
                DurationMinutes = 30,
                StartsAt = start.UtcDateTime,
                EndsAt = start.UtcDateTime.AddMinutes(30),
                OccupiedStartsAt = start.UtcDateTime,
                OccupiedEndsAt = start.UtcDateTime.AddMinutes(30),
                Status = "Confirmed"
            });
        }
        db.WhatsAppConsents.Add(new WhatsAppConsent
        {
            AppointmentId = appointment.Id,
            Generation = account.Generation,
            AcceptedAt = clock.Now,
            VerifiedAt = clock.Now,
            PhoneHash = WhatsAppReminders.Hash(appointment.CustomerPhone),
            ProviderMessageHash = WhatsAppReminders.Hash(Key()),
            Source = "WhatsAppWebhook",
            TextVersion = WhatsAppConsentEndpoints.TextVersion
        });
        var job = new WhatsAppJob
        {
            AppointmentId = appointment.Id,
            AppointmentVersion = appointment.Version,
            Generation = account.Generation,
            StartsAt = start,
            LeadMinutes = lead,
            DueAt = start.AddMinutes(-lead),
            NextAttemptAt = start.AddMinutes(-lead)
        };
        db.WhatsAppJobs.Add(job);
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();
        return job.Id;
    }

    private static Task<WhatsAppJob> Job(AppDbContext db, Guid job) =>
        db.WhatsAppJobs.AsNoTracking().SingleAsync(x => x.Id == job, Token);

    private static Task<WhatsAppAttempt> Attempt(AppDbContext db, Guid job) =>
        db.WhatsAppAttempts.AsNoTracking().SingleAsync(x => x.JobId == job, Token);

    private static Task<string> BlockStatus(AppDbContext db, Guid appointment) =>
        db.AppointmentTimeBlocks.Where(x => x.AppointmentId == appointment).Select(x => x.Status).SingleAsync(Token);

    private static Task<string> Footprint(AppDbContext db) => db.Database.SqlQueryRaw<string>("""
        SELECT md5(concat_ws('|',
            (SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "Appointments" t),
            (SELECT jsonb_agg(to_jsonb(t) ORDER BY "AppointmentId") FROM "AppointmentTimeBlocks" t),
            (SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "AppointmentAudits" t),
            (SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "WhatsAppJobs" t),
            (SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "WhatsAppAttempts" t))) AS "Value"
        """).SingleAsync(Token);

    private static async Task AssertDrained(AppDbContext db, SyntheticWhatsAppAccount account)
    {
        Assert.False(await AdmissionHeld(db));
        var role = Runtime(account);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE datname=current_database() AND usename={role}
            """).SingleAsync(Token));
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Hold
    {
        internal TaskCompletionSource Arrived { get; } = Signal();
        internal TaskCompletionSource Entered { get; } = Signal();
        internal TaskCompletionSource Release { get; } = Signal();
        internal TaskCompletionSource Aborted { get; } = Signal();
        internal TaskCompletionSource Finished { get; } = Signal();
        internal Action? Disconnect { get; set; }
    }

    private sealed class HttpHolds
    {
        internal ConcurrentDictionary<string, Hold> Cases { get; } = new();
    }

    private sealed class DispatchProbe
    {
        private readonly ConcurrentDictionary<Guid, int> calls = new();
        internal Guid Target { get; private set; }
        internal bool Hold { get; private set; }
        internal Func<CancellationToken, Task>? AfterAcceptance { get; private set; }
        internal TaskCompletionSource Started { get; private set; } = Signal();
        internal TaskCompletionSource Release { get; private set; } = Signal();
        internal TaskCompletionSource Cancelled { get; private set; } = Signal();
        internal TaskCompletionSource Accepted { get; private set; } = Signal();

        internal int Count(Guid job) => calls.GetValueOrDefault(job);

        internal void Arm(Guid job, bool hold = false, Func<CancellationToken, Task>? afterAcceptance = null)
        {
            Target = job;
            Hold = hold;
            AfterAcceptance = afterAcceptance;
            Started = Signal();
            Release = Signal();
            Cancelled = Signal();
            Accepted = Signal();
        }

        internal void CountCall(Guid job) => calls.AddOrUpdate(job, 1, (_, value) => value + 1);
    }

    private sealed class GateProvider(SyntheticWhatsAppApi inner, DispatchProbe probe) : IWhatsAppCloudApi
    {
        public Task<WhatsAppAccount?> ConnectAsync(string code, string wabaId, string phoneId, CancellationToken token) =>
            inner.ConnectAsync(code, wabaId, phoneId, token);
        public Task<WhatsAppAccount?> InspectAsync(string accessToken, string wabaId, string phoneId, CancellationToken token) =>
            inner.InspectAsync(accessToken, wabaId, phoneId, token);
        public Task<bool> DisconnectAsync(string accessToken, string wabaId, CancellationToken token) =>
            inner.DisconnectAsync(accessToken, wabaId, token);

        public async Task<WhatsAppSendResult> SendAsync(string accessToken, string phoneId, WhatsAppMessage message, CancellationToken token)
        {
            probe.CountCall(message.CorrelationId);
            if (message.CorrelationId != probe.Target) return await inner.SendAsync(accessToken, phoneId, message, token);
            probe.Started.TrySetResult();
            if (probe.Hold)
            {
                try { await probe.Release.Task.WaitAsync(token); }
                catch (OperationCanceledException) { probe.Cancelled.TrySetResult(); throw; }
            }
            var result = await inner.SendAsync(accessToken, phoneId, message, token);
            if (result.Outcome == "Accepted")
            {
                probe.Accepted.TrySetResult();
                if (probe.AfterAcceptance is { } step) await step(token);
            }
            return result;
        }
    }

    private sealed class ClaimGate : IDisposable
    {
        private readonly IDisposable listeners;
        private IDisposable? events;
        internal TaskCompletionSource Committed { get; } = Signal();
        internal TaskCompletionSource Continue { get; } = Signal();

        internal ClaimGate(string database, Guid job)
        {
            listeners = DiagnosticListener.AllListeners.Subscribe(new Observer<DiagnosticListener>(listener =>
            {
                if (listener.Name != "Microsoft.EntityFrameworkCore") return;
                events = listener.Subscribe(new Observer<KeyValuePair<string, object?>>(entry =>
                {
                    if (entry.Value is TransactionEndEventData { Context: AppDbContext db } &&
                        db.Database.GetDbConnection().Database == database &&
                        db.ChangeTracker.Entries<WhatsAppAttempt>().Any(x => x.Entity.JobId == job && x.Entity.Outcome == "Started") &&
                        Committed.TrySetResult())
                        Continue.Task.WaitAsync(TimeSpan.FromSeconds(9)).GetAwaiter().GetResult();
                }), eventName => eventName == RelationalEventId.TransactionCommitted.Name);
            }));
        }

        public void Dispose()
        {
            Continue.TrySetResult();
            events?.Dispose();
            listeners.Dispose();
        }
    }

    private sealed class Observer<T>(Action<T> receive) : IObserver<T>
    {
        public void OnNext(T value) => receive(value);
        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }
}
