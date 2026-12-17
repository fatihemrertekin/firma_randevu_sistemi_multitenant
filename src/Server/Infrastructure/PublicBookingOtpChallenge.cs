using Microsoft.EntityFrameworkCore;

namespace Server.Infrastructure;

internal sealed class PublicBookingOtpChallenge
{
    public Guid Id { get; init; }
    public Guid RequestKey { get; init; }
    public string Purpose { get; init; } = "Booking";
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
        challenge.Property(x => x.Purpose).HasMaxLength(16).HasDefaultValue("Booking");
        challenge.HasIndex(x => x.IssuedAt);
        challenge.HasIndex(x => new { x.RequestKey, x.IssuedAt });
        challenge.HasIndex(x => new { x.PhoneHash, x.ConsumedAt }).HasFilter("\"Purpose\" = 'Booking' AND \"ConsumedAt\" IS NOT NULL");
        challenge.ToTable(table => table.HasCheckConstraint("CK_PublicBookingOtpChallenges_Purpose", "\"Purpose\" IN ('Booking', 'MyAppointments')"));
        challenge.ToTable(table => table.HasCheckConstraint("CK_PublicBookingOtpChallenges_State", """
            "FailedAttempts" BETWEEN 0 AND 5
            AND ("VerifiedAt" IS NULL OR "CodeHash" IS NULL AND "VerifiedAt" >= "IssuedAt")
            AND ("ConsumedAt" IS NULL OR "VerifiedAt" IS NOT NULL AND "ConsumedAt" >= "VerifiedAt")
            """));
    }
}

internal sealed class PublicBookingLookupSession
{
    public required string Hash { get; init; }
    public required string PhoneHash { get; init; }
    public string? PreviousPhoneHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }

    internal static void Configure(ModelBuilder builder)
    {
        var session = builder.Entity<PublicBookingLookupSession>();
        session.ToTable("PublicBookingLookupSessions", table => table.HasCheckConstraint("CK_PublicBookingLookupSessions_Bounds", """
            "Hash" ~ '^[0-9A-F]{64}$' AND "PhoneHash" ~ '^[0-9A-F]{64}$'
            AND ("PreviousPhoneHash" IS NULL OR "PreviousPhoneHash" ~ '^[0-9A-F]{64}$')
            AND isfinite("CreatedAt") AND "ExpiresAt" > "CreatedAt" AND "ExpiresAt" <= "CreatedAt" + interval '15 minutes'
            AND ("RevokedAt" IS NULL OR "RevokedAt" >= "CreatedAt")
            """));
        session.HasKey(x => x.Hash);
        session.Property(x => x.Hash).HasMaxLength(64);
        session.Property(x => x.PhoneHash).HasMaxLength(64);
        session.Property(x => x.PreviousPhoneHash).HasMaxLength(64);
        session.HasIndex(x => x.ExpiresAt);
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
