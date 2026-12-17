-- Yalnız restore edilmiş DB'de, erişim ve dış gönderim kapalıyken migration rolüyle çalıştırılır.
-- Dönülen eski bağlantılar ve tüketilmiş makbuzlar yeniden yetki üretemez; tarihçe korunur.
BEGIN;
DO $$ BEGIN
  IF to_regclass('public."PublicBookingOtpChallenges"') IS NOT NULL THEN
    PERFORM public.quarantine_restored_booking_otp();
  END IF;
END $$;
-- Eski yedek Meta tokenini ve müşteri iznini yeniden etkinleştiremez.
DO $$ BEGIN IF to_regclass('"WhatsAppSettings"') IS NOT NULL THEN
  UPDATE "WhatsAppSettings" SET "Enabled"=false, "ProtectedToken"=NULL, "Status"='ReauthorizationRequired',
    "Generation"=gen_random_uuid(), "Version"=gen_random_uuid(), "StateHash"=NULL, "StateOwnerId"=NULL, "StateExpiresAt"=NULL, "CostAcceptedAt"=NULL, "AcceptedRateVersion"=NULL
    WHERE "ProtectedToken" IS NOT NULL OR "Status" <> 'Disconnected' OR "CostAcceptedAt" IS NOT NULL OR "StateHash" IS NOT NULL;
  UPDATE "WhatsAppConsents" SET "RevokedAt"=COALESCE("RevokedAt",GREATEST("AcceptedAt",clock_timestamp()));
  UPDATE "WhatsAppJobs" SET "Status"=CASE WHEN "Status"='Processing' THEN 'Unknown' ELSE 'Cancelled' END,
    "LeaseId"=NULL,"LeaseUntil"=NULL,"AccessHash"=NULL,"ProtectedAccess"=NULL WHERE "Status" IN ('Pending','Processing');
  UPDATE "WhatsAppJobs" SET "AccessHash"=NULL,"ProtectedAccess"=NULL;
  UPDATE "WhatsAppAttempts" SET "Outcome"='Unknown' WHERE "Outcome"='Started';
END IF;
IF to_regclass('"WhatsAppConsentChallenges"') IS NOT NULL THEN
  UPDATE "WhatsAppConsentChallenges" SET "ConsumedAt"=COALESCE("ConsumedAt",clock_timestamp()),"ProtectedToken"='';
END IF; END $$;
UPDATE "PublicAppointmentAccesses"
SET "TokenHash" = upper(encode(sha256(uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid())), 'hex')),
    "Version" = gen_random_uuid(), "CreationProofHash"=NULL;
COMMIT;
