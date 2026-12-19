using System.Security.Cryptography;
using System.Text;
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
    internal const string UtilityTextVersion = "whatsapp-appointment-v3";
    private const string ConsentPrefix = "RANDEVU IZIN ";
    private sealed record StartRequest(string? TextVersion);

    internal static bool Allows(WhatsAppConsent consent, CentralWhatsAppPurpose purpose) =>
        consent.Source == "WhatsAppWebhook" && consent.VerifiedAt is not null && consent.RevokedAt is null &&
        (purpose switch
        {
            CentralWhatsAppPurpose.Reminder24h or CentralWhatsAppPurpose.Reminder2h =>
                consent.TextVersion is TextVersion or UtilityTextVersion,
            CentralWhatsAppPurpose.Pending or CentralWhatsAppPurpose.Confirmation or CentralWhatsAppPurpose.Cancellation or
                CentralWhatsAppPurpose.Rescheduled => consent.TextVersion == UtilityTextVersion,
            _ => false
        });

    public static void MapWhatsAppConsentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/public-booking/appointments/{id:guid}/whatsapp-consent").AllowAnonymous().RequireRateLimiting("booking-verification");
        group.MapGet("", ReadAsync);
        group.MapPost("/start", (Guid id, HttpContext ctx, IAntiforgery csrf, AppDbContext db, WhatsAppOptions options, WhatsAppReminders reminders, TimeProvider clock) =>
            PublicRequestSecurity.ExecuteAsync<StartRequest>(ctx, csrf, true, (body, token) => StartAsync(id, body, ctx, db, options, reminders, clock, token)));
        group.MapPost("", (Guid id, HttpContext ctx, IAntiforgery csrf, AppDbContext db, TimeProvider clock) =>
            PublicRequestSecurity.ExecuteAsync<WhatsAppEndpoints.ConsentRequest>(ctx, csrf, true, (body, token) => RevokeAsync(id, body, ctx, db, clock, token)));
    }
    private static async Task<bool> Authorized(Guid id, HttpContext ctx, AppDbContext db, DateTimeOffset now, CancellationToken token)
    {
        if (!ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("PublicBooking:AccessEnabled", true)) return false;
        // An explicit invalid Bearer must not fall back to an existing result cookie.
        var access = PublicAppointmentAccessEndpoints.ResultToken(ctx, id);
        return access is not null && PublicAppointmentAccessEndpoints.Authorized(
            await db.PublicAppointmentAccesses.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, token),
            TenantPublicBookingEndpoints.HashToken(ctx, id, access), now);
    }
    private static async Task<IResult> ReadAsync(Guid id, HttpContext ctx, AppDbContext db, WhatsAppOptions options, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        if (!await Authorized(id, ctx, db, clock.GetUtcNow(), token)) return Results.StatusCode(403);
        var settings = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
        var consent = await db.WhatsAppConsents.AsNoTracking().SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        return Results.Ok(new
        {
            available = options.Configured && options.Matches(settings) && settings.Status == "Connected" &&
                (settings.BusinessPhone != null || ctx.RequestServices.GetService<CentralWhatsAppDispatch>() is not null),
            accepted = consent is { RevokedAt: null, VerifiedAt: not null } && consent.Generation == settings.Generation,
            acceptedTextVersion = consent?.TextVersion,
            revoked = consent?.RevokedAt != null,
            textVersion = ctx.RequestServices.GetService<CentralWhatsAppDispatch>() is null ? TextVersion : UtilityTextVersion
        });
    }
    private static async Task<IResult> StartAsync(Guid id, StartRequest body, HttpContext ctx, AppDbContext db, WhatsAppOptions options, WhatsAppReminders reminders, TimeProvider clock, CancellationToken token)
    {
        var central = reminders.CentralDispatch;
        var tenant = central is null ? null : ctx.RequestServices.GetService<TenantRequest>();
        if (central is not null && (tenant is null || body.TextVersion != UtilityTextVersion))
            return Results.Conflict();
        if (central is null && body.TextVersion is not (null or TextVersion)) return Results.Conflict();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleOrDefaultAsync(token);
        var now = clock.GetUtcNow();
        if (appointment is null || !await Authorized(id, ctx, db, now, token)) return Results.StatusCode(403);
        var settings = await WhatsAppReminders.LockAsync(db, token);
        if (!options.Configured || !options.Matches(settings) || settings.Status != "Connected" ||
            central is null && settings.BusinessPhone is null)
            return Results.Problem(statusCode: 503, title: "WhatsApp bağlantısı kullanıma açık değil; rezervasyonunuz etkilenmez.");
        var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == id, token);
        if (consent is not null || block.Status is not ("Pending" or "Confirmed") || block.StartsAt <= now.UtcDateTime ||
            block.Status == "Pending" && (block.PendingExpiresAt is null || block.PendingExpiresAt <= now.UtcDateTime)) return Results.Conflict();
        var challenge = await db.WhatsAppConsentChallenges.SingleOrDefaultAsync(x => x.AppointmentId == id, token);
        string? secret = challenge is { ConsumedAt: null } && challenge.ExpiresAt > now && challenge.Generation == settings.Generation && challenge.PhoneHash == WhatsAppReminders.Hash(appointment.CustomerPhone)
            ? reminders.UnprotectChallenge(challenge) : null;
        if (secret is not null && (challenge is null || WhatsAppReminders.Hash(secret) != challenge.TokenHash ||
            (central is null ? !PublicRequestSecurity.Secret(secret) :
                UtilityTenant(secret, central.Sender) != tenant!.Route.TenantId))) secret = null;
        if (secret is null)
        {
            secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            if (central is not null) secret = UtilityProof(tenant!.Route.TenantId, secret, central.Sender);
            if (challenge is null) { challenge = new() { AppointmentId = id }; db.WhatsAppConsentChallenges.Add(challenge); }
            challenge.TokenHash = WhatsAppReminders.Hash(secret); challenge.ProtectedToken = reminders.ProtectChallenge(id, settings.Generation, secret);
            challenge.PhoneHash = WhatsAppReminders.Hash(appointment.CustomerPhone); challenge.Generation = settings.Generation;
            challenge.CreatedAt = now; challenge.ExpiresAt = now.AddMinutes(15); challenge.ConsumedAt = null;
        }
        if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        var message = ConsentPrefix + secret;
        return Results.Ok(new
        {
            message,
            url = options.Synthetic || central is not null ? null :
            "https://wa.me/" + settings.BusinessPhone!.TrimStart('+') + "?text=" + Uri.EscapeDataString(message),
            expiresAt = challenge?.ExpiresAt
        });
    }

    private static string UtilitySignature(string proof, CentralWhatsAppSender sender) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(Encoding.UTF8.GetBytes(sender.SigningKey),
            Encoding.UTF8.GetBytes($"firma-randevu:utility-consent:v3:{sender.WabaId}:{sender.PhoneId}:{proof}")));

    internal static string UtilityProof(Guid tenant, string secret, CentralWhatsAppSender sender)
    {
        var proof = $"{tenant:N}.{secret}";
        return proof + "." + UtilitySignature(proof, sender);
    }

    internal static Guid? UtilityTenant(string proof, CentralWhatsAppSender sender)
    {
        if (proof.Length != 120 || proof[32] != '.' || proof[76] != '.' ||
            !Guid.TryParseExact(proof[..32], "N", out var tenant) || tenant == Guid.Empty ||
            !PublicRequestSecurity.Secret(proof[33..76]) || !PublicRequestSecurity.Secret(proof[77..]) ||
            !PublicRequestSecurity.Equal(proof[77..], UtilitySignature(proof[..76], sender))) return null;
        return tenant;
    }

    internal static IEnumerable<JsonElement> ConsentMessages(JsonElement value)
    {
        if (!value.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array) yield break;
        foreach (var message in messages.EnumerateArray())
            if (message.ValueKind == JsonValueKind.Object && ConsentProof(message) is not null) yield return message;
    }

    internal static string? ConsentProof(JsonElement message) =>
        message.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "text" &&
        message.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.Object &&
        text.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String &&
        body.GetString() is { Length: 56 or 133 } content && content.StartsWith(ConsentPrefix, StringComparison.Ordinal)
            ? content[ConsentPrefix.Length..] : null;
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
        foreach (var message in ConsentMessages(value))
            await AcceptAsync(waba, phoneId, value, message, db, reminders, clock, token, expectedGeneration);
    }

    internal static async Task AcceptAsync(string waba, string phoneId, JsonElement value, JsonElement message,
        AppDbContext db, WhatsAppReminders reminders, TimeProvider clock, CancellationToken token,
        Guid? expectedGeneration = null, TenantRequest? centralTenant = null)
    {
        if (!value.TryGetProperty("contacts", out var contacts) || contacts.ValueKind != JsonValueKind.Array ||
            ConsentProof(message) is not { } proof) return;
        var shared = centralTenant is null ? null : reminders.CentralDispatch?.Sender;
        if (centralTenant is null ? !PublicRequestSecurity.Secret(proof) :
            shared is null || shared.WabaId != waba || shared.PhoneId != phoneId ||
            UtilityTenant(proof, shared) != centralTenant.Route.TenantId) return;
        if (!message.TryGetProperty("from", out var from) || from.GetString() is not { } sender ||
            !TurkishPhone.TryNormalize("+" + sender, out var canonical, out _) || canonical != "+" + sender ||
            !contacts.EnumerateArray().Any(x => x.TryGetProperty("wa_id", out var wa) && wa.GetString() == sender) ||
            !message.TryGetProperty("id", out var provider) || provider.GetString() is not { Length: > 0 and <= 256 } providerId ||
            !message.TryGetProperty("timestamp", out var timestamp) || !long.TryParse(timestamp.GetString(), out var seconds) || seconds < 0 || seconds > 253402300799) return;
        var hash = WhatsAppReminders.Hash(proof); var now = clock.GetUtcNow(); var occurred = DateTimeOffset.FromUnixTimeSeconds(seconds);
        var candidate = await db.WhatsAppConsentChallenges.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, token);
        if (candidate is null) return;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={candidate.AppointmentId} FOR UPDATE").SingleAsync(token);
        var settings = await WhatsAppReminders.LockAsync(db, token);
        var challenge = await db.WhatsAppConsentChallenges.SingleAsync(x => x.AppointmentId == appointment.Id, token);
        if (settings.Status != "Connected" || (shared is null ? settings.WabaId != waba || settings.PhoneId != phoneId :
            !reminders.Matches(settings)) ||
            expectedGeneration is not null && settings.Generation != expectedGeneration || challenge.Generation != settings.Generation ||
            challenge.TokenHash != hash || challenge.ConsumedAt != null || now >= challenge.ExpiresAt || occurred.ToUnixTimeSeconds() < challenge.CreatedAt.ToUnixTimeSeconds() || occurred >= challenge.ExpiresAt || occurred > now.AddMinutes(5) ||
            challenge.PhoneHash != WhatsAppReminders.Hash(canonical) || appointment.CustomerPhone != canonical) return;
        var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
        var providerHash = WhatsAppReminders.Hash(providerId);
        if (consent is not null || await db.WhatsAppConsents.AnyAsync(x => x.ProviderMessageHash == providerHash, token)) return;
        var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, token);
        if (block.Status is not ("Pending" or "Confirmed") || block.StartsAt <= now.UtcDateTime ||
            block.Status == "Pending" && (block.PendingExpiresAt is null || block.PendingExpiresAt <= now.UtcDateTime)) return;
        consent = new() { AppointmentId = appointment.Id }; db.WhatsAppConsents.Add(consent);
        consent.PhoneHash = challenge.PhoneHash; consent.TextVersion = shared is null ? TextVersion : UtilityTextVersion; consent.Source = "WhatsAppWebhook";
        consent.AcceptedAt = now; consent.VerifiedAt = occurred; consent.ProviderMessageHash = providerHash; consent.Generation = settings.Generation;
        challenge.ConsumedAt = now; challenge.ProtectedToken = "";
        // İlk izin yalnız güncel sürümün kalıcı olayını uygun hale getirir.
        var auditKind = centralTenant is null ? null : await db.AppointmentAudits.AsNoTracking()
            .Where(x => x.AppointmentId == appointment.Id && x.AppointmentVersion == appointment.Version)
            .Select(x => x.Kind).SingleOrDefaultAsync(token);
        var timeChanged = block.Status == "Confirmed" && (auditKind is "Moved" or "StaffMoved") &&
            await WhatsAppReminders.PreviousStartAsync(db, appointment, block, token) is not null;
        var currentEvent = timeChanged || auditKind is "PublicCreated" or "Created" or "StaffCreated" ||
            block.Status == "Confirmed" && (auditKind is "Confirmed" or "StaffConfirmed");
        await db.SaveChangesAsync(token); await reminders.SyncAsync(db, appointment, block, now, token,
            statusEvent: currentEvent, timeChanged: timeChanged);
        if (centralTenant is not null) await centralTenant.ConfirmCurrentAsync(token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        db.ChangeTracker.Clear();
    }
}
