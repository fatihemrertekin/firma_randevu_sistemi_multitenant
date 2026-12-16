using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Server.Features.Identity;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.TestAccounts;
using static Server.Tests.Support.AuthenticationTestSupport;
using static Server.Tests.Support.IdentityTestEnvironment;
using static Server.Tests.Support.EmailTestSupport;
using static Server.Tests.Support.PasswordTestSupport;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class IdentitySmtpTests
{
    private static Dictionary<string, string?> SmtpSettings() => new()
    {
        ["IdentityEmail:Mode"] = "Smtp",
        ["IdentityEmail:Smtp:Host"] = "localhost",
        ["IdentityEmail:Smtp:Port"] = "587",
        ["IdentityEmail:Smtp:Username"] = "sender@example.test",
        ["IdentityEmail:Smtp:Password"] = "synthetic-smtp-password",
        ["IdentityEmail:Smtp:FromAddress"] = "sender@example.test",
        ["IdentityEmail:Smtp:DailyLimit"] = "3",
        ["IdentityEmail:PublicOrigin"] = "http://localhost:8081",
        ["IdentityEmail:Smtp:AllowedRecipients:0"] = Email,
        ["OwnerPasswordReset:Enabled"] = "true",
        ["Auth:InstanceId"] = RecoveryInstance
    };

    private sealed class SmtpCapture : IIdentityEmailTransport
    {
        public List<(string Recipient, string Body, string MessageId)> Messages { get; } = [];
        public Func<IdentityEmailDeliveryException>? DeliveryFailure { get; set; }
        public bool Timeout { get; set; }
        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken, CancellationToken deadline = default)
        {
            lock (Messages) Messages.Add((message.To.Mailboxes.Single().Address,
                Assert.IsType<string>(message.TextBody), Assert.IsType<string>(message.MessageId)));
            if (Timeout) throw new OperationCanceledException("synthetic timeout");
            if (DeliveryFailure is not null) throw DeliveryFailure();
            return Task.CompletedTask;
        }
    }

    private sealed class SmtpLog : ILogger<SmtpIdentityEmailTransport>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Assert.Equal(LogLevel.Warning, logLevel);
            Assert.Null(exception);
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class LoopbackSmtpTransport(IdentityEmailOptions options, SmtpLog log, X509Certificate2 certificate)
        : SmtpIdentityEmailTransport(options, log)
    {
        protected override SmtpClient CreateClient()
        {
            var client = base.CreateClient();
            client.ServerCertificateValidationCallback = (_, remote, _, errors) =>
                remote?.GetCertHashString() == certificate.GetCertHashString() &&
                (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None;
            return client;
        }
    }

    private static IdentityEmailOptions LoopbackOptions(TcpListener listener)
    {
        var settings = SmtpSettings();
        settings["IdentityEmail:Smtp:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        return new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment { EnvironmentName = "Development" });
    }

    private sealed class UnixSmtpTransport(IdentityEmailOptions options, SmtpLog log, string path, X509Certificate2 certificate)
        : SmtpIdentityEmailTransport(options, log, path)
    {
        protected override SmtpClient CreateClient()
        {
            var client = base.CreateClient();
            client.ServerCertificateValidationCallback = (_, remote, _, errors) =>
                remote?.GetCertHashString() == certificate.GetCertHashString() &&
                (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == SslPolicyErrors.None;
            return client;
        }
    }

    private sealed class SocketFileCleanup(string path) : IDisposable
    {
        public void Dispose() => File.Delete(path);
    }

    [Fact]
    public async Task MissingUnixSocketNeverFallsBackToTcp()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var path = Path.Combine(Path.GetTempPath(), $"fr-absent-{Guid.NewGuid():N}.sock");
        var sender = new SmtpIdentityEmailTransport(LoopbackOptions(listener), new SmtpLog(), path);
        using var message = new MimeMessage();
        var error = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() =>
            sender.SendAsync(message, TestContext.Current.CancellationToken));
        Assert.True(error.Retryable);
        Assert.False(error.DeliveryUncertain);
        Assert.False(listener.Pending());
    }

    private static X509Certificate2 CreateLoopbackCertificate(string name = "localhost")
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
        // Windows Schannel needs an imported private key for the synthetic TLS server.
        var storage = OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet;
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null, storage);
    }

    private static WebApplicationFactory<Program> SmtpApp(RecoverySeed seed, SmtpCapture transport,
        Dictionary<string, string?>? settings = null) => seed.App.WithWebHostBuilder(builder =>
    {
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings ?? SmtpSettings()));
        builder.ConfigureServices(services =>
        {
            foreach (var descriptor in services.Where(entry => entry.ServiceType == typeof(IHostedService) &&
                entry.ImplementationType == typeof(OwnerResetDeliveryWorker)).ToArray()) services.Remove(descriptor);
            services.AddSingleton<IIdentityEmailTransport>(transport);
        });
    });

    [Theory]
    [InlineData("IdentityEmail:Smtp:Host", "")]
    [InlineData("IdentityEmail:Smtp:Host", "bad\r\nhost")]
    [InlineData("IdentityEmail:Smtp:Port", "0")]
    [InlineData("IdentityEmail:Smtp:Port", "65536")]
    [InlineData("IdentityEmail:Smtp:Password", "")]
    [InlineData("IdentityEmail:Smtp:Username", "")]
    [InlineData("IdentityEmail:Smtp:FromAddress", "")]
    [InlineData("IdentityEmail:Smtp:FromAddress", "sender@example.test\r\nBcc: other@example.test")]
    [InlineData("IdentityEmail:Smtp:DailyLimit", "0")]
    [InlineData("IdentityEmail:Smtp:DailyLimit", "501")]
    [InlineData("IdentityEmail:Smtp:AllowedRecipients:0", "bad address")]
    [InlineData("IdentityEmail:PublicOrigin", "http://remote.example.test")]
    [InlineData("IdentityEmail:PublicOrigin", "https://example.test/?token=bad")]
    [InlineData("IdentityEmail:PublicOrigin", "https://user:pass@example.test/")]
    [InlineData("RecoveryEmail:LocalPickupDirectory", "/private-mail")]
    [InlineData("Auth:InstanceId", "")]
    public void SmtpRejectsUnsafeConfigurationWithoutExposingSecrets(string key, string value)
    {
        var settings = SmtpSettings(); settings[key] = value;
        var error = Assert.Throws<InvalidOperationException>(() => new IdentityEmailOptions(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new EmailEnvironment { EnvironmentName = "Development" }));
        Assert.DoesNotContain("synthetic-smtp-password", error.ToString());
    }

    [Fact]
    public void SmtpRequiresExplicitDevelopmentRecipientsAndHttpsInProduction()
    {
        var settings = SmtpSettings();
        settings.Remove("IdentityEmail:Smtp:AllowedRecipients:0");
        Assert.Throws<InvalidOperationException>(() => new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment { EnvironmentName = "Development" }));
        Assert.Throws<InvalidOperationException>(() => new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment()));
        settings["IdentityEmail:PublicOrigin"] = "https://salon.example.test";
        var options = new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new EmailEnvironment());
        Assert.True(options.CanDeliver("owner@gmail.com"));
        Assert.True(options.CanDeliver("owner@hotmail.com"));
        Assert.True(options.CanDeliver("info@firmaadi.com"));
        Assert.False(options.CanDeliver("owner@example.test\r\nBcc: other@example.test"));
        Assert.False(options.CanDeliver("Someone <owner@example.test>"));
        Assert.False(options.CanDeliver("invalid"));
    }

    [Fact]
    public async Task SmtpResetUsesConfiguredOriginAndPreservesPrivacyMfaAndSessionRevocation()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(TestContext.Current.CancellationToken);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var original = seed.App;
        using var disabledClient = original.CreateClient();
        using var disabled = await disabledClient.GetAsync("/api/auth/password-reset-options", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.Contains("\"available\":false", await disabled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var transport = new SmtpCapture();
        var settings = SmtpSettings();
        settings["IdentityEmail:PublicOrigin"] = "https://firmarandevu.com";
        await using var app = SmtpApp(seed, transport, settings);
        await VerifyForSelfResetAsync(app, seed.OwnerId);
        using var active = await InviteOwnerAsync(seed with { App = app });
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Host", "attacker.example.test");
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "http");
        using var unknown = await AskSelfResetAsync(client, "unknown@example.test");
        using var known = await AskSelfResetAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(unknown.StatusCode, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await known.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        await ProcessSelfResetAsync(app);
        var message = Assert.Single(transport.Messages);
        Assert.DoesNotContain("attacker.example.test", message.Body);
        Assert.DoesNotContain("synthetic-smtp-password", message.Body);
        var link = new Uri(Assert.Single(message.Body.Split('\n'), line => line.StartsWith("https://", StringComparison.Ordinal)));
        Assert.Equal("https://firmarandevu.com/", link.GetLeftPart(UriPartial.Path));
        Assert.Empty(link.Query);
        var token = Uri.UnescapeDataString(link.Fragment["#reset-owner-password=".Length..]);
        using var reset = await ResetAsync(client, token);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var replay = await ResetAsync(client, token);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var oldSession = await active.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, oldSession.StatusCode);
        using var login = await PostAsync(client, "/api/auth/login", new { email = Email, password = NewPassword }, await GetCsrfAsync(client));
        Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
        await CompleteMfaAsync(client, seed.Key);
        using var authenticated = await client.GetAsync("/api/auth/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, authenticated.StatusCode);
    }

    [Fact]
    public async Task SmtpResetRequestLimitsUnknownAddressesWithoutSendingMail()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(TestContext.Current.CancellationToken);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var original = seed.App;
        var transport = new SmtpCapture();
        await using var app = SmtpApp(seed, transport);
        using var client = app.CreateClient();
        for (var attempt = 0; attempt < 11; attempt++)
        {
            using var response = await AskSelfResetAsync(client, $"unknown-{attempt}@example.test");
            Assert.Equal(attempt < 10 ? HttpStatusCode.Accepted : HttpStatusCode.TooManyRequests, response.StatusCode);
            if (attempt == 10) Assert.NotNull(response.Headers.RetryAfter);
        }
        Assert.Empty(transport.Messages);
        using var scope = app.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().OwnerSelfServiceResets.AnyAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SmtpConnectionFailureIsRetryableAndLogsNoCredentialsRecipientOrToken()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var settings = SmtpSettings();
        settings["IdentityEmail:Smtp:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        listener.Stop();
        var log = new SmtpLog();
        var sender = new SmtpIdentityEmailTransport(new IdentityEmailOptions(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment { EnvironmentName = "Development" }), log);
        using var message = new MimeMessage();
        message.To.Add(MailboxAddress.Parse(Email));
        message.Body = new TextPart("plain") { Text = "synthetic-reset-token" };
        var failure = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => sender.SendAsync(message, TestContext.Current.CancellationToken));
        Assert.True(failure.Retryable);
        var entry = Assert.Single(log.Messages);
        Assert.Contains("SMTP", entry);
        foreach (var secret in new[] { "synthetic-smtp-password", "sender@example.test", Email, "synthetic-reset-token" })
        {
            Assert.DoesNotContain(secret, entry);
            Assert.DoesNotContain(secret, failure.ToString());
        }
    }

    [Fact]
    public async Task SmtpQuotaIsAtomicPersistsAcrossRestartAndChangesDayWithoutSavingSecrets()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(TestContext.Current.CancellationToken);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var original = seed.App;
        var transport = new SmtpCapture();
        var settings = SmtpSettings();
        await using var app = SmtpApp(seed, transport, settings);
        var sender = app.Services.GetRequiredService<IOwnerPasswordResetDelivery>();
        var grant = Guid.NewGuid();
        async Task<bool> SendAsync()
        {
            try { await sender.DeliverAsync(Email, "synthetic-proof", DateTimeOffset.UtcNow.AddMinutes(30), grant, TestContext.Current.CancellationToken); return true; }
            catch (IdentityEmailDeliveryException failure) { Assert.False(failure.Retryable); return false; }
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => SendAsync()));
        Assert.Equal(3, results.Count(result => result));
        Assert.Equal(3, transport.Messages.Count);
        Assert.Single(transport.Messages.Select(message => message.MessageId).Distinct());
        Assert.All(transport.Messages, message =>
        {
            Assert.Equal(Email, message.Recipient);
            Assert.Contains("http://localhost:8081/#reset-owner-password=synthetic-proof", message.Body);
            Assert.Contains("İki aşamalı girişiniz korunur", message.Body);
            Assert.DoesNotContain("synthetic-smtp-password", message.Body);
        });
        await using var restarted = SmtpApp(seed, transport, settings);
        var cap = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => restarted.Services.GetRequiredService<IOwnerEmailVerificationDelivery>()
            .DeliverAsync(Email, "synthetic-email-proof", DateTimeOffset.UtcNow.AddMinutes(30), TestContext.Current.CancellationToken));
        Assert.False(cap.Retryable);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quota = await db.IdentityEmailQuotas.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, quota.Attempts);
        // Yesterday's bucket cannot consume today's quota. No test-only clock bypass in the sender.
        await db.IdentityEmailQuotas.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        db.IdentityEmailQuotas.Add(new IdentityEmailQuota { Day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), Attempts = 500 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await restarted.Services.GetRequiredService<IOwnerEmailVerificationDelivery>().DeliverAsync(Email, "synthetic-email-proof",
            DateTimeOffset.UtcNow.AddMinutes(30), TestContext.Current.CancellationToken);
        Assert.Contains("verify-owner-email=synthetic-email-proof", transport.Messages[^1].Body);
        Assert.Equal(2, await db.IdentityEmailQuotas.CountAsync(TestContext.Current.CancellationToken));
        await AssertOriginalStateAsync(app, seed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SmtpWorkerRetriesTransientErrorsButTerminatesPermanentErrors(bool retryable)
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(TestContext.Current.CancellationToken);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var original = seed.App;
        var transport = new SmtpCapture { DeliveryFailure = () => new IdentityEmailDeliveryException(retryable) };
        await using var app = SmtpApp(seed, transport);
        await VerifyForSelfResetAsync(app, seed.OwnerId);
        using var client = app.CreateClient();
        using var options = await client.GetAsync("/api/auth/password-reset-options", TestContext.Current.CancellationToken);
        Assert.Contains("true", await options.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var requested = await AskSelfResetAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        await ProcessSelfResetAsync(app);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await db.OwnerSelfServiceResets.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(retryable ? "Pending" : "Failed", job.Status);
        Assert.Equal(retryable, job.ProtectedPayload is not null);
        Assert.Equal(1, (await db.IdentityEmailQuotas.SingleAsync(TestContext.Current.CancellationToken)).Attempts);
        await ProcessSelfResetAsync(app);
        Assert.Single(transport.Messages);
        if (retryable)
        {
            await db.OwnerSelfServiceResets.ExecuteUpdateAsync(setters => setters.SetProperty(entry => entry.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)),
                TestContext.Current.CancellationToken);
            transport.DeliveryFailure = null;
            await ProcessSelfResetAsync(app);
            db.ChangeTracker.Clear();
            job = await db.OwnerSelfServiceResets.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Equal("Delivered", job.Status);
            Assert.Null(job.ProtectedPayload);
            Assert.Equal(transport.Messages[0].MessageId, transport.Messages[1].MessageId);
        }
        await AssertOriginalStateAsync(app, seed);
    }

    [Fact]
    public async Task UncertainResetDeliveryIsNotRetriedAndTheLinkStillWorksOnceAfterShutdown()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var database = RecoveryDatabase();
        await database.StartAsync(cancellation);
        var clock = new ResetClock();
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), clock);
        await using var original = seed.App;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var transport = new SmtpCapture
        {
            DeliveryFailure = () =>
            {
                stopping.Cancel();
                return new IdentityEmailDeliveryException(false, deliveryUncertain: true);
            }
        };
        await using var app = SmtpApp(seed, transport);
        await VerifyForSelfResetAsync(app, seed.OwnerId);
        using var client = app.CreateClient();
        using var requested = await AskSelfResetAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        using (var worker = ActivatorUtilities.CreateInstance<OwnerResetDeliveryWorker>(app.Services))
            await worker.ProcessOneAsync(stopping.Token);

        clock.Advance(TimeSpan.FromSeconds(31));
        await ProcessSelfResetAsync(app);
        var message = Assert.Single(transport.Messages);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var job = await db.OwnerSelfServiceResets.SingleAsync(cancellation);
        Assert.Equal("Uncertain", job.Status);
        Assert.Null(job.ProtectedPayload);
        Assert.Null(job.LeaseId);
        Assert.Null(job.LeaseUntil);
        Assert.Equal(1, job.Attempts);
        Assert.Equal(1, (await db.IdentityEmailQuotas.SingleAsync(cancellation)).Attempts);

        var link = new Uri(Assert.Single(message.Body.Split('\n'), line => line.StartsWith("http://", StringComparison.Ordinal)));
        var token = Uri.UnescapeDataString(link.Fragment["#reset-owner-password=".Length..]);
        using var reset = await ResetAsync(client, token);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var replay = await ResetAsync(client, token);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var login = await PostAsync(client, "/api/auth/login", new { email = Email, password = NewPassword }, await GetCsrfAsync(client));
        Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SmtpDistinguishesCallerCancellationFromItsDeadline(bool elapsedDeadline, bool duringTls)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(guard.Token);
        using var deadline = new CancellationTokenSource();
        var log = new SmtpLog();
        var sender = new SmtpIdentityEmailTransport(LoopbackOptions(listener), log);
        using var message = new MimeMessage();
        var sending = sender.SendAsync(message, caller.Token, deadline.Token);
        using var connection = await listener.AcceptTcpClientAsync(guard.Token);
        await using var stream = connection.GetStream();
        if (duringTls)
        {
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost synthetic SMTP");
            Assert.StartsWith("EHLO ", await reader.ReadLineAsync(guard.Token));
            await writer.WriteLineAsync("250-localhost\r\n250 STARTTLS");
            Assert.Equal("STARTTLS", await reader.ReadLineAsync(guard.Token));
            await writer.WriteLineAsync("220 Begin TLS");
            Assert.Equal(1, await stream.ReadAsync(new byte[1], guard.Token));
        }
        if (elapsedDeadline) deadline.Cancel(); else caller.Cancel();

        if (elapsedDeadline)
        {
            var failure = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => sending);
            Assert.True(failure.Retryable);
            Assert.False(failure.DeliveryUncertain);
            Assert.Contains("zaman aşımına", Assert.Single(log.Messages));
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
            Assert.Empty(log.Messages);
        }
    }

    [Theory]
    [InlineData("250 Accepted", false, false)]
    [InlineData(null, false, true)]
    [InlineData("invalid SMTP reply", false, true)]
    [InlineData("451 Try later", true, false)]
    [InlineData("550 SyntheticReject", false, false)]
    [InlineData("deadline", false, true)]
    [InlineData("caller cancellation", false, true)]
    [InlineData("250 Accepted", false, false, true)]
    [InlineData(null, false, true, true)]
    [InlineData("wrong certificate hostname", false, false, true)]
    public async Task SmtpClassifiesFinalReplyAndConnectionFailures(
        string? finalReply, bool retryable, bool uncertain, bool unix = false)
    {
        if (unix && !OperatingSystem.IsLinux()) return;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var path = unix ? Path.Combine(Path.GetTempPath(), $"fr-smtp-{Guid.NewGuid():N}.sock") : null;
        using var localListener = unix ? new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) : null;
        if (localListener is not null)
        {
            localListener.Bind(new UnixDomainSocketEndPoint(path!));
            localListener.Listen(1);
        }
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        guard.CancelAfter(TimeSpan.FromSeconds(10));
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(guard.Token);
        using var smtpDeadline = new CancellationTokenSource();
        using var certificate = CreateLoopbackCertificate(unix && finalReply != "wrong certificate hostname" ? "smtp.gmail.com" : "localhost");
        var server = Task.Run(async () =>
        {
            using var socket = localListener is null
                ? await listener.Server.AcceptAsync(guard.Token)
                : await localListener.AcceptAsync(guard.Token);
            await using var stream = new NetworkStream(socket);
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost synthetic SMTP");
            Assert.StartsWith("EHLO ", await reader.ReadLineAsync(guard.Token));
            await writer.WriteLineAsync("250-localhost\r\n250 STARTTLS");
            Assert.Equal("STARTTLS", await reader.ReadLineAsync(guard.Token));
            await writer.WriteLineAsync("220 Begin TLS");
            await using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
            if (finalReply == "wrong certificate hostname")
            {
                try
                {
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, guard.Token);
                    using var rejected = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
                    Assert.Null(await rejected.ReadLineAsync(guard.Token));
                }
                catch (IOException)
                {
                }
                return;
            }
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, guard.Token);
            using var secureReader = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
            using var secureWriter = new StreamWriter(tls, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            Assert.StartsWith("EHLO ", await secureReader.ReadLineAsync(guard.Token));
            await secureWriter.WriteLineAsync("250-localhost\r\n250 AUTH PLAIN");
            Assert.StartsWith("AUTH PLAIN ", await secureReader.ReadLineAsync(guard.Token));
            await secureWriter.WriteLineAsync("235 Authenticated");
            Assert.StartsWith("MAIL FROM:", await secureReader.ReadLineAsync(guard.Token));
            await secureWriter.WriteLineAsync("250 Sender OK");
            Assert.StartsWith("RCPT TO:", await secureReader.ReadLineAsync(guard.Token));
            await secureWriter.WriteLineAsync("250 Recipient OK");
            Assert.Equal("DATA", await secureReader.ReadLineAsync(guard.Token));
            await secureWriter.WriteLineAsync("354 End with a dot");
            string? line;
            do { line = await secureReader.ReadLineAsync(guard.Token); } while (line is not (null or "."));
            Assert.Equal(".", line);
            if (finalReply == "deadline") smtpDeadline.Cancel();
            else if (finalReply == "caller cancellation") caller.Cancel();
            else if (finalReply is not null) await secureWriter.WriteLineAsync(finalReply);
            if (finalReply == "250 Accepted")
            {
                Assert.Equal("QUIT", await secureReader.ReadLineAsync(guard.Token));
                await secureWriter.WriteLineAsync("221 Closing");
            }
            else if (finalReply is "451 Try later" or "550 SyntheticReject")
            {
                if (await secureReader.ReadLineAsync(guard.Token) == "RSET")
                    await secureWriter.WriteLineAsync("250 Reset OK");
            }
        }, guard.Token);
        var log = new SmtpLog();
        SmtpIdentityEmailTransport sender = unix
            ? new UnixSmtpTransport(LoopbackOptions(listener), log, path!, certificate)
            : new LoopbackSmtpTransport(LoopbackOptions(listener), log, certificate);
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("sender@example.test"));
        message.To.Add(MailboxAddress.Parse(Email));
        message.Body = new TextPart("plain") { Text = "synthetic-reset-token" };
        var sending = sender.SendAsync(message, caller.Token, smtpDeadline.Token);
        // Linux retains a filesystem entry until it is unlinked, even after the listener closes.
        using var cleanup = path is null ? null : new SocketFileCleanup(path);
        if (finalReply == "250 Accepted")
        {
            await sending;
            await server;
            Assert.Empty(log.Messages);
            return;
        }
        var failure = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => sending);
        await server;
        Assert.Equal(retryable, failure.Retryable);
        Assert.Equal(uncertain, failure.DeliveryUncertain);
        if (finalReply == "wrong certificate hostname")
        {
            Assert.Contains("zorunlu TLS", Assert.Single(log.Messages));
            return;
        }
        if (finalReply == "caller cancellation") Assert.Empty(log.Messages);
        else
        {
            var entry = Assert.Single(log.Messages);
            Assert.Contains(uncertain ? "Teslim durumu belirsiz" : retryable ? "451" : "550", entry);
            Assert.DoesNotContain("SyntheticReject", entry);
            if (finalReply == "deadline") Assert.Contains("zaman aşımına", entry);
            Assert.DoesNotContain("synthetic-reset-token", entry);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SmtpVerificationDefiniteFailureRevokesProofAndNeverReturnsSuccess(bool? retryable)
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(TestContext.Current.CancellationToken);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var original = seed.App;
        var transport = new SmtpCapture
        {
            Timeout = retryable is null,
            DeliveryFailure = retryable is bool transient ? () => new IdentityEmailDeliveryException(transient) : null
        };
        await using var app = SmtpApp(seed, transport);
        using var owner = await InviteOwnerAsync(seed with { App = app });
        using var response = await RequestEmailAsync(owner);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(transport.Messages);
        Assert.DoesNotContain("synthetic-smtp-password", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var scope = app.Services.CreateScope();
        var record = await scope.ServiceProvider.GetRequiredService<AppDbContext>().OwnerRecoveryEmails.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Null(record.TokenHash);
        Assert.Null(record.VerifiedAt);
        await AssertOriginalStateAsync(app, seed);
    }

    [Fact]
    public async Task MailKitRefusesServerWithoutStartTlsBeforeCredentialsOrMessageAreSent()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var settings = SmtpSettings();
        settings["IdentityEmail:Smtp:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        var commands = new List<string>();
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost synthetic SMTP");
            var hello = await reader.ReadLineAsync(timeout.Token);
            if (hello is not null) commands.Add(hello);
            await writer.WriteLineAsync("250-localhost\r\n250 AUTH PLAIN");
            var next = await reader.ReadLineAsync(timeout.Token);
            if (next is not null) commands.Add(next);
        }, timeout.Token);
        var sender = new SmtpIdentityEmailTransport(new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment { EnvironmentName = "Development" }), NullLogger<SmtpIdentityEmailTransport>.Instance);
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("sender@example.test")); message.To.Add(MailboxAddress.Parse(Email));
        message.Body = new TextPart("plain") { Text = "synthetic-only" };
        var failure = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => sender.SendAsync(message, timeout.Token));
        Assert.False(failure.Retryable);
        await server;
        Assert.DoesNotContain(commands, command => command.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(commands, command => command.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("synthetic-smtp-password", failure.ToString());
    }

    [Fact]
    public async Task MailKitRejectsUntrustedTlsCertificateBeforeAuthentication()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var certificate = CreateLoopbackCertificate();
        var settings = SmtpSettings();
        settings["IdentityEmail:Smtp:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        var commands = new List<string>();
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost synthetic SMTP");
            commands.Add((await reader.ReadLineAsync(timeout.Token)) ?? "");
            await writer.WriteLineAsync("250-localhost\r\n250 STARTTLS");
            commands.Add((await reader.ReadLineAsync(timeout.Token)) ?? "");
            await writer.WriteLineAsync("220 Begin TLS");
            await using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
            try
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token);
                using var secureReader = new StreamReader(tls, Encoding.ASCII, leaveOpen: true);
                var next = await secureReader.ReadLineAsync(timeout.Token);
                if (next is not null) commands.Add(next);
            }
            catch (Exception failure) when (failure is IOException or System.Security.Authentication.AuthenticationException) { }
        }, timeout.Token);
        var sender = new SmtpIdentityEmailTransport(new IdentityEmailOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new EmailEnvironment { EnvironmentName = "Development" }), NullLogger<SmtpIdentityEmailTransport>.Instance);
        using var message = new MimeMessage();
        var failure = await Assert.ThrowsAsync<IdentityEmailDeliveryException>(() => sender.SendAsync(message, timeout.Token));
        Assert.False(failure.Retryable);
        await server;
        Assert.Contains("STARTTLS", commands);
        Assert.DoesNotContain(commands, command => command.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
    }
}
