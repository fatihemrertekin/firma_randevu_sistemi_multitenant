"""Linux Kestrel/TLS staging probe using only a run-owned Docker Desktop network."""
import json
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import re
import secrets
import subprocess
import sys
import tempfile
import time
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[2]
LABEL = "tr.firmarandevu.stg01-run"
PANEL = "panel-staging.firma.test"
BOOKING = "randevu-staging.firma.test"
OPERATOR = "operator-staging.firma.test"
PLATFORM = "firma_randevu_mt_platform"
IDENTITY = "firma_randevu_mt_operator"
SERVER = "3d010824-71b6-4d35-9258-eb166eca4e2a"
MARKER = "firma-randevu-staging-platform"


def shell(args, *, data=None, timeout=45):
    return subprocess.run(args, cwd=ROOT, input=data, capture_output=True, timeout=timeout)


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def required(args, *, data=None, name, timeout=45):
    result = shell(args, data=data, timeout=timeout)
    if result.returncode:
        code = re.search(rb"(?:ERROR|FATAL):\s+([0-9A-Z]{5})\b", result.stderr)
        raise RuntimeError(f"{name} başarısız ({result.returncode}" +
                           (f", SQLSTATE {code[1].decode()}" if code else "") + ").")
    return result.stdout


def wait(check, message, seconds=30):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if check():
            return
        time.sleep(.25)
    raise RuntimeError(message)


class Fixture:
    server_id = SERVER
    def __init__(self, work, openssl):
        self.work = work
        self.openssl = openssl
        self.run = uuid4().hex
        self.net = "fr-stg01-" + self.run
        self.address = f"172.30.{secrets.randbelow(192) + 32}"
        self.ids = {}
        self.network = None
        self.images = {}
        self.network_modes = {}

    def docker(self, *args, name="Docker", data=None, timeout=45):
        return required(["docker", "--context", "desktop-linux", *args], name=name, data=data, timeout=timeout)

    def proof(self, key):
        cid = self.ids[key]
        actual = self.docker("inspect", "--format",
            '{{index .Config.Labels "tr.firmarandevu.stg01-run"}}|{{.Name}}|{{.Image}}|{{.HostConfig.NetworkMode}}|{{len .HostConfig.Binds}}|{{len .HostConfig.PortBindings}}',
            cid, name="Koşu container kimliği").decode().strip()
        require(actual == f"{self.run}|/{self.net}-{key}|{self.images[key]}|{self.network_modes[key]}|0|0",
                "Geçici hedef uyuşmuyor.")
        return cid

    def start(self, key, image, ip, alias, memory, *extra):
        resolved = self.docker("image", "inspect", "--format", "{{.Id}}", image, name="Mevcut yerel imaj").decode().strip()
        require(re.fullmatch(r"sha256:[a-f0-9]{64}", resolved), "İmaj kimliği eksik.")
        network = ("--network", self.net, "--ip", f"{self.address}.{ip}", "--network-alias", alias) if ip else ("--network", "none")
        cid = self.docker("run", "-d", "--pull=never", "--name", f"{self.net}-{key}", "--label", f"{LABEL}={self.run}", *network,
                          "--memory", memory, "--cpus", "1.5", "--user", "0:0", "--entrypoint", "/bin/sh", *extra, resolved,
                          "-c", "exec sleep 900", name=f"Geçici {key}").decode().strip()
        require(re.fullmatch(r"[a-f0-9]{64}", cid), "Geçici container ID eksik.")
        self.ids[key] = cid
        self.images[key] = resolved
        self.network_modes[key] = self.net if ip else "none"
        return self.proof(key)

    def exec(self, key, *args, name="Fixture komutu", data=None, timeout=45):
        return self.docker("exec", "-i", self.proof(key), *args, name=name, data=data, timeout=timeout)

    def copy(self, key, source, destination):
        self.docker("cp", str(source), f"{self.proof(key)}:{destination}", name="Geçici fixture dosyası")

    def write(self, key, path, body):
        self.exec(key, "tee", path, data=body if isinstance(body, bytes) else body.encode(),
                  name="Geçici yapılandırma yazımı")

    def sql(self, db, body, role="postgres", variables=(), name="Fixture PostgreSQL", *, cluster="pg"):
        allowed = (db in ("postgres", PLATFORM) or re.fullmatch(r"firma_randevu_mt_tenant_[a-f0-9]{32}", db)
                   if cluster == "pg" else cluster == "identity" and db in ("postgres", IDENTITY)
                   or cluster == "restore" and db in ("postgres", "stg_prove_tenant", "stg_prove_platform", "stg_prove_identity"))
        require(allowed, "Fixture DB adı beklenen kapsam dışında.")
        return self.exec(cluster, "psql", "-XqAt", "-U", role, "-d", db, "-v", "ON_ERROR_STOP=1", "-v",
                         "VERBOSITY=sqlstate", *variables, data=body.encode(), name=name, timeout=75).decode().strip()

    def cert(self, name, issuer=None, dns=()):
        key = self.work / (name + ".key")
        cert = self.work / (name + ".crt")
        req = cert.with_suffix(".csr")
        args = [self.openssl, "req", "-new", "-newkey", "rsa:2048", "-nodes", "-subj", "/CN=" + name, "-keyout", str(key)]
        if issuer is None:
            required([*args, "-x509", "-days", "2", "-out", str(cert)], name="Sentetik sertifika")
        else:
            required([*args, "-out", str(req)], name="Sentetik sertifika isteği")
            ext = req.with_suffix(".ext")
            ext.write_text("subjectAltName=" + ",".join("DNS:" + host for host in dns), encoding="ascii")
            required([self.openssl, "x509", "-req", "-in", str(req), "-CA", str(self.work / (issuer + ".crt")),
                      "-CAkey", str(self.work / (issuer + ".key")), "-CAcreateserial", "-days", "2", "-out", str(cert),
                      "-extfile", str(ext)], name="Sentetik SAN sertifikası")
        return cert, key

    def postgres(self, key, ip, alias):
        db_cert, db_key = self.cert(alias, "fixture-ca", (alias,))
        self.start(key, "firma-randevu-mt-postgres:18.6-trixie", ip, alias, "768m",
                   "--tmpfs", "/var/lib/postgresql:rw,nosuid,nodev,size=384m")
        self.exec(key, "mkdir", "/tmp/stg")
        self.copy(key, db_cert, "/tmp/stg/server.crt")
        self.copy(key, db_key, "/tmp/stg/server.key")
        self.write(key, "/tmp/stg/pg_hba.conf", f"local all all trust\nhostssl all all {self.address}.0/24 scram-sha-256\n"
                  "hostnossl all all 0.0.0.0/0 reject\n")
        self.exec(key, "sh", "-ec", "chown postgres /tmp/stg/server.key; chmod 600 /tmp/stg/server.key")
        self.docker("exec", "-d", "-e", "POSTGRES_HOST_AUTH_METHOD=trust", "-e", "POSTGRES_INITDB_ARGS=--locale=en_US.utf8",
                    self.proof(key), "docker-entrypoint.sh", "postgres", "-c", "ssl=on",
                    "-c", "ssl_cert_file=/tmp/stg/server.crt", "-c", "ssl_key_file=/tmp/stg/server.key",
                    "-c", "hba_file=/tmp/stg/pg_hba.conf")
        wait(lambda: not shell(["docker", "--context", "desktop-linux", "exec", self.proof(key), "pg_isready",
                                "-h", f"{self.address}.{ip}", "-U", "postgres", "-d", "postgres"]).returncode,
             "Fixture PostgreSQL TLS dinleyicisi başlamadı.")

    def setup(self):
        self.network = self.docker("network", "create", "--internal", "--subnet", self.address + ".0/24",
                                   "--label", f"{LABEL}={self.run}", self.net).decode().strip()
        require(re.fullmatch(r"[a-f0-9]{64}", self.network), "Fixture ağ kimliği eksik.")
        ca, _ = self.cert("fixture-ca")
        protection, protection_key = self.cert("fixture-protection")
        proxy_cert, proxy_key = self.cert("fixture-proxy", "fixture-ca", (PANEL, BOOKING, OPERATOR))
        self.postgres("pg", 4, "stg01-tenant-db")
        self.install_platform()

        self.setup_app(ca, protection, protection_key, proxy_cert, proxy_key)

    def install_platform(self, endpoint_reference="mt-local"):
        self.router = secrets.token_hex(32)
        self.control = secrets.token_hex(32)
        self.sql("postgres", f"""REVOKE ALL ON DATABASE postgres,template0,template1 FROM PUBLIC;
CREATE ROLE operator_control_owner NOLOGIN NOINHERIT;
CREATE ROLE operator_control_migrator LOGIN NOINHERIT;
CREATE ROLE operator_control_user LOGIN NOINHERIT PASSWORD '{self.control}';
CREATE ROLE operator_control_router LOGIN NOINHERIT PASSWORD '{self.router}';
GRANT operator_control_owner TO operator_control_migrator WITH INHERIT FALSE, SET TRUE;
CREATE DATABASE {PLATFORM} OWNER operator_control_owner TEMPLATE template0 ALLOW_CONNECTIONS false;
REVOKE ALL ON DATABASE {PLATFORM} FROM PUBLIC;
GRANT CONNECT ON DATABASE {PLATFORM} TO operator_control_migrator,operator_control_user,operator_control_router;
ALTER DATABASE {PLATFORM} SET app.platform_instance='{MARKER}';
ALTER DATABASE {PLATFORM} ALLOW_CONNECTIONS true;
""", name="Geçici platform rol ve DB kurulumu")
        control = ROOT / "deploy/operator-control"
        guard, migrations = ((control / name).read_text(encoding="utf-8-sig") for name in ("check-target.sql", "migrations.sql"))
        variables = tuple(part for item in (f"database_name={PLATFORM}", f"instance_id={MARKER}", f"server_id={self.server_id}",
                                             "code=staging-local", "display_name=STG01 sentetik",
                                             f"postgres_endpoint_reference={endpoint_reference}") for part in ("-v", item))
        for name in ("install.sql", "bootstrap-server.sql"):
            script = (control / name).read_text(encoding="utf-8")
            self.sql(PLATFORM, script.replace(r"\ir check-target.sql", guard).replace(r"\ir migrations.sql", migrations),
                     "operator_control_migrator", variables, name=name)

    def setup_app(self, ca, protection, protection_key, proxy_cert, proxy_key):
        options = {
            "ASPNETCORE_ENVIRONMENT": "Staging", "DOTNET_ENVIRONMENT": "Staging", "TenantRouting__Mode": "Staging",
            "ReverseProxy__Enabled": "true", "ReverseProxy__KnownProxyIp": self.address + ".6",
            "Staging__DatabaseAddress": self.address + ".4", "Staging__UseTestHosts": "true",
            "Staging__ConfigurationDirectory": "/tmp/fr-config", "Staging__KeysDirectory": "/tmp/fr-keys",
            "TenantRouting__EnablePublicBooking": "true", "TenantRouting__EnableWorkers": "true",
            "Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command": "Warning",
        }
        env = [part for k, v in options.items() for part in ("-e", k + "=" + v)]
        self.start("app", "firma-randevu-mt:local", 5, "stg01-app", "768m", *env)
        self.exec("app", "mkdir", "-p", "/tmp/fr-config/credentials", "/tmp/fr-config/pending",
                  "/tmp/fr-keys/tenants", "/tmp/fr-bin")
        source = ROOT / "src/Server"
        self.copy("app", str(source / "bin/Release/net10.0") + "/.", "/tmp/fr-bin")
        self.copy("app", source / "appsettings.json", "/tmp/fr-bin/appsettings.json")
        self.copy("app", source / "wwwroot", "/tmp/fr-bin/wwwroot")
        self.copy("app", ca, "/tmp/fr-config/postgres-ca.crt")
        self.copy("app", protection, "/tmp/fr-config/protection.crt")
        self.copy("app", protection_key, "/tmp/fr-config/protection.key")
        self.write("app", "/tmp/fr-config/platform-password", self.router)
        self.exec("app", "sh", "-ec", "chown -R 1654:1654 /tmp/fr-config /tmp/fr-keys;"
                  "find /tmp/fr-config /tmp/fr-keys -type d -exec chmod 700 '{}' +;"
                  "find /tmp/fr-config -type f -exec chmod 600 '{}' +")
        self.start("proxy", "python:3.12.14-slim-bookworm", 6, "stg01-test-proxy", "128m")
        self.copy("proxy", proxy_cert, "/tmp/proxy.crt")
        self.copy("proxy", proxy_key, "/tmp/proxy.key")
        self.copy("app", ca, "/tmp/http-ca.crt")
        self.write("proxy", "/tmp/proxy.py", PROXY)
        self.docker("exec", "-d", self.proof("proxy"), "python", "/tmp/proxy.py")
        self.docker("exec", "-d", "-u", "1654:1654", "-w", "/tmp/fr-bin", self.proof("app"),
                    "sh", "-c", "exec dotnet Server.dll >/tmp/fr-app.log 2>&1")

    def setup_operator(self):
        self.postgres("identity", 7, "stg01-identity-db")
        db_password, init_password = secrets.token_hex(32), secrets.token_hex(32)
        self.sql("postgres", f"""
CREATE ROLE stg01_identity_init LOGIN NOINHERIT PASSWORD '{init_password}';
CREATE ROLE operator_identity_user LOGIN NOINHERIT PASSWORD '{db_password}';
CREATE DATABASE {IDENTITY} OWNER stg01_identity_init TEMPLATE template0 ALLOW_CONNECTIONS false;
REVOKE ALL ON DATABASE postgres,template0,template1,{IDENTITY} FROM PUBLIC;
GRANT CONNECT ON DATABASE {IDENTITY} TO operator_identity_user;
ALTER DATABASE {IDENTITY} SET app.operator_identity='firma-randevu-staging-operator';
ALTER DATABASE {IDENTITY} ALLOW_CONNECTIONS true;
""", cluster="identity")
        opts = {
            "ASPNETCORE_ENVIRONMENT": "Staging", "DOTNET_ENVIRONMENT": "Staging", "Operator__StagingEnabled": "true",
            "ReverseProxy__Enabled": "true", "ReverseProxy__KnownProxyIp": self.address + ".6",
            "Staging__UseTestHosts": "true", "Staging__ConfigurationDirectory": "/tmp/fr-config",
            "Operator__KeysDirectory": "/tmp/fr-keys", "Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command": "Warning",
        }
        self.start("operator", "firma-randevu-mt-operator:local", 8, "stg01-operator", "384m",
                   *(part for key, value in opts.items() for part in ("-e", key + "=" + value)))
        self.exec("operator", "mkdir", "/tmp/fr-config", "/tmp/fr-keys", "/tmp/fr-bin")
        self.copy("operator", str(ROOT / "src/Operator/bin/Release/net10.0") + "/.", "/tmp/fr-bin")
        self.copy("operator", self.work / "fixture-ca.crt", "/tmp/fr-config/postgres-ca.crt")
        cert, key = self.cert("fixture-operator-protection")
        self.copy("operator", cert, "/tmp/fr-config/protection.crt")
        self.copy("operator", key, "/tmp/fr-config/protection.key")
        self.write("operator", "/tmp/fr-config/identity-password", db_password)
        self.write("operator", "/tmp/fr-config/platform-password", self.control)
        self.exec("operator", "sh", "-ec", "chown -R 1654:1654 /tmp/fr-config /tmp/fr-keys; "
                  "chmod 700 /tmp/fr-config /tmp/fr-keys; chmod 600 /tmp/fr-config/*")
        self.docker("exec", "-i", "-u", "1654:1654", "-w", "/tmp/fr-bin", self.proof("operator"), "sh", "-ec", """
          IFS= read -r password; IFS= read -r OPERATOR_BOOTSTRAP_PASSWORD
          export OPERATOR_BOOTSTRAP_PASSWORD OPERATOR_BOOTSTRAP_EMAIL=operator@fixture.test
          export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development Operator__StagingEnabled=false
          export Operator__InstanceId=firma-randevu-staging-operator
          unset ReverseProxy__Enabled ReverseProxy__KnownProxyIp
          export ConnectionStrings__OperatorIdentity="Host=stg01-identity-db;Database=firma_randevu_mt_operator;Username=stg01_identity_init;Password=$password;SSL Mode=VerifyFull;Root Certificate=/tmp/fr-config/postgres-ca.crt;Pooling=false"
          exec dotnet Operator.dll initialize-operator
        """, data=(init_password + "\nA!9a" + secrets.token_hex(20) + "\n").encode(), name="Operatör sentetik kimlik kurulumu")
        self.sql(IDENTITY, """
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO operator_identity_user;
GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA public TO operator_identity_user;
GRANT USAGE,SELECT ON ALL SEQUENCES IN SCHEMA public TO operator_identity_user;
ALTER ROLE stg01_identity_init NOLOGIN;
""", cluster="identity")
        self.docker("exec", "-d", "-u", "1654:1654", "-w", "/tmp/fr-bin", self.proof("operator"),
                    "sh", "-c", "exec dotnet Operator.dll >/tmp/fr-operator.log 2>&1")

    def operation(self, command, data=None):
        return self.docker("exec", "-i", "-u", "1654:1654", "-w", "/tmp/fr-bin",
                           "-e", "FIRMA_STG01_OPERATIONS=1", self.proof("app"),
                           "dotnet", "Server.dll", command, data=data, name=command, timeout=75)

    def tenant(self, suffix, package, owner_password=None):
        tenant, op = uuid4(), uuid4()
        database = f"firma_randevu_mt_tenant_{tenant.hex}"
        owner, migrator, runtime = (f"mt07_{kind}_{tenant.hex}" for kind in ("owner", "migrator", "runtime"))
        secret, slug, profile = secrets.token_hex(32), f"stg01-fixture-{suffix}", f"Synthetic STG01 {suffix.upper()}"
        self.sql("postgres", f"""
CREATE ROLE {owner} NOLOGIN NOINHERIT;
CREATE ROLE {migrator} LOGIN NOINHERIT;
CREATE ROLE {runtime} LOGIN NOINHERIT PASSWORD '{secret}';
GRANT {owner} TO {migrator} WITH INHERIT FALSE, SET TRUE;
CREATE DATABASE {database} OWNER {owner} TEMPLATE template0 ALLOW_CONNECTIONS false;
BEGIN;
REVOKE ALL ON DATABASE {database} FROM PUBLIC;
ALTER DATABASE {database} SET app.tenant_id='{tenant}';
ALTER DATABASE {database} SET app.mt07_operation_id='{op}';
GRANT CONNECT ON DATABASE {database} TO {runtime},{migrator};
ALTER DATABASE {database} ALLOW_CONNECTIONS true;
COMMIT;
""", name="Sentetik tenant DB ve rolleri")
        grants = (ROOT / "deploy/app-user-grants.sql").read_text(encoding="utf-8-sig")
        self.sql(database, f"""
SET ROLE {owner};
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO {runtime};
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
{package['Sql']}
{re.sub(r'\bapp_user\b', runtime, grants)}
UPDATE "BusinessProfiles" SET "Name"='{profile}' WHERE "Id"=1 AND "Name"='';
""", migrator, name="Tenant migration ve izinleri")
        self.prepare_tenant_files(tenant, database, runtime, secret)
        self.operation("stg01-owner", json.dumps(dict(Id=str(tenant), OperationId=str(op), Slug=slug, Name=profile,
            Email=f"{slug}@fixture.test", Password=owner_password or "A!9a" + secrets.token_hex(20))).encode() + b"\n")
        self.publish_tenant_files(tenant)
        self.sql(PLATFORM, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
INSERT INTO control."Installations" ("Id","Code","DisplayName","ServerId","Status","RoutingMode",
 "DatabaseName","RuntimeSecretReference","RoutingRevision","ObservedSchemaVersion","CreatedAt","UpdatedAt","Version")
VALUES ('{tenant}','{slug}','{profile}','{self.server_id}','Active','CentralPath','{database}','mt07-{tenant.hex}',1,
 '{package['Migrations'][-1]}',now(),now(),gen_random_uuid());
INSERT INTO control."OperationAuditLogs" ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId","ProofRevision")
VALUES (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','{tenant}','MT07Provision','Verified',now(),'{op}',1);
COMMIT;
""", "operator_control_migrator", name="Doğrulanmış sentetik routing")
        return slug, profile

    def prepare_tenant_files(self, tenant, database, runtime, secret):
        pending = f"/tmp/fr-config/pending/{tenant.hex}.json"
        keys = f"/tmp/fr-keys/tenants/{tenant.hex}"
        self.exec("app", "install", "-d", "-o", "1654", "-g", "1654", "-m", "700", keys)
        self.write("app", pending, json.dumps(dict(TenantId=str(tenant), Database=database, Role=runtime,
                                                   EndpointReference="mt-local", Password=secret)))
        self.exec("app", "chmod", "600", pending)
        self.exec("app", "chown", "1654:1654", pending)

    def publish_tenant_files(self, tenant):
        keys = f"/tmp/fr-keys/tenants/{tenant.hex}"
        self.exec("app", "sh", "-ec", 'grep -q "<encryptedSecret" "$1"/*.xml', "key ring", keys,
                  name="Sertifikayla şifreli tenant ring")
        self.exec("app", "mv", f"/tmp/fr-config/pending/{tenant.hex}.json", f"/tmp/fr-config/credentials/{tenant.hex}.json")

    def maintenance_and_restore(self, tenant):
        slug, profile = tenant
        self.sql(PLATFORM, f'''SET ROLE operator_control_owner;
UPDATE control."Installations" SET "Status"='Maintenance', "Version"=gen_random_uuid(), "UpdatedAt"=now()
WHERE "Code"='{slug}' AND "Status"='Active';''', "operator_control_migrator")
        self.http(BOOKING, f"/{slug}/api/public-booking/catalog", 404)
        database = self.sql(PLATFORM, f'''SELECT "DatabaseName" FROM control."Installations" WHERE "Code"='{slug}';''')
        require(re.fullmatch(r"firma_randevu_mt_tenant_[a-f0-9]{32}", database), "Kaynak tenant kimliği eksik.")
        drained = lambda: self.sql("postgres", f"SELECT count(*) FROM pg_stat_activity WHERE datname='{database}'") == "0"
        wait(drained, "Bakımda açık tenant bağlantıları boşalmadı.")

        self.start("restore", "firma-randevu-mt-postgres:18.6-trixie", None, None, "512m",
                   "--tmpfs", "/var/lib/postgresql:rw,nosuid,nodev,size=384m")
        restored = self.proof("restore")
        self.docker("exec", "-d", "-e", "POSTGRES_HOST_AUTH_METHOD=trust", restored, "docker-entrypoint.sh", "postgres",
                    "-c", "listen_addresses=")
        wait(lambda: not shell(["docker", "--context", "desktop-linux", "exec", restored, "pg_isready", "-q"]).returncode,
             "Ağsız restore PostgreSQL başlamadı.")
        from base64 import b64decode, b64encode
        key_file = self.work / "backup.key"
        key_file.write_bytes(secrets.token_bytes(32))
        archive_key = ["pwsh", "-NoProfile", "-NonInteractive", "-File", str(ROOT / "deploy/Protect-SyntheticRecovery.ps1")]
        probes = [
            ("pg", database, "stg_prove_tenant", 'SELECT "Name" FROM public."BusinessProfiles";', profile),
            ("pg", PLATFORM, "stg_prove_platform", 'SELECT count(*) FROM control."Installations";', "3"),
            ("identity", IDENTITY, "stg_prove_identity", 'SELECT count(*) FROM public."AspNetUsers";', "1"),
        ]
        for cluster, source, target, query, expected in probes:
            dump = self.exec(cluster, "pg_dump", "-Fc", "--no-owner", "--no-acl", "-U", "postgres", "-d", source,
                             name="Sentetik Linux kaynak dump")
            require(0 < len(dump) <= 8 * 1024**2, "Sentetik yedek boyutu geçersiz.")
            crypt = lambda mode, data: b64decode(required([*archive_key, "-Operation", mode, "-KeyFile", str(key_file)],
                                                          data=b64encode(data), name="FRBK01 şifreleme doğrulaması"), validate=True)
            encrypted = crypt("Encrypt", dump)
            require(encrypted.startswith(b"FRBK01") and encrypted != dump, "Paket şifreli değil.")
            recovered = crypt("Decrypt", encrypted)
            require(recovered == dump, "Şifreli arşiv bütünlüğü doğrulanmadı.")
            self.sql("postgres", f"CREATE DATABASE {target}; REVOKE ALL ON DATABASE {target} FROM PUBLIC;", cluster="restore")
            self.exec("restore", "pg_restore", "--exit-on-error", "--no-owner", "--no-acl", "-U", "postgres", "-d", target,
                      data=recovered, name="Ağsız sentetik restore")
            require(self.sql(target, query, cluster="restore") == expected, "Restore veri kanıtı eşleşmiyor.")
            self.sql("postgres", f"ALTER DATABASE {target} ALLOW_CONNECTIONS false;", cluster="restore")

    def http(self, host, path, code, *, ready=False):
        args = ["docker", "--context", "desktop-linux", "exec", self.proof("app"), "curl", "-sS", "--max-time", "6",
                "--cacert", "/tmp/http-ca.crt", "--resolve", f"{host}:8443:{self.address}.6",
                "-H", f"Host: {host}", "-w", "\n%{http_code}", f"https://{host}:8443{path}"]
        def response():
            return shell(args).stdout.rpartition(b"\n")
        if ready:
            wait(lambda: response()[2] == str(code).encode(), f"Kestrel HTTPS {host}{path} beklenen durum değil.")
        body, _, status = response()
        require(status == str(code).encode(), f"Kestrel HTTPS {host}{path} beklenen durum değil.")
        return body

    def catalog(self, tenant):
        slug, profile = tenant
        body = self.http(BOOKING, f"/{slug}/api/public-booking/catalog", 200)
        require(json.loads(body)["business"]["name"] == profile, "Katalog yanlış sentetik tenant'a yönlendi.")

    def cleanup(self):
        for key in reversed(self.ids):
            self.docker("rm", "-f", "-v", self.proof(key), name="Koşuya ait container temizliği")
        if self.network:
            proof = self.docker("network", "inspect", "--format",
                '{{index .Labels "tr.firmarandevu.stg01-run"}}|{{.Name}}|{{.Internal}}', self.network).decode().strip()
            require(proof == f"{self.run}|{self.net}|true", "Ağ temizleme sahipliği uyuşmuyor.")
            self.docker("network", "rm", self.network, name="Koşuya ait ağ temizliği")


PROXY = '''
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import http.client
import ssl

class Proxy(BaseHTTPRequestHandler):
    def do_GET(self):
        self.forward()
    def do_POST(self):
        self.forward()
    def forward(self):
        host = self.headers["Host"]
        target = "stg01-operator" if host == "operator-staging.firma.test" else "stg01-app"
        upstream = http.client.HTTPConnection(target, 8080, timeout=7)
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 <= size <= 16384:
                self.send_error(400)
                return
            headers = {name: self.headers[name] for name in ("Authorization", "Content-Type", "Cookie", "Origin", "Sec-Fetch-Site", "X-CSRF-TOKEN")
                       if name in self.headers}
            headers.update({
                "Host": host, "X-Forwarded-Host": host, "X-Forwarded-Proto": "https",
                "X-Forwarded-For": self.client_address[0]})
            upstream.request(self.command, self.path, body=self.rfile.read(size) if size else None, headers=headers)
            response = upstream.getresponse()
            body = response.read()
            self.send_response(response.status)
            self.send_header("Content-Length", str(len(body)))
            for name, value in response.getheaders():
                if name.lower() in ("set-cookie", "content-type", "cache-control", "strict-transport-security",
                                    "content-security-policy", "referrer-policy", "x-mt-application-revision"):
                    self.send_header(name, value)
            self.end_headers()
            self.wfile.write(body)
        finally:
            upstream.close()
    def log_message(self, *_):
        pass

httpd = ThreadingHTTPServer(("0.0.0.0", 8443), Proxy)
tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
tls.load_cert_chain("/tmp/proxy.crt", "/tmp/proxy.key")
httpd.socket = tls.wrap_socket(httpd.socket, server_side=True)
httpd.serve_forever()
'''


def main():
    local = ROOT / ".local"
    require(local.is_dir() and not local.is_symlink() and not local.is_junction() and len(sys.argv) == 2,
            "Özel geçici dizin ve yerel OpenSSL yolu gerekli.")
    require(required(["docker", "context", "show"], name="Docker context").strip() == b"desktop-linux" and
            required(["docker", "context", "inspect", "desktop-linux", "--format", "{{.Endpoints.docker.Host}}"],
                     name="Docker pipe").strip() == b"npipe:////./pipe/dockerDesktopLinuxEngine",
            "Yerel Docker Desktop Linux gerekli.")
    import os
    require(not any(os.environ.get(key) for key in ("DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_CONFIG")),
            "Docker hedefi ortamdan devralınamaz.")
    with tempfile.TemporaryDirectory(prefix="stg01-", dir=local) as scratch:
        f = Fixture(Path(scratch), sys.argv[1])
        try:
            f.setup()
            f.http(PANEL, "/health/ready", 200, ready=True)
            f.http(PANEL, "/giris", 200)
            f.http(BOOKING, "/bilinmeyen/api/public-booking/catalog", 404)
            package = json.loads(f.operation("stg01-package"))
            require(len(package["Migrations"]) == 44, "Onaylı 44 tenant migration paketi bekleniyor.")
            tenants = [f.tenant(suffix, package) for suffix in ("a", "b")]
            with ThreadPoolExecutor(max_workers=2) as executor:
                list(executor.map(f.catalog, tenants))
            f.http(BOOKING, "/stg01-fixture-c/api/public-booking/catalog", 404)
            tenants.append(f.tenant("c", package))
            for tenant in tenants:
                f.catalog(tenant)
            f.setup_operator()
            f.http(OPERATOR, "/health/ready", 200, ready=True)
            f.maintenance_and_restore(tenants[-1])
            for tenant in tenants[:2]:
                f.catalog(tenant)
            denied = f.exec("proxy", "python", "-c",
                "import http.client; c=http.client.HTTPConnection('stg01-app',8080,timeout=6); "
                "c.request('GET','/giris',headers={'Host':'baska.firma.test','X-Forwarded-For':'192.0.2.1',"
                "'X-Forwarded-Proto':'https'}); print(c.getresponse().status)").strip()
            require(denied in (b"400", b"404"), "İzin verilmeyen host reddedilmedi.")
            direct = f.exec("pg", "bash", "-ec",
                "exec 3<>/dev/tcp/stg01-app/8080; printf 'GET /giris HTTP/1.1\\r\\nHost: panel-staging.firma.test\\r\\n"
                "Connection: close\\r\\n\\r\\n' >&3; head -n1 <&3").decode()
            require(" 403 " in direct, "Proxy dışı doğrudan Kestrel erişimi reddedilmedi.")
            f.copy("pg", f.work / "fixture-ca.crt", "/tmp/stg/client-ca.crt")
            proof = f.exec("pg", "sh", "-ec",
                "IFS= read -r PGPASSWORD; export PGPASSWORD; export PGSSLROOTCERT=/tmp/stg/client-ca.crt; "
                "exec psql 'host=stg01-tenant-db dbname=firma_randevu_mt_platform user=operator_control_router sslmode=verify-full' "
                "-XqAt -v ON_ERROR_STOP=1 -c \"SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()\"",
                data=(f.router + "\n").encode()).strip()
            require(proof == b"t", "Gerçek TLS bağlantısı doğrulanmadı.")
            for target, mode in ((f.address + ".4", "verify-full"), ("stg01-tenant-db", "disable")):
                bad = shell(["docker", "--context", "desktop-linux", "exec", "-i", f.proof("pg"), "sh", "-ec",
                    "IFS= read -r PGPASSWORD; export PGPASSWORD; export PGSSLROOTCERT=/tmp/stg/client-ca.crt; "
                    "exec psql \"host=$1 dbname=firma_randevu_mt_platform user=operator_control_router sslmode=$2\" "
                    "-XqAt -v ON_ERROR_STOP=1 -c 'SELECT 1'", "stg01", target, mode],
                    data=(f.router + "\n").encode())
                require(bad.returncode != 0, "Yanlış PostgreSQL adı veya TLS'siz bağlantı kabul edildi.")
            print(json.dumps({"run": f.run, "platformReady": True, "https": True,
                              "unknownHostAndSlugRejected": True, "directPortRejected": True,
                              "postgresTls": True, "wrongNameAndPlaintextRejected": True,
                              "parallelCatalogIsolation": True, "hotTenantDiscovery": True,
                              "tenantMigrationCount": 44, "encryptedTenantRings": True,
                              "separateOperatorIdentityReady": True, "maintenanceAndDrain": True,
                              "encryptedThreeDatabaseIsolatedRestore": True}))
        finally:
            f.cleanup()


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.TimeoutExpired) as error:
        sys.exit(str(error) if isinstance(error, RuntimeError) else type(error).__name__)
