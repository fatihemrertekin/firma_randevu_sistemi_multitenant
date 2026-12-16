using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantBookingGrantTests
{
    private const string CreatePurpose = "FirmaRandevu.PublicBooking.Create.v1";
    private const string BookingApi = "/api/public-booking";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task AuthenticGrantExpiryPreventsNewWritesButCommittedReplayStillRequiresTheOriginalActiveToken()
    {
        var input = JsonSerializer.Deserialize<Fixture>(await Console.In.ReadLineAsync(Token)
            ?? throw new InvalidOperationException("BookingGrant fixture runner required."), Json)!;
        Assert.True(Guid.TryParseExact(input.Run, "N", out _));
        Assert.True(input.Port is > 1024 and <= 65535 && input.Port is not (8080 or 9080 or 9092 or 56432));
        Assert.True(input.PgPort is > 1024 and <= 65535 && input.PgPort is not (8080 or 9080 or 9092 or 56432) &&
            input.PgPort != input.Port);
        Assert.Equal(new[] { "mt05a-a", "mt05a-b" }, input.Tenants.Select(target => target.Slug));
        var a = input.Tenants[0];
        var b = input.Tenants[1];
        Assert.True(a.Tenant != Guid.Empty && b.Tenant != Guid.Empty && a.Tenant != b.Tenant &&
            a.Operation != Guid.Empty && b.Operation != Guid.Empty);

        var root = OperatorTestEnvironment.RepoRoot();
        var work = Path.Combine(root, ".local", $"mt05a-{input.Run}");
        ProvisionedTenantCredential.CheckPrivateDirectory(work);
        Assert.Equal(work, TenantRoutingHost.ProjectRoot(work));
        var settings = TenantRoutingHost.LoadLocal(work);
        var endpoint = settings.Endpoints[ProvisionedTenantCredential.LocalEndpoint];
        Assert.Equal(input.PgPort, endpoint.LoopbackPort);
        Assert.Equal(input.PgPort, settings.Platform.LoopbackPort);
        await using var connectionA = endpoint.Openable(ProvisionedTenantCredential.Database(a.Tenant), "postgres", input.AdminPassword);
        await using var connectionB = endpoint.Openable(ProvisionedTenantCredential.Database(b.Tenant), "postgres", input.AdminPassword);
        await using var dbA = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionA).Options);
        await using var dbB = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionB).Options);
        await AssertFixtureDatabaseAsync(dbA, a);
        await AssertFixtureDatabaseAsync(dbB, b);

        using var client = new HttpClient(new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            AllowAutoRedirect = false
        })
        {
            BaseAddress = new($"http://127.0.0.1:{input.Port}"),
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.Host = $"{TenantRoutePath.BookingHost}:{input.Port}";
        client.DefaultRequestHeaders.Add("Origin", $"http://{TenantRoutePath.BookingHost}:{input.Port}");
        var ownerOnlyKeys = Path.Combine(work, ".local", "mt", "mt04b", "keys");
        var ringA = TenantIdentityKeys.CreateTenantRing(ownerOnlyKeys, a.Tenant);
        var protector = ringA.CreateProtector(CreatePurpose).ToTimeLimitedDataProtector();

        var (issued, csrfA) = await IssueAsync(client, a);
        var (other, _) = await IssueAsync(client, b);
        var command = await PrepareAsync(dbA, issued);
        Assert.True(PublicRequestSecurity.Secret(issued.AccessSecret));
        var content = $"{issued.RequestKey:D}:{issued.AccessSecret}";
        Assert.True(protector.Unprotect(issued.AccessGrant, out var expiry) == content);
        Assert.InRange(expiry - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));

        var before = await SnapshotAsync(dbA);
        var beforeB = await SnapshotAsync(dbB);
        Assert.All(before.Concat(beforeB), row => Assert.Equal(0, row.Count));
        var tampered = Tamper(issued.AccessGrant);
        var now = DateTimeOffset.UtcNow;
        var expired = protector.Protect(content, now.AddMinutes(-1));
        Assert.Throws<CryptographicException>(() => protector.Unprotect(expired));
        var otherPurpose = ringA.CreateProtector("FirmaRandevu.PublicBooking.Acceptance.OtherPurpose").ToTimeLimitedDataProtector();
        var wrongPurpose = otherPurpose.Protect(content, now.AddMinutes(5));
        Assert.True(otherPurpose.Unprotect(wrongPurpose) == content);
        foreach (var (name, rejected) in new (string, PublicAppointmentEndpoints.Request)[]
        {
            ("missing", command with { AccessGrant = null }),
            ("empty", command with { AccessGrant = "" }),
            ("malformed", command with { AccessGrant = "*" }),
            ("tampered", command with { AccessGrant = tampered }),
            ("wrong request key", command with { RequestKey = Guid.NewGuid() }),
            ("wrong secret", command with { AccessSecret = NewSecret() }),
            ("expired", command with { AccessGrant = expired }),
            ("other tenant", command with { RequestKey = other.RequestKey, AccessSecret = other.AccessSecret, AccessGrant = other.AccessGrant }),
            ("wrong purpose", command with { AccessGrant = wrongPurpose }),
            ("legacy client-generated", command with { RequestKey = Guid.NewGuid(), AccessSecret = NewSecret(), AccessGrant = null })
        })
        {
            using var result = await SendAsync(client, a, "/appointments", rejected, csrfA);
            Assert.True(result.StatusCode == HttpStatusCode.Forbidden, $"{name}: HTTP {(int)result.StatusCode}");
            Assert.Equal(before, await SnapshotAsync(dbA));
            Assert.Equal(beforeB, await SnapshotAsync(dbB));
        }

        using var valid = await SendAsync(client, a, "/appointments", command, csrfA);
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
        var first = (await valid.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token))!;
        Assert.All(await SnapshotAsync(dbA), row => Assert.Equal(1, row.Count));
        var quotaKeys = PublicBookingQuotaKeys.Load(ownerOnlyKeys, requireExisting: false);
        var quotaA = await dbA.PublicBookingQuotaEvents.AsNoTracking().SingleAsync(Token);
        Assert.True(TurkishPhone.TryNormalize(command.CustomerPhone, out var normalizedPhone, out _));
        var quotaB = quotaKeys.Create(b.Tenant, normalizedPhone, "127.0.0.1");
        var expectedQuota = quotaKeys.Create(a.Tenant, normalizedPhone, "127.0.0.1");
        Assert.Equal(8, quotaA.Id.Version);
        Assert.True(expectedQuota.Phone == quotaA.PhoneHash && expectedQuota.Ip == quotaA.IpHash);
        Assert.True(quotaB.Phone != quotaA.PhoneHash && quotaB.Ip != quotaA.IpHash);
        Assert.Empty(await dbB.PublicBookingQuotaEvents.ToArrayAsync(Token));

        // Use the same real protector format with a short expiry in the disposable ring.
        var shortKey = Guid.NewGuid();
        var shortSecret = NewSecret();
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(10);
        var shortGrant = protector.Protect($"{shortKey:D}:{shortSecret}", expiresAt);
        var second = command with
        {
            RequestKey = shortKey,
            AccessSecret = shortSecret,
            AccessGrant = shortGrant,
            StartsAt = DateTimeOffset.Parse(command.StartsAt!, CultureInfo.InvariantCulture).AddHours(1).ToString("O"),
            CustomerPhone = "05000000002"
        };
        using (var lostBody = await SendAsync(client, a, "/appointments", second, csrfA))
            Assert.Equal(HttpStatusCode.Created, lostBody.StatusCode);
        // The client discards the answer body. PostgreSQL supplies the committed id for the assertion.
        var committedId = await dbA.Appointments.Where(row => row.RequestKey == shortKey).Select(row => row.Id).SingleAsync(Token);
        var committed = await SnapshotAsync(dbA);
        Assert.All(committed, row => Assert.Equal(2, row.Count));

        var remaining = expiresAt - DateTimeOffset.UtcNow;
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining + TimeSpan.FromMilliseconds(200), Token);
        Assert.Throws<CryptographicException>(() => protector.Unprotect(shortGrant));
        using (var replay = await SendAsync(client, a, "/appointments", second, csrfA))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(committedId, (await replay.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token))!.Id);
        }
        await RejectReplayAsync(client, a, second with { CustomerName = "Başka sentetik ad" }, csrfA);
        Assert.Equal(committed, await SnapshotAsync(dbA));

        var receiptPath = $"/appointments/{committedId:D}";
        var issue = new PublicAppointmentAccessEndpoints.Issue(shortKey, shortSecret, ReplaceExisting: true);
        using var rotation = await SendAsync(client, a, receiptPath + "/access", issue, csrfA);
        Assert.Equal(HttpStatusCode.OK, rotation.StatusCode);
        var replacement = (await rotation.Content.ReadFromJsonAsync<PublicAppointmentAccessEndpoints.Issued>(Token))!;
        Assert.True(replacement.Token != shortSecret);
        var afterRotation = await SnapshotAsync(dbA);
        Assert.Equal(committed.Where(row => row.Table != "PublicAppointmentAccesses"),
            afterRotation.Where(row => row.Table != "PublicAppointmentAccesses"));
        await RejectReplayAsync(client, a, second, csrfA);
        using (var oldRead = await SendAsync(client, a, receiptPath, bearer: shortSecret))
            Assert.Equal(HttpStatusCode.Forbidden, oldRead.StatusCode);
        using (var currentRead = await SendAsync(client, a, receiptPath, bearer: replacement.Token))
            Assert.Equal(HttpStatusCode.OK, currentRead.StatusCode);
        Assert.Equal(afterRotation, await SnapshotAsync(dbA));

        // Expire the original access token independently, while its original grant is still valid.
        Assert.True(protector.Unprotect(issued.AccessGrant) == content);
        var access = await dbA.PublicAppointmentAccesses.SingleAsync(row => row.AppointmentId == first.Id, Token);
        access.FirstIssuedAt = DateTimeOffset.UtcNow.AddHours(-2);
        access.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await dbA.SaveChangesAsync(Token);
        var afterExpiry = await SnapshotAsync(dbA);
        await RejectReplayAsync(client, a, command, csrfA);
        using (var expiredRead = await SendAsync(client, a, $"/appointments/{first.Id:D}", bearer: issued.AccessSecret))
            Assert.Equal(HttpStatusCode.Forbidden, expiredRead.StatusCode);
        Assert.Equal(afterExpiry, await SnapshotAsync(dbA));
        Assert.Equal(beforeB, await SnapshotAsync(dbB));
    }

    private static async Task AssertFixtureDatabaseAsync(AppDbContext db, Target target)
    {
        var marker = await db.Database.SqlQueryRaw<string>("""
            SELECT current_database() || '/' || current_setting('app.tenant_id', true) || '/' ||
                current_setting('app.mt07_operation_id', true) AS "Value"
            """).SingleAsync(Token);
        Assert.Equal($"{ProvisionedTenantCredential.Database(target.Tenant)}/{target.Tenant:D}/{target.Operation:D}", marker);
        Assert.Equal(44, (await db.Database.GetAppliedMigrationsAsync(Token)).Count());
    }

    private static async Task<PublicAppointmentEndpoints.Request> PrepareAsync(AppDbContext db, Intent intent)
    {
        var service = new ServiceDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Sentetik hizmet",
            DurationMinutes = 30,
            Price = 100,
            Currency = "TRY",
            Version = Guid.NewGuid()
        };
        var member = new StaffMember { Id = Guid.NewGuid(), Name = "Sentetik çalışan", Version = Guid.NewGuid() };
        db.ServiceDefinitions.Add(service);
        db.StaffMembers.Add(member);
        db.StaffServiceAssignments.Add(new() { StaffMemberId = member.Id, ServiceDefinitionId = service.Id });
        var schedule = await db.BusinessHoursSchedules.SingleAsync(Token);
        schedule.IsConfigured = true;
        var businessDays = await db.BusinessOpeningDays.ToListAsync(Token);
        for (var day = 0; day < 7; day++)
        {
            var entry = businessDays.SingleOrDefault(row => row.Day == day);
            if (entry is null)
            {
                entry = new() { ScheduleId = 1, Day = day };
                db.BusinessOpeningDays.Add(entry);
            }
            entry.IsClosed = false;
            entry.OpensAtMinute = 540;
            entry.ClosesAtMinute = 1080;
            db.StaffWorkingDays.Add(new() { StaffMemberId = member.Id, Day = day, OpensAtMinute = 540, ClosesAtMinute = 1080 });
        }
        var policy = await db.BookingPolicies.SingleAsync(Token);
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).Date.AddDays(2).AddHours(10), TimeSpan.FromHours(3));
        await db.SaveChangesAsync(Token);
        return new(intent.RequestKey, intent.AccessSecret, service.Id, service.Version, policy.Version, member.Id,
            start.ToString("O"), "Sentetik müşteri", "05000000001", intent.AccessGrant);
    }

    private static Task<Footprint[]> SnapshotAsync(AppDbContext db) => db.Database.SqlQueryRaw<Footprint>("""
        WITH entries AS (
            SELECT 'Appointments' AS tab, to_jsonb(t) AS row_data FROM "Appointments" t
            UNION ALL SELECT 'AppointmentTimeBlocks', to_jsonb(t) FROM "AppointmentTimeBlocks" t
            UNION ALL SELECT 'PublicAppointmentAccesses', to_jsonb(t) FROM "PublicAppointmentAccesses" t
            UNION ALL SELECT 'AppointmentAudits', to_jsonb(t) FROM "AppointmentAudits" t
            UNION ALL SELECT 'PublicBookingQuotaEvents', to_jsonb(t) FROM "PublicBookingQuotaEvents" t
        )
        SELECT t.name AS "Table", count(e.row_data)::integer AS "Count",
            md5(coalesce((jsonb_agg(e.row_data ORDER BY e.row_data::text)
                FILTER (WHERE e.row_data IS NOT NULL))::text, '')) AS "Hash"
        FROM (VALUES ('Appointments'), ('AppointmentTimeBlocks'), ('PublicAppointmentAccesses'),
            ('AppointmentAudits'), ('PublicBookingQuotaEvents')) t(name)
        LEFT JOIN entries e ON e.tab = t.name
        GROUP BY t.name ORDER BY t.name
        """).ToArrayAsync(Token);

    private static async Task<(Intent Intent, Csrf Csrf)> IssueAsync(HttpClient client, Target target)
    {
        using var response = await SendAsync(client, target, "/csrf?intent=true");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var intent = (await response.Content.ReadFromJsonAsync<Intent>(Token))!;
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';', 2)[0];
        return (intent, new(cookie, intent.Token));
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Target target, string endpoint,
        object? body = null, Csrf? csrf = null, string? bearer = null)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post,
            $"/{target.Slug}{BookingApi}{endpoint}");
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (csrf is not null)
        {
            request.Headers.Add("Cookie", csrf.Cookie);
            request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
        }
        if (bearer is not null) request.Headers.Authorization = new("Bearer", bearer);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Token);
    }

    private static async Task RejectReplayAsync(HttpClient client, Target target, PublicAppointmentEndpoints.Request command, Csrf csrf)
    {
        using var response = await SendAsync(client, target, "/appointments", command, csrf);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.False(body.TryGetProperty("id", out _));
        Assert.False(body.TryGetProperty("token", out _));
    }

    private static string NewSecret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static string Tamper(string grant)
    {
        var bytes = WebEncoders.Base64UrlDecode(grant);
        bytes[^1] ^= 1;
        return WebEncoders.Base64UrlEncode(bytes);
    }

    private sealed record Fixture(string Run, int Port, int PgPort, string AdminPassword, Target[] Tenants);
    private sealed record Target(string Slug, Guid Tenant, Guid Operation);
    private sealed record Intent(string Token, Guid RequestKey, string AccessSecret, string AccessGrant);
    private sealed record Csrf(string Cookie, string Token);
    private sealed record Footprint(string Table, int Count, string Hash);
}
