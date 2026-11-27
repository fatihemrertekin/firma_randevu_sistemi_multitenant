from io import BytesIO
import json
import os
from pathlib import Path
import runpy
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "deploy"))
import production_release as release

CLEANUP = "20261110201338_RemoveLegacySmsInfrastructure"
EXPAND = "20261119010000_Expand"
REVISION = "a" * 40
OLDER = "b" * 40


class ProductionReleaseTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name)
        self.config = {"instance": "pilot-test", "database": "firma_randevu", "coolify_app": "syntheticapp",
                       "approval_dir": self.path, "backup_dir": self.path}
        self.db = Mock()
        self.db.run.side_effect = [[release.BASE, CLEANUP], [release.BASE, CLEANUP, EXPAND]]
        self.coolify = Mock()
        self.coolify.application.return_value = {"status": "running:healthy"}
        self.coolify.ready.return_value = {"revision": OLDER, "instance": "pilot-test", "migration": CLEANUP}
        self.verify = Mock()

    def package(self, mode="expand"):
        sql, grants = b"-- synthetic migration", b"-- synthetic grants"
        entries = {
            CLEANUP: {"sql": release.sha(sql), "review": {"mode": "maintenance", "reason": "drops historical data"}},
            EXPAND: {"sql": release.sha(sql), "review": {"mode": mode, "reason": "additive and dual-image tested",
                                                       "evidence": "synthetic dual-image acceptance",
                                                       "compatible_revisions": [OLDER]} if mode else None},
        }
        for item in entries:
            (self.path / f"{item}.sql").write_bytes(sql)
        (self.path / "grants.sql").write_bytes(grants)
        manifest = {"revision": REVISION, "history": [release.BASE, CLEANUP, EXPAND],
                    "grants": release.sha(grants), "migrations": entries}
        (self.path / "manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
        return manifest

    def run_release(self, mode="automatic"):
        release.run_release(self.db, self.coolify, self.path, self.config, REVISION, mode, self.path, self.verify)

    @unittest.skipUnless(os.name == "posix", "Checks Linux libpq file permissions")
    def test_docker_profile_only_accepts_resolved_address_with_matching_tls_name(self):
        service, passfile = self.path / "service.conf", self.path / "pgpass"
        profile = ("[fr-release]\nhost=fixture-db\nport=5432\nsslmode=verify-full\n"
                   "sslrootcert=/fixture/ca.pem\ndbname=firma_randevu\nuser=release_fixture\n")
        service.touch(mode=0o600)
        passfile.touch(mode=0o600)
        config = self.config | {"pgservicefile": str(service), "pgpassfile": str(passfile), "postgres_route": "docker"}
        route = {"address": "172.24.0.3", "host": "fixture-db", "container_id": "a" * 64}
        service.write_text(profile)
        with (patch.dict(os.environ, {"PGHOSTADDR": "172.24.0.9", "PGPASSWORD": "not-read"}),
              patch.object(release, "command", return_value=json.dumps(route)) as command):
            env, target = release.postgres_environment(config)
        self.assertEqual(route, target)
        self.assertEqual(("fixture-db", "172.24.0.3", "verify-full"),
                         (env["PGHOST"], env["PGHOSTADDR"], env["PGSSLMODE"]))
        self.assertEqual(str(passfile), env["PGPASSFILE"])
        self.assertNotIn("PGPASSWORD", env)
        self.assertEqual(["/usr/bin/sudo", "-n", "/opt/firma-randevu/resolve-postgres-route.py"], command.call_args.args[0])
        with (patch.object(release, "command", return_value=json.dumps(route | {"host": "other-db"})),
              self.assertRaisesRegex(release.ReleaseError, "TLS adı")):
            release.postgres_environment(config)
        for invalid in (profile + "hostaddr=172.24.0.3\n", profile.replace("verify-full", "require"),
                        profile.replace("fixture-db", "fixture-db,other-db"),
                        profile.replace("5432", "5433"), profile + "password=unexpected\n"):
            with self.subTest(profile=invalid):
                service.write_text(invalid)
                with patch.object(release, "command") as command, self.assertRaises(release.ReleaseError):
                    release.postgres_environment(config)
                command.assert_not_called()

    def test_docker_resolver_refuses_nonexact_or_unattached_container(self):
        resolver = runpy.run_path(str(release.ROOT / "deploy/resolve-postgres-route.py"))["resolve"]
        config = {"container": "fixture-db", "network": "fixture-net"}
        data = {"name": "/fixture-db", "running": True, "id": "a" * 64,
                "endpoint": {"NetworkID": "net", "EndpointID": "ep", "IPAddress": "172.24.0.3"}}
        for invalid in ({"name": "/fixture-db-other"}, {"running": False}, {"endpoint": None},
                        {"endpoint": data["endpoint"] | {"IPAddress": "127.0.0.1"}}):
            with (self.subTest(invalid=invalid), patch("subprocess.check_output", return_value=json.dumps(data | invalid)),
                  self.assertRaises(ValueError)):
                resolver(config)
        with patch("subprocess.check_output") as docker, self.assertRaises(ValueError):
            resolver(config | {"container": "--help"})
        docker.assert_not_called()

    def main_ci(self, *, run_change=None, artifact_change=None, extra_file=None):
        self.package("maintenance")
        stream = BytesIO()
        with ZipFile(stream, "w") as archive:
            for file in self.path.glob("*.*"):
                archive.write(file, file.name)
            if extra_file:
                archive.writestr(extra_file, b"unexpected")
        data = stream.getvalue()
        run = {"event": "push", "path": ".github/workflows/ci.yml", "head_branch": "main", "head_sha": REVISION,
               "head_repository": {"full_name": release.REPOSITORY}, "status": "completed", "conclusion": "success"}
        artifact = {"id": 20, "name": f"release-{REVISION}", "expired": False, "size_in_bytes": len(data),
                    "digest": "sha256:" + release.sha(data)}
        return [json.dumps({"object": {"sha": REVISION}}),
                json.dumps(run | (run_change or {})),
                json.dumps({"total_count": 1, "artifacts": [artifact | (artifact_change or {})]}), data]

    def test_manual_release_downloads_current_successful_main_ci_package(self):
        responses = self.main_ci()
        installed = {}

        def release_once(directory, revision, mode, config):
            installed["temporary"] = directory
            self.assertEqual((REVISION, "maintenance"), (revision, mode))
            self.assertEqual(Path("fixture-pilot.json"), config)
            self.assertEqual(EXPAND, release.load_package(directory, revision)[0]["history"][-1])

        with (patch.object(release, "github_api", side_effect=responses) as api,
              patch.object(release, "release", side_effect=release_once) as run,
              patch.object(sys, "argv", ["production_release.py", "release", "--ci-run", "12",
                                        "--revision", REVISION, "--config", "fixture-pilot.json"])):
            self.assertEqual(0, release.main())
        run.assert_called_once()
        self.assertFalse(installed["temporary"].exists())
        self.assertEqual(["git/ref/heads/main", "actions/runs/12", f"actions/runs/12/artifacts?name=release-{REVISION}",
                          "actions/artifacts/20/zip"], [call.args[0] for call in api.call_args_list])

    def test_package_requires_current_main_and_successful_matching_ci_push(self):
        outdated = self.main_ci()
        outdated[0] = json.dumps({"object": {"sha": OLDER}})
        changes = [{"event": "pull_request"}, {"conclusion": "failure"}, {"status": "in_progress"},
                   {"head_sha": OLDER}, {"head_repository": {"full_name": "fork/test"}}, {"path": "other.yml"}]
        for responses in [outdated, *(self.main_ci(run_change=change) for change in changes)]:
            with (self.subTest(responses=responses[:2]), patch.object(release, "github_api", side_effect=responses) as api,
                  self.assertRaises(release.ReleaseError)):
                release.fetch_ci_package(self.path, "12", REVISION)
            self.assertLess(api.call_count, 3)

    def test_package_rejects_expiry_bad_digest_and_unexpected_zip_paths(self):
        cases = [
            (self.main_ci(artifact_change={"expired": True}), "süresi"),
            (self.main_ci(artifact_change={"digest": "sha256:" + "0" * 64}), "SHA-256"),
            (self.main_ci(extra_file="../grants.sql"), "dosya"),
            (self.main_ci(extra_file="20991231235959_Unexpected.sql"), "beklenmeyen"),
        ]
        with tempfile.TemporaryDirectory() as output:
            for responses, reason in cases:
                with (self.subTest(reason=reason), patch.object(release, "github_api", side_effect=responses),
                      self.assertRaisesRegex(release.ReleaseError, reason)):
                    release.fetch_ci_package(Path(output), "12", REVISION)

    def test_native_proof_must_match_this_restore_request(self):
        (self.path / "input").mkdir()
        result = self.path / "result"
        result.mkdir()
        archive = self.path / "test.partial"
        archive.write_bytes(b"synthetic archive")

        def start(args, **options):
            self.assertEqual(["/usr/bin/sudo", "-n", "/usr/bin/systemctl", "start", "firma-randevu-restore.service"], args)
            staged = self.path / "input/job"
            self.assertEqual(archive.read_bytes(), (staged / "backup.dump").read_bytes())
            (result / "proof").write_bytes((release.sha((staged / "request.json").read_bytes()) + "\n").encode("ascii"))

        with (patch.object(release, "RESTORE_ROOT", self.path), patch.object(release.os, "chown", create=True),
              patch.object(release.os, "link", side_effect=release.shutil.copyfile if os.name == "nt" else os.link),
              patch.object(release, "command", side_effect=start) as command):
            release.rehearse_locally(archive, b"SELECT 1;", "180006", release.archive_digest(archive))
            command.side_effect = None
            with self.assertRaisesRegex(release.ReleaseError, "kanıtı"):
                release.rehearse_locally(archive, b"SELECT 1;", "180006", release.archive_digest(archive))
            self.assertFalse((self.path / "input/job").exists())

    def test_backup_disk_floor_stops_before_dump(self):
        self.db.run.side_effect = None
        self.db.run.return_value = ["180006"]
        with (patch.object(release.shutil, "disk_usage", return_value=Mock(free=release.ARCHIVE_LIMIT)),
              self.assertRaisesRegex(release.ReleaseError, "kapasite")):
            release.backup_and_rehearse(self.db, self.path, self.config, [CLEANUP], [EXPAND], b"", REVISION, True)
        self.db.dump.assert_not_called()

    def test_bad_history_is_refused(self):
        manifest = self.package()
        for bad in ([], [CLEANUP], [release.BASE, EXPAND], manifest["history"] + ["20991231235959_Newer"]):
            with self.subTest(bad=bad), self.assertRaisesRegex(release.ReleaseError, "geçmişi"):
                release.pending(manifest, bad, "automatic", OLDER)

    def test_automatic_only_allows_one_reviewed_expand_on_compatible_sha(self):
        manifest = self.package()
        self.assertEqual([EXPAND], release.pending(manifest, [release.BASE, CLEANUP], "automatic", OLDER))
        for existing, sha in (([release.BASE], OLDER), ([release.BASE, CLEANUP], "c" * 40)):
            with self.assertRaises(release.ReleaseError):
                release.pending(manifest, existing, "automatic", sha)

    def test_unknown_is_not_manually_approved_by_default(self):
        manifest = self.package(None)
        with self.assertRaisesRegex(release.ReleaseError, "migration incelemesi"):
            release.pending(manifest, [release.BASE, CLEANUP], "maintenance", None)

    def test_tampering_stops_before_db(self):
        self.package()
        (self.path / f"{EXPAND}.sql").write_text("modified", encoding="utf-8")
        with self.assertRaisesRegex(release.ReleaseError, "sağlama"):
            self.run_release()
        self.db.run.assert_not_called()

    def test_missing_backup_stops_before_apply_or_deploy(self):
        self.package()
        with patch.object(release, "backup_and_rehearse", side_effect=release.ReleaseError("missing backup")), \
                patch.object(release, "transition") as migrate:
            with self.assertRaisesRegex(release.ReleaseError, "missing backup"):
                self.run_release()
        migrate.assert_not_called()
        self.coolify.deploy.assert_not_called()
        self.assertFalse((self.path / "incomplete.json").exists())

    def test_success_orders_backup_migration_and_deploy(self):
        self.package()
        events = []
        with patch.object(release, "backup_and_rehearse", side_effect=lambda *args: events.append("restore")), \
                patch.object(release, "transition", side_effect=lambda *args, **kwargs: events.append("commit")):
            self.coolify.deploy.side_effect = lambda *args: events.append("deploy")
            self.run_release()
        self.assertEqual(["restore", "commit", "deploy"], events)
        self.assertEqual((REVISION, EXPAND, "pilot-test"), self.coolify.deploy.call_args.args[:3])
        self.coolify.deploy.assert_called_once()
        self.assertFalse((self.path / "incomplete.json").exists())

    def test_bad_grants_or_migration_blocks_deploy_and_keeps_journal(self):
        self.package()
        with patch.object(release, "backup_and_rehearse", return_value=None), \
                patch.object(release, "transition", side_effect=release.ReleaseError("migration/grants failed")):
            with self.assertRaises(release.ReleaseError):
                self.run_release()
        self.coolify.deploy.assert_not_called()
        self.assertEqual("db_transaction", json.loads((self.path / "incomplete.json").read_bytes())["phase"])

    def test_failed_deploy_is_not_retried_or_rolled_back(self):
        self.package()
        def fail_after_queue(revision, migration, instance, record):
            record("deployment1")
            raise release.ReleaseError("deploy failed")

        with patch.object(release, "backup_and_rehearse", return_value=None), patch.object(release, "transition") as migrate:
            self.coolify.deploy.side_effect = fail_after_queue
            with self.assertRaisesRegex(release.ReleaseError, "deploy failed"):
                self.run_release()
        migrate.assert_called_once()
        self.coolify.deploy.assert_called_once()
        journal = json.loads((self.path / "incomplete.json").read_bytes())
        self.assertEqual("coolify_deployment", journal["phase"])
        self.assertEqual("deployment1", journal["deployment_uuid"])
        self.assertEqual([release.BASE, CLEANUP], journal["expected_before"])
        self.assertEqual([release.BASE, CLEANUP, EXPAND], journal["expected_after"])

    def test_maintenance_requires_sha_bound_approval_and_stopped_service(self):
        self.package("maintenance")
        with self.assertRaises(FileNotFoundError):
            self.run_release("maintenance")
        with patch.object(release, "approval"), self.assertRaisesRegex(release.ReleaseError, "durdurulmuş"):
            self.run_release("maintenance")
        self.coolify.application.return_value = {"status": "exited"}
        self.db.run.side_effect = [[release.BASE, CLEANUP], [release.BASE, CLEANUP, EXPAND]]
        with patch.object(release, "approval") as approved, patch.object(release, "backup_and_rehearse", return_value=None), \
                patch.object(release, "transition") as migrate:
            self.run_release("maintenance")
        self.assertEqual(2, approved.call_count)
        self.assertTrue(migrate.call_args.kwargs["maintenance"])

    def test_approval_is_bound_to_manifest_target_and_expiry(self):
        from datetime import datetime, timedelta, timezone
        path = self.path / f"{REVISION}.json"
        valid = {"instance": "pilot-test", "revision": REVISION, "manifest_sha256": "a" * 64,
                 "maintenance": True, "expires_at": (datetime.now(timezone.utc) + timedelta(minutes=30)).isoformat()}
        for updates in ({}, {"instance": "other-test"}, {"manifest_sha256": "b" * 64}, {"expires_at": "2000-01-01T00:00:00+00:00"}):
            path.write_text(json.dumps(valid | updates), encoding="utf-8")
            if updates:
                with self.assertRaises(release.ReleaseError):
                    release.approval(self.path, "pilot-test", REVISION, "a" * 64)
            else:
                release.approval(self.path, "pilot-test", REVISION, "a" * 64)

    def test_coolify_status_and_exact_http_smoke(self):
        endpoint = release.Coolify({"coolify_api": "https://coolify.invalid/api/v1", "coolify_app": "syntheticapp",
                                   "site": "https://pilot.invalid"}, "test-only")
        endpoint.api = Mock(side_effect=[{}, {"deployments": [{"resource_uuid": "syntheticapp",
                             "deployment_uuid": "deployment1"}]},
                             {"status": "finished", "deployment_uuid": "deployment1", "commit": REVISION}])
        endpoint.application = Mock(return_value={"git_commit_sha": REVISION})
        endpoint.ready = Mock(return_value={"status": "ready", "revision": REVISION, "migration": EXPAND, "instance": "pilot-test"})
        with patch.object(release, "request", side_effect=[b"<html></html>", b'{"business":{},"policy":{},"items":[]}']):
            endpoint.deploy(REVISION, EXPAND, "pilot-test")
        self.assertEqual("PATCH", endpoint.api.call_args_list[0].args[1])
        self.assertEqual("POST", endpoint.api.call_args_list[1].args[1])
        self.assertEqual(3, endpoint.api.call_count)

    def test_coolify_application_rejects_a_competing_deployment(self):
        endpoint = release.Coolify({"coolify_api": "https://coolify.invalid/api/v1", "coolify_app": "syntheticapp",
                                   "site": "https://pilot.invalid"}, "test-only")
        app = {"id": 8, "uuid": "syntheticapp", "build_pack": "dockerfile", "git_branch": "main",
               "fqdn": "https://pilot.invalid",
               "git_repository": release.REPOSITORY, "base_directory": "/",
               "dockerfile_location": "/deploy/Dockerfile", "ports_exposes": "8080", "health_check_enabled": True,
               "health_check_path": "/health/ready", "settings": {"is_auto_deploy_enabled": False,
               "is_preview_deployments_enabled": False, "include_source_commit_in_build": True}}
        endpoint.api = Mock(side_effect=[app, [{"application_id": "8"}]])
        with self.assertRaisesRegex(release.ReleaseError, "başka bir deployment"):
            endpoint.application()
        endpoint.api = Mock(return_value=app | {"fqdn": "https://other.invalid"})
        with self.assertRaisesRegex(release.ReleaseError, "domaini"):
            endpoint.application()


if __name__ == "__main__":
    unittest.main()
