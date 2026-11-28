-- Execute only from the budget-checked MT04A-P operational probe.
BEGIN;

INSERT INTO "StaffMembers" ("Id","Name","IsActive","IsDeleted","Version")
SELECT md5('mt04ap-staff-' || n)::uuid, 'Sentetik personel ' || n, true, false, gen_random_uuid()
FROM generate_series(1,5) n;
INSERT INTO "ServiceDefinitions" ("Id","Name","DurationMinutes","Price","Currency","IsActive","IsDeleted",
  "BufferBeforeMinutes","BufferAfterMinutes","Version")
SELECT md5('mt04ap-service-' || n)::uuid, 'Sentetik hizmet ' || n, 30, 100+n, 'TRY', true, false,
  0, 0, gen_random_uuid()
FROM generate_series(1,10) n;
INSERT INTO "StaffServiceAssignments" ("StaffMemberId","ServiceDefinitionId")
SELECT s."Id", d."Id" FROM "StaffMembers" s CROSS JOIN "ServiceDefinitions" d;
INSERT INTO "StaffWorkingDays" ("StaffMemberId","Day","IsClosed","OpensAtMinute","ClosesAtMinute")
SELECT s."Id", n, false, 540, 1020 FROM "StaffMembers" s CROSS JOIN generate_series(0,6) n;
UPDATE "BusinessOpeningDays" SET "IsClosed"=false, "OpensAtMinute"=540, "ClosesAtMinute"=1020;

CREATE TEMP TABLE mt04ap_seed ON COMMIT DROP AS
SELECT n, md5('mt04ap-appt-' || n)::uuid AS id, md5('mt04ap-req-' || n)::uuid AS req,
  md5('mt04ap-staff-' || (n%5+1))::uuid AS staff, md5('mt04ap-service-' || ((n/5)%10+1))::uuid AS service,
  TIMESTAMPTZ '2026-11-27 06:00:00Z' + make_interval(days=>n/30-69, mins=>30*((n/5)%6)) AS starts
FROM generate_series(0,2999) n;
INSERT INTO "Appointments" ("Id","ActorId","RequestKey","RequestHash","CustomerName","CustomerPhone","CreatedAt","Version",
  "Source","BookingPolicyVersion","CustomerCancellationLeadMinutes","RequiresBusinessApproval")
SELECT s.id, NULL, s.req, repeat('A',64), 'Sentetik kişi ' || (s.n%500+1), '+90500' || lpad((s.n%500)::text, 7, '0'),
  s.starts - interval '1 day', md5('mt04ap-version-' || s.n)::uuid, 'Public',
  b."Version", b."CustomerCancellationLeadMinutes", false
FROM mt04ap_seed s CROSS JOIN "BookingPolicies" b;
INSERT INTO "AppointmentTimeBlocks" ("AppointmentId","StaffMemberId","ServiceDefinitionId","StaffName","ServiceName",
  "DurationMinutes","Price","Currency","StartsAt","EndsAt","OccupiedStartsAt","OccupiedEndsAt","Status",
  "BufferBeforeMinutes","BufferAfterMinutes")
SELECT s.id, s.staff, s.service, m."Name", d."Name", 30, d."Price", 'TRY', s.starts, s.starts + interval '30 minutes',
  s.starts, s.starts + interval '30 minutes', 'Confirmed', 0, 0
FROM mt04ap_seed s JOIN "StaffMembers" m ON m."Id"=s.staff JOIN "ServiceDefinitions" d ON d."Id"=s.service;
INSERT INTO "AppointmentAudits" ("Id","AppointmentId","AppointmentVersion","ActorId","OccurredAt","Kind")
SELECT gen_random_uuid(), "Id", "Version", NULL, "CreatedAt", 'PublicCreated' FROM "Appointments";

COMMIT;
