using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Server.Features.Audit;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;
using static Server.Tests.Support.IdentityTestEnvironment;
using static Server.Tests.Support.StaffTestSupport;
using static Server.Tests.Support.TestAccounts;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class StaffAppointmentCreationTests
{
    private const string Appointments = "/api/appointments/";
    private const string Accounts = "/api/staff-accounts/";
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 10, 14, 6, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task AppointmentCreationUsesScopedChoicesLockedGrantsAndTheActualActor()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(Token);
        var clock = new Clock();
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), clock);
        await using var app = seed.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seed);
        using var creator = app.CreateClient();
        using var reader = app.CreateClient();
        const string creatorEmail = "creator@example.test";
        const string readerEmail = "reader@example.test";
        await InviteWithPermissionsAsync(owner, creator, creatorEmail, ["AppointmentRead", "AppointmentCreate"]);
        await InviteWithPermissionsAsync(owner, reader, readerEmail, ["AppointmentRead"]);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = await db.ServiceDefinitions.AsNoTracking().SingleAsync(Token);
        var members = await db.StaffMembers.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync(Token);
        db.ServiceDefinitions.Add(new ServiceDefinition { Id = Guid.NewGuid(), Name = "Pasif seçenek", Version = Guid.NewGuid(), IsActive = false, DurationMinutes = 20, Price = 200, Currency = "TRY" });
        await db.SaveChangesAsync(Token);

        var request = new AppointmentEndpoints.CreateRequest(Guid.NewGuid(), service.Id, service.Version, members[1].Id,
            "2026-10-14T10:00:00+03:00", "Sentetik müşteri", "05000000001");
        await ExpectAsync(creator, "creation-services", HttpStatusCode.Forbidden);
        await CreateAsync(creator, request, HttpStatusCode.Forbidden);
        var key = await EnableStaffMfaAsync(creator, creatorEmail);
        await EnableStaffMfaAsync(reader, readerEmail);
        await ExpectAsync(reader, "creation-services", HttpStatusCode.Forbidden);
        await ExpectAsync(reader, $"availability?serviceId={service.Id}&staffMemberId={members[1].Id}&date=2026-10-14", HttpStatusCode.Forbidden);
        await CreateAsync(reader, request, HttpStatusCode.Forbidden);

        var listed = await creator.GetFromJsonAsync<JsonElement>(Appointments + "creation-services", Token);
        Assert.Equal(service.Id, Assert.Single(listed.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var eligible = await creator.GetFromJsonAsync<JsonElement>(Appointments + $"creation-staff?serviceId={service.Id}", Token);
        Assert.Equal(members.Select(row => row.Id).Order(), eligible.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).Order());
        Assert.All(eligible.GetProperty("items").EnumerateArray(), row => Assert.False(row.TryGetProperty("version", out _)));
        await ExpectAsync(creator, $"creation-services/{service.Id}", HttpStatusCode.OK);
        await ExpectAsync(creator, $"availability?serviceId={service.Id}&staffMemberId={members[1].Id}&date=2026-10-14", HttpStatusCode.OK);
        foreach (var path in new[] { "/api/services/", "/api/staff-members/", Accounts, "/api/audit-log/" })
        {
            using var denied = await creator.GetAsync(path, Token);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var noCsrf = await PostAsync(creator, Appointments, request, null);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using var csrfPending = await PostAsync(creator, Appointments + "pending", request, await GetCsrfAsync(creator));
        Assert.Equal(HttpStatusCode.Forbidden, csrfPending.StatusCode);
        await CreateAsync(creator, request with { CustomerPhone = "123" }, HttpStatusCode.BadRequest);
        var created = await CreateAsync(creator, request, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.False(created.TryGetProperty("customerPhone", out _));
        Assert.False((await CreateAsync(creator, request, HttpStatusCode.OK)).TryGetProperty("customerPhone", out _));
        Assert.Equal(id, (await CreateAsync(creator, request, HttpStatusCode.OK)).GetProperty("id").GetGuid());
        await CreateAsync(creator, request with { CustomerName = "Başka sentetik ad" }, HttpStatusCode.Conflict);
        await CreateAsync(creator, request with { RequestKey = Guid.NewGuid() }, HttpStatusCode.Conflict);
        var detail = await creator.GetFromJsonAsync<JsonElement>(Appointments + id, Token);
        Assert.False(detail.TryGetProperty("customerPhone", out _));
        using var cancel = await PostAsync(creator, Appointments + id + "/cancel", new { }, await GetCsrfAsync(creator));
        Assert.Equal(HttpStatusCode.Forbidden, cancel.StatusCode);
        using var move = await PostAsync(creator, Appointments + id + "/move", new { }, await GetCsrfAsync(creator));
        Assert.Equal(HttpStatusCode.Forbidden, move.StatusCode);
        await ExpectAsync(creator, "export?date=2026-10-14", HttpStatusCode.Forbidden);

        var ownerBooking = await CreateAsync(owner, request with { StaffMemberId = members[0].Id }, HttpStatusCode.Created);
        Assert.Equal("+905000000001", ownerBooking.GetProperty("customerPhone").GetString());
        var actor = await db.Users.AsNoTracking().SingleAsync(row => row.Email == creatorEmail, Token);
        Assert.Equal(actor.Id, (await db.Appointments.AsNoTracking().SingleAsync(row => row.Id == id, Token)).ActorId);
        Assert.Equal(actor.Id, (await db.AppointmentAudits.AsNoTracking().SingleAsync(row => row.AppointmentId == id && row.Kind == "StaffCreated", Token)).ActorId);
        var audit = Assert.IsType<AuditLogEndpoints.Page>(await owner.GetFromJsonAsync<AuditLogEndpoints.Page>("/api/audit-log/", Token));
        Assert.Contains(audit.Items, row => row.Actor == creatorEmail && row.Action == "Çalışan oluşturdu");
        Assert.Contains(audit.Items, row => row.Action == "İşletme sahibi oluşturdu");

        var at = request with { StartsAt = "2026-10-14T11:00:00+03:00", RequestKey = Guid.NewGuid() };
        var creatorCsrf = await GetCsrfAsync(creator);
        var ownerCsrf = await GetCsrfAsync(owner);
        await AssertOverlapRaceAsync(creator, at, creatorCsrf, owner, ownerCsrf);
        Assert.Equal(1, await db.AppointmentTimeBlocks.CountAsync(row => row.StartsAt == new DateTime(2026, 10, 14, 8, 0, 0, DateTimeKind.Utc), Token));

        db.SubscriptionPeriods.Add(SubscriptionData.Period(new(2026, 10, 1)));
        await db.SaveChangesAsync(Token);
        await CreateAsync(creator, at with { RequestKey = Guid.NewGuid(), StartsAt = "2026-10-14T12:00:00+03:00" }, HttpStatusCode.Forbidden);
        Assert.Equal(id, (await CreateAsync(creator, request, HttpStatusCode.OK)).GetProperty("id").GetGuid());

        var accounts = Assert.IsType<StaffAccountEndpoints.StaffPage>(await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>(Accounts, Token));
        var account = accounts.Items.Single(row => row.Id == actor.Id);
        using var revoked = await PostAsync(owner, Accounts + account.Id + "/permissions", new { version = account.Version, permissions = new[] { "AppointmentRead" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        clock.Now = clock.Now.AddSeconds(1);
        await CreateAsync(creator, request, HttpStatusCode.Unauthorized);
        await LoginStaffMfaAsync(creator, creatorEmail, key);
        await CreateAsync(creator, request, HttpStatusCode.Forbidden);
        var updatedAccounts = Assert.IsType<StaffAccountEndpoints.StaffPage>(await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>(Accounts, Token));
        var updated = updatedAccounts.Items.Single(row => row.Id == actor.Id);
        using var grantPhone = await PostAsync(owner, Accounts + updated.Id + "/permissions",
            new { version = updated.Version, permissions = new[] { "AppointmentRead", "AppointmentCreate", "CustomerPhoneRead" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, grantPhone.StatusCode);
        await LoginStaffMfaAsync(creator, creatorEmail, key);
        Assert.Equal("+905000000001", (await CreateAsync(creator, request, HttpStatusCode.OK)).GetProperty("customerPhone").GetString());
    }

    private static async Task AssertOverlapRaceAsync(HttpClient staff, AppointmentEndpoints.CreateRequest request,
        string staffCsrf, HttpClient owner, string ownerCsrf)
    {
        var responses = await Task.WhenAll(PostAsync(staff, Appointments, request, staffCsrf),
            PostAsync(owner, Appointments, request with { RequestKey = Guid.NewGuid() }, ownerCsrf));
        using var staffResponse = responses[0];
        using var ownerResponse = responses[1];
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }, responses.Select(row => row.StatusCode).Order());
    }

    private static async Task<JsonElement> CreateAsync(HttpClient account, AppointmentEndpoints.CreateRequest request, HttpStatusCode expected)
    {
        using var response = await PostAsync(account, Appointments, request, await GetCsrfAsync(account));
        Assert.Equal(expected, response.StatusCode);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonElement>(Token) : default;
    }

    private static async Task ExpectAsync(HttpClient account, string suffix, HttpStatusCode expected)
    {
        using var response = await account.GetAsync(Appointments + suffix, Token);
        Assert.Equal(expected, response.StatusCode);
    }
}
