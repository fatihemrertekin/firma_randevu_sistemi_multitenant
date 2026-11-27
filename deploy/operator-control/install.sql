-- psql -X -v database_name=... -v instance_id=... -f install.sql
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '30s';
SET LOCAL search_path = pg_catalog;
SET LOCAL standard_conforming_strings = on;
\ir check-target.sql

DO $roles$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_roles r
        WHERE r.rolname = 'operator_control_user' AND r.rolcanlogin
            AND NOT (r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
            AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid)
            AND NOT has_database_privilege(r.oid, current_database(), 'CREATE')
            AND NOT has_schema_privilege(r.oid, 'public', 'CREATE')
            AND NOT has_table_privilege(r.oid, 'public."AspNetUsers"', 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
    ) THEN
        RAISE EXCEPTION 'Envanter çalışma rolü eksik veya yetkisi geniş.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'control') THEN
        CREATE SCHEMA control AUTHORIZATION operator_control_migrator;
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
    ) IS DISTINCT FROM ARRAY['20261123014844_InitialOperatorControl'] THEN
        RAISE EXCEPTION 'Control migration geçmişi beklenen sürümle uyuşmuyor.';
    END IF;
END
$history$;

REVOKE ALL ON SCHEMA control FROM PUBLIC, operator_control_user, operator_identity_user;
REVOKE ALL ON ALL TABLES IN SCHEMA control FROM PUBLIC, operator_control_user, operator_identity_user;
GRANT USAGE ON SCHEMA control TO operator_control_user;
GRANT SELECT ON control."Servers" TO operator_control_user;
GRANT SELECT, INSERT ON control."Installations" TO operator_control_user;
GRANT INSERT ON control."OperationAuditLogs" TO operator_control_user;
GRANT SELECT ("MigrationId") ON control."__EFMigrationsHistory" TO operator_control_user;
COMMIT;
