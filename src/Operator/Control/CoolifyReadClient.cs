using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SubscriptionOperator.Control;

internal enum CoolifyConnectionStatus
{
    Unconfigured, Verified, TokenRejected, Forbidden, NotFound, RateLimited, Busy, Timeout, Unavailable, UpstreamError, Incompatible
}

internal enum CoolifyResourceKind { Application, PostgreSql }
internal enum CoolifyResourceState { Running, Stopped, Restarting, Degraded, Unknown }
internal sealed record CoolifyResource(string Uuid, CoolifyResourceKind Kind, CoolifyResourceState State);
internal sealed record CoolifyServerSnapshot(string Version, IReadOnlyList<CoolifyResource> Resources);
internal sealed record CoolifyConnection(CoolifyConnectionStatus Status, CoolifyServerSnapshot? Snapshot = null);

internal sealed class CoolifyReadClient(IHttpClientFactory factory, IConfiguration configuration) : IDisposable
{
    internal const string ClientName = "Operator.CoolifyRead";
    private const int MaxInventoryBytes = 256 * 1024;
    private static readonly Regex Identifier = new("^[a-zA-Z0-9][a-zA-Z0-9-]{0,79}$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Reference = new(OperatorControlDb.CodePattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly SemaphoreSlim slots = new(2, 2);

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<CoolifyReadClient>();
        services.AddHttpClient(ClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(1),
                MaxConnectionsPerServer = 2,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                MaxResponseHeadersLength = 16
            }).RemoveAllLoggers();
    }

    internal async Task<CoolifyConnection> ReadServerAsync(string managementReference, string serverUuid, CancellationToken token)
    {
        if (!TryResolve(managementReference, out var origin, out var secret)) return new(CoolifyConnectionStatus.Unconfigured);
        if (!Identifier.IsMatch(serverUuid)) return new(CoolifyConnectionStatus.Incompatible);
        if (!await slots.WaitAsync(0, token)) return new(CoolifyConnectionStatus.Busy);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var http = factory.CreateClient(ClientName);
            var versionBytes = await GetAsync(http, new Uri(origin, "/api/v1/version"), secret, 64, deadline.Token);
            var version = Encoding.UTF8.GetString(versionBytes.Span).Trim();
            if (version is not ("4.7.5" or "4.7.6")) return new(CoolifyConnectionStatus.Incompatible);
            var resourceBytes = await GetAsync(http, new Uri(origin, $"/api/v1/servers/{serverUuid}?resources=true"), secret, MaxInventoryBytes, deadline.Token);
            using var document = JsonDocument.Parse(resourceBytes, new JsonDocumentOptions { MaxDepth = 24, AllowDuplicateProperties = false });
            var resources = ReadInventory(document.RootElement, serverUuid);
            return new(CoolifyConnectionStatus.Verified, new(version, resources));
        }
        catch (CoolifyReadFailure failure) { return new(failure.Status); }
        catch (JsonException) { return new(CoolifyConnectionStatus.Incompatible); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(CoolifyConnectionStatus.Timeout); }
        catch (HttpRequestException error) when (!token.IsCancellationRequested)
        {
            return new(error.InnerException is TimeoutException ? CoolifyConnectionStatus.Timeout : CoolifyConnectionStatus.Unavailable);
        }
        catch (IOException) when (!token.IsCancellationRequested) { return new(CoolifyConnectionStatus.Unavailable); }
        finally { slots.Release(); }
    }

    private bool TryResolve(string reference, out Uri origin, out string secret)
    {
        origin = null!;
        secret = "";
        if (!Reference.IsMatch(reference)) return false;
        var settings = configuration.GetSection($"Operator:Coolify:{reference}");
        if (settings["ApiTokenSecretReference"] is not { } key || !Reference.IsMatch(key) ||
            settings["BaseUrl"] is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
            parsed.Scheme != Uri.UriSchemeHttps || parsed.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            parsed.UserInfo.Length != 0 || parsed.PathAndQuery != "/" || parsed.Fragment.Length != 0 || url.IndexOf('\\') >= 0 || url.Contains('@')) return false;
        var token = configuration[$"Operator:CoolifySecrets:{key}"];
        if (string.IsNullOrEmpty(token) || token.Length > 1024 || token.Any(c => c <= ' ' || c >= '\u007f')) return false;
        origin = parsed;
        secret = token;
        return true;
    }

    private static async Task<ReadOnlyMemory<byte>> GetAsync(HttpClient http, Uri uri, string secret, int limit, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        request.Headers.Accept.ParseAdd("application/json, text/plain");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new CoolifyReadFailure(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => CoolifyConnectionStatus.TokenRejected,
                HttpStatusCode.Forbidden => CoolifyConnectionStatus.Forbidden,
                HttpStatusCode.NotFound => CoolifyConnectionStatus.NotFound,
                HttpStatusCode.TooManyRequests => CoolifyConnectionStatus.RateLimited,
                >= HttpStatusCode.InternalServerError => CoolifyConnectionStatus.UpstreamError,
                _ => CoolifyConnectionStatus.Incompatible
            });
        }
        if (response.Content.Headers.ContentLength > limit) throw new CoolifyReadFailure(CoolifyConnectionStatus.Incompatible);
        await using var body = await response.Content.ReadAsStreamAsync(token);
        var bytes = new byte[limit + 1];
        var length = await body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: token);
        if (length > limit) throw new CoolifyReadFailure(CoolifyConnectionStatus.Incompatible);
        return bytes.AsMemory(0, length);
    }

    private static List<CoolifyResource> ReadInventory(JsonElement root, string serverUuid)
    {
        if (ReadString(root, "uuid") != serverUuid || ReadString(root, "name") is not { Length: > 0 and <= 255 } ||
            !root.TryGetProperty("resources", out var resources) || resources.ValueKind != JsonValueKind.Array)
            throw new CoolifyReadFailure(CoolifyConnectionStatus.Incompatible);

        var inventory = new List<CoolifyResource>();
        var seen = new HashSet<(CoolifyResourceKind, string)>();
        foreach (var resource in resources.EnumerateArray())
        {
            var kind = ReadString(resource, "type") switch
            {
                "application" => CoolifyResourceKind.Application,
                "standalone-postgresql" => CoolifyResourceKind.PostgreSql,
                { Length: > 0 and <= 80 } => (CoolifyResourceKind?)null,
                _ => throw new CoolifyReadFailure(CoolifyConnectionStatus.Incompatible)
            };
            if (kind is null) continue;
            var uuid = ReadString(resource, "uuid");
            var status = ReadString(resource, "status");
            if (uuid is null || !Identifier.IsMatch(uuid) || status is not { Length: > 0 and <= 80 } || !seen.Add((kind.Value, uuid)))
                throw new CoolifyReadFailure(CoolifyConnectionStatus.Incompatible);
            var state = status.Split(':', 2)[0] switch
            {
                "running" => CoolifyResourceState.Running,
                "exited" or "stopped" => CoolifyResourceState.Stopped,
                "restarting" => CoolifyResourceState.Restarting,
                "degraded" => CoolifyResourceState.Degraded,
                _ => CoolifyResourceState.Unknown
            };
            inventory.Add(new(uuid, kind.Value, state));
        }
        return inventory;
    }

    private static string? ReadString(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;

    private sealed class CoolifyReadFailure(CoolifyConnectionStatus status) : Exception
    {
        internal CoolifyConnectionStatus Status { get; } = status;
    }

    public void Dispose() => slots.Dispose();
}
