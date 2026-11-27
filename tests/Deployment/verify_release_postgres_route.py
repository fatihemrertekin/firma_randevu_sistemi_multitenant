"""Recreate a synthetic TLS PostgreSQL target on an unpublished Docker network."""
import argparse
from ipaddress import IPv4Network
import json
from pathlib import Path
import runpy
import secrets

from verify_production_release import failed, release


def verify(context):
    prefix = ["docker", "--config", str(Path.home() / ".docker"), "--context", context]
    resolve = runpy.run_path(str(release.ROOT / "deploy/resolve-postgres-route.py"))["resolve"]
    fixture = "fr-route-" + secrets.token_hex(5)
    hostname = fixture + "-db"
    client = fixture + "-client"
    password = secrets.token_hex(16)

    def docker(*args, data=None):
        return release.command(prefix + list(args), stage="İzole Docker bağlantı testi", data=data)

    def put(container, path, data):
        docker("exec", "-i", container, "sh", "-ec", 'umask 077; cat > "$1"', "fixture", path, data=data)

    subnet = IPv4Network(f"10.248.{secrets.randbelow(256)}.{16 * secrets.randbelow(16)}/28")
    docker("network", "create", "--internal", "--subnet", str(subnet), fixture)
    containers = []
    try:
        config = {"container": hostname, "network": fixture}
        docker("run", "-d", "--name", client, "--network", fixture, "--ip", str(subnet[2]),
               "--entrypoint", "sleep", "fr-release-native-postgres:acceptance", "300")
        containers.append(client)
        docker("exec", client, "sh", "-ec",
               "openssl req -x509 -newkey rsa:2048 -nodes -days 1 -keyout /tmp/key -out /tmp/ca.pem "
               f"-subj /CN={hostname} -addext subjectAltName=DNS:{hostname},IP:127.0.0.1")
        certificate = docker("exec", client, "cat", "/tmp/ca.pem")
        key = docker("exec", client, "cat", "/tmp/key")
        put(client, "/tmp/service.conf", f"""[fr-release]
host={hostname}
port=5432
sslmode=verify-full
sslrootcert=/tmp/ca.pem
dbname=firma_randevu
user=release_fixture
""".encode())
        put(client, "/tmp/pgpass", f"{hostname}:5432:firma_randevu:release_fixture:{password}\n".encode())

        def start(address):
            docker("run", "-d", "--name", hostname, "--network", fixture, "--ip", str(address),
                   "-e", "POSTGRES_PASSWORD=synthetic-admin", "-e", "POSTGRES_DB=firma_randevu",
                   "postgres:18.6-trixie")
            containers.append(hostname)
            release.retry(lambda: docker("exec", hostname, "sh", "-ec",
                          'test "$(cat /proc/1/comm)" = postgres && pg_isready -q'), 35)
            put(hostname, "/tmp/key", key)
            put(hostname, "/tmp/ca.pem", certificate)
            docker("exec", hostname, "chown", "postgres:postgres", "/tmp/key", "/tmp/ca.pem")
            for sql in ("ALTER SYSTEM SET ssl_key_file='/tmp/key'",
                        "ALTER SYSTEM SET ssl_cert_file='/tmp/ca.pem'",
                        "ALTER SYSTEM SET ssl=on", "SELECT pg_reload_conf()",
                        "CREATE ROLE migration_owner NOLOGIN",
                        f"CREATE ROLE release_fixture LOGIN PASSWORD '{password}'",
                        "GRANT migration_owner TO release_fixture"):
                docker("exec", hostname, "psql", "-Xq", "-U", "postgres", "-d", "firma_randevu", "-v", "ON_ERROR_STOP=1", "-c", sql)
            return resolve(config, prefix)

        first = start(subnet[3])
        checks = r'''
import http.server
import json
from pathlib import Path
import ssl
import sys
import tempfile
import threading
from unittest.mock import patch
sys.path.insert(0, "/release")
import production_release as release

route = json.load(sys.stdin)
config = {"pgservicefile": "/tmp/service.conf", "pgpassfile": "/tmp/pgpass",
          "postgres_route": "docker", "database": "firma_randevu"}
with patch.object(release, "docker_route", return_value=route):
    env, _ = release.postgres_environment(config)
db = release.Database([], "", env)
assert db.run("SELECT current_user, current_database(), "
              "(SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()), inet_server_addr(), "
              "current_setting('server_version_num');", "TLS bağlantısı") == [
                  f"release_fixture|firma_randevu|t|{route['address']}|180006"]
with tempfile.TemporaryDirectory() as scratch:
    archive = Path(scratch) / "backup.dump"
    db.dump(archive)
    assert archive.read_bytes().startswith(b"PGDMP")
def rejected(operation):
    try:
        operation()
    except release.ReleaseError:
        return
    raise AssertionError("TLS or connection failure expected")

for override in ({"PGSSLROOTCERT": "/etc/ssl/certs/ca-certificates.crt"}, {"PGHOST": "wrong.fixture.invalid"},
                 {"PGHOSTADDR": "127.0.0.1"}, {"PGPASSFILE": "/tmp/nonexistent-passfile"}):
    rejected(lambda: release.Database([], "", env | override).run("SELECT 1", "Expected rejection"))

class Gateway(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        assert self.path == "/api/v1/fixture"
        assert self.headers["Authorization"] == "Bearer synthetic-token"
        self.send_response(200)
        self.end_headers()
        self.wfile.write(b'{"ok":true}')
    def log_message(self, *args):
        pass

with http.server.HTTPServer(("127.0.0.1", 0), Gateway) as gateway:
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.load_cert_chain("/tmp/ca.pem", "/tmp/key")
    gateway.socket = context.wrap_socket(gateway.socket, server_side=True)
    thread = threading.Thread(target=gateway.serve_forever, daemon=True)
    thread.start()
    try:
        site = f"https://127.0.0.1:{gateway.server_port}"
        config = {"coolify_api": site + "/api/v1", "coolify_app": "fixture-app", "site": site}
        rejected(lambda: release.Coolify(config, "synthetic-token").api("/fixture"))
        coolify = release.Coolify(config | {"coolify_ca_file": "/tmp/ca.pem"}, "synthetic-token")
        assert coolify.api("/fixture") == {"ok": True}
        rejected(coolify.ready)
    finally:
        gateway.shutdown()
'''
        put(client, "/tmp/verify.py", checks.encode())
        docker("exec", "-i", client, "python3", "-B", "/tmp/verify.py", data=json.dumps(first).encode())
        docker("rm", "-fv", hostname)
        containers.remove(hostname)
        second = start(subnet[4])
        assert first["address"] != second["address"] and first["container_id"] != second["container_id"]
        assert first["host"] == second["host"] == hostname
        docker("exec", "-i", client, "python3", "-B", "/tmp/verify.py", data=json.dumps(second).encode())
        failed(lambda: release.command(prefix + ["inspect", "--type", "container", first["container_id"]],
                                       stage="Removed test container"), "Removed test container")
        print("PASS: Docker yeniden oluşturma, pgpass/pg_dump, PostgreSQL 18.6 TLS ve yerel Coolify HTTPS CA")
    finally:
        for name in reversed(containers):
            docker("rm", "-fv", name)
        docker("network", "rm", fixture)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--docker-context", default="default")
    verify(parser.parse_args().docker_context)
