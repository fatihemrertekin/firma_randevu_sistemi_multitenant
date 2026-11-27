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

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class StaffAppointmentMoveTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Appointments = "/api/appointments/";
    private const string TimeMoverEmail = "reschedule@example.test";
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 10, 15, 6, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task MovePermissionsTrackTheLockedChangeAndTheOriginalReplay()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(Token);
        var clock = new Clock();
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), clock);
        await using var app = seed.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seed);
        using var reader = app.CreateClient();
        using var timeMover = app.CreateClient();
        using var staffMover = app.CreateClient();
        using var fullMover = app.CreateClient();
        await InviteWithPermissionsAsync(owner, reader, "reader@example.test", ["AppointmentRead"]);
        await InviteWithPermissionsAsync(owner, timeMover, TimeMoverEmail, ["AppointmentRead", "AppointmentReschedule"]);
        await InviteWithPermissionsAsync(owner, staffMover, "reassign@example.test", ["AppointmentRead", "AppointmentReassign"]);
        await InviteWithPermissionsAsync(owner, fullMover, "both@example.test", ["AppointmentRead", "AppointmentReschedule", "AppointmentReassign", "CustomerPhoneRead"]);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = await db.ServiceDefinitions.AsNoTracking().SingleAsync(Token);
        var members = await db.StaffMembers.OrderBy(row => row.Id).ToArrayAsync(Token);
        members[0].Name = "İlk personel";
        members[1].Name = "Hedef personel";
        var unassigned = new StaffMember { Id = Guid.NewGuid(), Name = "Eşleşmeyen personel", Version = Guid.NewGuid() };
        db.StaffMembers.Add(unassigned);
        await db.SaveChangesAsync(Token);
        var original = await BookAsync(owner, service, members[0].Id, "10:00");
        var path = Appointments + original.Id;
        var timeChange = new AppointmentMoveEndpoints.Request(original.Version, Guid.NewGuid(), members[0].Id, At("11:00"));
        await ExpectMoveAsync(timeMover, path, timeChange, HttpStatusCode.Forbidden);
        var key = await EnableStaffMfaAsync(timeMover, TimeMoverEmail);
        await EnableStaffMfaAsync(staffMover, "reassign@example.test");
        await EnableStaffMfaAsync(fullMover, "both@example.test");
        await EnableStaffMfaAsync(reader, "reader@example.test");
        await ExpectMoveAsync(reader, path, timeChange, HttpStatusCode.Forbidden);
        await ExpectGetAsync(reader, path + Available(members[0].Id), HttpStatusCode.Forbidden);
        await ExpectGetAsync(timeMover, path + Available(members[1].Id), HttpStatusCode.Forbidden);
        await ExpectGetAsync(timeMover, path + "/move-staff", HttpStatusCode.Forbidden);
        await ExpectGetAsync(staffMover, path + Available(members[1].Id, "2026-10-17"), HttpStatusCode.Forbidden);
        await ExpectGetAsync(staffMover, "/api/staff-members/", HttpStatusCode.Forbidden);
        await ExpectGetAsync(staffMover, "/api/services/", HttpStatusCode.Forbidden);
        await ExpectGetAsync(staffMover, "/api/audit-log/", HttpStatusCode.Forbidden);
        var staffPage = await staffMover.GetFromJsonAsync<JsonElement>(path + "/move-staff", Token);
        var choices = staffPage.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(members.Select(member => member.Id).Order(), choices.Select(row => row.GetProperty("id").GetGuid()).Order());
        Assert.All(choices, row => Assert.False(row.TryGetProperty("version", out _)));
        var fixedTime = Assert.IsType<AppointmentMoveEndpoints.AvailabilityResponse>(
            await staffMover.GetFromJsonAsync<AppointmentMoveEndpoints.AvailabilityResponse>(path + Available(members[1].Id), Token));
        Assert.Equal(original.StartsAt, Assert.Single(fixedTime.StartsAt));
        Assert.Equal(original.Version, fixedTime.Version);

        await ExpectMoveAsync(timeMover, path, timeChange with { StaffMemberId = members[1].Id }, HttpStatusCode.Forbidden);
        await ExpectMoveAsync(staffMover, path, timeChange, HttpStatusCode.Forbidden);
        await ExpectMoveAsync(fullMover, path, timeChange with { StaffMemberId = unassigned.Id }, HttpStatusCode.Conflict);
        await ExpectMoveAsync(fullMover, path, timeChange with { StaffMemberId = Guid.NewGuid() }, HttpStatusCode.NotFound);
        await ExpectMoveAsync(fullMover, path, timeChange with { StartsAt = At("07:00") }, HttpStatusCode.Conflict);
        await ExpectMoveAsync(fullMover, path, timeChange with { Version = Guid.NewGuid() }, HttpStatusCode.Conflict);
        using var noCsrf = await PostAsync(timeMover, path + "/move", timeChange, null);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        await BookAsync(owner, service, members[1].Id, "11:00");
        await ExpectMoveAsync(fullMover, path, timeChange with { StaffMemberId = members[1].Id }, HttpStatusCode.Conflict);
        Assert.Empty(await db.AppointmentMoveCommands.ToArrayAsync(Token));

        var csrf = await GetCsrfAsync(timeMover);
        var writes = await Task.WhenAll(PostAsync(timeMover, path + "/move", timeChange, csrf), PostAsync(timeMover, path + "/move", timeChange, csrf));
        using var first = writes[0];
        using var retry = writes[1];
        Assert.All(writes, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var saved = await first.Content.ReadFromJsonAsync<JsonElement>(Token);
        var repeated = await retry.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal(saved.GetProperty("version").GetGuid(), repeated.GetProperty("version").GetGuid());
        Assert.Equal(members[0].Id, saved.GetProperty("staffMemberId").GetGuid());
        Assert.False(saved.TryGetProperty("customerPhone", out _));
        Assert.False(repeated.TryGetProperty("customerPhone", out _));
        Assert.Single(await db.AppointmentMoveCommands.ToArrayAsync(Token));

        var reassignOnly = new AppointmentMoveEndpoints.Request(saved.GetProperty("version").GetGuid(), Guid.NewGuid(), members[1].Id, At("11:00"));
        await ExpectMoveAsync(staffMover, path, reassignOnly, HttpStatusCode.Conflict);
        await ExpectMoveAsync(staffMover, path, reassignOnly with { StartsAt = At("12:00") }, HttpStatusCode.Forbidden);
        var fullChange = await ExpectMoveAsync(fullMover, path, reassignOnly with { StartsAt = At("12:00") }, HttpStatusCode.OK);
        Assert.Equal("+905000000001", fullChange.GetProperty("customerPhone").GetString());
        var reassigned = await ExpectMoveAsync(staffMover, path,
            new(fullChange.GetProperty("version").GetGuid(), Guid.NewGuid(), members[0].Id, "2026-10-16T09:00:00Z"), HttpStatusCode.OK);
        Assert.Equal(members[0].Id, reassigned.GetProperty("staffMemberId").GetGuid());
        Assert.Equal(fullChange.GetProperty("startsAt").GetDateTime(), reassigned.GetProperty("startsAt").GetDateTime());
        Assert.False(reassigned.TryGetProperty("customerPhone", out _));
        await ExpectMoveAsync(timeMover, path, timeChange with { RequestKey = Guid.NewGuid() }, HttpStatusCode.Conflict);
        var ownerMove = await ExpectMoveAsync(owner, path,
            new(reassigned.GetProperty("version").GetGuid(), Guid.NewGuid(), members[1].Id, At("13:00")), HttpStatusCode.OK);

        var actor = await db.Users.AsNoTracking().SingleAsync(row => row.Email == TimeMoverEmail, Token);
        var entry = await db.AppointmentMoveCommands.AsNoTracking().SingleAsync(row => row.ActorId == actor.Id, Token);
        Assert.Equal(original.StartsAt, entry.PreviousStartsAt);
        Assert.Equal(original.StaffMemberId, entry.PreviousStaffMemberId);
        var audit = Assert.IsType<AuditLogEndpoints.Page>(await owner.GetFromJsonAsync<AuditLogEndpoints.Page>("/api/audit-log/", Token));
        Assert.Contains(audit.Items, row => row.Actor == TimeMoverEmail && row.Action == "Çalışan taşıdı" &&
            row.Target.Contains("İlk personel 16.10.2026 10:00 → İlk personel 16.10.2026 11:00", StringComparison.Ordinal));
        Assert.Contains(audit.Items, row => row.Action == "İşletme sahibi taşıdı" && row.Target.Contains("Hedef personel", StringComparison.Ordinal));
        Assert.DoesNotContain(audit.Items, row => row.Target.Contains("05000000001", StringComparison.Ordinal));

        var accounts = Assert.IsType<StaffAccountEndpoints.StaffPage>(await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>("/api/staff-accounts/", Token));
        using var changed = await PostAsync(owner, $"/api/staff-accounts/{actor.Id}/permissions",
            new { version = accounts.Items.Single(row => row.Id == actor.Id).Version, permissions = new[] { "AppointmentRead", "AppointmentReassign" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        clock.Now = clock.Now.AddSeconds(1);
        using var revoked = await PostAsync(timeMover, path + "/move", timeChange, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        await LoginStaffMfaAsync(timeMover, TimeMoverEmail, key);
        // Yetki kararı, randevunun sonradan farklı bir saate ve personele taşınmasından etkilenmez.
        await ExpectMoveAsync(timeMover, path, timeChange, HttpStatusCode.Forbidden);
        db.SubscriptionPeriods.Add(SubscriptionData.Period(new(2026, 10, 1)));
        await db.SaveChangesAsync(Token);
        await ExpectMoveAsync(fullMover, path,
            new(ownerMove.GetProperty("version").GetGuid(), Guid.NewGuid(), members[0].Id, At("14:00")), HttpStatusCode.Forbidden);
        Assert.Equal(4, await db.AppointmentMoveCommands.CountAsync(Token));
    }

    [Fact]
    public async Task MoveEndpointsKeepIndependentInstallationDataIsolated()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(Token);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), new Clock());
        await using var app = seed.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seed);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var appointment = await BookAsync(owner, await db.ServiceDefinitions.SingleAsync(Token),
            await db.StaffMembers.OrderBy(row => row.Id).Select(row => row.Id).FirstAsync(Token), "10:00");

        await using var otherDatabase = RecoveryDatabase();
        await otherDatabase.StartAsync(Token);
        var otherSeed = await CreateRecoveryAppAsync(otherDatabase.GetConnectionString(), new Clock());
        await using var otherApp = otherSeed.App;
        await AppointmentTests.ConfigureAsync(otherApp);
        using var otherOwner = await InviteOwnerAsync(otherSeed);
        using var otherStaff = otherApp.CreateClient();
        const string email = "other-installation@example.test";
        await InviteWithPermissionsAsync(otherOwner, otherStaff, email, ["AppointmentRead", "AppointmentReschedule", "AppointmentReassign"]);
        await EnableStaffMfaAsync(otherStaff, email);
        var path = Appointments + appointment.Id;
        await ExpectGetAsync(otherStaff, path + "/move-staff", HttpStatusCode.NotFound);
        await ExpectGetAsync(otherStaff, path + Available(appointment.StaffMemberId), HttpStatusCode.NotFound);
        await ExpectMoveAsync(otherStaff, path, new(appointment.Version, Guid.NewGuid(), appointment.StaffMemberId, At("11:00")), HttpStatusCode.NotFound);
        Assert.Empty(await db.AppointmentMoveCommands.AsNoTracking().ToArrayAsync(Token));
    }

    private static string At(string hour) => $"2026-10-16T{hour}:00+03:00";
    private static string Available(Guid member, string date = "2026-10-16") => $"/move-availability?staffMemberId={member}&date={date}";

    private static async Task<AppointmentEndpoints.AppointmentResponse> BookAsync(HttpClient owner, ServiceDefinition service, Guid member, string time)
    {
        using var response = await PostAsync(owner, Appointments,
            new AppointmentEndpoints.CreateRequest(Guid.NewGuid(), service.Id, service.Version, member, At(time), "Sentetik müşteri", "05000000001"), await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Assert.IsType<AppointmentEndpoints.AppointmentResponse>(await response.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token));
    }

    private static async Task<JsonElement> ExpectMoveAsync(HttpClient client, string path, AppointmentMoveEndpoints.Request request, HttpStatusCode status)
    {
        using var response = await PostAsync(client, path + "/move", request, await GetCsrfAsync(client));
        Assert.Equal(status, response.StatusCode);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<JsonElement>(Token) : default;
    }

    private static async Task ExpectGetAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(status, response.StatusCode);
    }
}
