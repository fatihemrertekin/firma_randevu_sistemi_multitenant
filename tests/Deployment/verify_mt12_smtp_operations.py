"""Targeted production SMTP operations acceptance. PostgreSQL targets are disposable and networkless."""

import argparse
import base64
from contextlib import contextmanager
from datetime import date
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
from zipfile import ZipFile
from io import BytesIO
from unittest.mock import patch
from types import SimpleNamespace
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'deploy'))

import mt08a_backup as backup
import mt12c_release as release
import mt12_smtp_egress as egress
import mt12_smtp_runtime as runtime

PLATFORM = 'firma_randevu_mt_platform'
MARKER = 'firma-randevu-production-platform'
RUN = uuid4().hex
LABEL = 'tr.firmarandevu.mt12-smtp-test'
CONTEXT = ('docker', '--context', 'desktop-linux') if os.name == 'nt' else ('docker', '--host', 'unix:///var/run/docker.sock')


def run(args, data=None, expected=True):
    result = subprocess.run(args, input=data, capture_output=True, timeout=70)
    if (result.returncode == 0) != expected:
        error = result.stderr.decode(errors='replace').splitlines()[:3]
        raise RuntimeError(f'İzole işlem sonucu uyuşmuyor ({args[0]}): {error}')
    return result.stdout


def read(path):
    return (ROOT / path).read_text(encoding='utf-8-sig').encode()


def verify_static():
    platform = backup.migration_contract('platform', 'HEAD')
    tenant_chain = backup.migration_contract('tenant', 'HEAD')
    assert len(platform) == 4 and len(tenant_chain) == 49
    # This SMTP-only package starts after quota installation and the 49 tenant migrations.
    base, target = map(lambda ref: release.migration.git('rev-parse', ref).decode().strip(), ('f1920c2b', 'HEAD'))
    assert backup.migration_contract('tenant', base) == tenant_chain
    assert release.migration.git('diff', '--name-only', '3b9afa98', base, '--', release.QUOTA_SQL)
    original_git = release.migration.git
    a, b = 'sha256:' + 'a' * 64, 'sha256:' + 'b' * 64
    def engine(*args, **_):
        if args[0] == 'image':
            return f'{args[-1]}|{base if args[-1] == a else target}'.encode()
        assert args[0] == 'run' and '--network=none' in args
        return backup.packed({'Revision': target, 'Migrations': tenant_chain, 'PlatformMigrations': platform, 'Ef': '10.0.16', 'Steps': []})

    # Off-Git fixture supplies the uncommitted reviewed bytes without weakening the production clean checkout guard.
    def fixture_git(*args):
        if args == ('rev-parse', 'HEAD'):
            return target.encode()
        if args[:2] == ('status', '--porcelain'):
            return b''
        return original_git(*args)

    args = SimpleNamespace(source=base, target=target, previous=(a, a), images=(b, b))
    with patch.object(release.migration, 'git', side_effect=fixture_git), patch.object(release.migration, 'reviewed_bytes', side_effect=read):
        manifest, _, _ = release.package(SimpleNamespace(engine=engine), args)
        assert not manifest['ownerEmailQuotaChanged'] and manifest['packageSha'] == backup.sha(backup.packed(
            {key: value for key, value in manifest.items() if key != 'packageSha'}))
    assert manifest['platformDdl'][-1]['name'] == 'owner-email-quota'
    assert manifest['ownerSmtpArtifacts'] == {path: backup.sha(read(path)) for path in runtime.ARTIFACTS}
    with patch.object(release.migration, 'reviewed_bytes', side_effect=read):
        sql = release.platform_sql(manifest)
        assert 'CREATE OR REPLACE FUNCTION control.reserve_owner_smtp_attempt()' in sql
        manifest['platformDdl'][-1]['sha256'] = '0' * 64
        try:
            release.platform_sql(manifest)
        except RuntimeError:
            pass
        else:
            raise AssertionError('Değiştirilmiş kota hash kabul edildi.')
    good = ';; ->>HEADER<<- opcode: QUERY, status: NOERROR, id: 7\nsmtp.gmail.com. 600 IN CNAME test.gmail.com.\ntest.gmail.com. 21 IN A 8.8.8.8\n'
    assert list(egress.gmail_answers(good).values()) == [21]
    for message in (good.replace('NOERROR', 'NXDOMAIN'), good.replace('8.8.8.8', '127.0.0.1'),
                    good.replace('test.gmail.com. 21', 'other.example. 21')):
        try:
            egress.gmail_answers(message)
        except ValueError:
            pass
        else:
            raise AssertionError('Güvenilmeyen DNS kaydı kabul edildi.')
    with patch.object(egress, 'resolve_gmail', side_effect=TimeoutError), patch.object(egress.socket, 'socket') as connect:
        try:
            egress.connect_gmail()
        except TimeoutError:
            connect.assert_not_called()
        else:
            raise AssertionError('DNS zaman aşımı bağlantı açtı.')
    with tempfile.TemporaryDirectory(prefix='mt12-smtp-kit-', dir=ROOT / '.local') as work:
        directory = Path(work)
        app, operator = directory / 'app', directory / 'operator'
        app.mkdir()
        operator.mkdir()
        original = {runtime.SECTION: {'Enabled': True, 'Tenants': [str(uuid4())], 'Username': 'owner@example.test',
                                      'FromAddress': 'owner@example.test', 'NotBeforeUtcDay': date.today().isoformat()}}
        (app / runtime.NAME).write_bytes(backup.packed(original))
        (app / 'owner-smtp-app-password').write_bytes(b'FIXTURE-SECRET')
        stage = SimpleNamespace(app_config=app, operator_config=operator, root=directory, backup_root=directory, test_hosts=True,
                                read=lambda path, _: path.read_bytes(), directory=lambda _: None)
        before = runtime.proof(stage)
        try:
            runtime.proof(stage, closed=True)
        except RuntimeError:
            pass
        else:
            raise AssertionError('Açık SMTP ile cutover veya rollback kabul edildi.')
        output = directory / f'smtp-kit-{RUN}'
        assert runtime.recovery_fragment(stage, output, read)['smtpEnabled'] is False
        restored = runtime.parse((output / runtime.NAME).read_bytes())
        assert restored == dict(original[runtime.SECTION], Enabled=False)
        assert before == runtime.proof(stage) and not (output / 'owner-smtp-app-password').exists()
        assert all(b'FIXTURE-SECRET' not in member.read_bytes() for member in output.iterdir())
    return sql


def docker(*args, data=None, expected=True):
    return run((*CONTEXT, *args), data=data, expected=expected)


@contextmanager
def postgres(index):
    image = 'firma-randevu-mt-postgres:18.6-trixie'
    identifier = docker('image', 'inspect', '--format', '{{.Id}}', image).decode().strip()
    assert re.fullmatch(r'sha256:[a-f0-9]{64}', identifier)
    container = docker('run', '-d', '--rm', '--network=none', '--pull=never', '--label', f'{LABEL}={RUN}',
                       '--name', f'fr-mt12-smtp-{RUN}-{index}', '--tmpfs', '/var/lib/postgresql:rw,nosuid,nodev,size=256m',
                       '-e', 'POSTGRES_HOST_AUTH_METHOD=trust', identifier, '-c', 'listen_addresses=').decode().strip()
    assert re.fullmatch('[a-f0-9]{64}', container)
    try:
        info, = json.loads(docker('inspect', container))
        assert info['Image'] == identifier and info['Config']['Labels'][LABEL] == RUN and info['HostConfig']['NetworkMode'] == 'none'
        assert not info['HostConfig']['PortBindings'] and not info['HostConfig']['Binds']
        docker('exec', container, 'sh', '-ec', 'for i in $(seq 1 40); do pg_isready -q -h /var/run/postgresql && sleep 1 && exit 0; sleep 1; done; exit 1')
        yield container
    finally:
        if docker('inspect', '--format', '{{index .Config.Labels "' + LABEL + '"}}', container).decode().strip() == RUN:
            docker('stop', '--time', '8', container)


def psql(container, sql, database=PLATFORM, role='postgres', expected=True):
    return docker('exec', '-i', container, 'psql', '-XqAt', '-v', 'ON_ERROR_STOP=1', '-d', database, '-U', role,
                  data=sql.encode(), expected=expected).decode().strip()


def prepare(container, install):
    psql(container, f"""
CREATE ROLE operator_control_owner NOLOGIN NOINHERIT;
CREATE ROLE operator_control_migrator LOGIN NOINHERIT;
CREATE ROLE operator_control_user LOGIN NOINHERIT;
CREATE ROLE operator_control_router LOGIN NOINHERIT;
GRANT operator_control_owner TO operator_control_migrator WITH INHERIT FALSE, SET TRUE;
CREATE DATABASE {PLATFORM} OWNER operator_control_owner TEMPLATE template0;
REVOKE ALL ON DATABASE {PLATFORM} FROM PUBLIC;
GRANT CONNECT ON DATABASE {PLATFORM} TO operator_control_migrator,operator_control_user,operator_control_router;
ALTER DATABASE {PLATFORM} SET app.platform_instance='{MARKER}';
""", database='postgres')
    if not install:
        return
    install_schema(container)


def install_schema(container):
    for name in ('check-target.sql', 'migrations.sql', 'install.sql'):
        docker('exec', '-i', container, 'sh', '-c', f'cat > /tmp/{name}', data=read(f'deploy/operator-control/{name}'))
    docker('exec', container, 'psql', '-XqAt', '-U', 'operator_control_migrator', '-d', PLATFORM,
           '-v', f'database_name={PLATFORM}', '-v', f'instance_id={MARKER}', '-f', '/tmp/install.sql')


def verify_pg(sql):
    quota = 'SELECT count(*),max("Attempts") FROM control."OwnerSmtpDailyAttempts";'
    with postgres('source') as source, postgres('restore') as restored:
        prepare(source, install=True)
        prepare(restored, install=False)
        psql(source, sql, database='postgres', role='operator_control_migrator', expected=False)
        psql(source, sql, role='postgres', expected=False)
        psql(source, sql, role='operator_control_migrator')
        assert psql(source, f'SELECT {release.QUOTA_ACL};') == 't'
        assert psql(source, 'SELECT control.reserve_owner_smtp_attempt();', role='operator_control_router') == 't'
        psql(source, 'SELECT control.reserve_owner_smtp_attempt();', role='operator_control_user', expected=False)
        psql(source, quota, role='operator_control_router', expected=False)
        assert psql(source, quota) == '1|1'
        psql(source, sql, role='operator_control_migrator')
        install_schema(source)
        assert psql(source, quota) == '1|1' and psql(source, f'SELECT {release.QUOTA_ACL};') == 't'
        dump = docker('exec', source, 'pg_dump', '-U', 'postgres', '-Fc', PLATFORM)
        with tempfile.TemporaryDirectory(prefix='mt12-smtp-frbk-', dir=ROOT / '.local') as work:
            key = Path(work) / 'fixture.key'
            key.write_bytes(secrets.token_bytes(32))
            secret_args = ('pwsh', '-NoProfile', '-NonInteractive', '-File', str(ROOT / 'deploy/Protect-SyntheticRecovery.ps1'))
            archive = BytesIO()
            with ZipFile(archive, 'w') as package:
                package.writestr('platform.dump', dump)
                package.writestr('manifest.json', backup.packed({'platform.dump': backup.sha(dump)}))
            ciphertext = base64.b64decode(run((*secret_args, '-Operation', 'Encrypt', '-KeyFile', str(key)), base64.b64encode(archive.getvalue())))
            assert ciphertext.startswith(b'FRBK01')
            plaintext = base64.b64decode(run((*secret_args, '-Operation', 'Decrypt', '-KeyFile', str(key)), base64.b64encode(ciphertext)))
            with ZipFile(BytesIO(plaintext)) as package:
                restored_dump = package.read('platform.dump')
                assert json.loads(package.read('manifest.json')) == {'platform.dump': backup.sha(restored_dump)}
        docker('exec', '-i', restored, 'pg_restore', '-U', 'postgres', '-d', PLATFORM, '--exit-on-error', data=restored_dump)
        assert psql(restored, quota) == '1|1' and psql(restored, f'SELECT {release.QUOTA_ACL};') == 't'
        assert psql(restored, 'SELECT count(*) FROM control."__EFMigrationsHistory";') == '4'
        psql(restored, sql, role='operator_control_migrator')
        assert psql(restored, quota) == '1|1'


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--postgres', action='store_true')
    args = parser.parse_args()
    assert Path.cwd() == ROOT and not any(os.getenv(env) for env in ('DOCKER_HOST', 'DOCKER_CONTEXT', 'DOCKER_CONFIG'))
    (ROOT / '.local').mkdir(exist_ok=True)
    for suite in ('test_smtp_crl_maintenance.py', 'test_owner_email_pilot_link.py'):
        subprocess.run((sys.executable, '-B', '-m', 'unittest', 'discover',
                        '-s', str(ROOT / 'tests/Deployment'), '-p', suite),
                       check=True, timeout=60)
    program = verify_static()
    result = {'packageHash': True, 'dnsFailClosed': True, 'recoveryKit': True}
    if args.postgres:
        if os.name == 'nt':
            assert run(('docker', 'context', 'show')).strip() == b'desktop-linux'
        assert docker('info', '--format', '{{.OSType}}').strip() == b'linux'
        verify_pg(program)
        result.update(postgres=True, reinstall=True, quotaPreserved=True, frbk01PlatformDump=True)
    print(json.dumps(result))
