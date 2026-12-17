-- Executed as migration_owner before committing a release.
DO $verify$
BEGIN
    PERFORM "Id", "Version" FROM public."Appointments" WHERE FALSE;
    PERFORM "AppointmentId", "TokenHash", "CreationProofHash" FROM public."PublicAppointmentAccesses" WHERE FALSE;
    IF EXISTS (SELECT FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261217204153_TenantPublicBookingLookup') THEN
        IF NOT has_table_privilege('app_user','public."PublicBookingLookupSessions"','SELECT')
            OR NOT has_table_privilege('app_user','public."PublicBookingLookupSessions"','INSERT')
            OR NOT has_column_privilege('app_user','public."PublicBookingLookupSessions"','RevokedAt','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingLookupSessions"','ExpiresAt','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingLookupSessions"','Hash','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingLookupSessions"','PhoneHash','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingLookupSessions"','PreviousPhoneHash','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingLookupSessions"','CreatedAt','UPDATE')
            OR has_column_privilege('app_user','public."PublicBookingOtpChallenges"','Purpose','UPDATE')
            OR has_table_privilege('app_user','public."PublicBookingLookupSessions"','DELETE,TRUNCATE')
            OR has_function_privilege('app_user','public.revoke_restored_booking_lookup_sessions()','EXECUTE') THEN
            RAISE EXCEPTION 'Public booking lookup ACL mismatch';
        END IF;
    END IF;
    PERFORM "OccurredAt" FROM public."PublicBookingQuotaEvents" WHERE FALSE;
    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261216212357_TenantPublicBookingAbuse') THEN
        PERFORM "Phone", "CreatedAt" FROM public."PublicBookingBlocks" WHERE FALSE;
        IF NOT has_table_privilege('app_user', 'public."PublicBookingBlocks"', 'SELECT')
            OR NOT has_table_privilege('app_user', 'public."PublicBookingBlocks"', 'INSERT')
            OR NOT has_table_privilege('app_user', 'public."PublicBookingBlocks"', 'DELETE')
            OR has_any_column_privilege('app_user', 'public."PublicBookingBlocks"', 'UPDATE')
            OR has_table_privilege('app_user', 'public."PublicBookingBlocks"', 'TRUNCATE')
            OR NOT has_column_privilege('app_user', 'public."PublicBookingQuotaEvents"', 'SessionHash', 'SELECT')
            OR NOT has_column_privilege('app_user', 'public."PublicBookingQuotaEvents"', 'SessionHash', 'INSERT') THEN
            RAISE EXCEPTION 'Public booking abuse ACL mismatch';
        END IF;
    END IF;
    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261217134431_TenantPublicBookingOtp') THEN
        IF NOT has_table_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'SELECT')
           OR NOT has_table_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'INSERT')
           OR NOT has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'CodeHash', 'UPDATE')
           OR NOT has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'VerifiedAt', 'UPDATE')
           OR NOT has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'ConsumedAt', 'UPDATE')
           OR NOT has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'FailedAttempts', 'UPDATE')
           OR has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'IssuedAt', 'UPDATE')
           OR has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'Id', 'UPDATE')
           OR has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'PhoneHash', 'UPDATE')
           OR has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'SessionHash', 'UPDATE')
           OR has_column_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'RequestKey', 'UPDATE')
           OR has_table_privilege('app_user', 'public."PublicBookingOtpChallenges"', 'DELETE,TRUNCATE')
           OR NOT has_table_privilege('app_user', 'public."PublicBookingOtpRestoreGate"', 'SELECT')
           OR has_any_column_privilege('app_user', 'public."PublicBookingOtpRestoreGate"', 'INSERT,UPDATE')
           OR has_table_privilege('app_user', 'public."PublicBookingOtpRestoreGate"', 'DELETE,TRUNCATE')
           OR has_function_privilege('app_user', 'public.quarantine_restored_booking_otp()', 'EXECUTE')
           OR NOT EXISTS (SELECT FROM public."PublicBookingOtpRestoreGate" WHERE "Id" = 1) THEN
            RAISE EXCEPTION 'Public booking OTP ACL mismatch';
        END IF;
    END IF;
    PERFORM "Id", "AppointmentId", "Status" FROM public."WhatsAppJobs" WHERE FALSE;
    PERFORM "Day", "Attempts" FROM public."IdentityEmailQuotas" WHERE FALSE;
    IF has_database_privilege('app_user', current_database(), 'CREATE')
        OR has_schema_privilege('app_user', 'public', 'CREATE')
        OR pg_has_role('app_user', 'migration_owner', 'MEMBER')
        OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'app_user'
                   AND (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR NOT rolcanlogin))
        OR EXISTS (
            SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND pg_has_role('app_user', c.relowner, 'MEMBER'))
        OR NOT has_column_privilege('app_user', 'public."__EFMigrationsHistory"', 'MigrationId', 'SELECT')
        OR has_any_column_privilege('app_user', 'public."__EFMigrationsHistory"', 'UPDATE')
        OR has_any_column_privilege('app_user', 'public."__EFMigrationsHistory"', 'INSERT')
        OR has_table_privilege('app_user', 'public."__EFMigrationsHistory"', 'DELETE,TRUNCATE')
        OR NOT has_table_privilege('app_user', 'public."Appointments"', 'SELECT')
        OR NOT has_table_privilege('app_user', 'public."Appointments"', 'INSERT')
        OR NOT has_table_privilege('app_user', 'public."PublicBookingQuotaEvents"', 'INSERT')
        OR NOT has_table_privilege('app_user', 'public."PublicAppointmentAccesses"', 'SELECT')
        OR NOT has_table_privilege('app_user', 'public."PublicAppointmentAccesses"', 'INSERT')
        OR NOT has_column_privilege('app_user', 'public."PublicAppointmentAccesses"', 'CreationProofHash', 'SELECT')
        OR NOT has_table_privilege('app_user', 'public."WhatsAppConsentChallenges"', 'UPDATE')
        OR NOT has_table_privilege('app_user', 'public."WhatsAppJobs"', 'INSERT')
        OR NOT has_table_privilege('app_user', 'public."IdentityEmailQuotas"', 'UPDATE')
        OR NOT has_table_privilege('app_user', 'public."AspNetUsers"', 'SELECT')
        OR NOT has_table_privilege('app_user', 'public."SubscriptionPayments"', 'SELECT')
        OR has_any_column_privilege('app_user', 'public."SubscriptionPayments"', 'INSERT')
        OR NOT has_table_privilege('app_user', 'public."AppointmentAudits"', 'SELECT')
        OR NOT has_table_privilege('app_user', 'public."AppointmentAudits"', 'INSERT')
        OR has_any_column_privilege('app_user', 'public."AppointmentAudits"', 'UPDATE')
        OR has_table_privilege('app_user', 'public."AppointmentAudits"', 'DELETE,TRUNCATE') THEN
        RAISE EXCEPTION 'Runtime schema or grants mismatch';
    END IF;

    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261119051909_StaffAccountPermissions') THEN
        PERFORM "PermissionTokenHash", "StaffPermissions" FROM public."StaffInvitations" WHERE FALSE;
        PERFORM "UserId", "Permissions" FROM public."StaffAccountPermissions" WHERE FALSE;
        PERFORM "Id", "StaffId", "ActorId", "Previous", "Current", "OccurredAt" FROM public."StaffPermissionAudits" WHERE FALSE;
        IF NOT has_table_privilege('app_user', 'public."StaffAccountPermissions"', 'SELECT')
            OR NOT has_table_privilege('app_user', 'public."StaffAccountPermissions"', 'INSERT')
            OR NOT has_table_privilege('app_user', 'public."StaffAccountPermissions"', 'UPDATE')
            OR has_table_privilege('app_user', 'public."StaffAccountPermissions"', 'DELETE,TRUNCATE')
            OR NOT has_table_privilege('app_user', 'public."StaffPermissionAudits"', 'SELECT')
            OR NOT has_table_privilege('app_user', 'public."StaffPermissionAudits"', 'INSERT')
            OR has_any_column_privilege('app_user', 'public."StaffPermissionAudits"', 'UPDATE')
            OR has_table_privilege('app_user', 'public."StaffPermissionAudits"', 'DELETE,TRUNCATE') THEN
            RAISE EXCEPTION 'Staff permission schema or grants mismatch';
        END IF;
    END IF;

    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261119234422_StaffAppointmentStatusAudit') AND
        (NOT has_table_privilege('app_user', 'public."AppointmentStatusCommands"', 'SELECT')
         OR NOT has_table_privilege('app_user', 'public."AppointmentStatusCommands"', 'INSERT')
         OR has_any_column_privilege('app_user', 'public."AppointmentStatusCommands"', 'UPDATE')
         OR has_table_privilege('app_user', 'public."AppointmentStatusCommands"', 'DELETE,TRUNCATE')
         OR NOT has_column_privilege('app_user', 'public."Appointments"', 'Version', 'UPDATE')
         OR NOT has_column_privilege('app_user', 'public."AppointmentTimeBlocks"', 'Status', 'UPDATE')) THEN
        RAISE EXCEPTION 'Staff appointment status grants mismatch';
    END IF;

    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261120005532_StaffAppointmentMoveAudit') THEN
        PERFORM "PreviousStaffMemberId", "PreviousStartsAt" FROM public."AppointmentMoveCommands" WHERE FALSE;
        IF NOT has_table_privilege('app_user', 'public."AppointmentMoveCommands"', 'SELECT')
            OR NOT has_table_privilege('app_user', 'public."AppointmentMoveCommands"', 'INSERT')
            OR has_any_column_privilege('app_user', 'public."AppointmentMoveCommands"', 'UPDATE')
            OR has_table_privilege('app_user', 'public."AppointmentMoveCommands"', 'DELETE,TRUNCATE')
            OR EXISTS (
                SELECT FROM unnest(ARRAY['StaffMemberId', 'StaffName', 'StartsAt', 'EndsAt', 'OccupiedStartsAt',
                                         'OccupiedEndsAt']) AS column_name
                WHERE NOT has_column_privilege('app_user', 'public."AppointmentTimeBlocks"', column_name, 'UPDATE')) THEN
            RAISE EXCEPTION 'Staff appointment move schema or grants mismatch';
        END IF;
    END IF;

    IF EXISTS (SELECT FROM public."__EFMigrationsHistory"
               WHERE "MigrationId" = '20261201203123_TenantServerSessions') THEN
        PERFORM "TenantId", "FamilyId", "SessionId", "Version" FROM public."TenantSessions" WHERE FALSE;
        IF has_table_privilege('app_user', 'public."TenantSessions"', 'TRUNCATE,TRIGGER,REFERENCES') OR
            (CASE WHEN 'app_user' ~ '^mt07_runtime_[0-9a-f]{32}$' THEN EXISTS (
                SELECT FROM unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE']) AS permission(name)
                WHERE NOT has_table_privilege('app_user', 'public."TenantSessions"', permission.name))
            ELSE has_table_privilege('app_user', 'public."TenantSessions"', 'SELECT,INSERT,UPDATE,DELETE') END) THEN
            RAISE EXCEPTION 'Tenant session grants mismatch';
        END IF;
    END IF;
END
$verify$;
