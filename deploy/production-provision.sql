\set ON_ERROR_STOP on
-- Initial empty dedicated DB only. Never reset passwords or alter an existing firm.
\getenv app_password APP_DB_PASSWORD
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
SET lock_timeout = '5s';
SET statement_timeout = '60s';
BEGIN;
CREATE ROLE migration_owner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE;
CREATE ROLE app_user LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';
REVOKE ALL ON DATABASE firma_randevu FROM PUBLIC;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
ALTER DATABASE firma_randevu OWNER TO migration_owner;
ALTER SCHEMA public OWNER TO migration_owner;
GRANT CONNECT ON DATABASE firma_randevu TO app_user;
GRANT USAGE ON SCHEMA public TO app_user;
CREATE EXTENSION IF NOT EXISTS btree_gist;
COMMIT;
