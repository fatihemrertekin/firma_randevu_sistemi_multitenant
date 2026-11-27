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
    internal static async Task<DateTimeOffset?> WaitAsync(AppDbContext db, string phone, string ip, DateTimeOffset now, CancellationToken token)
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
        Check(rows.Where(x => x.PhoneHash == PublicRequestSecurity.Hash(phone)), 3, 10, true);
        Check(rows.Where(x => x.IpHash == PublicRequestSecurity.Hash(ip)), 5, 20, false);
        Check(rows, 30, 200, false);
        return waits.Count == 0 ? null : waits.Max();
    }
    internal static void Record(AppDbContext db, string phone, string ip, DateTimeOffset now) => db.PublicBookingQuotaEvents.Add(new()
    { PhoneHash = PublicRequestSecurity.Hash(phone), IpHash = PublicRequestSecurity.Hash(ip), OccurredAt = now });
}
