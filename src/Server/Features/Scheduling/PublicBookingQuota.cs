using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Scheduling;

internal static class PublicBookingQuota
{
    internal static async Task LockAsync(AppDbContext db, CancellationToken token)
    {
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(710513)", token);
    }
    private static DateTimeOffset Day(DateTimeOffset now) => new(TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTime(now, AppointmentRules.Istanbul).Date, AppointmentRules.Istanbul));
    internal static async Task<DateTimeOffset?> WaitAsync(AppDbContext db, PublicBookingQuotaKeys? keys, Guid tenant,
        string phone, string ip, DateTimeOffset now, CancellationToken token)
    {
        var day = Day(now); var window = now.AddMinutes(-15); var since = window < day ? window : day;
        var rows = await db.PublicBookingQuotaEvents.AsNoTracking().Where(x => x.OccurredAt >= since).OrderBy(x => x.OccurredAt).ToArrayAsync(token);
        var waits = new List<DateTimeOffset>();
        void Check(IEnumerable<PublicBookingQuotaEvent> source, int rolling, int daily, bool cooldown)
        {
            var items = source.ToArray(); var recent = items.Where(x => x.OccurredAt > window).ToArray();
            if (recent.Length >= rolling) waits.Add(recent[^rolling].OccurredAt.AddMinutes(15));
            if (items.Count(x => x.OccurredAt >= day) >= daily) waits.Add(Day(now.AddDays(1)));
            if (cooldown && items.LastOrDefault() is { } last && last.OccurredAt.AddSeconds(60) > now) waits.Add(last.OccurredAt.AddSeconds(60));
        }
        var current = keys?.Create(tenant, phone, ip);
        var previous = keys?.Previous(tenant, phone, ip);
        var legacyPhone = PublicRequestSecurity.Hash(phone);
        var legacyIp = PublicRequestSecurity.Hash(ip);
        foreach (var row in rows)
        {
            if (row.Id.Version == 4 || (row.OccurredAt <= window && row.OccurredAt < day)) continue;
            if (row.Id.Version != 8 || current is null || (!row.PhoneHash.StartsWith(current.Value.KeyId, StringComparison.Ordinal) &&
                (previous is null || !row.PhoneHash.StartsWith(previous.Value.KeyId, StringComparison.Ordinal))))
                throw new PublicBookingQuotaKeyException();
        }
        Check(rows.Where(x => x.Id.Version == 4 ? x.PhoneHash == legacyPhone :
            x.PhoneHash == current?.Phone || x.PhoneHash == previous?.Phone), 3, 10, true);
        Check(rows.Where(x => x.Id.Version == 4 ? x.IpHash == legacyIp :
            x.IpHash == current?.Ip || x.IpHash == previous?.Ip), 5, 20, false);
        Check(rows, 30, 200, false);
        return waits.Count == 0 ? null : waits.Max();
    }

    internal static void RecordLegacy(AppDbContext db, string phone, string ip, DateTimeOffset now) =>
        db.PublicBookingQuotaEvents.Add(new()
        {
            PhoneHash = PublicRequestSecurity.Hash(phone),
            IpHash = PublicRequestSecurity.Hash(ip),
            OccurredAt = now
        });

    internal static void Record(AppDbContext db, PublicBookingQuotaKeys.Entry hashes, DateTimeOffset now)
    {
        // Legacy events use UUID v4. The custom v8 layout marks the HMAC format without a schema change.
        Span<byte> id = stackalloc byte[16];
        RandomNumberGenerator.Fill(id);
        id[6] = (byte)((id[6] & 0x0f) | 0x80);
        id[8] = (byte)((id[8] & 0x3f) | 0x80);
        db.PublicBookingQuotaEvents.Add(new()
        {
            Id = new Guid(id, bigEndian: true),
            PhoneHash = hashes.Phone,
            IpHash = hashes.Ip,
            OccurredAt = now
        });
    }
}
