-- FIR-59: yalnız izole MT platform provası. Üretim release paketine dahil edilmez.
BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path = pg_catalog;
DO $target$
BEGIN
    IF session_user <> 'operator_control_migrator'
        OR current_database() <> 'firma_randevu_mt_platform'
        OR NOT EXISTS (
            SELECT FROM pg_database d JOIN pg_db_role_setting s ON s.setdatabase=d.oid AND s.setrole=0
            WHERE d.datname=current_database() AND d.datdba=current_user::regrole
              AND shobj_description(d.oid,'pg_database')='fir59-synthetic-local-fixture'
              AND ARRAY(SELECT v FROM unnest(s.setconfig) v WHERE v LIKE 'app.%') =
                  ARRAY['app.platform_instance=firma-randevu-mt-platform']
        )
        OR (SELECT nspowner FROM pg_namespace WHERE nspname='control') IS DISTINCT FROM current_user::regrole
        OR (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C") FROM control."__EFMigrationsHistory")
            IS DISTINCT FROM ARRAY['20261123014844_InitialOperatorControl','20261127135741_PlatformRoutingInventory',
                                  '20261127161141_CentralTenantRoutes','20261129204000_TenantProductReadiness']
    THEN RAISE EXCEPTION 'Sentetik WhatsApp için doğrulanmış yerel platform gerekli.'; END IF;
END $target$;

CREATE TABLE IF NOT EXISTS control."CentralWhatsAppPolicy" (
    "Id" integer PRIMARY KEY CHECK ("Id"=1),
    "Enabled" boolean NOT NULL DEFAULT false,
    "ResumeAfter" timestamptz,
    "DailyLimit" integer NOT NULL CHECK ("DailyLimit">0),
    "MonthlyBudget" numeric(16,4) NOT NULL CHECK ("MonthlyBudget">0),
    "RateVersion" text NOT NULL CHECK (length("RateVersion") BETWEEN 1 AND 64),
    "OtpCost" numeric(12,4) NOT NULL CHECK ("OtpCost">0),
    "UtilityCost" numeric(12,4) NOT NULL CHECK ("UtilityCost">0)
);

CREATE TABLE IF NOT EXISTS control."CentralWhatsAppTenantLimits" (
    "TenantId" uuid PRIMARY KEY,
    "DailyLimit" integer NOT NULL CHECK ("DailyLimit">0),
    "MonthlyBudget" numeric(16,4) NOT NULL CHECK ("MonthlyBudget">0)
);

CREATE TABLE IF NOT EXISTS control."CentralWhatsAppDispatches" (
    "TenantId" uuid NOT NULL,
    "JobId" uuid NOT NULL,
    "ReceiptId" uuid NOT NULL DEFAULT gen_random_uuid() UNIQUE,
    "Purpose" text NOT NULL,
    "ReservedAt" timestamptz NOT NULL,
    "RateVersion" text NOT NULL,
    "Cost" numeric(12,4) NOT NULL CHECK ("Cost">0),
    "StartedAt" timestamptz,
    "ProviderHash" text UNIQUE CHECK ("ProviderHash" ~ '^[0-9A-F]{64}$'),
    "Status" integer NOT NULL DEFAULT 0 CHECK ("Status" BETWEEN 0 AND 4),
    "Abandoned" boolean NOT NULL DEFAULT false,
    PRIMARY KEY ("TenantId","JobId")
);
ALTER TABLE control."CentralWhatsAppDispatches" DROP CONSTRAINT IF EXISTS "CentralWhatsAppDispatches_Purpose_check";
ALTER TABLE control."CentralWhatsAppDispatches" ADD CONSTRAINT "CentralWhatsAppDispatches_Purpose_check"
    CHECK ("Purpose" IN ('Otp','Reminder24h','Reminder2h','Confirmation','Cancellation','Pending','Rescheduled'));
CREATE INDEX IF NOT EXISTS "IX_CentralWhatsAppDispatches_ReservedAt"
    ON control."CentralWhatsAppDispatches" ("ReservedAt");

CREATE OR REPLACE FUNCTION control.reserve_central_whatsapp(tenant uuid, job uuid, purpose text) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $reserve$
DECLARE
    policy control."CentralWhatsAppPolicy"%ROWTYPE;
    limits control."CentralWhatsAppTenantLimits"%ROWTYPE;
    existing control."CentralWhatsAppDispatches"%ROWTYPE;
    now_utc timestamptz;
    day_start timestamptz;
    month_start timestamptz;
    cost numeric(12,4);
    receipt uuid;
BEGIN
    -- The policy row serializes tenant and shared limits across all workers.
    SELECT * INTO policy FROM control."CentralWhatsAppPolicy" WHERE "Id"=1 FOR UPDATE;
    now_utc := clock_timestamp();
    SELECT * INTO limits FROM control."CentralWhatsAppTenantLimits" WHERE "TenantId"=tenant;
    IF policy."Enabled" IS DISTINCT FROM true OR policy."ResumeAfter">now_utc OR limits."TenantId" IS NULL
        OR job IS NULL OR job='00000000-0000-0000-0000-000000000000' OR purpose IS NULL
        OR purpose NOT IN ('Otp','Reminder24h','Reminder2h','Confirmation','Cancellation','Pending','Rescheduled') THEN RETURN NULL; END IF;
    day_start := date_trunc('day',now_utc,'UTC');
    month_start := date_trunc('month',now_utc,'UTC');
    SELECT * INTO existing FROM control."CentralWhatsAppDispatches" WHERE "TenantId"=tenant AND "JobId"=job;
    IF FOUND THEN
        IF existing."Purpose"=purpose AND existing."ReservedAt">=day_start
            AND NOT existing."Abandoned" THEN RETURN existing."ReceiptId"; END IF;
        RETURN NULL;
    END IF;
    cost := CASE WHEN purpose='Otp' THEN policy."OtpCost" ELSE policy."UtilityCost" END;
    IF (SELECT count(*) FROM control."CentralWhatsAppDispatches" WHERE "ReservedAt">=day_start) >= policy."DailyLimit"
        OR (SELECT count(*) FROM control."CentralWhatsAppDispatches" WHERE "ReservedAt">=day_start AND "TenantId"=tenant) >= limits."DailyLimit"
        OR (SELECT coalesce(sum("Cost"),0) FROM control."CentralWhatsAppDispatches" WHERE "ReservedAt">=month_start) + cost > policy."MonthlyBudget"
        OR (SELECT coalesce(sum("Cost"),0) FROM control."CentralWhatsAppDispatches" WHERE "ReservedAt">=month_start AND "TenantId"=tenant) + cost > limits."MonthlyBudget"
    THEN RETURN NULL; END IF;
    INSERT INTO control."CentralWhatsAppDispatches" ("TenantId","JobId","Purpose","ReservedAt","RateVersion","Cost")
        VALUES (tenant,job,purpose,now_utc,policy."RateVersion",cost) RETURNING "ReceiptId" INTO receipt;
    RETURN receipt;
END $reserve$;

CREATE OR REPLACE FUNCTION control.start_central_whatsapp(tenant uuid, receipt uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $start$
DECLARE policy control."CentralWhatsAppPolicy"%ROWTYPE; now_utc timestamptz;
BEGIN
    SELECT * INTO policy FROM control."CentralWhatsAppPolicy" WHERE "Id"=1 FOR UPDATE;
    now_utc := clock_timestamp();
    IF policy."Enabled" IS DISTINCT FROM true OR policy."ResumeAfter">now_utc OR NOT EXISTS (
        SELECT FROM control."CentralWhatsAppTenantLimits" WHERE "TenantId"=tenant) THEN RETURN false; END IF;
    UPDATE control."CentralWhatsAppDispatches" SET "StartedAt"=now_utc
        WHERE "TenantId"=tenant AND "ReceiptId"=receipt AND NOT "Abandoned" AND "StartedAt" IS NULL
          AND "ReservedAt">=date_trunc('day',now_utc,'UTC') AND "RateVersion"=policy."RateVersion"
          AND "Cost"=CASE WHEN "Purpose"='Otp' THEN policy."OtpCost" ELSE policy."UtilityCost" END;
    RETURN FOUND;
END $start$;

CREATE OR REPLACE FUNCTION control.abandon_central_whatsapp(tenant uuid, receipt uuid) RETURNS boolean
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog AS $abandon$
    WITH abandoned AS (
        UPDATE control."CentralWhatsAppDispatches" SET "Abandoned"=true
        WHERE "TenantId"=tenant AND "ReceiptId"=receipt AND "StartedAt" IS NULL RETURNING 1
    ) SELECT EXISTS (SELECT FROM abandoned);
$abandon$;

CREATE OR REPLACE FUNCTION control.record_central_whatsapp(receipt uuid, provider_hash text, incoming integer, occurred timestamptz)
RETURNS TABLE(tenant_id uuid, job_id uuid, purpose text, status integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $record$
BEGIN
    IF provider_hash IS NULL OR provider_hash !~ '^[0-9A-F]{64}$' OR incoming IS NULL OR incoming NOT BETWEEN 1 AND 4
        OR occurred IS NULL OR occurred>clock_timestamp()+interval '5 minutes'
        OR NOT EXISTS (SELECT FROM control."CentralWhatsAppPolicy" WHERE "Id"=1 AND
            ("ResumeAfter" IS NULL OR "ResumeAfter"<=clock_timestamp())) THEN RETURN; END IF;
    RETURN QUERY UPDATE control."CentralWhatsAppDispatches" d
        SET "ProviderHash"=provider_hash, "Status"=greatest(d."Status",incoming)
        WHERE d."ReceiptId"=receipt AND d."StartedAt" IS NOT NULL
          AND occurred>=date_trunc('second',d."StartedAt")
          AND (d."ProviderHash" IS NULL OR d."ProviderHash"=provider_hash)
        RETURNING d."TenantId", d."JobId", d."Purpose", d."Status";
EXCEPTION WHEN unique_violation THEN RETURN;
END $record$;

CREATE OR REPLACE FUNCTION control.quarantine_restored_central_whatsapp() RETURNS void
LANGUAGE sql SET search_path=pg_catalog AS $restore$
    UPDATE control."CentralWhatsAppPolicy" SET "Enabled"=false,
        "ResumeAfter"=greatest("ResumeAfter",(date_trunc('month',clock_timestamp() AT TIME ZONE 'UTC')
            + interval '1 month') AT TIME ZONE 'UTC');
    UPDATE control."CentralWhatsAppDispatches" SET "Abandoned"=true WHERE "StartedAt" IS NULL;
$restore$;

REVOKE ALL ON control."CentralWhatsAppPolicy", control."CentralWhatsAppTenantLimits",
    control."CentralWhatsAppDispatches" FROM PUBLIC, operator_control_user, operator_control_router;
REVOKE ALL ON FUNCTION control.reserve_central_whatsapp(uuid,uuid,text), control.start_central_whatsapp(uuid,uuid),
    control.abandon_central_whatsapp(uuid,uuid), control.record_central_whatsapp(uuid,text,integer,timestamptz),
    control.quarantine_restored_central_whatsapp() FROM PUBLIC, operator_control_user, operator_control_router;
GRANT EXECUTE ON FUNCTION control.reserve_central_whatsapp(uuid,uuid,text), control.start_central_whatsapp(uuid,uuid),
    control.abandon_central_whatsapp(uuid,uuid), control.record_central_whatsapp(uuid,text,integer,timestamptz)
    TO operator_control_router;
COMMIT;
