using System.Net;
using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace SubscriptionOperator.Control;

public sealed class OperatorControlDb(DbContextOptions<OperatorControlDb> options) : DbContext(options)
{
    internal const string Schema = "control";
    internal const string History = "__EFMigrationsHistory";
    internal const string RuntimeRole = "operator_control_user";
    internal const string PlatformMarker = "app.platform_instance";
    internal const string CodePattern = TenantSlug.Pattern;
    internal const string DomainPattern = @"^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+([a-z]([a-z0-9-]{0,61}[a-z0-9])?)$";
    internal const string InstallationCodeIndex = "UX_Installations_Code";
    internal const string InstallationDomainIndex = "UX_Installations_Domain";
    internal const string SubscriptionTargetIndex = "UX_Installations_SubscriptionTargetId";
    internal const string ReservedCodes = "'admin','api','localhost','operator','randevu','www'";
    internal const string ReservedHosts = "'firmarandevu.com','firma.test'";

    internal DbSet<ControlServer> Servers => Set<ControlServer>();
    internal DbSet<Installation> Installations => Set<Installation>();
    internal DbSet<OperationAudit> OperationAuditLogs => Set<OperationAudit>();

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable(History, Schema));

    internal async Task<bool> VerifyTargetAsync(string? instance, CancellationToken token, IPAddress? productionAddress = null)
    {
        var address = productionAddress?.ToString();
        if (string.IsNullOrEmpty(instance) || address is not null && instance != ProductionRuntime.PlatformMarker) return false;

        await Database.OpenConnectionAsync(token);
        var safeRole = await Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1 FROM pg_roles r, pg_database d JOIN pg_roles owner ON owner.oid = d.datdba
                WHERE r.rolname = {RuntimeRole} AND current_user = r.rolname AND session_user = r.rolname
                  AND d.datname = current_database()
                  AND r.rolcanlogin AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
                  AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
                  AND NOT has_database_privilege(r.oid, current_database(), 'CREATE,TEMP')
                  AND NOT has_schema_privilege(r.oid, 'public', 'CREATE')
                  AND ({address == null} OR (
                    d.datname = 'firma_randevu_mt_platform' AND host(inet_server_addr()) = {address} AND inet_server_port() = 5432
                    AND NOT r.rolinherit AND r.oid <> d.datdba AND NOT owner.rolcanlogin
                    AND NOT EXISTS (SELECT FROM pg_database other WHERE other.datallowconn AND other.oid <> d.oid
                        AND has_database_privilege(r.oid, other.oid, 'CONNECT'))
                    AND NOT EXISTS (SELECT FROM aclexplode(COALESCE(d.datacl, acldefault('d', d.datdba))) a
                        WHERE a.grantee = 0 AND a.privilege_type IN ('CONNECT','TEMPORARY','CREATE'))
                    AND NOT EXISTS (SELECT FROM pg_namespace s WHERE has_schema_privilege(r.oid, s.oid, 'CREATE') OR s.nspowner = r.oid)
                    AND NOT EXISTS (SELECT FROM pg_class relation WHERE relation.relowner = r.oid)
                  ))
            ) AS "Value"
            """).SingleAsync(token);
        return safeRole && await DatabaseInstance.ReadAsync(this, PlatformMarker, token) == instance &&
            await DatabaseInstance.ReadAsync(this, "app.operator_identity", token) is null &&
            await DatabaseInstance.ReadAsync(this, "app.subscription_instance", token) is null &&
            (address is null || await VerifySchemaAsync(instance, token));
    }

    internal async Task<bool> IsReadyAsync(string? instance, CancellationToken token, IPAddress? productionAddress = null)
    {
        if (!await VerifyTargetAsync(instance, token, productionAddress) ||
            productionAddress is null && !await VerifySchemaAsync(instance, token)) return false;

        await Servers.AsNoTracking().Take(1).ToArrayAsync(token);
        await Installations.AsNoTracking().Take(1).ToArrayAsync(token);
        return true;
    }

    private async Task<bool> VerifySchemaAsync(string? instance, CancellationToken token)
    {
        var applied = await Database.SqlQueryRaw<string>("""
            SELECT "MigrationId" AS "Value" FROM control."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C"
            """).ToArrayAsync(token);
        var expected = Database.GetMigrations().ToArray();
        var legacyLocal = instance == "firma-randevu-mt-platform" &&
            expected.LastOrDefault() == Operator.Control.Migrations.TenantProductReadiness.Id &&
            expected[..^1].SequenceEqual(applied, StringComparer.Ordinal);
        if (!legacyLocal && !expected.SequenceEqual(applied, StringComparer.Ordinal)) return false;

        // Denetim tablosu ekleme yetkisini bir kayıt yazmadan doğrula.
        return await Database.SqlQuery<bool>($"""
            SELECT has_table_privilege('control."Installations"', 'INSERT')
                AND COALESCE(has_table_privilege(to_regclass('control."OperationAuditLogs"'), 'INSERT'), false)
                AND COALESCE(has_table_privilege('operator_control_router', to_regclass('control."RoutingTargets"'), 'SELECT'), false)
                AND ({legacyLocal} OR COALESCE(
                    has_table_privilege('operator_control_router', to_regclass('control."ProductRoutingTargets"'), 'SELECT')
                    AND NOT has_table_privilege('operator_control_router', to_regclass('control."ProductRoutingTargets"'), 'INSERT,UPDATE,DELETE'), false))
                AS "Value"
            """).SingleAsync(token);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema(Schema);
        var server = model.Entity<ControlServer>();
        server.ToTable("Servers", table =>
        {
            table.HasCheckConstraint("CK_Servers_Code", $"\"Code\" COLLATE \"C\" ~ '{CodePattern}'");
            table.HasCheckConstraint("CK_Servers_Name", """btrim("DisplayName") <> ''""");
            table.HasCheckConstraint("CK_Servers_ManagementReference", $"\"ManagementReference\" COLLATE \"C\" ~ '{CodePattern}'");
            table.HasCheckConstraint("CK_Servers_CoolifyServerUuid", """ "CoolifyServerUuid" COLLATE "C" ~ '^[A-Za-z0-9][A-Za-z0-9-]{0,79}$' """);
            table.HasCheckConstraint("CK_Servers_CoolifyPair", """ ("CoolifyServerUuid" IS NULL) = ("ManagementReference" IS NULL) """);
            table.HasCheckConstraint("CK_Servers_PostgresReference", $"\"PostgresEndpointReference\" COLLATE \"C\" ~ '{CodePattern}'");
        });
        server.HasKey(row => row.Id);
        server.Property(row => row.Id).ValueGeneratedNever();
        server.Property(row => row.Code).HasMaxLength(63);
        server.Property(row => row.DisplayName).HasMaxLength(160);
        server.Property(row => row.ManagementReference).HasMaxLength(63);
        server.Property(row => row.PostgresEndpointReference).HasMaxLength(63);
        server.Property(row => row.CoolifyServerUuid).HasMaxLength(80);
        server.Property(row => row.Version).IsConcurrencyToken();
        server.HasIndex(row => row.Code).IsUnique();
        server.HasIndex(row => new { row.ManagementReference, row.CoolifyServerUuid }).IsUnique();

        var installation = model.Entity<Installation>();
        installation.ToTable("Installations", table =>
        {
            table.HasCheckConstraint("CK_Installations_Code", $"\"Code\" COLLATE \"C\" ~ '{CodePattern}'");
            table.HasCheckConstraint("CK_Installations_Name", """btrim("DisplayName") <> ''""");
            table.HasCheckConstraint("CK_Installations_Domain", $"\"Domain\" COLLATE \"C\" ~ '{DomainPattern}'");
            table.HasCheckConstraint("CK_Installations_Status", """ "Status" IN ('Draft','Provisioning','ReadyForActivation','Active','Maintenance','Suspended','Archived','Failed') """);
            table.HasCheckConstraint("CK_Installations_ReservedRoute", $"""
                "Code" NOT IN ({ReservedCodes}) AND ("Domain" IS NULL OR
                    ("Domain" NOT IN ({ReservedHosts}) AND split_part("Domain", '.', 1) NOT IN ({ReservedCodes})))
                """);
            table.HasCheckConstraint("CK_Installations_RoutingValues", $$"""
                "RoutingRevision" >= 0 AND
                ("DatabaseName" IS NULL OR ("DatabaseName" COLLATE "C" ~ '^[a-z][a-z0-9_]{0,62}$'
                    AND "DatabaseName" NOT IN ('postgres','template0','template1'))) AND
                ("RuntimeSecretReference" IS NULL OR "RuntimeSecretReference" COLLATE "C" ~ '{{CodePattern}}') AND
                ("ObservedSchemaVersion" IS NULL OR "ObservedSchemaVersion" COLLATE "C" ~ '^[0-9]{14}_[A-Za-z0-9_]+$')
                """);
            table.HasCheckConstraint("CK_Installations_ActiveRoute", """
                "Status" <> 'Active' OR ("DatabaseName" IS NOT NULL AND "RuntimeSecretReference" IS NOT NULL
                    AND "ObservedSchemaVersion" IS NOT NULL AND "RoutingRevision" > 0
                    AND ("RoutingMode" = 'CentralPath' OR ("Domain" IS NOT NULL AND "DomainVerified")))
                """);
            table.HasCheckConstraint("CK_Installations_RoutingMode", $"""
                "RoutingMode" = 'Domain' OR ("RoutingMode" = 'CentralPath' AND "Code" NOT IN ({TenantSlug.ReservedSql}))
                """);
            table.HasCheckConstraint("CK_Installations_SubscriptionTargetId", """ "SubscriptionTargetId" COLLATE "C" ~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' """);
        });
        installation.HasKey(row => row.Id);
        installation.Property(row => row.Id).ValueGeneratedNever();
        installation.Property(row => row.Code).HasMaxLength(63);
        installation.Property(row => row.DisplayName).HasMaxLength(160);
        installation.Property(row => row.Domain).HasMaxLength(253);
        installation.Property(row => row.Status).HasMaxLength(16);
        installation.Property(row => row.DatabaseName).HasMaxLength(63);
        installation.Property(row => row.RuntimeSecretReference).HasMaxLength(63);
        installation.Property(row => row.ObservedSchemaVersion).HasMaxLength(150);
        installation.Property(row => row.RoutingRevision).HasDefaultValue(0L);
        installation.Property(row => row.RoutingMode).HasMaxLength(16).HasDefaultValue("Domain");
        installation.Property(row => row.SubscriptionTargetId).HasMaxLength(80);
        installation.Property(row => row.Version).IsConcurrencyToken();
        installation.HasIndex(row => row.Code).IsUnique().HasDatabaseName(InstallationCodeIndex);
        installation.HasIndex(row => row.Domain).IsUnique().HasDatabaseName(InstallationDomainIndex);
        installation.HasIndex(row => row.SubscriptionTargetId).IsUnique().HasDatabaseName(SubscriptionTargetIndex);
        installation.HasIndex(row => new { row.ServerId, row.DatabaseName }).IsUnique();
        installation.HasOne<ControlServer>().WithMany().HasForeignKey(row => row.ServerId).OnDelete(DeleteBehavior.Restrict);

        var audit = model.Entity<OperationAudit>();
        audit.ToTable("OperationAuditLogs");
        audit.HasKey(row => row.Id);
        audit.Property(row => row.Id).ValueGeneratedNever();
        audit.Property(row => row.Operation).HasMaxLength(48);
        audit.Property(row => row.Outcome).HasMaxLength(24);
        audit.Property(row => row.CorrelationId).HasMaxLength(128);
        audit.HasOne<Installation>().WithMany().HasForeignKey(row => row.InstallationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ControlServer
{
    public Guid Id { get; init; }
    public required string Code { get; init; }
    public required string DisplayName { get; init; }
    public string? CoolifyServerUuid { get; init; }
    public string? ManagementReference { get; init; }
    public string? PostgresEndpointReference { get; init; }
    public bool EnabledForProvisioning { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public Guid Version { get; init; }
}

internal sealed class Installation
{
    public Guid Id { get; init; }
    public required string Code { get; init; }
    public required string DisplayName { get; init; }
    public Guid ServerId { get; init; }
    public string? Domain { get; init; }
    public string Status { get; init; } = "Draft";
    public string? SubscriptionTargetId { get; init; }
    public bool DomainVerified { get; init; }
    public string? DatabaseName { get; init; }
    public string? RuntimeSecretReference { get; init; }
    public string? ObservedSchemaVersion { get; init; }
    public long RoutingRevision { get; init; }
    public string RoutingMode { get; init; } = "Domain";
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public Guid Version { get; init; }
}

internal sealed class OperationAudit
{
    public Guid Id { get; init; }
    public Guid OperatorId { get; init; }
    public Guid InstallationId { get; init; }
    public required string Operation { get; init; }
    public required string Outcome { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public required string CorrelationId { get; init; }
}
