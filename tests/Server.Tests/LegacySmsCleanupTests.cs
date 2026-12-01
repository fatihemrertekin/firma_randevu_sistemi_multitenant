using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class LegacySmsCleanupTests
{
    private const string Previous = "20261110100257_PublicBookingCreationProof";
    private const string Cleanup = "20261110201338_RemoveLegacySmsInfrastructure";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FreshInstallHasNoLegacyTablesFunctionOrPendingModelChanges()
    {
        await using var f = new BookingTestFixture.Fixture(); await f.StartAsync();
        await using var db = f.Db();
        await AssertCleanSchemaAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Throws<NotSupportedException>(() => db.GetService<IMigrator>().GenerateScript(fromMigration: db.Database.GetMigrations().Last(), toMigration: Previous));
    }

    [Fact]
    public async Task PreWhatsAppSchemaUpgradesWithoutChangingStaffServicesOrPayments()
    {
        await using var f = new BookingTestFixture.Fixture(); await f.StartAsync("20261028232456_SubscriptionRecords");
        await using var db = f.Db();
        var period = SubscriptionData.Period(new(2026, 10, 1));
        db.Add(period);
        await db.SaveChangesAsync(Token);
        db.Add(SubscriptionData.Payment(period.Id, 400m, "SYNTHETIC-SMS-CLEANUP"));
        await db.SaveChangesAsync(Token);
        var before = await BookingTestFixture.Fingerprints(db);
        await db.Database.MigrateAsync(Token);
        var after = await BookingTestFixture.Fingerprints(db);
        foreach (var table in new[] { "BusinessProfiles", "StaffMembers", "ServiceDefinitions", "SubscriptionPeriods", "SubscriptionPayments" })
            Assert.Equal(before[table], after[table]);
        Assert.Contains("WhatsAppConsentChallenges", after.Keys);
        await AssertCleanSchemaAsync(db);
    }

    [Fact]
    public async Task PopulatedUpgradePreservesBusinessAndWhatsAppDataAndLegacyBackupCanBeRestored()
    {
        await using var f = new WhatsAppReminderTests.Fixture(); await f.Start(Previous);
        using var owner = await f.Owner(); await f.Connect(owner); await f.Enable(owner);
        var appointment = await f.Book(owner);
        await using var db = f.Base.Db();
        var period = SubscriptionData.Period(new(2026, 11, 1));
        db.Add(period);
        db.IdentityEmailQuotas.Add(new() { Day = new(2026, 10, 17), Attempts = 2 });
        await db.SaveChangesAsync(Token);
        db.Add(SubscriptionData.Payment(period.Id, 400m, "SYNTHETIC-SMS-CLEANUP"));
        await db.SaveChangesAsync(Token);
        await SeedLegacyAsync(db, appointment.Id, f.Base.Clock.Now);
        var before = await BookingTestFixture.Fingerprints(db);
        foreach (var command in new[]
        {
            new[] { "pg_dump", "-U", "postgres", "-d", "p02_recovery", "-Fc", "-f", "/tmp/legacy-before-cleanup.dump" },
            new[] { "createdb", "-U", "postgres", "legacy_backup_check" },
            new[] { "pg_restore", "-U", "postgres", "-d", "legacy_backup_check", "--exit-on-error", "/tmp/legacy-before-cleanup.dump" }
        }) Assert.Equal(0, (await f.Base.Database.ExecAsync(command, Token)).ExitCode);
        var restoredConnection = new NpgsqlConnectionStringBuilder(f.Base.Database.GetConnectionString()) { Database = "legacy_backup_check" }.ConnectionString;
        await using (var restored = new Server.Infrastructure.AppDbContext(new DbContextOptionsBuilder<Server.Infrastructure.AppDbContext>().UseNpgsql(restoredConnection).Options))
        {
            Assert.Equal(before, await BookingTestFixture.Fingerprints(restored));
            var history = (await restored.Database.GetAppliedMigrationsAsync(Token)).ToArray();
            Assert.Equal(38, history.Length);
            Assert.Equal(Previous, history[^1]);
            await restored.Database.MigrateAsync(Token);
            await AssertCleanSchemaAsync(restored);
            await AssertPreservedAsync(restored, before);
            await AssertRuntimeGrantsAsync(restored);
        }
        await db.Database.MigrateAsync(Token);
        await AssertPreservedAsync(db, before);
        await AssertCleanSchemaAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
        await f.Work();
        Assert.Empty(f.Meta.Sent);
        Assert.Single(await db.WhatsAppConsents.ToArrayAsync(Token));
        Assert.Equal(new[] { 120, 1440 }, await db.WhatsAppJobs.OrderBy(job => job.LeadMinutes).Select(job => job.LeadMinutes).ToArrayAsync(Token));
        await f.Due(); await f.Work();
        Assert.Single(f.Meta.Sent);
        await f.Work();
        Assert.Single(f.Meta.Sent);
    }

    [Fact]
    public async Task UnexpectedExternalForeignKeyAbortsTheEntireCleanupTransaction()
    {
        await using var f = new BookingTestFixture.Fixture(); await f.StartAsync(Previous);
        await using var db = f.Db();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE \"ExternalSmsReference\" (\"Id\" uuid REFERENCES \"BookingSmsBudgetPolicies\"(\"Id\"));", Token);
        var before = await BookingTestFixture.Fingerprints(db);
        var failure = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync(Token));
        Assert.Equal("2BP01", failure.SqlState);
        Assert.Equal(before, await BookingTestFixture.Fingerprints(db));
        Assert.Equal(Previous, (await db.Database.GetAppliedMigrationsAsync(Token)).Last());
        Assert.NotNull(await db.Database.SqlQueryRaw<string?>("SELECT to_regprocedure('guard_appointment_reminder_history()')::text AS \"Value\"").SingleAsync(Token));
    }

    [Fact]
    public async Task ProductionStartupDoesNotApplyTheDestructiveMigration()
    {
        await using var f = new BookingTestFixture.Fixture(); await f.StartAsync(Previous);
        await using var app = f.App.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Auth:InstanceId", "cleanup-startup-test");
            builder.UseSetting("Auth:KeysDirectory", Path.GetFullPath(Path.Combine(".local", "sms-cleanup", "startup-keys", Guid.NewGuid().ToString("N"))));
        });
        using var client = app.CreateClient();
        using var response = await client.GetAsync("/health/ready", Token);
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await using var db = f.Db();
        Assert.Equal(Previous, (await db.Database.GetAppliedMigrationsAsync(Token)).Last());
        Assert.Equal(7, await db.Database.SqlQueryRaw<int>("SELECT count(*)::integer AS \"Value\" FROM pg_tables WHERE schemaname='public' AND tablename IN ('BookingVerifications','BookingSmsJobs','BookingVerificationQuotaEvents','BookingSmsPeriods','BookingSmsBudgetPolicies','BookingSmsAttempts','AppointmentReminderJobs')").SingleAsync(Token));
    }

    private static async Task AssertCleanSchemaAsync(Server.Infrastructure.AppDbContext db)
    {
        var history = (await db.Database.GetAppliedMigrationsAsync(Token)).ToArray();
        Assert.Equal(db.Database.GetMigrations().ToArray(), history);
        Assert.Equal(Cleanup, history[38]);
        await BookingTestFixture.AssertNoLegacySchemaAsync(db);
        Assert.Null(await db.Database.SqlQueryRaw<string?>(
            "SELECT to_regprocedure('public.guard_appointment_reminder_history()')::text AS \"Value\"").SingleAsync(Token));
    }

    private static async Task AssertPreservedAsync(Server.Infrastructure.AppDbContext db, Dictionary<string, string> before)
    {
        var after = await BookingTestFixture.Fingerprints(db);
        Assert.Equal(7, before.Keys.Except(after.Keys).Count());
        Assert.Equal(new[] { "StaffAccountPermissions", "StaffPermissionAudits", "TenantSessions" }, after.Keys.Except(before.Keys).Order().ToArray());
        Assert.False(await db.Set<Server.Features.Identity.TenantSession>().AnyAsync(Token));
        Assert.False(await db.StaffAccountPermissions.AnyAsync(Token));
        Assert.False(await db.StaffPermissionAudits.AnyAsync(Token));
        foreach (var table in before.Keys.Intersect(after.Keys).Where(table => table != "__EFMigrationsHistory"))
            Assert.Equal(before[table], after[table]);
    }

    private static async Task AssertRuntimeGrantsAsync(Server.Infrastructure.AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE ROLE app_user LOGIN; REVOKE CREATE ON SCHEMA public FROM PUBLIC; GRANT USAGE ON SCHEMA public TO app_user;", Token);
        var deploy = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../deploy"));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(deploy, "app-user-grants.sql"), Token), Token);
        var expected = await db.Database.SqlQueryRaw<bool>("""
            SELECT NOT has_schema_privilege('app_user','public','CREATE')
                AND has_table_privilege('app_user','public."Appointments"','SELECT')
                AND has_table_privilege('app_user','public."Appointments"','INSERT')
                AND has_table_privilege('app_user','public."PublicBookingQuotaEvents"','INSERT')
                AND has_table_privilege('app_user','public."WhatsAppSettings"','SELECT')
                AND has_table_privilege('app_user','public."IdentityEmailQuotas"','UPDATE')
                AND NOT has_table_privilege('app_user','public."SubscriptionPayments"','INSERT')
                AND NOT has_table_privilege('app_user','public."AppointmentAudits"','DELETE') AS "Value"
            """).SingleAsync(Token);
        Assert.True(expected);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(deploy, "Invalidate-RestoredPublicAccess.sql"), Token), Token);
    }

    private static async Task SeedLegacyAsync(Server.Infrastructure.AppDbContext db, Guid appointment, DateTimeOffset now)
    {
        var proof = Guid.NewGuid(); var job = Guid.NewGuid(); var policy = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "BookingVerifications" ("Id","RequestKey","RequestHash","SecretHash","PhoneHash","IpHash","UsedCodeHashes","CodeVersion","FailedAttempts","CreatedAt","ExpiresAt","ResendAt","UpdatedAt")
            VALUES ({proof},{Guid.NewGuid()},repeat('A',64),repeat('B',64),repeat('C',64),repeat('D',64),ARRAY[]::text[],1,0,{now},{now.AddMinutes(5)},{now.AddMinutes(1)},{now});
            INSERT INTO "BookingSmsJobs" ("Id","ChallengeId","CodeVersion","Status","Attempts","ExpiresAt","ResendAt","NextAttemptAt","UpdatedAt")
            VALUES ({job},{proof},1,'Cancelled',0,{now.AddMinutes(5)},{now.AddMinutes(1)},{now},{now});
            INSERT INTO "BookingVerificationQuotaEvents" ("Id","KeyId","Kind","PhoneHash","IpHash","OccurredAt","RetainUntil")
            VALUES ({Guid.NewGuid()},repeat('A',64),'Send',repeat('B',64),repeat('C',64),{now},{now.AddDays(2)});
            INSERT INTO "BookingSmsPeriods" ("Key","Attempts","EndsAt") VALUES ('legacy',1,{now.AddDays(1)});
            INSERT INTO "BookingSmsBudgetPolicies" ("Id","InstanceId","KeyId","UnitPriceTry","DailyCalls","MonthlyCalls","TotalCalls","DailyTry","MonthlyTry","TotalTry","StartsAt","EndsAt")
            VALUES ({policy},'legacy-test',repeat('A',64),0.1,1,1,1,1,1,1,{now},{now.AddDays(1)});
            INSERT INTO "BookingSmsAttempts" ("Purpose","JobId","Number","PolicyId","ReservedTry","ReservedAt","Outcome","RetainUntil")
            VALUES ('Otp',{job},1,{policy},0.1,{now},'Reserved',{now.AddDays(31)});
            INSERT INTO "AppointmentReminderJobs" ("Id","AppointmentId","AppointmentVersion","BudgetApprovalId","StartsAt","DueAt","Deadline","Status","Attempts","NextAttemptAt")
            SELECT {Guid.NewGuid()},"Id","Version",{policy},{now.AddHours(3)},{now},{now.AddMinutes(15)},'Cancelled',0,{now} FROM "Appointments" WHERE "Id"={appointment};
            """, Token);
    }
}
