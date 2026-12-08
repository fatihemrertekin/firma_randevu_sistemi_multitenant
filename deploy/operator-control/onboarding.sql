-- Apply as the platform owner through the guarded production operations entry point.
BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path=pg_catalog;
DO $target$
BEGIN
    IF current_database() <> 'firma_randevu_mt_platform' OR NOT EXISTS (
        SELECT FROM pg_db_role_setting s WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database())
        AND s.setrole=0 AND 'app.platform_instance=firma-randevu-production-platform'=ANY(s.setconfig)
    ) THEN RAISE EXCEPTION 'Production onboarding platform target required'; END IF;
END $target$;
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Onboarding_RequestOperation"
    ON control."OperationAuditLogs" ("CorrelationId")
    WHERE "Operation"='MT09BRequest' AND "Outcome"='Provision';
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Onboarding_InstallationRequest"
    ON control."OperationAuditLogs" ("InstallationId","Outcome")
    WHERE "Operation"='MT09BRequest';
CREATE OR REPLACE VIEW control."OnboardingHistory" WITH (security_barrier=true) AS
    SELECT "Id","InstallationId","OperatorId","Outcome","OccurredAt","CorrelationId"
    FROM control."OperationAuditLogs"
    WHERE "Operation"::text = 'MT09BRequest' OR "Operation"::text = 'MT09BProgress';
REVOKE ALL ON control."OnboardingHistory" FROM PUBLIC,operator_control_router;
GRANT SELECT ON control."OnboardingHistory" TO operator_control_user;
GRANT SELECT ON control."ProductRoutingTargets" TO operator_control_user;
CREATE OR REPLACE FUNCTION control.require_trusted_onboarding() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog AS $gate$
BEGIN
    IF (NEW."Operation"='MT09BProgress' AND current_user <> 'operator_control_owner') OR
       (NEW."Operation"='MT09BRequest' AND (NEW."Outcome" NOT IN ('Provision','Activate') OR
        NEW."OperatorId"='00000000-0000-0000-0000-000000000000' OR
        NEW."CorrelationId" COLLATE "C" !~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'))
    THEN RAISE EXCEPTION 'Onboarding audit denied' USING ERRCODE='42501'; END IF;
    RETURN NEW;
END $gate$;
REVOKE ALL ON FUNCTION control.require_trusted_onboarding() FROM PUBLIC;
CREATE OR REPLACE TRIGGER "TR_OperationAuditLogs_Onboarding"
    BEFORE INSERT OR UPDATE ON control."OperationAuditLogs"
    FOR EACH ROW EXECUTE FUNCTION control.require_trusted_onboarding();
COMMIT;
