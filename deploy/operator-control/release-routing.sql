BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path=pg_catalog;
DO $target$
BEGIN
    IF current_database() <> 'firma_randevu_mt_platform' OR NOT EXISTS (
        SELECT FROM pg_db_role_setting s WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database())
        AND s.setrole=0 AND 'app.platform_instance=firma-randevu-production-platform'=ANY(s.setconfig)
    ) OR to_regclass('control."OwnerAccessTargets"') IS NULL
    THEN RAISE EXCEPTION 'Production release routing prerequisites missing'; END IF;
END $target$;

-- A migration restores the commercial suspension without creating a new operator action.
CREATE OR REPLACE VIEW control."SuspendedFinanceTargets" WITH (security_barrier=true) AS
SELECT i."Id" AS "TenantId", e."ProvisioningOperation"
FROM control."Installations" i
JOIN LATERAL (SELECT l."Outcome",l."ProvisioningOperation",l."Revision"
    FROM control."LifecycleEvents" l WHERE l."InstallationId"=i."Id" ORDER BY l."Revision" DESC LIMIT 1) e ON true
WHERE i."Status"='Suspended' AND e."Outcome"='Suspended'
    AND (e."Revision"=i."RoutingRevision" OR EXISTS (
        SELECT FROM control."OperationAuditLogs" f JOIN control."OperationAuditLogs" m
            ON m."InstallationId"=f."InstallationId" AND m."Operation"=f."Operation"
            AND m."CorrelationId"=f."CorrelationId" AND m."Outcome"='Maintenance'
        WHERE f."InstallationId"=i."Id" AND f."Operation"='MT08BMigration' AND f."Outcome"='Finalized'
            AND f."ProofRevision"=i."RoutingRevision" AND m."ProofRevision" > e."Revision"));
GRANT SELECT ON control."SuspendedFinanceTargets" TO operator_control_user;
COMMIT;
