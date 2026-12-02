using Microsoft.EntityFrameworkCore;
using Server.Infrastructure;

namespace Server.Features.Identity;

internal sealed class TenantSession
{
    public Guid TenantId { get; set; }
    public Guid FamilyId { get; set; }
    public bool IsChallenge { get; set; }
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public string ProofHash { get; set; } = "";
    public long Version { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    internal static void Configure(ModelBuilder builder)
    {
        var entity = builder.Entity<TenantSession>();
        entity.ToTable("TenantSessions", table =>
        {
            table.HasCheckConstraint("CK_TenantSessions_Proof", "\"ProofHash\" ~ '^[0-9A-F]{64}$' AND \"Version\" > 0");
            table.HasCheckConstraint("CK_TenantSessions_Lifetime",
                "isfinite(\"IssuedAt\") AND isfinite(\"ExpiresAt\") AND \"IssuedAt\" < \"ExpiresAt\" AND (\"RevokedAt\" IS NULL OR isfinite(\"RevokedAt\"))");
        });
        entity.HasKey(x => new { x.TenantId, x.FamilyId, x.IsChallenge });
        entity.HasIndex(x => x.SessionId).IsUnique();
        entity.HasIndex(x => x.ExpiresAt);
        entity.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        entity.Property(x => x.ProofHash).HasMaxLength(64);
        entity.Property(x => x.Version).IsConcurrencyToken();
    }
}
