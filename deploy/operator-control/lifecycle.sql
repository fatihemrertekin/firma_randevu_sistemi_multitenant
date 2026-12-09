BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path=pg_catalog;
DO $target$
BEGIN
    IF current_database() <> 'firma_randevu_mt_platform' OR NOT EXISTS (
        SELECT FROM pg_db_role_setting s WHERE s.setdatabase=(SELECT oid FROM pg_database WHERE datname=current_database())
        AND s.setrole=0 AND 'app.platform_instance=firma-randevu-production-platform'=ANY(s.setconfig)
    ) THEN RAISE EXCEPTION 'Production lifecycle platform target required'; END IF;
    IF to_regclass('control."ProductRoutingBaseline"') IS NULL THEN
        ALTER VIEW control."ProductRoutingTargets" RENAME TO "ProductRoutingBaseline";
    END IF;
END $target$;

-- Keep the installed onboarding view stable through PostgreSQL dump/restore deparsing.
CREATE OR REPLACE VIEW control."OnboardingHistory" WITH (security_barrier=true) AS
    SELECT "Id","InstallationId","OperatorId","Outcome","OccurredAt","CorrelationId"
    FROM control."OperationAuditLogs"
    WHERE "Operation"::text = 'MT09BRequest' OR "Operation"::text = 'MT09BProgress';
REVOKE ALL ON control."OnboardingHistory" FROM PUBLIC,operator_control_router;
GRANT SELECT ON control."OnboardingHistory" TO operator_control_user;

CREATE TABLE IF NOT EXISTS control."LifecycleEvents" (
    "OperationId" uuid PRIMARY KEY,
    "InstallationId" uuid NOT NULL REFERENCES control."Installations"("Id"),
    "OperatorId" uuid NOT NULL,
    "Outcome" text NOT NULL CHECK ("Outcome" IN ('Suspended','Reactivated')),
    "Reason" text NOT NULL CHECK (length("Reason") BETWEEN 1 AND 300),
    "OccurredAt" timestamptz NOT NULL,
    "PreviousVersion" uuid NOT NULL,
    "Revision" bigint NOT NULL CHECK ("Revision" > 0),
    "ProvisioningOperation" uuid NOT NULL,
    UNIQUE ("InstallationId","Revision")
);
REVOKE ALL ON control."LifecycleEvents" FROM PUBLIC,operator_control_router,operator_control_user;
GRANT SELECT ("OperationId","InstallationId","OperatorId","Outcome","Reason","OccurredAt")
    ON control."LifecycleEvents" TO operator_control_user;

CREATE OR REPLACE VIEW control."ProductRoutingTargets" WITH (security_barrier=true) AS
SELECT r."TenantId", COALESCE(b."ProvisioningOperation", resumed."ProvisioningOperation") AS "ProvisioningOperation",
       COALESCE(epoch."Revision",0) AS "SessionEpoch"
FROM control."RoutingTargets" r
LEFT JOIN control."ProductRoutingBaseline" b USING ("TenantId")
LEFT JOIN control."LifecycleEvents" resumed ON resumed."InstallationId"=r."TenantId"
    AND resumed."Revision"=r."RoutingRevision" AND resumed."Outcome"='Reactivated'
LEFT JOIN LATERAL (SELECT max(e."Revision") AS "Revision" FROM control."LifecycleEvents" e
    WHERE e."InstallationId"=r."TenantId" AND e."Outcome"='Reactivated') epoch ON true
WHERE b."ProvisioningOperation" IS NOT NULL OR resumed."ProvisioningOperation" IS NOT NULL;
GRANT SELECT ON control."ProductRoutingTargets" TO operator_control_router,operator_control_user;

CREATE OR REPLACE VIEW control."SuspendedFinanceTargets" WITH (security_barrier=true) AS
SELECT i."Id" AS "TenantId", e."ProvisioningOperation"
FROM control."Installations" i JOIN control."LifecycleEvents" e ON e."InstallationId"=i."Id"
WHERE i."Status"='Suspended' AND e."Outcome"='Suspended' AND e."Revision"=i."RoutingRevision";
GRANT SELECT ON control."SuspendedFinanceTargets" TO operator_control_user;

CREATE OR REPLACE FUNCTION control.move_business_lifecycle(tenant uuid, actor uuid, operation uuid, expected uuid,
    outcome text, reason text) RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $body$
DECLARE
    prior control."LifecycleEvents";
    provisioning uuid;
    revision bigint;
BEGIN
    IF tenant IS NULL OR actor IS NULL OR operation IS NULL OR expected IS NULL OR outcome IS NULL OR reason IS NULL
        OR '00000000-0000-0000-0000-000000000000'::uuid IN (tenant,actor,operation,expected)
        OR outcome NOT IN ('Suspended','Reactivated') OR length(reason) NOT BETWEEN 1 AND 300
        OR btrim(reason) <> reason OR reason ~ '[[:cntrl:]]' THEN RETURN false; END IF;
    PERFORM pg_advisory_xact_lock(70407,1);
    SELECT * INTO prior FROM control."LifecycleEvents" WHERE "OperationId"=operation;
    IF FOUND THEN
        RETURN prior."InstallationId"=tenant AND prior."OperatorId"=actor AND prior."PreviousVersion"=expected
            AND prior."Outcome"=outcome AND prior."Reason"=reason;
    END IF;
    IF outcome='Suspended' THEN
        SELECT "ProvisioningOperation" INTO STRICT provisioning FROM control."ProductRoutingTargets" WHERE "TenantId"=tenant;
    ELSE
        SELECT "ProvisioningOperation" INTO STRICT provisioning FROM control."SuspendedFinanceTargets" WHERE "TenantId"=tenant;
    END IF;
    UPDATE control."Installations" i
    SET "Status"=CASE WHEN outcome='Suspended' THEN 'Suspended' ELSE 'Active' END,
        "Version"=gen_random_uuid(), "UpdatedAt"=clock_timestamp()
    FROM control."Servers" s
    WHERE i."Id"=tenant AND i."Version"=expected AND i."ServerId"=s."Id"
        AND i."Status"=CASE WHEN outcome='Suspended' THEN 'Active' ELSE 'Suspended' END
        AND i."RoutingMode"='CentralPath' AND s."PostgresEndpointReference"='mt-production'
        AND i."DatabaseName"='firma_randevu_mt_tenant_'||replace(tenant::text,'-','')
        AND i."RuntimeSecretReference"='mt07-'||replace(tenant::text,'-','')
    RETURNING i."RoutingRevision" INTO revision;
    IF NOT FOUND THEN RETURN false; END IF;
    INSERT INTO control."LifecycleEvents" VALUES
        (operation,tenant,actor,outcome,reason,clock_timestamp(),expected,revision,provisioning);
    RETURN true;
EXCEPTION WHEN no_data_found THEN RETURN false;
END $body$;
REVOKE ALL ON FUNCTION control.move_business_lifecycle(uuid,uuid,uuid,uuid,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION control.move_business_lifecycle(uuid,uuid,uuid,uuid,text,text) TO operator_control_user;
COMMIT;
