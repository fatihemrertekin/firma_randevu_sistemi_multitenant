using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Server.Features.Identity;

namespace Server.Infrastructure;

internal static class LocalTenantProvisioning
{
    internal static string? Revision => typeof(AppDbContext).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        ?.InformationalVersion.Split('+', 2).Last();

    internal static async Task<int> RunAsync(string command)
    {
        try
        {
            var production = command == "mt09b-owner";
            var staging = command is "stg01-package" or "stg01-upgrade-package" or "stg01-owner" or "mt12c-package";
            var environment = production ? Environments.Production : staging ? Environments.Staging : Environments.Development;
            if ((production || staging ? !OperatingSystem.IsLinux() ||
                    Environment.GetEnvironmentVariable(production ? "FIRMA_MT09B_OPERATIONS" : "FIRMA_STG01_OPERATIONS") != "1"
                    : !OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("FIRMA_MT07_LOCAL") != "1") ||
                Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != environment ||
                Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != environment)
                throw new TenantTargetException();
            TenantRoutingSettings.RejectInheritedPostgresSettings();
            if (command is "mt07-package" or "mt08b-package" or "stg01-package" or "stg01-upgrade-package" or "mt12c-package")
            {
                using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                    .UseNpgsql("Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline").Options);
                var migrator = db.GetService<IMigrator>();
                var history = TenantDatabaseVerification.TenantMigrations;
                if (command == "mt12c-package")
                {
                    using var read = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var source = await Console.In.ReadLineAsync(read.Token);
                    var index = Array.IndexOf(history, source);
                    if (index < 0) throw new TenantTargetException();
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        Revision,
                        Migrations = history,
                        PlatformMigrations = TenantDatabaseVerification.PlatformMigrations.Append(TenantDatabaseVerification.ProductPlatformMigration),
                        Ef = db.Model.GetProductVersion(),
                        Steps = history.Skip(index + 1).Select((item, offset) => new
                        {
                            Id = item,
                            Sql = migrator.GenerateScript(history[index + offset], item, MigrationsSqlGenerationOptions.NoTransactions)
                                .ReplaceLineEndings("\n")
                        })
                    }));
                    return 0;
                }
                if (command is "mt08b-package" or "stg01-upgrade-package")
                {
                    Console.WriteLine(JsonSerializer.Serialize(new
                    {
                        Revision,
                        Migrations = history,
                        PlatformMigrations = TenantDatabaseVerification.PlatformMigrations.Append(TenantDatabaseVerification.ProductPlatformMigration),
                        Ef = db.Model.GetProductVersion(),
                        Sql = migrator.GenerateScript(history[^2], history[^1], MigrationsSqlGenerationOptions.NoTransactions)
                            .ReplaceLineEndings("\n"),
                        SourceSql = migrator.GenerateScript(toMigration: history[^2]).ReplaceLineEndings("\n")
                    }));
                    return 0;
                }
                var sql = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    Revision,
                    Sql = sql,
                    Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql))),
                    Migrations = history,
                    PlatformMigrations = TenantDatabaseVerification.PlatformMigrations,
                    ProductPlatformMigration = TenantDatabaseVerification.ProductPlatformMigration
                }));
                return 0;
            }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var input = (await Console.In.ReadLineAsync(deadline.Token)) is { Length: <= 8192 } payload
                ? JsonSerializer.Deserialize<Preparation>(payload) : null;
            if (input is null || input.Id == Guid.Empty || input.OperationId == Guid.Empty || !TenantSlug.IsValid(input.Slug) ||
                input.Email.Length > 254 || !new EmailAddressAttribute().IsValid(input.Email)
                || !production && !input.Email.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
                || production && input.Password is not null
                || input.Password is { Length: > 1024 })
                throw new TenantTargetException();

            await PrepareAsync(input, deadline.Token, staging, production);
            return 0;
        }
        catch (Exception ex)
        {
            // No input, credentials, EF parameters or provider messages in diagnostics.
            Console.Error.WriteLine($"MT07 doğrulaması durdu ({ex.GetType().Name}).");
            return 1;
        }
    }

    private static async Task PrepareAsync(Preparation input, CancellationToken token, bool staging, bool production)
    {
        var root = staging || production ? Directory.GetCurrentDirectory() : TenantRoutingHost.ProjectRoot(Directory.GetCurrentDirectory());
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = production ? Environments.Production : staging ? Environments.Staging : Environments.Development,
            ContentRootPath = root
        });
        if (staging && (builder.Configuration["TenantRouting:Mode"] != TenantStaging.Mode ||
            !string.IsNullOrEmpty(builder.Configuration.GetConnectionString("AppDatabase"))))
            throw new TenantTargetException();
        if (production && builder.Configuration["TenantRouting:Mode"] != ProductionRuntime.Mode) throw new TenantTargetException();
        var stage = production ? TenantDeployment.LoadProduction(builder, []) : staging ? TenantStaging.Load(builder) : null;
        var settings = stage?.Routing ?? TenantRoutingHost.LoadLocal(root);
        var reference = settings.ProvisionedEndpointReference;
        if (!settings.Endpoints.TryGetValue(reference, out var endpoint) ||
            settings.ProvisionedCredentialsDirectory is not { } directory)
            throw new TenantTargetException();
        var access = ProvisionedTenantCredential.Read(production ? directory : Path.Combine(Path.GetDirectoryName(directory)!, "pending"), input.Id, reference);
        var keysRoot = stage?.KeysRoot ?? Path.Combine(root, ".local", "mt", "mt04b", "keys");
        ProvisionedTenantCredential.CheckPrivateDirectory(Path.Combine(keysRoot, "tenants", input.Id.ToString("N")));
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["TenantRouting:Mode"] = "SyntheticIdentity" });
        builder.Logging.ClearProviders();
        TenantRoutingHost.Add(builder, settings, stage);
        // Bootstrap needs the existing Identity stores only. The CLI never starts HTTP or workers.
        builder.AddTenantIdentityStores();
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var tenant = scope.ServiceProvider.GetRequiredService<TenantRequest>();
        if (stage is not null)
        {
            await using var platform = settings.Platform.Openable(TenantRoutingSettings.PlatformDatabase,
                TenantRoutingSettings.RouterRole, settings.PlatformPassword);
            await platform.OpenAsync(token);
            await TenantDatabaseVerification.VerifyAsync(platform, settings.Platform, TenantRoutingSettings.PlatformDatabase,
                TenantRoutingSettings.RouterRole, null, token, productPlatform: true);
        }
        await tenant.BindAsync(new TenantRoute(TenantSurface.Panel, input.Slug, input.Id, 1), endpoint, access, token,
            provisioningOperation: input.OperationId);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var proof = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM pg_db_role_setting s
            WHERE s.setdatabase = (SELECT oid FROM pg_database WHERE datname = current_database())
              AND s.setrole = 0 AND {$"app.mt07_operation_id={input.OperationId:D}"} = ANY(s.setconfig))
              AND ({input.Action is "recover" or "revoke-recovery"}
                OR EXISTS (SELECT 1 FROM "BusinessProfiles" WHERE "Id" = 1 AND "Name" = {input.Name})) AS "Value"
            """).SingleAsync(token);
        if (!proof) throw new TenantTargetException();
        if (!production && !await BootstrapOwner.CreateAsync(scope.ServiceProvider, input.Email, input.Password, input.Id, token))
            throw new TenantTargetException();

        const string purpose = "FirmaRandevu.MT07.LocalContinuity.v1";
        var first = TenantIdentityKeys.CreateTenantRing(keysRoot, input.Id, stage?.Certificate).CreateProtector(purpose);
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var protectedValue = first.Protect(nonce);
        var reopened = TenantIdentityKeys.CreateTenantRing(keysRoot, input.Id, stage?.Certificate).CreateProtector(purpose);
        if (reopened.Unprotect(protectedValue) != nonce) throw new TenantTargetException();
        if (production)
        {
            if (input.Action == "prepare")
            {
                var panel = DataProtectionProvider.Create(TenantIdentityKeys.PrivateDirectory(keysRoot, "panel"), ring =>
                    TenantIdentityKeys.ConfigureRing(ring, "FirmaRandevu.MT04B.Panel.Csrf", stage!.Certificate));
                var protector = panel.CreateProtector(purpose);
                if (protector.Unprotect(protector.Protect(nonce)) != nonce) throw new TenantTargetException();
            }
            var services = scope.ServiceProvider;
            if (!await ProductionOwnerHandoff.ApplyAsync(services, input.Id, input.OperationId, input.Email, input.Action,
                    input.Digest, input.ApprovalId, input.OperatorId, input.Revision, token)) throw new TenantTargetException();
        }
    }

    private sealed record Preparation(Guid Id, Guid OperationId, string Slug, string Name, string Email, string? Password,
        string? Action, string? Digest, Guid ApprovalId, Guid OperatorId, long Revision);
}
