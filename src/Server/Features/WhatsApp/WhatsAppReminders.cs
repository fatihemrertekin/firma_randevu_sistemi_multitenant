using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.WhatsApp;

public sealed class WhatsAppReminders(WhatsAppOptions options, IDataProtectionProvider protection, IWhatsAppCloudApi api,
    IServiceScopeFactory scopes, TimeProvider clock)
{
    internal CentralWhatsAppDispatch? CentralDispatch { get; init; }
    private IDataProtector Protector => protection.CreateProtector("WhatsApp.Connection.v1", options.InstanceId);
    public bool Enabled => options.Enabled;
    internal bool Matches(WhatsAppSettings settings) => options.Matches(settings);
    public string Protect(string value) => Protector.Protect(value);
    private IDataProtector ChallengeProtector(Guid appointment, Guid generation) => protection.CreateProtector("WhatsApp.ConsentChallenge.v1", options.InstanceId, appointment.ToString("N"), generation.ToString("N"));
    internal string ProtectChallenge(Guid appointment, Guid generation, string value) => ChallengeProtector(appointment, generation).Protect(value);
    internal string? UnprotectChallenge(WhatsAppConsentChallenge challenge)
    {
        try { return ChallengeProtector(challenge.AppointmentId, challenge.Generation).Unprotect(challenge.ProtectedToken); }
        catch (CryptographicException) { return null; }
    }
    public string? Unprotect(string? value)
    {
        try { return value is null ? null : Protector.Unprotect(value); }
        catch (CryptographicException) { return null; }
    }
    internal static string AccessHash(TenantRoute? route, Guid job, string value) =>
        Hash(route is null ? value : $"whatsapp:reminder-access:v1:{route.TenantId:D}:{job:D}:{value}");

    private IDataProtector AccessProtector(Guid job) => options.Synthetic
        ? protection.CreateProtector("WhatsApp.ReminderAccess.v1", options.InstanceId, job.ToString("D"))
        : Protector;

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    public static Task<WhatsAppSettings> LockAsync(AppDbContext db, CancellationToken token) =>
        db.WhatsAppSettings.FromSqlRaw("SELECT * FROM \"WhatsAppSettings\" WHERE \"Id\"=1 FOR UPDATE").SingleAsync(token);
    public static int[] Leads(string schedule) => schedule switch { "Day" => [1440], "TwoHours" => [120], _ => [1440, 120] };
    internal static CentralWhatsAppPurpose Purpose(WhatsAppJob job) => Purpose(job.Kind, job.LeadMinutes);
    private static CentralWhatsAppPurpose Purpose(string kind, int leadMinutes = 0) => kind switch
    {
        "Confirmation" => CentralWhatsAppPurpose.Confirmation,
        "Cancellation" => CentralWhatsAppPurpose.Cancellation,
        "Pending" => CentralWhatsAppPurpose.Pending,
        "Rescheduled" => CentralWhatsAppPurpose.Rescheduled,
        "Reminder" when leadMinutes == 1440 => CentralWhatsAppPurpose.Reminder24h,
        "Reminder" when leadMinutes == 120 => CentralWhatsAppPurpose.Reminder2h,
        _ => throw new InvalidOperationException("Bilinmeyen WhatsApp işi.")
    };
    private static string ExpectedStatus(string kind) => kind switch
    {
        "Pending" => "Pending",
        "Cancellation" => "Cancelled",
        _ => "Confirmed"
    };

    internal static Task<DateTime?> PreviousStartAsync(AppDbContext db, Appointment appointment, AppointmentTimeBlock block, CancellationToken token) =>
        (from move in db.AppointmentMoveCommands.AsNoTracking()
         join audit in db.AppointmentAudits.AsNoTracking() on move.AuditId equals audit.Id
         where move.AppointmentId == appointment.Id && audit.AppointmentId == appointment.Id && audit.AppointmentVersion == appointment.Version &&
             (audit.Kind == "Moved" || audit.Kind == "StaffMoved") && move.StartsAt == block.StartsAt &&
             move.PreviousStartsAt != null && move.PreviousStartsAt != move.StartsAt
         select move.PreviousStartsAt).SingleOrDefaultAsync(token);
    public static void Finish(WhatsAppJob job, string status)
    { job.Status = status; job.LeaseId = null; job.LeaseUntil = null; }
    // Çağıran randevu ve ayar kilitlerini tutar; izin oluşmadan verilen ret de kalıcıdır.
    internal static async Task RevokeConsentAsync(AppDbContext db, Appointment appointment, DateTimeOffset now, CancellationToken token)
    {
        var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
        if (consent is null)
        {
            consent = new()
            {
                AppointmentId = appointment.Id,
                PhoneHash = Hash(appointment.CustomerPhone),
                Source = "OptOut",
                TextVersion = WhatsAppConsentEndpoints.TextVersion,
                AcceptedAt = now,
                RevokedAt = now
            };
            db.WhatsAppConsents.Add(consent);
        }
        else consent.RevokedAt ??= now;
        var challenge = await db.WhatsAppConsentChallenges.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
        if (challenge is not null) { challenge.ConsumedAt ??= now; challenge.ProtectedToken = ""; }
        foreach (var job in await db.WhatsAppJobs.Where(x => x.AppointmentId == appointment.Id && (x.Status == "Pending" || x.Status == "Processing")).ToArrayAsync(token))
            Finish(job, job.StartedAt is null ? "Cancelled" : "Unknown");
    }
    public static string? RateVersion(WhatsAppOptions.Review? review) => review is null ? null : Hash(JsonSerializer.Serialize(review));
    public WhatsAppOptions.Review? Review(WhatsAppSettings settings, DateTimeOffset now, bool requireAcceptance = true)
    {
        if (!options.Configured || !options.Matches(settings) || settings.Status != "Connected" || settings.ProtectedToken is null || !settings.Coexistence || !settings.TemplateApproved) return null;
        var review = options.ReadReview(settings.WabaId, settings.PhoneId, now);
        return review is not null && (!settings.Enabled || !requireAcceptance ||
            settings.CostAcceptedAt >= review.VerifiedAt && settings.AcceptedRateVersion == RateVersion(review)) ? review : null;
    }
    public bool Ready(WhatsAppSettings settings, DateTimeOffset now) => Review(settings, now) is not null;

    // Çağıran randevu kilidini ve transaction'ını tutar; kilit sırası randevu → ayarlar → işlerdir.
    public async Task SyncAsync(AppDbContext db, Appointment appointment, AppointmentTimeBlock block, DateTimeOffset now, CancellationToken token,
        bool statusEvent = false, bool timeChanged = false, DateTimeOffset? statusDueAt = null)
    {
        if (!Enabled) return;
        var settings = await LockAsync(db, token);
        var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
        var jobs = await db.WhatsAppJobs.Where(x => x.AppointmentId == appointment.Id).ToArrayAsync(token);
        var starts = new DateTimeOffset(block.StartsAt);
        var recipientEligible = settings.Enabled && Ready(settings, now) && consent is not null &&
            consent.Generation == settings.Generation && consent.PhoneHash == Hash(appointment.CustomerPhone);
        var eligible = recipientEligible && block.Status == "Confirmed" && consent is not null &&
            WhatsAppConsentEndpoints.Allows(consent, CentralWhatsAppPurpose.Reminder24h);
        var kind = block.Status switch { "Pending" => "Pending", "Confirmed" => timeChanged ? "Rescheduled" : "Confirmation", "Cancelled" => "Cancellation", _ => null };
        var pendingOpen = block.PendingExpiresAt is { } deadline && deadline > now.UtcDateTime;
        bool StatusEligible(string jobKind) => CentralDispatch is not null && recipientEligible && consent is not null &&
            block.Status == ExpectedStatus(jobKind) && (jobKind != "Pending" || pendingOpen) &&
            WhatsAppConsentEndpoints.Allows(consent, Purpose(jobKind));
        var leads = Leads(settings.Schedule);
        foreach (var job in jobs.Where(x => x.Status == "Pending" || x.Status == "Processing"))
        {
            if (job.Kind != "Reminder")
            {
                if (!StatusEligible(job.Kind) || job.AppointmentVersion != appointment.Version ||
                    job.StartsAt != starts || job.Generation != settings.Generation)
                    Finish(job, job.Status == "Processing" ? "Unknown" : "Cancelled");
                continue;
            }
            if (!eligible || job.StartsAt != starts || job.Generation != settings.Generation || !leads.Contains(job.LeadMinutes))
                Finish(job, job.Status == "Processing" ? "Unknown" : "Cancelled");
            else job.AppointmentVersion = appointment.Version;
        }
        var eventDue = statusDueAt ?? now;
        if (statusEvent && kind is not null && StatusEligible(kind) && (kind == "Cancellation" ? eventDue <= starts : starts > now) &&
            !jobs.Any(x => x.Kind == kind && x.AppointmentVersion == appointment.Version))
            db.WhatsAppJobs.Add(new()
            {
                AppointmentId = appointment.Id,
                AppointmentVersion = appointment.Version,
                Generation = settings.Generation,
                Kind = kind,
                StartsAt = starts,
                DueAt = eventDue,
                NextAttemptAt = now
            });
        if (!eligible) return;
        foreach (var lead in leads)
        {
            var due = starts.AddMinutes(-lead);
            if (due < now || jobs.Any(x => x.StartsAt == starts && x.LeadMinutes == lead)) continue;
            db.WhatsAppJobs.Add(new()
            {
                AppointmentId = appointment.Id,
                AppointmentVersion = appointment.Version,
                Generation = settings.Generation,
                StartsAt = starts,
                LeadMinutes = lead,
                DueAt = due,
                NextAttemptAt = due
            });
        }
    }

    public static async Task CancelPendingAsync(AppDbContext db, CancellationToken token)
    {
        await db.WhatsAppJobs.Where(x => x.Status == "Pending").ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"), token);
        // Başlamış dış çağrı geri alınamaz; lease kaybı onu tekrar gönderilebilir yapmaz.
        await db.WhatsAppJobs.Where(x => x.Status == "Processing").ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Unknown")
            .SetProperty(x => x.LeaseId, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null), token);
    }

    private async Task ReconcileOneAsync(AppDbContext db, CancellationToken token)
    {
        var settings = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
        var now = clock.GetUtcNow();
        if (!settings.Enabled || !Ready(settings, now)) return;
        var leads = Leads(settings.Schedule);
        var id = await (from block in db.AppointmentTimeBlocks
                        join consent in db.WhatsAppConsents on block.AppointmentId equals consent.AppointmentId
                        where block.Status == "Confirmed" && consent.RevokedAt == null && consent.VerifiedAt != null && consent.Generation == settings.Generation &&
                        ((leads.Contains(1440) && block.StartsAt >= now.UtcDateTime.AddHours(24) && !db.WhatsAppJobs.Any(x => x.AppointmentId == block.AppointmentId && x.StartsAt.UtcDateTime == block.StartsAt && x.LeadMinutes == 1440)) ||
                         (leads.Contains(120) && block.StartsAt >= now.UtcDateTime.AddHours(2) && !db.WhatsAppJobs.Any(x => x.AppointmentId == block.AppointmentId && x.StartsAt.UtcDateTime == block.StartsAt && x.LeadMinutes == 120)))
                        orderby block.StartsAt, block.AppointmentId
                        select (Guid?)block.AppointmentId).FirstOrDefaultAsync(token);
        if (id is null) return;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={id} FOR UPDATE").SingleAsync(token);
        var current = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == id, token);
        await SyncAsync(db, appointment, current, now, token);
        await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
    }

    public async Task ProcessOneAsync(CancellationToken cancellationToken)
    {
        if (!Enabled) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(40)); var token = timeout.Token;
        await using var scope = scopes.CreateAsyncScope();
        await ProcessOneAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), null, token);
    }

    internal async Task ProcessOneAsync(AppDbContext db, TenantRequest? tenant, CancellationToken token)
    {
        if (!Enabled) return;
        if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
        await ReconcileOneAsync(db, token);
        if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
        db.ChangeTracker.Clear();
        WhatsAppJob? job;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            await LockAsync(db, token);
            var now = clock.GetUtcNow();
            await db.WhatsAppJobs.Where(x => x.Status == "Processing" && x.LeaseUntil <= now).ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.Status, "Unknown").SetProperty(x => x.LeaseId, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null), token);
            await db.WhatsAppJobs.Where(x => x.Status == "Pending" &&
                (x.DueAt.AddMinutes(15) <= now || x.Kind != "Cancellation" && x.StartsAt <= now))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Expired"), token);
            await db.WhatsAppJobs.Where(x => x.StartsAt.AddHours(24) <= now && x.ProtectedAccess != null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProtectedAccess, (string?)null).SetProperty(x => x.AccessHash, (string?)null), token);
            await db.WhatsAppConsentChallenges.Where(x => x.ExpiresAt <= now && x.ProtectedToken != "")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProtectedToken, ""), token);
            if (!options.DispatchEnabled) { await transaction.CommitAsync(token); return; }
            job = await db.WhatsAppJobs.AsNoTracking().Where(x => x.Status == "Pending" && x.NextAttemptAt <= now && x.DueAt <= now)
                .OrderBy(x => x.NextAttemptAt).ThenBy(x => x.Id).FirstOrDefaultAsync(token);
            await transaction.CommitAsync(token);
        }
        if (job is null) return;
        db.ChangeTracker.Clear();
        // Durum okumaları dış çağrıdır; transaction açıkken Meta'ya gidilmez.
        var connection = await db.WhatsAppSettings.AsNoTracking().SingleAsync(token);
        var accessToken = Unprotect(connection.ProtectedToken);
        WhatsAppAccount? account = null;
        if (connection.Enabled && Ready(connection, clock.GetUtcNow()) && accessToken is not null)
        {
            if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
            try { account = await api.InspectAsync(accessToken, connection.WabaId!, connection.PhoneId!, token); }
            catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                // Bağlantı kontrolü başarısızsa mesaj çağrısı yapılmadı; sıkı tekrar yerine kısa bekleme uygula.
                using var postpone = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await db.WhatsAppJobs.Where(x => x.Id == job.Id && x.Status == "Pending")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextAttemptAt, clock.GetUtcNow().AddSeconds(30)), postpone.Token);
                return;
            }
        }
        if (tenant is not null) await tenant.ConfirmCurrentAsync(token);
        WhatsAppAttempt? attempt = null;
        WhatsAppMessage? message = null;
        string? previousDate = null, previousTime = null;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            var appointment = await db.Appointments.FromSqlInterpolated($"SELECT * FROM \"Appointments\" WHERE \"Id\"={job.AppointmentId} FOR UPDATE").SingleAsync(token);
            var settings = await LockAsync(db, token);
            job = await db.WhatsAppJobs.SingleAsync(x => x.Id == job.Id, token);
            if (job.Status != "Pending") return;
            var block = await db.AppointmentTimeBlocks.SingleAsync(x => x.AppointmentId == appointment.Id, token);
            var consent = await db.WhatsAppConsents.SingleOrDefaultAsync(x => x.AppointmentId == appointment.Id, token);
            var now = clock.GetUtcNow();
            var review = Review(settings, now);
            var expectedStatus = ExpectedStatus(job.Kind);
            var previousStart = job.Kind == "Rescheduled" ? await PreviousStartAsync(db, appointment, block, token) : null;
            if (!settings.Enabled || review is null || settings.Generation != connection.Generation || settings.Generation != job.Generation ||
                appointment.Version != job.AppointmentVersion || block.Status != expectedStatus || block.StartsAt != job.StartsAt.UtcDateTime ||
                job.Kind == "Pending" && (block.PendingExpiresAt is null || block.PendingExpiresAt <= now.UtcDateTime) ||
                job.Kind == "Rescheduled" && previousStart is null ||
                job.Kind != "Reminder" && (CentralDispatch is null || tenant is null) ||
                consent is null || !WhatsAppConsentEndpoints.Allows(consent, Purpose(job)) ||
                consent.Generation != settings.Generation || consent.PhoneHash != Hash(appointment.CustomerPhone)) Finish(job, "Cancelled");
            else if (account is not { Coexistence: true, TemplateApproved: true })
            {
                settings.Enabled = false; settings.Status = "ReauthorizationRequired"; settings.Version = Guid.NewGuid();
                await CancelPendingAsync(db, token); Finish(job, "Cancelled");
            }
            else if (now >= job.DueAt.AddMinutes(15) || job.Kind != "Cancellation" && now >= job.StartsAt) Finish(job, "Expired");
            else
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);
                var local = TimeZoneInfo.ConvertTime(now, zone);
                var day = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local.Date, zone));
                var month = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(new DateTime(local.Year, local.Month, 1), zone));
                var daily = await db.WhatsAppAttempts.CountAsync(x => x.StartedAt >= day, token);
                var monthly = await db.WhatsAppAttempts.CountAsync(x => x.StartedAt >= month, token);
                var cost = await db.WhatsAppAttempts.Where(x => x.StartedAt >= month && x.Currency == review.Currency).SumAsync(x => (decimal?)x.ReservedCost, token) ?? 0;
                var mixedCurrency = await db.WhatsAppAttempts.AnyAsync(x => x.StartedAt >= month && x.Currency != review.Currency, token);
                if (daily >= settings.DailyLimit || monthly >= settings.MonthlyLimit || mixedCurrency || cost + review.MaximumUnitCost > settings.MonthlyCostLimit)
                    Finish(job, "Budget");
                else
                {
                    var lease = Guid.NewGuid();
                    job.Status = "Processing"; job.LeaseId = lease; job.LeaseUntil = now.AddMinutes(1);
                    job.StartedAt ??= now; job.Attempts++;
                    job.ReservedCost += review.MaximumUnitCost; job.Currency = review.Currency; job.RateReference = review.RateSource;
                    attempt = new() { Id = lease, JobId = job.Id, Number = job.Attempts, StartedAt = now, Currency = review.Currency, ReservedCost = review.MaximumUnitCost };
                    db.WhatsAppAttempts.Add(attempt);
                    var linkSuffix = "";
                    if (CentralDispatch is null)
                    {
                        string secret;
                        if (job.AccessHash is null)
                        {
                            secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
                            job.AccessHash = AccessHash(tenant?.Route, job.Id, secret);
                            job.ProtectedAccess = AccessProtector(job.Id).Protect(secret);
                        }
                        else secret = AccessProtector(job.Id).Unprotect(job.ProtectedAccess ?? "");
                        linkSuffix = (tenant is null ? "" : $"{tenant.Route.Slug}/hatirlatma/") + job.Id + "#" + secret;
                    }
                    var start = TimeZoneInfo.ConvertTime(job.StartsAt, zone);
                    if (previousStart is { } oldStart)
                    {
                        var previousLocal = TimeZoneInfo.ConvertTime(new DateTimeOffset(oldStart), zone);
                        previousDate = previousLocal.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
                        previousTime = previousLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
                    }
                    var business = await db.BusinessProfiles.AsNoTracking().SingleAsync(token);
                    message = new(appointment.CustomerPhone, appointment.CustomerName, business.Name, start.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                        start.ToString("HH:mm", CultureInfo.InvariantCulture),
                        linkSuffix, job.Id, block.ServiceName);
                }
            }
            await db.SaveChangesAsync(token); await transaction.CommitAsync(token);
        }
        if (message is null || attempt is null || accessToken is null) return;
        var result = new WhatsAppSendResult("Unknown");
        try
        {
            var purpose = Purpose(job);
            var expectedStatus = ExpectedStatus(job.Kind);
            var reminder = job.Kind == "Reminder";
            async Task<bool> StillCurrent(CancellationToken cancellation)
            {
                if (tenant is null) return true;
                var now = clock.GetUtcNow();
                var leaseCurrent = await (from current in db.WhatsAppJobs
                                          join settings in db.WhatsAppSettings on current.Generation equals settings.Generation
                                          join appointment in db.Appointments on current.AppointmentId equals appointment.Id
                                          join block in db.AppointmentTimeBlocks on appointment.Id equals block.AppointmentId
                                          join consent in db.WhatsAppConsents on appointment.Id equals consent.AppointmentId
                                          where current.Id == job.Id && current.Status == "Processing" && current.LeaseId == attempt.Id &&
                                              current.LeaseUntil > now && current.DueAt.AddMinutes(15) > now &&
                                              (current.Kind == "Cancellation" || current.StartsAt > now) &&
                                              settings.Enabled && settings.Status == "Connected" && settings.Version == connection.Version &&
                                              current.AppointmentVersion == appointment.Version && current.Kind == job.Kind && block.Status == expectedStatus &&
                                              (current.Kind != "Pending" || block.PendingExpiresAt > now.UtcDateTime) &&
                                              block.StartsAt == current.StartsAt.UtcDateTime &&
                                              consent.Generation == current.Generation && consent.RevokedAt == null && consent.VerifiedAt != null &&
                                              consent.Source == "WhatsAppWebhook" &&
                                              (reminder && consent.TextVersion == WhatsAppConsentEndpoints.TextVersion ||
                                               consent.TextVersion == WhatsAppConsentEndpoints.UtilityTextVersion)
                                          select new { consent.AcceptedAt, consent.PhoneHash, appointment.CustomerPhone })
                    .SingleOrDefaultAsync(cancellation);
                await tenant.ConfirmCurrentAsync(cancellation);
                if (leaseCurrent is null || leaseCurrent.CustomerPhone != message.Phone ||
                    leaseCurrent.PhoneHash != Hash(message.Phone) || Review(connection, clock.GetUtcNow()) is null) return false;
                if (CentralDispatch is null) return true;
                var gate = await db.PublicBookingOtpRestoreGates.AsNoTracking().SingleOrDefaultAsync(cancellation);
                return gate is not null && (gate.SuspendedUntil is null ||
                    gate.SuspendedUntil <= now && leaseCurrent.AcceptedAt > gate.SuspendedUntil.Value.AddHours(-24));
            }
            if (CentralDispatch is not null && tenant is not null)
            {
                result = await CentralDispatch.SendAsync(tenant.Route.TenantId, job.Id, new(purpose, message.Phone, Appointment: message,
                    PreviousDate: previousDate, PreviousTime: previousTime),
                    StillCurrent, token);
            }
            else
            {
                if (!await StillCurrent(token)) throw new TenantTargetException();
                result = await api.SendAsync(accessToken, connection.PhoneId!, message, token);
            }
        }
        catch (TenantTargetException) when (tenant is not null) { result = new("Cancelled"); }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or TimeoutException or JsonException) { }
        using var acknowledgement = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var ack = acknowledgement.Token;
        await using (var transaction = await db.Database.BeginTransactionAsync(ack))
        {
            var settings = await LockAsync(db, ack);
            await db.Entry(settings).ReloadAsync(ack);
            await db.Entry(job).ReloadAsync(ack); await db.Entry(attempt).ReloadAsync(ack);
            attempt.Outcome = result.Outcome; attempt.ProviderId = result.ProviderId;
            if (result.ProviderId is not null && job.ProviderId is null) job.ProviderId = result.ProviderId;
            if (job.Status == "Processing" && job.LeaseId == attempt.Id)
            {
                var now = clock.GetUtcNow();
                if (result.Outcome is "Cancelled" or "Budget") Finish(job, result.Outcome);
                else if (job.LeaseUntil <= now) Finish(job, "Unknown");
                else if (CentralDispatch is null && result.Outcome == "TemporaryFailure" && job.Attempts < 3 && now.AddSeconds(30 * job.Attempts) < job.DueAt.AddMinutes(15))
                {
                    Finish(job, "Pending"); job.NextAttemptAt = now.AddSeconds(30 * job.Attempts);
                }
                else Finish(job, result.Outcome is "Accepted" or "Unknown" ? result.Outcome : "Failed");
            }
            if (result.Outcome == "InvalidToken" && settings.Generation == connection.Generation)
            {
                settings.Enabled = false; settings.Status = "ReauthorizationRequired"; settings.Version = Guid.NewGuid();
                await CancelPendingAsync(db, ack);
            }
            await db.SaveChangesAsync(ack); await transaction.CommitAsync(ack);
        }
    }
}
