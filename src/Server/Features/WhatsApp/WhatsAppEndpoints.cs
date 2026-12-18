using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public static class WhatsAppEndpoints
{
    public sealed record SettingsRequest(Guid Version, bool Enabled, string Schedule, int DailyLimit, int MonthlyLimit, decimal MonthlyCostLimit, bool AcceptCosts, string? RateVersion = null);
    public sealed record ConnectRequest(Guid Version, string State, string Code, string WabaId, string PhoneId);
    public sealed record VersionRequest(Guid Version);
    public sealed record ConsentRequest(bool Accepted, string TextVersion);

    public static void MapWhatsAppEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapWhatsAppManagementEndpoints(false);
        app.MapWhatsAppConsentEndpoints();
        app.MapWhatsAppWebhookEndpoints();
    }

    internal static void MapWhatsAppManagementEndpoints(this IEndpointRouteBuilder app, bool synthetic)
    {
        var group = app.MapGroup("/api/whatsapp-reminders").RequireAuthorization("Owner").RequireRateLimiting("appointments");
        group.MapGet("/", ReadAsync);
        group.MapGet("/history", HistoryAsync);
        if (!synthetic)
        {
            group.MapPost("/connect/start", StartAsync);
            group.MapPost("/connect/complete", CompleteAsync);
        }
        group.MapPost("/settings", SaveAsync);
        group.MapPost("/disconnect", DisconnectAsync);
    }

    private static IResult Conflict() => Results.Problem(statusCode: 409, title: "Ayarlar değişti veya gerekli bağlantı, şablon, ödeme ve tarife doğrulamaları eksik. Güncel durumu yükleyin.");
    private static void Audit(HttpContext ctx, string action) => ctx.RequestServices.GetRequiredService<ILogger<WhatsAppReminders>>()
        .LogInformation("WhatsApp {Action}; Owner {OwnerId}; Correlation {CorrelationId}", action, ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), ctx.TraceIdentifier);
    private static async Task<AppUser?> AuthorizeAsync(HttpContext ctx, IAntiforgery csrf, AppDbContext db, UserManager<AppUser> users, CancellationToken token, bool writable = true) =>
        await AuthEndpoints.HasValidCsrfAsync(csrf, ctx) ? await OwnerMutationAuthorization.LockAsync(ctx, db, users, token, writable) : null;

    private static async Task<IResult> ReadAsync(HttpContext ctx, AppDbContext db, WhatsAppOptions options, WhatsAppReminders reminders, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        var s = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
        var review = options.ReadReview(s.WabaId, s.PhoneId, clock.GetUtcNow());
        var zone = options.TimeZone;
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zone));
        var month = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(new DateTime(local.Year, local.Month, 1), TimeZoneInfo.FindSystemTimeZoneById(zone)));
        var attempts = await db.WhatsAppAttempts.CountAsync(x => x.StartedAt >= month, token);
        var accepted = await db.WhatsAppJobs.CountAsync(x => x.StartedAt >= month && (x.Status == "Accepted" || x.Status == "Delivered" || x.Status == "Read"), token);
        var delivered = await db.WhatsAppJobs.CountAsync(x => x.StartedAt >= month && (x.Status == "Delivered" || x.Status == "Read"), token);
        return Results.Ok(new
        {
            s.Version,
            available = options.Enabled,
            configured = options.Configured,
            synthetic = options.Synthetic,
            s.Enabled,
            s.Schedule,
            s.Status,
            s.MaskedPhone,
            s.Coexistence,
            s.TemplateApproved,
            paymentVerified = review is not null,
            ready = reminders.Ready(s, clock.GetUtcNow()),
            s.DailyLimit,
            s.MonthlyLimit,
            monthlyCostLimit = s.MonthlyCostLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            timeZone = zone,
            templateName = options.Template,
            unitCost = review?.MaximumUnitCost.ToString(System.Globalization.CultureInfo.InvariantCulture),
            review?.Currency,
            rateSource = review?.RateSource,
            rateVerifiedAt = review?.VerifiedAt,
            rateExpiresAt = review?.ExpiresAt
            ,
            rateVersion = WhatsAppReminders.RateVersion(review)
            ,
            usage = new { attempts, accepted, delivered }
        });
    }

    private static async Task<IResult> HistoryAsync(int? page, HttpContext ctx, AppDbContext db)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        var current = page ?? 1;
        if (current is < 1 or > 10000) return Results.Problem(statusCode: 400, title: "Geçerli sayfa gerekli.");
        var total = await db.WhatsAppJobs.CountAsync(token);
        var rows = await db.WhatsAppJobs.AsNoTracking().OrderByDescending(x => x.DueAt).ThenBy(x => x.Id).Skip((current - 1) * 20).Take(20)
            .Select(x => new { x.Id, x.AppointmentId, x.StartsAt, x.DueAt, x.LeadMinutes, x.Kind, x.Status, x.Attempts, x.ReservedCost, x.Currency }).ToArrayAsync(token);
        return Results.Ok(new
        {
            page = current,
            pageSize = 20,
            total,
            items = rows.Select(x => new
            {
                x.Id,
                x.AppointmentId,
                x.StartsAt,
                x.DueAt,
                x.LeadMinutes,
                x.Kind,
                x.Status,
                x.Attempts,
                estimatedMaximumCost = x.ReservedCost.ToString(System.Globalization.CultureInfo.InvariantCulture),
                x.Currency
            })
        });
    }

    private static async Task<IResult> StartAsync(VersionRequest body, HttpContext ctx, IAntiforgery csrf, AppDbContext db,
        UserManager<AppUser> users, WhatsAppOptions options, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await AuthorizeAsync(ctx, csrf, db, users, token);
        if (owner is null) return Results.Forbid();
        if (!options.Configured) return Results.Problem(statusCode: 503, title: "Meta uygulaması henüz yapılandırılmadı. Kurulum rehberindeki adımları tamamlayın.");
        var s = await WhatsAppReminders.LockAsync(db, token);
        if (s.Version != body.Version || s.Enabled) return Conflict();
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        s.StateHash = WhatsAppReminders.Hash(state); s.StateOwnerId = owner.Id; s.StateExpiresAt = clock.GetUtcNow().AddMinutes(10);
        s.Status = "Connecting"; s.Version = Guid.NewGuid();
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        Audit(ctx, "ConnectionStarted");
        return Results.Ok(new { s.Version, state, appId = options.AppId, configurationId = options.ConfigurationId, graphVersion = options.Version });
    }

    private static async Task<IResult> CompleteAsync(ConnectRequest body, HttpContext ctx, IAntiforgery csrf, AppDbContext db,
        UserManager<AppUser> users, WhatsAppOptions options, WhatsAppReminders reminders, IWhatsAppCloudApi api, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        if (!options.Configured || !WhatsAppOptions.Identifier(body.WabaId) || body.PhoneId is null || body.PhoneId.Length > 0 && !WhatsAppOptions.Identifier(body.PhoneId) ||
            body.State is not { Length: 43 } || body.Code is not { Length: > 0 and <= 4096 }) return Results.Problem(statusCode: 400, title: "Bağlantı yanıtı geçersiz.");
        Guid pendingVersion;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var owner = await AuthorizeAsync(ctx, csrf, db, users, token);
            if (owner is null) return Results.Forbid();
            var s = await WhatsAppReminders.LockAsync(db, token);
            if (s.Version != body.Version || s.StateOwnerId != owner.Id || s.StateExpiresAt <= clock.GetUtcNow() || s.StateHash is null ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(s.StateHash), Convert.FromHexString(WhatsAppReminders.Hash(body.State)))) return Conflict();
            s.StateHash = null; s.StateExpiresAt = null; s.StateOwnerId = null;
            s.Enabled = false; s.Version = pendingVersion = Guid.NewGuid();
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        }
        WhatsAppAccount? account;
        try { account = await api.ConnectAsync(body.Code, body.WabaId, body.PhoneId, token); }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        { return Results.Problem(statusCode: 503, title: "Meta bağlantısı tamamlanamadı. Durumu yenileyip bağlantıyı yeniden başlatın."); }
        var resolvedPhone = account?.PhoneId ?? body.PhoneId;
        if (!WhatsAppOptions.Identifier(resolvedPhone)) account = null;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            if (await AuthorizeAsync(ctx, csrf, db, users, token) is null) return Results.Forbid();
            var s = await WhatsAppReminders.LockAsync(db, token);
            if (s.Version != pendingVersion) return Conflict();
            s.Generation = Guid.NewGuid(); s.Version = Guid.NewGuid(); s.Enabled = false; s.CostAcceptedAt = null; s.AcceptedRateVersion = null;
            s.WabaId = account is null ? null : body.WabaId; s.PhoneId = account is null ? null : resolvedPhone;
            s.BusinessPhone = account?.BusinessPhone; s.MaskedPhone = account?.MaskedPhone; s.Coexistence = account?.Coexistence ?? false; s.TemplateApproved = account?.TemplateApproved ?? false;
            s.ProtectedToken = account is null ? null : reminders.Protect(account.AccessToken);
            s.Status = account is null ? "ConnectionFailed" : !account.Coexistence ? "CoexistenceUnsupported" : "Connected";
            await WhatsAppReminders.CancelPendingAsync(db, token);
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
            Audit(ctx, "ConnectionResult:" + s.Status);
            return Results.Ok(new { s.Version, s.Status });
        }
    }

    private static async Task<IResult> SaveAsync(SettingsRequest body, HttpContext ctx, IAntiforgery csrf, AppDbContext db,
        UserManager<AppUser> users, WhatsAppReminders reminders, IWhatsAppCloudApi api, TimeProvider clock)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        if (body.Schedule is not ("Day" or "TwoHours" or "Both") || body.DailyLimit is < 1 or > 10000 || body.MonthlyLimit is < 1 or > 100000 ||
            body.MonthlyCostLimit is < 0 or > 1000000 || decimal.Round(body.MonthlyCostLimit, 4) != body.MonthlyCostLimit)
            return Results.Problem(statusCode: 400, title: "Zaman, gönderim limiti ve en fazla dört ondalıklı maliyet tavanını kontrol edin.");
        if (!await AuthEndpoints.HasValidCsrfAsync(csrf, ctx)) return Results.Forbid();
        if (body.Enabled)
        {
            var snapshot = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
            var access = reminders.Unprotect(snapshot.ProtectedToken);
            if (reminders.Review(snapshot, clock.GetUtcNow(), requireAcceptance: false) is null || access is null || snapshot.WabaId is null || snapshot.PhoneId is null) return Conflict();
            try
            {
                if (reminders.Enabled && ctx.RequestServices.GetService<TenantRequest>() is { } tenant)
                    await tenant.ConfirmCurrentAsync(token);
                if (await api.InspectAsync(access, snapshot.WabaId, snapshot.PhoneId, token) is not { Coexistence: true, TemplateApproved: true }) return Conflict();
            }
            catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            { return Results.Problem(statusCode: 503, title: "Meta bağlantısı doğrulanamadı; hatırlatmalar etkinleştirilmedi."); }
        }
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await AuthorizeAsync(ctx, csrf, db, users, token, body.Enabled) is null) return Results.Forbid();
        var s = await WhatsAppReminders.LockAsync(db, token);
        var review = reminders.Review(s, clock.GetUtcNow(), requireAcceptance: false);
        if (s.Version != body.Version || body.Enabled && (!body.AcceptCosts || body.MonthlyCostLimit <= 0 || review is null || body.RateVersion != WhatsAppReminders.RateVersion(review))) return Conflict();
        if (!body.Enabled) await WhatsAppReminders.CancelPendingAsync(db, token);
        else if (s.Schedule != body.Schedule)
        {
            var leads = WhatsAppReminders.Leads(body.Schedule);
            var obsolete = await db.WhatsAppJobs.Where(x => x.Kind == "Reminder" && (x.Status == "Pending" || x.Status == "Processing") && !leads.Contains(x.LeadMinutes)).ToArrayAsync(token);
            foreach (var job in obsolete) WhatsAppReminders.Finish(job, job.Status == "Processing" ? "Unknown" : "Cancelled");
        }
        s.Enabled = body.Enabled; s.Schedule = body.Schedule; s.DailyLimit = body.DailyLimit; s.MonthlyLimit = body.MonthlyLimit;
        s.MonthlyCostLimit = body.MonthlyCostLimit; s.CostAcceptedAt = body.Enabled ? clock.GetUtcNow() : s.CostAcceptedAt; s.Version = Guid.NewGuid();
        if (body.Enabled) s.AcceptedRateVersion = WhatsAppReminders.RateVersion(review);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        Audit(ctx, body.Enabled ? "Enabled" : "Disabled");
        return Results.NoContent();
    }

    private static async Task<IResult> DisconnectAsync(VersionRequest body, HttpContext ctx, IAntiforgery csrf, AppDbContext db,
        UserManager<AppUser> users, WhatsAppReminders reminders, IWhatsAppCloudApi api)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx); var token = timeout.Token;
        string? accessToken; string? waba;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            if (await AuthorizeAsync(ctx, csrf, db, users, token, false) is null) return Results.Forbid();
            var s = await WhatsAppReminders.LockAsync(db, token);
            if (s.Version != body.Version) return Conflict();
            accessToken = reminders.Unprotect(s.ProtectedToken); waba = s.WabaId;
            s.Enabled = false; s.Status = "Disconnected"; s.ProtectedToken = null; s.WabaId = null; s.PhoneId = null; s.MaskedPhone = null;
            s.BusinessPhone = null; s.Coexistence = false; s.TemplateApproved = false; s.CostAcceptedAt = null; s.AcceptedRateVersion = null; s.StateHash = null; s.StateOwnerId = null; s.StateExpiresAt = null;
            s.Generation = Guid.NewGuid(); s.Version = Guid.NewGuid();
            await WhatsAppReminders.CancelPendingAsync(db, token);
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        }
        var remoteDisconnected = accessToken is null;
        Audit(ctx, "DisconnectedLocally");
        if (accessToken is not null && waba is not null)
        {
            try { remoteDisconnected = await api.DisconnectAsync(accessToken, waba, token); }
            catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException) { }
        }
        return Results.Ok(new { remoteDisconnected });
    }

}
