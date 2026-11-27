using System.Net;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Server.Features.Scheduling;
using Server.Infrastructure;
using Xunit;
using static Server.Tests.Support.IdentityTestEnvironment;

namespace Server.Tests;

public sealed class HealthEndpointsTests
{
    [Fact]
    public async Task LiveEndpointRespondsWithoutDatabase()
    {
        await using var app = CreateAppWithoutDatabase();
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ReadyEndpointFailsWhenDatabaseIsNotConfigured()
    {
        await using var app = CreateAppWithoutDatabase();
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task ReadyEndpointChecksWarmPoolDuringDatabaseOutageAndRecovers()
    {
        var token = TestContext.Current.CancellationToken;
        await using var database = RecoveryDatabase();
        await database.StartAsync(token);
        var connectionString = new NpgsqlConnectionStringBuilder(database.GetConnectionString())
        {
            MaxPoolSize = 1,
            Timeout = 1,
            CommandTimeout = 30
        }.ConnectionString;
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(token);
            await using var command = new NpgsqlCommand("""
                CREATE TABLE health_sentinel (value integer NOT NULL);
                INSERT INTO health_sentinel VALUES (42);
                """, connection);
            await command.ExecuteNonQueryAsync(token);
            await using var marker = new NpgsqlCommand(
                $"ALTER DATABASE \"{connection.Database}\" SET app.release_instance = 'readiness-test';", connection);
            await marker.ExecuteNonQueryAsync(token);
        }
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDatabase"] = connectionString,
                    ["Release:Instance"] = "readiness-test"
                }));
            builder.ConfigureServices(services =>
            {
                // Havuzu yalnız sağlık ucu kullanır.
                foreach (var service in services.Where(item => item.ImplementationType == typeof(AppointmentPendingWorker)).ToArray()) services.Remove(service);
            });
        });
        using var client = app.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            const string previousSchema = "20261110201338_RemoveLegacySmsInfrastructure";
            await db.GetService<IMigrator>().MigrateAsync(previousSchema, token);
            using var stale = await client.GetAsync("/health/ready", token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, stale.StatusCode);
            Assert.Equal(previousSchema, (await db.Database.GetAppliedMigrationsAsync(token)).Last());
            await db.Database.MigrateAsync(token);
        }
        using (var warm = await client.GetAsync("/health/ready", token)) Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        await database.PauseAsync(token);
        try
        {
            var elapsed = Stopwatch.StartNew();
            using var unavailable = await client.GetAsync("/health/ready", token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(10));
            Assert.Equal(string.Empty, await unavailable.Content.ReadAsStringAsync(token));
            using var live = await client.GetAsync("/health/live", token);
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        }
        finally { await database.UnpauseAsync(token); }
        using (var recovered = await client.GetAsync("/health/ready", token)) Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        await using var restoredConnection = new NpgsqlConnection(connectionString);
        await restoredConnection.OpenAsync(token);
        await using var sentinel = new NpgsqlCommand("SELECT value FROM health_sentinel", restoredConnection);
        Assert.Equal(42, await sentinel.ExecuteScalarAsync(token));
        await using var lastMigration = new NpgsqlCommand(
            """SELECT max("MigrationId") FROM "__EFMigrationsHistory";""", restoredConnection);
        var previous = Assert.IsType<string>(await lastMigration.ExecuteScalarAsync(token));
        await using var expansion = new NpgsqlCommand("""
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            VALUES ('20991231235959_SyntheticExpansion', '10.0.12');
            """, restoredConnection);
        await expansion.ExecuteNonQueryAsync(token);
        await restoredConnection.CloseAsync();
        using (var unreviewed = await client.GetAsync("/health/ready", token))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unreviewed.StatusCode);
        await restoredConnection.OpenAsync(token);
        await using var compatibility = new NpgsqlCommand(
            $"ALTER DATABASE \"{restoredConnection.Database}\" SET app.release_compatibility = '{previous}:20991231235959_SyntheticExpansion';",
            restoredConnection);
        await compatibility.ExecuteNonQueryAsync(token);
        await restoredConnection.CloseAsync();
        using (var expanded = await client.GetAsync("/health/ready", token))
        {
            Assert.Equal(HttpStatusCode.OK, expanded.StatusCode);
            Assert.Contains("20991231235959_SyntheticExpansion", await expanded.Content.ReadAsStringAsync(token), StringComparison.Ordinal);
        }
        await restoredConnection.OpenAsync(token);
        await using var otherInstance = new NpgsqlCommand(
            $"ALTER DATABASE \"{restoredConnection.Database}\" SET app.release_instance = 'wrong-instance';", restoredConnection);
        await otherInstance.ExecuteNonQueryAsync(token);
        await restoredConnection.CloseAsync();
        using var wrong = await client.GetAsync("/health/ready", token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, wrong.StatusCode);
    }

    [Fact]
    public async Task RootServesBuiltWebPage()
    {
        await using var app = CreateAppWithoutDatabase();
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"tr\">", body);
    }

    private static WebApplicationFactory<Program> CreateAppWithoutDatabase() =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:AppDatabase"] = string.Empty
                    })));
}
