using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Testcontainers.PostgreSql;
using Xunit;
using static Server.Tests.Support.AuthenticationTestSupport;
using static Server.Tests.Support.IdentityTestEnvironment;

namespace Server.Tests;

internal static class BookingTestFixture
{
    internal const string BeforeSmsCleanup = "20261110100257_PublicBookingCreationProof";
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 10, 17, 6, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
    internal sealed class Fixture(PostgreSqlContainer? database = null) : IAsyncDisposable
    {
        public PostgreSqlContainer Database { get; } = database ?? RecoveryDatabase();
        internal Func<PostgreSqlContainer, Task>? VerifyDatabaseBeforeMigration { get; init; }
        public Clock Clock { get; } = new();

        public WebApplicationFactory<Program> App { get; internal set; } = new();
        public Guid ServiceId { get; } = Guid.NewGuid();
        public Guid StaffId { get; } = Guid.NewGuid();
        public Guid ServiceVersion { get; } = Guid.NewGuid();
        public Guid PolicyVersion { get; private set; }
        public bool AccessEnabled { get; set; }
        internal PublicBookingQuotaKeys? QuotaKeys { get; init; }
        public string? AppConnectionString { get; set; }
        public string DatabaseName { get; set; } = "p02_recovery";
        private string ConnectionString => new Npgsql.NpgsqlConnectionStringBuilder(Database.GetConnectionString()) { Database = DatabaseName }.ConnectionString;
        public AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
        public async Task StartAsync(string? migration = null)
        {
            await Database.StartAsync(Token);
            if (VerifyDatabaseBeforeMigration is not null) await VerifyDatabaseBeforeMigration(Database);
            await using var db = Db();
            await db.GetService<IMigrator>().MigrateAsync(migration, Token);
            db.StaffMembers.Add(new() { Id = StaffId, Name = "Sentetik çalışan", Version = Guid.NewGuid() });
            db.ServiceDefinitions.Add(new() { Id = ServiceId, Name = "Sentetik hizmet", DurationMinutes = 30, Price = 100, Currency = "TRY", Version = ServiceVersion });
            db.StaffServiceAssignments.Add(new() { StaffMemberId = StaffId, ServiceDefinitionId = ServiceId });
            var schedule = await db.BusinessHoursSchedules.SingleAsync(Token); schedule.IsConfigured = true;
            var businessDays = await db.BusinessOpeningDays.ToArrayAsync(Token);
            for (var day = 0; day < 7; day++)
            {
                var entry = businessDays.SingleOrDefault(x => x.Day == day);
                if (entry is null) { entry = new() { ScheduleId = 1, Day = day }; db.BusinessOpeningDays.Add(entry); }
                entry.IsClosed = false; entry.OpensAtMinute = 540; entry.ClosesAtMinute = 1200;
            }
            for (var day = 0; day < 7; day++) db.StaffWorkingDays.Add(new() { StaffMemberId = StaffId, Day = day, OpensAtMinute = 540, ClosesAtMinute = 1200 });
            PolicyVersion = (await db.BookingPolicies.SingleAsync(Token)).Version;
            await db.SaveChangesAsync(Token);
            await RestartAsync();
        }
        public async Task RestartAsync()
        {
            await App.DisposeAsync();
            App = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDatabase"] = AppConnectionString ?? ConnectionString,
                    ["Auth:InstanceId"] = "p05-synthetic",
                    ["PublicBooking:AccessEnabled"] = AccessEnabled.ToString()
                }));
                builder.ConfigureServices(services =>
                {
                    if (QuotaKeys is not null) services.AddSingleton(QuotaKeys);
                    services.AddSingleton<TimeProvider>(Clock);
                    foreach (var descriptor in services.Where(x => x.ServiceType == typeof(IHostedService) &&
                        (x.ImplementationType == typeof(AppointmentPendingWorker) ||
                         x.ImplementationType == typeof(AppointmentReminderWorker))).ToArray()) services.Remove(descriptor);
                });
            });
        }
        public PublicAppointmentEndpoints.Request Request(string phone = "05000000001") =>
            new(Guid.NewGuid(), Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), ServiceId, ServiceVersion, PolicyVersion, StaffId, "2026-10-18T12:00:00+03:00", "Sentetik müşteri", phone);
        public HttpClient Client()
        {
            var client = App.CreateClient(); client.DefaultRequestHeaders.Add("Origin", "http://localhost"); return client;
        }
        public async ValueTask DisposeAsync() { await App.DisposeAsync(); await Database.DisposeAsync(); }
    }

    internal static async Task AssertNoLegacySchemaAsync(AppDbContext db)
    {
        var count = await db.Database.SqlQueryRaw<int>("""
            SELECT count(*)::integer AS "Value" FROM pg_tables WHERE schemaname='public'
            AND tablename IN ('BookingVerifications','BookingSmsJobs','BookingVerificationQuotaEvents',
                'BookingSmsPeriods','BookingSmsBudgetPolicies','BookingSmsAttempts','AppointmentReminderJobs')
            """).SingleAsync(Token);
        Assert.Equal(0, count);
    }

    internal static async Task<Dictionary<string, string>> Fingerprints(AppDbContext db)
    {
        await using var connection = new Npgsql.NpgsqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync(Token);
        var tables = new List<string>();
        await using (var command = new Npgsql.NpgsqlCommand("SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename", connection))
        await using (var reader = await command.ExecuteReaderAsync(Token))
            while (await reader.ReadAsync(Token)) tables.Add(reader.GetString(0));
        var result = new Dictionary<string, string>();
        foreach (var table in tables)
        {
            var quoted = "\"" + table.Replace("\"", "\"\"") + "\"";
            await using var command = new Npgsql.NpgsqlCommand($"SELECT md5(coalesce(jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)::text)::text,'')) FROM {quoted} t", connection);
            result[table] = Assert.IsType<string>(await command.ExecuteScalarAsync(Token));
        }
        return result;
    }

}
