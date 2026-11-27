-- Run only through Initialize-LocalOperator.ps1 against the verified MT Compose database.
\set ON_ERROR_STOP on
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
SET lock_timeout = '5s';
SET statement_timeout = '30s';
SELECT pg_advisory_lock(70111, 0);

DO $target$
BEGIN
    IF current_user <> 'postgres' OR current_database() <> 'firma_randevu_mt'
        OR NOT EXISTS (
            SELECT 1 FROM pg_db_role_setting s JOIN pg_database d ON d.oid = s.setdatabase
            WHERE d.datname = current_database() AND s.setrole = 0
                AND 'app.mt_local=firma-randevu-mt-local' = ANY(s.setconfig)
        )
    THEN
        RAISE EXCEPTION 'MT local cluster identity does not match.';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_database WHERE datname = 'firma_randevu_mt_platform') THEN
        IF NOT EXISTS (
            SELECT 1 FROM pg_database d JOIN pg_roles r ON r.oid = d.datdba
            JOIN pg_db_role_setting s ON s.setdatabase = d.oid AND s.setrole = 0
            WHERE d.datname = 'firma_randevu_mt_platform' AND r.rolname = 'operator_control_owner'
                AND NOT r.rolcanlogin AND 'app.platform_instance=firma-randevu-mt-platform' = ANY(s.setconfig)
                AND NOT EXISTS (SELECT 1 FROM unnest(s.setconfig) v WHERE v LIKE 'app.operator_identity=%'
                    OR v LIKE 'app.subscription_instance=%' OR v LIKE 'app.mt_local=%')
        ) THEN
            RAISE EXCEPTION 'Existing platform database is not owned by this installation.';
        END IF;
    ELSIF EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN (
        'operator_control_owner', 'operator_control_migrator', 'operator_control_user', 'operator_control_router'
    )) THEN
        RAISE EXCEPTION 'Platform roles exist without an owned platform database.';
    END IF;
END
$target$;

SELECT NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'firma_randevu_mt_platform') AS create_platform
\gset
\if :create_platform
BEGIN;
CREATE ROLE operator_control_owner NOLOGIN NOINHERIT;
CREATE ROLE operator_control_migrator LOGIN NOINHERIT;
GRANT operator_control_owner TO operator_control_migrator WITH INHERIT FALSE, SET TRUE;
CREATE ROLE operator_control_user LOGIN NOINHERIT PASSWORD :'operator_password';
CREATE ROLE operator_control_router LOGIN NOINHERIT PASSWORD :'router_password';
COMMIT;
CREATE DATABASE firma_randevu_mt_platform OWNER operator_control_owner TEMPLATE template0;
BEGIN;
ALTER DATABASE firma_randevu_mt_platform SET app.platform_instance = 'firma-randevu-mt-platform';
REVOKE ALL ON DATABASE firma_randevu_mt_platform FROM PUBLIC;
GRANT CONNECT ON DATABASE firma_randevu_mt_platform TO
    operator_control_migrator, operator_control_user, operator_control_router;
REVOKE CONNECT, TEMP ON DATABASE firma_randevu_mt FROM PUBLIC;
DO $tenant_acl$
BEGIN
    IF NOT has_database_privilege('app_user', current_database(), 'CONNECT')
        OR NOT has_database_privilege('subscription_operator', current_database(), 'CONNECT')
        OR has_database_privilege('operator_control_router', current_database(), 'CONNECT')
    THEN
        RAISE EXCEPTION 'MT tenant connection privileges do not match.';
    END IF;
END
$tenant_acl$;
COMMIT;
\endif

BEGIN;
REVOKE CONNECT, TEMP ON DATABASE postgres, template1 FROM PUBLIC;
DO $verify$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_database
        WHERE datallowconn AND datname <> 'firma_randevu_mt_platform'
            AND (has_database_privilege('operator_control_router', oid, 'CONNECT')
                OR has_database_privilege('operator_control_user', oid, 'CONNECT'))
    )
        OR has_database_privilege('app_user', 'firma_randevu_mt_platform', 'CONNECT')
        OR has_database_privilege('subscription_operator', 'firma_randevu_mt_platform', 'CONNECT')
    THEN
        RAISE EXCEPTION 'MT platform and tenant grants are not isolated.';
    END IF;
END
$verify$;
COMMIT;
