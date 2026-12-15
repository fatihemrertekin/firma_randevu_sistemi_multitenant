"""Authorized Linux host entry point for the dedicated staging Compose project."""
import argparse
import base64
from contextlib import contextmanager
import http.client
import ipaddress
import json
import os
from pathlib import Path
import re
import socket
import ssl
import stat
import sys
import tarfile
from uuid import UUID
import zipfile

import mt08a_backup as backup
import mt08b_migration as migration
from mt08a_backup import ROOT, packed, require


APP_UID = 1654
SERVICES = {'tenant': 'stg01-tenant-db', 'identity': 'stg01-identity-db', 'app': 'app', 'operator': 'operator'}
PLATFORM_MARKER = 'firma-randevu-staging-platform'
IDENTITY_MARKER = 'firma-randevu-staging-operator'
CREDENTIALS = {'router': ('app-config', 'platform-password'),
               'operatorPlatform': ('operator-config', 'platform-password'),
               'operatorIdentity': ('operator-config', 'identity-password')}
SAFE_SLUG = r'[a-z0-9]+(?:-[a-z0-9]+)*'


class Staging:
    production = False
    services = SERVICES
    project_pattern = r'firma-randevu-stg01(?:-[a-f0-9]{16,32})?'
    config_mount = '/run/staging-config'
    keys_mount = '/app/keys'
    db_mount = '/run/staging-db'
    platform_marker = PLATFORM_MARKER
    identity_marker = IDENTITY_MARKER
    profile_fields = {'project', 'containers', 'clusters', 'tenantAddress', 'proxyAddress',
                      'ingressNetwork', 'testHosts', 'revision'}

    def __init__(self, profile, previous_revision=None):
        require(sys.platform == 'linux' and os.geteuid() == 0, 'Ayrı Linux staging yönetim hesabı gerekli.')
        require(not any(os.environ.get(key) for key in ('DOCKER_HOST', 'DOCKER_CONTEXT', 'DOCKER_CONFIG',
                                                        'DOCKER_TLS_VERIFY', 'DOCKER_CERT_PATH')),
                'Docker hedefi veya yetkisi ortamdan devralınamaz.')
        require(profile.is_absolute() and profile == profile.resolve() and profile.name == 'operations.json',
                'Mutlak, bağlantısız operations.json gerekli.')
        self.root = profile.parent
        self.directory(self.root)
        config = json.loads(self.read(profile, 8192))
        require(set(config) == self.profile_fields, 'Operasyon profil alanları uyuşmuyor.')
        self.project = config['project']
        require(re.fullmatch(self.project_pattern, self.project), 'Ayrı ve onaylı Compose projesi gerekli.')
        self.containers = config['containers']
        self.clusters = config['clusters']
        require(set(self.containers) == set(self.services) and len(set(self.containers.values())) == 4 and
                all(re.fullmatch(r'[a-f0-9]{64}', value) for value in self.containers.values()) and
                set(self.clusters) == {'tenant', 'identity'} and len(set(self.clusters.values())) == 2 and
                all(re.fullmatch(r'[0-9]{10,20}', value) for value in self.clusters.values()), 'Cluster veya container kimliği eksik.')
        self.address = self.private_address(config['tenantAddress'])
        self.proxy = self.private_address(config['proxyAddress'])
        require(self.address != self.proxy and type(config['testHosts']) is bool, 'Staging ağ profili geçersiz.')
        self.test_hosts = config['testHosts']
        self.ingress = config['ingressNetwork']
        require(re.fullmatch(r'[a-f0-9]{64}', self.ingress), 'Tam ingress ağ kimliği gerekli.')
        self.revision = config['revision']
        require(re.fullmatch(r'[a-f0-9]{40}', self.revision) and self.revision in (
                backup.binary(['git', 'rev-parse', 'HEAD'], stage='Staging checkout').decode().strip(), previous_revision),
                'İncelenen staging checkout ile profil revision uyuşmuyor.')
        self.app_config = self.root / 'app-config'
        self.operator_config = self.root / 'operator-config'
        self.app_keys = self.root / 'app-keys'
        self.operator_keys = self.root / 'operator-keys'
        self.credentials = self.app_config / 'credentials'
        self.backup_root = self.root / 'backup'
        self.restore_targets = set()

    @staticmethod
    def private_address(value):
        ip = ipaddress.IPv4Address(value)
        require(any(ip in ipaddress.IPv4Network(cidr) for cidr in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16')),
                'Özel IPv4 gerekli.')
        return str(ip)

    @staticmethod
    def directory(path, owner=0):
        for current in (path, *path.parents):
            entry = current.lstat()
            require(stat.S_ISDIR(entry.st_mode) and (current != path or entry.st_uid == owner)
                    and entry.st_uid in (0, APP_UID) and not entry.st_mode & 0o022,
                    'Dizin sahipliği, izin veya yönlendirme sözleşmesi uyuşmuyor.')
        require(not path.stat().st_mode & 0o077, 'Özel staging dizini gerekli.')

    def read(self, path, limit):
        require(path.is_relative_to(self.root) and path.parent == path.parent.resolve(), 'Staging dosya yolu dışarı yönlenemez.')
        self.directory(path.parent, path.parent.lstat().st_uid)
        with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), 'rb') as stream:
            entry = os.fstat(stream.fileno())
            require(stat.S_ISREG(entry.st_mode) and entry.st_uid in (0, APP_UID) and entry.st_nlink == 1 and
                    not entry.st_mode & 0o077 and 0 < entry.st_size <= limit, 'Staging özel dosya izin/biçim sınırı.')
            raw = stream.read(limit + 1)
            require(len(raw) == entry.st_size, 'Staging dosyası okuma sırasında değişti.')
            return raw

    @contextmanager
    def lease(self, name='operations.lock'):
        import fcntl
        path = self.root / name
        with os.fdopen(os.open(path, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600), 'rb') as lock:
            entry = os.fstat(lock.fileno())
            require(stat.S_ISREG(entry.st_mode) and entry.st_uid == 0 and entry.st_nlink == 1 and not entry.st_mode & 0o077,
                    'Staging operasyon kilidi dosyası güvenilmiyor.')
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError:
                raise RuntimeError('Staging provisioning, backup veya migration çalışıyor.') from None
            yield

    @staticmethod
    def engine(*args, **kwargs):
        return backup.binary(['docker', '--host', 'unix:///var/run/docker.sock', *args], **kwargs)

    def container(self, kind):
        cid = self.containers[kind]
        schema = ('{{index .Config.Labels "com.docker.compose.project"}}|'
                  '{{index .Config.Labels "com.docker.compose.service"}}|{{.State.Running}}|'
                  '{{.HostConfig.Privileged}}|{{len .HostConfig.PortBindings}}')
        actual = self.engine('inspect', '--type', 'container', '--format', schema, cid, stage='Staging container sahipliği')
        require(actual.decode().strip() == f'{self.project}|{self.services[kind]}|true|false|0', 'Compose container sahipliği uyuşmuyor.')
        return cid

    def validate(self):
        for kind in self.services:
            self.container(kind)
        for kind, config, keys in (('app', self.app_config, self.app_keys), ('operator', self.operator_config, self.operator_keys)):
            cid = self.containers[kind]
            mounts = self.engine('inspect', '--format', '{{range .Mounts}}{{println .Destination .Source .RW}}{{end}}',
                                 cid, stage='Staging mount sözleşmesi').decode().strip().splitlines()
            for path in (config, keys):
                self.directory(path, APP_UID)
            expected = {f'{self.config_mount} {config} false', f'{self.keys_mount} {keys} true'}
            require(set(mounts) in (expected, expected | {'/tmp  true'}) or
                    kind == 'app' and self.optional_app_mounts(set(mounts) - {'/tmp  true'}, expected),
                    'Secret veya key mount adresi uyuşmuyor.')
            runtime = self.engine('inspect', '--format',
                                  '{{.Config.User}}|{{.HostConfig.ReadonlyRootfs}}|{{index .Config.Labels "org.opencontainers.image.revision"}}',
                                  cid, stage='Staging imaj revision ve runtime').decode().strip()
            require(runtime == f'{APP_UID}:{APP_UID}|true|{self.revision}', 'Staging imaj veya çalışma yetkisi uyuşmuyor.')
        tenant = self.containers['tenant']
        identity = self.containers['identity']
        self.endpoint(tenant)
        for kind, cid in (('tenant', tenant), ('identity', identity)):
            backup.check_tools(cid)
            require(backup.cluster_identity(cid) == self.clusters[kind], 'Kalıcı PostgreSQL cluster kimliği uyuşmuyor.')
        require(backup.one(tenant, 'firma_randevu_mt_platform', "SELECT current_setting('app.platform_instance',true);") == self.platform_marker and
                backup.one(identity, 'firma_randevu_mt_operator', "SELECT current_setting('app.operator_identity',true);") == self.identity_marker,
                'Staging DB marker uyuşmuyor.')
        for name in ('operations', 'owner-passwords', 'backup', 'backup/keys', 'backup/packages', 'backup/reports', 'backup/migrations'):
            self.directory(self.root / name)
        for path in (self.credentials, self.app_config / 'pending', self.app_keys / 'tenants'):
            self.directory(path, APP_UID)
        self.postgres_image = self.engine('inspect', '--format', '{{.Image}}', tenant, stage='Staging PostgreSQL imajı').decode().strip()
        require(re.fullmatch(r'sha256:[a-f0-9]{64}', self.postgres_image), 'Staging PostgreSQL imaj kimliği yok.')

    def optional_app_mounts(self, mounts, expected):
        return False

    def docker(self, *args, data=None, stage, timeout=120):
        command = args[0]
        if command == 'image':
            require(args[:3] == ('image', 'inspect', self.postgres_image), 'Restore imajı kaynakla eşleşmeli.')
        elif command == 'run':
            require('--network' in args and args[args.index('--network') + 1] == 'none' and self.postgres_image in args and
                    '--pull=never' in args and '--rm' in args and '--privileged' not in args, 'Ağsız restore dışında container açılamaz.')
            result = self.engine(*args, data=data, stage=stage, timeout=timeout)
            target = result.decode().strip()
            require(re.fullmatch(r'[a-f0-9]{64}', target), 'Restore container kimliği eksik.')
            self.restore_targets.add(target)
            return result
        elif command in ('exec', 'inspect', 'rm'):
            targets = set(args) & (set(self.containers.values()) | self.restore_targets)
            require(len(targets) == 1, 'Onaylı tek staging container gerekli.')
            cid = targets.pop()
            if command == 'rm':
                require(cid in self.restore_targets, 'Yalnız bu işlemin restore containerı silinebilir.')
            elif cid in self.containers.values():
                self.container(next(kind for kind, value in self.containers.items() if value == cid))
        else:
            raise RuntimeError('Staging yönetim komutu izinli değil.')
        return self.engine(*args, data=data, stage=stage, timeout=timeout)

    def endpoint(self, container):
        require(container == self.containers['tenant'], 'Tenant PostgreSQL container kimliği uyuşmuyor.')
        result = self.engine('inspect', '--format',
                             '{{range $k,$v := .NetworkSettings.Networks}}{{println $k $v.IPAddress}}{{end}}',
                             container, stage='Staging PostgreSQL endpoint').decode().split()
        require(result == [self.project + '_tenant-db', self.address], 'PostgreSQL özel ağ adresi uyuşmuyor.')
        db_network = self.engine('network', 'inspect', '--format', '{{.Internal}}', result[0], stage='Staging PostgreSQL ağı')
        require(db_network.strip() == b'true', 'PostgreSQL ağı internal olmalı.')
        return self.address

    def runtime_proof(self, container, tenant, db, current):
        address = self.endpoint(container)
        command = """IFS= read -r PGPASSWORD; export PGPASSWORD; export PGCONNECT_TIMEOUT=5
exec psql -XqAtw -v ON_ERROR_STOP=1 \
  "host=$4 hostaddr=$1 port=5432 dbname=$2 user=$3 sslmode=verify-full sslrootcert=$5/ca.crt gssencmode=disable" \
  -c 'SELECT current_database(),session_user,current_user,host(inet_server_addr()),inet_server_port(),ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()'"""
        result = self.docker('exec', '-i', container, 'sh', '-ceu', command, 'staging', address, db, current['Role'],
                             self.services['tenant'], self.db_mount,
                             data=(current['Password'] + '\n').encode(), stage='Staging runtime TLS kanıtı')
        require(result.decode().strip() == f'{db}|{current["Role"]}|{current["Role"]}|{address}|5432|t' and
                current['TenantId'] == str(tenant), 'Staging runtime TLS hedefi uyuşmuyor.')

    def component(self, command, data=None):
        return self.docker('exec', '-i', '-e', 'FIRMA_STG01_OPERATIONS=1', self.containers['app'],
                           'dotnet', 'Server.dll', command, data=data, stage='Staging incelenmiş uygulama bileşeni')

    def package(self, command):
        value = json.loads(self.component(command))
        require(value['Revision'] == self.revision, 'EF paketi incelenen imaj revision ile uyuşmuyor.')
        return value

    def verify_proxy(self):
        net = json.loads(self.engine('network', 'inspect', '--format', '{{json .}}', self.ingress, stage='Staging ingress'))
        peers = net['Containers']
        require(net['Internal'] and self.containers['app'] in peers and self.containers['operator'] in peers and
                self.containers['tenant'] not in peers and self.containers['identity'] not in peers and
                any(value['IPv4Address'].partition('/')[0] == self.proxy and key not in self.containers.values()
                    for key, value in peers.items()), 'Özel staging ingress ve proxy peer doğrulanamadı.')

    def ready(self, path, *, revision=None, status=200, booking=False, operator=False):
        self.verify_proxy()
        suffix = 'firma.test' if self.test_hosts else 'firmarandevu.com'
        surface = 'operator' if operator else 'randevu' if booking else 'panel'
        host = f'{surface}.firmarandevu.com' if self.production else f'{surface}-staging.{suffix}'
        context = ssl.create_default_context(cadata=self.read(self.root / 'ingress-ca.crt', 65536).decode())
        with socket.create_connection((self.proxy, 443), timeout=6) as transport:
            with context.wrap_socket(transport, server_hostname=host) as tls:
                connection = http.client.HTTPSConnection(host, timeout=6, context=context)
                connection.sock = tls
                connection.request('GET', path, headers={'Host': host})
                result = connection.getresponse()
                try:
                    require(result.status == status,
                            f'Staging HTTPS durumu uyuşmuyor ({result.status}, beklenen {status}).')
                    require(revision is None or result.getheader('X-Mt-Application-Revision') == revision,
                            'Staging HTTPS yanıtının imaj revision başlığı uyuşmuyor.')
                finally:
                    connection.close()

    def recovery_credentials(self):
        credentials = {key: self.read(self.root / directory / name, 66).decode().strip()
                       for key, (directory, name) in CREDENTIALS.items()}
        raw = packed(credentials)
        Staging.validate_recovery_credentials(raw)
        return raw

    @staticmethod
    def validate_recovery_credentials(raw):
        content = json.loads(raw)
        require(set(content) == set(CREDENTIALS) and all(re.fullmatch(r'[0-9a-f]{64}', value) for value in content.values()),
                'Şifreli staging credential sözleşmesi uyuşmuyor.')

    def prove_keys(self, message):
        for payload in message['rings'].values():
            for name, encoded in payload.items():
                if name.startswith('key-'):
                    require(b'<encryptedSecret' in base64.b64decode(encoded, validate=True), 'Şifrelenmemiş key ring reddedildi.')
        if message['samples'] is None:
            certificates = {'app': self.app_config, 'operator': self.operator_config}
        else:
            certificates = {name: self.root / 'recovery-certificates' / name for name in ('app', 'operator')}
        for path in certificates.values():
            for name in ('protection.crt', 'protection.key'):
                self.read(path / name, 65536)
        message['certificates'] = {name: str(path) for name, path in certificates.items()}
        env = dict(os.environ, FIRMA_STG01_OPERATIONS='1')
        return json.loads(backup.binary(['dotnet', 'run', '--file', str(ROOT / 'deploy/Mt08aKeyProof.cs')],
                                        packed(message), env=env, stage='Linux sertifikalı anahtar kurtarma'))

    def crypt(self, data, key, operation):
        require(len(self.read(key, 32)) == 32 and len(data) <= backup.LIMIT + 34, 'Şifreli paket/anahtar boyutu geçersiz.')
        args = ['pwsh', '-NoProfile', '-NonInteractive', '-File', str(ROOT / 'deploy/Protect-SyntheticRecovery.ps1'),
                '-Operation', operation, '-KeyFile', str(key)]
        return base64.b64decode(backup.binary(args, base64.b64encode(data), stage='FRBK01 şifreli staging paketi',
                                             output_limit=2 * backup.LIMIT), validate=True)


def run_backup(stage, args):
    private = stage.backup_root
    key = private / 'keys' / f'{args.key.hex}.key'
    if args.action == 'newkey':
        backup.atomic(key, os.urandom(32))
        return {'keyId': args.key.hex}
    require(args.tenant is not None and (args.tenant.int or stage.production) and args.backup is not None and args.backup.int,
            'TenantId ve BackupId gerekli.')
    backup_id = args.backup.hex
    if args.action in ('plan', 'backup'):
        return backup.source_backup(args, args.tenant, backup_id, key)
    manifest, files = backup.read_bundle(args.tenant, backup_id, key)
    if args.action == 'restore':
        return backup.restore_bundle(args.tenant, manifest, files)
    result = {'result': 'integrity-verified', 'backupId': backup_id, 'tenant': str(args.tenant),
              'databases': sorted(manifest['sources']), 'commit': manifest['commit']}
    if stage.production:
        result['centralSnapshot'] = backup.sha(packed([manifest['sources'][name]['proof'] for name in ('platform', 'operator')]))
        result['capturedUtc'] = manifest['utc']
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--profile', required=True, type=Path)
    operations = parser.add_subparsers(dest='operation_type', required=True)
    install = operations.add_parser('provision')
    for field in ('operation', 'tenant'):
        install.add_argument(f'--{field}', type=UUID, required=True)
    for field in ('slug', 'name', 'email'):
        install.add_argument(f'--{field}', required=True)
    archive = operations.add_parser('backup')
    archive.add_argument('action', choices=('newkey', 'plan', 'backup', 'verify', 'restore'))
    archive.add_argument('--key', type=UUID, required=True)
    archive.add_argument('--tenant', type=UUID)
    archive.add_argument('--backup', type=UUID)
    upgrade = operations.add_parser('migrate')
    upgrade.add_argument('action', choices=('plan', 'prepare', 'prove', 'apply', 'status', 'resume', 'finalize'))
    for field in ('operation', 'tenant', 'key'):
        upgrade.add_argument(f'--{field}', type=UUID, required=True)
    upgrade.add_argument('--pilot', type=UUID, default=UUID(int=0))
    benchmark = operations.add_parser('benchmark')
    benchmark.add_argument('action', choices=('init', 'provision', 'plan', 'apply', 'status'))
    benchmark.add_argument('--run', type=UUID, required=True)
    target = benchmark.add_mutually_exclusive_group()
    target.add_argument('--slot', type=int)
    target.add_argument('--tenant', type=UUID)
    args = parser.parse_args()
    os.umask(0o077)
    stage = Staging(args.profile)
    backup.STAGING = stage
    backup.PRIVATE = migration.PRIVATE = stage.backup_root
    with stage.lease():
        stage.validate()
        args.sources = tuple(stage.containers[kind] for kind in ('tenant', 'identity', 'operator'))
        if args.operation_type == 'provision':
            from staging_provision import provision
            result = provision(stage, args)
        elif args.operation_type == 'backup':
            require(args.key.int, 'Geçerli KeyId gerekli.')
            result = run_backup(stage, args)
        elif args.operation_type == 'benchmark':
            from staging_benchmark import execute
            result = execute(stage, args)
        else:
            args.port = 443
            result = migration.execute(args)
        print(packed(result).decode())


if __name__ == '__main__':
    try:
        main()
    except RuntimeError as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, KeyError, tarfile.TarError, zipfile.BadZipFile, http.client.HTTPException) as error:
        sys.exit(f'Linux staging dosya, katalog, TLS veya paket sözleşmesi doğrulanamadı ({type(error).__name__}).')
