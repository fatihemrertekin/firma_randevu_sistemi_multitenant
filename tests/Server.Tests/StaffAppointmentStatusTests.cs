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
public sealed class StaffAppointmentStatusTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Appointments = "/api/appointments/";
    private static readonly string[] Actions = ["confirm", "cancel", "complete", "no-show"];
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 10, 15, 6, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task StaffStatusActionsAreIndependentAuditedAndUseCurrentPhonePermission()
    {
        await using var database = RecoveryDatabase();
        await database.StartAsync(Token);
        var clock = new Clock();
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), clock);
        await using var app = seed.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seed);
        using var approver = app.CreateClient();
        using var operatorClient = app.CreateClient();
        using var reader = app.CreateClient();
        await InviteWithPermissionsAsync(owner, approver, "approve@example.test", ["AppointmentRead", "AppointmentConfirm"]);
        await InviteWithPermissionsAsync(owner, operatorClient, "operator@example.test",
            ["AppointmentRead", "AppointmentCancel", "AppointmentComplete", "AppointmentNoShow", "CustomerPhoneRead"]);
        await InviteWithPermissionsAsync(owner, reader, "reader@example.test", ["AppointmentRead"]);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = await db.ServiceDefinitions.AsNoTracking().SingleAsync(Token);
        var person = await db.StaffMembers.AsNoTracking().OrderBy(row => row.Id).LastAsync(Token);
        async Task<AppointmentEndpoints.AppointmentResponse> BookAsync(string hour, bool pending = false)
        {
            var value = new AppointmentEndpoints.CreateRequest(Guid.NewGuid(), service.Id, service.Version, person.Id,
                "2026-10-15T" + hour + ":00+03:00", "Sentetik müşteri", "05000000001");
            using var response = await PostAsync(owner, Appointments + (pending ? "pending" : ""), value, await GetCsrfAsync(owner));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return Assert.IsType<AppointmentEndpoints.AppointmentResponse>(await response.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(Token));
        }

        var pending = await BookAsync("11:00", pending: true);
        var rejected = await BookAsync("12:00", pending: true);
        var expired = await BookAsync("13:00", pending: true);
        var completed = await BookAsync("10:00");
        var absent = await BookAsync("10:30");
        var ownerCancelled = await BookAsync("14:00");
        var restricted = await BookAsync("15:00");
        foreach (var action in Actions)
            await ExpectAsync(approver, pending, action, HttpStatusCode.Forbidden);
        await EnableStaffMfaAsync(approver, "approve@example.test");
        await EnableStaffMfaAsync(operatorClient, "operator@example.test");
        await EnableStaffMfaAsync(reader, "reader@example.test");
        foreach (var action in Actions)
        {
            await ExpectAsync(reader, pending, action, HttpStatusCode.Forbidden);
            if (action != "confirm") await ExpectAsync(approver, pending, action, HttpStatusCode.Forbidden);
        }
        await ExpectAsync(operatorClient, pending, "confirm", HttpStatusCode.Forbidden);
        using var noCsrf = await PostAsync(approver, $"{Appointments}{pending.Id}/confirm", Command(pending), null);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        await ExpectAsync(approver, pending with { Version = Guid.NewGuid() }, "confirm", HttpStatusCode.Conflict);
        await ExpectAsync(operatorClient, completed, "complete", HttpStatusCode.Conflict);
        await ExpectAsync(operatorClient, absent, "no-show", HttpStatusCode.Conflict);

        var csrf = await GetCsrfAsync(approver);
        var path = $"{Appointments}{pending.Id}/confirm";
        var request = Command(pending);
        var concurrent = await Task.WhenAll(PostAsync(approver, path, request, csrf), PostAsync(approver, path, request, csrf));
        try
        {
            Guid? version = null;
            foreach (var response in concurrent)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var data = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
                Assert.Equal("Confirmed", data.GetProperty("status").GetString());
                Assert.False(data.TryGetProperty("customerPhone", out _));
                version ??= data.GetProperty("version").GetGuid();
                Assert.Equal(version, data.GetProperty("version").GetGuid());
            }
            Assert.Single(await db.AppointmentStatusCommands.AsNoTracking().Where(row => row.AppointmentId == pending.Id).ToArrayAsync(Token));
        }
        finally { foreach (var response in concurrent) response.Dispose(); }
        var cancellationRequest = Command(rejected);
        using var cancellation = await PostAsync(operatorClient, $"{Appointments}{rejected.Id}/cancel", cancellationRequest, await GetCsrfAsync(operatorClient));
        Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);
        Assert.Equal("+905000000001", (await cancellation.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("customerPhone").GetString());
        await ExpectAsync(owner, ownerCancelled, "cancel", HttpStatusCode.OK);
        using var move = await PostAsync(operatorClient, $"{Appointments}{rejected.Id}/move", new { }, await GetCsrfAsync(operatorClient));
        Assert.Equal(HttpStatusCode.Forbidden, move.StatusCode);

        clock.Now = clock.Now.AddMinutes(31);
        var deadline = await ExpectAsync(approver, expired, "confirm", HttpStatusCode.Conflict);
        Assert.Equal("appointment_pending_expired", deadline.GetProperty("code").GetString());
        clock.Now = new(2026, 10, 15, 7, 40, 0, TimeSpan.Zero);
        await ExpectAsync(operatorClient, completed, "cancel", HttpStatusCode.Conflict);
        await ExpectAsync(operatorClient, completed, "complete", HttpStatusCode.OK);
        await ExpectAsync(operatorClient, absent, "no-show", HttpStatusCode.OK);
        db.SubscriptionPeriods.Add(SubscriptionData.Period(new(2026, 10, 1)));
        await db.SaveChangesAsync(Token);
        var subscription = await ExpectAsync(operatorClient, restricted, "cancel", HttpStatusCode.Forbidden);
        Assert.Equal("subscription_read_only", subscription.GetProperty("code").GetString());
        using var replay = await PostAsync(approver, path, request, csrf);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.False((await replay.Content.ReadFromJsonAsync<JsonElement>(Token)).TryGetProperty("customerPhone", out _));

        var staff = await db.Users.AsNoTracking().SingleAsync(row => row.Email == "approve@example.test", Token);
        Assert.Equal(staff.Id, (await db.AppointmentAudits.AsNoTracking().SingleAsync(row => row.AppointmentId == pending.Id && row.Kind == "StaffConfirmed", Token)).ActorId);
        var audit = Assert.IsType<AuditLogEndpoints.Page>(await owner.GetFromJsonAsync<AuditLogEndpoints.Page>("/api/audit-log/", Token));
        Assert.Contains(audit.Items, row => row.Actor == "approve@example.test" && row.Action == "Çalışan onayladı");
        Assert.Contains(audit.Items, row => row.Actor == "operator@example.test" && row.Action == "Çalışan tamamlandı olarak işaretledi");
        Assert.Contains(audit.Items, row => row.Action == "İşletme sahibi iptal etti");
        var accounts = Assert.IsType<StaffAccountEndpoints.StaffPage>(await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>("/api/staff-accounts/", Token));
        using var revoked = await PostAsync(owner, $"/api/staff-accounts/{staff.Id}/permissions",
            new { version = accounts.Items.Single(row => row.Id == staff.Id).Version, permissions = new[] { "AppointmentRead" } }, await GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        clock.Now = clock.Now.AddSeconds(1);
        using var deniedReplay = await PostAsync(approver, path, request, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedReplay.StatusCode);
    }

    private static AppointmentStatusEndpoints.Request Command(AppointmentEndpoints.AppointmentResponse appointment) => new(appointment.Version, Guid.NewGuid());

    private static async Task<JsonElement> ExpectAsync(HttpClient client, AppointmentEndpoints.AppointmentResponse appointment, string action, HttpStatusCode status)
    {
        using var response = await PostAsync(client, $"{Appointments}{appointment.Id}/{action}", Command(appointment), await GetCsrfAsync(client));
        Assert.Equal(status, response.StatusCode);
        return response.Content.Headers.ContentType?.MediaType is "application/json" or "application/problem+json"
            ? await response.Content.ReadFromJsonAsync<JsonElement>(Token) : default;
    }
}
