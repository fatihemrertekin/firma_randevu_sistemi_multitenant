"""Refresh signed Gmail CRLs and report whether the mounted generation is current."""
import argparse
from contextlib import contextmanager
from datetime import datetime, timedelta, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import tempfile
from types import SimpleNamespace
from urllib.request import ProxyHandler, Request, build_opener

from prepare_smtp_crl_snapshot import (
    MAX_CRL_BYTES,
    RejectRedirects,
    stage,
)

REFRESH_MAX_AGE = timedelta(hours=8)
EXPIRY_WARNING = timedelta(hours=24)
CACHE_NAME = re.compile(r"[a-f0-9]{8}\.[a-f0-9]{8}\.crl")
DIGEST = re.compile(r"[a-f0-9]{64}")
HC_URL = re.compile(r"https://hc-ping\.com/[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}")


def utcnow():
    return datetime.now(timezone.utc)


def private_directory(path, *, state=False):
    info = path.lstat()
    if (path.resolve() != path or not stat.S_ISDIR(info.st_mode)
            or info.st_uid != os.geteuid() or info.st_mode & (0o077 if state else 0o022)):
        raise ValueError("Unsafe CRL directory")


def timestamp(value):
    result = datetime.fromisoformat(value)
    if result.utcoffset() != timedelta(0):
        raise ValueError("CRL time must use UTC")
    return result


def limited_file(path, maximum):
    with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), "rb") as stream:
        info = os.fstat(stream.fileno())
        if (not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid()
                or info.st_nlink != 1 or info.st_mode & 0o022 or not 0 < info.st_size <= maximum):
            raise ValueError("Unsafe CRL file")
        result = stream.read(maximum + 1)
        if len(result) > maximum:
            raise ValueError("CRL file size changed")
        return result


def load_snapshot(directory):
    private_directory(directory)
    record = json.loads(limited_file(directory / "snapshot.json", 16 * 1024))
    entries = record["entries"]
    if not isinstance(entries, list) or not 2 <= len(entries) <= 4:
        raise ValueError("Incomplete CRL snapshot")

    names = set()
    urls = set()
    for entry in entries:
        if set(entry) != {"cacheName", "url", "number", "lastUpdate", "nextUpdate", "sha256"}:
            raise ValueError("Invalid CRL entry")
        name = entry["cacheName"]
        if (not CACHE_NAME.fullmatch(name) or name in names or entry["url"] in urls
                or type(entry["number"]) is not int or entry["number"] < 0
                or not DIGEST.fullmatch(entry["sha256"])
                or timestamp(entry["lastUpdate"]) >= timestamp(entry["nextUpdate"])):
            raise ValueError("Invalid CRL inventory")
        if hashlib.sha256(limited_file(directory / name, MAX_CRL_BYTES * 2)).hexdigest() != entry["sha256"]:
            raise ValueError("CRL snapshot integrity failure")
        names.add(name)
        urls.add(entry["url"])
    if {item.name for item in directory.iterdir()} != names | {"snapshot.json"}:
        raise ValueError("Unexpected CRL snapshot entry")
    summary = sorted(entries, key=lambda item: item["cacheName"])
    fingerprint = hashlib.sha256(json.dumps(summary, sort_keys=True).encode()).hexdigest()
    return fingerprint, min(timestamp(item["nextUpdate"]) for item in entries)


def write_record(directory, filename, record):
    with tempfile.NamedTemporaryFile(dir=directory, prefix=".status-", delete=False) as temp:
        candidate = Path(temp.name)
        try:
            temp.write(json.dumps(record, sort_keys=True).encode())
            temp.flush()
            os.fsync(temp.fileno())
            candidate.replace(directory / filename)
        finally:
            candidate.unlink(missing_ok=True)


def state_record(directory):
    path = directory / "refresh.json"
    if not path.exists() and not path.is_symlink():
        return {}
    record = json.loads(limited_file(path, 8192))
    if not isinstance(record, dict) or set(record) - {"latest", "lastSuccess", "lastAttempt", "status"}:
        raise ValueError("Invalid CRL refresh state")
    latest = record.get("latest")
    if latest is not None and not DIGEST.fullmatch(latest):
        raise ValueError("Invalid CRL generation")
    return record


@contextmanager
def refresh_lock(state):
    import fcntl

    with os.fdopen(os.open(state / ".lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW | os.O_NONBLOCK, 0o600), "rb+") as stream:
        lock = os.fstat(stream.fileno())
        if not stat.S_ISREG(lock.st_mode) or lock.st_uid != os.geteuid() or lock.st_mode & 0o077:
            raise ValueError("Invalid CRL refresh lock")
        fcntl.flock(stream, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


def refresh(state, active, probe, trust, openssl, *, build=stage, now=utcnow):
    private_directory(state, state=True)
    with refresh_lock(state):
        previous = state_record(state)
        generations = state / "generations"
        generations.mkdir(mode=0o700, exist_ok=True)
        private_directory(generations, state=True)
        attempt = now().isoformat()
        try:
            floor = generations / previous["latest"] if previous.get("latest") else active
            if floor.exists() or previous.get("latest"):
                load_snapshot(floor)
                prior_record = floor / "snapshot.json"
            else:
                prior_record = None
            with tempfile.TemporaryDirectory(prefix=".prepare-", dir=state) as scratch:
                output = Path(scratch) / "snapshot"
                build(SimpleNamespace(probe=probe, app_trust=trust, openssl=openssl,
                                      previous=prior_record, output=output))
                fingerprint, expires = load_snapshot(output)
                if expires <= now():
                    raise ValueError("Refreshed CRLs have expired")
                published = generations / fingerprint
                if published.exists():
                    if load_snapshot(published)[0] != fingerprint:
                        raise ValueError("Existing CRL generation differs")
                else:
                    output.rename(published)
                # Generation members are immutable. Only this small selector changes.
                write_record(state, "refresh.json", {"latest": fingerprint, "status": "ok", "lastAttempt": attempt,
                                    "lastSuccess": now().isoformat()})
            return "CRL_REFRESH_OK"
        except Exception:
            write_record(state, "refresh.json", previous | {"lastAttempt": attempt, "status": "failed"})
            raise


def diagnose(state, active, now):
    private_directory(state, state=True)
    record = state_record(state)
    try:
        current, expiry = load_snapshot(active)
    except (OSError, ValueError, KeyError, TypeError):
        return "CRL_ACTIVE_INVALID"
    if expiry <= now:
        return "CRL_ACTIVE_EXPIRED"
    if expiry - now <= EXPIRY_WARNING:
        return "CRL_ACTIVE_EXPIRING"
    if record.get("status") == "failed":
        return "CRL_REFRESH_FAILED"
    if not record.get("lastSuccess") or not timedelta(0) <= now - timestamp(record["lastSuccess"]) <= REFRESH_MAX_AGE:
        return "CRL_REFRESH_MISSING_OR_LATE"
    if current != record.get("latest"):
        return "CRL_ACTIVATION_REQUIRED"
    try:
        observed = json.loads(limited_file(state / "active-runtime.json", 2048))
        if (set(observed) != {"snapshot", "verifiedAt"} or observed["snapshot"] != current
                or timestamp(observed["verifiedAt"]) > now
                or timestamp(observed["verifiedAt"]) >= expiry):
            return "CRL_RUNTIME_PROOF_REQUIRED"
    except (OSError, ValueError, KeyError, TypeError):
        return "CRL_RUNTIME_PROOF_REQUIRED"
    return "CRL_HEALTHY"


def record_runtime(state, active, proof_file, now):
    """Acknowledge a separately measured, fresh App startup and no-AUTH STARTTLS observation."""
    private_directory(state, state=True)
    with refresh_lock(state):
        current, expiry = load_snapshot(active)
        proof = json.loads(limited_file(proof_file, 2048))
        observed = timestamp(proof["verifiedAt"])
        if (set(proof) != {"snapshot", "verifiedAt", "starttls", "authenticated"}
                or proof["snapshot"] != current or proof["starttls"] is not True
                or proof["authenticated"] is not False
                or not timedelta(0) <= now - observed <= timedelta(minutes=30)
                or now >= expiry or state_record(state).get("latest") != current):
            raise ValueError("CRL runtime proof does not match the active snapshot")
        write_record(state, "active-runtime.json", {"snapshot": current, "verifiedAt": observed.isoformat()})


def healthchecks_signal(credential, success, *, opener=None):
    url = limited_file(credential, 128).decode("ascii").strip()
    if not HC_URL.fullmatch(url):
        raise ValueError("Invalid CRL heartbeat credential")
    client = opener or build_opener(ProxyHandler({}), RejectRedirects())
    with client.open(Request(url + ("" if success else "/fail"), data=b"", method="POST"), timeout=10) as response:
        if response.status != 200:
            raise OSError("CRL heartbeat failed")


def monitor(state, active, credential, *, signal=healthchecks_signal, now=utcnow, emit=print):
    try:
        status = diagnose(state, active, now())
    except (OSError, ValueError, KeyError, TypeError):
        status = "CRL_MONITOR_STATE_INVALID"
    emit(status)
    success = status == "CRL_HEALTHY"
    if credential is not None:
        try:
            signal(credential, success)
        except Exception:
            emit("CRL_HEARTBEAT_DELIVERY_FAILED")
            return 1
    return 0 if success else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--state", type=Path, required=True)
    parser.add_argument("--active", type=Path, required=True)
    commands = parser.add_subparsers(dest="action", required=True)
    update = commands.add_parser("refresh")
    update.add_argument("--probe", type=Path, required=True)
    update.add_argument("--app-trust", type=Path, required=True)
    update.add_argument("--openssl", default="/usr/bin/openssl")
    watch = commands.add_parser("monitor")
    watch.add_argument("--systemd-heartbeat", action="store_true")
    activation = commands.add_parser("record-active")
    activation.add_argument("--proof", type=Path, required=True)
    args = parser.parse_args()
    if args.action == "refresh":
        try:
            print(refresh(args.state, args.active, args.probe, args.app_trust, args.openssl))
            return 0
        except Exception:
            print("CRL_REFRESH_FAILED")
            return 1
    if args.action == "record-active":
        try:
            record_runtime(args.state, args.active, args.proof, utcnow())
            print("CRL_RUNTIME_PROOF_RECORDED")
            return 0
        except Exception:
            print("CRL_RUNTIME_PROOF_REJECTED")
            return 1
    if args.systemd_heartbeat:
        credentials = os.environ.get("CREDENTIALS_DIRECTORY")
        if not credentials:
            print("CRL_HEARTBEAT_CREDENTIAL_MISSING")
            return 1
        credential = Path(credentials) / "smtp-crl-healthchecks"
    else:
        credential = None
    return monitor(args.state, args.active, credential)


if __name__ == "__main__":
    raise SystemExit(main())
