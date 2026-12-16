using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class PublicBookingQuotaTests
{
    [Fact]
    public async Task PersistentPhoneIpAndGlobalLimitsEnforceWindowsAndSurviveApplicationRestart()
    {
        var token = TestContext.Current.CancellationToken;
        await using var f = new BookingTestFixture.Fixture
        {
            QuotaKeys = new PublicBookingQuotaKeys(RandomNumberGenerator.GetBytes(32))
        };
        await f.StartAsync();
        await using var db = f.Db(); var now = f.Clock.Now;
        using var client = f.Client();
        const string phone = "+905000000001", ip = "unknown";
        async Task<HttpResponseMessage> Create()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments") { Content = JsonContent.Create(f.Request() with { StartsAt = "2026-10-20T12:00:00+03:00" }) };
            request.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync(client));
            return await client.SendAsync(request, token);
        }
        foreach (var (scope, count, age) in new[] { ("phone", 1, 0.5), ("phone", 3, 2.0), ("phone", 10, 120.0), ("ip", 5, 2.0), ("ip", 20, 120.0), ("global", 30, 2.0), ("global", 200, 120.0) })
        {
            for (var i = 0; i < count; i++) db.PublicBookingQuotaEvents.Add(new PublicBookingQuotaEvent
            {
                PhoneHash = PublicRequestSecurity.Hash(scope == "phone" ? phone : "other-phone-" + i),
                IpHash = PublicRequestSecurity.Hash(scope == "ip" ? ip : "other-ip-" + i),
                OccurredAt = now.AddMinutes(-age)
            });
            await db.SaveChangesAsync(token);
            using var blocked = await Create();
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
            Assert.True(blocked.Headers.RetryAfter?.Delta > TimeSpan.Zero, $"Missing {scope}/{count} wait");
            Assert.Empty(await db.Appointments.ToArrayAsync(token));
            await db.PublicBookingQuotaEvents.ExecuteDeleteAsync(token);
        }
        db.PublicBookingQuotaEvents.Add(new() { PhoneHash = PublicRequestSecurity.Hash(phone), IpHash = PublicRequestSecurity.Hash(ip), OccurredAt = now }); await db.SaveChangesAsync(token);
        await f.RestartAsync();
        using var restartedClient = f.Client();
        using var restartRequest = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments") { Content = JsonContent.Create(f.Request() with { StartsAt = "2026-10-20T12:00:00+03:00" }) };
        restartRequest.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync(restartedClient));
        using var stillBlocked = await restartedClient.SendAsync(restartRequest, token);
        Assert.Equal(HttpStatusCode.TooManyRequests, stillBlocked.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), stillBlocked.Headers.RetryAfter?.Delta);
        await using var fresh = f.Db();
        var stored = await fresh.PublicBookingQuotaEvents.SingleAsync(token);
        Assert.DoesNotContain(phone, stored.PhoneHash); Assert.DoesNotContain(ip, stored.IpHash);
        f.Clock.Now = now.AddSeconds(60);
        using var allowedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments") { Content = JsonContent.Create(f.Request() with { StartsAt = "2026-10-20T12:00:00+03:00" }) };
        allowedRequest.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync(restartedClient));
        using var allowed = await restartedClient.SendAsync(allowedRequest, token);
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode); Assert.Single(await fresh.Appointments.ToArrayAsync(token));
        var keyed = await fresh.PublicBookingQuotaEvents.SingleAsync(row => row.Id != stored.Id, token);
        Assert.Equal(8, keyed.Id.Version);
        Assert.NotEqual(stored.PhoneHash, keyed.PhoneHash);
        Assert.NotEqual(stored.IpHash, keyed.IpHash);
        await f.RestartAsync();
        using var afterKeyedRestart = f.Client();
        using var keyedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments")
        {
            Content = JsonContent.Create(f.Request("+90 500 000 00 01") with { StartsAt = "2026-10-20T13:00:00+03:00" })
        };
        keyedRequest.Headers.Add("X-CSRF-TOKEN", await GetCsrfAsync(afterKeyedRestart));
        using var keyedBlocked = await afterKeyedRestart.SendAsync(keyedRequest, token);
        Assert.Equal(HttpStatusCode.TooManyRequests, keyedBlocked.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), keyedBlocked.Headers.RetryAfter?.Delta);

        f.Clock.Now = now.AddSeconds(120);
        var csrf = await GetCsrfAsync(afterKeyedRestart);
        async Task<HttpStatusCode> CompeteAt(string startsAt)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/public-booking/appointments")
            {
                Content = JsonContent.Create(f.Request() with { StartsAt = startsAt })
            };
            request.Headers.Add("X-CSRF-TOKEN", csrf);
            using var response = await afterKeyedRestart.SendAsync(request, token);
            return response.StatusCode;
        }
        var results = await Task.WhenAll(CompeteAt("2026-10-20T13:00:00+03:00"), CompeteAt("2026-10-20T14:00:00+03:00"));
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.TooManyRequests }, results.Order());
        Assert.Equal(3, await fresh.PublicBookingQuotaEvents.CountAsync(token));
        Assert.Equal(2, await fresh.Appointments.CountAsync(token));
    }

    [Fact]
    public async Task RotationAndUnknownKeyKeepActiveCountersThroughIstanbulMidnight()
    {
        var token = TestContext.Current.CancellationToken;
        await using var fixture = new BookingTestFixture.Fixture();
        await fixture.StartAsync();
        await using var db = fixture.Db();
        var tenant = Guid.NewGuid();
        const string phone = "+905000000001", ip = "192.0.2.42";
        var oldKey = RandomNumberGenerator.GetBytes(32);
        var newKey = RandomNumberGenerator.GetBytes(32);
        var oldKeys = new PublicBookingQuotaKeys(oldKey);
        var rotated = new PublicBookingQuotaKeys(newKey, oldKey);
        var missing = new PublicBookingQuotaKeys(newKey);
        var midnight = new DateTimeOffset(2026, 10, 17, 21, 0, 0, TimeSpan.Zero);
        var start = midnight.AddMinutes(-5);
        db.PublicBookingQuotaEvents.Add(new()
        {
            OccurredAt = start,
            PhoneHash = PublicRequestSecurity.Hash(phone),
            IpHash = PublicRequestSecurity.Hash(ip)
        });
        PublicBookingQuota.Record(db, oldKeys.Create(tenant, phone, ip), start.AddMinutes(1));
        PublicBookingQuota.Record(db, rotated.Create(tenant, phone, ip), start.AddMinutes(2));
        await db.SaveChangesAsync(token);

        Assert.Equal(start.AddMinutes(15), await PublicBookingQuota.WaitAsync(db, rotated, tenant, phone, ip, midnight, token));
        await Assert.ThrowsAsync<PublicBookingQuotaKeyException>(() =>
            PublicBookingQuota.WaitAsync(db, missing, tenant, phone, ip, midnight, token));
        await Assert.ThrowsAsync<PublicBookingQuotaKeyException>(() =>
            PublicBookingQuota.WaitAsync(db, rotated, Guid.NewGuid(), phone, ip, midnight, token));
        Assert.Null(await PublicBookingQuota.WaitAsync(db, rotated, tenant, phone, ip, start.AddMinutes(15), token));
        Assert.Null(await PublicBookingQuota.WaitAsync(db, missing, tenant, phone, ip, start.AddMinutes(16), token));
        Assert.Null(await PublicBookingQuota.WaitAsync(db, missing, tenant, phone, ip, midnight.AddMinutes(12), token));
        Assert.Equal(3, await db.PublicBookingQuotaEvents.CountAsync(token));
    }
}
