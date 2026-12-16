"""Exercise the real MT08 PowerShell/Python CLI in disposable MT06-C resources."""
from contextlib import contextmanager
import http.client
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import sys
import time
from uuid import UUID, uuid4

sys.path.insert(0, str(Path(__file__).resolve().parent))
from mt06c_migration_fixture import ROOT, backup, checked_fixture, migration, previous_schema

OPERATOR_IMAGE = 'firma-randevu-mt-operator:local'
IDENTITY = 'firma_randevu_mt_operator'
PLATFORM = 'firma_randevu_mt_platform'


def replace(text, old, new):
    backup.require(text.count(old) == 1, 'CLI fixture uyarlama noktası değişti.')
    return text.replace(old, new, 1)


def wait_until(check, timeout, error):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if result := check():
            return result
        time.sleep(.2)
    raise RuntimeError(error)


def run_child(args, data=None, *, env=None, timeout=160):
    return subprocess.run(args, input=data, stdin=subprocess.DEVNULL if data is None else None,
                          cwd=ROOT, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)


def cli_result(result, action):
    if result.returncode != 0:
        lines = re.sub(r'\x1b\[[0-9;]*m', '', result.stderr.decode('utf-8', errors='replace')).splitlines()
        # Omit paths, invocation lines and all subprocess payloads.
        messages = []
        for line in lines:
            message = line.rsplit('|', 1)[-1].strip()
            message = re.sub(r"'[^']*(?:[A-Za-z]:\\|\.local/)[^']*'", "'<yerel yol>'", message)
            message = re.sub(r'[a-f0-9]{32,}', '<fixture kimliği>', message)
            if re.fullmatch(r"[\w ,.'\"():/→<>-]{1,350}", message) and not message.startswith(('Line', 'from ')):
                messages.append(message)
        if not messages:
            kinds = [match.group(0) for line in lines for match in
                     re.finditer(r'\b[A-Z][A-Za-z]+(?:Exception|Error)\b', line)]
            messages = [f'Çıkış {result.returncode}. stdout {len(result.stdout)} stderr {len(result.stderr)}.',
                        '/'.join(dict.fromkeys(kinds))]
        raise RuntimeError(f'CLI {action}: {" / ".join(messages[-3:])}')
    return json.loads(result.stdout)


def container_proof(container, run, name, image, network):
    fmt = ('{{.Name}}|{{.Image}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|'
           '{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{.HostConfig.Privileged}}|'
           '{{len .HostConfig.Binds}}|{{len .HostConfig.PortBindings}}')
    found = backup.docker('inspect', '--format', fmt, container, stage='Geçici Operatör sahipliği').decode().strip()
    backup.require(found == f'/{name}|{image}|{run}|{network}|true|false|0|0', 'Geçici Operatör hedefi uyuşmuyor.')


@contextmanager
def operator_fixture(run):
    network = f'fr-mt06c-op-{run}'
    label = f'tr.firmarandevu.mt05a-run={run}'
    containers = []
    network_id = backup.docker('network', 'create', '--internal', '--label', label, network,
                               stage='Geçici Operatör ağı').decode().strip()
    try:
        backup.require(re.fullmatch(r'[a-f0-9]{64}', network_id), 'Geçici Operatör ağ kimliği.')
        env = dict(os.environ, POSTGRES_PASSWORD=secrets.token_hex(32))
        admin_password = env['POSTGRES_PASSWORD']
        pg_image = backup.docker('image', 'inspect', '--format', '{{.Id}}', backup.IMAGE, stage='MT PostgreSQL imajı').decode().strip()
        op_image = backup.docker('image', 'inspect', '--format', '{{.Id}}', OPERATOR_IMAGE, stage='MT Operatör imajı').decode().strip()
        names = (network + '-db', network + '-app')

        def start(name, image, extra, process_env, tail=()):
            args = ['docker', '--context', 'desktop-linux', 'run', '-d', '--rm', '--pull=never', '--label', label,
                    '--name', name, '--network', network, '--memory', '512m', *extra, image, *tail]
            result = run_child(args, env=process_env)
            identifier = result.stdout.decode().strip()
            backup.require(result.returncode == 0 and re.fullmatch(r'[a-f0-9]{64}', identifier), 'Geçici Operatör container başlatılamadı.')
            containers.append((identifier, name, image))
            container_proof(identifier, run, name, image, network)
            return identifier

        identity_db = start(names[0], pg_image, ['--network-alias', 'identity-db',
                            '--tmpfs', '/var/lib/postgresql:rw,nosuid,nodev,size=320m',
                            '-e', 'POSTGRES_PASSWORD', '-e', f'POSTGRES_DB={IDENTITY}',
                            '-e', 'POSTGRES_INITDB_ARGS=--locale=en_US.utf8'], env)
        stage = backup.docker
        def ready():
            try:
                stage('exec', identity_db, 'sh', '-ec',
                      'test "$(head -1 "$PGDATA/postmaster.pid")" = 1 && '
                      f'pg_isready -q -h /var/run/postgresql -U postgres -d {IDENTITY}', stage='Geçici Identity readiness', timeout=5)
                return True
            except RuntimeError:
                return False
        wait_until(ready, 35, 'Geçici Identity başlamadı.')
        secret = secrets.token_hex(32)
        config = (f'\\set database_name {IDENTITY}\n\\set instance_id firma-randevu-mt-operator\n'
                  f'\\set identity_password {secret}\n'
                  + (ROOT / 'deploy/subscription-operator-identity.sql').read_text(encoding='utf-8')).encode()
        def identity_setup():
            stage('exec', '-i', identity_db, 'psql', '-Xq', '-U', 'postgres', '-d', IDENTITY, '-v', 'ON_ERROR_STOP=1',
                  data=config, stage='Geçici Identity yapılandırması')
        identity_setup()
        stage('exec', identity_db, 'psql', '-Xq', '-U', 'postgres', '-d', IDENTITY, '-v', 'ON_ERROR_STOP=1', '-c',
              f'REVOKE ALL ON DATABASE {IDENTITY},postgres,template0,template1 FROM PUBLIC;', stage='Geçici Identity erişim sınırı')
        base = ['-e', 'ASPNETCORE_ENVIRONMENT=Development', '-e', 'Operator__InstanceId=firma-randevu-mt-operator',
                '-e', 'Operator__KeysDirectory=/app/keys', '-e', 'SubscriptionTarget__InstanceId=fixture-local',
                '-e', 'SubscriptionTarget__Name=Sentetik', '-e',
                'ConnectionStrings__SubscriptionTarget=Host=127.0.0.1;Port=1;Database=fixture;Username=fixture;Password=fixture',
                '-e', 'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Warning',
                '-e', 'ConnectionStrings__OperatorIdentity']
        env = dict(os.environ, ConnectionStrings__OperatorIdentity=
                   f'Host=identity-db;Database={IDENTITY};Username=postgres;Password={admin_password};GSS Encryption Mode=Disable',
                   OPERATOR_BOOTSTRAP_EMAIL='operator-cli@example.test', OPERATOR_BOOTSTRAP_PASSWORD='Aa!9'+secrets.token_hex(32))
        command = ['docker','--context','desktop-linux','run','--rm','--pull=never','--label',label,
                   '--name',network+'-init','--network',network,*base,'-e','OPERATOR_BOOTSTRAP_EMAIL',
                   '-e','OPERATOR_BOOTSTRAP_PASSWORD',op_image,'initialize-operator']
        result = run_child(command, env=env, timeout=55)
        backup.require(result.returncode == 0, 'Geçici Operatör Identity kurulamadı.')
        identity_setup()
        env['ConnectionStrings__OperatorIdentity'] = (
            f'Host=identity-db;Database={IDENTITY};Username=operator_identity_user;Password={secret};GSS Encryption Mode=Disable')
        operator = start(names[1], op_image, base, env)
        def ring_ready():
            try:
                return b'key-' in stage('exec', operator, 'ls', '/app/keys', stage='Geçici Operatör ring', timeout=5)
            except RuntimeError:
                return False
        wait_until(ring_ready, 25, 'Geçici Operatör key ring oluşturulmadı.')
        yield identity_db, operator
    finally:
        for container, name, image in reversed(containers):
            container_proof(container, run, name, image, network)
            backup.docker('stop', '--time', '5', container, stage='Geçici Operatör temizliği')
        found = backup.docker('network', 'inspect', '--format', '{{index .Labels "tr.firmarandevu.mt05a-run"}}',
                             network_id, stage='Geçici Operatör ağ sahipliği').decode().strip()
        backup.require(found == run, 'Ağ temizliği sahipliği uyuşmuyor.')
        backup.docker('network', 'rm', network_id, stage='Geçici Operatör ağ temizliği')


def prepare_cli(work, container, identity_db, operator, run, port):
    # Copy the normal entry points. Only local target discovery and fixture cut points are adapted.
    deploy = work / 'deploy'
    for name in ('Invoke-Mt08aBackup.ps1', 'Invoke-Mt08bMigration.ps1', 'Mt08aKeyProof.cs',
                 'mt08a_backup.py', 'mt08b_migration.py'):
        (deploy / name).write_bytes((ROOT / 'deploy' / name).read_bytes())
    backup.require((deploy / 'LocalCompose.ps1').is_file(), 'Fixture CLI hazırlığı eksik.')
    # The MT07 fixture's helper is already pinned to its main container.
    shell = deploy / 'Invoke-Mt08aBackup.ps1'
    text = shell.read_text(encoding='utf-8')
    text = replace(text, '$operator = Get-MtComposeArgs Operator', '')
    text = replace(text, '$db = @(docker @local ps -q db)', f"$db = @('{container}')")
    text = replace(text, '$identityDb = @(docker @operator ps -q identity-db)', f"$identityDb = @('{identity_db}')")
    text = replace(text, '$app = @(docker @operator ps -q operator)', f"$app = @('{operator}')")
    text = replace(text, "$budget = & (Join-Path $PSScriptRoot 'Test-Mt04aPerformanceBudget.ps1') -ExpectedGrowthBytes 1000000000 -UseAvailableCapacity | ConvertFrom-Json",
                   "$budget = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixture-capacity.json') -Raw | ConvertFrom-Json")
    text = text.replace('& python -B', '& python -X utf8 -B')
    for anchor, step in (
        ("        $budget = Get-Content", 'capacity'),
        ("        $local = Get-MtComposeArgs Local", 'docker-catalog'),
        ("        Assert-Mt08aPath $lock -Private", 'lease'),
        ("        Assert-Mt08aPath $tenantKeys -Private", 'tenant-keys'),
        ("    $env:FIRMA_MT08A_LOCAL = '1'", 'python-cli'),
    ):
        prefix = anchor[:len(anchor)-len(anchor.lstrip())]
        text = replace(text, anchor, f"{prefix}[Console]::Error.WriteLine('Fixture step {step}')\n{anchor}")
    shell.write_text(text, encoding='utf-8')
    source = deploy / 'mt08a_backup.py'
    text = source.read_text(encoding='utf-8')
    text = replace(text, 'from initialize_synthetic import no_links, require',
                   'sys.path.append(str(Path(__file__).resolve().parents[3] / "deploy"))\n'
                   'from initialize_synthetic import no_links, require')
    text = replace(text, 'cwd=ROOT, timeout=timeout', 'cwd=ROOT.parent.parent, timeout=timeout')
    text = replace(text, '"firma-randevu-mt-local_default"', f'"fr-mt05a-{run}"')
    text = replace(text, "== 56432, 'Tenant PostgreSQL endpoint", f"== {port}, 'Tenant PostgreSQL endpoint")
    text = replace(text, "    require(mount == 'volume|firma-randevu-mt-operator_operator_keys', 'Operatör key ring volume uyuşmuyor.')",
                   f"    require(not mount and container == {operator!r}, 'Geçici Operatör key ring hedefi uyuşmuyor.')")
    text = replace(text, 'def endpoint_address(container):\n', f'''def endpoint_address(container):
    require(container == {container!r} and docker('port',container,'5432/tcp',stage='Geçici endpoint').decode().strip()
            == '127.0.0.1:{port}', 'Fixture endpoint reddedildi.')
''')
    for anchor, step in (
        ("    for name in ('tenant', 'operator'):", 'backup-postgres'),
        ("    files['operator-keys.json'] = operator_keys", 'backup-key-rings'),
        ("    samples = key_proof(PRIVATE, tenant, files)", 'backup-key-proof'),
        ("    encrypted = crypt(archive.getvalue(), key, 'Encrypt')", 'backup-encryption'),
    ):
        text = replace(text, anchor, f"    print('Fixture step {step}',file=sys.stderr)\n{anchor}")
    source.write_text(text, encoding='utf-8')
    key_tool = deploy / 'Mt08aKeyProof.cs'
    text = key_tool.read_text(encoding='utf-8')
    text = replace(text, 'repository?.Name != "firma_randevu_sistemi_multitenant"',
                   f'repository?.Name != "mt05a-{run}" || repository.Parent?.Name != ".local"')
    key_tool.write_text(text, encoding='utf-8')
    source = deploy / 'mt08b_migration.py'
    text = source.read_text(encoding='utf-8')
    text = replace(text, '    sql(container, database, statements, write=True, role=migrator)\n', f'''    cut = os.environ.get('FIRMA_MT06C_FIXTURE_CUT')
    if cut and not isolated:
        require(container == {container!r} and cut in ('rollback','ack'), 'Fixture kesinti hedefi reddedildi.')
        if cut == 'rollback':
            statements = statements.replace('BEGIN;\\n', "BEGIN;\\nSET LOCAL application_name='cli-{run}';\\n", 1)
            require(statements.endswith('COMMIT;\\n'), 'Fixture commit sınırı uyuşmuyor.')
            statements = statements.removesuffix('COMMIT;\\n') + 'SELECT pg_sleep(30);\\nCOMMIT;\\n'
    sql(container, database, statements, write=True, role=migrator)
    if cut == 'ack' and not isolated:
        os._exit(75)
''')
    text = replace(text, """        state = control_state(container, tenant, operation)
    require(state['status'] == 'Active'""", """        state = control_state(container, tenant, operation)
        connection = http.client.HTTPConnection('127.0.0.1', args.port, timeout=8)
        try:
            connection.request('GET', f"/isletme/{state['slug']}/api/services/", headers={'Host': f'panel.firma.test:{args.port}'})
            require(connection.getresponse().status == 503, 'Finalized öncesinde ürün yolu kapalı değil.')
        finally:
            connection.close()
    require(state['status'] == 'Active'""")
    source.write_text(text, encoding='utf-8')
    return deploy


def exercise(value, work, container, identity_db, operator):
    run = value['Run']
    a, b = [UUID(item['Tenant']) for item in value['Tenants']]
    backup.require([item['Slug'] for item in value['Tenants']] == ['mt05a-a', 'mt05a-b'], 'Fixture tenant sırası.')
    app_port = value['AppPort']
    backup.require(isinstance(app_port, int) and 1024 < app_port <= 65535
                   and app_port not in (8080, 9080, 9092, 56432, value['PgPort']), 'Fixture uygulama portu.')
    package, _, grants = migration.migration_package()
    migration.running_release(app_port, '/health/ready', revision=package['targetCommit'])
    deploy = prepare_cli(work, container, identity_db, operator, run, value['PgPort'])
    stage = work / '.local/mt/mt08a/migrations'
    env = dict(os.environ, NO_COLOR='1')
    env.pop('FIRMA_MT06C_FIXTURE_CUT', None)
    # The enclosing fixture has run the physical VHDX and PostgreSQL capacity check before creating resources.
    backup.require(value.get('CapacityVerified') is True and shutil.disk_usage(work).free >= 1_000_000_000,
                   'Geçici CLI fiziksel disk kapasitesi doğrulanmadı.')
    (deploy / 'fixture-capacity.json').write_text('{"Allowed":true}', encoding='utf-8')

    def mt08a(action, *arguments):
        cli = ['pwsh','-NoProfile','-File',str(deploy/'Invoke-Mt08aBackup.ps1'),'-Action',action,*arguments]
        return cli_result(run_child(cli, env=env), action)

    key = UUID(mt08a('NewKey')['keyId'])
    chain = json.loads(backup.binary(['dotnet', str(migration.OFFLINE), 'mt08b-package'], stage='Kaynak migration paketi'))
    identity_before = backup.fingerprint(identity_db, 'operator', IDENTITY)
    a_before = migration.control_state(container, a, uuid4())
    initial_a = backup.fingerprint(container, 'tenant', a_before['db'])
    a_scope = ('-TenantId', str(a), '-KeyId', str(key))
    archive = mt08a('Backup', *a_scope)
    a_package = (*a_scope, '-BackupId', str(UUID(archive['backupId'])))
    verified = mt08a('Verify', *a_package)
    restored = mt08a('Restore', *a_package)
    invalidated = restored['databases']['tenant']['restoredSessionsInvalidated']
    backup.require(verified['databases'] == ['operator','platform','tenant'] and invalidated > 0
                   and restored['result'] == 'verified-quarantined-removed'
                   and all(entry['closed'] and entry['sourceDataAndSchemaMatch'] for entry in restored['databases'].values()),
                   'Hedef şema yedeği, restore parmak izi veya oturum temizliği uyuşmuyor.')

    def command(action, operation, chosen_key):
        checked_fixture(value)
        return ['pwsh','-NoProfile','-File',str(deploy/'Invoke-Mt08bMigration.ps1'),'-Action',action,
                '-TenantId',str(b),'-OperationId',str(operation),'-KeyId',str(chosen_key),'-ApplicationPort',str(app_port)]

    def invoke(action, operation, chosen_key=key, expected_error=None, child_env=env):
        result = run_child(command(action, operation, chosen_key), env=child_env)
        if expected_error is not None:
            backup.require(result.returncode != 0 and expected_error.encode() in result.stderr,
                           f'CLI {action} beklenen ret sonucu yok.')
            return None
        return cli_result(result, action)

    results = []
    for mode in ('normal','rollback','ack'):
        operation = uuid4()
        source = migration.control_state(container, b, operation)
        backup.require(source['status'] == 'Active' and source['provision'] == value['Tenants'][1]['Operation'],
                       'CLI fixture başlangıç durumu uyuşmuyor.')
        previous_schema(container, b, source, chain, grants)
        backup.require(backup.one(container, PLATFORM, "SELECT current_setting('app.platform_instance');")
                       == 'firma-randevu-mt-platform', 'Fixture platform marker uyuşmuyor.')
        backup.require(backup.sql(container, PLATFORM, f'''UPDATE control."Installations"
          SET "ObservedSchemaVersion"='{migration.SOURCE}',"Version"=gen_random_uuid(),"RoutingRevision"="RoutingRevision"+1
          WHERE "Id"='{b}' AND "DatabaseName"='{source['db']}' AND "Status"='Active' RETURNING "Id";''',
                                  write=True) == [str(b)], 'Fixture kaynak şema rotası hazırlanamadı.')
        # Include an actual payment as well as the period inserted by previous_schema.
        backup.sql(container, source['db'], '''INSERT INTO "SubscriptionPayments"
          ("Id","PeriodId","AmountTry","PaidOn","Reference","RequestKey","RequestHash","RecordedBy","RecordedAt")
          SELECT gen_random_uuid(),"Id",1000,"StartsOn",'MT06C-CLI',gen_random_uuid(),repeat('A',64),"RecordedBy",now()
          FROM "SubscriptionPeriods";''', write=True)
        business = migration.preserved_data(container, source['db'])
        before = backup.fingerprint(container, 'tenant', source['db'])
        planned = invoke('Plan', operation)
        backup.require(planned['history'] == package['source'], 'CLI kaynak zinciri eşleşmedi.')
        prepared = invoke('Prepare', operation)['state']
        proof = invoke('Prove', operation)
        backup.require(sorted(proof['backupResult']['databases']) == ['operator','platform','tenant']
                       and sorted(proof['restoreResult']['databases']) == ['operator','platform','tenant']
                       and proof['sourceProof'] == before, 'Üç veritabanlı şifreli paket kanıtı uyuşmuyor.')
        if mode == 'normal':
            invoke('Resume', uuid4(), expected_error='Resume mevcut OperationId')
            # A valid local key file for a different binding must fail before DDL.
            invoke('Apply', operation, UUID(mt08a('NewKey')['keyId']), expected_error='İşleme bağlı yedek anahtarı')
            applied = invoke('Apply', operation)
            backup.require(not applied['reconciled'] and applied['sqlSeconds'] is not None,
                           'Olağan CLI Apply DDL kanıtı eksik.')
        elif mode == 'rollback':
            cut_env = dict(env, FIRMA_MT06C_FIXTURE_CUT=mode)
            with subprocess.Popen(command('Apply',operation,key), cwd=ROOT, env=cut_env, stdin=subprocess.DEVNULL,
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE) as process:
                try:
                    def sleeping_backend():
                        return backup.one(container, source['db'], f"""SELECT coalesce(max(pid),0) FROM pg_stat_activity
                         WHERE datname=current_database() AND usename='mt07_migrator_{b.hex}'
                           AND application_name='cli-{run}' AND wait_event='PgSleep';""")
                    pid = wait_until(lambda: p if (p := sleeping_backend()) != '0' else None,
                                     22, 'CLI DDL commit öncesi kesinti noktasına ulaşmadı.')
                    backup.require(re.fullmatch(r'[0-9]+', pid) and
                                   backup.sql(container, source['db'], f'SELECT pg_terminate_backend({int(pid)});',
                                              write=True) == ['t'], 'Doğrulanmış CLI PostgreSQL bağlantısı kesilemedi.')
                    process.communicate(timeout=18)
                    backup.require(process.returncode != 0, 'Kesilen CLI beklenmedik başarı döndü.')
                finally:
                    if process.poll() is None:
                        process.kill()
            backup.require(backup.fingerprint(container,'tenant',source['db']) == before, 'Kesinti kaynak içeriğini değiştirdi.')
        else:
            cut_env = dict(env, FIRMA_MT06C_FIXTURE_CUT=mode)
            output = run_child(command('Apply',operation,key), env=cut_env)
            backup.require(output.returncode != 0, 'Commit sonrası kontrollü süreç kesintisi gerçekleşmedi.')
        if mode != 'normal':
            status = invoke('Status', operation)
            backup.require(status['history'] == package['source' if mode == 'rollback' else 'target']
                           and status['state'] == prepared and status['applied'] is None
                           and not (stage / f'{operation.hex}-applied.json').exists(), 'Kesinti sonrası CLI durumu uyuşmuyor.')
            resumed = invoke('Resume', operation)
            backup.require(resumed['reconciled'] == (mode == 'ack') and
                           (resumed['sqlSeconds'] is None) == (mode == 'ack'), 'CLI Resume uzlaştırma veya DDL sayısı uyuşmuyor.')
            results.append('rollback' if mode == 'rollback' else 'reconciled')
        backup.require(migration.preserved_data(container, source['db'], business['columns']) == business,
                       'CLI iş ve mali kayıtları değişti.')
        finalized = invoke('Finalize', operation)
        after = invoke('Status', operation)
        backup.require(finalized['result'] == 'active' and after['history'] == package['target']
                       and after['state']['events'] == ['Maintenance','SchemaVerified','Activated','Finalized']
                       and after['state']['revision'] == prepared['revision']+3, 'CLI Finalized şema veya revision uyuşmuyor.')
    backup.require(backup.fingerprint(identity_db,'operator',IDENTITY) == identity_before
                   and backup.fingerprint(container,'tenant',a_before['db']) == initial_a, 'A veya Operatör Identity içeriği değişti.')
    return dict(history=len(after['history']), matchingData=True, matchRestoreProof=True, finalisedRevision=after['state']['revision'],
                events=after['state']['events'], interruptions=results, backupDatabases=['operator','platform','tenant'],
                restoredSessionsInvalidated=invalidated, finalizedGate=True, normalApply=True,
                rejectedWrongOperation=True, rejectedWrongKey=True)


if __name__ == '__main__':
    sys.stderr.reconfigure(encoding='utf-8')
    try:
        value = json.load(sys.stdin)
        work, container = checked_fixture(value)
        with operator_fixture(value['Run']) as (identity_db, operator):
            result = exercise(value, work, container, identity_db, operator)
        print(json.dumps(result))
    except (OSError, ValueError, RuntimeError, KeyError, subprocess.TimeoutExpired) as error:
        sys.exit(str(error) if isinstance(error, RuntimeError) else type(error).__name__)
