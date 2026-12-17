using Microsoft.EntityFrameworkCore;

namespace Server.Infrastructure;

internal sealed class PublicBookingOtpChallenge
{
    public Guid Id { get; init; }
    public Guid RequestKey { get; init; }
    public required string PhoneHash { get; init; }
    public required string SessionHash { get; init; }
    public string? CodeHash { get; set; }
    public DateTimeOffset IssuedAt { get; init; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public int FailedAttempts { get; set; }

    internal static void Configure(ModelBuilder builder)
    {
        var challenge = builder.Entity<PublicBookingOtpChallenge>();
        challenge.ToTable("PublicBookingOtpChallenges");
        challenge.Property(x => x.Id).ValueGeneratedNever();
        challenge.Property(x => x.PhoneHash).HasMaxLength(64);
        challenge.Property(x => x.SessionHash).HasMaxLength(64);
        challenge.Property(x => x.CodeHash).HasMaxLength(64);
        challenge.HasIndex(x => x.IssuedAt);
        challenge.HasIndex(x => new { x.RequestKey, x.IssuedAt });
        challenge.ToTable(table => table.HasCheckConstraint("CK_PublicBookingOtpChallenges_State", """
            "FailedAttempts" BETWEEN 0 AND 5
            AND ("VerifiedAt" IS NULL OR "CodeHash" IS NULL AND "VerifiedAt" >= "IssuedAt")
            AND ("ConsumedAt" IS NULL OR "VerifiedAt" IS NOT NULL AND "ConsumedAt" >= "VerifiedAt")
            """));
    }
}

internal sealed class PublicBookingOtpRestoreGate
{
    public int Id { get; init; }
    public DateTimeOffset? SuspendedUntil { get; set; }

    internal static void Configure(ModelBuilder builder)
    {
        var gate = builder.Entity<PublicBookingOtpRestoreGate>();
        gate.Property(x => x.Id).ValueGeneratedNever();
        gate.ToTable("PublicBookingOtpRestoreGate", table =>
            table.HasCheckConstraint("CK_PublicBookingOtpRestoreGate_Singleton", """ "Id" = 1 """));
        gate.HasData(new PublicBookingOtpRestoreGate { Id = 1 });
    }
}
