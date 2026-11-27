using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Server.Tests.Support;
using SubscriptionOperator;
using SubscriptionOperator.Control;
using Xunit;
using static Server.Tests.Support.OperatorTestEnvironment;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class OperatorControlInventoryTests
{
    private const string Installations = "/api/control/installations";
    private const string Servers = "/api/control/servers";
    private const string IdentityDatabase = "operator_identity";
    private const string InstanceId = "synthetic-operator";
    private const string RuntimeUser = "operator_control_user";
    private const string RuntimePassword = "Synthetic!Inventory123";
    private const string Migrator = "operator_control_migrator";
    private static readonly Guid ServerId = Guid.Parse("a551885d-d64a-4ffc-a442-95006c314050");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CoolifyConnectionRequiresMfaUsesTheStoredServerAndKeepsControlAndLedgerIndependent()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        await using var admin = await PrepareScriptsAsync(env);
        await InstallAsync(env);
        await BootstrapServerAsync(env);
        using var enrollment = await env.LoginAsync();
        var settings = ControlSettings(env);
        settings["Operator:Coolify:fixture:BaseUrl"] = "https://fixture.example.test";
        settings["Operator:Coolify:fixture:ApiTokenSecretReference"] = "fixture-read";
        settings["Operator:CoolifySecrets:fixture-read"] = "7|synthetic-fixture-coolify";
        using var upstream = new CoolifyFixtureHandler();
        await using var factory = env.Factory(settings: settings);
        await using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddHttpClient(CoolifyReadClient.ClientName).ConfigurePrimaryHttpMessageHandler(() => upstream)));
        using var anonymous = app.CreateClient();
        var endpoint = $"{Servers}/{ServerId}/connection";
        await ExpectGetAsync(anonymous, endpoint, HttpStatusCode.Unauthorized);
        using var passwordOnly = await Post(anonymous, "/api/auth/login", new { Email, Password });
        Assert.Equal(HttpStatusCode.Accepted, passwordOnly.StatusCode);
        await ExpectGetAsync(anonymous, endpoint, HttpStatusCode.Unauthorized);
        Assert.Equal(0, upstream.RequestCount);

        using var client = await env.LoginAsync(app);
        await ExpectGetAsync(client, $"{endpoint}?url=https%3A%2F%2Fexample.test&path=deploy", HttpStatusCode.BadRequest);
        await ExpectGetAsync(client, $"{Servers}/{Guid.NewGuid()}/connection", HttpStatusCode.NotFound);
        await ExpectGetAsync(client, $"{Servers}/arbitrary-path/connection", HttpStatusCode.NotFound);
        await ExpectReadinessAsync(client, HttpStatusCode.OK);
        Assert.Equal(0, upstream.RequestCount);

        var before = await ScalarAsync<Guid>(admin, """SELECT "Version" FROM control."Servers" """);
        var connection = await ReadAsync(client, endpoint);
        Assert.Equal(ServerId, connection.GetProperty("serverId").GetGuid());
        Assert.Equal("Verified", connection.GetProperty("status").GetString());
        Assert.Equal("4.7.6", connection.GetProperty("coolifyVersion").GetString());
        Assert.True(connection.GetProperty("checkedAt").TryGetDateTimeOffset(out _));
        Assert.Equal(4, connection.EnumerateObject().Count());
        Assert.DoesNotContain("synthetic-fixture-coolify", connection.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("sensitive-transport-value", connection.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(before, await ScalarAsync<Guid>(admin, """SELECT "Version" FROM control."Servers" """));
        Assert.False(await ScalarAsync<bool>(admin, """SELECT "EnabledForProvisioning" FROM control."Servers" """));
        Assert.Equal(0L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."OperationAuditLogs" """));

        upstream.Offline = true;
        Assert.Equal("Unavailable", (await ReadAsync(client, endpoint)).GetProperty("status").GetString());
        await ExpectReadinessAsync(client, HttpStatusCode.OK);
        await ExpectGetAsync(client, "/api/auth/me", HttpStatusCode.OK);
        await ExpectGetAsync(client, "/api/subscription", HttpStatusCode.OK);
        await ExpectGetAsync(client, "/api/targets?includeSummary=true", HttpStatusCode.OK);
        await ExpectGetAsync(client, Servers, HttpStatusCode.OK);
        await ExpectPostAsync(client, new { code = "coolify-offline", displayName = "Sentetik İşletme", serverId = ServerId }, HttpStatusCode.Created);
        await ExpectGetAsync(client, Installations, HttpStatusCode.OK);
        Assert.Equal(3, upstream.RequestCount);
    }

    private sealed class CoolifyFixtureHandler : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }
        internal bool Offline { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Assert.Equal("fixture.example.test", request.RequestUri?.Host);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer 7|synthetic-fixture-coolify", request.Headers.Authorization?.ToString());
            if (Offline) throw new HttpRequestException("isolated test upstream stopped");
            string body = request.RequestUri?.PathAndQuery switch
            {
                "/api/v1/version" => "4.7.6",
                "/api/v1/servers/fixture-server-01?resources=true" => """
                    {"uuid":"fixture-server-01","name":"Yeni Sunucu Adı","private_key":"sensitive-transport-value","resources":[]}
                    """,
                _ => throw new InvalidOperationException("Unexpected test route")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task ReadinessKeepsLegacyChecksWhenControlConnectionIsAbsent()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        using var client = env.App.CreateClient();
        await ExpectReadinessAsync(client, HttpStatusCode.OK);

        await using var wrongTarget = env.Factory(targetId: "wrong-firm");
        using var wrongClient = wrongTarget.CreateClient();
        await ExpectReadinessAsync(wrongClient, HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task ReadinessRequiresControlSchemaMigrationHistoryPermissionsAndIdentity()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        await using var admin = await PrepareScriptsAsync(env);
        await using var app = env.Factory(settings: ControlSettings(env));
        using var client = app.CreateClient();
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        Assert.False(await ScalarAsync<bool>(admin, "SELECT to_regnamespace('control') IS NOT NULL"));

        await InstallAsync(env);
        await ExpectReadinessAsync(client, HttpStatusCode.OK);
        Assert.Equal(0L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."OperationAuditLogs" """));

        await ExecuteAsync(admin, """REVOKE SELECT ON control."Servers" FROM operator_control_user""");
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        await ExecuteAsync(admin, """GRANT SELECT ON control."Servers" TO operator_control_user""");
        await ExecuteAsync(admin, """REVOKE INSERT ON control."OperationAuditLogs" FROM operator_control_user""");
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        await ExecuteAsync(admin, """GRANT INSERT ON control."OperationAuditLogs" TO operator_control_user""");
        await ExpectReadinessAsync(client, HttpStatusCode.OK);

        await ExecuteAsync(admin, """ALTER TABLE control."OperationAuditLogs" RENAME TO "UnavailableAudit" """);
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        await ExecuteAsync(admin, """ALTER TABLE control."UnavailableAudit" RENAME TO "OperationAuditLogs" """);
        await ExecuteAsync(admin, """ALTER TABLE control."__EFMigrationsHistory" RENAME TO "UnavailableHistory" """);
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        await ExecuteAsync(admin, """ALTER TABLE control."UnavailableHistory" RENAME TO "__EFMigrationsHistory" """);
        await ExpectReadinessAsync(client, HttpStatusCode.OK);

        await ExecuteAsync(admin, """ALTER DATABASE operator_identity SET app.operator_identity = 'wrong-instance'""");
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        await ExecuteAsync(admin, $"""ALTER DATABASE operator_identity SET app.operator_identity = '{InstanceId}'""");
        await ExpectReadinessAsync(client, HttpStatusCode.OK);

        await ExecuteAsync(admin, """DELETE FROM control."__EFMigrationsHistory" """);
        await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
        Assert.Equal(0L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."__EFMigrationsHistory" """));
    }

    [Fact]
    public async Task ReadinessReturnsUnavailableWhenControlConnectionPoolTimesOut()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        await using var admin = await PrepareScriptsAsync(env);
        await InstallAsync(env);
        await using var app = env.Factory(settings: ControlSettings(env));
        using var client = app.CreateClient();
        await ExpectReadinessAsync(client, HttpStatusCode.OK);

        var scopes = new List<AsyncServiceScope>();
        try
        {
            await using var settingsScope = app.Services.CreateAsyncScope();
            var control = settingsScope.ServiceProvider.GetRequiredService<OperatorControlDb>();
            var settings = new NpgsqlConnectionStringBuilder(control.Database.GetConnectionString());
            for (var slot = 0; slot < settings.MaxPoolSize; slot++)
            {
                var scope = app.Services.CreateAsyncScope();
                scopes.Add(scope);
                await scope.ServiceProvider.GetRequiredService<OperatorControlDb>().Database.OpenConnectionAsync(Token);
            }

            var started = Stopwatch.StartNew();
            await ExpectReadinessAsync(client, HttpStatusCode.ServiceUnavailable);
            Assert.InRange(started.Elapsed, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(12));
        }
        finally
        {
            foreach (var scope in scopes) await scope.DisposeAsync();
        }

        await ExpectReadinessAsync(client, HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SqlInstallAfterIdentityBootstrapIsRepeatableAndPreservesMfaAndRoleBoundaries(bool fresh)
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync(bootstrapFromEmpty: fresh);
        using var original = await env.LoginAsync();
        var before = await IdentitySnapshotAsync(env);
        await using var admin = await PrepareScriptsAsync(env);

        var wrongTarget = await ScriptAsync(env, "install", "wrong-instance");
        Assert.NotEqual(0, wrongTarget.ExitCode);
        Assert.Contains("Identity bootstrap", wrongTarget.Stderr);
        Assert.False(await ScalarAsync<bool>(admin, "SELECT to_regnamespace('control') IS NOT NULL"));
        await ExecuteAsync(admin, """CREATE DATABASE uninitialized_operator""");
        var emptyConnection = new NpgsqlConnectionStringBuilder(env.Database.GetConnectionString()) { Database = "uninitialized_operator" };
        await using (var empty = new NpgsqlConnection(emptyConnection.ConnectionString))
        {
            await empty.OpenAsync(Token);
            await ExecuteAsync(empty, """
                ALTER DATABASE uninitialized_operator SET app.operator_identity = 'synthetic-operator';
                GRANT CONNECT, CREATE ON DATABASE uninitialized_operator TO operator_control_migrator
                """);
            var wrongOrder = await ScriptAsync(env, "install", database: "uninitialized_operator");
            Assert.NotEqual(0, wrongOrder.ExitCode);
            Assert.Contains("Identity bootstrap", wrongOrder.Stderr);
            Assert.False(await ScalarAsync<bool>(empty, "SELECT to_regnamespace('control') IS NOT NULL"));
        }
        await InstallAsync(env);
        await InstallAsync(env);
        await BootstrapServerAsync(env);
        var serverVersion = await ScalarAsync<Guid>(admin, """SELECT "Version" FROM control."Servers" """);
        await BootstrapServerAsync(env);
        Assert.Equal(serverVersion, await ScalarAsync<Guid>(admin, """SELECT "Version" FROM control."Servers" """));
        Assert.Equal(1L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."__EFMigrationsHistory" """));
        Assert.NotEqual(0, (await ServerScriptAsync(env, Guid.NewGuid())).ExitCode);
        Assert.Equal(1L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."Servers" """));
        Assert.Equal(before, await IdentitySnapshotAsync(env));

        using var snapshot = await original.GetAsync("/api/auth/me", Token);
        Assert.True((await snapshot.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("operatorAccess").GetBoolean());
        using var freshLogin = await env.LoginAsync();
        using var legacy = await freshLogin.GetAsync("/api/targets", Token);
        legacy.EnsureSuccessStatusCode();

        await using var runtime = new NpgsqlConnection(ControlConnection(env));
        await runtime.OpenAsync(Token);
        foreach (var sql in new[]
        {
            "CREATE SCHEMA denied",
            """ALTER TABLE control."Installations" ADD COLUMN "Denied" integer""",
            """UPDATE control."Servers" SET "EnabledForProvisioning" = true""",
            """DELETE FROM control."OperationAuditLogs" """,
            """SELECT * FROM control."__EFMigrationsHistory" """,
            """SELECT * FROM public."AspNetUsers" """
        })
        {
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(runtime, sql));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, rejected.SqlState);
        }
        await using var identity = new NpgsqlConnection(env.IdentityConnection);
        await identity.OpenAsync(Token);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(identity, """SELECT * FROM control."Installations" """));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);

        await using var controlApp = env.Factory(settings: ControlSettings(env));
        using var scope = controlApp.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OperatorControlDb>();
        var generated = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent | MigrationsSqlGenerationOptions.NoTransactions);
        var committed = await File.ReadAllTextAsync(SqlFile("migrations"), Token);
        Assert.Equal(generated.ReplaceLineEndings("\n").Trim(), committed.ReplaceLineEndings("\n").Trim());
    }

    [Fact]
    public async Task InventoryRequiresMfaAndCsrfAndPersistsDraftsAndAuditsAtomically()
    {
        await using var env = new OperatorTestEnvironment();
        await env.StartAsync();
        await using var admin = await PrepareScriptsAsync(env);
        await InstallAsync(env);
        await BootstrapServerAsync(env);
        await using var app = env.Factory(settings: ControlSettings(env));
        using var anonymous = app.CreateClient();
        await ExpectGetAsync(anonymous, Servers, HttpStatusCode.Unauthorized);
        await ExpectGetAsync(anonymous, Installations, HttpStatusCode.Unauthorized);
        await ExpectPostAsync(anonymous, Draft("unused"), HttpStatusCode.Unauthorized);
        await RejectOwnerCookieAsync(env, anonymous);
        using (var password = await Post(anonymous, "/api/auth/login", new { Email, Password }))
            Assert.Equal(HttpStatusCode.NoContent, password.StatusCode);
        await ExpectGetAsync(anonymous, Servers, HttpStatusCode.Forbidden);
        await ExpectPostAsync(anonymous, Draft("unused"), HttpStatusCode.Forbidden);

        using var client = await env.LoginAsync(app);
        using var pending = app.CreateClient();
        using (var login = await Post(pending, "/api/auth/login", new { Email, Password }))
            Assert.Equal(HttpStatusCode.Accepted, login.StatusCode);
        await ExpectGetAsync(pending, Servers, HttpStatusCode.Unauthorized);
        using (var missing = await client.PostAsJsonAsync(Installations, Draft("unused"), Token))
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using (var invalid = await Post(client, Installations, Draft("unused"), "invalid"))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var csrf = (await ReadAsync(client, "/api/auth/csrf")).GetProperty("token").GetString();
        using (var invalidEncoding = new HttpRequestMessage(HttpMethod.Post, Installations) { Content = new StringContent("{}") })
        {
            invalidEncoding.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=invalid-test-encoding");
            invalidEncoding.Headers.Add("X-CSRF-TOKEN", csrf);
            using var rejected = await client.SendAsync(invalidEncoding, Token);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        var servers = await ReadAsync(client, Servers + "?pageSize=1");
        var entry = servers.GetProperty("items")[0];
        Assert.Equal(ServerId, entry.GetProperty("id").GetGuid());
        Assert.Equal("synthetic-server", entry.GetProperty("code").GetString());
        Assert.False(entry.GetProperty("enabledForProvisioning").GetBoolean());
        Assert.False(entry.TryGetProperty("managementReference", out _));
        await ExpectGetAsync(client, Servers + "?pageSize=51", HttpStatusCode.BadRequest);
        await ExpectGetAsync(client, Servers + "?page=invalid", HttpStatusCode.BadRequest);
        Assert.Empty((await ReadAsync(client, Installations)).GetProperty("items").EnumerateArray());
        var legacyBefore = await ReadAsync(client, "/api/targets");

        using var created = await Post(client, Installations, Draft("  SALON-A  ", " SALON-A.Example.Test. ", Instance));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = await created.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal("salon-a", draft.GetProperty("code").GetString());
        Assert.Equal("salon-a.example.test", draft.GetProperty("domain").GetString());
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal(Instance, draft.GetProperty("subscriptionTargetId").GetString());
        var audit = await ScalarAsync<string>(admin, """
            SELECT concat_ws('|', "OperatorId", "InstallationId", "Operation", "Outcome")
            FROM control."OperationAuditLogs" WHERE length("CorrelationId") > 0
            """);
        Assert.Equal($"{env.Actor}|{draft.GetProperty("id").GetGuid()}|InstallationDraftCreated|Succeeded", audit);

        await ExpectPostAsync(client, Draft("SALON-A"), HttpStatusCode.Conflict);
        await ExpectPostAsync(client, Draft("other", "SALON-A.EXAMPLE.TEST."), HttpStatusCode.Conflict);
        await ExpectPostAsync(client, Draft("other", target: Instance), HttpStatusCode.Conflict);
        await ExpectPostAsync(client, Draft("other", server: Guid.NewGuid()), HttpStatusCode.BadRequest);
        await ExpectPostAsync(client, Draft("other", target: "other-firm"), HttpStatusCode.BadRequest);
        await ExpectPostAsync(client, Draft("other", "https://salon.example.test/x"), HttpStatusCode.BadRequest);
        await ExpectPostAsync(client, Draft("other", "127.0.0.1"), HttpStatusCode.BadRequest);
        await ExpectPostAsync(client, Draft("bad/code"), HttpStatusCode.BadRequest);
        await ExpectPostAsync(client, new { code = "other", displayName = "Taslak", serverId = ServerId, status = "Active" }, HttpStatusCode.BadRequest);

        var race = await Task.WhenAll(Post(client, Installations, Draft("race")), Post(client, Installations, Draft("RACE")));
        using (race[0])
        using (race[1])
            Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }, race.Select(response => response.StatusCode).Order());
        var page = await ReadAsync(client, Installations + "?pageSize=1");
        Assert.True(page.GetProperty("hasMore").GetBoolean());
        Assert.Equal("race", page.GetProperty("items")[0].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("items")[0].GetProperty("domain").ValueKind);
        Assert.Equal(legacyBefore.GetRawText(), (await ReadAsync(client, "/api/targets")).GetRawText());

        await ExecuteAsync(admin, """
            ALTER TABLE control."OperationAuditLogs"
            ADD CONSTRAINT "SyntheticRejectAudit" CHECK ("Outcome" <> 'Succeeded') NOT VALID
            """);
        await ExpectPostAsync(client, Draft("rolled-back"), HttpStatusCode.ServiceUnavailable);
        Assert.Equal(2L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."Installations" """));
        Assert.Equal(2L, await ScalarAsync<long>(admin, """SELECT count(*) FROM control."OperationAuditLogs" """));

        var settings = ControlSettings(env);
        settings["ConnectionStrings:SubscriptionTarget"] = new NpgsqlConnectionStringBuilder(env.TargetConnection)
        { Host = "127.0.0.1", Port = 1 }.ConnectionString;
        await using (var disconnected = env.Factory(settings: settings))
        {
            using var offlineFirm = await env.LoginAsync(disconnected);
            await ExpectGetAsync(offlineFirm, Installations, HttpStatusCode.OK);
            await ExpectGetAsync(offlineFirm, "/api/subscription", HttpStatusCode.ServiceUnavailable);
        }

        await ExecuteAsync(admin, """ALTER DATABASE operator_identity SET app.operator_identity = 'wrong-target'""");
        await ExpectGetAsync(client, Installations, HttpStatusCode.ServiceUnavailable);
    }

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    private static object Draft(string code, string? domain = null, string? target = null, Guid? server = null) =>
        new { code, domain, displayName = " Sentetik Salon ", subscriptionTargetId = target, serverId = server ?? ServerId };

    private static string SqlFile(string name) => Path.Combine(RepoRoot(), "deploy", "operator-control", name + ".sql");
    private static string ControlConnection(OperatorTestEnvironment env) => new NpgsqlConnectionStringBuilder(env.IdentityConnection)
    { Username = RuntimeUser, Password = RuntimePassword }.ConnectionString;

    private static Dictionary<string, string?> ControlSettings(OperatorTestEnvironment env) =>
        new() { ["ConnectionStrings:OperatorControl"] = ControlConnection(env) };

    private static async Task<NpgsqlConnection> PrepareScriptsAsync(OperatorTestEnvironment env)
    {
        foreach (var script in new[] { "check-target", "install", "migrations", "bootstrap-server" })
            await env.Database.CopyAsync(new FileInfo(SqlFile(script)), "/tmp/", ct: Token);
        var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(env.Database.GetConnectionString()) { Database = IdentityDatabase }.ConnectionString);
        await admin.OpenAsync(Token);
        await ExecuteAsync(admin, $"""
            CREATE ROLE {Migrator} LOGIN NOINHERIT;
            CREATE ROLE {RuntimeUser} LOGIN NOINHERIT PASSWORD '{RuntimePassword}';
            GRANT CONNECT, CREATE ON DATABASE {IdentityDatabase} TO {Migrator};
            GRANT CONNECT ON DATABASE {IdentityDatabase} TO {RuntimeUser}
            """);
        return admin;
    }

    private static async Task RejectOwnerCookieAsync(OperatorTestEnvironment env, HttpClient control)
    {
        var seed = await IdentityTestEnvironment.CreateRecoveryAppAsync(env.Database.GetConnectionString());
        await using var firm = seed.App;
        using var owner = firm.CreateClient();
        await AuthenticationTestSupport.PasswordStepAsync(owner);
        using var signedIn = await AuthenticationTestSupport.PostAsync(owner, "/api/auth/mfa/login",
            new { code = AuthenticationTestSupport.GenerateAuthenticatorCode(seed.Key) }, await AuthenticationTestSupport.GetCsrfAsync(owner));
        Assert.Equal(HttpStatusCode.NoContent, signedIn.StatusCode);
        var ownerCookie = Assert.Single(signedIn.Headers.GetValues("Set-Cookie"), value => value.StartsWith("FirmaRandevu.Dev=", StringComparison.Ordinal));
        using var request = new HttpRequestMessage(HttpMethod.Get, Installations);
        request.Headers.Add("Cookie", ownerCookie.Split(';', 2)[0]);
        using var denied = await control.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    private static Task<DotNet.Testcontainers.Containers.ExecResult> ScriptAsync(OperatorTestEnvironment env, string name,
        string instance = InstanceId, string database = IdentityDatabase, params string[] variables)
    {
        var arguments = new List<string> { "psql", "-X", "-q", "-U", Migrator, "-d", database, "-v", $"database_name={database}", "-v", $"instance_id={instance}" };
        foreach (var variable in variables)
        {
            arguments.Add("-v");
            arguments.Add(variable);
        }
        arguments.AddRange(["-f", $"/tmp/{name}.sql"]);
        return env.Database.ExecAsync(arguments, Token);
    }

    private static async Task InstallAsync(OperatorTestEnvironment env)
    {
        var result = await ScriptAsync(env, "install");
        Assert.True(result.ExitCode == 0, result.Stderr);
    }

    private static Task<DotNet.Testcontainers.Containers.ExecResult> ServerScriptAsync(OperatorTestEnvironment env, Guid id) =>
        ScriptAsync(env, "bootstrap-server", InstanceId, IdentityDatabase, $"server_id={id}", "code= Synthetic-Server ",
            "display_name=Sentetik Sunucu", "coolify_server_uuid=fixture-server-01", "management_reference=fixture");

    private static async Task BootstrapServerAsync(OperatorTestEnvironment env)
    {
        var result = await ServerScriptAsync(env, ServerId);
        Assert.True(result.ExitCode == 0, result.Stderr);
    }

    private static async Task<string> IdentitySnapshotAsync(OperatorTestEnvironment env)
    {
        using var scope = env.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OperatorUser>>();
        var actor = await users.FindByEmailAsync(Email) ?? throw new InvalidOperationException();
        var db = scope.ServiceProvider.GetRequiredService<OperatorIdentityDb>();
        var counts = await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_tables WHERE schemaname='public'").SingleAsync(Token);
        Assert.Equal(7, counts);
        var hash = await db.Database.SqlQueryRaw<string>("""
            SELECT encode(sha256(convert_to(concat_ws('|', (SELECT row_to_json(u)::text FROM "AspNetUsers" u),
                (SELECT jsonb_agg(t ORDER BY t."Name")::text FROM "AspNetUserTokens" t)), 'UTF8')), 'hex') AS "Value"
            """).SingleAsync(Token);
        Assert.True(actor.TwoFactorEnabled);
        Assert.Equal(8, await users.CountRecoveryCodesAsync(actor));
        return hash;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Token);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(Token));
    }

    private static async Task ExpectGetAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, Token);
        Assert.Equal(status, response.StatusCode);
    }

    private static async Task ExpectReadinessAsync(HttpClient client, HttpStatusCode status)
    {
        using var response = await client.GetAsync("/health/ready", Token);
        Assert.Equal(status, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(Token));
    }

    private static async Task ExpectPostAsync(HttpClient client, object payload, HttpStatusCode status)
    {
        using var response = await Post(client, Installations, payload);
        Assert.Equal(status, response.StatusCode);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return Assert.IsType<T>(await command.ExecuteScalarAsync(Token));
    }
}
