using Microsoft.EntityFrameworkCore;

namespace SubscriptionOperator.Control;

public sealed class OperatorControlDb(DbContextOptions<OperatorControlDb> options) : DbContext(options)
{
    internal const string Schema = "control";
    internal const string History = "__EFMigrationsHistory";
    internal const string CodePattern = "^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$";
    internal const string DomainPattern = @"^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+([a-z]([a-z0-9-]{0,61}[a-z0-9])?)$";
    internal const string InstallationCodeIndex = "UX_Installations_Code";
    internal const string InstallationDomainIndex = "UX_Installations_Domain";
    internal const string SubscriptionTargetIndex = "UX_Installations_SubscriptionTargetId";

    internal DbSet<ControlServer> Servers => Set<ControlServer>();
    internal DbSet<Installation> Installations => Set<Installation>();
    internal DbSet<OperationAudit> OperationAuditLogs => Set<OperationAudit>();

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable(History, Schema));

    internal async Task<bool> IsReadyAsync(string? instance, CancellationToken token)
    {
        if (string.IsNullOrEmpty(instance)) return false;

        await Database.OpenConnectionAsync(token);
        if (await DatabaseInstance.ReadAsync(this, "app.operator_identity", token) != instance) return false;

        var applied = await Database.SqlQueryRaw<string>("""
            SELECT "MigrationId" AS "Value" FROM control."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C"
            """).ToArrayAsync(token);
        if (!Database.GetMigrations().SequenceEqual(applied, StringComparer.Ordinal)) return false;

        await Servers.AsNoTracking().Take(1).ToArrayAsync(token);
        await Installations.AsNoTracking().Take(1).ToArrayAsync(token);

        // Denetim tablosu ekleme yetkisini bir kayıt yazmadan doğrula.
        return await Database.SqlQueryRaw<bool>("""
            SELECT has_table_privilege('control."Installations"', 'INSERT')
                AND COALESCE(has_table_privilege(to_regclass('control."OperationAuditLogs"'), 'INSERT'), false) AS "Value"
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
        });
        server.HasKey(row => row.Id);
        server.Property(row => row.Id).ValueGeneratedNever();
        server.Property(row => row.Code).HasMaxLength(63);
        server.Property(row => row.DisplayName).HasMaxLength(160);
        server.Property(row => row.ManagementReference).HasMaxLength(63);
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
            table.HasCheckConstraint("CK_Installations_Status", """ "Status" = 'Draft' """);
            table.HasCheckConstraint("CK_Installations_SubscriptionTargetId", """ "SubscriptionTargetId" COLLATE "C" ~ '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$' """);
        });
        installation.HasKey(row => row.Id);
        installation.Property(row => row.Id).ValueGeneratedNever();
        installation.Property(row => row.Code).HasMaxLength(63);
        installation.Property(row => row.DisplayName).HasMaxLength(160);
        installation.Property(row => row.Domain).HasMaxLength(253);
        installation.Property(row => row.Status).HasMaxLength(16);
        installation.Property(row => row.SubscriptionTargetId).HasMaxLength(80);
        installation.Property(row => row.Version).IsConcurrencyToken();
        installation.HasIndex(row => row.Code).IsUnique().HasDatabaseName(InstallationCodeIndex);
        installation.HasIndex(row => row.Domain).IsUnique().HasDatabaseName(InstallationDomainIndex);
        installation.HasIndex(row => row.SubscriptionTargetId).IsUnique().HasDatabaseName(SubscriptionTargetIndex);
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
    public required string CoolifyServerUuid { get; init; }
    public required string ManagementReference { get; init; }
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
