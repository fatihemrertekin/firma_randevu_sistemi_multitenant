using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;
using static Server.Tests.Support.IdentityTestEnvironment;
using static Server.Tests.Support.StaffTestSupport;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class StaffQueuedAcceptanceTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 15, 6, 0, 0, TimeSpan.Zero);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQueuedMoveCannotCommitAfterOwnerRevokesAccess(bool deactivate)
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = RecoveryDatabase();
        await database.StartAsync(token);
        var seed = await CreateRecoveryAppAsync(database.GetConnectionString(), new Clock());
        await using var app = seed.App;
        await AppointmentTests.ConfigureAsync(app);
        using var owner = await InviteOwnerAsync(seed);
        using var staff = app.CreateClient();
        const string email = "queued-move@example.test";
        await InviteWithPermissionsAsync(owner, staff, email, ["AppointmentRead", "AppointmentReschedule"]);
        await EnableStaffMfaAsync(staff, email);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = await db.ServiceDefinitions.AsNoTracking().SingleAsync(token);
        var memberId = await db.StaffMembers.AsNoTracking().OrderBy(member => member.Id).Select(member => member.Id).FirstAsync(token);
        var ownerCsrf = await GetCsrfAsync(owner);
        var staffCsrf = await GetCsrfAsync(staff);
        using var creation = await PostAsync(owner, "/api/appointments/", new AppointmentEndpoints.CreateRequest(
            Guid.NewGuid(), service.Id, service.Version, memberId, "2026-10-16T10:00:00+03:00", "Sentetik bekleyen işlem", "05000000001"), ownerCsrf);
        Assert.Equal(HttpStatusCode.Created, creation.StatusCode);
        var booking = Assert.IsType<AppointmentEndpoints.AppointmentResponse>(
            await creation.Content.ReadFromJsonAsync<AppointmentEndpoints.AppointmentResponse>(token));
        var accounts = Assert.IsType<StaffAccountEndpoints.StaffPage>(
            await owner.GetFromJsonAsync<StaffAccountEndpoints.StaffPage>("/api/staff-accounts/", token));
        var account = accounts.Items.Single(item => item.Email == email);

        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using (var rowLock = new NpgsqlCommand("SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\" = @staff FOR UPDATE", connection, transaction))
        {
            rowLock.Parameters.AddWithValue("staff", account.Id);
            await rowLock.ExecuteScalarAsync(token);
        }
        var accountPath = $"/api/staff-accounts/{account.Id}/";
        object update = deactivate ? new { version = account.Version } : new { version = account.Version, permissions = new[] { "AppointmentRead" } };
        var ownerWrite = PostAsync(owner, accountPath + (deactivate ? "deactivate" : "permissions"), update, ownerCsrf);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(TimeSpan.FromSeconds(7));
        async Task WaitForRequestsAsync(int count)
        {
            while (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock'")
                .SingleAsync(wait.Token) < count)
                await Task.Delay(20, wait.Token);
        }
        await WaitForRequestsAsync(1);
        var move = PostAsync(staff, $"/api/appointments/{booking.Id}/move",
            new AppointmentMoveEndpoints.Request(booking.Version, Guid.NewGuid(), memberId, "2026-10-16T11:00:00+03:00"), staffCsrf);
        await WaitForRequestsAsync(2);
        await transaction.CommitAsync(token);
        using var revoked = await ownerWrite;
        using var denied = await move;
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.False(await db.AppointmentMoveCommands.AnyAsync(row => row.AppointmentId == booking.Id, token));
        Assert.Equal(booking.Version, await db.Appointments.Where(row => row.Id == booking.Id).Select(row => row.Version).SingleAsync(token));
        Assert.Equal(booking.StartsAt, await db.AppointmentTimeBlocks.Where(row => row.AppointmentId == booking.Id).Select(row => row.StartsAt).SingleAsync(token));
        Assert.Equal(1, await db.AppointmentAudits.CountAsync(row => row.AppointmentId == booking.Id, token));
    }
}
