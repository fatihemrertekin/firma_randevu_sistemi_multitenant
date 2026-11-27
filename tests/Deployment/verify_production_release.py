"""Opt-in PostgreSQL 18.6 release acceptance. All endpoints and data are synthetic."""
import argparse
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import secrets
import shutil
import subprocess
import sys
import tempfile
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "deploy"))
import production_release as release

ROOT = Path(__file__).resolve().parents[2]
CLEANUP = "20261110201338_RemoveLegacySmsInfrastructure"
STAFF_PERMISSIONS = "20261119051909_StaffAccountPermissions"
REVISION = "1" * 40
NEXT = "20261119120000_SyntheticAdditive"
AFTER = "20261119121000_SyntheticNextAdditive"
OLDER = "2" * 40


class CoolifyFixture:
    def __init__(self):
        self.status = "exited"
        self.requested = []
        self.fail = False
        self.migration = CLEANUP

    def application(self):
        return {"status": self.status}

    def ready(self):
        return {"revision": OLDER, "instance": "synthetic-release", "migration": self.migration}

    def deploy(self, revision, migration, instance, record=None):
        self.requested.append((revision, migration, instance))
        if record:
            record("synthetic-deployment")
        if self.fail:
            raise release.ReleaseError("Synthetic application deployment failed")


def failed(action, expected):
    try:
        action()
    except release.ReleaseError as error:
        if expected not in str(error):
            raise
    else:
        raise AssertionError(f"Expected error: {expected}")


def run(package, baseline, context):
    original_command = release.command

    def docker_context(args, **options):
        if args[:3] == ["docker", "--context", "default"]:
            args = ["docker", "--context", context, *args[3:]]
        if "pg_restore" in args or options["stage"] in ("Synthetic copy", "Migration ve şema/yetki doğrulaması"):
            result = subprocess.run(args, input=options.get("data"), stdin=options.get("source"),
                                    capture_output=True, timeout=options["timeout"], check=False)
            if result.returncode:
                raise release.ReleaseError(options["stage"] + ": " + result.stderr.decode("utf-8", "replace"))
            return result.stdout
        return original_command(args, **options)

    def docker(*args, data=None):
        return docker_context(["docker", "--context", context, *args], stage="Synthetic Docker", data=data)

    def rehearse(archive, sql, version, checksum):
        worker_id = docker("run", "-d", "--rm", "--network", "none", "--pull=never",
                           "--cpus", "0.75", "--memory", "768m", "--memory-swap", "768m", "--pids-limit", "64",
                           "--tmpfs", f"/scratch:rw,noexec,nosuid,nodev,size={scratch_mib}m,mode=1777",
                           "--entrypoint", "/bin/sh", worker_image, "-c", "sleep 900").decode().strip()
        try:
            helper_root = "/tmp/rehearsal"
            docker("exec", worker_id, "sh", "-ec",
                   f"mkdir -p {helper_root}/input/job {helper_root}/result && chown postgres {helper_root}/result")
            for name, data in (("request.json", json.dumps({"archive": checksum, "sql": release.sha(sql), "postgres": version}).encode()),
                               ("migration.sql", sql)):
                docker("exec", "-i", worker_id, "sh", "-ec", f"cat > {helper_root}/input/job/{name}", data=data)
            with archive.open("rb") as stream:
                docker_context(["docker", "--context", context, "exec", "-i", worker_id, "sh", "-ec",
                                f"cat > {helper_root}/input/job/backup.dump"],
                               stage="Synthetic copy", timeout=60, source=stream)
            docker("exec", worker_id, "sh", "-ec",
                   'test "$(cat /sys/fs/cgroup/cpu.max)" = "75000 100000"; '
                   'test "$(cat /sys/fs/cgroup/memory.max)" = 805306368; '
                   'test "$(cat /sys/fs/cgroup/memory.swap.max)" = 0; '
                   'test "$(cat /sys/fs/cgroup/pids.max)" = 64; '
                   'test "$(ls /sys/class/net)" = lo')
            outcome = subprocess.run(["docker", "--context", context, "exec", "-u", "postgres", worker_id,
                                      "python3", "-B", "-c",
                                      "from pathlib import Path; import sys; sys.path.insert(0, '/release'); "
                                      f"from release_restore import rehearse; rehearse(Path('{helper_root}'), Path('/scratch'))"],
                                     capture_output=True, timeout=120, check=False)
            if outcome.returncode:
                raise release.ReleaseError("Restore provası: " + outcome.stderr.decode("utf-8", "replace"))
            assert docker("exec", worker_id, "sh", "-ec", "test -z \"$(ls -A /scratch)\"") == b""
            assert docker("exec", worker_id, "cat", f"{helper_root}/result/proof").strip() == release.sha(
                docker("exec", worker_id, "cat", f"{helper_root}/input/job/request.json")).encode()
        finally:
            docker("rm", "-fv", worker_id)

    image = "postgres:18.6-trixie"
    worker_image = "fr-release-native-postgres:acceptance"
    subprocess.run(["docker", "--context", context, "build", "-t", worker_image, "-f",
                    "tests/Deployment/production-release-restore.Dockerfile", "."], check=True, timeout=300)
    scratch_mib = 384
    docker("image", "inspect", image)
    repo_digests = json.loads(docker("image", "inspect", "--format", "{{json .RepoDigests}}", image))
    digest = next(item for item in repo_digests if item.startswith("postgres@sha256:"))
    ident = "fr-release-test-" + secrets.token_hex(5)
    cid = docker("run", "-d", "--rm", "--network", "none", "--name", ident, "--pull=never",
                 "-e", "POSTGRES_DB=firma_randevu", "-e", "POSTGRES_HOST_AUTH_METHOD=trust",
                 digest, "-c", "listen_addresses=localhost").decode().strip()
    assert docker("inspect", "--format", "{{.HostConfig.NetworkMode}}", cid).strip() == b"none"

    def run_inside(*args, data=None):
        return docker("exec", "-i", cid, *args, data=data)

    try:
        def wait_postgres():
            run_inside("sh", "-c", 'test "$(cat /proc/1/comm)" = postgres && pg_isready -q')
        release.retry(wait_postgres, 45)
        # Loopback TLS inside a network-none container exercises the production identity guard.
        run_inside("sh", "-c", """
            set -e
            openssl req -x509 -newkey rsa:2048 -nodes -days 1 -keyout /tmp/release.key -out /tmp/release.crt \
              -subj /CN=localhost -addext 'subjectAltName=DNS:localhost' >/dev/null 2>&1
            chmod 600 /tmp/release.key
            chown postgres:postgres /tmp/release.key
            psql -U postgres -qc "ALTER SYSTEM SET ssl_cert_file='/tmp/release.crt'"
            psql -U postgres -qc "ALTER SYSTEM SET ssl_key_file='/tmp/release.key'"
            psql -U postgres -qc "ALTER SYSTEM SET ssl=on"
            psql -U postgres -qc "SELECT pg_reload_conf()"
        """)
        release.retry(lambda: run_inside("psql", "-d",
                      "host=localhost user=postgres dbname=firma_randevu sslmode=verify-full sslrootcert=/tmp/release.crt",
                      "-c", "SELECT 1"), 20)
        postgres = release.Database(["docker", "--context", context, "exec", "-i", cid],
                                    "host=localhost user=postgres dbname=firma_randevu sslmode=verify-full sslrootcert=/tmp/release.crt")
        db = release.Database(postgres.prefix, postgres.connection.replace("user=postgres", "user=release_fixture"))
        assert postgres.run("SHOW server_version_num;", "version") == ["180006"]
        postgres.run("""
            CREATE ROLE migration_owner NOLOGIN;
            CREATE ROLE app_user LOGIN;
            CREATE ROLE release_fixture LOGIN NOINHERIT;
            GRANT migration_owner TO release_fixture;
            GRANT SET ON PARAMETER "app.release_compatibility" TO migration_owner;
            ALTER DATABASE firma_randevu OWNER TO migration_owner;
            ALTER SCHEMA public OWNER TO migration_owner;
            CREATE EXTENSION btree_gist;
            ALTER DATABASE firma_randevu SET app.release_instance = 'synthetic-release';
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
        """, "provision")
        db.run("SET ROLE migration_owner;\n" + baseline.read_text(encoding="utf-8-sig"), "baseline 38", timeout=120)
        before = postgres.run(release.HISTORY, "baseline history")
        assert len(before) == 38 and before[-1] == release.BASE
        with (tempfile.TemporaryDirectory() as temp, patch.object(release, "command", side_effect=docker_context),
              patch.object(release, "rehearse_locally", side_effect=rehearse)):
            state = Path(temp)
            backup = state / "backups"
            backup.mkdir()
            path = state / "package"
            shutil.copytree(package, path)
            config = dict(instance="synthetic-release", database="firma_randevu", coolify_app="syntheticapp",
                          approval_dir=str(state), backup_dir=str(backup))
            coolify = CoolifyFixture()
            manifest = json.loads((path / "manifest.json").read_bytes())
            assert len(manifest["history"]) == 40 and manifest["history"][-2:] == [CLEANUP, STAFF_PERMISSIONS]
            staff_migration = manifest["migrations"].pop(manifest["history"].pop())
            manifest["revision"] = REVISION

            def write_manifest():
                raw = json.dumps(manifest).encode()
                (path / "manifest.json").write_bytes(raw)
                (state / f"{REVISION}.json").write_text(json.dumps(dict(
                    instance=config["instance"], revision=REVISION, manifest_sha256=release.sha(raw), maintenance=True,
                    expires_at=(datetime.now(timezone.utc) + timedelta(minutes=30)).isoformat())), encoding="utf-8")

            def execute(mode):
                release.run_release(db, coolify, path, config, REVISION, mode, state, lambda: None)

            write_manifest()
            postgres.run("ALTER DATABASE firma_randevu SET app.release_instance = 'unauthorized-target';", "Wrong DB identity")
            failed(lambda: execute("maintenance"), "Hedef DB ve migration geçmişi")
            assert not coolify.requested and not list(backup.iterdir()) and not (state / "incomplete.json").exists()
            assert postgres.run(release.HISTORY, "unchanged wrong target") == before
            postgres.run("ALTER DATABASE firma_randevu SET app.release_instance = 'synthetic-release';", "Restore fixture identity")
            failed(lambda: execute("automatic"), "eşleşmiyor")
            failed(lambda: release.pending(manifest, before, "automatic", OLDER), "bakım/onay")
            assert not coolify.requested and postgres.run(release.HISTORY, "unchanged") == before
            scratch_mib = 8
            failed(lambda: execute("maintenance"), "Restore provası")
            assert not coolify.requested and postgres.run(release.HISTORY, "Scratch limit") == before
            assert not (state / "incomplete.json").exists()
            assert not list(backup.glob("*.dump")) and len(list(backup.glob("*.partial"))) == 1
            scratch_mib = 384
            print("PASS: Scratch alanı sınırında migration ve Coolify başlamadı", flush=True)
            execute("maintenance")
            assert postgres.run(release.HISTORY, "manual history") == before + [CLEANUP]
            assert db.run('SELECT to_regclass(\'"BookingSmsJobs"\') IS NULL;', "removed") == ["t"]
            runtime = release.Database(postgres.prefix, postgres.connection.replace("user=postgres", "user=app_user"))
            assert runtime.run(release.HISTORY, "runtime history read") == before + [CLEANUP]
            assert runtime.run(release.MARKER, "runtime persisted identity read") == ["synthetic-release"]
            failed(lambda: runtime.run('DELETE FROM "__EFMigrationsHistory";', "runtime history write"), "42501")
            assert len(list(backup.glob("*.dump"))) == 1 and len(coolify.requested) == 1
            print("PASS: 38 -> 39 bakım onayı, gerçek backup/restore, grants ve deploy sırası", flush=True)

            before += [CLEANUP]
            execute("automatic")
            assert postgres.run(release.HISTORY, "no-op history") == before
            assert len(list(backup.glob("*.dump"))) == 1
            print("PASS: Mevcut 39 geçmişi, migration çalışmadan tekrar doğrulandı", flush=True)

            invitation = "00000000-0000-4000-8000-000000000039"
            postgres.run(f"""
                INSERT INTO "StaffInvitations" ("Id", "InstanceId", "Email", "NormalizedEmail", "TokenHash",
                                                "IssuedById", "ExpiresAt")
                VALUES ('{invitation}', 'synthetic-release', 'old@example.test', 'OLD@EXAMPLE.TEST', repeat('a', 64),
                        '{invitation}', '2026-11-20T09:00:00Z');
                INSERT INTO "StaffInvitationAudits" ("Id", "InvitationId", "ActorId", "Kind", "OccurredAt")
                VALUES ('{invitation}', '{invitation}', '{invitation}', 'Issued', '2026-11-19T09:00:00Z');
                INSERT INTO "IdentityEmailQuotas" ("Day", "Attempts") VALUES ('2026-11-19', 2);
            """, "Schema 39 synthetic data")
            snapshot = """
                SELECT to_jsonb(i) - ARRAY['PermissionTokenHash', 'StaffPermissions'] FROM "StaffInvitations" i;
                SELECT to_jsonb(a) FROM "StaffInvitationAudits" a;
                SELECT to_jsonb(q) FROM "IdentityEmailQuotas" q;
            """
            original_data = runtime.run(snapshot, "Previous schema reads")
            coolify.requested.clear()
            manifest["history"].append(STAFF_PERMISSIONS)
            manifest["migrations"][STAFF_PERMISSIONS] = staff_migration
            assert staff_migration["review"]["mode"] == "maintenance"
            write_manifest()
            coolify.status = "running:healthy"
            failed(lambda: execute("automatic"), "bakım/onay")
            coolify.status = "exited"
            approval_file = state / f"{REVISION}.json"
            approval_file.write_text(approval_file.read_text(encoding="utf-8").replace(
                release.sha((path / "manifest.json").read_bytes()), "0" * 64), encoding="utf-8")
            failed(lambda: execute("maintenance"), "bakım onayı")
            assert not coolify.requested and postgres.run(release.HISTORY, "Unchanged 39") == before
            write_manifest()
            good_grants = (path / "grants.sql").read_bytes()
            bad_staff_grants = good_grants + b'\nREVOKE INSERT ON "StaffPermissionAudits" FROM app_user;'
            failed(lambda: release.transition(db, path, bad_staff_grants, before, [STAFF_PERMISSIONS]),
                   "Staff permission schema or grants mismatch")
            assert postgres.run(release.HISTORY, "Failed staff grants rollback") == before
            assert postgres.run("""SELECT to_regclass('"StaffPermissionAudits"') IS NULL;""", "Staff DDL rollback") == ["t"]
            assert runtime.run(snapshot, "Failed grants data") == original_data

            coolify.fail = True
            failed(lambda: execute("maintenance"), "Synthetic application deployment failed")
            before += [STAFF_PERMISSIONS]
            assert runtime.run(release.HISTORY, "Exactly one new migration") == before
            assert runtime.run(snapshot, "Preserved data") == original_data
            assert runtime.run("""
                SELECT "PermissionTokenHash" IS NULL AND "StaffPermissions" = 0 FROM "StaffInvitations";
                SELECT NOT EXISTS (SELECT FROM "StaffAccountPermissions") AND NOT EXISTS (SELECT FROM "StaffPermissionAudits");
            """, "Safe legacy invitation defaults") == ["t", "t"]
            assert postgres.run("""
                SELECT count(*) FROM pg_constraint
                WHERE conrelid IN ('"StaffAccountPermissions"'::regclass, '"StaffPermissionAudits"'::regclass)
                  AND (contype = 'p' OR (contype = 'f' AND confdeltype = 'r')) AND convalidated;
                SELECT count(*) FROM pg_index
                WHERE indrelid = '"StaffPermissionAudits"'::regclass AND indisvalid AND NOT indisprimary;
            """, "Staff constraints and indexes") == ["5", "3"]
            failed(lambda: runtime.run('UPDATE "StaffPermissionAudits" SET "Current" = 1;', "Audit write"), "42501")
            failed(lambda: runtime.run('DELETE FROM "StaffAccountPermissions";', "Permission delete"), "42501")
            assert postgres.run(release.MARKER.replace("release_instance", "release_compatibility"),
                                "No rolling permission bypass") == []
            journal = json.loads((state / "incomplete.json").read_text(encoding="utf-8"))
            assert journal["phase"] == "coolify_deployment" and journal["expected_after"] == before
            assert journal["deployment_uuid"] == "synthetic-deployment" and journal["backup"]["sha256"]
            assert coolify.requested == [(REVISION, STAFF_PERMISSIONS, "synthetic-release")]
            assert len(list(backup.glob("*.dump"))) == 2
            (state / "incomplete.json").unlink()
            print("PASS: 39 -> 40 bakım, verilerin ve davet varsayılanlarının korunması, schema/grants ve deploy hata kaydı", flush=True)

            coolify.status = "running:healthy"
            coolify.migration = STAFF_PERMISSIONS
            coolify.fail = False
            good_sql = f"""CREATE TABLE "SyntheticExpansion" (id int PRIMARY KEY);
                INSERT INTO "__EFMigrationsHistory" VALUES ('{NEXT}', '10.0.12');""".encode()
            manifest["history"].append(NEXT)
            manifest["migrations"][NEXT] = {"review": {"mode": "expand", "reason": "Synthetic additive fixture",
                                                       "evidence": "isolated old/new schema acceptance",
                                                       "compatible_revisions": [OLDER]}}
            coolify.requested.clear()

            def write_files(sql, grants):
                (path / f"{NEXT}.sql").write_bytes(sql)
                (path / "grants.sql").write_bytes(grants)
                manifest["migrations"][NEXT]["sql"] = release.sha(sql)
                manifest["grants"] = release.sha(grants)
                write_manifest()

            for sql, grants in ((good_sql + b" SELECT 1 / 0;", good_grants),
                                (good_sql, good_grants + b'\nREVOKE INSERT ON "Appointments" FROM app_user;'),
                                (good_sql + b" COMMIT;", good_grants)):
                write_files(sql, grants)
                failed(lambda: execute("automatic"), "Restore provası")
                assert postgres.run(release.HISTORY, "failed preflight") == before
                assert db.run('SELECT to_regclass(\'"SyntheticExpansion"\') IS NULL;', "no DDL") == ["t"]
                assert not coolify.requested
            print("PASS: Bozuk migration, hatalı grants ve SQL COMMIT girişimi restore provasında durdu", flush=True)

            bad_grants = good_grants + b'\nREVOKE INSERT ON "Appointments" FROM app_user;'
            write_files(good_sql, bad_grants)
            failed(lambda: release.transition(db, path, bad_grants, before, [NEXT]), "Migration ve şema/yetki")
            assert postgres.run(release.HISTORY, "rollback") == before
            assert db.run('SELECT to_regclass(\'"SyntheticExpansion"\') IS NULL;', "DDL rollback") == ["t"]
            print("PASS: Migration sonrası yetki hatası DDL ve geçmiş kaydını aynı transaction'da geri aldı", flush=True)

            write_files(good_sql, good_grants)
            config["backup_dir"] = str(state / "missing")
            try:
                execute("automatic")
            except FileNotFoundError:
                pass
            else:
                raise AssertionError("Missing backup directory must stop release")
            config["backup_dir"] = str(backup)
            assert not coolify.requested and postgres.run(release.HISTORY, "no-backup") == before
            print("PASS: Yedek yazılamadığında migration ve deploy durdu", flush=True)

            execute("automatic")
            before += [NEXT]
            assert postgres.run(release.HISTORY, "automatic success") == before
            assert runtime.run(release.MARKER.replace("release_instance", "release_compatibility"),
                               "approved expansion edge") == [f"{STAFF_PERMISSIONS}:{NEXT}"]
            assert coolify.requested == [(REVISION, NEXT, "synthetic-release")]
            assert not (state / "incomplete.json").exists()
            print("PASS: İncelenmiş genişletici migration ve otomatik dağıtım sırası", flush=True)

            coolify.migration = NEXT
            coolify.fail = True
            manifest["history"].append(AFTER)
            after_sql = f"""ALTER TABLE "SyntheticExpansion" ADD COLUMN optional_value int;
                INSERT INTO "__EFMigrationsHistory" VALUES ('{AFTER}', '10.0.12');""".encode()
            (path / f"{AFTER}.sql").write_bytes(after_sql)
            manifest["migrations"][AFTER] = {"review": manifest["migrations"][NEXT]["review"], "sql": release.sha(after_sql)}
            write_manifest()
            failed(lambda: execute("automatic"), "Synthetic application deployment failed")
            assert postgres.run(release.HISTORY, "committed") == before + [AFTER]
            assert (state / "incomplete.json").exists()
            assert len(coolify.requested) == 2
            print("PASS: Deploy hatasında DB geri alınmadı; uzlaştırma kaydı korundu", flush=True)
    finally:
        docker("rm", "-fv", cid)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--docker-context", default="default")
    args = parser.parse_args()
    run(args.package.resolve(), args.baseline.resolve(), args.docker_context)
