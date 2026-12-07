using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantPerformanceTests(ITestOutputHelper output)
{
    private const int Seed = 20261127;
    private const int MaximumOutstanding = 128;
    private static readonly DateTime Day = new(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);
    private static readonly AsyncLocal<AdmissionTiming?> Admission = new();

    [Fact(Explicit = true)]
    public Task Baseline() => MeasureAsync([
        ("cold", 1, 2, false), ("warmup", 30, 20, false), ("normal", 600, 20, false),
        ("busy-warmup", 30, 50, false), ("busy", 120, 50, false)
    ], "baseline", trace: false);

    [Fact(Explicit = true)]
    public Task NoisyNeighbor() => MeasureAsync([
        ("warmup", 30, 20, false), ("normal-neighbor", 120, 20, false),
        ("warmup-noisy", 30, 50, true), ("noisy", 120, 50, true)
    ], "noisy", trace: true);

    [Fact(Explicit = true)]
    public async Task Scale()
    {
        var variant = Environment.GetEnvironmentVariable("FIRMA_MT04AP_POOL");
        Assert.Contains(variant, new[] { "off", "a", "b", "platform" });
        var manifest = Environment.GetEnvironmentVariable("FIRMA_MT04AP_MANIFEST");
        Assert.True(Guid.TryParseExact(manifest, "N", out _), "MT04A-P isolated manifest is required.");
        var root = OperatorTestEnvironment.RepoRoot();
        var directory = Path.Combine(root, ".local", "mt", "mt04a-p");
        var ids = JsonSerializer.Deserialize<string[]>(await ReadLocalAsync(Path.Combine(directory, $"{manifest}.manifest.json")));
        Assert.NotNull(ids);
        Assert.Contains(ids.Length, new[] { 10, 50, 100 });
        Assert.Equal(ids.Length, ids.Distinct().Count());
        if (variant is "a" or "b") Assert.Equal(10, ids.Length);
        var targets = new List<Target>();
        var credentials = new Dictionary<string, TenantCredential>();
        foreach (var id in ids)
        {
            Assert.True(id.Length == 12 && id.All(char.IsAsciiHexDigitLower));
            var entry = JsonSerializer.Deserialize<ScaleTenant>(await ReadLocalAsync(Path.Combine(directory, $"{id}.credential.json")));
            Assert.NotNull(entry);
            Assert.Equal($"mtp-{id}", entry.Slug);
            Assert.Equal($"MT04A-P {id}", entry.Label);
            Assert.Equal($"mt04a-p-{id}", entry.Reference);
            Assert.Equal($"firma_randevu_mt_tenant_p{id}", entry.Database);
            Assert.Equal($"mt04_runtime_p{id}", entry.Role);
            Assert.Equal($"9f74af90-b599-4a93-ad29-{id}", entry.TenantId.ToString("D"));
            Assert.Equal("mt-local", entry.EndpointReference);
            credentials.Add(entry.Reference, new TenantCredential
            {
                TenantId = entry.TenantId,
                Database = entry.Database,
                Role = entry.Role,
                Password = entry.Password,
                EndpointReference = entry.EndpointReference
            });
            targets.Add(new Target(entry.Slug, entry.TenantId, entry.Label));
        }
        var accepted = TenantRoutingHost.LoadLocal(root);
        var acceptedEndpoint = accepted.Endpoints["mt-local"];
        var experiment = new TenantRoutingSettings
        {
            Platform = variant is "platform" or "a" or "b" ? accepted.Platform.WithBenchmarkPool(variant == "b") : accepted.Platform,
            PlatformPassword = accepted.PlatformPassword,
            Endpoints = new() { ["mt-local"] = variant is "a" or "b" ? acceptedEndpoint.WithBenchmarkPool(variant == "b") : acceptedEndpoint },
            Credentials = credentials
        };
        var firstTwo = credentials.Values.Take(2).ToArray();
        var endpoint = experiment.Endpoints["mt-local"];
        await VerifyDatabaseBoundaryAsync(endpoint, firstTwo[0], firstTwo[1]);
        if (variant is "a" or "b")
            await VerifyPoolResetAsync(endpoint, firstTwo[0]);
        var normalSeconds = ids.Length switch { 10 => 60, 50 => 120, _ => 600 };
        var busySeconds = ids.Length == 10 ? 45 : 120;
        var windows = new List<(string Name, int Seconds, int Rate, bool Hot)>
        {
            ("warmup", 30, 20, false), ("normal", normalSeconds, 20, false),
            ("busy-warmup", 30, 50, false), ("busy", busySeconds, 50, false)
        };
        if (ids.Length > 10 && variant == "platform")
            windows.AddRange([("random", 30, 20, false), ("few-active", 30, 20, false), ("churn", 30, 20, false)]);
        await MeasureAsync(windows.ToArray(),
            $"scale-{ids.Length}-{variant}", trace: true, experiment, targets.ToArray());
        if (variant != "off") await Task.Delay(TimeSpan.FromSeconds(90), TestContext.Current.CancellationToken);

        async Task<string> ReadLocalAsync(string path)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Geçici benchmark yolu yeniden yönlendirilemez.");
            return await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        }
    }

    private static async Task VerifyDatabaseBoundaryAsync(TenantEndpoint endpoint, TenantCredential a, TenantCredential b)
    {
        var token = TestContext.Current.CancellationToken;
        await using var wrongTenant = endpoint.Openable(a.Database, b.Role, b.Password);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => wrongTenant.OpenAsync(token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        await using var wrongPassword = endpoint.Openable(a.Database, a.Role,
            Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant());
        var badSecret = await Assert.ThrowsAsync<PostgresException>(() => wrongPassword.OpenAsync(token));
        Assert.Equal(PostgresErrorCodes.InvalidPassword, badSecret.SqlState);
        await using var scope = new TenantRequest();
        var wrongTarget = new TenantCredential
        {
            TenantId = a.TenantId,
            Database = b.Database,
            Role = b.Role,
            Password = b.Password,
            EndpointReference = b.EndpointReference
        };
        await Assert.ThrowsAsync<TenantTargetException>(() => scope.BindAsync(
            new TenantRoute(TenantSurface.Panel, "fixture-proof", a.TenantId, 1), endpoint, wrongTarget, token));
        Assert.Throws<TenantTargetException>(() => scope.CreateDbContext());
    }

    private static async Task VerifyPoolResetAsync(TenantEndpoint endpoint, TenantCredential credential)
    {
        var token = TestContext.Current.CancellationToken;
        var backend = 0;
        await using (var first = endpoint.Openable(credential.Database, credential.Role, credential.Password))
        {
            await first.OpenAsync(token);
            backend = first.ProcessID;
            await using var setting = new NpgsqlCommand("SET app.tenant_id='mt04ap-session-proof'", first);
            await setting.ExecuteNonQueryAsync(token);
        }
        await using var recycled = endpoint.Openable(credential.Database, credential.Role, credential.Password);
        await recycled.OpenAsync(token);
        Assert.Equal(backend, recycled.ProcessID);
        await using var marker = new NpgsqlCommand("SELECT current_setting('app.tenant_id')", recycled);
        Assert.Equal(credential.TenantId.ToString("D"), await marker.ExecuteScalarAsync(token));
        await TenantDatabaseVerification.VerifyAsync(recycled, endpoint, credential.Database, credential.Role, credential.TenantId, token);
        await Assert.ThrowsAsync<TenantTargetException>(() => TenantDatabaseVerification.VerifyAsync(recycled, endpoint,
            credential.Database, credential.Role, Guid.Empty, token));
    }

    private async Task MeasureAsync((string Name, int Seconds, int Rate, bool Hot)[] windows, string scenario, bool trace)
        => await MeasureAsync(windows, scenario, trace, null, null);

    private async Task MeasureAsync((string Name, int Seconds, int Rate, bool Hot)[] windows, string scenario, bool trace,
        TenantRoutingSettings? experiment, Target[]? credentials)
    {
        var token = TestContext.Current.CancellationToken;
        var root = OperatorTestEnvironment.RepoRoot();
        var run = Environment.GetEnvironmentVariable("FIRMA_MT04AP_RUN");
        Assert.True(Guid.TryParseExact(run, "N", out _), "MT04A-P budget-checked launcher is required.");
        var settings = experiment ?? TenantRoutingHost.LoadLocal(root);
        var targets = credentials ?? new Target[]
        {
            new("ahmet-kuafor", settings.Credentials["mt04a-tenant-a"].TenantId, "MT04A Ahmet"),
            new("mehmet-berber", settings.Credentials["mt04a-tenant-b"].TenantId, "MT04A Mehmet")
        };
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "*",
            ["TenantRouting:Mode"] = "Synthetic"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        Assert.True(TenantRoutingHost.SelectTenantRouting(builder, []));
        TenantRoutingHost.Add(builder, settings);
        await using var app = builder.Build();
        if (trace)
        {
            app.Use(async (context, next) =>
            {
                Admission.Value = new AdmissionTiming(Stopwatch.GetTimestamp());
                try { await next(context); }
                finally { Admission.Value = null; }
            });
        }
        TenantRoutingHost.Map(app);
        var panel = app.MapTenantSurface(TenantSurface.Panel);
        panel.MapGet("/api/bench/{operation:int}", QueryAsync);
        if (experiment is not null)
        {
            panel.MapPost("/api/bench/6", async (Guid expected, TenantRequest scope, AppDbContext db, CancellationToken token) =>
            {
                if (scope.Route.TenantId != expected) return Results.StatusCode(409);
                var count = await db.BusinessProfiles.Where(row => row.Id == 1)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Version, Guid.NewGuid()), token);
                return count == 1 ? Results.Ok(new Proof(scope.Route.TenantId, "")) : Results.StatusCode(503);
            });
        }
        app.MapTenantSurface(TenantSurface.Booking).MapGet("/api/bench/{operation:int}", QueryAsync);
        await app.StartAsync(token);
        using var client = app.GetTestClient();

        // The accepted fixture DBs stay read-only in this run.
        var directory = Path.Combine(root, ".local", "mt", "mt04a-p");
        Directory.CreateDirectory(directory);
        var results = new List<RunSummary>();
        foreach (var window in windows)
        {
            var result = await RunAsync(window.Name, window.Seconds, window.Rate, window.Hot, trace, experiment is not null,
                client, targets, token);
            results.Add(result);
            output.WriteLine(JsonSerializer.Serialize(result));
            await File.WriteAllTextAsync(Path.Combine(directory, $"{run}.{scenario}.json"),
                JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }), token);
            Assert.Equal(0, result.WrongTenant);
        }
    }

    private static async Task<RunSummary> RunAsync(string name, int seconds, int rate, bool hot, bool trace,
        bool allowWrites, HttpClient client, Target[] targets, CancellationToken token)
    {
        var stages = new ConcurrentDictionary<string, ConcurrentQueue<double>>();
        using var listener = trace ? StartDatabaseTrace(stages) : null;
        var duration = TimeSpan.FromSeconds(seconds);
        var started = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var random = new Random(Seed);
        var tenantRandom = new Random(Seed + 1);
        using var slots = new SemaphoreSlim(MaximumOutstanding);
        var active = new int[targets.Length];
        var peakTenants = 0;
        var dispatched = 0;
        var requests = new Task<Sample>[seconds * rate];
        for (var index = 0; index < requests.Length; index++)
        {
            var due = TimeSpan.FromSeconds((double)index / rate);
            for (var remaining = due - clock.Elapsed; remaining > TimeSpan.Zero; remaining = due - clock.Elapsed)
                await Task.Delay(remaining > TimeSpan.FromMilliseconds(1) ? remaining : TimeSpan.FromMilliseconds(1), token);
            // At 50 rps, one of every five slots remains B's 10 rps baseline.
            var targetIndex = name switch
            {
                "random" => tenantRandom.Next(targets.Length),
                "few-active" => index % Math.Min(3, targets.Length),
                "churn" => ((index / rate) * 5 + index % 5) % targets.Length,
                _ => hot ? (index % 5 == 0 ? 1 : 0) : index % targets.Length
            };
            var value = random.Next(100);
            var operation = (allowWrites ? value + 5 : value) switch
            { < 25 => 0, < 40 => 1, < 55 => 2, < 75 => 3, < 85 => 4, _ => 5 };
            if (allowWrites && value >= 95) operation = 6;
            // A load-generator stall must not turn overdue requests into an uncontrolled burst.
            if (clock.Elapsed >= duration || !slots.Wait(0))
            {
                requests[index] = Task.FromResult(new Sample("dropped", (clock.Elapsed - due).TotalMilliseconds, targetIndex));
                continue;
            }
            dispatched++;
            requests[index] = SendAsync(targetIndex, operation, due);
        }
        var samples = await Task.WhenAll(requests);
        var errors = samples.Count(sample => sample.Status != "ok");
        var latency = Summarize(samples.Select(sample => sample.ElapsedMs));
        return new RunSummary(name, started, started.Add(duration), targets.Length, seconds, rate, requests.Length, dispatched,
            samples.Count(sample => sample.Status is not ("dropped" or "timeout" or "transport")),
            samples.Count(sample => sample.Status == "timeout"), samples.Count(sample => sample.Status == "dropped"),
            samples.Count(sample => sample.Status == "wrong-tenant"), errors, (double)errors / samples.Length,
            latency.P50, latency.P95, latency.P99, peakTenants,
            samples.Where(sample => sample.Status != "dropped").Select(sample => sample.TargetIndex).Distinct().Count(),
            samples.GroupBy(sample => targets[sample.TargetIndex].Slug).ToDictionary(group => group.Key, group => group.Count(sample => sample.Status == "ok")),
            samples.GroupBy(sample => sample.Status).ToDictionary(group => group.Key, group => group.Count()),
            samples.GroupBy(sample => targets[sample.TargetIndex].Slug).ToDictionary(group => group.Key,
                group => Summarize(group.Select(sample => sample.ElapsedMs))),
            stages.ToDictionary(entry => entry.Key, entry => Summarize(entry.Value)));

        async Task<Sample> SendAsync(int targetIndex, int operation, TimeSpan due)
        {
            lock (active)
            {
                active[targetIndex]++;
                peakTenants = Math.Max(peakTenants, active.Count(value => value > 0));
            }
            var status = "transport";
            var target = targets[targetIndex];
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                using var request = new HttpRequestMessage(operation == 6 ? HttpMethod.Post : HttpMethod.Get,
                    operation switch
                    {
                        5 => $"/{target.Slug}/api/bench/{operation}",
                        6 => $"/isletme/{target.Slug}/api/bench/6?expected={target.Id:D}",
                        _ => $"/isletme/{target.Slug}/api/bench/{operation}"
                    });
                request.Headers.Host = operation == 5 ? TenantRoutePath.BookingHost : TenantRoutePath.PanelHost;
                using var response = await client.SendAsync(request, deadline.Token);
                if (operation == 6 && response.StatusCode == System.Net.HttpStatusCode.Conflict)
                    status = "wrong-tenant";
                else if (!response.IsSuccessStatusCode)
                    status = ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
                else
                {
                    var proof = await response.Content.ReadFromJsonAsync<Proof>(deadline.Token);
                    status = proof is null || proof.TenantId != target.Id || operation == 0 && proof.Profile != target.Label
                        ? "wrong-tenant" : "ok";
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { status = "timeout"; }
            catch (HttpRequestException) { }
            finally
            {
                lock (active) active[targetIndex]--;
                slots.Release();
            }
            return new Sample(status, (clock.Elapsed - due).TotalMilliseconds, targetIndex);
        }
    }

    private static ActivityListener StartDatabaseTrace(ConcurrentDictionary<string, ConcurrentQueue<double>> stages)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = activity =>
            {
                if (Admission.Value is not { } timing) return;
                if (activity.DisplayName == "CONNECT " + TenantRoutingSettings.PlatformDatabase)
                    stages.GetOrAdd("admission.until-platform-open", _ => new())
                        .Enqueue(Stopwatch.GetElapsedTime(timing.Entered).TotalMilliseconds);
                else if (timing.PlatformRouteDone != 0 && activity.DisplayName.StartsWith("CONNECT firma_randevu_mt_tenant_", StringComparison.Ordinal))
                    stages.GetOrAdd("admission.route-to-tenant-open", _ => new())
                        .Enqueue(Stopwatch.GetElapsedTime(timing.PlatformRouteDone).TotalMilliseconds);
            },
            ActivityStopped = activity =>
            {
                var database = activity.GetTagItem("db.namespace") as string;
                var sql = activity.GetTagItem("db.query.text") as string;
                var stage = (activity.DisplayName, database, sql) switch
                {
                    ("CONNECT " + TenantRoutingSettings.PlatformDatabase, _, _) => "platform.open",
                    (var name, _, _) when name.StartsWith("CONNECT firma_randevu_mt_tenant_", StringComparison.Ordinal) => "tenant.open",
                    (_, TenantRoutingSettings.PlatformDatabase, var query) when Has(query, "pg_db_role_setting") => "platform.marker-and-role",
                    (_, TenantRoutingSettings.PlatformDatabase, var query) when Has(query, "__EFMigrationsHistory") => "platform.history",
                    (_, TenantRoutingSettings.PlatformDatabase, var query) when Has(query, "RoutingTargets") => "platform.route",
                    (_, var tenant, var query) when IsTenant(tenant) && Has(query, "pg_db_role_setting") => "tenant.marker-and-role",
                    (_, var tenant, var query) when IsTenant(tenant) && Has(query, "__EFMigrationsHistory") => "tenant.history",
                    (_, var tenant, not null) when IsTenant(tenant) => "tenant.business-command",
                    _ => null
                };
                // Keep only aggregate timing values. SQL, database names and tags are never recorded.
                if (stage is not null) stages.GetOrAdd(stage, _ => new()).Enqueue(activity.Duration.TotalMilliseconds);
                if (stage == "platform.route" && Admission.Value is { } timing) timing.PlatformRouteDone = Stopwatch.GetTimestamp();
            }
        };
        ActivitySource.AddActivityListener(listener);
        return listener;

        static bool Has(string? sql, string text) => sql?.Contains(text, StringComparison.Ordinal) == true;
        static bool IsTenant(string? database) => database?.StartsWith("firma_randevu_mt_tenant_", StringComparison.Ordinal) == true;
    }

    private static Percentiles Summarize(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return new Percentiles(sorted.Length, At(0.50), At(0.95), At(0.99));

        double At(double percentile) => sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];
    }

    private static async Task<Proof> QueryAsync(int operation, TenantRequest scope, AppDbContext db, CancellationToken token)
    {
        var profile = "";
        switch (operation)
        {
            case 0:
                profile = await db.BusinessProfiles.Where(x => x.Id == 1).Select(x => x.Name).SingleAsync(token);
                break;
            case 1:
                _ = await db.ServiceDefinitions.Where(x => x.IsActive).Take(20).AsNoTracking().ToArrayAsync(token);
                break;
            case 2:
                _ = await db.StaffMembers.Where(x => x.IsActive).Take(20).AsNoTracking().ToArrayAsync(token);
                break;
            case 3 or 4:
                var end = Day.AddDays(operation == 3 ? 1 : 7);
                _ = await db.AppointmentTimeBlocks.Where(x => x.StartsAt >= Day && x.StartsAt < end)
                    .OrderBy(x => x.StartsAt).Take(100).AsNoTracking().ToArrayAsync(token);
                break;
            case 5:
                _ = await db.BookingPolicies.AsNoTracking().SingleAsync(token);
                _ = await db.BusinessOpeningDays.AsNoTracking().ToArrayAsync(token);
                _ = await db.AppointmentTimeBlocks.Where(x => x.OccupiedStartsAt < Day.AddDays(1) && x.OccupiedEndsAt > Day
                    && x.Status != "Cancelled").AsNoTracking().Select(x => x.StaffMemberId).Take(100).ToArrayAsync(token);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
        return new Proof(scope.Route.TenantId, profile);
    }

    private sealed record Target(string Slug, Guid Id, string Label);
    private sealed record ScaleTenant(string Slug, string Label, string Reference, Guid TenantId, string Database, string Role,
        string Password, string EndpointReference);
    private sealed record AdmissionTiming(long Entered)
    {
        public long PlatformRouteDone { get; set; }
    }
    private sealed record Proof(Guid TenantId, string Profile);
    private sealed record Sample(string Status, double ElapsedMs, int TargetIndex);
    private sealed record Percentiles(int Count, double P50, double P95, double P99);
    private sealed record RunSummary(string Name, DateTimeOffset WindowStartUtc, DateTimeOffset WindowEndUtc,
        int RegisteredTenants, int Seconds, int Rate, int Targeted, int Dispatched,
        int Completed, int Timeout, int Dropped, int WrongTenant, int Errors, double ErrorRatio, double P50, double P95, double P99,
        int PeakActiveTenants, int ReachedTenants, Dictionary<string, int> CompletedByTenant, Dictionary<string, int> Outcomes,
        Dictionary<string, Percentiles> TenantLatency, Dictionary<string, Percentiles> DatabaseStages);
}
