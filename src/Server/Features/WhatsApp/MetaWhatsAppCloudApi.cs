using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public sealed class MetaWhatsAppCloudApi(HttpClient http, WhatsAppOptions options, ILoggerFactory? loggerFactory = null) : IWhatsAppCloudApi
{
    private readonly MetaWhatsAppDiagnostics? diagnostics =
        loggerFactory is null ? null : new(loggerFactory, options.SupportTraceLoggingEnabled);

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
        const string purpose = "Reminder";
        if (!options.DispatchEnabled || !options.Configured || !WhatsAppOptions.Identifier(phoneId))
            return LocalRejection(purpose, message.CorrelationId);
        return await SendTemplateAsync(options.Version, accessToken, phoneId, message.Phone, message.CorrelationId,
            options.Template, purpose,
            [
                new { type = "body", parameters = TextParameters([message.CustomerName, message.BusinessName, message.Date, message.Time]) },
                new { type = "button", sub_type = "url", index = "0", parameters = TextParameters([message.LinkSuffix]) }
            ], token);
    }

    internal async Task<WhatsAppSendResult> SendCentralUtilityAsync(string version, string accessToken,
        CentralWhatsAppSender sender, Guid receipt, CentralWhatsAppMessage message, CancellationToken token)
    {
        var purpose = message.Purpose.ToString();
        var template = message.Purpose switch
        {
            CentralWhatsAppPurpose.Pending => "firma_randevu_beklemede",
            CentralWhatsAppPurpose.Confirmation => "firma_randevu_onay",
            CentralWhatsAppPurpose.Cancellation => "firma_randevu_iptal",
            CentralWhatsAppPurpose.Rescheduled => "firma_randevu_degisiklik",
            CentralWhatsAppPurpose.Reminder24h or CentralWhatsAppPurpose.Reminder2h => "firma_randevu_hatirlatma",
            _ => null
        };
        if (template is null || receipt == Guid.Empty || !WhatsAppOptions.Identifier(sender.PhoneId) ||
            !WhatsAppOptions.Identifier(sender.WabaId) || !WhatsAppOptions.ValidGraphVersion(version) ||
            message.Appointment is not { ServiceName: { Length: > 0 } service } appointment ||
            message.Phone != appointment.Phone || !TurkishPhone.TryNormalize(message.Phone, out var phone, out _) ||
            phone != message.Phone)
            return LocalRejection(purpose, receipt);
        string[] values = [appointment.CustomerName, appointment.BusinessName, service, appointment.Date, appointment.Time];
        if (message.Purpose == CentralWhatsAppPurpose.Rescheduled)
        {
            if (message.PreviousDate is not { Length: > 0 } previousDate || message.PreviousTime is not { Length: > 0 } previousTime)
                return LocalRejection(purpose, receipt);
            values = [appointment.CustomerName, appointment.BusinessName, service, previousDate, previousTime, appointment.Date, appointment.Time];
        }
        if (values.Any(string.IsNullOrWhiteSpace)) return LocalRejection(purpose, receipt);
        return await SendTemplateAsync(version, accessToken, sender.PhoneId, phone, receipt, template, purpose,
            [new { type = "body", parameters = TextParameters(values) }], token);
    }

    private static object[] TextParameters(string[] values) =>
        values.Select(text => (object)new { type = "text", text }).ToArray();

    private WhatsAppSendResult LocalRejection(string purpose, Guid correlation)
    {
        diagnostics?.LocalRejection(purpose, correlation);
        return new("Failed");
    }

    private async Task<WhatsAppSendResult> SendTemplateAsync(string version, string accessToken, string phoneId,
        string phone, Guid correlation, string template, string purpose, object[] components, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://graph.facebook.com/{version}/{phoneId}/messages");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(new
        {
            messaging_product = "whatsapp",
            to = phone.TrimStart('+'),
            type = "template",
            biz_opaque_callback_data = correlation.ToString("N"),
            template = new
            {
                name = template,
                language = new { code = "tr" },
                components
            }
        });
        using var response = await SendMessageHttpAsync(request, purpose, correlation, token);
        var knownOutcome = response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => "TemporaryFailure",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "InvalidToken",
            _ => null
        };
        if (knownOutcome is not null)
        {
            await DiagnoseKnownRejectionAsync(response, purpose, correlation, token);
            return new(knownOutcome);
        }
        using var result = await ReadSendBodyAsync(response, purpose, correlation, token);
        if (!response.IsSuccessStatusCode)
        {
            var failure = ErrorObject(result);
            diagnostics?.RejectedByMeta(purpose, correlation, (int)response.StatusCode, failure);
            if (failure is { } error && error.TryGetProperty("code", out var code) &&
                code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) && number == 190)
                return new("InvalidToken");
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

    private async Task<HttpResponseMessage> SendMessageHttpAsync(HttpRequestMessage request, string purpose,
        Guid correlation, CancellationToken token)
    {
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token); }
        catch (Exception error) when (error is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
        {
            diagnostics?.TransportFailure(purpose, correlation);
            throw;
        }
    }

    private async Task DiagnoseKnownRejectionAsync(HttpResponseMessage response, string purpose, Guid correlation,
        CancellationToken token)
    {
        if (diagnostics is null) return;
        // These HTTP statuses already determine the outcome. A slow error body cannot change it.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        JsonElement? failure = null;
        try
        {
            using var result = await ReadBoundedAsync(response, deadline.Token);
            failure = ErrorObject(result)?.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
        {
            // Preserve the existing status-based result when error metadata is unavailable.
        }
        diagnostics.RejectedByMeta(purpose, correlation, (int)response.StatusCode, failure);
    }

    private async Task<JsonDocument?> ReadSendBodyAsync(HttpResponseMessage response, string purpose, Guid correlation,
        CancellationToken token)
    {
        try { return await ReadBoundedAsync(response, token); }
        catch (Exception error) when (!response.IsSuccessStatusCode &&
            error is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
        {
            diagnostics?.RejectedByMeta(purpose, correlation, (int)response.StatusCode, null);
            throw;
        }
    }

    private static JsonElement? ErrorObject(JsonDocument? result) =>
        result?.RootElement.TryGetProperty("error", out var error) == true && error.ValueKind == JsonValueKind.Object ? error : null;

    public async Task<bool> DisconnectAsync(string accessToken, string wabaId, CancellationToken token)
    {
        if (!WhatsAppOptions.Identifier(wabaId)) return false;
        using var result = await QueryAsync(HttpMethod.Delete, $"{wabaId}/subscribed_apps", accessToken, null, token);
        return result?.RootElement.TryGetProperty("success", out var success) == true && success.ValueKind == JsonValueKind.True;
    }
}
