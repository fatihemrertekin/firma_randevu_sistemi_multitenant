using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class SmsRemovalMigrationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    [Fact]
    public async Task ForwardMigrationRevokesLegacyConsentAndBudgetPreservesAppointmentAndEmptyRollbackWorks()
    {
        await using var f = new BookingTestFixture.Fixture();
        await f.StartAsync("20261109220210_WhatsAppReminders");
        await using var db = f.Db();
        var migrator = db.GetService<IMigrator>();
        var appointmentId = Guid.NewGuid();
        db.Appointments.Add(new Server.Infrastructure.Appointment
        {
            Id = appointmentId,
            Source = "Public",
            BookingPolicyVersion = f.PolicyVersion,
            CustomerCancellationLeadMinutes = 120,
            RequiresBusinessApproval = false,
            RequestKey = Guid.NewGuid(),
            RequestHash = new string('A', 64),
            CustomerName = "Sentetik müşteri",
            CustomerPhone = "+905000000001",
            CreatedAt = f.Clock.Now.UtcDateTime,
            Version = Guid.NewGuid()
        });
        db.AppointmentAudits.Add(new Server.Infrastructure.AppointmentAudit
        {
            Id = Guid.NewGuid(),
            AppointmentId = appointmentId,
            AppointmentVersion = Guid.NewGuid(),
            OccurredAt = f.Clock.Now.UtcDateTime,
            Kind = "PublicCreated"
        });
        await db.SaveChangesAsync(Token);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "WhatsAppConsents" ("AppointmentId","PhoneHash","TextVersion","AcceptedAt","Source")
            VALUES ({appointmentId},{WhatsAppReminders.Hash("+905000000001")},'whatsapp-appointment-v1',{f.Clock.Now},'PublicAccess');
            INSERT INTO "BookingSmsBudgetPolicies" ("Id","InstanceId","KeyId","UnitPriceTry","DailyCalls","MonthlyCalls","TotalCalls","DailyTry","MonthlyTry","TotalTry","StartsAt","EndsAt")
            VALUES ({Guid.NewGuid()},'legacy-test',repeat('A',64),0.1,1,1,1,1,1,1,{f.Clock.Now},{f.Clock.Now.AddDays(1)});
            """, Token);
        var before = await db.Appointments.AsNoTracking().Select(x => new { x.Id, x.Version, x.CustomerName, x.CustomerPhone, x.RequestHash }).ToArrayAsync(Token);
        await migrator.MigrateAsync("20261110100257_PublicBookingCreationProof", Token);
        db.ChangeTracker.Clear();
        Assert.Equal(before, await db.Appointments.AsNoTracking().Select(x => new { x.Id, x.Version, x.CustomerName, x.CustomerPhone, x.RequestHash }).ToArrayAsync(Token));
        Assert.NotNull((await db.WhatsAppConsents.SingleAsync(Token)).RevokedAt);
        Assert.Null((await db.WhatsAppConsents.SingleAsync(Token)).VerifiedAt);
        Assert.True(await db.Database.SqlQueryRaw<bool>("SELECT bool_and(\"RevokedAt\" IS NOT NULL) AS \"Value\" FROM \"BookingSmsBudgetPolicies\"").SingleAsync(Token));
        Assert.Single(await db.AppointmentAudits.ToArrayAsync(Token));
        Assert.Empty(await db.WhatsAppJobs.ToArrayAsync(Token));
        await migrator.MigrateAsync("20261109220210_WhatsAppReminders", Token);
        await migrator.MigrateAsync("20261110100257_PublicBookingCreationProof", Token);
        await db.Database.MigrateAsync(Token);
        await BookingTestFixture.AssertNoLegacySchemaAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task P13DownProtectsProofAndQuotaAndCurrentGrantsDenyLegacyWrites()
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(BookingTestFixture.BeforeSmsCleanup);
        var booking = await WhatsAppConsentProofTests.Book(f); using var guest = booking.Guest;
        await using var db = f.Base.Db();
        var migrator = db.GetService<IMigrator>();
        var proofFailure = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => migrator.MigrateAsync("20261110095336_SmsFreeBookingAndWhatsAppConsent", Token));
        Assert.Contains("P13 access proof exists", proofFailure.MessageText);
        Assert.Single(await db.Appointments.ToArrayAsync(Token)); Assert.Single(await db.PublicBookingQuotaEvents.ToArrayAsync(Token));
        var before = (await db.PublicAppointmentAccesses.SingleAsync(Token)).CreationProofHash;
        await db.Database.ExecuteSqlRawAsync("UPDATE \"PublicAppointmentAccesses\" SET \"CreationProofHash\"=NULL", Token);
        var quotaFailure = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => migrator.MigrateAsync("20261109220210_WhatsAppReminders", Token));
        Assert.Contains("P13 proof/quota data exists", quotaFailure.MessageText);
        // EF committed the empty proof-column downgrade before the quota migration refused its own downgrade.
        Assert.Equal("20261110095336_SmsFreeBookingAndWhatsAppConsent", (await db.Database.GetAppliedMigrationsAsync(Token)).Last());
        Assert.Single(await db.PublicBookingQuotaEvents.ToArrayAsync(Token));
        await migrator.MigrateAsync(BookingTestFixture.BeforeSmsCleanup, Token);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"PublicAppointmentAccesses\" SET \"CreationProofHash\"={before}", Token);
        await db.Database.ExecuteSqlRawAsync("CREATE ROLE app_user LOGIN PASSWORD 'SyntheticApp!123'; GRANT USAGE ON SCHEMA public TO app_user", Token);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../deploy/app-user-grants.sql")), Token), Token);
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(f.Base.Database.GetConnectionString()) { Username = "app_user", Password = "SyntheticApp!123" }.ConnectionString;
        await using var limited = new Server.Infrastructure.AppDbContext(new DbContextOptionsBuilder<Server.Infrastructure.AppDbContext>().UseNpgsql(connection).Options);
        foreach (var sql in new[] { "DELETE FROM \"PublicBookingQuotaEvents\"", "DELETE FROM \"WhatsAppJobs\"", "DELETE FROM \"WhatsAppConsents\"",
            "DELETE FROM \"BookingSmsAttempts\"", "UPDATE \"BookingSmsJobs\" SET \"Status\"='Pending'",
            "UPDATE \"BookingSmsAttempts\" SET \"Outcome\"='Started'", "UPDATE \"AppointmentReminderJobs\" SET \"Status\"='Pending'" })
            Assert.Equal("42501", (await Assert.ThrowsAsync<Npgsql.PostgresException>(() => limited.Database.ExecuteSqlRawAsync(sql, Token))).SqlState);
        await db.Database.MigrateAsync(Token);
        await BookingTestFixture.AssertNoLegacySchemaAsync(db);
        Assert.Equal(before, (await db.PublicAppointmentAccesses.AsNoTracking().SingleAsync(Token)).CreationProofHash);
    }
}
