using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Server.Features.Scheduling;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public static class WhatsAppWebhookEndpoints
{
    public static void MapWhatsAppWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/whatsapp-reminders/webhook", (HttpContext ctx, WhatsAppOptions options) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var verify = ctx.Request.Query["hub.verify_token"].ToString();
            return options.Enabled && options.VerifyToken.Length >= 32 && ctx.Request.Query["hub.mode"] == "subscribe" &&
                verify.Length <= 256 && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(verify), System.Text.Encoding.UTF8.GetBytes(options.VerifyToken))
                ? Results.Text(ctx.Request.Query["hub.challenge"].ToString()) : Results.Unauthorized();
        }).AllowAnonymous().RequireRateLimiting("public-booking");
        app.MapPost("/api/whatsapp-reminders/webhook", ReceiveAsync).AllowAnonymous().RequireRateLimiting("appointments");
        app.MapGet("/api/whatsapp-reminders/view/{id:guid}", ViewAsync).AllowAnonymous().RequireRateLimiting("public-booking");
        app.MapPost("/api/whatsapp-reminders/view/{id:guid}/revoke", (Guid id, HttpContext ctx, IAntiforgery csrf,
            AppDbContext db, TimeProvider clock) => PublicRequestSecurity.ExecuteAsync<object>(ctx, csrf, true,
                (_, token) => RevokeAsync(id, ctx, db, clock, token))).AllowAnonymous().RequireRateLimiting("booking-verification");
    }

    private static async Task<IResult> ReceiveAsync(HttpContext ctx, WhatsAppOptions options, AppDbContext db, WhatsAppReminders reminders, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        if (!options.Enabled || options.AppSecret.Length < 16) return Results.Unauthorized();
        var signature = ctx.Request.Headers["X-Hub-Signature-256"];
        if (signature.Count != 1 || signature[0] is not { Length: 71 } text || !text.StartsWith("sha256=", StringComparison.Ordinal)) return Results.Unauthorized();
        if (ctx.Request.ContentLength > 65536) return Results.StatusCode(413);
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        while (bytes.Length <= 65536)
        {
            var count = await ctx.Request.Body.ReadAsync(buffer, token);
            if (count == 0) break;
            await bytes.WriteAsync(buffer.AsMemory(0, count), token);
        }
        if (bytes.Length > 65536) return Results.StatusCode(413);
        byte[] supplied;
        try { supplied = Convert.FromHexString(text[7..]); }
        catch (FormatException) { return Results.Unauthorized(); }
        var payload = bytes.ToArray();
        if (!CryptographicOperations.FixedTimeEquals(supplied, HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(options.AppSecret), payload))) return Results.Unauthorized();
        try
        {
            using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 24 });
            if (!json.RootElement.TryGetProperty("object", out var kind) || kind.GetString() != "whatsapp_business_account" ||
                !json.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array) return Results.BadRequest();
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("id", out var business) || business.GetString() is not { } waba || !entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) continue;
                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("field", out var field) || field.GetString() != "messages" || !change.TryGetProperty("value", out var value) ||
                        !value.TryGetProperty("metadata", out var metadata) || !metadata.TryGetProperty("phone_number_id", out var phone) || phone.GetString() is not { } phoneId) continue;
                    await WhatsAppConsentEndpoints.ReceiveAsync(waba, phoneId, value, db, reminders, clock, token);
                }
            }
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var settings = await WhatsAppReminders.LockAsync(db, token);
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("id", out var id) || id.GetString() != settings.WabaId ||
                    !entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) continue;
                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("field", out var field) || field.GetString() != "messages" || !change.TryGetProperty("value", out var value) ||
                        !value.TryGetProperty("metadata", out var metadata) || !metadata.TryGetProperty("phone_number_id", out var phone) || phone.GetString() != settings.PhoneId) continue;
                    if (!value.TryGetProperty("statuses", out var statuses) || statuses.ValueKind != JsonValueKind.Array) continue;
                    foreach (var status in statuses.EnumerateArray())
                    {
                        if (!status.TryGetProperty("id", out var provider) || provider.GetString() is not { Length: > 0 and <= 256 } providerId ||
                            !status.TryGetProperty("status", out var state) || state.GetString() is not ("sent" or "delivered" or "read" or "failed") ||
                            !status.TryGetProperty("timestamp", out var timestamp) || !long.TryParse(timestamp.GetString(), out var seconds) ||
                            seconds < 0 || seconds > 253402300799) continue;
                        var occurred = DateTimeOffset.FromUnixTimeSeconds(seconds);
                        if (occurred > clock.GetUtcNow().AddMinutes(5)) continue;
                        Guid.TryParse(status.TryGetProperty("biz_opaque_callback_data", out var correlation) ? correlation.GetString() : null, out var jobId);
                        var job = await db.WhatsAppJobs.SingleOrDefaultAsync(x => x.Generation == settings.Generation &&
                            (x.ProviderId == providerId || x.Id == jobId && x.ProviderId == null) && x.StartedAt != null, token);
                        // Meta zaman damgası saniye hassasiyetindedir; aynı saniyedeki gerçek teslimi eleme.
                        if (job?.StartedAt is not { } started || occurred.ToUnixTimeSeconds() < started.ToUnixTimeSeconds()) continue;
                        var eventId = WhatsAppReminders.Hash(providerId + ":" + state.GetString() + ":" + seconds);
                        if (db.WhatsAppDeliveryEvents.Local.Any(x => x.Id == eventId) || await db.WhatsAppDeliveryEvents.AnyAsync(x => x.Id == eventId, token)) continue;
                        db.WhatsAppDeliveryEvents.Add(new() { Id = eventId, JobId = job.Id, Status = state.GetString()!, OccurredAt = occurred });
                        job.ProviderId ??= providerId;
                        var next = state.GetString() switch { "delivered" => "Delivered", "read" => "Read", "failed" => "Failed", _ => "Accepted" };
                        if (job.Status != "Read" && (job.Status != "Delivered" || next == "Read")) WhatsAppReminders.Finish(job, next);
                    }
                }
            }
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
            return Results.Ok();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return Results.BadRequest(); }
    }

    private static async Task<WhatsAppJob?> AuthorizedJobAsync(Guid id, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken token)
    {
        var header = ctx.Request.Headers.Authorization;
        if (header.Count != 1 || header[0] is not { Length: 50 } value || !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var hash = WhatsAppReminders.Hash(value[7..]);
        var job = await db.WhatsAppJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token);
        return job?.AccessHash is { } expected && clock.GetUtcNow() < job.StartsAt.AddHours(24) &&
            CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected), Convert.FromHexString(hash)) ? job : null;
    }
    private static async Task<IResult> ViewAsync(Guid id, HttpContext ctx, AppDbContext db, WhatsAppOptions options, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        var job = await AuthorizedJobAsync(id, ctx, db, clock, timeout.Token);
        if (job is null) return Results.Problem(statusCode: 403, title: "Hatırlatma bağlantısı geçersiz veya süresi dolmuş.");
        var block = await db.AppointmentTimeBlocks.AsNoTracking().SingleAsync(x => x.AppointmentId == job.AppointmentId, timeout.Token);
        var zone = options.TimeZone;
        var business = await db.BusinessProfiles.Select(x => x.Name).SingleAsync(timeout.Token);
        return Results.Ok(new { businessName = business, block.ServiceName, block.StaffName, block.StartsAt, block.EndsAt, block.Status, timeZone = zone });
    }
    private static async Task<IResult> RevokeAsync(Guid id, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken token)
    {
        var job = await AuthorizedJobAsync(id, ctx, db, clock, token);
        if (job is null) return Results.Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={job.AppointmentId} FOR UPDATE").SingleAsync(token);
        await WhatsAppReminders.LockAsync(db, token);
        if (await AuthorizedJobAsync(id, ctx, db, clock, token) is null) return Results.Forbid();
        await WhatsAppReminders.RevokeConsentAsync(db, appointment, clock.GetUtcNow(), token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        return Results.NoContent();
    }
}
