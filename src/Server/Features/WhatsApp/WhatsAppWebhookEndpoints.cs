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
            Challenge(ctx, options.Enabled ? options.VerifyToken : "")).AllowAnonymous().RequireRateLimiting("public-booking");
        app.MapPost("/api/whatsapp-reminders/webhook", ReceiveAsync).AllowAnonymous().RequireRateLimiting("appointments");
        app.MapWhatsAppReminderViewEndpoints();
    }

    internal static void MapWhatsAppReminderViewEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/whatsapp-reminders/view/{id:guid}", ViewAsync).AllowAnonymous().RequireRateLimiting("public-booking");
        app.MapPost("/api/whatsapp-reminders/view/{id:guid}/revoke", (Guid id, HttpContext ctx, IAntiforgery csrf,
            AppDbContext db, TimeProvider clock) => PublicRequestSecurity.ExecuteAsync<object>(ctx, csrf, true,
                (_, token) => RevokeAsync(id, ctx, db, clock, token))).AllowAnonymous().RequireRateLimiting("booking-verification");
    }

    private const string WebhookPath = "/api/whatsapp-reminders/webhook";

    internal static void MapSyntheticWhatsAppWebhook(this RouteGroupBuilder endpoints)
    {
        endpoints.MapGet(WebhookPath, (HttpContext ctx, SyntheticWhatsAppAccounts accounts) =>
            ctx.Request.Path.Value == WebhookPath ? Challenge(ctx, accounts.VerifyToken) : Results.NotFound())
            .AllowAnonymous().RequireRateLimiting("public-booking");
        endpoints.MapPost(WebhookPath, ReceiveSyntheticAsync).AllowAnonymous().RequireRateLimiting("appointments");
    }

    internal static void MapCentralWhatsAppWebhook(this RouteGroupBuilder endpoints)
    {
        const string path = "/api/whatsapp-reminders/central-webhook";
        endpoints.MapGet(path, (HttpContext ctx, CentralWhatsAppSender sender) => Challenge(ctx, sender.VerifyToken))
            .AllowAnonymous().RequireRateLimiting("public-booking");
        endpoints.MapPost(path, ReceiveCentralAsync).AllowAnonymous().RequireRateLimiting("appointments");
    }

    private static async Task<IResult> ReceiveCentralAsync(HttpContext ctx, CentralWhatsAppSender sender,
        CentralWhatsAppLedger ledger, TenantResolver resolver, IServiceScopeFactory scopes, TimeProvider clock,
        ILoggerFactory loggerFactory, IConfiguration configuration)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        var token = timeout.Token;
        var diagnostics = new MetaWhatsAppDiagnostics(loggerFactory,
            configuration.GetValue<bool>("WhatsApp:SupportTraceLoggingEnabled"));
        try
        {
            return await ReadCentralStatusesCoreAsync(ctx, sender, async (receipt, provider, status, occurred, envelope) =>
            {
                var route = await ledger.RecordAsync(receipt, provider, status, occurred, token);
                if (route is null || route.Purpose is not (CentralWhatsAppPurpose.Reminder24h or CentralWhatsAppPurpose.Reminder2h or
                    CentralWhatsAppPurpose.Confirmation or CentralWhatsAppPurpose.Cancellation or CentralWhatsAppPurpose.Pending or
                    CentralWhatsAppPurpose.Rescheduled)) return;
                var slug = await resolver.FindCentralWhatsAppSlugAsync(route.TenantId, token);
                if (slug is null) return;
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var handled = await resolver.ExecuteAsync(services, TenantSurface.Booking, slug, true, route.TenantId, async work =>
                {
                    var db = services.GetRequiredService<AppDbContext>();
                    await using var tx = await db.Database.BeginTransactionAsync(work);
                    await WhatsAppReminders.LockAsync(db, work);
                    var job = await db.WhatsAppJobs.SingleOrDefaultAsync(x => x.Id == route.JobId, work);
                    var gate = await db.PublicBookingOtpRestoreGates.AsNoTracking().SingleOrDefaultAsync(work);
                    if (job?.StartedAt is not { } started || gate is null ||
                        gate.SuspendedUntil is { } until && started <= until.AddHours(-24) ||
                        job.Status is "Pending" or "Budget" or "Cancelled" or "Expired" ||
                        WhatsAppReminders.Purpose(job) != route.Purpose ||
                        job.ProviderId is not null && job.ProviderId != provider) return;
                    var previous = Enum.TryParse<CentralWhatsAppStatus>(job.Status, out var prior) ? prior : CentralWhatsAppStatus.Unknown;
                    if (route.Status > previous)
                    {
                        job.ProviderId = provider;
                        WhatsAppReminders.Finish(job, route.Status.ToString());
                        await services.GetRequiredService<TenantRequest>().ConfirmCurrentAsync(work);
                        await db.SaveChangesAsync(work);
                    }
                    await tx.CommitAsync(work);
                    if (status == CentralWhatsAppStatus.Failed && route.Status == CentralWhatsAppStatus.Failed &&
                        route.Status > previous)
                        diagnostics.SignedFailure(route.Purpose.ToString(), receipt, envelope);
                }, token);
                if (!handled) throw new TenantTargetException();
            }, token, async (value, message, tenantId) =>
            {
                var slug = await resolver.FindCentralWhatsAppSlugAsync(tenantId, token);
                if (slug is null) return;
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var handled = await resolver.ExecuteAsync(services, TenantSurface.Booking, slug, true, tenantId, async work =>
                {
                    var tenant = services.GetRequiredService<TenantRequest>();
                    var db = services.GetRequiredService<AppDbContext>();
                    var reminders = services.GetRequiredService<WhatsAppReminders>();
                    await tenant.ConfirmCurrentAsync(work);
                    await WhatsAppConsentEndpoints.AcceptAsync(sender.WabaId, sender.PhoneId, value, message, db,
                        reminders, clock, work, centralTenant: tenant);
                }, token);
                if (!handled) throw new TenantTargetException();
            });
        }
        catch (Exception e) when (TenantResolver.IsUnavailable(e, ctx.RequestAborted))
        {
            return Results.StatusCode(503);
        }
    }

    internal static Task<IResult> ReadCentralStatusesAsync(HttpContext ctx, CentralWhatsAppSender sender,
        Func<Guid, string, CentralWhatsAppStatus, DateTimeOffset, Task> apply, CancellationToken token,
        Func<JsonElement, JsonElement, Guid, Task>? acceptConsent = null) =>
        ReadCentralStatusesCoreAsync(ctx, sender, (receipt, provider, status, occurred, _) =>
            apply(receipt, provider, status, occurred), token, acceptConsent);

    private static Task<IResult> ReadCentralStatusesCoreAsync(HttpContext ctx, CentralWhatsAppSender sender,
        Func<Guid, string, CentralWhatsAppStatus, DateTimeOffset, JsonElement, Task> apply, CancellationToken token,
        Func<JsonElement, JsonElement, Guid, Task>? acceptConsent = null) =>
        ReadSignedAsync(ctx, sender.SigningKey, token, async changes =>
        {
            if (changes.Any(change => change.Waba != sender.WabaId || change.Phone != sender.PhoneId))
                return Results.Conflict();
            foreach (var change in changes)
            {
                if (acceptConsent is not null)
                    foreach (var message in WhatsAppConsentEndpoints.ConsentMessages(change.Value))
                        if (WhatsAppConsentEndpoints.ConsentProof(message) is { } proof &&
                            WhatsAppConsentEndpoints.UtilityTenant(proof, sender) is { } tenant)
                            await acceptConsent(change.Value, message, tenant);
                if (!change.Value.TryGetProperty("statuses", out var values) || values.ValueKind != JsonValueKind.Array) continue;
                foreach (var value in values.EnumerateArray())
                {
                    if (!value.TryGetProperty("biz_opaque_callback_data", out var correlation) || !Guid.TryParse(correlation.GetString(), out var receipt) ||
                        !value.TryGetProperty("id", out var id) || id.GetString() is not { Length: > 0 and <= 256 } provider ||
                        !value.TryGetProperty("timestamp", out var time) || !long.TryParse(time.GetString(), out var seconds) ||
                        seconds < 0 || seconds > 253402300799 || !value.TryGetProperty("status", out var state)) continue;
                    var status = state.GetString() switch
                    {
                        "sent" => CentralWhatsAppStatus.Accepted,
                        "failed" => CentralWhatsAppStatus.Failed,
                        "delivered" => CentralWhatsAppStatus.Delivered,
                        "read" => CentralWhatsAppStatus.Read,
                        _ => CentralWhatsAppStatus.Unknown
                    };
                    if (status > CentralWhatsAppStatus.Unknown)
                        await apply(receipt, provider, status, DateTimeOffset.FromUnixTimeSeconds(seconds), value);
                }
            }
            return Results.Ok();
        });

    private static IResult Challenge(HttpContext ctx, string verifyToken)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var verify = ctx.Request.Query["hub.verify_token"];
        var challenge = ctx.Request.Query["hub.challenge"];
        return verifyToken.Length >= 32 && ctx.Request.Query["hub.mode"] == "subscribe" && verify.Count == 1 &&
            verify[0] is { Length: <= 256 } supplied && challenge.Count == 1 && challenge[0] is { Length: > 0 and <= 256 } value &&
            CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(supplied), System.Text.Encoding.UTF8.GetBytes(verifyToken))
            ? Results.Text(value) : Results.Unauthorized();
    }

    private static async Task<IResult> ReceiveAsync(HttpContext ctx, WhatsAppOptions options, AppDbContext db,
        WhatsAppReminders reminders, TimeProvider clock, ILoggerFactory loggerFactory)
    {
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        return await ReadSignedAsync(ctx, options.Enabled ? options.AppSecret : "", timeout.Token, async changes =>
        {
            foreach (var change in changes)
                await WhatsAppConsentEndpoints.ReceiveAsync(change.Waba, change.Phone, change.Value, db, reminders, clock, timeout.Token);
            await ApplyStatusesAsync(changes, db, clock, timeout.Token,
                diagnostics: new MetaWhatsAppDiagnostics(loggerFactory, options.SupportTraceLoggingEnabled));
            return Results.Ok();
        });
    }

    private static async Task<IResult> ReceiveSyntheticAsync(HttpContext ctx, SyntheticWhatsAppAccounts accounts,
        TenantResolver resolver, IServiceScopeFactory scopes, TimeProvider clock)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        using var timeout = AppointmentEndpoints.Timeout(ctx);
        var token = timeout.Token;
        if (ctx.Request.Path.Value != WebhookPath) return Results.NotFound();
        return await ReadSignedAsync(ctx, accounts.SigningKey, token, async changes =>
        {
            var mapped = changes.Select(change => (Account: accounts.Find(change.Waba, change.Phone), Change: change)).ToArray();
            if (mapped.Any(item => item.Account is null)) return Results.Conflict();
            var stale = false;
            foreach (var batch in mapped.GroupBy(item => item.Account!))
            {
                var account = batch.Key;
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                try
                {
                    var handled = await resolver.ExecuteAsync(services, TenantSurface.Booking, account.Slug, true, account.TenantId,
                        async work =>
                        {
                            var db = services.GetRequiredService<AppDbContext>();
                            var tenant = services.GetRequiredService<TenantRequest>();
                            var options = services.GetRequiredService<WhatsAppOptions>();
                            var connection = await db.WhatsAppSettings.AsNoTracking().SingleAsync(work);
                            if (connection.Status != "Connected" || !options.Matches(connection))
                            {
                                stale = true;
                                return;
                            }

                            var reminders = services.GetRequiredService<WhatsAppReminders>();
                            var events = batch.Select(item => item.Change).ToArray();
                            foreach (var change in events)
                            {
                                await tenant.ConfirmCurrentAsync(work);
                                await WhatsAppConsentEndpoints.ReceiveAsync(change.Waba, change.Phone, change.Value,
                                    db, reminders, clock, work, account.Generation);
                            }
                            await tenant.ConfirmCurrentAsync(work);
                            if (!CentralWhatsAppDispatch.Enabled(services.GetRequiredService<IConfiguration>()) &&
                                !await ApplyStatusesAsync(events, db, clock, work, account.Generation)) stale = true;
                        }, token);
                    if (!handled) return Results.StatusCode(503);
                }
                catch (Exception error) when (TenantResolver.IsUnavailable(error, ctx.RequestAborted))
                {
                    return Results.StatusCode(503);
                }
            }
            return stale ? Results.Conflict() : Results.Ok();
        });
    }

    private sealed record Change(string Waba, string Phone, JsonElement Value);

    private static async Task<IResult> ReadSignedAsync(HttpContext ctx, string signingKey, CancellationToken token,
        Func<IReadOnlyList<Change>, Task<IResult>> apply)
    {
        if (signingKey.Length < 16) return Results.Unauthorized();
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
        if (!CryptographicOperations.FixedTimeEquals(supplied, HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(signingKey), payload))) return Results.Unauthorized();
        try
        {
            using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 24 });
            if (!json.RootElement.TryGetProperty("object", out var kind) || kind.GetString() != "whatsapp_business_account" ||
                !json.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array) return Results.BadRequest();
            var changesToApply = new List<Change>();
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("id", out var business) || business.GetString() is not { } waba ||
                    !entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) continue;
                foreach (var change in changes.EnumerateArray())
                {
                    if (!change.TryGetProperty("field", out var field) || field.GetString() != "messages" ||
                        !change.TryGetProperty("value", out var value) || !value.TryGetProperty("metadata", out var metadata) ||
                        !metadata.TryGetProperty("phone_number_id", out var phone) || phone.GetString() is not { } phoneId) continue;
                    changesToApply.Add(new(waba, phoneId, value));
                    if (changesToApply.Count > 64) return Results.BadRequest();
                }
            }
            return await apply(changesToApply);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return Results.BadRequest(); }
    }

    private static async Task<bool> ApplyStatusesAsync(IReadOnlyList<Change> changes, AppDbContext db, TimeProvider clock,
        CancellationToken token, Guid? expectedGeneration = null, MetaWhatsAppDiagnostics? diagnostics = null)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var settings = await WhatsAppReminders.LockAsync(db, token);
        if (expectedGeneration is not null && (settings.Generation != expectedGeneration || settings.Status != "Connected"))
            return false;
        List<(Guid Job, CentralWhatsAppPurpose Purpose, JsonElement Status)>? failures = diagnostics is null ? null : [];
        foreach (var change in changes)
        {
            if (change.Waba != settings.WabaId || change.Phone != settings.PhoneId ||
                !change.Value.TryGetProperty("statuses", out var statuses) || statuses.ValueKind != JsonValueKind.Array) continue;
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
                if (next == "Failed" && job.Status is not ("Failed" or "Delivered" or "Read"))
                    failures?.Add((job.Id, WhatsAppReminders.Purpose(job), status));
                if (job.Status != "Read" && (job.Status != "Delivered" || next == "Read")) WhatsAppReminders.Finish(job, next);
            }
        }
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        if (failures is not null)
            foreach (var failure in failures)
                diagnostics!.SignedFailure(failure.Purpose.ToString(), failure.Job, failure.Status);
        return true;
    }

    private static async Task<WhatsAppJob?> AuthorizedJobAsync(Guid id, HttpContext ctx, AppDbContext db, TimeProvider clock, CancellationToken token)
    {
        var header = ctx.Request.Headers.Authorization;
        if (header.Count != 1 || header[0] is not { Length: 50 } value || !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var route = TenantPublicBookingEndpoints.IsBookingApi(ctx)
            ? ctx.RequestServices.GetRequiredService<TenantRequest>().Route : null;
        var hash = WhatsAppReminders.AccessHash(route, id, value[7..]);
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
        if (job is null) return Results.StatusCode(403);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={job.AppointmentId} FOR UPDATE").SingleAsync(token);
        await WhatsAppReminders.LockAsync(db, token);
        if (await AuthorizedJobAsync(id, ctx, db, clock, token) is null) return Results.StatusCode(403);
        await WhatsAppReminders.RevokeConsentAsync(db, appointment, clock.GetUtcNow(), token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        return Results.NoContent();
    }
}
