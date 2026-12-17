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
        string phone, string ip, DateTimeOffset now, CancellationToken token, string? session = null,
        string[]? previousNetworkForms = null)
    {
        var day = Day(now); var window = now.AddMinutes(-15); var since = window < day ? window : day;
        var windowRows = db.PublicBookingQuotaEvents.AsNoTracking().Where(x => x.OccurredAt >= since).OrderBy(x => x.OccurredAt);
        var rows = session is null
            ? await windowRows.Select(x => new PublicBookingQuotaEvent
            {
                Id = x.Id,
                PhoneHash = x.PhoneHash,
                IpHash = x.IpHash,
                OccurredAt = x.OccurredAt
            }).ToArrayAsync(token)
            : await windowRows.ToArrayAsync(token);
        var waits = new List<DateTimeOffset>();
        void Check(IEnumerable<PublicBookingQuotaEvent> source, int rolling, int daily, bool cooldown)
        {
            var items = source.ToArray(); var recent = items.Where(x => x.OccurredAt > window).ToArray();
            if (recent.Length >= rolling) waits.Add(recent[^rolling].OccurredAt.AddMinutes(15));
            if (items.Count(x => x.OccurredAt >= day) >= daily) waits.Add(Day(now.AddDays(1)));
            if (cooldown && items.LastOrDefault() is { } last && last.OccurredAt.AddSeconds(60) > now) waits.Add(last.OccurredAt.AddSeconds(60));
        }
        var current = keys?.Create(tenant, phone, ip, session);
        var previous = keys?.Previous(tenant, phone, ip, session);
        var legacyPhone = PublicRequestSecurity.Hash(phone);
        var networks = (previousNetworkForms ?? []).Append(ip).Distinct(StringComparer.Ordinal);
        var legacyIps = networks.Select(PublicRequestSecurity.Hash).ToHashSet(StringComparer.Ordinal);
        var keyedIps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var network in networks)
        {
            if (keys?.Create(tenant, phone, network) is { } active) keyedIps.Add(active.Ip);
            if (keys?.Previous(tenant, phone, network) is { } retired) keyedIps.Add(retired.Ip);
        }
        foreach (var row in rows)
        {
            if (row.Id.Version == 4 || (row.OccurredAt <= window && row.OccurredAt < day)) continue;
            if (row.Id.Version != 8 || current is null || (!row.PhoneHash.StartsWith(current.Value.KeyId, StringComparison.Ordinal) &&
                (previous is null || !row.PhoneHash.StartsWith(previous.Value.KeyId, StringComparison.Ordinal))))
                throw new PublicBookingQuotaKeyException();
        }
        Check(rows.Where(x => x.Id.Version == 4 ? x.PhoneHash == legacyPhone :
            x.PhoneHash == current?.Phone || x.PhoneHash == previous?.Phone), 3, 10, true);
        // A valid browser signal allows shared networks extra room, while its own limit follows network changes.
        Check(rows.Where(x => x.Id.Version == 4 ? legacyIps.Contains(x.IpHash) : keyedIps.Contains(x.IpHash)),
            session is null ? 5 : 15, session is null ? 20 : 60, false);
        if (session is not null)
            Check(rows.Where(x => x.SessionHash is not null &&
                (x.SessionHash == current?.Session || x.SessionHash == previous?.Session)), 5, 20, false);
        Check(rows, 30, 200, false);
        return waits.Count == 0 ? null : waits.Max();
    }

    internal static Task RecordLegacyAsync(AppDbContext db, string phone, string ip, DateTimeOffset now, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public."PublicBookingQuotaEvents" ("Id", "PhoneHash", "IpHash", "OccurredAt")
            VALUES ({Guid.NewGuid()}, {PublicRequestSecurity.Hash(phone)}, {PublicRequestSecurity.Hash(ip)}, {now});
            """, token);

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
            SessionHash = hashes.Session,
            OccurredAt = now
        });
    }
}
