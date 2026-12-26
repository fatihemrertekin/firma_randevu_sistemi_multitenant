"""MT production backup and offline restore proof. No activation or live restore."""
import argparse
import base64
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import ssl
import stat
import sys
import tempfile
import traceback
from types import SimpleNamespace
from uuid import UUID
from zoneinfo import ZoneInfo
import zipfile

import mt08a_backup as backup
from staging_backup_schedule import private_file, run_set, save
from staging_operations import APP_UID, CREDENTIALS, Staging, packed, require, run_backup


PRODUCTION_ROOT = Path('/var/lib/firma-randevu-mt-production')
IMAGE = r'postgres:18\.6-trixie@sha256:[0-9a-f]{64}'


def server_id_bytes(source, profile):
    expected = str(UUID(profile['serverId']))
    require(UUID(expected).int and source.rstrip(b'\r\n') == expected.encode('ascii'),
            'Production sunucu kimliği kaynak ve operasyon profilinde aynı olmalı.')
    return expected.encode('ascii') + b'\n'


class Mirror:
    """Checksummed ciphertext transfer to a separately mounted, private backup target."""

    def __init__(self, stage, root):
        require(root.is_absolute() and root == root.resolve() and not root.is_relative_to(stage.root),
                'Bağımsız production yedek hedefi gerekli.')
        require(stage.test_hosts or root.is_mount() and root.stat().st_dev != stage.root.stat().st_dev,
                'Production yedek hedefi ayrı bir mount olmalı.')
        stage.directory(root)
        self.root = root
        self.retired = root / 'retired'
        self.retired.mkdir(mode=0o700, exist_ok=True)
        stage.directory(self.retired)

    @staticmethod
    def identity(path, entry):
        with private_file(path).open('rb') as stream:
            require(os.fstat(stream.fileno()).st_size == entry['size'] and
                    hashlib.file_digest(stream, 'sha256').hexdigest() == entry['sha256'], 'Yedek hedefi checksum uyuşmuyor.')

    def verify(self, entry):
        self.identity(self.root / entry['name'], entry)

    def upload(self, source, entry):
        destination = self.root / entry['name']
        if not destination.exists():
            with tempfile.NamedTemporaryFile(prefix='.partial-', dir=self.root) as output:
                with private_file(source).open('rb') as stream:
                    shutil.copyfileobj(stream, output)
                output.flush()
                os.fsync(output.fileno())
                self.identity(Path(output.name), entry)
                os.link(output.name, destination)
        self.verify(entry)
        return UUID(entry['backup']).hex

    def trash(self, entry):
        source = self.root / entry['name']
        retired = self.retired / entry['name']
        if not retired.exists():
            self.verify(entry)
            source.rename(retired)
        self.identity(retired, entry)
        if source.exists():
            self.verify(entry)
            source.unlink()


def daily(stage, target, key):
    root = stage.backup_root / 'scheduled'
    root.mkdir(mode=0o700, exist_ok=True)
    stage.directory(root)
    status = root / 'attempt.json'
    save(status, {'state': 'running', 'utc': datetime.now(timezone.utc).isoformat()})
    try:
        stage.validate()
        result = run_set(stage, backup, run_backup, Mirror(stage, target), root, key,
                         datetime.now(ZoneInfo('Europe/Istanbul')).date(), 'mt12b')
        save(root / 'latest.json', result)
    except Exception:
        save(status, {'state': 'failed', 'utc': datetime.now(timezone.utc).isoformat()})
        raise
    save(status, {'state': 'complete', 'utc': datetime.now(timezone.utc).isoformat()})
    return result


class Production(Staging):
    production = True
    services = {**Staging.services, 'tenant': 'mt-production-tenant-db', 'identity': 'mt-production-identity-db'}
    project_pattern = r'firma-randevu-mt-production|firma-randevu-mt12a-[0-9a-f]{32}'
    profile_fields = Staging.profile_fields | {'identityAddress', 'serverId'}
    config_mount = '/run/mt-production-config'
    keys_mount = '/run/mt-production-keys'
    db_mount = '/run/mt-production-db'
    platform_marker = 'firma-randevu-production-platform'
    identity_marker = 'firma-randevu-production-operator'

    def __init__(self, profile, previous_revision=None):
        super().__init__(profile, previous_revision)
        config = json.loads(self.read(profile, 8192))
        expected = Path('/var/lib/docker/volumes') / f'{self.project}-inputs' / '_data'
        require(self.root == (expected if self.test_hosts else PRODUCTION_ROOT) and
                self.project.startswith('firma-randevu-mt12a-') == self.test_hosts,
                'Production operasyon kökü veya sentetik kapsam uyuşmuyor.')
        self.identity_address = self.private_address(config['identityAddress'])
        require(self.identity_address not in (self.address, self.proxy), 'Ayrı Identity endpoint gerekli.')
        self.server_id = str(UUID(config['serverId']))
        require(UUID(self.server_id).int, 'Platform sunucu kimliği gerekli.')

    def validate(self, *, require_server_id=True):
        super().validate()
        if require_server_id or os.path.lexists(self.app_config / 'server-id'):
            self.verify_server_id()
        identity = self.containers['identity']
        group = self.project + '_identity-db'
        peers = self.engine('inspect', '--format',
                            '{{range $key,$value := .NetworkSettings.Networks}}{{println $key $value.IPAddress}}{{end}}',
                            identity, stage='Production Identity ağı').decode().split()
        isolated = self.engine('network', 'inspect', '--format', '{{.Internal}}', group,
                               stage='Production Identity ağ sınırı')
        require(peers == [group, self.identity_address] and isolated.strip() == b'true',
                'Production Identity adresi veya internal ağı uyuşmuyor.')
        for kind, db, role, credential in (
            ('tenant', 'firma_randevu_mt_platform', 'operator_control_router', 'router'),
            ('tenant', 'firma_randevu_mt_platform', 'operator_control_user', 'operatorPlatform'),
            ('identity', 'firma_randevu_mt_operator', 'operator_identity_user', 'operatorIdentity'),
        ):
            directory, name = CREDENTIALS[credential]
            password = self.read(self.root / directory / name, 66).strip()
            self.verify_tls_role(kind, db, role, password)

    def optional_app_mounts(self, mounts, expected):
        from mt12_smtp_runtime import app_mounts, socket_directory, RELAY_MOUNT
        if self.test_hosts:
            return False
        # The disabled legacy socket layout remains readable.
        if mounts == expected | {f'{RELAY_MOUNT} {socket_directory(self)} false'}:
            return True
        return mounts == expected | app_mounts(self)


    def verify_server_id(self):
        path = self.app_config / 'server-id'
        entry = path.lstat()
        require(stat.S_IMODE(entry.st_mode) == 0o600 and entry.st_uid == entry.st_gid == APP_UID,
                'Production server-id dosyası 1654:1654 ve 0600 olmalı.')
        server_id_bytes(self.read(path, 38), {'serverId': self.server_id})

    def prepare_server_id(self):
        inventory = backup.sql(self.containers['tenant'], 'firma_randevu_mt_platform', '''
SELECT "Id" FROM control."Servers" WHERE "PostgresEndpointReference"='mt-production';''')
        raw = server_id_bytes(self.read(self.root / 'server-id', 38), {'serverId': self.server_id})
        require(inventory == [self.server_id], 'Production sunucu envanteri operasyon profiliyle uyuşmuyor.')
        self.directory(self.app_config, APP_UID)
        path = self.app_config / 'server-id'
        if not os.path.lexists(path):
            with tempfile.NamedTemporaryFile(dir=self.app_config, prefix='.server-id-') as output:
                os.fchown(output.fileno(), APP_UID, APP_UID)
                os.fchmod(output.fileno(), 0o600)
                output.write(raw)
                output.flush()
                os.fsync(output.fileno())
                os.link(output.name, path)
            fd = os.open(self.app_config, os.O_RDONLY | os.O_DIRECTORY)
            try:
                os.fsync(fd)
            finally:
                os.close(fd)
        self.verify_server_id()

    def component(self, command, data=None):
        require(command == 'stg01-package' and data is None, 'Yalnız çevrimdışı migration paketi gerekli.')
        return self.docker('exec', '-i', '-e', 'FIRMA_STG01_OPERATIONS=1', '-e', 'DOTNET_ENVIRONMENT=Staging',
                           '-e', 'ASPNETCORE_ENVIRONMENT=Staging', self.containers['app'], 'dotnet', 'Server.dll', command,
                           stage='Üretim imajı çevrimdışı migration paketi')

    def verify_tls_role(self, kind, db, role, password):
        require(re.fullmatch(rb'[a-f0-9]{64}', password), 'Production credential biçimi uyuşmuyor.')
        address = self.address if kind == 'tenant' else self.identity_address
        command = '''IFS= read -r PGPASSWORD; export PGPASSWORD PGCONNECT_TIMEOUT=5
exec psql -XqAtw -v ON_ERROR_STOP=1 \
  "host=$1 hostaddr=$2 dbname=$3 user=$4 port=5432 sslmode=verify-full sslrootcert=/run/mt-production-db/ca.crt gssencmode=disable" \
  -c 'SELECT current_database(),session_user,current_user,host(inet_server_addr()),inet_server_port(),ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()' '''
        result = self.docker('exec', '-i', self.containers[kind], 'sh', '-ceu', command, 'proof', self.services[kind],
                             address, db, role, data=password + b'\n', stage='Production VerifyFull rol kanıtı')
        require(result.decode().strip() == f'{db}|{role}|{role}|{address}|5432|t', 'Production TLS hedefi uyuşmuyor.')

    def recovery_credentials(self):
        files = {f'{kind}/{name}': base64.b64encode(self.read(self.root / kind / name, 65536)).decode('ascii')
                 for kind in ('app-config', 'operator-config')
                 for name in ('postgres-ca.crt', 'protection.crt', 'protection.key')}
        quota_keys = 'app-config/booking-quota-keys'
        path = self.root / quota_keys
        if path.exists() or path.is_symlink():
            files[quota_keys] = base64.b64encode(self.read(path, 132)).decode('ascii')
        raw = packed({'credentials': json.loads(super().recovery_credentials()), 'files': files})
        self.validate_recovery_credentials(raw)
        return raw

    @staticmethod
    def validate_recovery_credentials(raw):
        value = json.loads(raw)
        require(set(value) == {'credentials', 'files'}, 'Production kurtarma materyali biçimi uyuşmuyor.')
        Staging.validate_recovery_credentials(packed(value['credentials']))
        required = {f'{kind}/{name}' for kind in ('app-config', 'operator-config')
                    for name in ('postgres-ca.crt', 'protection.crt', 'protection.key')}
        quota_keys = 'app-config/booking-quota-keys'
        require(required <= set(value['files']) <= required | {quota_keys}, 'Eksik veya beklenmeyen kurtarma dosyası.')
        files = {name: base64.b64decode(data, validate=True) for name, data in value['files'].items()}
        require(all(0 < len(data) <= 65536 for data in files.values()), 'Sertifika materyali boyutu uyuşmuyor.')
        if quota_keys in files:
            raw_keys = files[quota_keys]
            require(len(raw_keys) <= 132 and re.fullmatch(rb'[a-f0-9]{64}(?:\r?\n[a-f0-9]{64})?(?:\r?\n)?', raw_keys)
                    and len(set(raw_keys.splitlines())) == len(raw_keys.splitlines()),
                    'Rezervasyon kota anahtar biçimi geçersiz.')
        for kind in ('app-config', 'operator-config'):
            ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT).load_verify_locations(cadata=files[f'{kind}/postgres-ca.crt'].decode('ascii'))
        return files

    def prove_keys(self, message, material):
        files = self.validate_recovery_credentials(material)
        for ring in message['rings'].values():
            require(all(b'<encryptedSecret' in base64.b64decode(value, validate=True)
                        for name, value in ring.items() if name.startswith('key-')), 'Şifresiz Data Protection kaydı reddedildi.')
        with tempfile.TemporaryDirectory(prefix='mt12b-certificates-', dir='/dev/shm') as scratch:
            root = Path(scratch)
            for directory in ('app-config', 'operator-config'):
                (root / directory).mkdir(mode=0o700)
                for name in ('protection.crt', 'protection.key'):
                    relative = f'{directory}/{name}'
                    backup.atomic(root / relative, files[relative])
            message['certificates'] = {kind: str(root / f'{kind}-config') for kind in ('app', 'operator')}
            env = dict(os.environ, FIRMA_STG01_OPERATIONS='1', FIRMA_MT12B_RECOVERY='1')
            return json.loads(backup.binary(['dotnet', 'run', '--file', str(backup.ROOT / 'deploy/Mt08aKeyProof.cs')],
                                            packed(message), env=env, stage='Production koruma anahtarı provası'))

    @classmethod
    def offline(cls, root, image):
        require(sys.platform == 'linux' and os.geteuid() == 0 and root.is_absolute() and root == root.resolve()
                and root.name == 'production-recovery' and not root.is_relative_to(PRODUCTION_ROOT)
                and re.fullmatch(IMAGE, image), 'Ayrı offline Linux kurtarma kökü ve sabit PostgreSQL digest gerekli.')
        stage = cls.__new__(cls)
        stage.root = root
        stage.containers = {}
        stage.restore_targets = set()
        stage.backup_root = root / 'backup'
        stage.postgres_image = stage.engine('image', 'inspect', image, '--format', '{{.Id}}',
                                            stage='Offline PostgreSQL imajı').decode().strip()
        require(re.fullmatch(r'sha256:[a-f0-9]{64}', stage.postgres_image), 'Offline imaj kimliği uyuşmuyor.')
        for path in (root, stage.backup_root, stage.backup_root / 'reports', root / 'keys', root / 'packages'):
            stage.directory(path)
        return stage


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='action', required=True)
    schema = commands.add_parser('onboarding-schema')
    schema.add_argument('--profile', required=True, type=Path)
    lifecycle = commands.add_parser('lifecycle-schema')
    lifecycle.add_argument('--profile', required=True, type=Path)
    owner_access = commands.add_parser('owner-access-schema')
    owner_access.add_argument('--profile', required=True, type=Path)
    finance = commands.add_parser('finance-tenant')
    finance.add_argument('--profile', required=True, type=Path)
    finance.add_argument('--tenant', required=True, type=UUID)
    provisioning = commands.add_parser('provision')
    provisioning.add_argument('--profile', required=True, type=Path)
    provisioning.add_argument('--step', choices=('prepare', 'issue-owner', 'renew-owner', 'revoke-owner', 'confirm-owner', 'activate'), required=True)
    provisioning.add_argument('--tenant', required=True, type=UUID)
    provisioning.add_argument('--operation', required=True, type=UUID)
    provisioning.add_argument('--verified-recipient', action='store_true')
    provisioning.add_argument('--approval', type=UUID)
    recovery = commands.add_parser('owner-recovery')
    recovery.add_argument('--profile', required=True, type=Path)
    recovery.add_argument('--tenant', required=True, type=UUID)
    recovery.add_argument('--approval', required=True, type=UUID)
    recovery.add_argument('--verified-recipient', action='store_true')
    recovery.add_argument('--revoke', action='store_true')
    release = commands.add_parser('release')
    release.add_argument('--profile', required=True, type=Path)
    release.add_argument('--step', choices=('package', 'plan', 'prepare', 'prove', 'apply', 'resume', 'status',
                                            'finalize', 'platform-plan', 'platform-apply', 'prepare-server-id',
                                            'cutover-check', 'rollback-check'), required=True)
    for name in ('source', 'target', 'approval'):
        release.add_argument(f'--{name}', required=name != 'approval')
    for name in ('images', 'previous'):
        release.add_argument(f'--{name}', nargs=2, required=True, metavar=('APP', 'OPERATOR'))
    for name in ('tenant', 'operation', 'key', 'version'):
        release.add_argument(f'--{name}', type=UUID)
    release.add_argument('--routing-revision', type=int)
    release.add_argument('--targets', nargs='+', type=UUID)
    release.add_argument('--pilot', type=UUID, default=UUID(int=0))
    smtp_kit = commands.add_parser('smtp-kit')
    smtp_kit.add_argument('--profile', required=True, type=Path)
    smtp_kit.add_argument('--output', required=True, type=Path)
    smtp_runtime = commands.add_parser('smtp-runtime-check')
    smtp_runtime.add_argument('--profile', required=True, type=Path)
    smtp_runtime.add_argument('--expected', required=True)
    for operation in ('newkey', 'backup', 'daily', 'restore'):
        command = commands.add_parser(operation)
        command.add_argument('--key', required=True, type=UUID)
        if operation != 'restore':
            command.add_argument('--profile', required=True, type=Path)
        else:
            command.add_argument('--root', required=True, type=Path)
            command.add_argument('--postgres-image', required=True)
            command.add_argument('--tenant-only', action='store_true')
            command.add_argument('--release-binding-sha')
        if operation == 'daily':
            command.add_argument('--mirror', required=True, type=Path)
        if operation in ('backup', 'restore'):
            target = command.add_mutually_exclusive_group(required=True)
            target.add_argument('--tenant', type=UUID)
            target.add_argument('--central-only', action='store_true')
            command.add_argument('--archive', required=True, type=UUID)
    args = parser.parse_args()
    if args.action in ('backup', 'restore'):
        require(args.central_only or args.tenant.int, 'TenantId gerekli.')
        if args.central_only:
            args.tenant = UUID(int=0)
    os.umask(0o077)
    require((getattr(args, 'key', None) is None or args.key.int) and not any(os.environ.get(key) for key in
            ('DOCKER_HOST', 'DOCKER_CONTEXT', 'DOCKER_CONFIG', 'DOCKER_TLS_VERIFY', 'DOCKER_CERT_PATH')),
            'Açık anahtar kimliği ve yerel Linux Docker socket gerekli.')
    reviewed = None
    if args.action == 'release':
        import mt12c_release
        require(sys.platform == 'linux' and os.geteuid() == 0, 'Yetkili Linux release hesabı gerekli.')
        reviewed = mt12c_release.package(Production, args)
    stage = (Production.offline(args.root, args.postgres_image) if args.action == 'restore' else
             Production(args.profile, reviewed[0]['sourceCommit'] if reviewed else None))
    backup.STAGING, backup.PRIVATE = stage, stage.backup_root
    with stage.lease():
        schemas = ('onboarding-schema', 'lifecycle-schema', 'owner-access-schema')
        if args.action == 'release':
            stage.validate(require_server_id=args.step not in ('package', 'prepare-server-id'))
            from mt08b_migration import bind_private
            bind_private(stage.backup_root)
            result = mt12c_release.execute(stage, args, reviewed)
        elif args.action == 'smtp-kit':
            from mt08b_migration import reviewed_bytes
            from mt12_smtp_runtime import recovery_fragment
            stage.validate()
            result = recovery_fragment(stage, args.output, reviewed_bytes)
        elif args.action == 'smtp-runtime-check':
            from mt12_smtp_runtime import proof
            stage.validate()
            result = proof(stage)
            require(args.expected == (result['sha256'] or 'absent'), 'SMTP runtime ayar özeti B cutover ile uyuşmuyor.')
        elif args.action in ('provision', 'finance-tenant', 'owner-recovery', *schemas):
            stage.validate()
            if args.action in schemas:
                from mt08b_migration import reviewed_bytes
                name = args.action.removesuffix('-schema')
                program = reviewed_bytes(f'deploy/operator-control/{name}.sql')
                backup.sql(stage.containers['tenant'], 'firma_randevu_mt_platform', program.decode(), write=True)
                result = {f'{name}Schema': 'verified'}
            elif args.action == 'finance-tenant':
                from production_finance import upgrade
                result = upgrade(stage, args.tenant)
            elif args.action == 'owner-recovery':
                from production_provision import recover
                result = recover(stage, args)
            else:
                from production_provision import execute
                args.owner_email = sys.stdin.readline(256).strip() if args.step == 'prepare' and not sys.stdin.isatty() else None
                result = execute(stage, args)
        elif args.action == 'restore':
            key = stage.root / 'keys' / f'{args.key.hex}.key'
            encrypted = stage.read(stage.root / 'packages' / f'{args.archive.hex}.frbk', backup.LIMIT + 34)
            binding = None
            if args.release_binding_sha:
                raw = stage.read(stage.root / 'release-binding.json', 256 * 1024)
                require(hashlib.sha256(raw).hexdigest() == args.release_binding_sha, 'Release yedek bağı hash uyuşmuyor.')
                binding = json.loads(raw)
                require(binding['backupId'] == args.archive.hex and binding['keyId'] == str(args.key),
                        'Release yedek bağı arşiv veya anahtarla uyuşmuyor.')
            manifest, files = backup.read_bundle(args.tenant, args.archive.hex, key, maintenance=binding, encrypted=encrypted)
            sample = (datetime.now(timezone.utc) - datetime.fromisoformat(manifest['utc'])).total_seconds()
            require(0 <= sample, 'Arşiv tarihi gelecekte.')
            result = backup.restore_bundle(args.tenant, manifest, files, tenant_only=args.tenant_only)
            result['sampleArchiveAgeSeconds'] = round(sample, 3)
        else:
            if args.action == 'daily':
                result = daily(stage, args.mirror, args.key)
            else:
                stage.validate()
                source = tuple(stage.containers[kind] for kind in ('tenant', 'identity', 'operator'))
                result = run_backup(stage, SimpleNamespace(action=args.action, sources=source, key=args.key,
                                    tenant=getattr(args, 'tenant', None), backup=getattr(args, 'archive', None)))
                if args.action == 'backup':
                    package = stage.backup_root / 'packages' / f'{args.archive.hex}.frbk'
                    digest = hashlib.sha256(stage.read(package, backup.LIMIT + 34)).hexdigest()
                    result = {**result, 'archiveSha256': digest}
    print(json.dumps(result), flush=True)


if __name__ == '__main__':
    try:
        main()
    except RuntimeError as error:
        print(str(error), file=sys.stderr)
        sys.exit(1)
    except (OSError, ValueError, TypeError, KeyError, zipfile.BadZipFile) as error:
        frame = traceback.extract_tb(error.__traceback__)[-1]
        print(f'Production operasyonu durdu ({frame.name}, {type(error).__name__}, {getattr(error, "errno", None)}).',
              file=sys.stderr)
        sys.exit(1)
