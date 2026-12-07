using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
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
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantHttpMaintenanceTests
{
    private static readonly AsyncLocal<string?> RequestKind = new();

    [Fact(Explicit = true)]
    public async Task QueuedHttpRequestAndReopenedConnectionsRespectRealMaintenance()
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(85));
        var token = deadline.Token;
        var fixture = JsonSerializer.Deserialize<Fixture>(Environment.GetEnvironmentVariable("FIRMA_MT08B_HTTP_FIXTURE")
            ?? throw new InvalidOperationException("MT08B fixture runner required."))!;
        if (!Guid.TryParseExact(fixture.Run, "N", out var run) || run == Guid.Empty || fixture.Run != run.ToString("N"))
            throw new InvalidOperationException("MT08B HTTP acceptance requires a disposable run.");
        var repository = OperatorTestEnvironment.RepoRoot();
        var root = Path.Combine(repository, ".local", $"mt05a-{fixture.Run}");
        ProvisionedTenantCredential.CheckPrivateDirectory(root);
        var settings = TenantRoutingHost.LoadLocal(root);
        var postgres = new MtTemporaryPostgres(fixture.Run, fixture.Container, fixture.ImageId, fixture.PgPort);
        await postgres.VerifyAsync(settings.Platform, token);
        Assert.Equal(fixture.Run, await postgres.ExecuteSqlAsync("postgres", "SELECT current_setting('app.mt05c_fixture', true);", token));
        var cookie = await Console.In.ReadLineAsync(token);
        Assert.True(!string.IsNullOrEmpty(cookie), "Synthetic MFA cookie required.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticIdentity" });
        builder.Logging.ClearProviders();
        TenantRoutingHost.Add(builder, settings);
        builder.AddTenantApplicationIdentity(settings, Path.Combine(root, ".local", "mt", "mt04b", "keys"));
        await using var app = builder.Build();
        var handlers = new ConcurrentDictionary<string, int>();
        using var audit = new CommandAudit();
        app.Use(async (http, next) =>
        {
            RequestKind.Value = http.Request.Path.Value?.Split('/').Last();
            try { await next(http); }
            finally { RequestKind.Value = null; }
        });
        TenantRoutingHost.Map(app, tenantIdentity: true);

        var holders = new[] { "writer", "cancel-held", "reopen-closed", "reopen-stale" };
        var entered = holders.ToDictionary(kind => kind, _ => Signal());
        var release = holders.ToDictionary(kind => kind, _ => Signal());
        var disconnected = new Dictionary<string, TaskCompletionSource>
        {
            ["reopen-closed"] = Signal(),
            ["reopen-stale"] = Signal(),
        };
        var detach = Signal();
        var reopenRejections = new ConcurrentDictionary<string, string>();
        var panel = app.MapTenantSurface(TenantSurface.Panel);
        panel.MapGet("/api/mt08b-proof/{kind}", async (string kind, TenantRequest scope, AppDbContext db, CancellationToken aborted) =>
        {
            Assert.Equal(fixture.Target, scope.Route.TenantId);
            handlers.AddOrUpdate(kind, 1, (_, count) => count + 1);
            if (kind == "writer")
            {
                await using var transaction = await db.Database.BeginTransactionAsync(aborted);
                var profile = await db.BusinessProfiles.SingleAsync(row => row.Id == 1, aborted);
                profile.Name = "MT08B HTTP committed";
                await db.SaveChangesAsync(aborted);
                entered[kind].SetResult();
                await release[kind].Task.WaitAsync(aborted);
                await transaction.CommitAsync(aborted);
            }
            else if (disconnected.TryGetValue(kind, out var closed))
            {
                entered[kind].SetResult();
                await detach.Task.WaitAsync(aborted);
                await db.Database.GetDbConnection().CloseAsync();
                closed.SetResult();
                await release[kind].Task.WaitAsync(aborted);
                try { await db.Database.OpenConnectionAsync(aborted); }
                catch (Exception error)
                {
                    Assert.Equal(ConnectionState.Closed, db.Database.GetDbConnection().State);
                    // EF/Npgsql can wrap a connection error in its execution strategy.
                    var cause = error.GetBaseException();
                    reopenRejections[kind] = cause is PostgresException postgres ? postgres.SqlState : cause.GetType().Name;
                    throw;
                }
                throw new InvalidOperationException("Old request reopened its database.");
            }
            else if (kind == "cancel-held")
            {
                entered[kind].SetResult();
                await release[kind].Task.WaitAsync(aborted);
            }
            else if (kind == "fresh")
            {
                return Results.Ok(new Fresh(scope.Route.Revision,
                    await db.BusinessProfiles.Where(row => row.Id == 1).Select(row => row.Name).SingleAsync(aborted)));
            }
            else
            {
                // Any unexpected admission would reach a real EF query, captured by the test audit.
                await db.BusinessProfiles.AsNoTracking().SingleAsync(row => row.Id == 1, aborted);
            }
            return Results.NoContent();
        });
        await app.StartAsync(token);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(Assert.Single(app.Urls))
        };

        var resolver = app.Services.GetRequiredService<TenantResolver>();
        var global = Field<SemaphoreSlim>(resolver, "requests");
        var slots = Field<TenantResources<ConcurrencyLimiter>>(resolver, "tenantSlots").For(fixture.Target);
        long Available() => slots.GetStatistics()!.CurrentAvailablePermits;
        long QueueCount() => slots.GetStatistics()!.CurrentQueuedCount;
        bool Queued() => QueueCount() > 0;
        async Task<HttpResponseMessage> Send(string path, CancellationToken cancellation, string? cookieHeader = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Host = $"panel.firma.test:{client.BaseAddress.Port}";
            if (cookieHeader is not null) request.Headers.Add("Cookie", cookieHeader);
            return await client.SendAsync(request, cancellation);
        }
        string ProofPath(string kind) => $"/isletme/{fixture.Slug}/api/mt08b-proof/{kind}";
        async Task VerifySideSession()
        {
            using var side = await Send($"/isletme/{fixture.SideSlug}/api/auth/me", token, cookie);
            Assert.Equal(HttpStatusCode.OK, side.StatusCode);
            var account = await side.Content.ReadFromJsonAsync<JsonElement>(token);
            Assert.Equal(fixture.SideEmail, account.GetProperty("email").GetString());
            Assert.True(account.GetProperty("ownerAccess").GetBoolean());
        }

        var process = new ProcessStartInfo("python")
        {
            WorkingDirectory = repository,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-B", Path.Combine(repository, "tests", "Deployment", "mt08b_http_fixture.py"),
                                   fixture.Container, fixture.Target.ToString("D"), fixture.Slug, fixture.Operation.ToString("D") })
            process.ArgumentList.Add(arg);
        using var maintenance = Process.Start(process)!;
        var diagnostics = maintenance.StandardError.ReadToEndAsync(token);
        async Task<string> ReadCheckpoint()
        {
            var value = await maintenance.StandardOutput.ReadLineAsync(token);
            Assert.True(value is not null, value is null ? await diagnostics : null);
            return value!;
        }

        try
        {
            var ready = await ReadCheckpoint();
            Assert.StartsWith("ready ", ready, StringComparison.Ordinal);
            var revision = long.Parse(ready["ready ".Length..], System.Globalization.CultureInfo.InvariantCulture);
            await VerifySideSession();
            using var cancelHolder = CancellationTokenSource.CreateLinkedTokenSource(token);
            var running = holders.ToDictionary(kind => kind,
                kind => Send(ProofPath(kind), kind == "cancel-held" ? cancelHolder.Token : token));
            await Task.WhenAll(entered.Values.Select(signal => signal.Task)).WaitAsync(token);
            Assert.Equal(0, Available());
            Assert.Equal(4, global.CurrentCount);

            using var cancelWaiting = CancellationTokenSource.CreateLinkedTokenSource(token);
            var cancelled = Send(ProofPath("cancel-queued"), cancelWaiting.Token);
            await Until(() => Queued() && global.CurrentCount == 4, token);
            cancelWaiting.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            await Until(() => !Queued() && global.CurrentCount == 4, token);

            var queuedAt = Stopwatch.GetTimestamp();
            var queued = Send(ProofPath("stale-queued"), token);
            await Until(() => Queued() && global.CurrentCount == 4, token);
            using (var cancelExtra = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var extra = Enumerable.Range(0, 3)
                    .Select(_ => Send(ProofPath("extra-queued"), cancelExtra.Token)).ToArray();
                await Until(() => QueueCount() == 4 && global.CurrentCount == 4, token);
                using var overflow = await Send(ProofPath("overflow"), token);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, overflow.StatusCode);
                Assert.False(handlers.ContainsKey("overflow"));
                await VerifySideSession();
                cancelExtra.Cancel();
                foreach (var request in extra)
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
                await Until(() => QueueCount() == 1 && global.CurrentCount == 4, token);
            }
            Assert.False(queued.IsCompleted);
            await maintenance.StandardInput.WriteLineAsync("close");
            Assert.Equal("closed", await ReadCheckpoint());
            Assert.True(Queued());
            Assert.Equal(0, Available());
            using var refused = await Send(ProofPath("maintenance-new"), token);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            await VerifySideSession();

            cancelHolder.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running["cancel-held"]);
            using var stale = await queued.WaitAsync(token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, stale.StatusCode);
            Assert.True(Stopwatch.GetElapsedTime(queuedAt) < TimeSpan.FromSeconds(8), "Admission returned before its timeout.");

            detach.SetResult();
            await Task.WhenAll(disconnected.Values.Select(signal => signal.Task)).WaitAsync(token);
            release["reopen-closed"].SetResult();
            using var closedReopen = await running["reopen-closed"];
            Assert.Equal(HttpStatusCode.ServiceUnavailable, closedReopen.StatusCode);
            Assert.Equal(PostgresErrorCodes.TooManyConnections, reopenRejections.GetValueOrDefault("reopen-closed"));
            release["writer"].SetResult();
            using var committed = await running["writer"];
            Assert.Equal(HttpStatusCode.NoContent, committed.StatusCode);
            var drained = await ReadCheckpoint();
            Assert.Matches("^drained [a-f0-9]{64}$", drained);
            Assert.Equal(3, Available());
            Assert.Equal(7, global.CurrentCount);

            await maintenance.StandardInput.WriteLineAsync("reopen");
            Assert.Equal($"reopened {revision + 2}", await ReadCheckpoint());
            release["reopen-stale"].SetResult();
            using var staleReopen = await running["reopen-stale"];
            Assert.Equal(HttpStatusCode.ServiceUnavailable, staleReopen.StatusCode);
            Assert.Equal(nameof(TenantTargetException), reopenRejections.GetValueOrDefault("reopen-stale"));
            using var fresh = await Send(ProofPath("fresh"), token);
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
            Assert.Equal(new Fresh(revision + 2, "MT08B HTTP committed"), await fresh.Content.ReadFromJsonAsync<Fresh>(token));
            await VerifySideSession();

            foreach (var denied in new[] { "cancel-queued", "stale-queued", "maintenance-new" })
            {
                Assert.False(handlers.ContainsKey(denied), denied);
                Assert.Equal(0, audit.Count(denied));
            }
            foreach (var reopen in disconnected.Keys) Assert.Equal(0, audit.Count(reopen));
            Assert.True(audit.Count("writer") >= 2);
            Assert.True(audit.Count("fresh") >= 1);
            Assert.True(audit.Count("me") >= 3);
            await Until(() => Available() == 4 && global.CurrentCount == 8 && !Queued(), token);
            await maintenance.StandardInput.WriteLineAsync("verify");
            Assert.Equal("clean", await ReadCheckpoint());
            await maintenance.WaitForExitAsync(token);
            Assert.Equal(0, maintenance.ExitCode);
            TestContext.Current.SendDiagnosticMessage("MT08B HTTP: 4 holders, queued stale 503, new 404, zero denied handlers/EF, writer committed, 2 reopen denials, MFA and clean drain.");
        }
        finally
        {
            if (!maintenance.HasExited) maintenance.Kill(entireProcessTree: true);
            detach.TrySetCanceled(token);
            foreach (var signal in release.Values) signal.TrySetCanceled(token);
        }
    }

    private static T Field<T>(object instance, string name) =>
        (T)(instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance)
            ?? throw new InvalidOperationException($"Missing test observation field {name}."));

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task Until(Func<bool> condition, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(4), "Expected HTTP slot state was not reached.");
            await Task.Delay(15, token);
        }
    }

    private sealed record Fixture(string Run, string Container, string ImageId, int PgPort, Guid Target, string Slug, Guid Operation,
        string SideSlug, string SideEmail);
    private sealed record Fresh(long Revision, string Name);

    private sealed class CommandAudit : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly ConcurrentDictionary<string, int> counts = new();
        private readonly ConcurrentBag<IDisposable> subscriptions = [];
        private readonly IDisposable all;

        public CommandAudit() => all = DiagnosticListener.AllListeners.Subscribe(this);
        public int Count(string kind) => counts.GetValueOrDefault(kind);

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
                subscriptions.Add(listener.Subscribe(this, name => name == RelationalEventId.CommandExecuting.Name));
        }

        public void OnNext(KeyValuePair<string, object?> item)
        {
            if (item.Value is CommandEventData && RequestKind.Value is { } kind)
                counts.AddOrUpdate(kind, 1, (_, count) => count + 1);
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose()
        {
            all.Dispose();
            foreach (var subscription in subscriptions) subscription.Dispose();
        }
    }
}
