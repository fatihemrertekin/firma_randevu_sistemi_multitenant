-- Run with psql as the target MT07 migrator. Preview is the default.
\set ON_ERROR_STOP on
\if :{?apply}
\else
  \set apply false
\endif

BEGIN;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '15s';
SET LOCAL TIME ZONE 'UTC';
SELECT :'tenant'::uuid AS quota_tenant,
       'mt07_owner_' || replace(:'tenant'::uuid::text, '-', '') AS quota_owner
\gset
SET LOCAL ROLE :"quota_owner";
SELECT set_config('app.quota_maintenance_tenant', :'quota_tenant', true) AS quota_maintenance_tenant,
       set_config('app.quota_maintenance_expected_time', :'expected_utc'::timestamptz::text, true) AS quota_time,
       set_config('app.quota_maintenance_apply', :'apply'::boolean::text, true) AS quota_apply
\gset

DO $target$
DECLARE
    tenant uuid := current_setting('app.quota_maintenance_tenant')::uuid;
    suffix text := replace(tenant::text, '-', '');
BEGIN
    IF tenant = '00000000-0000-0000-0000-000000000000'::uuid OR
       session_user <> 'mt07_migrator_' || suffix OR
       current_user <> 'mt07_owner_' || suffix OR
       current_database() <> 'firma_randevu_mt_tenant_' || suffix OR NOT EXISTS (
           SELECT FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase = d.oid AND s.setrole = 0
           WHERE d.datname = current_database() AND d.datdba = current_user::regrole
               AND ARRAY(SELECT v FROM unnest(s.setconfig) v WHERE v LIKE 'app.tenant_id=%')
                   = ARRAY['app.tenant_id=' || tenant::text]
       ) THEN
        RAISE EXCEPTION 'Rezervasyon kotası bakım hedefi doğrulanamadı.';
    END IF;
END
$target$;

SELECT pg_advisory_xact_lock(710513);
DO $clock$
BEGIN
    IF abs(extract(epoch FROM clock_timestamp() - current_setting('app.quota_maintenance_expected_time')::timestamptz)) > 60
       OR EXISTS (SELECT FROM public."PublicBookingQuotaEvents" WHERE "OccurredAt" > clock_timestamp()) THEN
        RAISE EXCEPTION 'Rezervasyon kotası bakımında saat doğrulanamadı.';
    END IF;
END
$clock$;

WITH clock AS MATERIALIZED (
    SELECT clock_timestamp() AS now
), expired AS MATERIALIZED (
    SELECT "Id" FROM public."PublicBookingQuotaEvents", clock
    WHERE "OccurredAt" < LEAST(now - interval '48 hours', now - interval '15 minutes',
          date_trunc('day', now AT TIME ZONE 'Europe/Istanbul') AT TIME ZONE 'Europe/Istanbul')
    ORDER BY "OccurredAt", "Id"
    LIMIT 100
), removed AS (
    DELETE FROM public."PublicBookingQuotaEvents" AS row
    USING expired WHERE row."Id" = expired."Id" AND current_setting('app.quota_maintenance_apply')::boolean RETURNING 1
)
SELECT (SELECT count(*) FROM expired) AS eligible, (SELECT count(*) FROM removed) AS removed;

COMMIT;
