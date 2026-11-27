using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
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
        await using var f = new BookingTestFixture.Fixture(); await f.StartAsync();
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
    }
}
