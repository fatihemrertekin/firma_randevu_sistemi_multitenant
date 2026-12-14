-- psql -X -v database_name=... -v instance_id=... -f install.sql
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '30s';
SET LOCAL search_path = pg_catalog;
SET LOCAL standard_conforming_strings = on;
\ir check-target.sql
SELECT pg_advisory_xact_lock(70407, 1);

DO $roles$
BEGIN
    IF (SELECT count(*) FROM pg_roles r
        WHERE r.rolname IN ('operator_control_user', 'operator_control_router') AND r.rolcanlogin
            AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
            AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
            AND NOT has_database_privilege(r.oid, current_database(), 'CREATE,TEMP')
            AND has_database_privilege(r.oid, current_database(), 'CONNECT')
            AND NOT has_schema_privilege(r.oid, 'public', 'CREATE')
    ) <> 2 THEN
        RAISE EXCEPTION 'Envanter çalışma rolü eksik veya yetkisi geniş.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'control') THEN
        CREATE SCHEMA control AUTHORIZATION operator_control_owner;
    ELSIF NOT EXISTS (
        SELECT 1 FROM pg_namespace WHERE nspname = 'control' AND nspowner = (SELECT oid FROM pg_roles WHERE rolname = current_user)
    ) THEN
        RAISE EXCEPTION 'Control şema sahibi uyuşmuyor.';
    END IF;
END
$roles$;

\ir migrations.sql

DO $history$
BEGIN
    IF (
        SELECT array_agg("MigrationId"::text ORDER BY "MigrationId")
        FROM control."__EFMigrationsHistory"
    ) IS DISTINCT FROM ARRAY['20261123014844_InitialOperatorControl','20261127135741_PlatformRoutingInventory',
                             '20261127161141_CentralTenantRoutes','20261129204000_TenantProductReadiness'] THEN
        RAISE EXCEPTION 'Control migration geçmişi beklenen sürümle uyuşmuyor.';
    END IF;
END
$history$;

CREATE OR REPLACE FUNCTION control.require_operator_draft() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog AS $draft$
BEGIN
    IF current_user = 'operator_control_user' AND (
        NEW."Status" <> 'Draft' OR NEW."RoutingMode" <> 'Domain' OR NEW."DomainVerified" OR NEW."RoutingRevision" <> 0 OR
        NEW."DatabaseName" IS NOT NULL OR NEW."RuntimeSecretReference" IS NOT NULL OR
        NEW."ObservedSchemaVersion" IS NOT NULL
    ) THEN
        RAISE EXCEPTION 'Platform runtime may only insert unroutable drafts.' USING ERRCODE = '42501';
    END IF;
    RETURN NEW;
END;
$draft$;
CREATE OR REPLACE TRIGGER "TR_Installations_OperatorDraft" BEFORE INSERT ON control."Installations"
    FOR EACH ROW EXECUTE FUNCTION control.require_operator_draft();

REVOKE ALL ON SCHEMA control FROM PUBLIC, operator_control_user, operator_control_router;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON ALL TABLES IN SCHEMA control FROM PUBLIC, operator_control_user, operator_control_router;
REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA control FROM PUBLIC, operator_control_user, operator_control_router;
ALTER DEFAULT PRIVILEGES IN SCHEMA control REVOKE ALL ON TABLES FROM PUBLIC;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
GRANT USAGE ON SCHEMA control TO operator_control_user, operator_control_router;
GRANT SELECT ON control."Servers" TO operator_control_user;
GRANT SELECT, INSERT ON control."Installations" TO operator_control_user;
GRANT INSERT ON control."OperationAuditLogs" TO operator_control_user;
GRANT SELECT ("MigrationId") ON control."__EFMigrationsHistory" TO operator_control_user;
GRANT SELECT ("MigrationId") ON control."__EFMigrationsHistory" TO operator_control_router;
GRANT SELECT ON control."RoutingTargets" TO operator_control_router;
GRANT SELECT ON control."ProductRoutingTargets" TO operator_control_router;

-- Preserve the already installed quota contract when the base grants are reapplied.
DO $quota_acl$
DECLARE
    quota regprocedure := to_regprocedure('control.reserve_owner_smtp_attempt()');
    counter regclass := to_regclass('control."OwnerSmtpDailyAttempts"');
BEGIN
    IF quota IS NULL AND counter IS NULL THEN RETURN; END IF;
    IF NOT EXISTS (SELECT FROM pg_class WHERE oid=counter AND relkind='r' AND relowner=current_user::regrole)
       OR NOT EXISTS (SELECT FROM pg_proc WHERE oid=quota AND proowner=current_user::regrole
            AND prosecdef AND prorettype='boolean'::regtype AND proconfig=ARRAY['search_path=pg_catalog'])
    THEN RAISE EXCEPTION 'Owner e-posta kota nesnesi doğrulanamadı.'; END IF;
    GRANT EXECUTE ON FUNCTION control.reserve_owner_smtp_attempt() TO operator_control_router;
END $quota_acl$;
COMMIT;
