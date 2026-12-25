using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Server.Features.WhatsApp;
using Server.Tests.Support;
using Testcontainers.PostgreSql;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class MetaWhatsAppDiagnosticsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string PrivateData = "private-message +905000000042 synthetic-access-token";
    private const string SafeTrace = "A1synthetic_trace";
    private const string Number = "+905000000042";
    private static readonly CentralWhatsAppSender Sender = new("200", "300", "synthetic-signing-key", "synthetic-verify-token");
    private static CentralWhatsAppMessage Message => new(CentralWhatsAppPurpose.Reminder24h, Number,
        Appointment: new(Number, "Sentetik müşteri", "Sentetik işletme", "26.12.2026", "10:00", "", Guid.NewGuid(), "Sentetik hizmet"));

    [Theory]
    [InlineData(false, SafeTrace, false)]
    [InlineData(true, SafeTrace, true)]
    [InlineData(true, "not a valid trace\nLINE", false)]
    [InlineData(true, "+905000000042", false)]
    [InlineData(true, "905000000042", false)]
    [InlineData(true, null, false)]
    public async Task Http131037LogsAllowlistedFieldsAndKeepsTraceInOptInChannel(bool enabled, string? trace, bool traceLogged)
    {
        using var capture = new CaptureLog();
        using var factory = LoggerFactory.Create(settings => settings.SetMinimumLevel(LogLevel.Debug).AddProvider(capture));
        using var handler = new ReplyHandler(HttpStatusCode.BadRequest, JsonSerializer.Serialize(new
        {
            error = new
            {
                code = 131037,
                error_subcode = 123,
                message = PrivateData,
                fbtrace_id = trace,
                error_data = new { details = PrivateData }
            }
        }));
        using var http = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(http, Options(enabled), factory);
        var receipt = Guid.NewGuid();
        var result = await api.SendCentralUtilityAsync("v27.0", "synthetic-access-token", Sender, receipt, Message, Token);
        Assert.Equal("Failed", result.Outcome);
        Assert.Null(result.ProviderId);
        Assert.Equal(1, handler.Calls);
        var entry = Assert.Single(capture.Entries, x => x.Category == MetaWhatsAppDiagnostics.EventCategory);
        Assert.Equal(7102, entry.EventId);
        Assert.Contains($"CorrelationId={receipt}", entry.Text);
        Assert.Contains("HttpStatus=400 MetaCode=131037 MetaSubcode=123", entry.Text);
        Assert.Contains("onaylı görünen adı yok", entry.Text);
        Assert.DoesNotContain(SafeTrace, entry.Text);
        var traces = capture.Entries.Where(x => x.Category == MetaWhatsAppDiagnostics.SupportCategory).ToArray();
        if (traceLogged) Assert.Contains(SafeTrace, Assert.Single(traces).Text);
        else Assert.Empty(traces);
        AssertSafe(capture);
    }

    [Theory]
    [InlineData(429, "TemporaryFailure")]
    [InlineData(401, "InvalidToken")]
    [InlineData(403, "InvalidToken")]
    [InlineData(503, "Unknown")]
    [InlineData(400, "Failed")]
    public async Task MissingMetaErrorBodyPreservesHttpOutcome(int status, string outcome)
    {
        using var capture = new CaptureLog();
        using var factory = LoggerFactory.Create(settings => settings.AddProvider(capture));
        using var handler = new ReplyHandler((HttpStatusCode)status, "malformed " + PrivateData);
        using var http = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(http, Options(false), factory);
        Assert.Equal(outcome, (await api.SendCentralUtilityAsync("v27.0", "test-token", Sender, Guid.NewGuid(), Message, Token)).Outcome);
        Assert.Equal(1, handler.Calls);
        var entry = Assert.Single(capture.Entries);
        Assert.Equal(7102, entry.EventId);
        Assert.Contains($"HttpStatus={status}", entry.Text);
        Assert.Contains("hata kodu yok", entry.Text);
        AssertSafe(capture);
    }

    [Theory]
    [InlineData(429, "TemporaryFailure")]
    [InlineData(503, null)]
    public async Task UnreadableErrorBodyKeepsExistingOutcomeAndLogsOnlyStatus(int status, string? outcome)
    {
        using var capture = new CaptureLog();
        using var factory = LoggerFactory.Create(settings => settings.AddProvider(capture));
        using var handler = new BrokenBodyHandler((HttpStatusCode)status);
        using var http = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(http, Options(false), factory);

        var receipt = Guid.NewGuid();
        if (outcome is null)
        {
            var error = await Record.ExceptionAsync(() => api.SendCentralUtilityAsync("v27.0", "test-token", Sender, receipt, Message, Token));
            Assert.True(error is HttpRequestException or IOException);
        }
        else
            Assert.Equal(outcome, (await api.SendCentralUtilityAsync("v27.0", "test-token", Sender, receipt, Message, Token)).Outcome);

        var entry = Assert.Single(capture.Entries);
        Assert.Equal(7102, entry.EventId);
        Assert.Contains($"HttpStatus={status}", entry.Text);
        AssertSafe(capture);
    }

    [Fact]
    public async Task LocalRejectionDoesNotContactMetaOrLogMessageData()
    {
        using var capture = new CaptureLog();
        using var factory = LoggerFactory.Create(settings => settings.AddProvider(capture));
        using var handler = new ReplyHandler(HttpStatusCode.OK, "{}");
        using var http = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(http, Options(false), factory);
        var invalid = Message with { Appointment = null };
        Assert.Equal("Failed", (await api.SendCentralUtilityAsync("v27.0", "test-token", Sender, Guid.NewGuid(), invalid, Token)).Outcome);
        Assert.Equal(0, handler.Calls);
        Assert.Equal(7100, Assert.Single(capture.Entries).EventId);
        AssertSafe(capture);
    }

    [Fact]
    public async Task SignedFailureLogsOnlyNewMatchingJobAfterPersistence()
    {
        using var capture = new CaptureLog();
        var run = Guid.NewGuid().ToString("N");
        var database = IdentityTestEnvironment.MtPostgres().WithTmpfsMount("/var/lib/postgresql")
            .WithLabel("tr.firmarandevu.whatsapp-test", run).WithDatabase("p02_recovery").WithUsername("postgres")
            .WithPassword(Guid.NewGuid().ToString("N")).WithCommand("-c", $"app.meta_diagnostics_run={run}").Build();
        await using var f = new WhatsAppReminderTests.Fixture(new BookingTestFixture.Fixture(database)
        {
            AccessEnabled = true,
            VerifyDatabaseBeforeMigration = db => VerifyFixture(db, run)
        });
        await f.Start();
        f.Base.App = f.Base.App.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(capture)));
        using var owner = await f.Owner();
        await f.Connect(owner);
        await f.Enable(owner);
        await f.Book(owner);
        await f.Due();
        await f.Work();
        var job = Assert.Single(f.Meta.Sent).CorrelationId;
        object[] errors = [new { code = 131026, title = PrivateData, fbtrace_id = SafeTrace, error_data = new { details = PrivateData } }];
        using var unsigned = await f.Webhook(job, "failed", signed: false, errors: errors);
        using var foreignWaba = await f.Webhook(job, "failed", waba: "999", errors: errors);
        using var foreignPhone = await f.Webhook(job, "failed", phone: "999", errors: errors);
        using var foreignProvider = await f.Webhook(job, "failed", providerId: "wamid.foreign", errors: errors);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        Assert.All(new[] { foreignWaba, foreignPhone, foreignProvider }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Empty(capture.Entries);
        using var matched = await f.Webhook(job, "failed", errors: errors);
        using var duplicate = await f.Webhook(job, "failed", errors: errors);
        Assert.Equal(HttpStatusCode.OK, matched.StatusCode);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        var log = Assert.Single(capture.Entries);
        Assert.Equal(7103, log.EventId);
        Assert.Contains($"CorrelationId={job}", log.Text);
        Assert.Contains("MetaCode=131026", log.Text);
        Assert.DoesNotContain(SafeTrace, log.Text);
        await using var db = f.Base.Db();
        Assert.Equal("Failed", (await db.WhatsAppJobs.SingleAsync(x => x.Id == job, Token)).Status);
        Assert.Single(await db.WhatsAppDeliveryEvents.ToArrayAsync(Token));
        AssertSafe(capture);
    }

    private static async Task VerifyFixture(PostgreSqlContainer database, string run)
    {
        var processInfo = new ProcessStartInfo("docker") { UseShellExecute = false, RedirectStandardOutput = true };
        var dockerAddress = OperatingSystem.IsWindows() ? new[] { "--context", "desktop-linux" } : ["--host", "unix:///var/run/docker.sock"];
        foreach (var argument in dockerAddress.Concat(["inspect", "--type", "container", "--format",
            """{{index .Config.Labels "tr.firmarandevu.whatsapp-test"}}|{{.HostConfig.AutoRemove}}|{{json .Mounts}}|{{json .NetworkSettings.Ports}}""", database.Id]))
            processInfo.ArgumentList.Add(argument);
        using var process = Process.Start(processInfo)!;
        var fields = (await process.StandardOutput.ReadToEndAsync(Token)).Trim().Split('|');
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        Assert.Equal(4, fields.Length);
        Assert.Equal(run, fields[0]);
        Assert.Equal("true", fields[1]);
        using var mounts = JsonDocument.Parse(fields[2]);
        var mount = Assert.Single(mounts.RootElement.EnumerateArray());
        Assert.Equal("tmpfs", mount.GetProperty("Type").GetString());
        Assert.Equal("/var/lib/postgresql", mount.GetProperty("Destination").GetString());
        using var ports = JsonDocument.Parse(fields[3]);
        var binding = Assert.Single(ports.RootElement.GetProperty("5432/tcp").EnumerateArray());
        Assert.Equal("127.0.0.1", binding.GetProperty("HostIp").GetString());
        Assert.Equal(database.GetMappedPublicPort(5432).ToString(), binding.GetProperty("HostPort").GetString());
        var marker = await database.ExecAsync(["psql", "-X", "-U", "postgres", "-d", "p02_recovery", "-Atc",
            "SELECT current_setting('app.meta_diagnostics_run');"], Token);
        Assert.Equal(0, marker.ExitCode);
        Assert.Equal(run, marker.Stdout.Trim());
        Assert.Equal(database.GetMappedPublicPort(5432), new Npgsql.NpgsqlConnectionStringBuilder(database.GetConnectionString()).Port);
    }

    private static WhatsAppOptions Options(bool enabled) => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["WhatsApp:SupportTraceLoggingEnabled"] = enabled.ToString() }).Build());

    private static void AssertSafe(CaptureLog capture)
    {
        var logs = string.Join('\n', capture.Entries.Select(entry => entry.Text));
        Assert.DoesNotContain("private-message", logs);
        Assert.DoesNotContain(Number.TrimStart('+'), logs);
        Assert.DoesNotContain("synthetic-access-token", logs);
        Assert.DoesNotContain("wamid.synthetic", logs);
    }

    private sealed class ReplyHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("https://graph.facebook.com/v27.0/300/messages", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private sealed class BrokenBodyHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new BrokenContent() });

        private sealed class BrokenContent : HttpContent
        {
            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
                Task.FromException(new IOException(PrivateData));

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }
    }

    private sealed class CaptureLog : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, int EventId, string Text)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Entries);
        public void Dispose() { }

        private sealed class Logger(string category, ConcurrentQueue<(string, int, string)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => category is MetaWhatsAppDiagnostics.EventCategory or MetaWhatsAppDiagnostics.SupportCategory;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel)) entries.Enqueue((category, eventId.Id, formatter(state, exception)));
            }
        }
    }
}
