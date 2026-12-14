-- MT12-C supplemental SQL. The release runner validates the exact profile before entering this transaction.
BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path = pg_catalog;
SELECT pg_advisory_xact_lock(70407, 1);

DO $target$
BEGIN
    IF session_user <> 'operator_control_migrator' OR current_user <> 'operator_control_owner' OR
        current_database() <> 'firma_randevu_mt_platform' OR NOT EXISTS (
            SELECT FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
            WHERE d.datname=current_database() AND d.datdba='operator_control_owner'::regrole
              AND ARRAY(SELECT v FROM unnest(s.setconfig) v WHERE v LIKE 'app.%') IN (
                  ARRAY['app.platform_instance=firma-randevu-production-platform'],
                  ARRAY['app.platform_instance=firma-randevu-mt-platform'])
        ) OR NOT EXISTS (
            SELECT FROM pg_namespace WHERE nspname='control' AND nspowner='operator_control_owner'::regrole
        ) OR to_regclass('control."ProductRoutingTargets"') IS NULL OR
        (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C") FROM control."__EFMigrationsHistory")
            IS DISTINCT FROM ARRAY['20261123014844_InitialOperatorControl','20261127135741_PlatformRoutingInventory',
                                   '20261127161141_CentralTenantRoutes','20261129204000_TenantProductReadiness']
    THEN RAISE EXCEPTION 'Owner e-posta kotası doğrulanmış ürün platformu gerektirir.'; END IF;
END $target$;

CREATE TABLE IF NOT EXISTS control."OwnerSmtpDailyAttempts" (
    "UtcDay" date PRIMARY KEY,
    "Attempts" integer NOT NULL CHECK ("Attempts" BETWEEN 1 AND 100)
);

-- A conservative shared allowance for the one Gmail account. Every SMTP attempt spends one unit.
CREATE OR REPLACE FUNCTION control.reserve_owner_smtp_attempt() RETURNS boolean
LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog AS $quota$
    WITH reserved AS (
        INSERT INTO control."OwnerSmtpDailyAttempts" AS quota ("UtcDay", "Attempts")
        VALUES ((clock_timestamp() AT TIME ZONE 'UTC')::date, 1)
        ON CONFLICT ("UtcDay") DO UPDATE SET "Attempts" = quota."Attempts" + 1
        WHERE quota."Attempts" < 100
        RETURNING 1
    )
    SELECT EXISTS (SELECT FROM reserved);
$quota$;

REVOKE ALL ON control."OwnerSmtpDailyAttempts" FROM PUBLIC, operator_control_user, operator_control_router;
REVOKE ALL ON FUNCTION control.reserve_owner_smtp_attempt() FROM PUBLIC, operator_control_user, operator_control_router;
GRANT EXECUTE ON FUNCTION control.reserve_owner_smtp_attempt() TO operator_control_router;
COMMIT;
