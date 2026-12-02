using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Features.Scheduling;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public static class WhatsAppConsentEndpoints
{
    public const string TextVersion = "whatsapp-appointment-v2";
    public static void MapWhatsAppConsentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/public-booking/appointments/{id:guid}/whatsapp-consent").AllowAnonymous().RequireRateLimiting("booking-verification");
        group.MapGet("", ReadAsync);
        group.MapPost("/start", (Guid id, HttpContext ctx, IAntiforgery csrf, AppDbContext db, WhatsAppOptions options, WhatsAppReminders reminders, TimeProvider clock) =>
            PublicRequestSecurity.ExecuteAsync<object>(ctx, csrf, true, (_, token) => StartAsync(id, ctx, db, options, reminders, clock, token)));
        group.MapPost("", (Guid id, HttpContext ctx, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            PublicRequestSecurity.ExecuteAsync<WhatsAppEndpoints.ConsentRequest>(ctx, csrf, true, (body, token) => RevokeAsync(id, body, ctx, db, clock, token)));
    }
    private static async Task<bool> Authorized(Guid id, HttpContext ctx, AppDbContext db, DateTimeOffset now, CancellationToken token) =>
        ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("PublicBooking:AccessEnabled", true) &&
        PublicAppointmentAccessEndpoints.Authorized(await db.PublicAppointmentAccesses.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, token), PublicAppointmentAccessEndpoints.TokenHash(ctx, id), now);
    private static async Task<IResult> ReadAsync(Guid id, HttpContext ctx, AppDbContext db, WhatsAppOptions options, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        if (!await Authorized(id, ctx, db, clock.GetUtcNow(), token)) return Results.StatusCode(403);
        var settings = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
        var consent = await db.WhatsAppConsents.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        return Results.Ok(new
        {
            available = options.Configured && options.Matches(settings) && settings.Status == "Connected" && settings.BusinessPhone != null,
            accepted = consent is { RevokedAt: null, VerifiedAt: not null } && consent.Generation == settings.Generation,
            revoked = consent?.RevokedAt != null,
            textVersion = TextVersion
        });
    }
    private static async Task<IResult> StartAsync(Guid id, HttpContext ctx, AppDbContext db, WhatsAppOptions options, WhatsAppReminders reminders, TimeProvider clock, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        var now = clock.GetUtcNow();
        if (appointment is null || !await Authorized(id, ctx, db, now, token)) return Results.StatusCode(403);
        var settings = await WhatsAppReminders.LockAsync(db, token);
        if (!options.Configured || !options.Matches(settings) || settings.Status != "Connected" || settings.BusinessPhone is not { } businessPhone) return Results.Problem(statusCode: 503, title: "WhatsApp bağlantısı kullanıma açık değil; rezervasyonunuz etkilenmez.");
        var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == id, token);
        if (consent is not null || block.Status is not ("Pending" or "Confirmed") || block.StartsAt <= now.UtcDateTime) return Results.Conflict();
        var challenge = await db.WhatsAppConsentChallenges.SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        string? secret = challenge is { ConsumedAt: null } && challenge.ExpiresAt > now && challenge.Generation == settings.Generation && challenge.PhoneHash == WhatsAppReminders.Hash(appointment.CustomerPhone)
            ? reminders.UnprotectChallenge(challenge) : null;
        if (secret is not null && (challenge is null || !PublicRequestSecurity.Secret(secret) || WhatsAppReminders.Hash(secret) != challenge.TokenHash)) secret = null;
        if (secret is null)
        {
            secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            if (challenge is null) { challenge = new() { AppointmentId = id }; db.WhatsAppConsentChallenges.Add(challenge); }
            challenge.TokenHash = WhatsAppReminders.Hash(secret); challenge.ProtectedToken = reminders.ProtectChallenge(id, settings.Generation, secret);
            challenge.PhoneHash = WhatsAppReminders.Hash(appointment.CustomerPhone); challenge.Generation = settings.Generation;
            challenge.CreatedAt = now; challenge.ExpiresAt = now.AddMinutes(15); challenge.ConsumedAt = null;
        }
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        var message = "RANDEVU IZIN " + secret;
        return Results.Ok(new
        {
            message,
            url = options.Synthetic ? null :
            "https://wa.me/" + businessPhone.TrimStart('+') + "?text=" + Uri.EscapeDataString(message),
            expiresAt = challenge?.ExpiresAt
        });
    }
    private static async Task<IResult> RevokeAsync(Guid id, WhatsAppEndpoints.ConsentRequest body, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken token)
    {
        if (body.Accepted) return Results.Problem(statusCode: 409, title: "İzin yalnız müşterinin gönderdiği WhatsApp mesajının doğrulanmasıyla kaydedilir.");
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        if (appointment is null || !await Authorized(id, ctx, db, clock.GetUtcNow(), token)) return Results.StatusCode(403);
        await WhatsAppReminders.LockAsync(db, token);
        await WhatsAppReminders.RevokeConsentAsync(db, appointment, clock.GetUtcNow(), token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token); return Results.NoContent();
    }

    // Yalnız imzası doğrulanmış raw webhook içinden çağrılır; kilit sırası randevu → ayarlardır.
    internal static async Task ReceiveAsync(string waba, string phoneId, JsonElement value, AppDbContext db, WhatsAppReminders reminders, TimeProvider clock, CancellationToken token, Guid? expectedGeneration = null)
    {
        if (!value.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array ||
            !value.TryGetProperty("contacts", out var contacts) || contacts.ValueKind != JsonValueKind.Array) return;
        foreach (var message in messages.EnumerateArray())
        {
            if (!message.TryGetProperty("type", out var type) || type.GetString() != "text" || !message.TryGetProperty("text", out var text) ||
                !text.TryGetProperty("body", out var body) || body.GetString() is not { } content || content.Length != 56 || !content.StartsWith("RANDEVU IZIN ", StringComparison.Ordinal) ||
                !PublicRequestSecurity.Secret(content[13..]) || !message.TryGetProperty("from", out var from) || from.GetString() is not { } sender ||
                !TurkishPhone.TryNormalize("+" + sender, out var canonical, out _) || canonical != "+" + sender ||
                !contacts.EnumerateArray().Any(x => x.TryGetProperty("wa_id", out var wa) && wa.GetString() == sender) ||
                !message.TryGetProperty("id", out var provider) || provider.GetString() is not { Length: > 0 and <= 256 } providerId ||
                !message.TryGetProperty("timestamp", out var timestamp) || !long.TryParse(timestamp.GetString(), out var seconds) || seconds < 0 || seconds > 253402300799) continue;
            var hash = WhatsAppReminders.Hash(content[13..]); var now = clock.GetUtcNow(); var occurred = DateTimeOffset.FromUnixTimeSeconds(seconds);
            var candidate = await db.WhatsAppConsentChallenges.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, token);
            if (candidate is null) continue;
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={candidate.AppointmentId} FOR UPDATE").SingleAsync(token);
            var settings = await WhatsAppReminders.LockAsync(db, token);
            var challenge = await db.WhatsAppConsentChallenges.SingleAsync(x => x.AppointmentId == appointment.Id, token);
            if (settings.Status != "Connected" || settings.WabaId != waba || settings.PhoneId != phoneId ||
                expectedGeneration is not null && settings.Generation != expectedGeneration || challenge.Generation != settings.Generation ||
                challenge.TokenHash != hash || challenge.ConsumedAt != null || now >= challenge.ExpiresAt || occurred.ToUnixTimeSeconds() < challenge.CreatedAt.ToUnixTimeSeconds() || occurred >= challenge.ExpiresAt || occurred > now.AddMinutes(5) ||
                challenge.PhoneHash != WhatsAppReminders.Hash(canonical) || appointment.CustomerPhone != canonical) continue;
            var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
            var providerHash = WhatsAppReminders.Hash(providerId);
            if (consent is not null || await db.WhatsAppConsents.AnyAsync(x => x.ProviderMessageHash == providerHash, token)) continue;
            var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, token);
            if (block.Status is not ("Pending" or "Confirmed") || block.StartsAt <= now.UtcDateTime) continue;
            consent = new() { AppointmentId = appointment.Id }; db.WhatsAppConsents.Add(consent);
            consent.PhoneHash = challenge.PhoneHash; consent.TextVersion = TextVersion; consent.Source = "WhatsAppWebhook";
            consent.AcceptedAt = now; consent.VerifiedAt = occurred; consent.ProviderMessageHash = providerHash; consent.Generation = settings.Generation;
            challenge.ConsumedAt = now; challenge.ProtectedToken = "";
            await db.SaveChangesAsync(token); await reminders.SyncAsync(db, appointment, block, now, token);
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
            db.ChangeTracker.Clear();
        }
    }
}
