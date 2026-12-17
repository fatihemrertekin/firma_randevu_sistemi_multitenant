using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Server.Features.Scheduling;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class PublicBookingAbuseTests
{
    [Fact]
    public async Task OnlyActivePublicAppointmentsConsumeThePhoneLimits()
    {
        var token = TestContext.Current.CancellationToken;
        await using var fixture = new BookingTestFixture.Fixture();
        await fixture.StartAsync();
        await using var db = fixture.Db();
        using var client = fixture.Client();
        const string phone = "+905000000099";

        async Task<PublicAppointmentEndpoints.Response> Reserve(string startsAt)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments")
            {
                Content = JsonContent.Create(fixture.Request(phone) with { StartsAt = startsAt })
            };
            request.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync(client));
            using var response = await client.SendAsync(request, token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            fixture.Clock.Now = fixture.Clock.Now.AddMinutes(1);
            return Assert.IsType<PublicAppointmentEndpoints.Response>(
                await response.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(token));
        }
        Task<bool> AtLimit(bool manual, DateTime? now = null) =>
            PublicBookingAbuse.AtActiveLimitAsync(db, phone, manual, now ?? fixture.Clock.Now.UtcDateTime, token);
        Task<int> UpdateStatus(Guid appointment, string status) =>
            db.AppointmentTimeBlocks.Where(x => x.AppointmentId == appointment)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, status), token);

        var pending = await Reserve("2026-10-18T12:00:00+03:00");
        Assert.True(await AtLimit(manual: true));
        Assert.False(await AtLimit(manual: true, now: pending.PendingExpiresAt));
        Assert.False(await AtLimit(manual: false));
        Assert.Equal(1, await UpdateStatus(pending.Id, "Confirmed"));
        Assert.False(await AtLimit(manual: true));

        var second = await Reserve("2026-10-18T13:00:00+03:00");
        Assert.Equal(1, await UpdateStatus(second.Id, "Confirmed"));
        Assert.False(await AtLimit(manual: false));
        var third = await Reserve("2026-10-18T14:00:00+03:00");
        Assert.Equal(1, await UpdateStatus(third.Id, "Confirmed"));
        Assert.True(await AtLimit(manual: false));
        Assert.False(await PublicBookingAbuse.AtActiveLimitAsync(db, "+905000000091", true, fixture.Clock.Now.UtcDateTime, token));
        Assert.Equal(1, await UpdateStatus(third.Id, "Cancelled"));
        Assert.False(await AtLimit(manual: false));
    }

    [Fact]
    public async Task PersistentSignalsCoverNetworkAndSessionChangesWithoutBlockingNormalSharedNetworkBookings()
    {
        var token = TestContext.Current.CancellationToken;
        await using var fixture = new BookingTestFixture.Fixture();
        await fixture.StartAsync();
        await using var db = fixture.Db();
        var tenant = Guid.NewGuid();
        var oldKey = RandomNumberGenerator.GetBytes(32);
        var previous = new PublicBookingQuotaKeys(oldKey);
        var keys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32), oldKey);
        var now = fixture.Clock.Now;
        const string phone = "+905000000001", session = "client";
        const string network = "192.0.2.1";

        for (var i = 0; i < 6; i++)
            PublicBookingQuota.Record(db, previous.Create(tenant, $"+9050000000{i + 1:00}", network, $"browser-{i}"), now.AddSeconds(-20));
        for (var i = 0; i < 5; i++)
            PublicBookingQuota.Record(db, previous.Create(tenant, $"+90500000001{i}", $"198.51.100.{i}", session), now.AddSeconds(-20));
        await db.SaveChangesAsync(token);

        var (ip, aliases) = PublicBookingAbuse.Network(IPAddress.Parse("::ffff:192.0.2.1"));
        Assert.Equal(network, ip);
        Assert.Null(await PublicBookingQuota.WaitAsync(db, keys, tenant, "+905000000090", ip, now, token, "another-browser", aliases));
        Assert.NotNull(await PublicBookingQuota.WaitAsync(db, keys, tenant, phone, "203.0.113.8", now, token, "renewed-browser"));
        Assert.NotNull(await PublicBookingQuota.WaitAsync(db, keys, tenant, "+905000000090", "203.0.113.8", now, token, session));
        Assert.NotNull(await PublicBookingQuota.WaitAsync(db, keys, tenant, "+905000000090", ip, now, token, null, aliases));
        Assert.Equal(PublicBookingAbuse.Network(IPAddress.Parse("2001:db8:1:2::1")).Network,
            PublicBookingAbuse.Network(IPAddress.Parse("2001:db8:1:2::abcd")).Network);
        Assert.NotEqual(PublicBookingAbuse.Network(IPAddress.Parse("2001:db8:1:2::1")).Network,
            PublicBookingAbuse.Network(IPAddress.Parse("2001:db8:1:3::1")).Network);
        Assert.NotEqual(previous.Create(tenant, phone, network, session).Session,
            previous.Create(Guid.NewGuid(), phone, network, session).Session);
    }
}
