using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Server.Features.WhatsApp;

public sealed class MetaWhatsAppCloudApi(HttpClient http, WhatsAppOptions options) : IWhatsAppCloudApi
{
    private static async Task<JsonDocument?> ReadBoundedAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > 65536) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var bytes = new byte[65537]; var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count), token);
            if (read == 0) break;
            count += read;
        }
        if (count > 65536) return null;
        try
        {
            var document = JsonDocument.Parse(bytes.AsMemory(0, count));
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose(); return null;
        }
        catch (JsonException) { return null; }
    }
    private async Task<JsonDocument?> QueryAsync(HttpMethod method, string path, string? accessToken, object? body, CancellationToken token)
    {
        if (!options.Configured) return null;
        using var request = new HttpRequestMessage(method, $"https://graph.facebook.com/{options.Version}/{path}");
        if (accessToken is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is HttpContent content) request.Content = content;
        else if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            throw new HttpRequestException("Meta bağlantısı geçici olarak doğrulanamıyor.", null, response.StatusCode);
        return response.IsSuccessStatusCode ? await ReadBoundedAsync(response, token) : null;
    }

    public async Task<WhatsAppAccount?> ConnectAsync(string code, string wabaId, string phoneId, CancellationToken token)
    {
        // Sırlar query string'e ve HTTP loglarına yazılmaz.
        using var exchange = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = options.AppId, ["client_secret"] = options.AppSecret, ["code"] = code });
        using var result = await QueryAsync(HttpMethod.Post, "oauth/access_token", null, exchange, token);
        if (result?.RootElement.TryGetProperty("access_token", out var value) != true || value.GetString() is not { Length: > 0 and <= 4096 } accessToken) return null;
        var account = await InspectAsync(accessToken, wabaId, phoneId, token);
        if (account is null) return null;
        using var initialSubscription = await QueryAsync(HttpMethod.Post, $"{wabaId}/subscribed_apps", accessToken, new { }, token);
        if (initialSubscription?.RootElement.TryGetProperty("success", out var subscribed) != true || subscribed.ValueKind != JsonValueKind.True) return null;
        using var subscription = await QueryAsync(HttpMethod.Post, $"{wabaId}/subscribed_apps", accessToken,
            new { override_callback_uri = options.Origin.TrimEnd('/') + "/api/whatsapp-reminders/webhook", verify_token = options.VerifyToken }, token);
        return subscription?.RootElement.TryGetProperty("success", out var success) == true && success.ValueKind == JsonValueKind.True ? account : null;
    }

    public async Task<WhatsAppAccount?> InspectAsync(string accessToken, string wabaId, string phoneId, CancellationToken token)
    {
        if (!WhatsAppOptions.Identifier(wabaId) || phoneId.Length > 0 && !WhatsAppOptions.Identifier(phoneId)) return null;
        using var waba = await QueryAsync(HttpMethod.Get, $"{wabaId}?fields=id,owner_business_info", accessToken, null, token);
        if (waba?.RootElement.TryGetProperty("owner_business_info", out var owner) != true ||
            !owner.TryGetProperty("id", out var business) || business.GetString() != options.BusinessId) return null;
        using var phones = await QueryAsync(HttpMethod.Get, $"{wabaId}/phone_numbers?fields=id,display_phone_number,is_on_biz_app,platform_type&limit=100", accessToken, null, token);
        if (phones?.RootElement.TryGetProperty("data", out var numbers) != true || numbers.ValueKind != JsonValueKind.Array) return null;
        var matches = numbers.EnumerateArray().Where(x => x.TryGetProperty("id", out var id) &&
            WhatsAppOptions.Identifier(id.GetString()) && (phoneId.Length == 0 || id.GetString() == phoneId)).ToArray();
        // Coexistence olayı bazen yalnız WABA döndürür; belirsiz çoklu numarada ilkini seçme.
        if (matches.Length != 1 || phoneId.Length == 0 && phones.RootElement.TryGetProperty("paging", out var paging) && paging.TryGetProperty("next", out _)) return null;
        var phone = matches[0];
        if (!phone.TryGetProperty("display_phone_number", out var display)) return null;
        var digits = new string((display.GetString() ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length is < 8 or > 15 || digits[0] == '0') return null;
        var coexistence = phone.TryGetProperty("is_on_biz_app", out var app) && app.ValueKind == JsonValueKind.True &&
            phone.TryGetProperty("platform_type", out var platform) && platform.GetString() == "CLOUD_API";
        using var templates = await QueryAsync(HttpMethod.Get, $"{wabaId}/message_templates?name={Uri.EscapeDataString(options.Template)}&fields=name,status,category,language&limit=100", accessToken, null, token);
        var approved = templates?.RootElement.TryGetProperty("data", out var data) == true && data.ValueKind == JsonValueKind.Array &&
            data.EnumerateArray().Any(x => x.GetProperty("name").GetString() == options.Template && x.GetProperty("status").GetString() == "APPROVED" &&
                x.GetProperty("category").GetString() == "UTILITY" && x.GetProperty("language").GetString() == "tr");
        return new(accessToken, "+" + digits[..2] + " ••• ••• •• " + digits[^2..], coexistence, approved, phone.GetProperty("id").GetString(), "+" + digits);
    }

    public async Task<WhatsAppSendResult> SendAsync(string accessToken, string phoneId, WhatsAppMessage message, CancellationToken token)
    {
        if (!options.DispatchEnabled || !options.Configured || !WhatsAppOptions.Identifier(phoneId)) return new("Failed");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://graph.facebook.com/{options.Version}/{phoneId}/messages");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(new
        {
            messaging_product = "whatsapp",
            to = message.Phone.TrimStart('+'),
            type = "template",
            biz_opaque_callback_data = message.CorrelationId.ToString("N"),
            template = new
            {
                name = options.Template,
                language = new { code = "tr" },
                components = new object[]
                {
                    new { type = "body", parameters = new[] { message.CustomerName, message.BusinessName, message.Date, message.Time }.Select(text => new { type = "text", text }).ToArray() },
                    new { type = "button", sub_type = "url", index = "0", parameters = new[] { new { type = "text", text = message.LinkSuffix } } }
                }
            }
        });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests) return new("TemporaryFailure");
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) return new("InvalidToken");
        using var result = await ReadBoundedAsync(response, token);
        if (!response.IsSuccessStatusCode)
        {
            if (result?.RootElement.TryGetProperty("error", out var error) == true && error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) && number == 190) return new("InvalidToken");
            return new((int)response.StatusCode >= 500 ? "Unknown" : "Failed");
        }
        if (result is null) return new("Unknown");
        try
        {
            return result.RootElement.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() == 1 &&
                messages[0].TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 and <= 256 } providerId ? new("Accepted", providerId) : new("Unknown");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return new("Unknown"); }
    }

    public async Task<bool> DisconnectAsync(string accessToken, string wabaId, CancellationToken token)
    {
        if (!WhatsAppOptions.Identifier(wabaId)) return false;
        using var result = await QueryAsync(HttpMethod.Delete, $"{wabaId}/subscribed_apps", accessToken, null, token);
        return result?.RootElement.TryGetProperty("success", out var success) == true && success.ValueKind == JsonValueKind.True;
    }
}
