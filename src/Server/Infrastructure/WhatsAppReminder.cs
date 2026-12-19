using Microsoft.EntityFrameworkCore;

namespace Server.Infrastructure;

public sealed class WhatsAppSettings
{
    public int Id { get; set; } = 1;
    public Guid Version { get; set; } = Guid.NewGuid();
    public Guid Generation { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; }
    public string Schedule { get; set; } = "Both";
    public string Status { get; set; } = "Disconnected";
    public string? WabaId { get; set; }
    public string? PhoneId { get; set; }
    public string? MaskedPhone { get; set; }
    public string? BusinessPhone { get; set; }
    public string? ProtectedToken { get; set; }
    public bool Coexistence { get; set; }
    public bool TemplateApproved { get; set; }
    public string? StateHash { get; set; }
    public Guid? StateOwnerId { get; set; }
    public DateTimeOffset? StateExpiresAt { get; set; }
    public DateTimeOffset? CostAcceptedAt { get; set; }
    public string? AcceptedRateVersion { get; set; }
    public int DailyLimit { get; set; } = 100;
    public int MonthlyLimit { get; set; } = 2000;
    public decimal MonthlyCostLimit { get; set; }
}

public sealed class WhatsAppConsentChallenge
{
    public Guid AppointmentId { get; set; }
    public string TokenHash { get; set; } = "";
    public string ProtectedToken { get; set; } = "";
    public string PhoneHash { get; set; } = "";
    public Guid Generation { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class WhatsAppConsent
{
    public DateTimeOffset? VerifiedAt { get; set; }
    public string? ProviderMessageHash { get; set; }
    public Guid? Generation { get; set; }
    public Guid AppointmentId { get; set; }
    public string PhoneHash { get; set; } = "";
    public string TextVersion { get; set; } = "whatsapp-appointment-v1";
    public DateTimeOffset AcceptedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string Source { get; set; } = "PublicAccess";
}

public sealed class WhatsAppJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppointmentId { get; set; }
    public Guid AppointmentVersion { get; set; }
    public Guid Generation { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public int LeadMinutes { get; set; }
    public string Kind { get; set; } = "Reminder";
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string Status { get; set; } = "Pending";
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? ProviderId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public int Attempts { get; set; }
    public decimal ReservedCost { get; set; }
    public string? Currency { get; set; }
    public string? RateReference { get; set; }
    public string? AccessHash { get; set; }
    public string? ProtectedAccess { get; set; }
}

public sealed class WhatsAppAttempt
{
    public Guid Id { get; set; }
    public Guid JobId { get; set; }
    public int Number { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public decimal ReservedCost { get; set; }
    public string Currency { get; set; } = "";
    public string Outcome { get; set; } = "Started";
    public string? ProviderId { get; set; }
}

public sealed class WhatsAppDeliveryEvent
{
    public string Id { get; set; } = "";
    public Guid JobId { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
}

internal static class WhatsAppModel
{
    internal static void Configure(ModelBuilder builder)
    {
        var settings = builder.Entity<WhatsAppSettings>();
        settings.ToTable("WhatsAppSettings", t =>
        {
            t.HasCheckConstraint("CK_WhatsAppSettings_Singleton", "\"Id\" = 1");
            t.HasCheckConstraint("CK_WhatsAppSettings_Values", "\"Schedule\" IN ('Day','TwoHours','Both') AND \"DailyLimit\" BETWEEN 1 AND 10000 AND \"MonthlyLimit\" BETWEEN 1 AND 100000 AND \"MonthlyCostLimit\" >= 0");
            t.HasCheckConstraint("CK_WhatsAppSettings_Enabled", "NOT \"Enabled\" OR (\"ProtectedToken\" IS NOT NULL AND \"CostAcceptedAt\" IS NOT NULL AND \"TemplateApproved\" AND \"Status\" = 'Connected')");
        });
        settings.Property(x => x.Id).ValueGeneratedNever();
        settings.Property(x => x.Version).IsConcurrencyToken();
        settings.Property(x => x.MonthlyCostLimit).HasPrecision(12, 4);
        settings.Property(x => x.Status).HasMaxLength(32);
        settings.Property(x => x.Schedule).HasMaxLength(16);
        settings.Property(x => x.ProtectedToken).HasMaxLength(8192);
        settings.Property(x => x.WabaId).HasMaxLength(32);
        settings.Property(x => x.PhoneId).HasMaxLength(32);
        settings.Property(x => x.MaskedPhone).HasMaxLength(32);
        settings.Property(x => x.StateHash).HasMaxLength(64);
        settings.Property(x => x.AcceptedRateVersion).HasMaxLength(64);
        settings.Property(x => x.BusinessPhone).HasMaxLength(16);
        var challenge = builder.Entity<WhatsAppConsentChallenge>();
        challenge.HasKey(x => x.AppointmentId);
        challenge.HasOne<Appointment>().WithOne().HasForeignKey<WhatsAppConsentChallenge>(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        challenge.Property(x => x.TokenHash).HasMaxLength(64);
        challenge.Property(x => x.PhoneHash).HasMaxLength(64);
        challenge.Property(x => x.ProtectedToken).HasMaxLength(2048);
        challenge.HasIndex(x => x.TokenHash).IsUnique();
        var consent = builder.Entity<WhatsAppConsent>();
        consent.Property(x => x.ProviderMessageHash).HasMaxLength(64);
        consent.HasIndex(x => x.ProviderMessageHash).IsUnique();

        consent.HasKey(x => x.AppointmentId);
        consent.HasOne<Appointment>().WithOne().HasForeignKey<WhatsAppConsent>(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        consent.Property(x => x.PhoneHash).HasMaxLength(64);
        consent.Property(x => x.TextVersion).HasMaxLength(40);
        consent.Property(x => x.Source).HasMaxLength(32);
        consent.ToTable("WhatsAppConsents", t => t.HasCheckConstraint("CK_WhatsAppConsents_Proof", "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND ((\"Source\" = 'PublicAccess' AND \"TextVersion\" = 'whatsapp-appointment-v1' AND \"RevokedAt\" IS NOT NULL) OR (\"Source\" = 'OptOut' AND \"TextVersion\" = 'whatsapp-appointment-v2' AND \"RevokedAt\" IS NOT NULL AND \"VerifiedAt\" IS NULL AND \"ProviderMessageHash\" IS NULL AND \"Generation\" IS NULL) OR (\"Source\" = 'WhatsAppWebhook' AND \"TextVersion\" IN ('whatsapp-appointment-v2','whatsapp-appointment-v3') AND \"VerifiedAt\" IS NOT NULL AND \"ProviderMessageHash\" IS NOT NULL AND \"Generation\" IS NOT NULL)) AND isfinite(\"AcceptedAt\") AND (\"RevokedAt\" IS NULL OR \"RevokedAt\" >= \"AcceptedAt\")"));
        var job = builder.Entity<WhatsAppJob>();
        job.ToTable("WhatsAppJobs", t =>
        {
            t.HasCheckConstraint("CK_WhatsAppJobs_Time", "isfinite(\"StartsAt\") AND isfinite(\"DueAt\") AND isfinite(\"NextAttemptAt\") AND ((\"Kind\" = 'Reminder' AND \"LeadMinutes\" IN (120,1440) AND \"DueAt\" = \"StartsAt\" - \"LeadMinutes\" * INTERVAL '1 minute') OR (\"Kind\" IN ('Confirmation','Cancellation','Pending','Rescheduled') AND \"LeadMinutes\" = 0 AND (\"DueAt\" < \"StartsAt\" OR (\"Kind\" = 'Cancellation' AND \"DueAt\" = \"StartsAt\")) AND \"AccessHash\" IS NULL AND \"ProtectedAccess\" IS NULL))");
            t.HasCheckConstraint("CK_WhatsAppJobs_Status", "\"Status\" IN ('Pending','Processing','Accepted','Delivered','Read','Unknown','Failed','Cancelled','Expired','Budget') AND \"Attempts\" BETWEEN 0 AND 3 AND \"ReservedCost\" >= 0");
            t.HasCheckConstraint("CK_WhatsAppJobs_Lease", "(\"Status\" = 'Processing') = (\"LeaseId\" IS NOT NULL AND \"LeaseUntil\" IS NOT NULL)");
        });
        job.HasOne<Appointment>().WithMany().HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        job.HasIndex(x => new { x.AppointmentId, x.StartsAt, x.LeadMinutes }).IsUnique().HasFilter("\"Kind\" = 'Reminder'");
        job.HasIndex(x => new { x.AppointmentId, x.AppointmentVersion, x.Kind }).IsUnique().HasFilter("\"Kind\" <> 'Reminder'");
        job.HasIndex(x => new { x.Status, x.NextAttemptAt });
        job.HasIndex(x => x.ProviderId).IsUnique();
        job.Property(x => x.Status).HasMaxLength(16);
        job.Property(x => x.Kind).HasMaxLength(16).HasDefaultValue("Reminder");
        job.Property(x => x.ProviderId).HasMaxLength(256);
        job.Property(x => x.Currency).HasMaxLength(3);
        job.Property(x => x.RateReference).HasMaxLength(200);
        job.Property(x => x.AccessHash).HasMaxLength(64);
        job.Property(x => x.ProtectedAccess).HasMaxLength(4096);
        job.Property(x => x.ReservedCost).HasPrecision(12, 4);
        var attempt = builder.Entity<WhatsAppAttempt>();
        attempt.ToTable("WhatsAppAttempts");
        attempt.HasOne<WhatsAppJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        attempt.HasIndex(x => new { x.JobId, x.Number }).IsUnique();
        attempt.HasIndex(x => x.StartedAt);
        attempt.Property(x => x.ReservedCost).HasPrecision(12, 4);
        attempt.Property(x => x.Currency).HasMaxLength(3);
        attempt.Property(x => x.Outcome).HasMaxLength(24);
        attempt.Property(x => x.ProviderId).HasMaxLength(256);
        var deliveryEvent = builder.Entity<WhatsAppDeliveryEvent>();
        deliveryEvent.ToTable("WhatsAppDeliveryEvents");
        deliveryEvent.Property(x => x.Id).HasMaxLength(64);
        deliveryEvent.Property(x => x.Status).HasMaxLength(16);
        deliveryEvent.HasOne<WhatsAppJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
    }
}
