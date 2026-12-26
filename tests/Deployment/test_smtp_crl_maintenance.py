import hashlib
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "deploy"))

import maintain_smtp_crls as maintenance


BASE = datetime(2026, 12, 26, 5, tzinfo=timezone.utc)


def snapshot(target, number=1, valid_hours=72):
    target.mkdir()
    entries = []
    for index in range(2):
        filename = f"{index:08x}.00000001.crl"
        payload = f"synthetic CRL {index} number {number}".encode()
        (target / filename).write_bytes(payload)
        entries.append({
            "cacheName": filename,
            "url": f"http://c.pki.goog/lab/{index}.crl",
            "number": number,
            "lastUpdate": (BASE - timedelta(hours=3)).isoformat(),
            "nextUpdate": (BASE + timedelta(hours=valid_hours)).isoformat(),
            "sha256": hashlib.sha256(payload).hexdigest(),
        })
    (target / "snapshot.json").write_text(json.dumps({"entries": entries}), encoding="utf-8")


class RefreshMonitoringTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.workspace = Path(temporary.name).resolve()
        self.state = self.workspace / "state"
        self.state.mkdir(mode=0o700)
        self.active = self.workspace / "active"
        snapshot(self.active)
        self.signal_log = []
        self.journal = []
        self.credential = self.workspace / "credential"
        self.record_runtime()

    def record_runtime(self):
        fingerprint = maintenance.load_snapshot(self.active)[0]
        (self.state / "active-runtime.json").write_text(
            json.dumps({"snapshot": fingerprint, "verifiedAt": BASE.isoformat()}), encoding="utf-8",
        )

    def refresh(self, number=1, now=BASE):
        def build(args):
            if not args.previous or not args.previous.is_file():
                raise AssertionError("Existing signed generation must be the rollback floor")
            snapshot(args.output, number)
        return maintenance.refresh(self.state, self.active, self.workspace / "probe",
                                   self.workspace / "trust", "/unused", build=build, now=lambda: now)

    def monitor(self, now=BASE, signal=None):
        def receive(credential, success):
            self.signal_log.append((credential, success))
        return maintenance.monitor(self.state, self.active, self.credential, now=lambda: now,
                                   signal=signal or receive, emit=self.journal.append)

    def test_unchanged_refresh_keeps_one_generation_and_sends_healthy_heartbeat(self):
        self.assertEqual("CRL_REFRESH_OK", self.refresh())
        self.assertEqual("CRL_REFRESH_OK", self.refresh(now=BASE + timedelta(hours=6)))
        self.assertEqual(1, len(list((self.state / "generations").iterdir())))
        self.assertEqual(0, self.monitor(BASE + timedelta(hours=6)))
        self.assertEqual([(self.credential, True)], self.signal_log)

    def test_renewal_stages_immutably_and_requires_active_generation_change(self):
        self.refresh()
        old_fingerprint, _ = maintenance.load_snapshot(self.active)
        self.refresh(number=2)
        current = maintenance.state_record(self.state)["latest"]
        self.assertNotEqual(old_fingerprint, current)
        self.assertEqual(old_fingerprint, maintenance.load_snapshot(self.active)[0])
        self.assertEqual(1, self.monitor())
        self.assertIn("CRL_ACTIVATION_REQUIRED", self.journal)
        self.assertEqual((self.credential, False), self.signal_log[-1])
        self.active.rename(self.workspace / "old")
        shutil.copytree(self.state / "generations" / current, self.active)
        self.assertEqual(1, self.monitor())
        self.assertEqual("CRL_RUNTIME_PROOF_REQUIRED", self.journal[-1])
        self.record_runtime()
        self.assertEqual(0, self.monitor())
        self.assertEqual((self.credential, True), self.signal_log[-1])
        self.assertEqual(old_fingerprint, maintenance.load_snapshot(self.workspace / "old")[0])

    def test_download_failure_preserves_previous_generation_and_alarms(self):
        self.refresh()
        previous = maintenance.state_record(self.state)
        def unavailable(_):
            raise TimeoutError("internal dummy secret must never surface")
        with self.assertRaises(TimeoutError):
            maintenance.refresh(self.state, self.active, Path("probe"), Path("trust"), "/unused",
                                now=lambda: BASE + timedelta(hours=6), build=unavailable)
        self.assertEqual(previous["latest"], maintenance.state_record(self.state)["latest"])
        self.assertEqual(previous["lastSuccess"], maintenance.state_record(self.state)["lastSuccess"])
        self.assertEqual(1, self.monitor(BASE + timedelta(hours=6)))
        self.assertEqual(["CRL_REFRESH_FAILED"], self.journal)
        self.assertFalse(self.signal_log[-1][1])
        self.refresh(now=BASE + timedelta(hours=7))
        self.assertEqual(0, self.monitor(BASE + timedelta(hours=7)))

    def test_skipped_refresh_stale_or_expired_snapshot_reports_failure(self):
        self.assertEqual(1, self.monitor())
        self.assertEqual("CRL_REFRESH_MISSING_OR_LATE", self.journal[-1])
        self.refresh()
        self.assertEqual(1, self.monitor(BASE + timedelta(hours=9)))
        self.assertEqual("CRL_REFRESH_MISSING_OR_LATE", self.journal[-1])
        self.assertEqual(1, self.monitor(BASE + timedelta(hours=49)))
        self.assertEqual("CRL_ACTIVE_EXPIRING", self.journal[-1])
        self.assertEqual(1, self.monitor(BASE + timedelta(hours=72)))
        self.assertEqual("CRL_ACTIVE_EXPIRED", self.journal[-1])

    def test_altered_or_symlinked_cache_fails_closed(self):
        self.refresh()
        leaf = self.active / "00000000.00000001.crl"
        leaf.write_text("corrupted", encoding="ascii")
        self.assertEqual(1, self.monitor())
        self.assertEqual("CRL_ACTIVE_INVALID", self.journal[-1])
        leaf.unlink()
        leaf.symlink_to(self.active / "00000001.00000001.crl")
        self.assertEqual(1, self.monitor())
        self.assertEqual("CRL_ACTIVE_INVALID", self.journal[-1])

    def test_heartbeat_transport_failure_is_reported_without_leaking_secret(self):
        self.refresh()
        def unavailable(*_):
            raise OSError("pretend credential")
        self.assertEqual(1, self.monitor(signal=unavailable))
        self.assertEqual(["CRL_HEALTHY", "CRL_HEARTBEAT_DELIVERY_FAILED"], self.journal)

    def test_healthchecks_requests_only_post_to_expected_success_and_fail_paths(self):
        url = "https://hc-ping.com/00000000-0000-4000-8000-000000000000"
        self.credential.write_text(url, encoding="ascii")
        self.credential.chmod(0o600)
        seen = []

        class Reply:
            status = 200
            def __enter__(self):
                return self
            def __exit__(self, *_):
                return False

        class Sink:
            def open(self, request, timeout):
                seen.append((request.full_url, request.get_method(), request.data, timeout))
                return Reply()

        maintenance.healthchecks_signal(self.credential, True, opener=Sink())
        maintenance.healthchecks_signal(self.credential, False, opener=Sink())
        self.assertEqual([(url, "POST", b"", 10), (url + "/fail", "POST", b"", 10)], seen)
        self.credential.write_text("https://hc-ping.com.example.invalid/token", encoding="ascii")
        with self.assertRaises(ValueError):
            maintenance.healthchecks_signal(self.credential, False, opener=Sink())
        self.assertEqual(2, len(seen))

    def test_current_disk_without_runtime_receipt_fails_closed(self):
        self.refresh()
        (self.state / "active-runtime.json").unlink()
        self.assertEqual(1, self.monitor())
        self.assertEqual("CRL_RUNTIME_PROOF_REQUIRED", self.journal[-1])
        self.assertEqual((self.credential, False), self.signal_log[-1])


    def test_runtime_receipt_requires_recent_unauthenticated_starttls_for_the_exact_generation(self):
        self.refresh()
        (self.state / "active-runtime.json").unlink()
        proof = self.workspace / "probe.json"
        digest = maintenance.load_snapshot(self.active)[0]
        content = {"snapshot": digest, "verifiedAt": BASE.isoformat(), "starttls": True, "authenticated": False}
        for invalid in ({"snapshot": "a" * 64}, {"authenticated": True}, {"starttls": False},
                        {"verifiedAt": (BASE - timedelta(minutes=31)).isoformat()}):
            proof.write_text(json.dumps(content | invalid), encoding="utf-8")
            with self.assertRaises(ValueError):
                maintenance.record_runtime(self.state, self.active, proof, BASE)
        self.assertFalse((self.state / "active-runtime.json").exists())
        proof.write_text(json.dumps(content), encoding="utf-8")
        maintenance.record_runtime(self.state, self.active, proof, BASE)
        self.assertEqual(0, self.monitor())


    def test_overlapping_refresh_is_rejected(self):
        with maintenance.refresh_lock(self.state):
            with self.assertRaises(BlockingIOError):
                self.refresh()
        self.assertEqual("CRL_REFRESH_OK", self.refresh())


if __name__ == "__main__":
    unittest.main(verbosity=2)
