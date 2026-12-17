"""Exercise reviewed DDL and restore only on the current disposable MT05A run."""
from contextlib import contextmanager
import http.client
import json
import os
from pathlib import Path
import re
import sys
import time
from uuid import UUID, uuid4

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'deploy'))
import mt08a_backup as backup
import mt08b_migration as migration


def checked_fixture(value):
    run, container, port = value['Run'], value['Container'], value['PgPort']
    backup.require(re.fullmatch(r'[0-9a-f]{32}', run) and re.fullmatch(r'[0-9a-f]{64}', container)
                   and isinstance(port, int) and 1024 < port <= 65535 and port not in (8080, 9080, 9092, 56432),
                   'Geçici migration fixture kimliği geçersiz.')
    work = ROOT / '.local' / f'mt05a-{run}'
    backup.no_links(work)
    fmt = ('{{.Name}}|{{.Config.Image}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|'
           '{{.HostConfig.NetworkMode}}|{{.HostConfig.AutoRemove}}|{{.HostConfig.Privileged}}|{{len .HostConfig.Binds}}')
    identity = backup.docker('inspect', '--format', fmt, container, stage='Geçici migration fixture').decode().strip()
    backup.require(identity == f'/fr-mt05a-db-{run}|{backup.IMAGE}|{run}|fr-mt05a-{run}|true|false|0'
                   and backup.docker('port', container, '5432/tcp', stage='Geçici port').decode().strip() == f'127.0.0.1:{port}'
                   and backup.one(container, 'postgres', "SELECT current_setting('app.mt05c_fixture',true);") == run,
                   'Geçici migration fixture sahipliği doğrulanamadı.')
    profile = json.loads(backup.secret_bytes(work / '.local/mt/mt04a/routing.json', backup.LIMIT))
    address = backup.docker('inspect', '--format', '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}',
                            container, stage='Geçici adres').decode().strip()
    backup.require(re.fullmatch(r'172\.\d+\.\d+\.\d+', address) and profile['Endpoints']['mt-local'] ==
                   {'LoopbackPort': port, 'ServerAddress': address}, 'Geçici endpoint profili uyuşmuyor.')
    return work, container


@contextmanager
def restore_target():
    run = uuid4().hex
    image = backup.docker('image', 'inspect', backup.IMAGE, '--format', '{{.Id}}', stage='Restore imajı').decode().strip()
    container = backup.docker('run', '-d', '--rm', '--pull=never', '--name', f'fr-mt08a-{run}', '--label',
                              f'{backup.LABEL}={run}', '--network', 'none', '--memory', '512m', '--cpus', '1',
                              '--tmpfs', '/var/lib/postgresql:rw,nosuid,nodev,size=512m',
                              '--env', 'POSTGRES_HOST_AUTH_METHOD=trust', '--entrypoint', '/usr/bin/timeout',
                              image, '360s', '/usr/local/bin/docker-entrypoint.sh', 'postgres',
                              '-c', 'listen_addresses=', stage='Koşu restore hedefi').decode().strip()
    try:
        backup.verify_container(container, run, image)
        deadline = time.monotonic() + 35
        while True:
            try:
                backup.docker('exec', container, 'sh', '-ec', 'pid=$(head -1 "$PGDATA/postmaster.pid"); '
                              'test "$(awk \'/^PPid:/{print $2}\' /proc/$pid/status)" = 1 && '
                              'pg_isready -q -h /var/run/postgresql -U postgres -d postgres',
                              stage='Restore readiness', timeout=5)
                break
            except RuntimeError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(.5)
        backup.sql(container, 'postgres', 'REVOKE ALL ON DATABASE postgres,template0,template1 FROM PUBLIC;', write=True)
        yield container, run, image
    finally:
        backup.verify_container(container, run, image)
        backup.docker('rm', '--force', container, stage='Koşu restore temizliği')


def restore(source, target, tenant, state, source_history, key, replay=None):
    container, run, image = target
    spec = backup.specs(tenant)['tenant']
    metadata = migration.identity(source, tenant, state, source_history)
    metadata['proof'] = backup.fingerprint(source, 'tenant', state['db'])
    archive = backup.crypt(backup.schema_dump(source, state['db'], '--format=custom'), key, 'Encrypt')
    backup.require(migration.identity(source, tenant, state, source_history)['oid'] == metadata['oid']
                   and backup.fingerprint(source, 'tenant', state['db']) == metadata['proof'], 'Yedek boyunca kaynak değişti.')
    role_sql = [f'CREATE ROLE {backup.id_sql(name)} {"LOGIN" if login else "NOLOGIN"} NOINHERIT;'
                for name, login in spec[2].items()]
    role_sql += [f'GRANT {backup.id_sql(role)} TO {backup.id_sql(member)} WITH INHERIT FALSE, SET TRUE;'
                 for role, member, *_ in metadata['memberships']]
    backup.sql(container, 'postgres', '\n'.join(role_sql), write=True)
    return backup.restore_database(container, 'tenant', spec, metadata, state['provision'],
                                   backup.crypt(archive, key, 'Decrypt'), run, image, replay=replay)


def previous_schema(container, tenant, state, package, grants):
    database, owner, roles, *_ = backup.specs(tenant)['tenant']
    backup.require(database == state['db'] and state['slug'] == 'mt05a-b', 'Geçici kaynak şema hedefi uyuşmuyor.')
    migration.identity(container, tenant, state, package['Migrations'])
    backup.require(backup.one(container, database, 'SELECT count(*) FROM public."TenantSessions";') == '0',
                   'Kaynak şema hazırlığı oturumlu bir hedefe uygulanamaz.')
    preserve = []
    for table in ('AspNetRoles', 'AspNetUsers', 'AspNetUserRoles', 'BusinessProfiles'):
        identifier = '"' + table + '"'  # Names come only from the static table list above.
        rows = backup.one(container, database, f"SELECT coalesce(jsonb_agg(t),'[]') FROM public.{identifier} t;")
        preserve.append(f'DELETE FROM public.{identifier}; INSERT INTO public.{identifier} '
                        f'SELECT * FROM jsonb_populate_recordset(NULL::public.{identifier},{backup.lit(rows)}::jsonb);')
    runtime = migration.runtime_role(tenant)
    backup.require(runtime in roles, 'Runtime hedefi uyuşmuyor.')
    grants = re.sub(r'\bapp_user\b', runtime, grants)
    backup.sql(container, database, f'''SET ROLE {owner};
DROP SCHEMA public CASCADE;
CREATE SCHEMA public AUTHORIZATION pg_database_owner;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO {runtime};
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
{package['SourceSql']}
BEGIN;
{''.join(preserve)}
{grants}
COMMIT;''', write=True, role=f'mt07_migrator_{tenant.hex}')
    backup.sql(container, database, (ROOT / 'deploy/mt04a-performance-seed.sql').read_text(encoding='utf-8')
               .replace('generate_series(0,2999)', 'generate_series(0,4)'), write=True)
    backup.sql(container, database, '''INSERT INTO "SubscriptionPeriods"
      ("Id","StartsOn","EndsOn","DueOn","AmountTry","RecordedBy","RecordedAt","Version")
      SELECT gen_random_uuid(),date_trunc('month',now())::date,(date_trunc('month',now())+interval '1 month')::date,
        current_date+14,3500,"Id",now(),gen_random_uuid() FROM "AspNetUsers";''', write=True)


def main(value):
    work, container = checked_fixture(value)
    backup.require([item['Slug'] for item in value['Tenants']] == ['mt05a-a', 'mt05a-b'], 'Koşu tenant kapsamı uyuşmuyor.')
    a, b = [UUID(item['Tenant']) for item in value['Tenants']]
    operation = uuid4()
    state_a, state_b = [migration.control_state(container, tenant, operation) for tenant in (a, b)]
    backup.require(all(state['provision'] == str(UUID(item['Operation'])) and state['slug'] == item['Slug']
                       for state, item in zip((state_a, state_b), value['Tenants'], strict=True)), 'Provisioning marker uyuşmuyor.')
    manifest, script, grants = migration.migration_package()
    app_port = value['AppPort']
    migration.running_release(app_port, '/health/ready', revision=manifest['targetCommit'])
    package = json.loads(backup.binary(['dotnet', str(migration.OFFLINE), 'mt08b-package'], stage='Kaynak migration paketi'))
    key = work / 'migration-fixture.key'
    backup.atomic(key, os.urandom(32))

    def http_status(path):
        connection = http.client.HTTPConnection('127.0.0.1', app_port, timeout=8)
        try:
            connection.request('GET', f'/isletme/mt05a-b/api/{path}', headers={'Host': f'panel.firma.test:{app_port}'})
            with connection.getresponse() as response:
                return response.status
        finally:
            connection.close()

    previous_schema(container, b, state_b, package, grants)
    backup.require(http_status('auth/csrf') == 503, 'Runtime kaynak tenant şemasını reddetmedi.')
    migration.transition(container, state_b, operation, 'Maintenance', manifest['sourceLast'], 'Maintenance')
    maintenance = migration.control_state(container, b, operation)
    migration.wait_drained(container, b, maintenance['db'])
    backup.require(http_status('auth/csrf') == 404, 'Bakım sırasında yeni HTTP admission açık.')
    business = migration.preserved_data(container, maintenance['db'])
    source_proof = backup.fingerprint(container, 'tenant', maintenance['db'])

    def rehearsal(isolated, database):
        oid = migration.identity(isolated, b, maintenance, manifest['source'])['oid']
        migration.apply_sql(isolated, b, database, state_b['provision'], oid, manifest['source'], manifest['target'],
                            script, grants, isolated=True)
        return migration.target_proof(isolated, b, maintenance, manifest, business)

    with restore_target() as target:
        restored_sessions = restore(container, target, a, state_a, manifest['target'], key)
        backup.require(restored_sessions['restoredSessionsInvalidated'] >= 1, 'Aktif oturum satırı restore kanıtında yok.')
        proof = restore(container, target, b, maintenance, manifest['source'], key, replay=rehearsal)['migration']
    backup.require(backup.fingerprint(container, 'tenant', maintenance['db']) == source_proof, 'Prova kaynak verisini değiştirdi.')
    oid = migration.identity(container, b, maintenance, manifest['source'])['oid']
    migration.apply_sql(container, b, maintenance['db'], state_b['provision'], oid, manifest['source'], manifest['target'],
                        script, grants, isolated=False)
    backup.require(migration.target_proof(container, b, maintenance, manifest, business) == proof, 'Uygulanan şema prova ile uyuşmuyor.')
    state = maintenance
    for status, event in (('Maintenance', 'SchemaVerified'), ('Active', 'Activated'), ('Active', 'Finalized')):
        migration.transition(container, state, operation, status, manifest['targetLast'], event)
        state = migration.control_state(container, b, operation)
        if event == 'Activated':
            backup.require(http_status('services/') == 503, 'Finalized öncesinde ürün rotası kapalı kalmadı.')
    backup.require(state['events'] == ['Maintenance','SchemaVerified','Activated','Finalized'], 'Routing audit zinciri uyuşmuyor.')
    print(json.dumps({'history': len(manifest['target']), 'restoredSessionsInvalidated': restored_sessions['restoredSessionsInvalidated'],
                      'revision': state['revision'], 'matchingData': True, 'matchRestoreProof': True, 'events': state['events']}))


if __name__ == '__main__':
    try:
        main(json.load(sys.stdin))
    except (OSError, RuntimeError, ValueError, KeyError) as error:
        # Database helpers already redact command input and output. No fixture paths, secrets or records are emitted.
        sys.exit(str(error) if isinstance(error, RuntimeError) else type(error).__name__)
