using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Server.Features.Identity;

namespace Server.Infrastructure;

public sealed class AppUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
}

public sealed class OwnerMfaRecoveryAudit
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public required string InstanceId { get; set; }
    public required string OperatorReference { get; set; }
    public required string RequestReference { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<PublicBookingQuotaEvent> PublicBookingQuotaEvents => Set<PublicBookingQuotaEvent>();
    public DbSet<PublicBookingBlock> PublicBookingBlocks => Set<PublicBookingBlock>();
    internal DbSet<PublicBookingOtpChallenge> PublicBookingOtpChallenges => Set<PublicBookingOtpChallenge>();
    internal DbSet<PublicBookingOtpRestoreGate> PublicBookingOtpRestoreGates => Set<PublicBookingOtpRestoreGate>();
    internal DbSet<PublicBookingLookupSession> PublicBookingLookupSessions => Set<PublicBookingLookupSession>();
    public DbSet<WhatsAppConsentChallenge> WhatsAppConsentChallenges => Set<WhatsAppConsentChallenge>();
    public DbSet<WhatsAppSettings> WhatsAppSettings => Set<WhatsAppSettings>();
    public DbSet<WhatsAppConsent> WhatsAppConsents => Set<WhatsAppConsent>();
    public DbSet<WhatsAppJob> WhatsAppJobs => Set<WhatsAppJob>();
    public DbSet<WhatsAppAttempt> WhatsAppAttempts => Set<WhatsAppAttempt>();
    public DbSet<WhatsAppDeliveryEvent> WhatsAppDeliveryEvents => Set<WhatsAppDeliveryEvent>();
    public DbSet<SubscriptionPeriod> SubscriptionPeriods => Set<SubscriptionPeriod>();
    public DbSet<SubscriptionPayment> SubscriptionPayments => Set<SubscriptionPayment>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppointmentTimeBlock> AppointmentTimeBlocks => Set<AppointmentTimeBlock>();
    public DbSet<AppointmentAudit> AppointmentAudits => Set<AppointmentAudit>();
    public DbSet<PublicAppointmentAccess> PublicAppointmentAccesses => Set<PublicAppointmentAccess>();
    public DbSet<AppointmentStatusCommand> AppointmentStatusCommands => Set<AppointmentStatusCommand>();
    public DbSet<AppointmentMoveCommand> AppointmentMoveCommands => Set<AppointmentMoveCommand>();
    public DbSet<BookingPolicy> BookingPolicies => Set<BookingPolicy>();
    public DbSet<BookingPolicyAudit> BookingPolicyAudits => Set<BookingPolicyAudit>();
    public DbSet<OwnerMfaRecoveryAudit> OwnerMfaRecoveryAudits => Set<OwnerMfaRecoveryAudit>();
    public DbSet<OwnerPasswordResetAudit> OwnerPasswordResetAudits => Set<OwnerPasswordResetAudit>();
    public DbSet<StaffInvitation> StaffInvitations => Set<StaffInvitation>();
    public DbSet<StaffAccountPermission> StaffAccountPermissions => Set<StaffAccountPermission>();
    public DbSet<StaffPermissionAudit> StaffPermissionAudits => Set<StaffPermissionAudit>();
    public DbSet<StaffInvitationAudit> StaffInvitationAudits => Set<StaffInvitationAudit>();
    public DbSet<StaffPasswordResetAudit> StaffPasswordResetAudits => Set<StaffPasswordResetAudit>();
    public DbSet<BusinessProfile> BusinessProfiles => Set<BusinessProfile>();
    public DbSet<BusinessProfileAudit> BusinessProfileAudits => Set<BusinessProfileAudit>();
    public DbSet<OwnerRecoveryEmail> OwnerRecoveryEmails => Set<OwnerRecoveryEmail>();
    public DbSet<OwnerSelfServiceReset> OwnerSelfServiceResets => Set<OwnerSelfServiceReset>();
    public DbSet<IdentityEmailQuota> IdentityEmailQuotas => Set<IdentityEmailQuota>();
    public DbSet<StaffDeactivationAudit> StaffDeactivationAudits => Set<StaffDeactivationAudit>();
    public DbSet<StaffActivationAudit> StaffActivationAudits => Set<StaffActivationAudit>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<StaffMemberAudit> StaffMemberAudits => Set<StaffMemberAudit>();
    public DbSet<ServiceDefinition> ServiceDefinitions => Set<ServiceDefinition>();
    public DbSet<ServiceDefinitionAudit> ServiceDefinitionAudits => Set<ServiceDefinitionAudit>();
    public DbSet<StaffServiceAssignment> StaffServiceAssignments => Set<StaffServiceAssignment>();
    public DbSet<StaffServiceAssignmentAudit> StaffServiceAssignmentAudits => Set<StaffServiceAssignmentAudit>();
    public DbSet<BusinessHoursSchedule> BusinessHoursSchedules => Set<BusinessHoursSchedule>();
    public DbSet<BusinessOpeningDay> BusinessOpeningDays => Set<BusinessOpeningDay>();
    public DbSet<BusinessHoursAudit> BusinessHoursAudits => Set<BusinessHoursAudit>();
    public DbSet<StaffWorkingDay> StaffWorkingDays => Set<StaffWorkingDay>();
    public DbSet<StaffHoursAudit> StaffHoursAudits => Set<StaffHoursAudit>();
    public DbSet<BusinessWeeklyBreak> BusinessWeeklyBreaks => Set<BusinessWeeklyBreak>();
    public DbSet<StaffWeeklyBreak> StaffWeeklyBreaks => Set<StaffWeeklyBreak>();
    public DbSet<BusinessDateException> BusinessDateExceptions => Set<BusinessDateException>();
    public DbSet<StaffDateException> StaffDateExceptions => Set<StaffDateException>();
    public DbSet<BusinessDateBreak> BusinessDateBreaks => Set<BusinessDateBreak>();
    public DbSet<StaffDateBreak> StaffDateBreaks => Set<StaffDateBreak>();
    public DbSet<StaffLeave> StaffLeaves => Set<StaffLeave>();
    public DbSet<BusinessLogoAudit> BusinessLogoAudits => Set<BusinessLogoAudit>();

    private static void ConfigureDateCalendar(ModelBuilder builder)
    {
        const string dateCheck = "\"Date\" BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'";
        const string hoursCheck = "(\"IsClosed\" AND \"OpensAtMinute\" IS NULL AND \"ClosesAtMinute\" IS NULL) OR (NOT \"IsClosed\" AND \"OpensAtMinute\" IS NOT NULL AND \"ClosesAtMinute\" IS NOT NULL AND \"OpensAtMinute\" BETWEEN 0 AND 1439 AND \"ClosesAtMinute\" BETWEEN 0 AND 1439 AND \"OpensAtMinute\" < \"ClosesAtMinute\")";
        const string breakCheck = "\"Position\" BETWEEN 1 AND 8 AND \"StartsAtMinute\" BETWEEN 0 AND 1439 AND \"EndsAtMinute\" BETWEEN 0 AND 1439 AND \"StartsAtMinute\" < \"EndsAtMinute\"";
        var business = builder.Entity<BusinessDateException>();
        business.HasKey(item => new { item.ScheduleId, item.Date });
        business.HasOne<BusinessHoursSchedule>().WithMany().HasForeignKey(item => item.ScheduleId).OnDelete(DeleteBehavior.Restrict);
        business.ToTable(table => { table.HasCheckConstraint("CK_BusinessDateExceptions_Date", dateCheck); table.HasCheckConstraint("CK_BusinessDateExceptions_Hours", hoursCheck); });
        var staff = builder.Entity<StaffDateException>();
        staff.HasKey(item => new { item.StaffMemberId, item.Date });
        staff.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        staff.ToTable(table => { table.HasCheckConstraint("CK_StaffDateExceptions_Date", dateCheck); table.HasCheckConstraint("CK_StaffDateExceptions_Hours", hoursCheck); });
        var businessBreak = builder.Entity<BusinessDateBreak>();
        businessBreak.HasKey(item => new { item.ScheduleId, item.Date, item.Position });
        businessBreak.HasOne<BusinessDateException>().WithMany().HasForeignKey(item => new { item.ScheduleId, item.Date }).OnDelete(DeleteBehavior.Restrict);
        businessBreak.ToTable(table => table.HasCheckConstraint("CK_BusinessDateBreaks_Time", breakCheck));
        var staffBreak = builder.Entity<StaffDateBreak>();
        staffBreak.HasKey(item => new { item.StaffMemberId, item.Date, item.Position });
        staffBreak.HasOne<StaffDateException>().WithMany().HasForeignKey(item => new { item.StaffMemberId, item.Date }).OnDelete(DeleteBehavior.Restrict);
        staffBreak.ToTable(table => table.HasCheckConstraint("CK_StaffDateBreaks_Time", breakCheck));
        var leave = builder.Entity<StaffLeave>();
        leave.Property(item => item.Id).ValueGeneratedNever();
        leave.Property(item => item.RequestHash).HasMaxLength(64);
        leave.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        leave.HasIndex(item => new { item.StaffMemberId, item.StartsAt, item.Id });
        leave.ToTable(table => table.HasCheckConstraint("CK_StaffLeaves_Time", "isfinite(\"StartsAt\") AND isfinite(\"EndsAt\") AND \"StartsAt\" < \"EndsAt\" AND \"EndsAt\" - \"StartsAt\" <= INTERVAL '366 days' AND date_trunc('minute', \"StartsAt\" AT TIME ZONE 'UTC') = \"StartsAt\" AT TIME ZONE 'UTC' AND date_trunc('minute', \"EndsAt\" AT TIME ZONE 'UTC') = \"EndsAt\" AT TIME ZONE 'UTC'"));
        leave.ToTable(table => table.HasCheckConstraint("CK_StaffLeaves_RequestHash", "\"RequestHash\" ~ '^[0-9A-F]{64}$'"));
    }
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        TenantSession.Configure(builder);
        builder.ConfigureSubscriptions();
        builder.Entity<PublicAppointmentAccess>().Property(x => x.CreationProofHash).HasMaxLength(64);
        var quota = builder.Entity<PublicBookingQuotaEvent>();
        quota.Property(x => x.PhoneHash).HasMaxLength(64);
        quota.Property(x => x.IpHash).HasMaxLength(64);
        quota.Property(x => x.SessionHash).HasMaxLength(64);
        quota.HasIndex(x => x.OccurredAt);
        quota.ToTable(t => t.HasCheckConstraint("CK_PublicBookingQuota_Proof", "\"PhoneHash\" ~ '^[0-9A-F]{64}$' AND \"IpHash\" ~ '^[0-9A-F]{64}$' AND isfinite(\"OccurredAt\")"));
        quota.ToTable(t => t.HasCheckConstraint("CK_PublicBookingQuotaEvents_SessionHash", "\"SessionHash\" IS NULL OR \"SessionHash\" ~ '^[0-9A-F]{64}$'"));
        var bookingBlock = builder.Entity<PublicBookingBlock>();
        bookingBlock.HasKey(x => x.Phone);
        bookingBlock.Property(x => x.Phone).HasMaxLength(13);
        bookingBlock.ToTable(t => t.HasCheckConstraint("CK_PublicBookingBlocks_Phone", "\"Phone\" ~ '^\\+905[0-9]{9}$'"));

        PublicBookingOtpChallenge.Configure(builder);
        PublicBookingOtpRestoreGate.Configure(builder);
        PublicBookingLookupSession.Configure(builder);

        WhatsAppModel.Configure(builder);
        ConfigureDateCalendar(builder);
        builder.HasPostgresExtension("btree_gist");
        var appointment = builder.Entity<Appointment>();
        appointment.Property(item => item.RequestHash).HasMaxLength(64);
        appointment.Property(item => item.CustomerName).HasMaxLength(100);
        appointment.Property(item => item.CustomerPhone).HasMaxLength(13);
        appointment.Property(item => item.Version).IsConcurrencyToken();
        appointment.Property(item => item.Source).HasMaxLength(8).HasDefaultValue("Owner");
        appointment.HasIndex(item => new { item.ActorId, item.RequestKey }).IsUnique();
        appointment.HasIndex(item => item.RequestKey).IsUnique().HasFilter("\"Source\" = 'Public'");
        appointment.HasIndex(item => item.CustomerPhone).HasFilter("\"Source\" = 'Public'");
        appointment.HasOne<AppUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        appointment.ToTable(table =>
        {
            table.HasCheckConstraint("CK_Appointments_Request", "\"RequestKey\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"RequestHash\" ~ '^[0-9A-F]{64}$'");
            table.HasCheckConstraint("CK_Appointments_Customer", "length(btrim(\"CustomerName\")) BETWEEN 2 AND 100 AND \"CustomerPhone\" ~ '^\\+90[2345][0-9]{9}$'");
            table.HasCheckConstraint("CK_Appointments_Source", "(\"Source\" = 'Owner' AND \"ActorId\" IS NOT NULL AND \"BookingPolicyVersion\" IS NULL AND \"CustomerCancellationLeadMinutes\" IS NULL AND \"RequiresBusinessApproval\" IS NULL) OR (\"Source\" = 'Public' AND \"ActorId\" IS NULL AND \"BookingPolicyVersion\" IS NOT NULL AND \"BookingPolicyVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CustomerCancellationLeadMinutes\" IS NOT NULL AND \"CustomerCancellationLeadMinutes\" BETWEEN 0 AND 43200 AND \"RequiresBusinessApproval\" IS NOT NULL AND \"CustomerPhone\" ~ '^\\+905[0-9]{9}$')");
        });
        var block = builder.Entity<AppointmentTimeBlock>();
        block.HasKey(item => item.AppointmentId);
        block.HasOne<Appointment>().WithOne().HasForeignKey<AppointmentTimeBlock>(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        block.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        block.HasOne<ServiceDefinition>().WithMany().HasForeignKey(item => item.ServiceDefinitionId).OnDelete(DeleteBehavior.Restrict);
        block.Property(item => item.StaffName).HasMaxLength(100);
        block.Property(item => item.ServiceName).HasMaxLength(100);
        block.Property(item => item.Currency).HasMaxLength(3);
        block.Property(item => item.Price).HasPrecision(8, 2);
        block.Property(item => item.Status).HasMaxLength(16);
        block.Property(item => item.BufferBeforeMinutes).HasDefaultValue(0);
        block.Property(item => item.BufferAfterMinutes).HasDefaultValue(0);
        block.Property(item => item.Occupied).HasColumnType("tstzrange").HasComputedColumnSql("tstzrange(\"OccupiedStartsAt\", \"OccupiedEndsAt\", '[)')", stored: true);
        block.HasIndex(item => new { item.StaffMemberId, item.OccupiedStartsAt });
        block.HasIndex(item => new { item.PendingExpiresAt, item.AppointmentId }).HasFilter("\"Status\" = 'Pending'");
        block.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AppointmentTimeBlocks_Time", "isfinite(\"StartsAt\") AND isfinite(\"EndsAt\") AND \"EndsAt\" > \"StartsAt\" AND \"DurationMinutes\" BETWEEN 1 AND 1440 AND \"EndsAt\" = \"StartsAt\" + \"DurationMinutes\" * INTERVAL '1 minute'");
            table.HasCheckConstraint("CK_AppointmentTimeBlocks_Snapshot", "length(btrim(\"StaffName\")) > 0 AND length(btrim(\"ServiceName\")) > 0 AND \"Price\" BETWEEN 0 AND 999999.99 AND \"Currency\" = 'TRY'");
            table.HasCheckConstraint("CK_AppointmentTimeBlocks_Status", "\"Status\" IN ('Pending','Confirmed','Completed','NoShow','Cancelled')");
            table.HasCheckConstraint("CK_AppointmentTimeBlocks_Pending", "(\"PendingExpiresAt\" IS NULL OR isfinite(\"PendingExpiresAt\")) AND (\"Status\" <> 'Pending' OR (\"PendingExpiresAt\" IS NOT NULL AND \"PendingExpiresAt\" <= \"StartsAt\"))");
            table.HasCheckConstraint("CK_AppointmentTimeBlocks_Buffers", "\"BufferBeforeMinutes\" BETWEEN 0 AND 120 AND \"BufferAfterMinutes\" BETWEEN 0 AND 120 AND isfinite(\"OccupiedStartsAt\") AND isfinite(\"OccupiedEndsAt\") AND (\"OccupiedStartsAt\" AT TIME ZONE 'UTC') = (\"StartsAt\" AT TIME ZONE 'UTC') - \"BufferBeforeMinutes\" * INTERVAL '1 minute' AND (\"OccupiedEndsAt\" AT TIME ZONE 'UTC') = (\"EndsAt\" AT TIME ZONE 'UTC') + \"BufferAfterMinutes\" * INTERVAL '1 minute'");
        });
        var appointmentAudit = builder.Entity<AppointmentAudit>();
        appointmentAudit.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        appointmentAudit.HasOne<AppUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        appointmentAudit.HasIndex(item => new { item.AppointmentId, item.AppointmentVersion }).IsUnique();
        appointmentAudit.Property(item => item.Kind).HasMaxLength(16).HasDefaultValue("Created");
        appointmentAudit.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AppointmentAudits_Kind", "\"Kind\" IN ('Created','StaffCreated','PublicCreated','PublicCancelled','Cancelled','Completed','NoShow','Moved','Confirmed','Expired','StaffConfirmed','StaffCancelled','StaffCompleted','StaffNoShow','StaffMoved')");
            table.HasCheckConstraint("CK_AppointmentAudits_Actor", "(\"Kind\" IN ('Expired','PublicCreated','PublicCancelled') AND \"ActorId\" IS NULL) OR (\"Kind\" NOT IN ('Expired','PublicCreated','PublicCancelled') AND \"ActorId\" IS NOT NULL)");
        });
        var access = builder.Entity<PublicAppointmentAccess>();
        access.HasKey(item => item.AppointmentId);
        access.HasOne<Appointment>().WithOne().HasForeignKey<PublicAppointmentAccess>(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        access.HasOne<AppointmentAudit>().WithMany().HasForeignKey(item => item.CancellationAuditId).OnDelete(DeleteBehavior.Restrict);
        access.Property(item => item.TokenHash).HasMaxLength(64);
        access.Property(item => item.Version).IsConcurrencyToken();
        access.ToTable(table =>
        {
            table.HasCheckConstraint("CK_PublicAppointmentAccesses_Token", "\"TokenHash\" ~ '^[0-9A-F]{64}$' AND \"Version\" <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("CK_PublicAppointmentAccesses_Time", "isfinite(\"FirstIssuedAt\") AND isfinite(\"ExpiresAt\") AND \"ExpiresAt\" > \"FirstIssuedAt\" AND \"ExpiresAt\" <= \"FirstIssuedAt\" + INTERVAL '31 days'");
            table.HasCheckConstraint("CK_PublicAppointmentAccesses_Cancellation", "(\"CancellationRequestKey\" IS NULL AND \"CancellationExpectedVersion\" IS NULL AND \"CancellationAuditId\" IS NULL) OR (\"CancellationRequestKey\" IS NOT NULL AND \"CancellationRequestKey\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CancellationExpectedVersion\" IS NOT NULL AND \"CancellationExpectedVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CancellationAuditId\" IS NOT NULL)");
        });
        var moveCommand = builder.Entity<AppointmentMoveCommand>();
        moveCommand.HasKey(item => new { item.ActorId, item.RequestKey });
        moveCommand.HasOne<AppUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        moveCommand.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        moveCommand.HasOne<StaffMember>().WithMany().HasForeignKey(item => item.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        moveCommand.HasOne<AppointmentAudit>().WithMany().HasForeignKey(item => item.AuditId).OnDelete(DeleteBehavior.Restrict);
        moveCommand.HasIndex(item => item.AuditId, "IX_AppointmentMoveCommands_AuditSnapshot").IsUnique().HasFilter("\"PreviousStaffMemberId\" IS NOT NULL");
        moveCommand.ToTable(table => table.HasCheckConstraint("CK_AppointmentMoveCommands_Previous",
            "(\"PreviousStaffMemberId\" IS NULL AND \"PreviousStartsAt\" IS NULL) OR (\"PreviousStaffMemberId\" IS NOT NULL AND \"PreviousStartsAt\" IS NOT NULL AND isfinite(\"PreviousStartsAt\") AND (\"PreviousStaffMemberId\" <> \"StaffMemberId\" OR \"PreviousStartsAt\" <> \"StartsAt\"))"));
        moveCommand.ToTable(table => table.HasCheckConstraint("CK_AppointmentMoveCommands_Request", "\"RequestKey\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ExpectedVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND isfinite(\"StartsAt\") AND date_trunc('minute', \"StartsAt\" AT TIME ZONE 'UTC') = (\"StartsAt\" AT TIME ZONE 'UTC')"));
        var statusCommand = builder.Entity<AppointmentStatusCommand>();
        statusCommand.HasKey(item => new { item.ActorId, item.RequestKey });
        statusCommand.Property(item => item.Status).HasMaxLength(16);
        statusCommand.HasOne<AppUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        statusCommand.HasOne<Appointment>().WithMany().HasForeignKey(item => item.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        statusCommand.HasOne<AppointmentAudit>().WithMany().HasForeignKey(item => item.AuditId).OnDelete(DeleteBehavior.Restrict);
        statusCommand.ToTable(table => table.HasCheckConstraint("CK_AppointmentStatusCommands_Request", "\"RequestKey\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ExpectedVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Status\" IN ('Cancelled','Completed','NoShow','Confirmed')"));
        var policy = builder.Entity<BookingPolicy>();
        policy.Property(item => item.Id).ValueGeneratedNever();
        policy.Property(item => item.Version).IsConcurrencyToken();
        policy.ToTable(table =>
        {
            table.HasCheckConstraint("CK_BookingPolicies_Values", "\"Id\" = 1 AND \"LeadMinutes\" BETWEEN 0 AND 43200 AND \"HorizonDays\" BETWEEN 1 AND 365 AND \"SlotMinutes\" BETWEEN 1 AND 60");
            table.HasCheckConstraint("CK_BookingPolicies_Window", "\"LeadMinutes\" < \"HorizonDays\" * 1440");
        });
        policy.HasData(new BookingPolicy { Id = 1, LeadMinutes = 60, HorizonDays = 30, SlotMinutes = 15, Version = Guid.Parse("4928211e-eaba-4086-8a82-f2ca1a83908e") });
        var policyAudit = builder.Entity<BookingPolicyAudit>();
        policy.Property(item => item.CustomerCancellationLeadMinutes).HasDefaultValue(120);
        policy.Property(item => item.RequiresBusinessApproval).HasDefaultValue(true);
        policy.ToTable(table => table.HasCheckConstraint("CK_BookingPolicies_CustomerCancellation", "\"CustomerCancellationLeadMinutes\" BETWEEN 0 AND 43200"));
        policyAudit.ToTable(table => table.HasCheckConstraint("CK_BookingPolicyAudits_CustomerPolicy", "(\"CustomerCancellationLeadMinutes\" IS NULL AND \"RequiresBusinessApproval\" IS NULL) OR (\"CustomerCancellationLeadMinutes\" IS NOT NULL AND \"CustomerCancellationLeadMinutes\" BETWEEN 0 AND 43200 AND \"RequiresBusinessApproval\" IS NOT NULL)"));
        policyAudit.HasOne<AppUser>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        policyAudit.HasIndex(item => item.PolicyVersion).IsUnique();
        policyAudit.HasIndex(item => new { item.OccurredAt, item.Id }).IsDescending(true, true);
        policyAudit.ToTable(table => table.HasCheckConstraint("CK_BookingPolicyAudits_Values", "\"PreviousVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"PolicyVersion\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"PreviousVersion\" <> \"PolicyVersion\" AND \"LeadMinutes\" BETWEEN 0 AND 43200 AND \"HorizonDays\" BETWEEN 1 AND 365 AND \"LeadMinutes\" < \"HorizonDays\" * 1440 AND \"SlotMinutes\" BETWEEN 1 AND 60"));
        // Tek zaman çizelgesinin her kaynağında anahtarlı sayfalama: eski kayıt/veri değişmez.
        builder.Entity<BusinessProfileAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<BusinessLogoAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<BusinessHoursAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffMemberAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<ServiceDefinitionAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffServiceAssignmentAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffHoursAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffInvitationAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffPasswordResetAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffDeactivationAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<StaffActivationAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<OwnerPasswordResetAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        builder.Entity<OwnerMfaRecoveryAudit>().HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        var logoAudit = builder.Entity<BusinessLogoAudit>();
        logoAudit.HasIndex(entry => entry.LogoVersion).IsUnique();
        logoAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<AppUser>().Property(user => user.IsActive).HasDefaultValue(true);
        var workingDay = builder.Entity<StaffWorkingDay>();
        workingDay.HasKey(entry => new { entry.StaffMemberId, entry.Day });
        workingDay.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        workingDay.ToTable(table =>
        {
            table.HasCheckConstraint("CK_StaffWorkingDays_Day", "\"Day\" BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_StaffWorkingDays_Hours", "(\"IsClosed\" AND \"OpensAtMinute\" IS NULL AND \"ClosesAtMinute\" IS NULL) OR (NOT \"IsClosed\" AND \"OpensAtMinute\" IS NOT NULL AND \"ClosesAtMinute\" IS NOT NULL AND \"OpensAtMinute\" BETWEEN 0 AND 1439 AND \"ClosesAtMinute\" BETWEEN 0 AND 1439 AND \"OpensAtMinute\" < \"ClosesAtMinute\")");
        });
        var staffHoursAudit = builder.Entity<StaffHoursAudit>();
        staffHoursAudit.Property(item => item.Kind).HasMaxLength(16).HasDefaultValue("Hours");
        staffHoursAudit.ToTable(table => table.HasCheckConstraint("CK_StaffHoursAudits_Kind", "\"Kind\" IN ('Hours','Breaks','Exception','Leave')"));
        staffHoursAudit.HasIndex(entry => new { entry.StaffMemberId, entry.MemberVersion }).IsUnique();
        staffHoursAudit.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        staffHoursAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var hours = builder.Entity<BusinessHoursSchedule>();
        hours.Property(entry => entry.Id).ValueGeneratedNever();
        hours.Property(entry => entry.Version).IsConcurrencyToken();
        hours.ToTable(table => table.HasCheckConstraint("CK_BusinessHoursSchedules_Singleton", "\"Id\" = 1"));
        hours.HasData(new BusinessHoursSchedule { Id = 1, Version = Guid.Parse("d317d899-8208-41f1-9b8e-c6fbde437cde") });
        var openingDay = builder.Entity<BusinessOpeningDay>();
        openingDay.HasKey(entry => new { entry.ScheduleId, entry.Day });
        openingDay.HasOne<BusinessHoursSchedule>().WithMany().HasForeignKey(entry => entry.ScheduleId).OnDelete(DeleteBehavior.Restrict);
        openingDay.ToTable(table =>
        {
            table.HasCheckConstraint("CK_BusinessOpeningDays_Day", "\"Day\" BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_BusinessOpeningDays_Hours", "(\"IsClosed\" AND \"OpensAtMinute\" IS NULL AND \"ClosesAtMinute\" IS NULL) OR (NOT \"IsClosed\" AND \"OpensAtMinute\" IS NOT NULL AND \"ClosesAtMinute\" IS NOT NULL AND \"OpensAtMinute\" BETWEEN 0 AND 1439 AND \"ClosesAtMinute\" BETWEEN 0 AND 1439 AND \"OpensAtMinute\" < \"ClosesAtMinute\")");
        });
        var hoursAudit = builder.Entity<BusinessHoursAudit>();
        hoursAudit.Property(item => item.Kind).HasMaxLength(16).HasDefaultValue("Hours");
        hoursAudit.ToTable(table => table.HasCheckConstraint("CK_BusinessHoursAudits_Kind", "\"Kind\" IN ('Hours','Breaks','Exception')"));
        hoursAudit.HasIndex(entry => entry.ScheduleVersion).IsUnique();
        hoursAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var businessBreak = builder.Entity<BusinessWeeklyBreak>();
        businessBreak.HasKey(item => new { item.ScheduleId, item.Day, item.Position });
        businessBreak.HasOne<BusinessOpeningDay>().WithMany().HasForeignKey(item => new { item.ScheduleId, item.Day }).OnDelete(DeleteBehavior.Restrict);
        businessBreak.ToTable(table => table.HasCheckConstraint("CK_BusinessWeeklyBreaks_Time", "\"Day\" BETWEEN 0 AND 6 AND \"Position\" BETWEEN 1 AND 8 AND \"StartsAtMinute\" BETWEEN 0 AND 1439 AND \"EndsAtMinute\" BETWEEN 0 AND 1439 AND \"StartsAtMinute\" < \"EndsAtMinute\""));
        var staffBreak = builder.Entity<StaffWeeklyBreak>();
        staffBreak.HasKey(item => new { item.StaffMemberId, item.Day, item.Position });
        staffBreak.HasOne<StaffWorkingDay>().WithMany().HasForeignKey(item => new { item.StaffMemberId, item.Day }).OnDelete(DeleteBehavior.Restrict);
        staffBreak.ToTable(table => table.HasCheckConstraint("CK_StaffWeeklyBreaks_Time", "\"Day\" BETWEEN 0 AND 6 AND \"Position\" BETWEEN 1 AND 8 AND \"StartsAtMinute\" BETWEEN 0 AND 1439 AND \"EndsAtMinute\" BETWEEN 0 AND 1439 AND \"StartsAtMinute\" < \"EndsAtMinute\""));
        var assignment = builder.Entity<StaffServiceAssignment>();
        assignment.HasKey(entry => new { entry.StaffMemberId, entry.ServiceDefinitionId });
        assignment.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        assignment.HasOne<ServiceDefinition>().WithMany().HasForeignKey(entry => entry.ServiceDefinitionId).OnDelete(DeleteBehavior.Restrict);
        var assignmentAudit = builder.Entity<StaffServiceAssignmentAudit>();
        assignmentAudit.Property(entry => entry.Kind).HasMaxLength(16);
        assignmentAudit.ToTable(table => table.HasCheckConstraint("CK_StaffServiceAssignmentAudits_Kind", "\"Kind\" IN ('Assigned','Unassigned')"));
        assignmentAudit.HasIndex(entry => new { entry.StaffMemberId, entry.ServiceDefinitionId, entry.MemberVersion }).IsUnique();
        assignmentAudit.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        assignmentAudit.HasOne<ServiceDefinition>().WithMany().HasForeignKey(entry => entry.ServiceDefinitionId).OnDelete(DeleteBehavior.Restrict);
        assignmentAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var service = builder.Entity<ServiceDefinition>();
        service.Property(entry => entry.Name).HasMaxLength(100);
        service.Property(entry => entry.Currency).HasMaxLength(3);
        service.Property(entry => entry.Price).HasPrecision(8, 2);
        service.Property(entry => entry.Version).IsConcurrencyToken();
        service.Property(entry => entry.IsDeleted).HasDefaultValue(false);
        service.Property(entry => entry.BufferBeforeMinutes).HasDefaultValue(0);
        service.Property(entry => entry.BufferAfterMinutes).HasDefaultValue(0);
        service.HasIndex(entry => new { entry.Name, entry.Id });
        service.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ServiceDefinitions_Name", "length(btrim(\"Name\")) > 0");
            table.HasCheckConstraint("CK_ServiceDefinitions_Duration", "\"DurationMinutes\" BETWEEN 1 AND 1440");
            table.HasCheckConstraint("CK_ServiceDefinitions_Buffers", "\"BufferBeforeMinutes\" BETWEEN 0 AND 120 AND \"BufferAfterMinutes\" BETWEEN 0 AND 120");
            table.HasCheckConstraint("CK_ServiceDefinitions_Price", "\"Price\" BETWEEN 0 AND 999999.99");
            table.HasCheckConstraint("CK_ServiceDefinitions_Currency", "\"Currency\" = 'TRY'");
            table.HasCheckConstraint("CK_ServiceDefinitions_DeletedInactive", "NOT \"IsDeleted\" OR NOT \"IsActive\"");
        });
        var serviceAudit = builder.Entity<ServiceDefinitionAudit>();
        serviceAudit.Property(entry => entry.Kind).HasMaxLength(16);
        serviceAudit.ToTable(table => table.HasCheckConstraint("CK_ServiceDefinitionAudits_Kind", "\"Kind\" IN ('Created','Updated','Activated','Deactivated','Deleted')"));
        serviceAudit.HasIndex(entry => new { entry.ServiceDefinitionId, entry.ServiceVersion }).IsUnique();
        serviceAudit.HasOne<ServiceDefinition>().WithMany().HasForeignKey(entry => entry.ServiceDefinitionId).OnDelete(DeleteBehavior.Restrict);
        serviceAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var member = builder.Entity<StaffMember>();
        member.Property(entry => entry.Name).HasMaxLength(100);
        member.Property(entry => entry.Version).IsConcurrencyToken();
        member.Property(entry => entry.IsDeleted).HasDefaultValue(false);
        member.ToTable(table =>
        {
            table.HasCheckConstraint("CK_StaffMembers_Name", "length(btrim(\"Name\")) > 0");
            table.HasCheckConstraint("CK_StaffMembers_DeletedInactive", "NOT \"IsDeleted\" OR NOT \"IsActive\"");
        });
        member.HasIndex(entry => new { entry.Name, entry.Id });
        var memberAudit = builder.Entity<StaffMemberAudit>();
        memberAudit.Property(entry => entry.Kind).HasMaxLength(16);
        memberAudit.ToTable(table => table.HasCheckConstraint("CK_StaffMemberAudits_Kind",
            "\"Kind\" IN ('Created','Renamed','Activated','Deactivated','Deleted')"));
        memberAudit.HasIndex(entry => new { entry.StaffMemberId, entry.MemberVersion }).IsUnique();
        memberAudit.HasOne<StaffMember>().WithMany().HasForeignKey(entry => entry.StaffMemberId).OnDelete(DeleteBehavior.Restrict);
        memberAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var deactivation = builder.Entity<StaffDeactivationAudit>();
        deactivation.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.StaffId).OnDelete(DeleteBehavior.Restrict);
        deactivation.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        var activation = builder.Entity<StaffActivationAudit>();
        activation.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.StaffId).OnDelete(DeleteBehavior.Restrict);
        activation.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<IdentityEmailQuota>().HasKey(entry => entry.Day);
        var reset = builder.Entity<OwnerSelfServiceReset>();
        reset.HasKey(entry => entry.OwnerId);
        reset.HasIndex(entry => entry.GrantId).IsUnique();
        reset.HasIndex(entry => new { entry.Status, entry.NextAttemptAt });
        reset.Property(entry => entry.EmailHash).HasMaxLength(64);
        reset.Property(entry => entry.StampHash).HasMaxLength(64);
        reset.Property(entry => entry.ProtectedPayload).HasMaxLength(16384);
        reset.Property(entry => entry.Status).HasMaxLength(16);
        reset.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.OwnerId).OnDelete(DeleteBehavior.Restrict);
        var recoveryEmail = builder.Entity<OwnerRecoveryEmail>();
        recoveryEmail.HasKey(entry => entry.OwnerId);
        recoveryEmail.Property(entry => entry.EmailHash).HasMaxLength(64);
        recoveryEmail.Property(entry => entry.StampHash).HasMaxLength(64);
        recoveryEmail.Property(entry => entry.TokenHash).HasMaxLength(64);
        recoveryEmail.HasIndex(entry => entry.TokenHash).IsUnique();
        recoveryEmail.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.OwnerId).OnDelete(DeleteBehavior.Restrict);
        var profile = builder.Entity<BusinessProfile>();
        profile.ToTable(table => table.HasCheckConstraint("CK_BusinessProfiles_Singleton", "\"Id\" = 1"));
        profile.Property(entry => entry.Id).ValueGeneratedNever();
        profile.Property(entry => entry.Name).HasMaxLength(150);
        profile.Property(entry => entry.Phone).HasMaxLength(13);
        profile.Property(entry => entry.Email).HasMaxLength(254);
        profile.Property(entry => entry.Address).HasMaxLength(500);
        profile.Property(entry => entry.Version).IsConcurrencyToken();
        profile.HasData(new BusinessProfile { Id = 1, Name = "", Version = Guid.Parse("21dd6c8a-8755-4111-a7f1-a527f9b1c6b3") });
        var profileAudit = builder.Entity<BusinessProfileAudit>();
        profileAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        profileAudit.HasIndex(entry => entry.ProfileVersion).IsUnique();
        var audit = builder.Entity<OwnerMfaRecoveryAudit>();
        audit.Property(entry => entry.InstanceId).HasMaxLength(128);
        audit.Property(entry => entry.OperatorReference).HasMaxLength(64);
        audit.Property(entry => entry.RequestReference).HasMaxLength(64);
        audit.HasIndex(entry => new { entry.InstanceId, entry.RequestReference }).IsUnique();
        var resetAudit = builder.Entity<OwnerPasswordResetAudit>();
        resetAudit.Property(entry => entry.InstanceId).HasMaxLength(128);
        resetAudit.Property(entry => entry.OperatorReference).HasMaxLength(64);
        resetAudit.Property(entry => entry.RequestReference).HasMaxLength(64);
        resetAudit.Property(entry => entry.Kind).HasMaxLength(16);
        resetAudit.HasIndex(entry => new { entry.InstanceId, entry.RequestReference, entry.Kind }).IsUnique();
        resetAudit.HasIndex(entry => new { entry.GrantId, entry.Kind }).IsUnique();
        builder.Entity<IdentityRole<Guid>>().HasData(new IdentityRole<Guid>
        {
            Id = Guid.Parse("6b857aae-086b-4522-b8a7-d5b104b660de"),
            Name = "Staff",
            NormalizedName = "STAFF",
            ConcurrencyStamp = "6b857aae-086b-4522-b8a7-d5b104b660de"
        });
        var permissions = builder.Entity<StaffAccountPermission>();
        permissions.HasKey(entry => entry.UserId);
        permissions.HasOne<AppUser>().WithOne().HasForeignKey<StaffAccountPermission>(entry => entry.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        var permissionAudit = builder.Entity<StaffPermissionAudit>();
        permissionAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.StaffId).OnDelete(DeleteBehavior.Restrict);
        permissionAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        permissionAudit.HasIndex(entry => new { entry.OccurredAt, entry.Id }).IsDescending(true, true);
        var invitation = builder.Entity<StaffInvitation>();
        invitation.Property(entry => entry.StaffPermissions).HasDefaultValue(StaffPermissions.None);
        invitation.Property(entry => entry.InstanceId).HasMaxLength(128);
        invitation.Property(entry => entry.Email).HasMaxLength(256);
        invitation.Property(entry => entry.NormalizedEmail).HasMaxLength(256);
        invitation.Property(entry => entry.TokenHash).HasMaxLength(64);
        invitation.Property(entry => entry.PermissionTokenHash).HasMaxLength(64);
        invitation.HasIndex(entry => new { entry.InstanceId, entry.NormalizedEmail }).IsUnique();
        invitation.HasIndex(entry => new { entry.InstanceId, entry.TokenHash }).IsUnique();
        var invitationAudit = builder.Entity<StaffInvitationAudit>();
        invitationAudit.Property(entry => entry.Kind).HasMaxLength(16);
        invitationAudit.HasOne<StaffInvitation>().WithMany().HasForeignKey(entry => entry.InvitationId)
            .OnDelete(DeleteBehavior.Restrict);
        var staffResetAudit = builder.Entity<StaffPasswordResetAudit>();
        staffResetAudit.Property(entry => entry.InstanceId).HasMaxLength(128);
        staffResetAudit.Property(entry => entry.Kind).HasMaxLength(16);
        staffResetAudit.HasIndex(entry => new { entry.GrantId, entry.Kind }).IsUnique();
        staffResetAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.StaffId)
            .OnDelete(DeleteBehavior.Restrict);
        staffResetAudit.HasOne<AppUser>().WithMany().HasForeignKey(entry => entry.ActorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
