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
        var firstSession = ReceiptCookie(valid, a, first.Id, command.AccessSecret!);
        using (var receipt = await SendAsync(client, a, $"/appointments/{first.Id:D}", cookie: firstSession))
        {
            Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
            Assert.True(receipt.Headers.CacheControl?.NoStore);
            Assert.Equal(first, await receipt.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
        }
        using (var noSession = await SendAsync(client, a, $"/appointments/{first.Id:D}"))
            Assert.Equal(HttpStatusCode.Forbidden, noSession.StatusCode);
        using (var otherTenant = await SendAsync(client, b, $"/appointments/{first.Id:D}", cookie: firstSession))
            Assert.Equal(HttpStatusCode.Forbidden, otherTenant.StatusCode);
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
        using (var otherAppointment = await SendAsync(client, a, $"/appointments/{committedId:D}", cookie: firstSession))
            Assert.Equal(HttpStatusCode.Forbidden, otherAppointment.StatusCode);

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
        using (var unverifiedExchange = await SendAsync(client, a, receiptPath + "/session", new { }, bearer: shortSecret))
            Assert.Equal(HttpStatusCode.BadRequest, unverifiedExchange.StatusCode);
        using var exchange = await SendAsync(client, a, receiptPath + "/session", new { }, csrfA, shortSecret);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var exchangedSession = ReceiptCookie(exchange, a, committedId, shortSecret);
        using (var withoutProof = await SendAsync(client, a, receiptPath + "/session", new { }, csrfA, cookie: exchangedSession))
            Assert.Equal(HttpStatusCode.Forbidden, withoutProof.StatusCode);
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
        using (var oldSession = await SendAsync(client, a, receiptPath, cookie: exchangedSession))
            Assert.Equal(HttpStatusCode.Forbidden, oldSession.StatusCode);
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
        using (var expiredSession = await SendAsync(client, a, $"/appointments/{first.Id:D}", cookie: firstSession))
            Assert.Equal(HttpStatusCode.Forbidden, expiredSession.StatusCode);
        Assert.Equal(afterExpiry, await SnapshotAsync(dbA));
        Assert.Equal(beforeB, await SnapshotAsync(dbB));

        // Provisioning and grant checks share this disposable tenant host's loopback IP rate window.
        await Task.Delay(TimeSpan.FromSeconds(61), Token);
        await VerifyPendingRequestsAsync(client, a, b, dbA, dbB, command);
    }

    private static async Task VerifyPendingRequestsAsync(HttpClient client, Target a, Target b, AppDbContext dbA,
        AppDbContext dbB, PublicAppointmentEndpoints.Request command)
    {
        var existing = await dbA.AppointmentTimeBlocks.AsNoTracking().OrderBy(row => row.AppointmentId)
            .Select(row => new { row.AppointmentId, row.PendingExpiresAt }).ToArrayAsync(Token);
        var today = AppointmentCalendar.LocalDate(DateTime.UtcNow);
        var reopening = today.AddDays(2);
        dbA.BusinessDateExceptions.AddRange(
            new() { ScheduleId = 1, Date = today, IsClosed = true },
            new() { ScheduleId = 1, Date = today.AddDays(1), IsClosed = true });
        (await dbA.BookingPolicies.SingleAsync(Token)).RequiresBusinessApproval = true;
        await dbA.SaveChangesAsync(Token);
        var (first, firstCsrf) = await IssueAsync(client, a);
        var (second, secondCsrf) = await IssueAsync(client, a);
        var startsAt = new DateTimeOffset(reopening.ToDateTime(new TimeOnly(13, 0)), TimeSpan.FromHours(3)).ToString("O");
        PublicAppointmentEndpoints.Request For(Intent intent, string phone) => command with
        {
            RequestKey = intent.RequestKey,
            AccessSecret = intent.AccessSecret,
            AccessGrant = intent.AccessGrant,
            StartsAt = startsAt,
            CustomerPhone = phone
        };
        var rejectedAtOpening = For(first, "05000000003") with
        {
            StartsAt = new DateTimeOffset(reopening.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(3)).ToString("O")
        };
        var beforeRejected = await SnapshotAsync(dbA);
        using var available = await SendAsync(client, a,
            $"/availability?serviceId={command.ServiceId:D}&staffMemberId={command.StaffMemberId:D}&date={reopening:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, available.StatusCode);
        var availability = Assert.IsType<PublicBookingEndpoints.AvailabilityResponse>(
            await available.Content.ReadFromJsonAsync<PublicBookingEndpoints.AvailabilityResponse>(Token));
        var opening = DateTimeOffset.Parse(rejectedAtOpening.StartsAt!, CultureInfo.InvariantCulture).UtcDateTime;
        Assert.DoesNotContain(opening, availability.StartsAt);
        Assert.Contains(opening.AddMinutes(30), availability.StartsAt);
        using (var unavailable = await SendAsync(client, a, "/appointments", rejectedAtOpening, firstCsrf))
        {
            Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
            var problem = await unavailable.Content.ReadFromJsonAsync<JsonElement>(Token);
            Assert.Equal("appointment_approval_unavailable", problem.GetProperty("code").GetString());
            Assert.False(unavailable.Headers.Contains("Set-Cookie"));
        }
        Assert.Equal(beforeRejected, await SnapshotAsync(dbA));
        var firstCommand = For(first, "05000000003");
        var secondCommand = For(second, "05000000004");
        var attempts = await Task.WhenAll(SendAsync(client, a, "/appointments", firstCommand, firstCsrf),
            SendAsync(client, a, "/appointments", secondCommand, secondCsrf));
        using var success = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Conflict);
        var pending = Assert.IsType<PublicAppointmentEndpoints.Response>(await success.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
        var createdAt = await dbA.Appointments.Where(row => row.Id == pending.Id).Select(row => row.CreatedAt).SingleAsync(Token);
        var expectedOpeningDeadline = new DateTimeOffset(reopening.ToDateTime(new TimeOnly(11, 0)), TimeSpan.FromHours(3)).UtcDateTime;
        Assert.Equal("Pending", pending.Status);
        Assert.Equal(expectedOpeningDeadline, pending.PendingExpiresAt);
        Assert.True(pending.PendingExpiresAt > createdAt.AddDays(1));
        Assert.True(pending.PendingExpiresAt <= createdAt.AddDays(7) && pending.PendingExpiresAt <= pending.StartsAt);
        var booked = Assert.Single(await dbA.AppointmentTimeBlocks.AsNoTracking()
            .Where(row => row.StartsAt == pending.StartsAt && row.Status == "Pending").ToArrayAsync(Token));
        Assert.Equal(pending.Id, booked.AppointmentId);
        var oldDeadlines = await dbA.AppointmentTimeBlocks.AsNoTracking().Where(row => row.AppointmentId != pending.Id)
            .OrderBy(row => row.AppointmentId).Select(row => new { row.AppointmentId, row.PendingExpiresAt }).ToArrayAsync(Token);
        Assert.Equal(existing, oldDeadlines);
        var (shortNotice, shortNoticeCsrf) = await IssueAsync(client, a);
        var truncated = For(shortNotice, "05000000007") with { StartsAt = opening.AddMinutes(30).ToString("O") };
        using var shortApproval = await SendAsync(client, a, "/appointments", truncated, shortNoticeCsrf);
        Assert.Equal(HttpStatusCode.Created, shortApproval.StatusCode);
        var limited = Assert.IsType<PublicAppointmentEndpoints.Response>(
            await shortApproval.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
        Assert.Equal(limited.StartsAt, limited.PendingExpiresAt);
        var winningRequest = ReferenceEquals(attempts[0], success) ? first : second;
        using var unrelatedRead = await SendAsync(client, b, $"/appointments/{pending.Id:D}", bearer: winningRequest.AccessSecret);
        Assert.Equal(HttpStatusCode.Forbidden, unrelatedRead.StatusCode);
        Assert.Empty(await dbB.Appointments.AsNoTracking().ToArrayAsync(Token));

        var (other, otherCsrf) = await IssueAsync(client, b);
        var independent = (await PrepareAsync(dbB, other)) with { StartsAt = startsAt };
        (await dbB.BookingPolicies.SingleAsync(Token)).RequiresBusinessApproval = false;
        await dbB.SaveChangesAsync(Token);
        using var auto = await SendAsync(client, b, "/appointments", independent, otherCsrf);
        Assert.Equal(HttpStatusCode.Created, auto.StatusCode);
        var confirmed = Assert.IsType<PublicAppointmentEndpoints.Response>(await auto.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.Null(confirmed.PendingExpiresAt);
        Assert.Equal(pending.StartsAt, confirmed.StartsAt);
        Assert.False(await dbA.Appointments.AnyAsync(row => row.Id == confirmed.Id, Token));
        Assert.False(await dbB.Appointments.AnyAsync(row => row.Id == pending.Id, Token));

        var receiptPath = $"/appointments/{confirmed.Id:D}";
        var session = ReceiptCookie(auto, b, confirmed.Id, independent.AccessSecret!);
        var cancel = new PublicAppointmentAccessEndpoints.Cancel(confirmed.Version, Guid.NewGuid());
        using (var withoutCsrf = await SendAsync(client, b, receiptPath + "/cancel", cancel, cookie: session))
            Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        using (var crossOrigin = await SendAsync(client, b, receiptPath + "/cancel", cancel, otherCsrf,
                   cookie: session, origin: "http://untrusted.example.test"))
            Assert.Equal(HttpStatusCode.BadRequest, crossOrigin.StatusCode);
        using var cancelled = await SendAsync(client, b, receiptPath + "/cancel", cancel, otherCsrf, cookie: session);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        using var repeat = await SendAsync(client, b, receiptPath + "/cancel", cancel, otherCsrf, cookie: session);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        using var forget = await SendAsync(client, b, receiptPath + "/session/forget", new { }, otherCsrf, cookie: session);
        Assert.Equal(HttpStatusCode.OK, forget.StatusCode);
        var cleared = Assert.Single(forget.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("FirmaBookingLocal=;", cleared);
        Assert.Contains($"path=/{b.Slug}/api/public-booking{receiptPath}", cleared);
        Assert.Contains("1970", cleared);

        var bPolicy = await dbB.BookingPolicies.SingleAsync(Token);
        bPolicy.RequiresBusinessApproval = true;
        await dbB.SaveChangesAsync(Token);
        const string trialPhone = "05000000042";
        var slot = DateTimeOffset.Parse(startsAt, CultureInfo.InvariantCulture).AddHours(2);
        async Task<PublicAppointmentEndpoints.Request> SendNewIntent(Target target, PublicAppointmentEndpoints.Request template,
            string phone, DateTimeOffset time, Func<PublicAppointmentEndpoints.Request, Csrf, Task> run)
        {
            var (intent, csrf) = await IssueAsync(client, target);
            var candidate = template with
            {
                RequestKey = intent.RequestKey,
                AccessSecret = intent.AccessSecret,
                AccessGrant = intent.AccessGrant,
                StartsAt = time.ToString("O"),
                CustomerPhone = phone
            };
            await run(candidate, csrf);
            return candidate;
        }
        using var owner = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = client.BaseAddress,
            Timeout = TimeSpan.FromSeconds(15)
        };
        await SignInOwnerAsync(owner, b);
        using (var noCsrf = await PanelAsync(owner, b, "/api/booking-policy/customer-block", new { phone = trialPhone, blocked = true }, withCsrf: false))
            Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using (var wrongTenant = await PanelAsync(owner, a, "/api/booking-policy/customer-block", new { phone = trialPhone, blocked = true }))
            Assert.Contains(wrongTenant.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized });
        using (var block = await PanelAsync(owner, b, "/api/booking-policy/customer-block", new { phone = trialPhone, blocked = true }))
            Assert.Equal(HttpStatusCode.OK, block.StatusCode);
        Assert.True(await dbB.PublicBookingBlocks.AnyAsync(x => x.Phone == "+905000000042", Token));
        Assert.False(await dbA.PublicBookingBlocks.AnyAsync(Token));
        await SendNewIntent(b, independent, trialPhone, slot, async (candidate, csrf) =>
        {
            using var blocked = await SendAsync(client, b, "/appointments", candidate, csrf);
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal("booking_request_restricted", (await blocked.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString());
        });
        var acrossTenants = await SendNewIntent(a, firstCommand, trialPhone, slot, async (candidate, csrf) =>
        {
            using var accepted = await SendAsync(client, a, "/appointments", candidate, csrf);
            Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        });
        Assert.True(await dbA.Appointments.AnyAsync(x => x.RequestKey == acrossTenants.RequestKey, Token));
        using (var unblock = await PanelAsync(owner, b, "/api/booking-policy/customer-block", new { phone = trialPhone, blocked = false }))
            Assert.Equal(HttpStatusCode.OK, unblock.StatusCode);
        Assert.False(await dbB.PublicBookingBlocks.AnyAsync(Token));

        var (trial1, csrf1) = await IssueAsync(client, b);
        var (trial2, csrf2) = await IssueAsync(client, b);
        var attempt1 = independent with
        {
            RequestKey = trial1.RequestKey,
            AccessSecret = trial1.AccessSecret,
            AccessGrant = trial1.AccessGrant,
            CustomerPhone = trialPhone,
            StartsAt = slot.ToString("O")
        };
        var attempt2 = independent with
        {
            RequestKey = trial2.RequestKey,
            AccessSecret = trial2.AccessSecret,
            AccessGrant = trial2.AccessGrant,
            CustomerPhone = "+90 500 000 00 42",
            StartsAt = slot.AddHours(1).ToString("O")
        };
        var samePhone = await Task.WhenAll(SendAsync(client, b, "/appointments", attempt1, csrf1),
            SendAsync(client, b, "/appointments", attempt2, csrf2));
        using var created = Assert.Single(samePhone, x => x.StatusCode == HttpStatusCode.Created);
        using var refused = Assert.Single(samePhone, x => x.StatusCode == HttpStatusCode.Conflict ||
            x.StatusCode == HttpStatusCode.TooManyRequests);
        var winner = ReferenceEquals(samePhone[0], created);
        var winningTrial = winner ? attempt1 : attempt2;
        using var replay = await SendAsync(client, b, "/appointments", winningTrial, winner ? csrf1 : csrf2);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(1, await dbB.Appointments.CountAsync(x => x.CustomerPhone == "+905000000042", Token));

        var existingTrial = Assert.IsType<PublicAppointmentEndpoints.Response>(
            await created.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
        var beforeBlock = await SnapshotAsync(dbB);
        using (var blockExisting = await PanelAsync(owner, b, "/api/booking-policy/customer-block",
                   new { phone = trialPhone, blocked = true }))
            Assert.Equal(HttpStatusCode.OK, blockExisting.StatusCode);
        Assert.Equal(beforeBlock, await SnapshotAsync(dbB));
        using var receipt = await SendAsync(client, b, $"/appointments/{existingTrial.Id:D}", bearer: winningTrial.AccessSecret);
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        Assert.Equal(existingTrial, await receipt.Content.ReadFromJsonAsync<PublicAppointmentEndpoints.Response>(Token));
    }

    private static async Task SignInOwnerAsync(HttpClient client, Target target)
    {
        var credentials = new { email = "owner-mt05a@example.test", password = target.Password };
        using var bootstrap = await PanelAsync(client, target, "/api/auth/login", credentials);
        Assert.Equal(HttpStatusCode.NoContent, bootstrap.StatusCode);
        using var setup = await PanelAsync(client, target, "/api/auth/mfa/setup", new { target.Password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("key").GetString()!;
        var code = AuthenticationTestSupport.GenerateAuthenticatorCode(key);
        using var enable = await PanelAsync(client, target, "/api/auth/mfa/enable", new { target.Password, code });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        using var challenge = await PanelAsync(client, target, "/api/auth/login", credentials);
        Assert.Equal(HttpStatusCode.Accepted, challenge.StatusCode);
        using var mfa = await PanelAsync(client, target, "/api/auth/mfa/login", new { code });
        Assert.Equal(HttpStatusCode.NoContent, mfa.StatusCode);
    }

    private static async Task<HttpResponseMessage> PanelAsync(HttpClient client, Target target, string path,
        object? body = null, bool withCsrf = true)
    {
        using var message = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, $"/isletme/{target.Slug}{path}");
        message.Headers.Host = $"{TenantRoutePath.PanelHost}:{client.BaseAddress!.Port}";
        if (body is not null)
        {
            message.Content = JsonContent.Create(body);
            message.Headers.Add("Origin", $"http://{message.Headers.Host}");
            if (withCsrf)
            {
                using var proof = await PanelAsync(client, target, "/api/auth/csrf");
                Assert.Equal(HttpStatusCode.OK, proof.StatusCode);
                message.Headers.Add("X-CSRF-TOKEN", (await proof.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString());
            }
        }
        return await client.SendAsync(message, Token);
    }

    private static string ReceiptCookie(HttpResponseMessage response, Target target, Guid id, string bearer)
    {
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("FirmaBookingLocal=", StringComparison.Ordinal));
        Assert.Contains($"path=/{target.Slug}/api/public-booking/appointments/{id:D}", header);
        Assert.Contains("httponly", header);
        Assert.Contains("samesite=strict", header);
        Assert.Contains("expires=", header);
        Assert.False(header.Contains(bearer, StringComparison.Ordinal));
        Assert.DoesNotContain("domain=", header);
        return header.Split(';', 2)[0];
    }

    private static async Task AssertFixtureDatabaseAsync(AppDbContext db, Target target)
    {
        var marker = await db.Database.SqlQueryRaw<string>("""
            SELECT current_database() || '/' || current_setting('app.tenant_id', true) || '/' ||
                current_setting('app.mt07_operation_id', true) AS "Value"
            """).SingleAsync(Token);
        Assert.Equal($"{ProvisionedTenantCredential.Database(target.Tenant)}/{target.Tenant:D}/{target.Operation:D}", marker);
        Assert.Equal(TenantDatabaseVerification.TenantMigrations, await db.Database.GetAppliedMigrationsAsync(Token));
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
        var cookie = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
        return (intent, new(cookie, intent.Token));
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Target target, string endpoint,
        object? body = null, Csrf? csrf = null, string? bearer = null, string? cookie = null, string? origin = null)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post,
            $"/{target.Slug}{BookingApi}{endpoint}");
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-TOKEN", csrf.Token);
            cookie = cookie is null ? csrf.Cookie : csrf.Cookie + "; " + cookie;
        }
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        if (origin is not null) request.Headers.Add("Origin", origin);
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
    private sealed record Target(string Slug, Guid Tenant, Guid Operation, string Password);
    private sealed record Intent(string Token, Guid RequestKey, string AccessSecret, string AccessGrant);
    private sealed record Csrf(string Cookie, string Token);
    private sealed record Footprint(string Table, int Count, string Hash);
}
