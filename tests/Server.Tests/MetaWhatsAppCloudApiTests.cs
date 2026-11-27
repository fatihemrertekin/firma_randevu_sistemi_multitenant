using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Server.Features.WhatsApp;
using Xunit;

namespace Server.Tests;

public sealed class MetaWhatsAppCloudApiTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private sealed class Handler(Func<HttpRequestMessage, string> reply, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Calls++; Assert.Equal("graph.facebook.com", request.RequestUri!.Host); return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(reply(request)) }); }
    }
    private static WhatsAppOptions Options(bool enabled = true) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Auth:InstanceId"] = "synthetic-instance",
        ["WhatsApp:WebhookVerifyToken"] = "synthetic-verification-token-32-characters",
        ["WhatsApp:Enabled"] = enabled.ToString(),
        ["WhatsApp:DispatchEnabled"] = "true",
        ["WhatsApp:AppId"] = "100",
        ["WhatsApp:AppSecret"] = "synthetic-secret-123456",
        ["WhatsApp:EmbeddedSignupConfigurationId"] = "101",
        ["WhatsApp:BusinessId"] = "102",
        ["WhatsApp:GraphApiVersion"] = "v25.0",
        ["WhatsApp:PublicOrigin"] = "https://synthetic.example"
    }).Build());
    private static WhatsAppMessage Message => new("+905000000001", "Sentetik", "Sentetik işletme", "20.10.2026", "14:00", "opaque-link", Guid.NewGuid());

    [Fact]
    public async Task VerifiedUpperPriceRoundsUpToStoragePrecisionInsteadOfUnderReserving()
    {
        var path = Path.GetTempFileName(); var now = DateTimeOffset.UtcNow;
        try
        {
            var review = new WhatsAppOptions.Review("synthetic-instance", "200", "300", "synthetic-payment", now, now.AddDays(1), 0.00633m, "USD", "https://whatsappbusiness.com/products/platform-pricing/", "TR", "UTILITY");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(review), Token);
            var options = new WhatsAppOptions(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Auth:InstanceId"] = "synthetic-instance", ["WhatsApp:ReadinessReviewFile"] = path }).Build());
            Assert.Equal(0.0064m, options.ReadReview("200", "300", now)!.MaximumUnitCost);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(200, "{\"messages\":[{\"id\":\"wamid.test\"}]}", "Accepted")]
    [InlineData(200, "broken", "Unknown")]
    [InlineData(200, "{}", "Unknown")]
    [InlineData(200, "[]", "Unknown")]
    [InlineData(200, "{\"messages\":[{\"id\":123}]}", "Unknown")]
    [InlineData(429, "{}", "TemporaryFailure")]
    [InlineData(401, "{}", "InvalidToken")]
    [InlineData(400, "{\"error\":{\"code\":190}}", "InvalidToken")]
    [InlineData(400, "{}", "Failed")]
    [InlineData(503, "{}", "Unknown")]
    public async Task CloudSendClassifiesResponsesWithoutClaimingDelivery(int status, string json, string outcome)
    {
        using var handler = new Handler(_ => json, (HttpStatusCode)status); using var client = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(client, Options());
        Assert.Equal(outcome, (await api.SendAsync("synthetic-token", "300", Message, Token)).Outcome); Assert.Equal(1, handler.Calls);
    }
    [Fact]
    public async Task DisabledTransportPerformsZeroNetworkCalls()
    {
        using var handler = new Handler(_ => throw new InvalidOperationException("Unexpected network")); using var client = new HttpClient(handler);
        var api = new MetaWhatsAppCloudApi(client, Options(false));
        Assert.Null(await api.ConnectAsync("code", "200", "300", Token));
        Assert.Equal("Failed", (await api.SendAsync("token", "300", Message, Token)).Outcome); Assert.Equal(0, handler.Calls);
    }
    [Fact]
    public async Task MessageUsesUtilityTemplateAndOpaqueCorrelationWithoutCredentialsInUrl()
    {
        string? content = null;
        using var handler = new Handler(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method); Assert.DoesNotContain("synthetic-token", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme); content = request.Content!.ReadAsStringAsync(Token).GetAwaiter().GetResult();
            return "{\"messages\":[{\"id\":\"wamid.test\"}]}";
        });
        using var client = new HttpClient(handler); var message = Message;
        await new MetaWhatsAppCloudApi(client, Options()).SendAsync("synthetic-token", "300", message, Token);
        using var json = JsonDocument.Parse(content!); Assert.Equal(message.CorrelationId.ToString("N"), json.RootElement.GetProperty("biz_opaque_callback_data").GetString());
        Assert.Equal("firma_randevu_hatirlatma", json.RootElement.GetProperty("template").GetProperty("name").GetString());
    }
    [Fact]
    public async Task ForeignBusinessAccountCannotPassServerOwnershipCheck()
    {
        using var handler = new Handler(_ => "{\"id\":\"200\",\"owner_business_info\":{\"id\":\"999\"}}"); using var client = new HttpClient(handler);
        Assert.Null(await new MetaWhatsAppCloudApi(client, Options()).InspectAsync("synthetic-token", "200", "300", Token)); Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("90 212 000 00 01", "+902120000001")]
    [InlineData("0905000000001", null)]
    [InlineData("1234567890123456", null)]
    public async Task OwnBusinessNumberSupportsLandlineAndRejectsInvalidInternationalShape(string display, string? expected)
    {
        using var handler = new Handler(request => request.RequestUri!.AbsolutePath.EndsWith("/phone_numbers", StringComparison.Ordinal)
            ? JsonSerializer.Serialize(new { data = new[] { new { id = "300", display_phone_number = display, is_on_biz_app = true, platform_type = "CLOUD_API" } } })
            : request.RequestUri.AbsolutePath.EndsWith("/message_templates", StringComparison.Ordinal) ? "{\"data\":[]}" : "{\"owner_business_info\":{\"id\":\"102\"}}");
        using var client = new HttpClient(handler);
        Assert.Equal(expected, (await new MetaWhatsAppCloudApi(client, Options()).InspectAsync("synthetic-token", "200", "300", Token))?.BusinessPhone);
    }

    [Theory]
    [InlineData("300")]
    [InlineData("")]
    public async Task ConnectKeepsSecretsOutOfUrlAndSubscribesThisFirmsCallback(string phoneHint)
    {
        using var handler = new Handler(request =>
        {
            Assert.DoesNotContain("synthetic-secret", request.RequestUri!.AbsoluteUri);
            var path = request.RequestUri.AbsolutePath;
            if (path.EndsWith("/oauth/access_token", StringComparison.Ordinal))
            {
                Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType!.MediaType);
                return "{\"access_token\":\"synthetic-token\"}";
            }
            if (path.EndsWith("/phone_numbers", StringComparison.Ordinal)) return "{\"data\":[{\"id\":\"300\",\"display_phone_number\":\"905000000001\",\"is_on_biz_app\":true,\"platform_type\":\"CLOUD_API\"}]}";
            if (path.EndsWith("/message_templates", StringComparison.Ordinal)) return "{\"data\":[{\"name\":\"firma_randevu_hatirlatma\",\"status\":\"APPROVED\",\"category\":\"UTILITY\",\"language\":\"tr\"}]}";
            if (path.EndsWith("/subscribed_apps", StringComparison.Ordinal))
            {
                using var body = JsonDocument.Parse(request.Content!.ReadAsStringAsync(Token).GetAwaiter().GetResult());
                if (body.RootElement.TryGetProperty("override_callback_uri", out var callback))
                {
                    Assert.Equal("https://synthetic.example/api/whatsapp-reminders/webhook", callback.GetString());
                    Assert.Equal("synthetic-verification-token-32-characters", body.RootElement.GetProperty("verify_token").GetString());
                }
                return "{\"success\":true}";
            }
            return "{\"id\":\"200\",\"owner_business_info\":{\"id\":\"102\"}}";
        });
        using var client = new HttpClient(handler);
        var result = await new MetaWhatsAppCloudApi(client, Options()).ConnectAsync("synthetic-code", "200", phoneHint, Token);
        Assert.NotNull(result); Assert.Equal("300", result.PhoneId); Assert.True(result.Coexistence); Assert.True(result.TemplateApproved); Assert.Equal(6, handler.Calls);
    }

    [Fact]
    public async Task WabaOnlyCompletionNeverChoosesFirstOfMultipleOrPaginatedNumbers()
    {
        foreach (var phones in new[] { "{\"data\":[{\"id\":\"300\"},{\"id\":\"301\"}]}", "{\"data\":[{\"id\":\"300\"}],\"paging\":{\"next\":\"https://graph.facebook.com/next\"}}" })
        {
            using var handler = new Handler(request => request.RequestUri!.AbsolutePath.EndsWith("/phone_numbers", StringComparison.Ordinal) ? phones : "{\"owner_business_info\":{\"id\":\"102\"}}");
            using var client = new HttpClient(handler);
            Assert.Null(await new MetaWhatsAppCloudApi(client, Options()).InspectAsync("synthetic-token", "200", "", Token));
            Assert.Equal(2, handler.Calls);
        }
    }
}
