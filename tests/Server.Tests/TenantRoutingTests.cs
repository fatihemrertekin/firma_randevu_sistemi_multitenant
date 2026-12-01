using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Server.Features.Identity;
using Server.Features.Scheduling;
using Server.Features.WhatsApp;
using Server.Infrastructure;
using Server.Tests.Support;
using Xunit;

namespace Server.Tests;

[Collection(AuthenticationTestCollection.Name)]
public sealed class TenantRoutingTests
{
    private const string Panel = TenantRoutePath.PanelHost;
    private const string Booking = TenantRoutePath.BookingHost;
    private const string APath = "/isletme/ahmet-kuafor/api/probe";
    private const string BPath = "/isletme/mehmet-berber/api/probe";
    private const string Platform = TenantRoutingSettings.PlatformDatabase;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private LegacyFixture? fixture;
    private LegacyFixture Fixture => fixture ??= LoadFixture();
    private TenantRoutingSettings settings => Fixture.Settings;
    private bool verified;

    private TenantCredential A => settings.Credentials["mt04a-tenant-a"];
    private TenantCredential B => settings.Credentials["mt04a-tenant-b"];
    private int businessCalls;

    [Fact(Explicit = true)]
    public async Task BothSurfacesUseSameTenantWithIsolatedConcurrentReadsWritesAndScopes()
    {
        await using var app = await StartAsync();
        using var client = app.GetTestClient();
        var routes = new[]
        {
            (Panel, "/isletme/ahmet-kuafor", A.TenantId, "Panel", "MT04A Ahmet"),
            (Panel, APath, A.TenantId, "Panel", "MT04A Ahmet"),
            (Panel, "/isletme/mehmet-berber", B.TenantId, "Panel", "MT04A Mehmet"),
            (Panel, BPath, B.TenantId, "Panel", "MT04A Mehmet"),
            (Booking, "/ahmet-kuafor", A.TenantId, "Booking", "MT04A Ahmet"),
            (Booking, "/mehmet-berber", B.TenantId, "Booking", "MT04A Mehmet"),
            (Booking, "/mehmet-berber/api/public-booking/probe", B.TenantId, "Booking", "MT04A Mehmet")
        };
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 20).Select(async index =>
        {
            var (host, path, id, surface, name) = routes[index % routes.Length];
            var proof = await ReadAsync(client, host, path);
            Assert.Equal(id, proof.TenantId);
            Assert.Equal(name, proof.Name);
            Assert.Equal(surface, proof.Surface);
            return proof.ContextId;
        }));
        Assert.Equal(concurrent.Length, concurrent.Distinct().Count());

        var first = await ReadAsync(client, Panel, APath + "?reopen=ef");
        Assert.Equal(A.TenantId, first.TenantId);
        var changed = "MT04A isolated write";
        try
        {
            await WriteAsync(client, changed);
            Assert.Equal(changed, (await ReadAsync(client, Panel, APath)).Name);
            Assert.Equal("MT04A Mehmet", (await ReadAsync(client, Panel, BPath)).Name);
        }
        finally { await WriteAsync(client, first.Name); }
        Assert.Equal(first.Name, (await ReadAsync(client, Panel, APath)).Name);
    }

    [Fact(Explicit = true)]
    public async Task UntrustedSurfacePathAndClientTenantInputsDoNotEnterWrongBusinessScope()
    {
        await using var app = await StartAsync();
        using var client = app.GetTestClient();
        foreach (var (host, path) in new[]
        {
            ("ahmet.firma.test", APath), ("operator.firma.test", APath), ("firma.test", APath),
            ("other.firma.test", APath), ("panel.firma.test.", APath), (Panel, "/isletme/unknown/api/probe"),
            (Panel, "/isletme/health/api/probe"), (Panel, "/api/probe"), (Panel, "/isletme/ahmet-kuafor/api/public-booking/probe"),
            (Booking, "/ahmet-kuafor/api/probe"), (Booking, "/api/probe"), (Booking, "/"),
            (Panel, "/isletme//ahmet-kuafor/api/probe"), (Panel, "/ISLETME/ahmet-kuafor/api/probe"),
            (Panel, "/isletme/Ahmet-kuafor/api/probe"),
            (Panel, "/isletme/ahmet%2Fkuafor/api/probe"), (Panel, "/isletme/ahmet%252Fkuafor/api/probe")
        })
        {
            await RejectAsync(client, host, path, HttpStatusCode.NotFound);
        }
        foreach (var raw in new[] { "/isletme/other/../ahmet-kuafor/api/probe", "/isletme/%61hmet-kuafor/api/probe" })
        {
            var ambiguous = await app.GetTestServer().SendAsync(http =>
            {
                http.Request.Host = new HostString(Panel);
                http.Request.Method = "GET";
                http.Request.Path = APath;
                http.Features.Get<IHttpRequestFeature>()!.RawTarget = raw;
            }, Token);
            Assert.Equal(404, ambiguous.Response.StatusCode);
        }
        using var forged = Request("other.firma.test", APath);
        forged.Headers.Add("X-Forwarded-Host", Panel);
        forged.Headers.Add("X-Forwarded-Prefix", "/isletme/ahmet-kuafor");
        using var denied = await client.SendAsync(forged, Token);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(0, Volatile.Read(ref businessCalls));

        using var valid = Request(Panel, APath + $"?tenantId={B.TenantId}");
        valid.Headers.Add("X-Tenant-Id", B.TenantId.ToString());
        valid.Headers.Add("Cookie", $"tenantId={B.TenantId}");
        valid.Headers.Add("X-Forwarded-Host", Booking);
        valid.Headers.Add("X-Forwarded-Prefix", "/isletme/mehmet-berber");
        using var ok = await client.SendAsync(valid, Token);
        Assert.Equal(A.TenantId, (await ok.Content.ReadFromJsonAsync<Proof>(Token))!.TenantId);
    }

    [Fact(Explicit = true)]
    public async Task WrongTargetsAndLegacyStatesStopBeforeAnyBusinessQuery()
    {
        await using var app = await StartAsync();
        using var client = app.GetTestClient();
        var initial = await ReadAsync(client, Panel, APath);
        var before = Volatile.Read(ref businessCalls);
        try
        {
            foreach (var state in new[] { "Draft", "Maintenance", "Suspended", "Archived" })
            {
                await SetRouteAsync($$""" "Status"='{{state}}' """);
                await RejectAsync(client, Panel, APath, HttpStatusCode.NotFound);
            }
            await SetRouteAsync(""" "Status"='Active', "RoutingMode"='Domain', "Domain"='legacy-ahmet.firma.test', "DomainVerified"=true """);
            await RejectAsync(client, Panel, APath, HttpStatusCode.NotFound);
            await SetRouteAsync(""" "RoutingMode"='CentralPath', "Domain"=NULL, "DomainVerified"=false, "RuntimeSecretReference"='missing-secret' """);
            await RejectAsync(client, Panel, APath);
            await SetRouteAsync(""" "RuntimeSecretReference"='mt04a-tenant-b' """);
            await RejectAsync(client, Panel, APath);
            await SetRouteAsync(""" "RuntimeSecretReference"='mt04a-tenant-a', "ObservedSchemaVersion"='20260101000000_Wrong' """);
            await RejectAsync(client, Panel, APath);
            await SetRouteAsync($$""" "ObservedSchemaVersion"='{{TenantDatabaseVerification.TenantMigrations[^1]}}', "DatabaseName"='firma_randevu_mt_platform' """);
            await RejectAsync(client, Panel, APath, HttpStatusCode.NotFound);
            await SetRouteAsync(""" "DatabaseName"='firma_randevu_mt_operator' """);
            await RejectAsync(client, Panel, APath);
            Assert.Equal(before, Volatile.Read(ref businessCalls));
        }
        finally { await RestoreRouteAsync(); }
        var updated = await ReadAsync(client, Panel, APath);
        Assert.True(updated.Revision > initial.Revision);
        Assert.Equal(initial.Name, updated.Name);
    }

    [Fact(Explicit = true)]
    public async Task AliasEndpointCannotRouteTwoTenantIdentitiesToOneDatabase()
    {
        const string alias = "mt04a-test-alias";
        const string serverId = "74a9ea66-9745-4910-b28d-439abc41289b";
        await AdminAsync(Platform, $$"""INSERT INTO control."Servers" ("Id","Code","DisplayName","PostgresEndpointReference","EnabledForProvisioning","CreatedAt","UpdatedAt","Version") VALUES ('{{serverId}}','{{alias}}','MT04A temporary endpoint alias','{{alias}}',false,now(),now(),gen_random_uuid());""");
        try
        {
            await SetRouteAsync($$""" "ServerId"='{{serverId}}', "DatabaseName"='{{B.Database}}' """);
            await using (var misconfigured = await StartAsync())
            using (var mismatch = misconfigured.GetTestClient())
                await RejectAsync(mismatch, Panel, APath); // Endpoint is absent from the trusted allowlist.

            var aliases = new Dictionary<string, TenantEndpoint>(settings.Endpoints) { [alias] = settings.Endpoints["mt-local"] };
            await using (var wrongDatabase = await StartAsync(Copy(endpoints: aliases)))
            using (var wrongClient = wrongDatabase.GetTestClient())
                await RejectAsync(wrongClient, Panel, APath); // Healthy credential is bound to A and its database.
            var credentials = new Dictionary<string, TenantCredential>(settings.Credentials)
            {
                ["mt04a-tenant-a"] = Credential(A.TenantId, B.Database, B.Role, B.Password, alias)
            };
            await using var app = await StartAsync(Copy(endpoints: aliases, credentials: credentials));
            using var client = app.GetTestClient();
            await RejectAsync(client, Panel, APath); // The actual database marker still belongs to B.
            Assert.Equal(0, Volatile.Read(ref businessCalls));
            Assert.Equal(B.TenantId, (await ReadAsync(client, Panel, BPath)).TenantId);
        }
        finally
        {
            await RestoreRouteAsync();
            await AdminAsync(Platform, $$"""DELETE FROM control."Servers" WHERE "Id"='{{serverId}}' AND "Code"='{{alias}}';""");
        }
    }

    [Fact(Explicit = true)]
    public async Task PersistentMarkerPrivilegesMigrationAndReopenAreCheckedBeforeQueries()
    {
        await using var app = await StartAsync();
        using var client = app.GetTestClient();
        await AdminAsync(A.Database, $"ALTER DATABASE {A.Database} SET app.tenant_id = 'wrong-mt04a-marker';");
        try
        {
            await RejectAsync(client, Panel, APath);
            await using var connection = Connection(A);
            await connection.OpenAsync(Token);
            await using var session = new NpgsqlCommand($"SET app.tenant_id = '{A.TenantId:D}'", connection);
            await session.ExecuteNonQueryAsync(Token);
            await Assert.ThrowsAsync<TenantTargetException>(() => TenantDatabaseVerification.VerifyAsync(
                connection, settings.Endpoints["mt-local"], A.Database, A.Role, A.TenantId, Token));
        }
        finally { await AdminAsync(A.Database, $"ALTER DATABASE {A.Database} SET app.tenant_id = '{A.TenantId:D}';"); }

        await AdminAsync(A.Database, $"ALTER ROLE {A.Role} CREATEDB;");
        try { await RejectAsync(client, Panel, APath); }
        finally { await AdminAsync(A.Database, $"ALTER ROLE {A.Role} NOCREATEDB;"); }
        await AdminAsync("postgres", $"GRANT CONNECT ON DATABASE {B.Database} TO {A.Role};");
        try { await RejectAsync(client, Panel, APath); }
        finally { await AdminAsync("postgres", $"REVOKE CONNECT ON DATABASE {B.Database} FROM {A.Role};"); }

        const string extra = "20260101000000_MT04ATestIncompatible";
        await AdminAsync(A.Database, $$"""INSERT INTO public."__EFMigrationsHistory" VALUES ('{{extra}}', 'mt04a-test');""");
        try { await RejectAsync(client, Panel, APath); }
        finally { await AdminAsync(A.Database, $$"""DELETE FROM public."__EFMigrationsHistory" WHERE "MigrationId"='{{extra}}' AND "ProductVersion"='mt04a-test';"""); }
        var newest = TenantDatabaseVerification.TenantMigrations[^1];
        await AdminAsync(A.Database, $$"""UPDATE public."__EFMigrationsHistory" SET "MigrationId"='{{extra}}' WHERE "MigrationId"='{{newest}}';""");
        try { await RejectAsync(client, Panel, APath); }
        finally { await AdminAsync(A.Database, $$"""UPDATE public."__EFMigrationsHistory" SET "MigrationId"='{{newest}}' WHERE "MigrationId"='{{extra}}';"""); }
        await AdminAsync(Platform, $$"""INSERT INTO control."__EFMigrationsHistory" VALUES ('{{extra}}', 'mt04a-test');""");
        try
        {
            await RejectAsync(client, Panel, APath);
            await RejectAsync(client, Panel, "/health/ready");
        }
        finally { await AdminAsync(Platform, $$"""DELETE FROM control."__EFMigrationsHistory" WHERE "MigrationId"='{{extra}}' AND "ProductVersion"='mt04a-test';"""); }
        Assert.Equal(0, Volatile.Read(ref businessCalls));
        await RejectAsync(client, Panel, APath + "?reopen=raw");
        Assert.Equal(0, Volatile.Read(ref businessCalls));
        Assert.Equal(A.TenantId, (await ReadAsync(client, Panel, APath + "?reopen=ef")).TenantId);
    }

    [Fact(Explicit = true)]
    public async Task OutagesAndMissingContextCannotFallBackToSingleTenantAndServicesStayClosed()
    {
        var down = new TenantEndpoint { LoopbackPort = 1, ServerAddress = settings.Platform.ServerAddress };
        await using (var offline = await StartAsync(Copy(platform: down)))
        using (var client = offline.GetTestClient())
        {
            await RejectAsync(client, Panel, APath);
            await RejectAsync(client, Panel, "/health/ready");
            using var live = await client.SendAsync(Request(Panel, "/health/live"), Token);
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        }
        await AdminAsync("postgres", $"ALTER DATABASE {A.Database} ALLOW_CONNECTIONS false;");
        try
        {
            await using var app = await StartAsync();
            using var client = app.GetTestClient();
            await RejectAsync(client, Panel, APath);
            Assert.Equal(0, Volatile.Read(ref businessCalls));
            Assert.Equal(B.TenantId, (await ReadAsync(client, Panel, BPath)).TenantId);
            await using var scope = app.Services.CreateAsyncScope();
            Assert.Throws<TenantTargetException>(() => scope.ServiceProvider.GetRequiredService<AppDbContext>());
            Assert.Null(app.Services.GetService<WhatsAppReminders>());
            Assert.Null(app.Services.GetService<IOwnerEmailVerificationDelivery>());
            Assert.DoesNotContain(app.Services.GetServices<IHostedService>(), service =>
                service is AppointmentPendingWorker or AppointmentReminderWorker or OwnerResetDeliveryWorker);
            foreach (var path in new[] { "/api/auth/me", "/api/appointments", "/isletme/ahmet-kuafor/api/auth/me",
                "/isletme/ahmet-kuafor/api/subscription", "/isletme/ahmet-kuafor/api/appointments" })
                await RejectAsync(client, Panel, path, HttpStatusCode.NotFound);
        }
        finally { await AdminAsync("postgres", $"ALTER DATABASE {A.Database} ALLOW_CONNECTIONS true;"); }
        var wrong = new Dictionary<string, TenantCredential>(settings.Credentials)
        {
            ["mt04a-tenant-a"] = Credential(A.TenantId, A.Database, B.Role, B.Password, "mt-local")
        };
        await using var wrongRole = await StartAsync(Copy(credentials: wrong));
        using var wrongRoleClient = wrongRole.GetTestClient();
        await RejectAsync(wrongRoleClient, Panel, APath);
    }

    [Fact(Explicit = true)]
    public async Task RequestAdmissionRechecksAfterSharedLockAndRejectsAStaleRouteOnReopen()
    {
        await VerifyFixtureAsync();
        var endpoint = settings.Endpoints["mt-local"];
        var route = new TenantRoute(TenantSurface.Panel, "ahmet-kuafor", A.TenantId, 1);
        await using var contender = Connection(A);
        await contender.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(70808,1)", contender);
        var current = true;
        var checks = 0;
        async Task VerifyAsync(CancellationToken token)
        {
            checks++;
            Assert.False((bool)(await command.ExecuteScalarAsync(token))!);
            if (!current) throw new TenantTargetException();
        }

        await using var request = new TenantRequest();
        await request.BindAsync(route, endpoint, A, Token, VerifyAsync);
        Assert.Equal(1, checks);
        await using var db = request.CreateDbContext();
        await db.Database.GetDbConnection().CloseAsync();
        current = false;
        await Assert.ThrowsAsync<TenantTargetException>(() => db.Database.OpenConnectionAsync(Token));
        Assert.Equal(2, checks);
        Assert.Equal(System.Data.ConnectionState.Closed, db.Database.GetDbConnection().State);
        Assert.True((bool)(await command.ExecuteScalarAsync(Token))!);
    }

    [Fact(Explicit = true)]
    public async Task PostgresRolesCannotCrossDatabaseBoundariesCreateObjectsOrChangeLedger()
    {
        await VerifyFixtureAsync();
        var endpoint = settings.Endpoints["mt-local"];
        foreach (var (database, role, password) in new[]
        {
            (B.Database, A.Role, A.Password), (A.Database, B.Role, B.Password),
            (Platform, A.Role, A.Password), (Platform, B.Role, B.Password),
            (A.Database, TenantRoutingSettings.RouterRole, settings.PlatformPassword),
            (B.Database, TenantRoutingSettings.RouterRole, settings.PlatformPassword)
        })
        {
            await using var denied = endpoint.Openable(database, role, password);
            var error = await Assert.ThrowsAsync<PostgresException>(() => denied.OpenAsync(Token));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
        await using var runtime = Connection(A);
        await runtime.OpenAsync(Token);
        foreach (var sql in new[] { "CREATE TABLE public.mt04a_denied (id int)", "CREATE TEMP TABLE mt04a_denied (id int)",
            $"ALTER DATABASE {A.Database} SET app.tenant_id='rejected'", """DELETE FROM public."SubscriptionPayments" """,
            """DELETE FROM public."SubscriptionPeriods" """ })
        {
            await using var command = new NpgsqlCommand(sql, runtime);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Token));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        }
    }

    [Theory]
    [InlineData("Unknown", "Development", null, false)]
    [InlineData(null, "Development", null, false)]
    [InlineData("Synthetic", "Production", null, false)]
    [InlineData("Synthetic", "Development", "nonempty-legacy", false)]
    [InlineData("Synthetic", "Development", null, true)]
    public void InvalidModeConfigurationIsRejected(string? mode, string environment, string? legacy, bool cli)
    {
        var builder = Builder(environment, mode);
        builder.Configuration["ConnectionStrings:AppDatabase"] = legacy;
        Assert.Throws<InvalidOperationException>(() => TenantRoutingHost.SelectSynthetic(builder, cli ? ["bootstrap-owner"] : []));
    }

    private static WebApplicationBuilder Builder(string environment, string? mode)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "*", ["TenantRouting:Mode"] = mode
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        return builder;
    }

    private async Task<WebApplication> StartAsync(TenantRoutingSettings? overrideSettings = null)
    {
        await VerifyFixtureAsync();
        var builder = Builder(Environments.Development, "Synthetic");
        Assert.True(TenantRoutingHost.SelectSynthetic(builder, []));
        TenantRoutingHost.Add(builder, overrideSettings ?? settings);
        var app = builder.Build();
        TenantRoutingHost.Map(app);
        var panel = app.MapTenantSurface(TenantSurface.Panel);
        panel.MapGet("", ProbeAsync);
        panel.MapGet("/api/probe", ProbeAsync);
        panel.MapPost("/api/probe", async (TenantRequest scope, AppDbContext db, WriteInput body, CancellationToken token) =>
        {
            Assert.StartsWith("MT04A ", body.Name, StringComparison.Ordinal);
            Assert.Equal(A.TenantId, scope.Route.TenantId);
            var row = await db.BusinessProfiles.SingleAsync(entry => entry.Id == 1, token);
            row.Name = body.Name;
            await db.SaveChangesAsync(token);
            return Results.NoContent();
        });
        var booking = app.MapTenantSurface(TenantSurface.Booking);
        booking.MapGet("", ProbeAsync);
        booking.MapGet("/api/public-booking/probe", ProbeAsync);
        await app.StartAsync(Token);
        return app;
    }

    private async Task<IResult> ProbeAsync(HttpContext http, TenantRequest scope, AppDbContext db)
    {
        var token = http.RequestAborted;
        Assert.Same(db, http.RequestServices.GetRequiredService<AppDbContext>());
        Assert.Same(scope.Route, http.RequestServices.GetRequiredService<TenantRequest>().Route);
        var reopen = (string?)http.Request.Query["reopen"];
        if (reopen is "raw" or "ef")
        {
            await db.Database.GetDbConnection().CloseAsync();
            if (reopen == "raw")
            {
                await db.Database.GetDbConnection().OpenAsync(token);
                await Assert.ThrowsAsync<TenantTargetException>(() => db.BusinessProfiles.AsNoTracking().SingleAsync(token));
                throw new TenantTargetException();
            }
            await db.Database.OpenConnectionAsync(token);
        }
        var profile = await db.BusinessProfiles.AsNoTracking().SingleAsync(p => p.Id == 1, token);
        Interlocked.Increment(ref businessCalls);
        return Results.Ok(new Proof(scope.Route.TenantId, scope.Route.Surface.ToString(), scope.Route.Revision, profile.Name, db.ContextId.InstanceId));
    }

    private static HttpRequestMessage Request(string host, string path, HttpMethod? method = null)
    {
        var message = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        message.Headers.Host = host;
        return message;
    }

    private static async Task<Proof> ReadAsync(HttpClient client, string host, string path)
    {
        using var request = Request(host, path);
        using var response = await client.SendAsync(request, Token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Proof>(Token))!;
    }

    private async Task WriteAsync(HttpClient client, string name)
    {
        using var request = Request(Panel, APath, HttpMethod.Post);
        request.Content = JsonContent.Create(new { name, tenantId = B.TenantId });
        request.Headers.Add("X-Tenant-Id", B.TenantId.ToString());
        using var response = await client.SendAsync(request, Token);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task RejectAsync(HttpClient client, string host, string path, HttpStatusCode expected = HttpStatusCode.ServiceUnavailable)
    {
        using var request = Request(host, path);
        using var response = await client.SendAsync(request, Token);
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(Token));
    }

    private TenantRoutingSettings Copy(TenantEndpoint? platform = null, Dictionary<string, TenantEndpoint>? endpoints = null,
        Dictionary<string, TenantCredential>? credentials = null) => new()
    {
        Platform = platform ?? settings.Platform, PlatformPassword = settings.PlatformPassword,
        Endpoints = endpoints ?? settings.Endpoints, Credentials = credentials ?? settings.Credentials
    };

    private static TenantCredential Credential(Guid tenantId, string db, string role, string password, string endpoint) =>
        new() { TenantId = tenantId, Database = db, Role = role, Password = password, EndpointReference = endpoint };

    private NpgsqlConnection Connection(TenantCredential access) =>
        settings.Endpoints[access.EndpointReference].Openable(access.Database, access.Role, access.Password);

    private Task SetRouteAsync(string changes) => AdminAsync(Platform, $$"""
        UPDATE control."Installations" SET {{changes}}, "Version"=gen_random_uuid()
        WHERE "Id"='{{A.TenantId:D}}' AND "Code"='ahmet-kuafor';
        """);

    private Task RestoreRouteAsync() => SetRouteAsync($$"""
        "Status"='Active', "RoutingMode"='CentralPath', "Domain"=NULL, "DomainVerified"=false,
        "ServerId"='3d010824-71b6-4d35-9258-eb166eca4e2a', "DatabaseName"='{{A.Database}}',
        "RuntimeSecretReference"='mt04a-tenant-a', "ObservedSchemaVersion"='{{TenantDatabaseVerification.TenantMigrations[^1]}}'
        """);

    [Theory]
    [InlineData("permanent-container")]
    [InlineData("permanent-database")]
    [InlineData("permanent-port")]
    [InlineData("foreign-owner")]
    public void PermanentOrMismatchedFixtureIsRejectedBeforeSql(string mismatch)
    {
        var run = Guid.NewGuid().ToString("N");
        var container = new string('a', 64);
        var image = "sha256:" + new string('b', 64);
        var port = mismatch == "permanent-port" ? 56432 : 50031;
        var docker = new MtTemporaryPostgres(run, container, image, port);
        var name = mismatch == "permanent-container" ? "firma-randevu-mt-local-db-1" : $"fr-mt05a-db-{run}";
        var owner = mismatch == "foreign-owner" ? Guid.NewGuid().ToString("N") : run;
        var inspected = $"/{name}|{image}|{owner}|fr-mt05a-{run}|true|false|rw,nosuid,nodev,size=384m|0";
        if (mismatch == "permanent-database")
        {
            docker.VerifyDockerTarget(inspected, $"127.0.0.1:{port}");
            Assert.Throws<InvalidOperationException>(() => RequireTarget(run, "a", "firma_randevu_mt_tenant_a", $"mt04_runtime_r{run[..28]}_a"));
        }
        else Assert.Throws<InvalidOperationException>(() => docker.VerifyDockerTarget(inspected, $"127.0.0.1:{port}"));
    }

    private static void RequireTarget(string run, string key, string database, string role)
    {
        var suffix = $"r{run[..28]}_{key}";
        if (database != $"firma_randevu_mt_tenant_{suffix}" || role != $"mt04_runtime_{suffix}")
            throw new InvalidOperationException("Legacy routing tests require per-run tenant databases and roles.");
    }

    private static LegacyFixture LoadFixture()
    {
        var id = Environment.GetEnvironmentVariable("FIRMA_MT05C_ROUTING_RUN");
        if (!Guid.TryParseExact(id, "N", out var run) || run == Guid.Empty || id != run.ToString("N"))
            throw new InvalidOperationException("Run the disposable Routing acceptance scenario.");
        var path = Path.Combine(OperatorTestEnvironment.RepoRoot(), ".local", $"mt05a-{id}");
        ProvisionedTenantCredential.CheckPrivateDirectory(path);
        var manifest = Path.Combine(path, "legacy-routing.json");
        if (File.GetAttributes(manifest).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(manifest).Length > 8192)
            throw new InvalidOperationException("Invalid routing fixture manifest.");
        var input = JsonSerializer.Deserialize<LegacyFixture>(File.ReadAllText(manifest))
            ?? throw new InvalidOperationException("Missing routing fixture manifest.");
        if (input.Run != id || input.Settings.Endpoints.Count != 1 || input.Settings.Credentials.Count != 2 ||
            !input.Settings.Endpoints.TryGetValue("mt-local", out var endpoint) ||
            endpoint.LoopbackPort != input.Settings.Platform.LoopbackPort || endpoint.ServerAddress != input.Settings.Platform.ServerAddress)
            throw new InvalidOperationException("Invalid routing fixture settings.");
        foreach (var key in new[] { "a", "b" })
        {
            var access = input.Settings.Credentials[$"mt04a-tenant-{key}"];
            RequireTarget(id, key, access.Database, access.Role);
            if (access.EndpointReference != "mt-local" || access.TenantId == Guid.Empty)
                throw new InvalidOperationException("Invalid routing fixture tenant.");
        }
        if (input.Settings.Credentials.Values.Select(x => x.TenantId).Distinct().Count() != 2)
            throw new InvalidOperationException("Routing fixture tenant identities must differ.");
        return input;
    }

    private async Task VerifyFixtureAsync()
    {
        if (verified) return;
        await Fixture.Postgres.VerifyAsync(settings.Platform, Token);
        await VerifyRunMarkerAsync();
        await using var platform = settings.Platform.Openable(Platform, TenantRoutingSettings.RouterRole, settings.PlatformPassword);
        await platform.OpenAsync(Token);
        await TenantDatabaseVerification.VerifyAsync(platform, settings.Platform, Platform, TenantRoutingSettings.RouterRole, null, Token);
        foreach (var access in new[] { A, B })
        {
            await using var connection = Connection(access);
            await connection.OpenAsync(Token);
            await TenantDatabaseVerification.VerifyAsync(connection, settings.Platform, access.Database, access.Role, access.TenantId, Token);
        }
        verified = true;
    }

    private async Task VerifyRunMarkerAsync()
    {
        if (await Fixture.Postgres.ExecuteSqlAsync("postgres", "SELECT current_setting('app.mt05c_fixture', true);", Token) != Fixture.Run)
            throw new InvalidOperationException("Routing fixture cluster marker does not match its run.");
    }

    private async Task AdminAsync(string database, string sql)
    {
        await VerifyFixtureAsync();
        if (database != A.Database && (database is not (Platform or "postgres")))
            throw new InvalidOperationException("Unexpected MT04A test database.");
        await VerifyRunMarkerAsync();
        await Fixture.Postgres.ExecuteSqlAsync(database, sql, Token);
    }

    private sealed record LegacyFixture(string Run, string Container, string ImageId, TenantRoutingSettings Settings)
    {
        internal MtTemporaryPostgres Postgres => new(Run, Container, ImageId, Settings.Platform.LoopbackPort);
    }

    private sealed record Proof(Guid TenantId, string Surface, long Revision, string Name, Guid ContextId);
    private sealed record WriteInput(string Name);
}
