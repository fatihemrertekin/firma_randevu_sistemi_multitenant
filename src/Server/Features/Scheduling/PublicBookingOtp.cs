using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal interface IBookingOtpTransport
{
    Task DeliverAsync(Guid tenantId, Guid sendId, string phone, string code,
        Func<CancellationToken, Task<bool>> current, CancellationToken token);
}

// Taşıyıcı kesin hatayı ve belirsiz teslimatı bu hatayla bildirir.
internal sealed class BookingOtpDeliveryException : Exception;

internal sealed class PublicBookingOtp(AppDbContext db, PublicBookingQuotaKeys keys, TimeProvider clock)
{
    internal static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan ResendDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan BudgetWindow = TimeSpan.FromDays(1);
    private const int PhoneBudget = 5;
    private const int SessionBudget = 10;
    internal const int TenantBudget = 100;
    internal const int AttemptLimit = 5;

    internal enum SendResult { Reserved, Duplicate, Denied, Limited }
    internal const string Booking = "Booking";
    internal const string MyAppointments = "MyAppointments";
    internal sealed record Scope(Guid TenantId, Guid RequestKey, string Phone, string Session, string Purpose = Booking);

    internal async Task<SendResult> IssueAsync(Scope scope, Guid sendId, IBookingOtpTransport transport, CancellationToken token,
        Func<CancellationToken, Task>? confirmTenant = null)
    {
        var active = keys.Otp(scope.TenantId, scope.Phone, scope.Session);
        var retired = keys.PreviousOtp(scope.TenantId, scope.Phone, scope.Session);
        string code;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            await PublicBookingQuota.LockAsync(db, token);
            var now = clock.GetUtcNow();
            if (await RestoreSuspendedAsync(now, token)) throw new BookingOtpDeliveryException();
            var repeated = await db.PublicBookingOtpChallenges.FindAsync([sendId], token);
            if (repeated is not null)
                return repeated.RequestKey == scope.RequestKey && repeated.Purpose == scope.Purpose && Matches(repeated, active, retired)
                    ? SendResult.Duplicate : SendResult.Denied;
            var latest = await LatestAsync(scope, token);
            if (latest is not null)
            {
                if ((latest.SessionHash != active.Session && latest.SessionHash != retired?.Session) ||
                    latest.ConsumedAt is not null ||
                    latest.VerifiedAt is not null && latest.IssuedAt + CodeLifetime > now)
                    return SendResult.Denied;
                if (latest.IssuedAt + ResendDelay > now)
                    return SendResult.Limited;
            }

            var since = now - BudgetWindow;
            var sent = await db.PublicBookingOtpChallenges.AsNoTracking()
                .Where(x => x.IssuedAt > since).Select(x => new { x.PhoneHash, x.SessionHash, x.IssuedAt })
                .Take(TenantBudget).ToArrayAsync(token);
            if (sent.Length >= TenantBudget) return SendResult.Limited;
            if (sent.Any(x => !x.PhoneHash.StartsWith(active.KeyId, StringComparison.Ordinal) &&
                (retired is null || !x.PhoneHash.StartsWith(retired.Value.KeyId, StringComparison.Ordinal))))
                throw new PublicBookingQuotaKeyException();
            var samePhone = sent.Where(x => x.PhoneHash == active.Phone || x.PhoneHash == retired?.Phone).ToArray();
            if (samePhone.Length >= PhoneBudget || samePhone.Any(x => x.IssuedAt + ResendDelay > now) ||
                sent.Count(x => x.SessionHash == active.Session || x.SessionHash == retired?.Session) >= SessionBudget)
                return SendResult.Limited;

            code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
            if (latest is not null) latest.CodeHash = null;
            db.PublicBookingOtpChallenges.Add(new()
            {
                Id = sendId,
                RequestKey = scope.RequestKey,
                Purpose = scope.Purpose,
                PhoneHash = active.Phone,
                SessionHash = active.Session,
                CodeHash = keys.OtpCode(scope.TenantId, scope.RequestKey, sendId, code, retired: false, scope.Purpose),
                IssuedAt = now
            });
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
        }
        // Ayrılan bütçe zaman aşımında korunur. Aynı gönderim kimliğiyle taşıyıcı tekrar çağrılmaz.
        await transport.DeliverAsync(scope.TenantId, sendId, scope.Phone, code, async cancellation =>
        {
            if (confirmTenant is not null) await confirmTenant(cancellation);
            var now = clock.GetUtcNow();
            return !await RestoreSuspendedAsync(now, cancellation) && await db.PublicBookingOtpChallenges.AsNoTracking()
                .AnyAsync(x => x.Id == sendId && x.CodeHash != null && x.IssuedAt > now - CodeLifetime, cancellation);
        }, token);
        return SendResult.Reserved;
    }

    internal async Task<bool> VerifyAsync(Scope scope, Guid sendId, string code, CancellationToken token,
        Action<DateTimeOffset>? establishRecovery = null)
    {
        if ((scope.Purpose == MyAppointments) != (establishRecovery is not null))
            throw new InvalidOperationException("OTP doğrulama amacı geçersiz.");
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await PublicBookingQuota.LockAsync(db, token);
        var now = clock.GetUtcNow();
        if (await RestoreSuspendedAsync(now, token)) throw new BookingOtpDeliveryException();
        var challenge = await LatestAsync(scope, token);
        var active = keys.Otp(scope.TenantId, scope.Phone, scope.Session);
        var retired = keys.PreviousOtp(scope.TenantId, scope.Phone, scope.Session);
        if (challenge is null || challenge.Id != sendId || challenge.CodeHash is null ||
            challenge.IssuedAt + CodeLifetime <= now || !Matches(challenge, active, retired))
            return false;

        var codeHash = keys.OtpCode(scope.TenantId, scope.RequestKey, sendId, code, retired: challenge.PhoneHash != active.Phone, scope.Purpose);
        var valid = PublicRequestSecurity.Equal(challenge.CodeHash, codeHash);
        if (valid)
        {
            challenge.CodeHash = null;
            challenge.VerifiedAt = now;
            if (establishRecovery is not null)
            {
                challenge.ConsumedAt = now;
                establishRecovery(now);
            }
        }
        else if (++challenge.FailedAttempts >= AttemptLimit)
            challenge.CodeHash = null;
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return valid;
    }

    // Müşteri rezervasyon kilidi altında, randevuyla aynı transaction içinde tüketilir.
    internal async Task<bool> ConsumeAsync(Scope scope, DateTimeOffset now, CancellationToken token)
    {
        if (await RestoreSuspendedAsync(now, token)) return false;
        if (scope.Purpose != Booking) return false;
        var challenge = await LatestAsync(scope, token);
        if (challenge is null || challenge.VerifiedAt is null || challenge.ConsumedAt is not null ||
            challenge.IssuedAt + CodeLifetime <= now ||
            !Matches(challenge, keys.Otp(scope.TenantId, scope.Phone, scope.Session),
                keys.PreviousOtp(scope.TenantId, scope.Phone, scope.Session)))
            return false;
        challenge.ConsumedAt = now;
        return true;
    }

    private async Task<bool> RestoreSuspendedAsync(DateTimeOffset now, CancellationToken token)
    {
        var gate = await db.PublicBookingOtpRestoreGates.AsNoTracking().SingleOrDefaultAsync(token);
        return gate is null || gate.SuspendedUntil > now;
    }

    private Task<PublicBookingOtpChallenge?> LatestAsync(Scope scope, CancellationToken token) =>
        db.PublicBookingOtpChallenges.Where(x => x.RequestKey == scope.RequestKey && x.Purpose == scope.Purpose)
            .OrderByDescending(x => x.IssuedAt).FirstOrDefaultAsync(token);

    private static bool Matches(PublicBookingOtpChallenge challenge, PublicBookingQuotaKeys.OtpProof active,
        PublicBookingQuotaKeys.OtpProof? retired) =>
        challenge.PhoneHash == active.Phone && challenge.SessionHash == active.Session ||
        retired is { } previous && challenge.PhoneHash == previous.Phone && challenge.SessionHash == previous.Session;
}
