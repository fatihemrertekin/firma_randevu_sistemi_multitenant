"""Package exact EF SQL and execute one reviewed, operator-started release."""
import argparse
import configparser
from datetime import datetime, timedelta, timezone
import hashlib
from http.client import HTTPException
from io import BytesIO
from ipaddress import IPv4Address
import json
import os
from pathlib import Path
import re
import shutil
import ssl
import subprocess
import sys
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, HTTPSHandler, ProxyHandler, Request, build_opener
from zipfile import BadZipFile, ZipFile

ROOT = Path(__file__).resolve().parents[1]
MIGRATIONS = ROOT / "src/Server/Infrastructure/Migrations"
REPOSITORY = "fatihemrertekin/firma_randevu_sistemi_multitenant"
BASE = "20261110100257_PublicBookingCreationProof"
SHA = r"[a-f0-9]{40}"
DIGEST = r"[a-f0-9]{64}"
ID = r"[0-9]{14}_[A-Za-z0-9_]+"
RESOURCE = r"[a-z0-9]{10,64}"
HISTORY = """SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C" """
MARKER = """SELECT split_part(setting, '=', 2) FROM pg_db_role_setting,
 LATERAL unnest(setconfig) AS setting WHERE setdatabase = (SELECT oid FROM pg_database WHERE datname = current_database())
 AND setrole = 0 AND starts_with(setting, 'app.release_instance=')"""
LOCK = "SELECT pg_try_advisory_xact_lock(714553, 39271)"
NO_OTHER_CLIENTS = ("NOT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname = current_database() "
                    "AND backend_type = 'client backend' AND pid <> pg_backend_pid())")
ACL_SQL = Path(__file__).with_name("release-schema-check.sql")
RESTORE_ROOT = Path("/var/lib/firma-randevu-rehearsal")
ARCHIVE_LIMIT = 512 * 1024**2
RESTORE_SQL_LIMIT = 16 * 1024**2
PACKAGE_LIMIT = 20 * 1024**2


class ReleaseError(Exception):
    pass


def require(condition, message):
    if not condition:
        raise ReleaseError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def sql_bytes(file):
    return file.read_text(encoding="utf-8-sig").encode("utf-8")


def command(args, *, stage, timeout=60, env=None, data=None, output=None, source=None):
    # Do not surface tool output or arguments that can contain DB data or credentials.
    try:
        result = subprocess.run(args, env=env if env is not None else child_env(), input=data, stdin=source, stdout=output or subprocess.PIPE,
                                stderr=subprocess.PIPE, timeout=timeout, check=False)
    except (OSError, subprocess.TimeoutExpired) as error:
        raise ReleaseError(f"{stage}: timeout veya araç hatası") from error
    if result.returncode:
        sqlstate = re.search(rb"ERROR:\s+([0-9A-Z]{5}):", result.stderr)
        suffix = f", SQLSTATE {sqlstate[1].decode()}" if sqlstate else ""
        raise ReleaseError(f"{stage}: işlem başarısız (çıkış {result.returncode}{suffix})")
    return result.stdout


def child_env():
    return {key: value for key, value in os.environ.items() if key not in ("COOLIFY_TOKEN", "GH_TOKEN")}


def package(directory, revision):
    require(re.fullmatch(SHA, revision), "Tam kaynak SHA gerekli")
    require(command(["git", "rev-parse", "HEAD"], stage="Kaynak").decode().strip() == revision,
            "Checkout ve kaynak SHA eşleşmiyor")
    env = {**child_env(), "DOTNET_ENVIRONMENT": "Development", "ASPNETCORE_ENVIRONMENT": "Development",
           "ConnectionStrings__AppDatabase": "Host=127.0.0.1;Port=1;Database=ef_offline;Username=ef_offline;Timeout=1"}
    ef = ["dotnet", "tool", "run", "dotnet-ef", "migrations"]
    context = ["--project", "src/Server", "--startup-project", "src/Server", "--context", "AppDbContext", "--no-build"]
    ids = command(ef + ["list", "--no-connect", "--json"] + context, env=env, stage="EF migration envanteri")
    ordered = [entry["id"] for entry in json.loads(ids.decode("utf-8-sig"))]
    require(ordered == sorted(set(ordered)) and BASE in ordered and all(re.fullmatch(ID, item) for item in ordered),
            "EF migration envanteri geçersiz")
    command(ef + ["has-pending-model-changes"] + context, env=env, stage="EF model farkı")

    directory.mkdir(parents=True, exist_ok=False)
    grants = sql_bytes(ROOT / "deploy/app-user-grants.sql")
    (directory / "grants.sql").write_bytes(grants)
    policy = json.loads((ROOT / "deploy/release-migrations.json").read_text(encoding="utf-8"))
    manifest = {"revision": revision, "history": ordered, "grants": sha(grants), "migrations": {}}
    for previous, item in zip(ordered[ordered.index(BASE):], ordered[ordered.index(BASE) + 1:]):
        path = directory / f"{item}.sql"
        command(ef + ["script", previous, item, "--no-transactions", "--output", str(path)] + context,
                env=env, stage=f"EF SQL {item}", timeout=120)
        sql = sql_bytes(path)
        path.write_bytes(sql)
        source = sha(sql_bytes(MIGRATIONS / f"{item}.cs") + sql_bytes(MIGRATIONS / f"{item}.Designer.cs"))
        decision = policy.get(item)
        sql_digest = sha(sql)
        if decision and (decision.get("source") != source or decision.get("grants") != manifest["grants"]
                         or decision.get("sql") != sql_digest):
            # A grants revision may supersede an already applied migration review.
            decision = None
        manifest["migrations"][item] = {"sql": sql_digest, "review": decision}
    (directory / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


def load_package(directory, revision):
    raw = (directory / "manifest.json").read_bytes()
    manifest = json.loads(raw)
    require(re.fullmatch(SHA, revision) and manifest["revision"] == revision, "Paket farklı commit için")
    history = manifest["history"]
    require(all(re.fullmatch(ID, item) for item in history) and history == sorted(set(history)) and BASE in history,
            "Paket migration sırası geçersiz")
    tail = history[history.index(BASE) + 1:]
    require(set(tail) == set(manifest["migrations"]), "Paket migration kapsamı geçersiz")
    grants = (directory / "grants.sql").read_bytes()
    require(sha(grants) == manifest["grants"], "Grants sağlama toplamı eşleşmiyor")
    for item in tail:
        sql = (directory / f"{item}.sql").read_bytes()
        require(sha(sql) == manifest["migrations"][item]["sql"],
                "Migration SQL sağlama toplamı eşleşmiyor")
        require(not re.search(rb"(?m)^\s*\\", sql), "SQL paketinde psql meta komutu var")
    return manifest, grants, sha(raw)


def github_api(path, stage, timeout=60):
    token = os.environ.get("GH_TOKEN")
    require(token, "Salt okunur GitHub kimliği için GH_TOKEN gerekli")
    return command(["gh", "api", "--hostname", "github.com", f"repos/{REPOSITORY}/{path}"],
                   stage=stage, timeout=timeout, env=child_env() | {"GH_TOKEN": token, "GH_PROMPT_DISABLED": "1"})


def verify_main(revision):
    ref = json.loads(github_api("git/ref/heads/main", "Güncel main kontrolü"))
    require(ref["object"]["sha"] == revision, "Bu sürüm artık main başı değil; dağıtım durduruldu")


def fetch_ci_package(directory, run_id, revision):
    require(re.fullmatch(SHA, revision) and re.fullmatch(r"[1-9][0-9]{0,19}", run_id),
            "Tam kaynak SHA ve sayısal CI koşusu gerekli")
    verify_main(revision)
    run = json.loads(github_api(f"actions/runs/{run_id}", "Main CI koşusu"))
    require(run["event"] == "push" and run["path"] == ".github/workflows/ci.yml"
            and run["head_branch"] == "main" and run["head_sha"] == revision
            and run["head_repository"]["full_name"] == REPOSITORY
            and run["status"] == "completed" and run["conclusion"] == "success",
            "Başarılı ve tam SHA ile eşleşen main push CI koşusu gerekli")
    name = f"release-{revision}"
    artifacts = json.loads(github_api(f"actions/runs/{run_id}/artifacts?name={name}", "Main CI paketi"))
    require(artifacts["total_count"] == 1 and len(artifacts["artifacts"]) == 1, "Tek bir Main CI paketi gerekli")
    artifact = artifacts["artifacts"][0]
    artifact_id = artifact["id"]
    digest = artifact.get("digest") or ""
    require(artifact["name"] == name and artifact["expired"] is False
            and type(artifact_id) is int and artifact_id > 0
            and 0 < artifact["size_in_bytes"] <= PACKAGE_LIMIT and re.fullmatch(f"sha256:{DIGEST}", digest),
            "CI paketi süresi, boyutu veya arşiv SHA-256 değeri geçersiz")
    archive = github_api(f"actions/artifacts/{artifact_id}/zip", "Main CI arşivi indirme", timeout=120)
    require(len(archive) <= PACKAGE_LIMIT and f"sha256:{sha(archive)}" == digest,
            "Main CI arşivi SHA-256 doğrulaması başarısız")
    with ZipFile(BytesIO(archive)) as contents:
        entries = contents.infolist()
        names = {entry.filename for entry in entries}
        require(len(entries) == len(names) and {"manifest.json", "grants.sql"} <= names
                and all(re.fullmatch(rf"{ID}\.sql", filename) for filename in names - {"manifest.json", "grants.sql"})
                and sum(entry.file_size for entry in entries) <= PACKAGE_LIMIT,
                "CI arşivinin dosya içeriği geçersiz")
        for entry in entries:
            (directory / entry.filename).write_bytes(contents.read(entry))
    manifest, _, manifest_digest = load_package(directory, revision)
    require(names == {"manifest.json", "grants.sql", *(f"{item}.sql" for item in manifest["migrations"])},
            "CI arşivinde beklenmeyen SQL dosyası var")
    return manifest, manifest_digest


def pending(manifest, applied, mode, active_revision):
    history = manifest["history"]
    require(BASE in applied and applied == history[:len(applied)], "Migration geçmişi eksik, ayrışmış veya sürümden ileride")
    missing = history[len(applied):]
    for item in missing:
        review = manifest["migrations"][item]["review"]
        require(review and review.get("mode") in ("expand", "maintenance") and review.get("reason"),
                f"{item}: kaynak ve grants için eşleşen migration incelemesi gerekli")
        if mode == "automatic":
            require(len(missing) == 1 and review["mode"] == "expand" and
                    review.get("evidence") and
                    re.fullmatch(SHA, active_revision or "") and active_revision in review.get("compatible_revisions", []),
                    f"{item}: bakım/onay gerekli veya çalışan imaj için birlikte çalışma kanıtı eksik")
    return missing


def guard(condition, reason):
    # Conditions are drawn from fixed SQL and validated identifiers, never from configured secrets.
    return f"DO $release$ BEGIN IF ({condition}) IS DISTINCT FROM TRUE THEN RAISE EXCEPTION '{reason}'; END IF; END $release$;\n"


def history_guard(history):
    expected = ",".join(f"'{item}'" for item in history)
    return guard(f"ARRAY({HISTORY})::text[] = ARRAY[{expected}]::text[]", "Migration history mismatch")


def transaction_sql(sql):
    # SPI execution inside an explicit transaction refuses embedded transaction control.
    require(all(delimiter not in sql for delimiter in ("$release_sql$", "$release_body$")), "SQL paketi ayracı çakışıyor")
    return "DO $release_body$ BEGIN EXECUTE $release_sql$\n" + sql + "\n$release_sql$; END; $release_body$;\n"


class Database:
    def __init__(self, prefix, connection, env=None):
        self.prefix = prefix
        self.connection = connection
        self.env = env

    def run(self, sql, stage, timeout=60):
        return command(self.prefix + ["psql", "-XqAtw", "-v", "ON_ERROR_STOP=1", "-v", "VERBOSITY=verbose",
                                      "-d", self.connection, "-f", "-"],
                       data=sql.encode("utf-8"), timeout=timeout, stage=stage, env=self.env).decode().splitlines()

    def dump(self, target):
        with target.open("xb") as stream:
            command(self.prefix + ["prlimit", f"--fsize={ARCHIVE_LIMIT}:{ARCHIVE_LIMIT}", "--",
                                   "pg_dump", "--format=custom", "--no-password", "--lock-wait-timeout=5s", "--role=migration_owner",
                                   "-d", self.connection], stage="PostgreSQL yedeği", timeout=600, env=self.env, output=stream)
            stream.flush()
            os.fsync(stream.fileno())


def transition_sql(directory, grants, before, missing, *, target_guard="", maintenance=False, compatible=False):
    begin = "BEGIN;\nSET LOCAL lock_timeout='5s'; SET LOCAL statement_timeout='60s';\n"
    locked = guard(LOCK, "Another migration is running")
    drained = guard(NO_OTHER_CLIENTS, "Database clients still connected")
    # Simultaneous scripts share a database-local lock and compare full history again inside the transaction.
    statements = [begin, locked, target_guard, drained if maintenance else "", "SET LOCAL ROLE migration_owner;\n",
                  "SET LOCAL search_path TO public, pg_catalog;\n", history_guard(before)]
    for item in missing:
        statements.append(transaction_sql((directory / f"{item}.sql").read_text(encoding="utf-8")))
    if missing:
        statements.append(transaction_sql(grants.decode("utf-8")))
        setting = (f"SET app.release_compatibility TO '{before[-1]}:{missing[-1]}'" if compatible
                   else "RESET app.release_compatibility")
        statements.append(f"DO $release$ BEGIN EXECUTE format('ALTER DATABASE %I', current_database()) || "
                          f"$setting$ {setting}$setting$; END; $release$;\n")
    statements.extend(["\n", history_guard(before + missing), ACL_SQL.read_text(encoding="utf-8"), "\nCOMMIT;\n"])
    return "".join(statements)


def transition(db, directory, grants, before, missing, **options):
    db.run(transition_sql(directory, grants, before, missing, **options),
           "Migration ve şema/yetki doğrulaması", timeout=300)


def archive_digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def rehearse_locally(archive, sql, version, digest):
    # The installed restore unit can read this job but cannot modify it or see the backup directory.
    requests = RESTORE_ROOT / "input"
    job = requests / "job"
    require(len(sql) <= RESTORE_SQL_LIMIT, "Restore SQL boyut sınırını aşıyor")
    require(not job.exists(), "Önceki restore girdisi uzlaştırma bekliyor")
    with tempfile.TemporaryDirectory(dir=requests) as temp:
        stage = Path(temp)
        stage.chmod(0o2750)
        sql_file = stage / "migration.sql"
        sql_file.write_bytes(sql)
        request = json.dumps({"nonce": os.urandom(16).hex(), "archive": digest,
                              "sql": sha(sql), "postgres": version}).encode()
        request_file = stage / "request.json"
        request_file.write_bytes(request)
        for file in (sql_file, request_file):
            file.chmod(0o640)
        # The backup and spool are on the same encrypted filesystem, with separate directory permissions.
        os.chown(archive, -1, requests.stat().st_gid)
        archive.chmod(0o640)
        published = False
        try:
            os.link(archive, stage / "backup.dump")
            stage.rename(job)
            published = True
            command(["/usr/bin/sudo", "-n", "/usr/bin/systemctl", "start", "firma-randevu-restore.service"],
                    stage="İzole restore provası", timeout=1090)
            with (RESTORE_ROOT / "result/proof").open("rb") as proof:
                require(proof.read(66) == (sha(request) + "\n").encode("ascii"),
                        "Restore kanıtı bu yedek ve SQL ile eşleşmiyor")
        finally:
            try:
                if published:
                    shutil.rmtree(job)
            finally:
                archive.chmod(0o600)


def backup_and_rehearse(db, directory, config, before, missing, grants, revision, compatible):
    version = db.run("SHOW server_version_num;", "Kaynak PostgreSQL sürümü")
    require(len(version) == 1 and re.fullmatch(r"18\d{4}", version[0]), "PostgreSQL 18 sürümü gerekli")
    backup = Path(config["backup_dir"])
    require(shutil.disk_usage(backup).free >= 2 * ARCHIVE_LIMIT, "Yedek alanı kapasite sınırının altında")
    name = f"{revision}-fr-restore-{os.urandom(8).hex()}"
    target = backup / f"{name}.partial"
    db.dump(target)
    require(0 < target.stat().st_size <= ARCHIVE_LIMIT, "Yedek boş veya boyut sınırını aşıyor")
    digest = archive_digest(target)
    sql = transition_sql(directory, grants, before, missing, compatible=compatible).encode("utf-8")
    rehearse_locally(target, sql, version[0], digest)
    target.rename(target.with_suffix(".dump"))
    print(f"Yedek geri yükleme ve aynı SQL ile prova başarılı; SHA-256 {digest}", flush=True)
    return {"name": target.with_suffix(".dump").name, "sha256": digest}


def retry(operation, seconds):
    deadline = time.monotonic() + seconds
    while True:
        try:
            return operation()
        except ReleaseError:
            if time.monotonic() >= deadline:
                raise
            time.sleep(3)


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, request, fp, code, msg, headers, newurl):
        return None


def request(url, method="GET", payload=None, token=None, ca_file=None):
    endpoint = urlsplit(url)
    require(endpoint.scheme == "https" and endpoint.hostname and not endpoint.username and not endpoint.password,
            "Doğrulanmış HTTPS adresi gerekli")
    headers = {"Accept": "application/json", "Cache-Control": "no-cache"}
    if token:
        headers["Authorization"] = "Bearer " + token
    body = None if payload is None else json.dumps(payload).encode()
    if body is not None:
        headers["Content-Type"] = "application/json"
    try:
        handlers = [NoRedirect()]
        if endpoint.hostname in ("localhost", "127.0.0.1", "::1"):
            handlers.append(ProxyHandler({}))
        if ca_file:
            handlers.append(HTTPSHandler(context=ssl.create_default_context(cafile=ca_file)))
        with build_opener(*handlers).open(Request(url, method=method, data=body, headers=headers), timeout=12) as reply:
            raw = reply.read(2_000_001)
        require(len(raw) <= 2_000_000, "HTTP yanıtı çok büyük")
        return raw
    except HTTPError as error:
        raise ReleaseError(f"HTTP {method} başarısız ({error.code})") from error
    except (URLError, OSError, HTTPException) as error:
        raise ReleaseError(f"HTTP {method} bağlantı hatası veya zaman aşımı") from error


class Coolify:
    def __init__(self, config, token):
        self.base = config["coolify_api"].rstrip("/")
        self.app = config["coolify_app"]
        self.site = config["site"].rstrip("/")
        self.token = token
        self.ca_file = config.get("coolify_ca_file")
        require(self.ca_file is None or (isinstance(self.ca_file, str) and Path(self.ca_file).is_absolute()),
                "Coolify CA dosyasının mutlak yolu gerekli")

    def api(self, path, method="GET", payload=None):
        return json.loads(request(self.base + path, method, payload, self.token, ca_file=self.ca_file))

    def application(self):
        application = self.api(f"/applications/{self.app}")
        settings = application["settings"]
        domains = {item.strip().rstrip("/") for item in (application.get("fqdn") or "").split(",")}
        require(self.site in domains, "Coolify uygulama domaini beklenen pilot HTTPS adresiyle uyuşmuyor")
        require(application["uuid"] == self.app and application["build_pack"] == "dockerfile"
                and application["git_branch"] == "main" and application["git_repository"] in (
                    f"https://github.com/{REPOSITORY}", f"https://github.com/{REPOSITORY}.git",
                    REPOSITORY, f"git@github.com:{REPOSITORY}.git")
                and application["base_directory"] == "/" and application["dockerfile_location"] == "/deploy/Dockerfile"
                and application["ports_exposes"] == "8080" and application["health_check_enabled"] is True
                and application["health_check_path"] == "/health/ready"
                and not application.get("pre_deployment_command") and not application.get("post_deployment_command")
                and settings["is_auto_deploy_enabled"] is False and settings["is_preview_deployments_enabled"] is False
                and settings["include_source_commit_in_build"] is True, "Coolify kaynak, healthcheck veya build ayarı uyuşmuyor")
        active = self.api("/deployments")
        require(isinstance(active, list) and not any(str(item["application_id"]) == str(application["id"]) for item in active),
                "Coolify uygulamasına ait başka bir deployment var")
        return application

    def ready(self):
        return json.loads(request(self.site + "/health/ready"))

    def deploy(self, revision, last, instance, record=None):
        path = f"/applications/{self.app}"
        self.api(path, "PATCH", {"git_commit_sha": revision})
        require(self.application()["git_commit_sha"] == revision, "Coolify kaynak commit sabitlenemedi")
        deployments = self.api("/deploy", "POST", {"uuid": self.app})["deployments"]
        require(len(deployments) == 1 and deployments[0]["resource_uuid"] == self.app, "Coolify deploy hedefi uyuşmuyor")
        deployment = deployments[0]["deployment_uuid"]
        require(re.fullmatch(RESOURCE, deployment), "Coolify deploy kimliği geçersiz")
        if record:
            record(deployment)
        print(f"Coolify deployment {deployment}", flush=True)
        deadline = time.monotonic() + 900
        while time.monotonic() < deadline:
            result = retry(lambda: self.api(f"/deployments/{deployment}"), 25)
            status = result["status"]
            if status == "finished":
                require(result.get("deployment_uuid") == deployment and result.get("commit") == revision,
                        "Coolify tamamlanan deployment commit'i farklı")
                break
            require(status in ("queued", "in_progress"), "Coolify deployment başarısız veya iptal edildi")
            time.sleep(8)
        else:
            raise ReleaseError("Coolify deployment zaman aşımı; aynı isteği otomatik tekrar gönderme")

        def smoke():
            health = self.ready()
            require(health == {"status": "ready", "revision": revision, "migration": last, "instance": instance},
                    "Readiness sürüm, firma veya şema uyuşmazlığı")
            require(b"<html" in request(self.site + "/").lower(), "Uygulama sayfası açılmadı")
            catalog = json.loads(request(self.site + "/api/public-booking/catalog"))
            require(isinstance(catalog, dict) and isinstance(catalog.get("business"), dict)
                    and isinstance(catalog.get("policy"), dict) and isinstance(catalog.get("items"), list),
                    "Rezervasyon kataloğu doğrulanamadı")
        retry(smoke, 90)


def approval(directory, instance, revision, digest):
    data = json.loads((directory / f"{revision}.json").read_bytes())
    deadline = datetime.fromisoformat(data["expires_at"])
    now = datetime.now(timezone.utc)
    require(data["instance"] == instance and data["revision"] == revision and data["manifest_sha256"] == digest
            and data["maintenance"] is True and now < deadline <= now + timedelta(hours=4),
            "Bu sürüm ve hedef için geçerli bakım onayı yok")


def write_journal(path, record):
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as stream:
        json.dump(record, stream)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(stream.name, path)
    if os.name == "posix":
        fd = os.open(path.parent, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(fd)
        finally:
            os.close(fd)


def run_release(db, coolify, directory, config, revision, mode, state, verify_source):
    manifest, grants, digest = load_package(directory, revision)
    instance = config["instance"]
    database = config["database"]
    require(re.fullmatch(RESOURCE, config["coolify_app"]) and re.fullmatch(r"[a-z0-9_-]{3,64}", instance)
            and re.fullmatch(r"[a-z0-9_]{3,63}", database), "Hedef kimliği geçersiz")
    identity = (f"current_database() = '{database}' AND ({MARKER}) = '{instance}' AND "
                "session_user <> 'app_user' AND pg_has_role(session_user, 'migration_owner', 'MEMBER') AND "
                "has_parameter_privilege('migration_owner', 'app.release_compatibility', 'SET') AND "
                "NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = session_user AND rolsuper) AND "
                "(SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid())")
    target_guard = guard(identity, "Release database target or migration role mismatch")
    inspection = target_guard + "SET ROLE migration_owner;\n" + HISTORY + ";"
    mode_is_manual = mode == "maintenance"
    drain_check = guard(NO_OTHER_CLIENTS, "Database clients still connected") if mode_is_manual else ""
    before = db.run(drain_check + inspection, "Hedef DB ve migration geçmişi")
    require(BASE in before and before == manifest["history"][:len(before)], "Hedef migration geçmişi ayrışmış")
    application = coolify.application()
    active = None
    if not mode_is_manual and len(manifest["history"]) > len(before):
        ready = coolify.ready()
        require(ready.get("instance") == instance and ready.get("migration") == before[-1],
                "Çalışan imaj ile hedef DB eşleşmiyor")
        active = ready.get("revision")
    missing = pending(manifest, before, mode, active)
    if mode_is_manual:
        approval(Path(config["approval_dir"]), instance, revision, digest)
        require(application["status"].split(":")[0] == "exited", "Bakım geçişinde uygulama durdurulmuş olmalı")
    backup = None
    if missing:
        print(f"{len(missing)} migration için yedek ve geri yükleme provası", flush=True)
        backup = backup_and_rehearse(db, directory, config, before, missing, grants, revision, not mode_is_manual)
    if mode_is_manual:
        approval(Path(config["approval_dir"]), instance, revision, digest)
        require(coolify.application()["status"].split(":")[0] == "exited", "Uygulama bakım sırasında açılmış")
    elif missing:
        require(coolify.ready() == ready, "Yedek sırasında çalışan sürüm veya şema değişmiş")
    if not mode_is_manual:
        coolify.application()
    require(load_package(directory, revision)[2] == digest, "Restore sonrasında migration paketi değişti")
    verify_source()
    report = state / "incomplete.json"
    record = {"revision": revision, "instance": instance, "mode": mode, "manifest_sha256": digest,
              "expected_before": before, "expected_after": manifest["history"], "backup": backup}
    write_journal(report, record | {"phase": "db_transaction"})
    transition(db, directory, grants, before, missing, target_guard=target_guard, maintenance=mode_is_manual,
               compatible=not mode_is_manual)
    write_journal(report, record | {"phase": "db_confirmed"})
    verify_source()
    write_journal(report, record | {"phase": "coolify_request"})
    coolify.deploy(revision, manifest["history"][-1], instance, lambda deployment: write_journal(
        report, record | {"phase": "coolify_deployment", "deployment_uuid": deployment}))
    require(db.run(inspection, "Dağıtım sonrası DB geçmişi") == manifest["history"],
            "Dağıtım sonrası migration geçmişi uyuşmuyor")
    report.unlink()
    print("Dağıtım, migration geçmişi ve uygulama kontrolleri başarılı", flush=True)


def docker_route(host):
    route = json.loads(command(["/usr/bin/sudo", "-n", "/opt/firma-randevu/resolve-postgres-route.py"],
                               stage="PostgreSQL Docker adresi", timeout=6))
    require(route["host"] == host and re.fullmatch(DIGEST, route["container_id"]),
            "PostgreSQL Docker hedefi ve TLS adı uyuşmuyor")
    require(str(IPv4Address(route["address"])) == route["address"], "PostgreSQL Docker adresi geçersiz")
    return route


def postgres_environment(config):
    servicefile = Path(config["pgservicefile"])
    passfile = Path(config["pgpassfile"])
    require(all(path.is_file() and not path.stat().st_mode & 0o077 for path in (servicefile, passfile)),
            "Özel libpq bağlantı dosyaları gerekli")
    services = configparser.ConfigParser(interpolation=None)
    try:
        services.read(servicefile, encoding="utf-8")
    except configparser.Error:
        raise ReleaseError("fr-release bağlantı profili geçersiz") from None
    service = services["fr-release"]
    host = service.get("host", "")
    port = service.get("port", "5432")
    route_mode = config.get("postgres_route", "dns")
    require(route_mode in ("dns", "docker"), "PostgreSQL adres çözümleme ayarı geçersiz")
    require(not services.defaults() and all("\n" not in value for value in service.values())
            and service.get("sslmode") == "verify-full" and bool(re.fullmatch(r"[A-Za-z0-9:.][A-Za-z0-9.:-]*", host))
            and re.fullmatch(r"[0-9]{1,5}", port) and 0 < int(port) <= 65535
            and service.get("sslrootcert") and service.get("dbname") == config["database"]
            and service.get("user") not in (None, "", "app_user", "postgres")
            and set(service) <= {"host", "port", "dbname", "user", "sslmode", "sslrootcert"},
            "fr-release profili TLS verify-full, tek hedef ve sabit hostaddr içermeyen bağlantı ayarları gerektirir")
    env = {key: value for key, value in child_env().items() if not key.startswith("PG")}
    # Pass only validated values so configparser and libpq cannot interpret one profile differently.
    env.update(PGHOST=host, PGPORT=port, PGDATABASE=service["dbname"], PGUSER=service["user"],
               PGSSLROOTCERT=service["sslrootcert"], PGPASSFILE=str(passfile), PGCONNECT_TIMEOUT="5",
               PGSSLMODE="verify-full", PGGSSENCMODE="disable", PGAPPNAME="firma-randevu-release", PGCLIENTENCODING="UTF8")
    route = None
    if route_mode == "docker":
        require(port == "5432", "PostgreSQL Docker hedefi 5432 portunu gerektirir")
        route = docker_route(host)
        env["PGHOSTADDR"] = route["address"]
    return env, route


def release(directory, revision, mode, config_file):
    import fcntl
    from release_capacity import snapshot

    os.umask(0o077)
    require(Path("/sys/fs/cgroup/cgroup.controllers").is_file(), "cgroup v2 gerekli")
    require(not config_file.is_symlink() and config_file.stat().st_uid == 0 and not config_file.stat().st_mode & 0o022,
            "Runner hedef yapılandırması root tarafından korunmalı")
    config = json.loads(config_file.read_bytes())
    require(re.fullmatch(SHA, revision), "Tam kaynak SHA gerekli")
    state = Path(config["state_dir"])
    require(state.is_dir() and not state.stat().st_mode & 0o077, "Sürüm durum dizini özel olmalı")
    backup = Path(config["backup_dir"])
    require(backup.is_dir() and not backup.stat().st_mode & 0o077, "Yedek dizini özel olmalı")
    require(os.path.ismount(RESTORE_ROOT) and backup.resolve().is_relative_to(RESTORE_ROOT / "backups")
            and backup.stat().st_dev == RESTORE_ROOT.stat().st_dev != Path("/").stat().st_dev,
            "Yedek ve restore girdisi ayrı kotalı dosya sisteminde olmalı")
    if mode == "maintenance":
        approval_root = Path(config["approval_dir"])
        permit = approval_root / f"{revision}.json"
        require(all(not path.is_symlink() and path.stat().st_uid == 0 and not path.stat().st_mode & 0o022
                    for path in (approval_root, permit)), "Bakım onayı root tarafından korunmalı")

    def verify_source():
        verify_main(revision)
        if route is not None:
            require(docker_route(route["host"]) == route,
                    "PostgreSQL konteyneri release sırasında değişti; işlem durduruldu")

    with (RESTORE_ROOT / "input/host.lock").open("a") as host_lock, (state / "release.lock").open("a") as lock:
        try:
            fcntl.flock(host_lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError as error:
            raise ReleaseError("Bu sunucuda başka bir sürüm işlemi çalışıyor") from error
        require(not (state / "incomplete.json").exists(), "Önceki işlem belirsiz; operatör uzlaştırması gerekli")
        capacity = snapshot()
        require(capacity["cpu_count"] >= 2 and capacity["mem_available_mib"] >= 1536
                and capacity["root_free_mib"] >= 10240, "Sunucu CPU, RAM veya sistem diski bütçesi yetersiz")
        verify_main(revision)
        env, route = postgres_environment(config)
        run_release(Database([], "", env), Coolify(config, os.environ["COOLIFY_TOKEN"]),
                    directory, config, revision, mode, state, verify_source)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("operation", choices=("package", "fetch", "release"))
    parser.add_argument("--directory", type=Path)
    parser.add_argument("--revision", required=True)
    parser.add_argument("--ci-run")
    parser.add_argument("--config", type=Path)
    args = parser.parse_args()
    if __name__ == "__main__" and args.operation == "release":
        parser.error("MT production release kapalı.")
    if (args.operation in ("package", "fetch")) != (args.directory is not None):
        parser.error("--directory yalnız package ve fetch için zorunlu")
    if (args.operation == "release") != (args.config is not None):
        parser.error("--config yalnız release için zorunlu")
    if (args.operation != "package") != bool(args.ci_run):
        parser.error("--ci-run yalnız fetch ve release için zorunlu")
    try:
        if args.operation == "package":
            package(args.directory.resolve(), args.revision)
        else:
            os.umask(0o077)
            with tempfile.TemporaryDirectory(prefix="fr-release-") as temporary:
                directory = Path(temporary)
                manifest, digest = fetch_ci_package(directory, args.ci_run, args.revision)
                if args.operation == "fetch":
                    shutil.copytree(directory, args.directory)
                    print(json.dumps({"revision": args.revision, "ci_run": args.ci_run,
                                      "migration": manifest["history"][-1], "manifest_sha256": digest}))
                else:
                    release(directory, args.revision, "maintenance", args.config)
    except ReleaseError as error:
        print(f"Sürüm durduruldu. {error}", file=sys.stderr)
        return 1
    except (ValueError, OSError, KeyError, TypeError, AttributeError, BadZipFile, subprocess.SubprocessError):
        print("Sürüm durduruldu. Sürüm dosyası, yerel yapılandırma veya API yanıtı geçersiz.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
