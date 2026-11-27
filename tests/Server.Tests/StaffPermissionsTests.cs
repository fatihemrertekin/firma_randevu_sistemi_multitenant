using System.Globalization;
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
public sealed class StaffPermissionsTests
{
    [Fact]
    public async Task InviteGrantsAreAccountScopedMfaGatedAndRevocable()
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = RecoveryDatabase();
        await database.StartAsync(token);
        var seeded = await CreateRecoveryAppAsync(database.GetConnectionString());
        await using var app = seeded.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seeded);
        using var staff = app.CreateClient();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = await db.ServiceDefinitions.SingleAsync(token);
        var member = await db.StaffMembers.OrderBy(item => item.Id).FirstAsync(token);
        var day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        const string phone = "+905000000001";
        using var booking = await PostAsync(owner, "/api/appointments/", new AppointmentEndpoints.CreateRequest(
            Guid.NewGuid(), service.Id, service.Version, member.Id,
            day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T10:00:00+03:00", "Sentetik müşteri", phone), await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.Created, booking.StatusCode);
        var appointment = Assert.IsType<AppointmentEndpoints.AppointmentResponse>(
            await booking.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(token));
        Assert.Equal(phone, appointment.CustomerPhone);
        var detailPath = $"/api/appointments/{appointment.Id}";
        using var invalid = await PostAsync(owner, InvitePath,
            new { email = StaffEmail, verifiedRecipient = true, permissions = new[] { "AppointmentCancel" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var invite = await PostAsync(owner, InvitePath,
            new { email = StaffEmail, verifiedRecipient = true, permissions = new[] { "AppointmentRead", "AppointmentCancel" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.OK, invite.StatusCode);
        var issued = Assert.IsType<StaffInvitationEndpoints.IssuedResponse>(
            await invite.Content.ReadFromJsonAsync<StaffInvitationEndpoints.IssuedResponse>(token));
        using var accepted = await AcceptInviteAsync(staff, issued.Token, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        const string accounts = "/api/staff-accounts/";
        var list = Assert.IsType<StaffAccountEndpoints.StaffPage>(
            await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>(accounts, token));
        var listed = Assert.Single(list.Items);
        Assert.Equal(new[] { "AppointmentRead", "AppointmentCancel" }, listed.Permissions);
        await LoginPasswordStaffAsync(staff);
        var beforeMfa = Assert.IsType<PermissionSession>(await staff.GetFromJsonAsync<PermissionSession>("/api/auth/me", token));
        Assert.Empty(beforeMfa.StaffPermissions);
        using var appointmentsBeforeMfa = await staff.GetAsync("/api/appointments/", token);
        Assert.Equal(HttpStatusCode.Forbidden, appointmentsBeforeMfa.StatusCode);
        var editPath = accounts + listed.Id + "/permissions";
        using var staffDenied = await PostAsync(staff, editPath, new { version = listed.Version, permissions = Array.Empty<string>() }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.Forbidden, staffDenied.StatusCode);
        using var ownerNoCsrf = await PostAsync(owner, editPath, new { version = listed.Version, permissions = Array.Empty<string>() }, null);
        Assert.Equal(HttpStatusCode.BadRequest, ownerNoCsrf.StatusCode);

        using var setup = await PostAsync(staff, "/api/auth/mfa/setup", new { password = Password }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var setupBody = Assert.IsType<SetupResponse>(await setup.Content.ReadFromJsonAsync<SetupResponse>(token));
        using var enable = await PostAsync(staff, "/api/auth/mfa/enable",
            new { password = Password, code = GenerateAuthenticatorCode(setupBody.Key) }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        var recovery = Assert.IsType<EnableResponse>(await enable.Content.ReadFromJsonAsync<EnableResponse>(token));
        Assert.Equal(8, recovery.RecoveryCodes.Length);
        using var passwordStage = await PostAsync(staff, "/api/auth/login", new { email = StaffEmail, password = Password }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.Accepted, passwordStage.StatusCode);
        await CompleteMfaAsync(staff, setupBody.Key);
        var ready = Assert.IsType<PermissionSession>(await staff.GetFromJsonAsync<PermissionSession>("/api/auth/me", token));
        Assert.False(ready.OwnerAccess);
        Assert.Equal(listed.Permissions, ready.StaffPermissions);
        using var appointments = await staff.GetAsync("/api/appointments/", token);
        Assert.Equal(HttpStatusCode.OK, appointments.StatusCode);
        using var withoutPhone = await staff.GetAsync(detailPath, token);
        Assert.Equal(HttpStatusCode.OK, withoutPhone.StatusCode);
        Assert.True(withoutPhone.Headers.CacheControl?.NoStore);
        using var privateDetail = JsonDocument.Parse(await withoutPhone.Content.ReadAsStringAsync(token));
        Assert.False(privateDetail.RootElement.TryGetProperty("customerPhone", out _));
        using var createDenied = await PostAsync(staff, "/api/appointments/", new { }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.Forbidden, createDenied.StatusCode);
        using var personnelDenied = await staff.GetAsync("/api/staff-members/", token);
        Assert.Equal(HttpStatusCode.Forbidden, personnelDenied.StatusCode);
        using var recoveryCount = await staff.GetAsync("/api/auth/mfa/recovery-codes", token);
        Assert.Equal(HttpStatusCode.OK, recoveryCount.StatusCode);
        using var mfaStaffDenied = await PostAsync(staff, editPath, new { version = listed.Version, permissions = new[] { "CustomerPhoneRead" } }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.Forbidden, mfaStaffDenied.StatusCode);
        using var staffAudit = await staff.GetAsync("/api/audit-log/", token);
        Assert.Equal(HttpStatusCode.Forbidden, staffAudit.StatusCode);

        var refreshed = Assert.IsType<StaffAccountEndpoints.StaffPage>(
            await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>(accounts, token));
        using var stale = await PostAsync(owner, editPath, new { version = "stale-version", permissions = Array.Empty<string>() }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var expanded = new[] { "AppointmentRead", "PersonnelRead", "ServiceRead", "CustomerPhoneRead" };
        using var edit = await PostAsync(owner, editPath, new { version = Assert.Single(refreshed.Items).Version, permissions = expanded }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        using var revokedDetail = await staff.GetAsync(detailPath, token);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedDetail.StatusCode);
        using var revoked = await staff.GetAsync("/api/auth/me", token);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var staffRelogin = await PostAsync(staff, "/api/auth/login", new { email = StaffEmail, password = Password }, await GetCsrfAsync(staff));
        Assert.Equal(HttpStatusCode.Accepted, staffRelogin.StatusCode);
        await CompleteMfaAsync(staff, setupBody.Key);
        var changed = Assert.IsType<PermissionSession>(await staff.GetFromJsonAsync<PermissionSession>("/api/auth/me", token));
        Assert.Equal(expanded.Order(StringComparer.Ordinal), changed.StaffPermissions.Order(StringComparer.Ordinal));
        using var services = await staff.GetAsync("/api/services/", token);
        Assert.Equal(HttpStatusCode.OK, services.StatusCode);
        using var hours = await staff.GetAsync($"/api/staff-members/{member.Id}/hours", token);
        Assert.Equal(HttpStatusCode.OK, hours.StatusCode);
        using var assignments = await staff.GetAsync($"/api/staff-members/{member.Id}/assigned-services", token);
        Assert.Equal(HttpStatusCode.OK, assignments.StatusCode);
        using var managementAssignments = await staff.GetAsync($"/api/staff-members/{member.Id}/services", token);
        Assert.Equal(HttpStatusCode.Forbidden, managementAssignments.StatusCode);
        var allowed = Assert.IsType<AppointmentEndpoints.AppointmentResponse>(
            await staff.GetFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(detailPath, token));
        Assert.Equal(phone, allowed.CustomerPhone);
        var audits = await db.StaffPermissionAudits.AsNoTracking().Where(row => row.StaffId == listed.Id).OrderBy(row => row.OccurredAt).ToArrayAsync(token);
        Assert.Collection(audits,
            first => { Assert.Equal(seeded.OwnerId, first.ActorId); Assert.Equal(StaffPermissions.None, first.Previous); Assert.Equal(StaffPermissions.AppointmentRead | StaffPermissions.AppointmentCancel, first.Current); },
            last => { Assert.Equal(seeded.OwnerId, last.ActorId); Assert.Equal(StaffPermissions.AppointmentRead | StaffPermissions.PersonnelRead | StaffPermissions.ServiceRead | StaffPermissions.CustomerPhoneRead, last.Current); });
        var firstPage = Assert.IsType<AuditLogEndpoints.Page>(await owner.GetFromJsonAsync<AuditLogEndpoints.Page>(
            "/api/audit-log/?category=security&pageSize=1", token));
        var newest = Assert.Single(firstPage.Items);
        Assert.Equal($"15:{audits[1].Id:D}", newest.Id);
        Assert.NotNull(firstPage.NextCursor);
        var nextPage = Assert.IsType<AuditLogEndpoints.Page>(await owner.GetFromJsonAsync<AuditLogEndpoints.Page>(
            "/api/audit-log/?category=security&pageSize=1&cursor=" + firstPage.NextCursor, token));
        Assert.NotEqual(newest.Id, Assert.Single(nextPage.Items).Id);
    }

    private sealed record PermissionSession(bool OwnerAccess, string[] StaffPermissions);
}
