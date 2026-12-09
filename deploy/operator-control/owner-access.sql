BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path=pg_catalog;
DO $target$
BEGIN
    IF current_database() <> 'firma_randevu_mt_platform' OR NOT EXISTS (
        SELECT FROM pg_db_role_setting s WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database())
        AND s.setrole=0 AND 'app.platform_instance=firma-randevu-production-platform'=ANY(s.setconfig)
    ) OR to_regclass('control."LifecycleEvents"') IS NULL
      OR to_regclass('control."ProductRoutingBaseline"') IS NULL
    THEN RAISE EXCEPTION 'Production Owner access requires the lifecycle schema'; END IF;
END $target$;

CREATE OR REPLACE VIEW control."OwnerAccessTargets" WITH (security_barrier=true) AS
SELECT i."Id" AS "TenantId", i."Code" AS "Slug", i."ServerId", s."PostgresEndpointReference",
       i."DatabaseName", i."RuntimeSecretReference", i."ObservedSchemaVersion", i."RoutingRevision",
       r."ProvisioningOperation", i."Status" = 'Active' AS "Recovery"
FROM control."Installations" i JOIN control."Servers" s ON s."Id"=i."ServerId"
JOIN LATERAL (
    SELECT p."ProvisioningOperation" FROM control."ProductRoutingTargets" p
    WHERE i."Status"='Active' AND p."TenantId"=i."Id"
    UNION ALL
    SELECT a."CorrelationId"::uuid FROM control."OperationAuditLogs" a
    WHERE i."Status"='Provisioning' AND a."InstallationId"=i."Id" AND a."Operation"='MT09BProgress'
      AND a."Outcome"='Prepared' AND s."EnabledForProvisioning"
) r ON true
WHERE s."PostgresEndpointReference"='mt-production' AND i."RoutingMode"='CentralPath'
    AND i."DatabaseName"='firma_randevu_mt_tenant_'||replace(i."Id"::text,'-','')
    AND i."RuntimeSecretReference"='mt07-'||replace(i."Id"::text,'-','');
REVOKE ALL ON control."OwnerAccessTargets" FROM PUBLIC;
GRANT SELECT ON control."OwnerAccessTargets" TO operator_control_router,operator_control_user;
CREATE OR REPLACE VIEW control."OwnerRecoveryApprovals" WITH (security_barrier=true) AS
SELECT "InstallationId","OperatorId","CorrelationId","OccurredAt" FROM control."OperationAuditLogs"
WHERE "Operation"::text='MT09EOwner' AND "Outcome"::text='Recover';
REVOKE ALL ON control."OwnerRecoveryApprovals" FROM PUBLIC,operator_control_router;
GRANT SELECT ON control."OwnerRecoveryApprovals" TO operator_control_user;
COMMIT;
