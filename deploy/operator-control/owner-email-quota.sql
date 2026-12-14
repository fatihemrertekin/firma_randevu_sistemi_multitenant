-- Apply after install.sql as operator_control_migrator with database_name and instance_id.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '30s';
SET LOCAL search_path = pg_catalog;
\ir check-target.sql

DO $target$
BEGIN
    IF current_database() <> 'firma_randevu_mt_platform' OR
        current_setting('control.expected_instance') NOT IN ('firma-randevu-production-platform', 'firma-randevu-mt-platform') OR
        to_regclass('control."ProductRoutingTargets"') IS NULL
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
