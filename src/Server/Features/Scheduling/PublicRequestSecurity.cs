using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Server.Features.Identity;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

public static class PublicRequestSecurity
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static bool Equal(string? first, string second) => first is not null && first.Length == second.Length && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(first), Encoding.ASCII.GetBytes(second));
    public static bool Secret(string? value) => value is { Length: 43 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    public static async Task<IResult> ExecuteAsync<T>(HttpContext ctx, IAntiforgery csrf, bool enabled,
        Func<T, CancellationToken, Task<IResult>> action)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        if (ctx.Request.ContentLength > 4096) return Results.Problem(statusCode: 413, title: "İstek gövdesi çok büyük.");
        var origin = ctx.Request.Headers.Origin;
        if (origin.Count != 1 || !Uri.TryCreate(origin[0], UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != origin[0] ||
            !string.Equals(origin[0], $"{ctx.Request.Scheme}://{ctx.Request.Host}", StringComparison.OrdinalIgnoreCase) ||
            TenantPublicBookingEndpoints.IsBookingApi(ctx) && ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) &&
                site != "same-origin" && site != "none" ||
            !await AuthEndpoints.HasValidCsrfAsync(csrf, ctx)) return AuthEndpoints.InvalidCsrf();
        if (!enabled) return Results.Problem(statusCode: 503, title: "Bu işlem şu anda kullanılamıyor.");
        if (!ctx.Request.HasJsonContentType()) return Results.Problem(statusCode: 415, title: "JSON istek gövdesi gerekli.");
        var bytes = new byte[4097]; var count = 0;
        while (count < bytes.Length)
        {
            var read = await ctx.Request.Body.ReadAsync(bytes.AsMemory(count), timeout.Token);
            if (read == 0) break;
            count += read;
        }
        if (count > 4096) return Results.Problem(statusCode: 413, title: "İstek gövdesi çok büyük.");
        T? body;
        try { body = JsonSerializer.Deserialize<T>(bytes.AsSpan(0, count), Json); }
        catch (JsonException) { return Results.Problem(statusCode: 400, title: "İstek geçersiz."); }
        return body is null ? Results.Problem(statusCode: 400, title: "İstek geçersiz.") : await action(body, timeout.Token);
    }

}
