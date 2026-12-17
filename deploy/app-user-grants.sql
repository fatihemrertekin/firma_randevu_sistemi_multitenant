GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
  "AspNetRoles", "AspNetRoleClaims", "AspNetUsers", "AspNetUserClaims",
  "AspNetUserLogins", "AspNetUserRoles", "AspNetUserTokens" TO app_user;
GRANT SELECT, INSERT ON TABLE "Appointments", "AppointmentTimeBlocks", "AppointmentAudits" TO app_user;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE "BusinessWeeklyBreaks", "StaffWeeklyBreaks" TO app_user;
REVOKE TRUNCATE ON TABLE "BusinessWeeklyBreaks", "StaffWeeklyBreaks" FROM app_user;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE "BusinessDateExceptions", "StaffDateExceptions", "BusinessDateBreaks", "StaffDateBreaks" TO app_user;
REVOKE TRUNCATE ON TABLE "BusinessDateExceptions", "StaffDateExceptions", "BusinessDateBreaks", "StaffDateBreaks" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "StaffLeaves" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "StaffLeaves" FROM app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "Appointments", "AppointmentTimeBlocks", "AppointmentAudits" FROM app_user;
GRANT UPDATE ("Version") ON TABLE "Appointments" TO app_user;
GRANT UPDATE ("Status") ON TABLE "AppointmentTimeBlocks" TO app_user;
GRANT UPDATE ("StaffMemberId", "StaffName", "StartsAt", "EndsAt", "OccupiedStartsAt", "OccupiedEndsAt") ON TABLE "AppointmentTimeBlocks" TO app_user;
GRANT SELECT, INSERT ON TABLE "AppointmentMoveCommands" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "AppointmentMoveCommands" FROM app_user;
GRANT SELECT, INSERT ON TABLE "AppointmentStatusCommands" TO app_user;
GRANT SELECT, INSERT ON TABLE "PublicAppointmentAccesses" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "PublicAppointmentAccesses" FROM app_user;
GRANT UPDATE ("TokenHash", "Version", "CancellationRequestKey", "CancellationExpectedVersion", "CancellationAuditId") ON TABLE "PublicAppointmentAccesses" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "AppointmentStatusCommands" FROM app_user;
GRANT SELECT ON TABLE "BookingPolicies" TO app_user;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE "BookingPolicies" FROM app_user;
  GRANT SELECT, INSERT ON TABLE "BookingPolicyAudits" TO app_user;
  REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "BookingPolicyAudits" FROM app_user;
  GRANT UPDATE ("LeadMinutes", "HorizonDays", "SlotMinutes", "CustomerCancellationLeadMinutes", "RequiresBusinessApproval", "Version") ON TABLE "BookingPolicies" TO app_user;
  -- FOR SHARE politika değerlerini sabitler; tekil Id yalnız 1 kalabilir.
GRANT UPDATE ("Id") ON TABLE "BookingPolicies" TO app_user;
GRANT SELECT, INSERT ON TABLE "OwnerMfaRecoveryAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "OwnerMfaRecoveryAudits" FROM app_user;
GRANT SELECT, INSERT ON TABLE "OwnerPasswordResetAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "OwnerPasswordResetAudits" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "StaffInvitations" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "StaffInvitations" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffInvitationAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffInvitationAudits" FROM app_user;
DO $$
BEGIN
    IF to_regclass('public."StaffAccountPermissions"') IS NOT NULL THEN
        GRANT SELECT, INSERT, UPDATE ON TABLE "StaffAccountPermissions" TO app_user;
        REVOKE DELETE, TRUNCATE ON TABLE "StaffAccountPermissions" FROM app_user;
        GRANT SELECT, INSERT ON TABLE "StaffPermissionAudits" TO app_user;
        REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffPermissionAudits" FROM app_user;
    END IF;
END
$$;
GRANT SELECT, INSERT ON TABLE "StaffPasswordResetAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffPasswordResetAudits" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffDeactivationAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffDeactivationAudits" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffActivationAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffActivationAudits" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "StaffMembers" TO app_user;
GRANT SELECT, INSERT, DELETE ON TABLE "StaffServiceAssignments" TO app_user;
REVOKE UPDATE, TRUNCATE ON TABLE "StaffServiceAssignments" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffServiceAssignmentAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffServiceAssignmentAudits" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "ServiceDefinitions" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "ServiceDefinitions" FROM app_user;
GRANT SELECT, INSERT ON TABLE "ServiceDefinitionAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "ServiceDefinitionAudits" FROM app_user;
REVOKE DELETE, TRUNCATE ON TABLE "StaffMembers" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffMemberAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffMemberAudits" FROM app_user;
GRANT SELECT, UPDATE ON TABLE "BusinessProfiles" TO app_user;
REVOKE INSERT, DELETE, TRUNCATE ON TABLE "BusinessProfiles" FROM app_user;
GRANT SELECT, INSERT ON TABLE "BusinessProfileAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "BusinessProfileAudits" FROM app_user;
GRANT SELECT, UPDATE ON TABLE "BusinessHoursSchedules" TO app_user;
REVOKE INSERT, DELETE, TRUNCATE ON TABLE "BusinessHoursSchedules" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "BusinessOpeningDays" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "BusinessOpeningDays" FROM app_user;
GRANT SELECT, INSERT ON TABLE "BusinessHoursAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "BusinessHoursAudits" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "StaffWorkingDays" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "StaffWorkingDays" FROM app_user;
GRANT SELECT, INSERT ON TABLE "StaffHoursAudits" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "StaffHoursAudits" FROM app_user;
GRANT SELECT ON TABLE "BusinessLogoAudits" TO app_user;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE "BusinessLogoAudits" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "OwnerRecoveryEmails" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "OwnerRecoveryEmails" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "OwnerSelfServiceResets" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "OwnerSelfServiceResets" FROM app_user;
GRANT SELECT, INSERT, UPDATE ON TABLE "IdentityEmailQuotas" TO app_user;
REVOKE DELETE, TRUNCATE ON TABLE "IdentityEmailQuotas" FROM app_user;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO app_user;
GRANT SELECT ON TABLE "SubscriptionPeriods", "SubscriptionPayments" TO app_user;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE "SubscriptionPeriods", "SubscriptionPayments" FROM app_user;
GRANT SELECT, UPDATE ON TABLE "WhatsAppSettings" TO app_user;
REVOKE INSERT, DELETE, TRUNCATE ON TABLE "WhatsAppSettings" FROM app_user;
GRANT SELECT, INSERT ON TABLE "WhatsAppConsents", "WhatsAppJobs", "WhatsAppAttempts", "WhatsAppDeliveryEvents" TO app_user;
REVOKE UPDATE, DELETE, TRUNCATE ON TABLE "WhatsAppConsents", "WhatsAppJobs", "WhatsAppAttempts", "WhatsAppDeliveryEvents" FROM app_user;
GRANT UPDATE ("RevokedAt") ON TABLE "WhatsAppConsents" TO app_user;
GRANT UPDATE ("AppointmentVersion", "Status", "LeaseId", "LeaseUntil", "ProviderId", "StartedAt", "Attempts", "NextAttemptAt", "ReservedCost", "Currency", "RateReference", "AccessHash", "ProtectedAccess") ON TABLE "WhatsAppJobs" TO app_user;
GRANT UPDATE ("Outcome", "ProviderId") ON TABLE "WhatsAppAttempts" TO app_user;

GRANT SELECT, INSERT ON "PublicBookingQuotaEvents" TO app_user;
GRANT SELECT ("MigrationId") ON TABLE public."__EFMigrationsHistory" TO app_user;
GRANT SELECT, INSERT, UPDATE ON "WhatsAppConsentChallenges" TO app_user;
REVOKE DELETE, TRUNCATE ON "PublicBookingQuotaEvents", "WhatsAppConsentChallenges" FROM app_user;

DO $$ BEGIN
    IF to_regclass('public."PublicBookingBlocks"') IS NOT NULL THEN
        GRANT SELECT, INSERT, DELETE ON TABLE public."PublicBookingBlocks" TO app_user;
        REVOKE UPDATE, TRUNCATE ON TABLE public."PublicBookingBlocks" FROM app_user;
    END IF;
    IF to_regclass('public."PublicBookingOtpChallenges"') IS NOT NULL THEN
        REVOKE UPDATE, DELETE, TRUNCATE ON TABLE public."PublicBookingOtpChallenges" FROM app_user;
        GRANT SELECT, INSERT ON TABLE public."PublicBookingOtpChallenges" TO app_user;
        GRANT UPDATE ("CodeHash", "VerifiedAt", "ConsumedAt", "FailedAttempts")
            ON TABLE public."PublicBookingOtpChallenges" TO app_user;
        REVOKE ALL ON TABLE public."PublicBookingOtpRestoreGate" FROM app_user;
        GRANT SELECT ON TABLE public."PublicBookingOtpRestoreGate" TO app_user;
        REVOKE ALL ON FUNCTION public.quarantine_restored_booking_otp() FROM app_user;
    END IF;
    IF to_regclass('public."PublicBookingLookupSessions"') IS NOT NULL THEN
        REVOKE ALL ON TABLE public."PublicBookingLookupSessions" FROM app_user;
        GRANT SELECT, INSERT ON TABLE public."PublicBookingLookupSessions" TO app_user;
        GRANT UPDATE ("RevokedAt") ON TABLE public."PublicBookingLookupSessions" TO app_user;
        REVOKE ALL ON FUNCTION public.revoke_restored_booking_lookup_sessions() FROM app_user;
    END IF;
END $$;
