"""Run historical release acceptance, then rehearse the complete current package."""
import argparse
import json
from pathlib import Path
import secrets
import shutil
import tempfile

import verify_production_release as historical
from verify_production_release import CLEANUP, STAFF_PERMISSIONS, failed, release

CREATION = "20261119224344_StaffAppointmentCreationAudit"
STATUS = "20261119234422_StaffAppointmentStatusAudit"
MOVE = "20261120005532_StaffAppointmentMoveAudit"
SESSIONS = "20261201203123_TenantServerSessions"
BOOKING_ABUSE = "20261216212357_TenantPublicBookingAbuse"
BOOKING_OTP = "20261217134431_TenantPublicBookingOtp"
STAFF_AUDIT_MIGRATIONS = [CREATION, STATUS, MOVE]
CURRENT_MIGRATIONS = [*STAFF_AUDIT_MIGRATIONS, SESSIONS, BOOKING_ABUSE, BOOKING_OTP, "20261218194451_TenantWhatsAppUtilityConsent", "20261218223746_TenantWhatsAppStatusJobs", "20261219210325_TenantWhatsAppRemainingEvents"]
STAFF_KINDS = ("StaffCreated", "StaffConfirmed", "StaffCancelled", "StaffCompleted", "StaffNoShow", "StaffMoved")


def current_chain(package, baseline, context, manifest, grants):
    docker = ["docker", "--context", context]
    image = "fr-release-native-postgres:acceptance"
    name = "fr-audit-release-test-" + secrets.token_hex(5)
    cid = release.command(docker + [
        "run", "-d", "--rm", "--pull=never", "--network", "none", "--name", name,
        "--cpus", "0.75", "--memory", "768m", "--memory-swap", "768m", "--pids-limit", "64",
        "--tmpfs", "/scratch:rw,noexec,nosuid,nodev,size=384m,mode=1777",
        "-e", "POSTGRES_HOST_AUTH_METHOD=trust", "-e", "POSTGRES_DB=firma_randevu", image,
        "-c", "listen_addresses=", "-c", "shared_buffers=64MB",
    ], stage="Ağsız PostgreSQL 18.6 fixture").decode().strip()
    inside = docker + ["exec", "-i", cid]
    db = release.Database(inside, "dbname=firma_randevu user=postgres")
    runtime = release.Database(inside, "dbname=firma_randevu user=app_user")
    try:
        release.retry(lambda: release.command(inside + ["sh", "-ec",
                      'test "$(cat /proc/1/comm)" = postgres; pg_isready -q'], stage="Fixture hazırlığı"), 35)
        db.run("""
            CREATE ROLE migration_owner NOLOGIN;
            CREATE ROLE app_user LOGIN;
            GRANT SET ON PARAMETER "app.release_compatibility" TO migration_owner;
            ALTER DATABASE firma_randevu OWNER TO migration_owner;
            ALTER SCHEMA public OWNER TO migration_owner;
            CREATE EXTENSION btree_gist;
        """, "Fixture rolleri")
        db.run("SET ROLE migration_owner;\n" + baseline.read_text(encoding="utf-8-sig"), "38 tabanı", timeout=120)
        base = db.run(release.HISTORY, "38 geçmişi")
        release.transition(db, package, grants, base, [CLEANUP, STAFF_PERMISSIONS])
        before = base + [CLEANUP, STAFF_PERMISSIONS]
        assert db.run(release.HISTORY, "40 geçmişi") == before
        assert release.pending(manifest, before, "maintenance", None) == CURRENT_MIGRATIONS
        assert release.pending(manifest, base + [CLEANUP], "maintenance", None) == [STAFF_PERMISSIONS, *CURRENT_MIGRATIONS]
        failed(lambda: release.pending(manifest, before + [CREATION, STATUS], "automatic", None), "bakım/onay")
        failed(lambda: release.pending(manifest, before, "automatic", None), "bakım/onay")

        row = "00000000-0000-4000-8000-000000000040"
        staff = "00000000-0000-4000-8000-000000000041"
        runtime.run(f"""
            INSERT INTO "AspNetUsers" ("Id", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled",
                                       "LockoutEnabled", "AccessFailedCount")
            VALUES ('{row}', false, false, false, false, 0);
            INSERT INTO "Appointments" ("Id", "ActorId", "RequestKey", "RequestHash", "CustomerName",
                                        "CustomerPhone", "CreatedAt", "Version")
            VALUES ('{row}', '{row}', '{row}', repeat('A',64), 'Synthetic', '+905000000040', now(), '{row}');
        """, "Mevcut randevu")

        def write_audit(kind, number):
            item = f"00000000-0000-4000-8000-{number:012d}"
            runtime.run(f"""INSERT INTO "AppointmentAudits"
                ("Id","AppointmentId","ActorId","AppointmentVersion","OccurredAt","Kind")
                VALUES ('{item}','{row}','{row}','{item}',now(),'{kind}');""", "Runtime denetim kaydı")

        write_audit("Created", 1)
        runtime.run(f"""INSERT INTO "StaffMembers" ("Id","Name","IsActive","Version")
            VALUES ('{staff}','Synthetic staff',true,'{staff}');
            INSERT INTO "AppointmentMoveCommands"
                ("ActorId","RequestKey","AppointmentId","ExpectedVersion","StaffMemberId","StartsAt","AuditId")
            VALUES ('{row}','{row}','{row}','{row}','{staff}','2030-01-01 09:00+00',
                    '00000000-0000-4000-8000-000000000001');""", "Mevcut taşıma kaydı")
        failed(lambda: write_audit("StaffCreated", 2), "23514")
        fingerprint = """SELECT to_jsonb(a) FROM "AppointmentAudits" a WHERE "Kind"='Created';"""
        old_record = runtime.run(fingerprint, "Denetim özeti")
        missing = CURRENT_MIGRATIONS
        for statement in (b'GRANT UPDATE ("Kind") ON "AppointmentAudits" TO app_user;',
                          b'GRANT UPDATE ("PreviousStartsAt") ON "AppointmentMoveCommands" TO app_user;'):
            failed(lambda: release.transition(db, package, grants + b'\n' + statement, before, missing), "P0001")
            assert db.run(release.HISTORY, "Geri alınmış geçmiş") == before
        assert runtime.run(fingerprint, "Korunan denetim kaydı") == old_record
        failed(lambda: write_audit("StaffCreated", 2), "23514")

        # The worker starts its own PGDATA and Unix socket inside the network-none fixture.
        with tempfile.TemporaryDirectory() as temp:
            archive = Path(temp) / "schema40.dump"
            db.dump(archive)
            sql = release.transition_sql(package, grants, before, missing).encode()
            request = json.dumps({"archive": release.archive_digest(archive), "sql": release.sha(sql),
                                  "postgres": "180006"}).encode()
            root = "/tmp/audit-rehearsal"
            release.command(inside + ["sh", "-ec", f"mkdir -p {root}/input/job {root}/result; chown postgres {root}/result"],
                            stage="Fixture girdi dizini")
            for filename, data in (("request.json", request), ("migration.sql", sql), ("backup.dump", archive.read_bytes())):
                release.command(inside + ["sh", "-ec", f"cat > {root}/input/job/{filename}"],
                                stage="Fixture girdi akışı", data=data)
            release.command(docker + [
                "exec", "-u", "postgres", cid, "python3", "-B", "-c",
                "import sys; from pathlib import Path; sys.path.insert(0, '/release');"
                f"from release_restore import rehearse; rehearse(Path('{root}'), Path('/scratch'))",
            ], stage="Gerçek ağsız restore ve 40–49 provası", timeout=120)
            assert release.command(inside + ["cat", f"{root}/result/proof"], stage="Restore kanıtı").strip() == release.sha(request).encode()
        release.transition(db, package, grants, before, missing)
        assert runtime.run(release.HISTORY, "49 geçmişi") == manifest["history"]
        assert db.run('SELECT count(*) FROM public."TenantSessions";', "Tek firma oturum tablosu boş") == ["0"]
        failed(lambda: runtime.run('SELECT * FROM public."TenantSessions";', "Tek firma runtime oturum ACL"), "42501")
        runtime.run("""INSERT INTO "PublicBookingBlocks" ("Phone", "CreatedAt")
                          VALUES ('+905000000040', now());""", "Kapsamlı engel ekleme")
        failed(lambda: runtime.run("""UPDATE "PublicBookingBlocks" SET "CreatedAt"=now();""",
                                   "Engel tablosu güncelleme ACL"), "42501")
        runtime.run("""DELETE FROM "PublicBookingBlocks" WHERE "Phone"='+905000000040';""", "Kapsamlı engel kaldırma")
        assert runtime.run(fingerprint, "Korunan denetim kaydı") == old_record
        for number, kind in enumerate(STAFF_KINDS, 2):
            write_audit(kind, number)
        failed(lambda: write_audit("UnknownKind", 8), "23514")
        failed(lambda: runtime.run('UPDATE "AppointmentAudits" SET "Kind"=\'Created\';', "Yetkisiz güncelleme"), "42501")
        failed(lambda: runtime.run('DELETE FROM "AppointmentAudits";', "Yetkisiz silme"), "42501")
        assert runtime.run(f"""SELECT "PreviousStaffMemberId" IS NULL AND "PreviousStartsAt" IS NULL
            FROM "AppointmentMoveCommands" WHERE "RequestKey"='{row}'""", "Korunan eski taşıma kaydı") == ["t"]

        def write_move(request_number, previous_start):
            request = f"00000000-0000-4000-8000-{request_number:012d}"
            runtime.run(f"""INSERT INTO "AppointmentMoveCommands"
                ("ActorId","RequestKey","AppointmentId","ExpectedVersion","StaffMemberId","StartsAt","AuditId",
                 "PreviousStaffMemberId","PreviousStartsAt")
                VALUES ('{row}','{request}','{row}','{row}','{staff}','2030-01-01 09:00+00',
                        '00000000-0000-4000-8000-000000000007','{staff}',{previous_start});""", "Taşıma snapshot kaydı")

        failed(lambda: write_move(9, "NULL"), "23514")
        failed(lambda: write_move(9, "'2030-01-01 09:00+00'"), "23514")
        write_move(9, "'2030-01-01 08:00+00'")
        failed(lambda: write_move(10, "'2030-01-01 08:00+00'"), "23505")
        failed(lambda: runtime.run('UPDATE "AppointmentMoveCommands" SET "PreviousStartsAt"=NULL;',
                                   "Yetkisiz snapshot güncelleme"), "42501")
        print("PASS: 40 → 49 yedek/restore, eski kayıtlar, denetim, taşıma, oturum ve rezervasyon engeli ACL", flush=True)
    finally:
        release.command(docker + ["rm", "-fv", cid], stage="İzole fixture temizliği")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--docker-context", default="default")
    args = parser.parse_args()
    package = args.package.resolve()
    raw = json.loads((package / "manifest.json").read_bytes())
    manifest, grants, _ = release.load_package(package, raw["revision"])
    assert manifest["history"][40:] == CURRENT_MIGRATIONS
    # The unchanged acceptance checks their original 40-migration release.
    with tempfile.TemporaryDirectory() as temp:
        previous = Path(temp)
        kept = {key: entry for key, entry in manifest["migrations"].items() if key not in CURRENT_MIGRATIONS}
        for filename in ("grants.sql", *(f"{key}.sql" for key in kept)):
            shutil.copyfile(package / filename, previous / filename)
        (previous / "manifest.json").write_text(json.dumps(
            manifest | {"history": manifest["history"][:40], "migrations": kept}), encoding="utf-8")
        historical.run(previous, args.baseline.resolve(), args.docker_context)
    current_chain(package, args.baseline.resolve(), args.docker_context, manifest, grants)
