using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using SubscriptionOperator.Control;
using Xunit;

namespace Server.Tests;

public sealed class OperatorCoolifyReadTests
{
    private const string Secret = "400|synthetic-coolify-token";
    private const string ServerUuid = "fixture-server-01";
    private const string Inventory = """
        {"uuid":"fixture-server-01","name":"Ortak ad","private_key":"unexpected-key","resources":[
            {"uuid":"app-01","type":"application","status":"running:healthy","name":"unexpected-env-value","environment_variables":"secret"},
            {"uuid":"db-01","type":"standalone-postgresql","status":"exited:unhealthy","postgres_password":"unexpected-password"},
            {"uuid":"other-01","type":"redis","status":"running:healthy"}]}
        """;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("4.7.5")]
    [InlineData("4.7.6")]
    public async Task ProjectsOnlySafeInventoryAndScopesEqualUuidsByManagementReference(string version)
    {
        using var handler = new Remote((request, _) => Task.FromResult(Reply(request.RequestUri!.AbsolutePath.EndsWith("/version", StringComparison.Ordinal)
            ? version : request.RequestUri.Host == "one.example.test" ? Inventory : Inventory.Replace("app-01", "app-03", StringComparison.Ordinal))));
        using var sut = Create(handler);
        var one = await sut.ReadServerAsync("one", ServerUuid, Token);
        var two = await sut.ReadServerAsync("two", ServerUuid, Token);
        Assert.Equal(CoolifyConnectionStatus.Verified, one.Status);
        Assert.Equal(CoolifyConnectionStatus.Verified, two.Status);
        Assert.Equal(version, one.Snapshot?.Version);
        Assert.Equal(version, two.Snapshot?.Version);
        Assert.Collection(one.Snapshot!.Resources,
            app => Assert.Equal(new CoolifyResource("app-01", CoolifyResourceKind.Application, CoolifyResourceState.Running), app),
            db => Assert.Equal(new CoolifyResource("db-01", CoolifyResourceKind.PostgreSql, CoolifyResourceState.Stopped), db));
        Assert.Equal("app-03", two.Snapshot!.Resources[0].Uuid);
        Assert.Equal(["one.example.test", "one.example.test", "two.example.test", "two.example.test"], handler.Requests.Select(row => row.Uri.Host));
        Assert.All(handler.Requests, row => Assert.Equal(HttpMethod.Get, row.Method));
        Assert.Equal(["/api/v1/version", "/api/v1/servers/fixture-server-01?resources=true", "/api/v1/version", "/api/v1/servers/fixture-server-01?resources=true"],
            handler.Requests.Select(row => row.Uri.PathAndQuery));
        Assert.Equal([Secret, Secret, "401|fixture-two", "401|fixture-two"], handler.Requests.Select(row => row.Token));
    }

    [Theory]
    [InlineData(401, "TokenRejected")]
    [InlineData(403, "Forbidden")]
    [InlineData(404, "NotFound")]
    [InlineData(429, "RateLimited")]
    [InlineData(500, "UpstreamError")]
    [InlineData(503, "UpstreamError")]
    public async Task UpstreamFailuresAreDistinctAndAreNeverRetried(int code, string status)
    {
        using var handler = new Remote((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/version", StringComparison.Ordinal)
            ? Reply("4.7.5") : new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(Secret) }));
        using var sut = Create(handler);
        var result = await sut.ReadServerAsync("one", ServerUuid, Token);
        Assert.Equal(status, result.Status.ToString());
        Assert.Null(result.Snapshot);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"uuid\":\"fixture-server-02\",\"name\":\"Ortak ad\",\"resources\":[]}")]
    [InlineData("{\"uuid\":\"fixture-server-01\",\"name\":\"Ortak ad\"}")]
    [InlineData("{\"uuid\":\"fixture-server-01\",\"name\":\"Ortak ad\",\"resources\":[{\"type\":\"application\"}]}")]
    public async Task InvalidInventoryIncludingSameNameWithDifferentUuidIsRejected(string body)
    {
        using var handler = new Remote((request, _) => Task.FromResult(Reply(request.RequestUri!.AbsolutePath.EndsWith("/version", StringComparison.Ordinal) ? "4.7.5" : body)));
        using var sut = Create(handler);
        Assert.Equal(CoolifyConnectionStatus.Incompatible, (await sut.ReadServerAsync("one", ServerUuid, Token)).Status);
    }

    [Fact]
    public async Task UnknownReferenceInvalidOriginAndUntrustedPathCauseNoNetworkCall()
    {
        using var handler = new Remote((_, _) => throw new InvalidOperationException());
        using var sut = Create(handler, "https://one.example.test@two.example.test/");
        Assert.Equal(CoolifyConnectionStatus.Unconfigured, (await sut.ReadServerAsync("one", ServerUuid, Token)).Status);
        Assert.Equal(CoolifyConnectionStatus.Unconfigured, (await sut.ReadServerAsync("https://one.example.test/", ServerUuid, Token)).Status);
        Assert.Equal(CoolifyConnectionStatus.Unconfigured, (await sut.ReadServerAsync("missing", ServerUuid, Token)).Status);
        Assert.Equal(CoolifyConnectionStatus.Incompatible, (await sut.ReadServerAsync("two", "x%2F..%2Fdeploy", Token)).Status);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("4.7.4")]
    [InlineData("4.7.7")]
    [InlineData("4.7.6-rc.1")]
    [InlineData("4.8.0")]
    [InlineData("\"4.7.6\"")]
    public async Task UnexpectedVersionStopsBeforeServerLookup(string version)
    {
        using var handler = new Remote((_, _) => Task.FromResult(Reply(version)));
        using var sut = Create(handler);
        Assert.Equal(CoolifyConnectionStatus.Incompatible, (await sut.ReadServerAsync("one", ServerUuid, Token)).Status);
        Assert.Equal("/api/v1/version", Assert.Single(handler.Requests).Uri.PathAndQuery);
    }

    [Fact]
    public async Task ChunkedOversizedBodyIsRejectedWithoutADeclaredLength()
    {
        using var handler = new Remote((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/version", StringComparison.Ordinal)
            ? Reply("4.7.5") : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new NonSeekableBody()) }));
        using var sut = Create(handler);
        Assert.Equal(CoolifyConnectionStatus.Incompatible, (await sut.ReadServerAsync("one", ServerUuid, Token)).Status);
    }

    [Fact]
    public async Task ConcurrentChecksAreBoundedAndDeadlineAndCallerCancellationRemainSeparate()
    {
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        using var handler = new Remote(async (_, token) =>
        {
            if (Interlocked.Increment(ref started) == 2) bothStarted.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Reply("4.7.5");
        });
        using var sut = Create(handler);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var first = sut.ReadServerAsync("one", ServerUuid, canceled.Token);
        var second = sut.ReadServerAsync("two", ServerUuid, Token);
        await bothStarted.Task.WaitAsync(Token);
        Assert.Equal(CoolifyConnectionStatus.Busy, (await sut.ReadServerAsync("one", ServerUuid, Token)).Status);
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first);
        Assert.Equal(CoolifyConnectionStatus.Timeout, (await second).Status);
        Assert.Equal(2, started);
    }

    [Fact]
    public async Task NetworkFailureIsSeparatedFromHttpFailureAndDoesNotLeakMessage()
    {
        using var handler = new Remote((_, _) => throw new HttpRequestException(Secret));
        using var sut = Create(handler);
        var result = await sut.ReadServerAsync("one", ServerUuid, Token);
        Assert.Equal(CoolifyConnectionStatus.Unavailable, result.Status);
        Assert.DoesNotContain(Secret, result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealTransportRejectsUntrustedTlsAndNeverFollowsCrossOriginRedirectsOrLogsTheToken()
    {
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=Isolated Coolify test CA", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        var now = DateTimeOffset.UtcNow;
        using var root = rootRequest.CreateSelfSigned(now.AddDays(-2), now.AddDays(2));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        using var leaf = request.Create(root, now.AddDays(-1), now.AddDays(1), RandomNumberGenerator.GetBytes(16));
        using var ephemeral = leaf.CopyWithPrivateKey(key);
        using var certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null);
        var served = new ConcurrentQueue<string>();
        var remote = WebApplication.CreateSlimBuilder();
        remote.Logging.ClearProviders();
        remote.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(certificate)));
        await using var server = remote.Build();
        server.MapGet("/api/v1/version", (HttpContext context) =>
        {
            served.Enqueue(context.Request.Headers.Authorization.ToString());
            return Results.Redirect($"https://localhost:{context.Connection.LocalPort}/capture");
        });
        server.MapGet("/capture", (HttpContext context) =>
        {
            served.Enqueue("redirect-followed");
            return Results.Ok(context.Request.Headers.Authorization.ToString());
        });
        await server.StartAsync(Token);
        var log = new LogCapture();
        using var untrusted = ConfigureTransport(server.Urls.Single(), log);
        Assert.Equal(CoolifyConnectionStatus.Unavailable, (await untrusted.GetRequiredService<CoolifyReadClient>().ReadServerAsync("one", ServerUuid, Token)).Status);
        Assert.Empty(served);

        using var trusted = ConfigureTransport(server.Urls.Single(), log, root);
        Assert.Equal(CoolifyConnectionStatus.Incompatible, (await trusted.GetRequiredService<CoolifyReadClient>().ReadServerAsync("one", ServerUuid, Token)).Status);
        Assert.Equal("Bearer " + Secret, Assert.Single(served));
        Assert.DoesNotContain(log.Entries, line => line.Contains(Secret, StringComparison.Ordinal));
    }

    private static ServiceProvider ConfigureTransport(string origin, LogCapture logger, X509Certificate2? certificate = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Settings(origin));
        services.AddLogging(builder => builder.AddProvider(logger));
        if (certificate is not null) services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new TrustFixtureCertificate(certificate));
        CoolifyReadClient.Register(services);
        return services.BuildServiceProvider();
    }

    private static CoolifyReadClient Create(Remote remote, string one = "https://one.example.test") => new(remote, Settings(one));

    private static IConfiguration Settings(string one) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Operator:Coolify:one:BaseUrl"] = one,
        ["Operator:Coolify:one:ApiTokenSecretReference"] = "one-read",
        ["Operator:CoolifySecrets:one-read"] = Secret,
        ["Operator:Coolify:two:BaseUrl"] = "https://two.example.test:8443",
        ["Operator:Coolify:two:ApiTokenSecretReference"] = "two-read",
        ["Operator:CoolifySecrets:two-read"] = "401|fixture-two"
    }).Build();

    private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Remote(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler, IHttpClientFactory
    {
        internal ConcurrentQueue<(Uri Uri, HttpMethod Method, string? Token)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Enqueue((request.RequestUri!, request.Method, request.Headers.Authorization?.Parameter));
            return send(request, cancellationToken);
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
    }

    private sealed class NonSeekableBody() : MemoryStream(new byte[256 * 1024 + 1])
    {
        public override bool CanSeek => false;
    }

    private sealed class TrustFixtureCertificate(X509Certificate2 certificate) : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
            // Kısa ömürlü test CA'sı CRL yayımlamaz; zincir ve sunucu adı yine doğrulanır.
            var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            policy.CustomTrustStore.Add(certificate);
            handler.SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = policy };
        };
    }

    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }
}
