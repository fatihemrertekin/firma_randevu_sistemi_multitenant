-- psql -X -v database_name=... -v instance_id=... -v server_id=... -v code=...
--           -v display_name=... -v coolify_server_uuid=... -v management_reference=... -f bootstrap-server.sql
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '15s';
SET LOCAL search_path = pg_catalog;
\ir check-target.sql

SELECT set_config('control.server_id', :'server_id', true) AS server_id_guard,
       set_config('control.server_code', lower(btrim(:'code') COLLATE "C"), true) AS code_guard,
       set_config('control.server_name', btrim(:'display_name'), true) AS name_guard,
       set_config('control.coolify_server_uuid', :'coolify_server_uuid', true) AS coolify_guard,
       set_config('control.management_reference', :'management_reference', true) AS reference_guard
\gset

DO $bootstrap$
DECLARE
    server_id uuid := current_setting('control.server_id')::uuid;
    server_code text := current_setting('control.server_code');
    server_name text := current_setting('control.server_name');
    coolify_uuid text := current_setting('control.coolify_server_uuid');
    management_reference text := current_setting('control.management_reference');
BEGIN
    IF server_id = '00000000-0000-0000-0000-000000000000'::uuid THEN
        RAISE EXCEPTION 'Değişmez sunucu kimliği gerekli.';
    END IF;

    INSERT INTO control."Servers" (
        "Id", "Code", "DisplayName", "CoolifyServerUuid", "ManagementReference",
        "EnabledForProvisioning", "CreatedAt", "UpdatedAt", "Version"
    ) VALUES (
        server_id, server_code, server_name, coolify_uuid, management_reference,
        false, transaction_timestamp(), transaction_timestamp(), gen_random_uuid()
    ) ON CONFLICT ("Code") DO NOTHING;

    IF NOT EXISTS (
        SELECT 1 FROM control."Servers" WHERE "Id" = server_id AND "Code" = server_code
            AND "DisplayName" = server_name AND "CoolifyServerUuid" = coolify_uuid
            AND "ManagementReference" = management_reference
    ) THEN
        RAISE EXCEPTION 'Sunucu kodu farklı bir kayıt için kullanılıyor.';
    END IF;
END
$bootstrap$;
COMMIT;
