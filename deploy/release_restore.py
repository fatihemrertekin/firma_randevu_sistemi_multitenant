"""Run a single PostgreSQL rehearsal inside the installed isolated service."""
import hashlib
import json
import os
from pathlib import Path
import pwd
import re
import shlex
import sys
import tempfile

from production_release import ARCHIVE_LIMIT, RESTORE_ROOT, RESTORE_SQL_LIMIT, Database, ReleaseError, command, require, sha


def rehearse(root, scratch):
    require(os.getuid() != 0 and not (root / "input/job").is_symlink(), "Restore kullanıcı veya girdi sınırı geçersiz")
    stage = root / "input/job"
    with (stage / "request.json").open("rb") as request:
        raw = request.read(4097)
    require(len(raw) <= 4096, "Restore istek boyut sınırını aşıyor")
    job = json.loads(raw)
    with (stage / "migration.sql").open("rb") as query:
        sql = query.read(RESTORE_SQL_LIMIT + 1)
    require(len(sql) <= RESTORE_SQL_LIMIT and sha(sql) == job["sql"] and re.fullmatch(r"18\d{4}", job["postgres"]),
            "Restore girdisi geçersiz")
    role = pwd.getpwuid(os.getuid()).pw_name
    require(re.fullmatch(r"[a-z_][a-z0-9_-]*", role), "Restore kullanıcısı geçersiz")
    pg_env = {"PATH": "/usr/lib/postgresql/18/bin:/usr/local/bin:/usr/bin:/bin",
              "PGCLIENTENCODING": "UTF8", "LC_ALL": "C"}

    def pg(*args, **options):
        return command(list(args), env=pg_env, **options)

    with (stage / "backup.dump").open("rb") as archive, tempfile.TemporaryDirectory(dir=scratch) as run:
        require(0 < os.fstat(archive.fileno()).st_size <= ARCHIVE_LIMIT and
                hashlib.file_digest(archive, "sha256").hexdigest() == job["archive"], "Yedek özeti veya boyutu hatalı")
        archive.seek(0)
        data = str(Path(run) / "pgdata")
        pg("initdb", "-D", data, "--username", role, "--auth-local=peer", "--auth-host=reject",
           "--encoding=UTF8", "--locale=C", stage="İzole PostgreSQL başlatma")
        options = ("-c listen_addresses='' -c unix_socket_directories=" + shlex.quote(run) +
                   " -c unix_socket_permissions=0700 -c shared_buffers=64MB -c max_connections=10"
                   " -c work_mem=4MB -c maintenance_work_mem=64MB -c max_parallel_workers=0"
                   " -c max_parallel_maintenance_workers=0")
        try:
            pg("pg_ctl", "-D", data, "-w", "-t", "25", "-l", str(Path(run) / "postgres.log"), "-o", options,
               "start", stage="İzole PostgreSQL başlangıcı")
            db = Database([], f"dbname=postgres user={role} host={run}", pg_env)
            require(db.run("SHOW server_version_num;", "Restore sürümü") == [job["postgres"]],
                    "Restore ve kaynak PostgreSQL patch sürümleri farklı")
            db.run('CREATE ROLE migration_owner NOLOGIN; CREATE ROLE app_user LOGIN; '
                   'GRANT SET ON PARAMETER "app.release_compatibility" TO migration_owner; '
                   'CREATE DATABASE restorecheck OWNER migration_owner;', "Restore izole roller")
            db.connection = f"dbname=restorecheck user={role} host={run}"
            db.run("REVOKE ALL ON DATABASE restorecheck FROM PUBLIC; GRANT CONNECT ON DATABASE restorecheck TO app_user;",
                   "Restore DB sınırları")
            pg("pg_restore", "-d", db.connection, "--exit-on-error", "--single-transaction", "--no-owner",
               "--no-privileges", "--role=migration_owner", source=archive, stage="Yedeği geri yükle", timeout=600)
            db.run(sql.decode("utf-8"), "Restore provası", timeout=300)
        finally:
            if (Path(data) / "postmaster.pid").exists():
                pg("pg_ctl", "-D", data, "-w", "-t", "15", "-m", "fast", "stop", stage="Restore PostgreSQL kapatma")
    with tempfile.NamedTemporaryFile(mode="w", encoding="ascii", dir=root / "result", delete=False) as proof:
        proof.write(sha(raw) + "\n")
    os.chmod(proof.name, 0o640)
    os.replace(proof.name, root / "result/proof")


if __name__ == "__main__":
    os.umask(0o077)
    try:
        rehearse(RESTORE_ROOT, Path("/run/firma-randevu-restore"))
    except (ReleaseError, OSError, ValueError, KeyError, TypeError):
        print("İzole PostgreSQL provası durduruldu", file=sys.stderr)
        sys.exit(1)
