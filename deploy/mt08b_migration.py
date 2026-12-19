"""Windows MT08B, one explicitly named local tenant per invocation."""
import argparse
from contextlib import contextmanager
import ctypes
from ctypes import wintypes
import http.client
import json
import os
import re
import sys
import time
from types import SimpleNamespace
from uuid import UUID, uuid4
import zipfile

import mt08a_backup as backup
from mt08a_backup import ROOT, PRIVATE, require, packed, sha, sql, one, lit
from production_release import guard, history_guard, transaction_sql


AUDIT = 'MT08BMigration'
SOURCE = '20261218223746_TenantWhatsAppStatusJobs'
TARGET = '20261219210325_TenantWhatsAppRemainingEvents'
HISTORY = 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C"'
LOCK = '70808,1'
CONTROL = 'firma_randevu_mt_platform'
OFFLINE = ROOT / 'src/Server/bin/Release/net10.0/Server.dll'
ADMITTED = -1
BLOCKED = 0


@contextmanager
def management_lease():
    # Same Windows share-mode exclusion as MT07 and MT08A. The worker owns the handle itself.
    path = ROOT / '.local/mt/mt07/provision.lock'
    backup.no_links(path)
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    enter = kernel.CreateFileW
    enter.argtypes = (wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID,
                      wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE)
    enter.restype = wintypes.HANDLE
    leave = kernel.CloseHandle
    leave.argtypes = (wintypes.HANDLE,)
    handle = enter(str(path), 0x80000000, 0, None, 3, 0x00200000, None)
    require(handle != ctypes.c_void_p(-1).value, 'Provisioning, backup veya migration kilidi kullanımda.')
    try:
        yield
    finally:
        leave(handle)


def git(*args):
    return backup.binary(['git', *args], stage='Git kaynak sözleşmesi')


def reviewed_bytes(path):
    return git('show', f'HEAD:{path}').decode('utf-8-sig').replace('\r\n', '\n').encode()


def migration_package():
    git_head, tree = git('rev-parse', 'HEAD', 'HEAD^{tree}').decode().splitlines()
    paths = ['src/Server', 'deploy/release-migrations.json', 'deploy/app-user-grants.sql', 'deploy/release-schema-check.sql']
    require(not git('status', '--porcelain', '--', *paths), 'Migration üretimi temiz kaynak checkout gerektirir.')
    if backup.STAGING:
        ef = backup.STAGING.package('stg01-upgrade-package')
    else:
        os.environ.update(FIRMA_MT07_LOCAL='1', DOTNET_ENVIRONMENT='Development', ASPNETCORE_ENVIRONMENT='Development')
        ef = json.loads(backup.binary(['dotnet', str(OFFLINE), 'mt08b-package'], stage='Çevrimdışı EF migration paketi'))
    target = backup.migration_contract('tenant', git_head)
    platform = backup.migration_contract('platform', git_head)
    require(ef['Revision'] == git_head and ef['Migrations'] == target
            and ef['PlatformMigrations'] == platform and target[-2:] == [SOURCE, TARGET]
            and re.fullmatch(r'10\.0\.\d+', ef['Ef']), 'EF derlemesi veya gözden geçirilen migration zinciri uyuşmuyor.')
    grants = reviewed_bytes('deploy/app-user-grants.sql')
    source = b''.join(reviewed_bytes(f'src/Server/Infrastructure/Migrations/{TARGET}{suffix}.cs')
                      for suffix in ('', '.Designer'))
    decision = json.loads(git('show', 'HEAD:deploy/release-migrations.json'))[TARGET]
    script = ef['Sql'].encode()
    require(decision['mode'] == 'maintenance' and decision['source'] == sha(source)
            and decision['sql'] == sha(script) and decision['grants'] == sha(grants)
            and not re.search(rb'(?m)^\s*\\', script), 'SQL, migration incelemesi veya runtime grants checksum uyuşmuyor.')
    manifest = dict(format='mt08b-package-1', sourceCommit=git_head, sourceTree=tree,
                    sourceContract='EF-prefix', targetCommit=git_head, targetTree=tree,
                    source=target[:-1], target=target, sourceLast=target[-2], targetLast=TARGET,
                    platform=platform, postgres=backup.VERSION, ef=ef['Ef'], sql=sha(script),
                    grants=sha(grants), aclCheck=sha(reviewed_bytes('deploy/release-schema-check.sql')),
                    compatibility='maintenance', rollback='no-down-or-in-place-restore')
    manifest['packageSha'] = sha(packed(manifest))
    return manifest, script.decode(), grants.decode()


def save(operation, stage, data):
    backup.atomic(PRIVATE / 'migrations' / f'{operation.hex}-{stage}.json', packed(data))


def load(operation, stage):
    path = PRIVATE / 'migrations' / f'{operation.hex}-{stage}.json'
    backup.no_links(path)
    return json.loads(backup.secret_bytes(path, 256 * 1024)) if path.exists() else None


def bind_private(path):
    global PRIVATE
    PRIVATE = path


def tenant_spec(tenant):
    stage = backup.STAGING
    finance = getattr(stage, 'production', False) and (stage.root / 'operator-config' / f'finance-{tenant.hex}').exists()
    return backup.specs(tenant, finance=finance)['tenant']


def control_state(container, tenant, operation, *, audit=AUDIT, prepared=False):
    spec = tenant_spec(tenant)
    production = getattr(backup.STAGING, 'production', False)
    platform = backup.metadata(container, 'platform', backup.specs(tenant)['platform'], None)
    provisioning_proof = '''CASE WHEN i."Status"='Provisioning' THEN
       a."Operation"='MT09BProgress' AND a."Outcome"='Prepared'
       ELSE a."Operation"='MT07Provision' AND a."Outcome"='Verified' END''' if production and prepared else (
        '''a."Operation"='MT07Provision' AND a."Outcome"='Verified' ''')
    state = json.loads(one(container, CONTROL, f"""
SELECT json_build_object('id',i."Id",'slug',i."Code",'db',i."DatabaseName",
 'server',i."ServerId",'endpoint',s."PostgresEndpointReference",'secret',i."RuntimeSecretReference",
 'status',i."Status",'version',i."Version",'revision',i."RoutingRevision",'schema',i."ObservedSchemaVersion",
 'provision', (SELECT a."CorrelationId" FROM control."OperationAuditLogs" a
    WHERE a."InstallationId"=i."Id" AND ({provisioning_proof})),
 'events', ARRAY(SELECT a."Outcome" FROM control."OperationAuditLogs" a WHERE a."InstallationId"=i."Id"
    AND a."Operation"={lit(audit)} AND a."CorrelationId"='{operation}' ORDER BY a."OccurredAt",a."Id"))
FROM control."Installations" i JOIN control."Servers" s ON s."Id"=i."ServerId"
WHERE i."Id"='{tenant}' AND i."RoutingMode"='CentralPath';
"""))
    require(state['id'] == str(tenant) and state['server'] == (backup.STAGING.server_id if production else backup.SERVER)
            and state['endpoint'] == ('mt-production' if production else 'mt-local')
            and state['db'] == spec[0] and state['secret'] == f'mt07-{tenant.hex}'
            and isinstance(state['provision'], str) and UUID(state['provision']).int
            and UUID(state['version']).int and state['revision'] > 0
            and re.fullmatch(r'[a-z0-9]+(?:-[a-z0-9]+)*', state['slug']), 'Tenant platform envanteri uyuşmuyor.')
    state['productProof'] = backup.PRODUCT_PLATFORM_MIGRATION in platform['migrations']
    return state


def transition(container, current, operation, next_status, schema, event, *, audit=AUDIT):
    # PostgreSQL roles are cluster-wide. The platform CAS, audit and login gate can commit together.
    limits = {'Maintenance': BLOCKED, 'Activated': ADMITTED, 'HttpBlocked': BLOCKED}
    admission = limits.get(event)
    role = runtime_role(UUID(current['id']))
    prior_gate = (f"AND EXISTS(SELECT FROM pg_roles WHERE rolname='{role}' "
                  f"AND rolconnlimit={BLOCKED if admission == ADMITTED else ADMITTED})"
                  if admission is not None else '')
    alter = '' if admission is None else (
        f'RESET ROLE;\nALTER ROLE {role} CONNECTION LIMIT {admission};')
    product_proof = current['productProof'] and audit == AUDIT
    proof_column = ',"ProofRevision"' if product_proof else ''
    proof_revision = (f', CASE WHEN {lit(event)} <> \'HttpBlocked\' THEN "RoutingRevision" END'
                      if product_proof else '')
    result = sql(container, CONTROL, rf"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
WITH changed AS (
 UPDATE control."Installations" SET "Status"={lit(next_status)},"ObservedSchemaVersion"={lit(schema)},
   "Version"=gen_random_uuid(),"RoutingRevision"="RoutingRevision"+1,"UpdatedAt"=now()
 WHERE "Id"={lit(current['id'])} AND "Version"={lit(current['version'])} AND "RoutingRevision"={int(current['revision'])}
   AND "Status"={lit(current['status'])} AND "ObservedSchemaVersion"={lit(current['schema'])}
   AND "ServerId"={lit(current['server'])} AND "DatabaseName"={lit(current['db'])}
   AND "RuntimeSecretReference"={lit(current['secret'])} AND "Code"={lit(current['slug'])}
   {prior_gate}
   AND ({lit(event)} IN ('Activated','HttpBlocked') OR NOT EXISTS(SELECT FROM control."OperationAuditLogs"
      WHERE "Operation"={lit(audit)} AND "CorrelationId"='{operation}' AND "Outcome"={lit(event)}))
 RETURNING "Id","RoutingRevision"
), audited AS (
 INSERT INTO control."OperationAuditLogs" ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId"{proof_column})
 SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000',"Id",{lit(audit)},{lit(event)},now(),'{operation}'{proof_revision}
 FROM changed
)
SELECT count(*)=1 AS mt08b_moved FROM changed \gset
\if :mt08b_moved
{alter}
\else
ROLLBACK;
\quit 3
\endif
COMMIT;
SELECT 1;
""", write=True, role='operator_control_migrator' if admission is None else 'postgres')
    require(result == ['', '1'], 'Platform Version/RoutingRevision geçişi uygulanamadı.')


def utility_consent_constraint(container, database, *, scoped):
    expected = 'IS NOT NULL' if scoped else 'IS NULL'
    return one(container, database, f"""
SELECT EXISTS(SELECT FROM pg_constraint WHERE conrelid='public."WhatsAppConsents"'::regclass
    AND conname='CK_WhatsAppConsents_Proof' AND contype='c' AND convalidated
    AND pg_get_constraintdef(oid) LIKE '%whatsapp-appointment-v2%'
    AND (NULLIF(strpos(pg_get_constraintdef(oid), 'whatsapp-appointment-v3'), 0) {expected}));
""") == 't'


def status_jobs_schema(container, database, *, expanded):
    expected = 'IS NOT NULL' if expanded else 'IS NULL'
    return one(container, database, f"""
SELECT to_regclass('public."IX_WhatsAppJobs_AppointmentId_AppointmentVersion_Kind"') IS NOT NULL
 AND EXISTS(SELECT FROM pg_index WHERE indexrelid='public."IX_WhatsAppJobs_AppointmentId_StartsAt_LeadMinutes"'::regclass
     AND indisunique AND indisvalid AND indpred IS NOT NULL)
 AND EXISTS(SELECT FROM pg_index
     WHERE indexrelid=to_regclass('public."IX_WhatsAppJobs_AppointmentId_AppointmentVersion_Kind"')
       AND indisunique AND indisvalid AND indpred IS NOT NULL)
 AND EXISTS(SELECT FROM pg_constraint WHERE conrelid='public."WhatsAppJobs"'::regclass
     AND conname='CK_WhatsAppJobs_Time' AND convalidated
     AND strpos(pg_get_constraintdef(oid), 'Confirmation') > 0
     AND (NULLIF(strpos(pg_get_constraintdef(oid), 'Pending'), 0) {expected})
     AND (NULLIF(strpos(pg_get_constraintdef(oid), 'Rescheduled'), 0) {expected}))
 AND ((SELECT count(*) FROM pg_attribute WHERE attrelid='public."WhatsAppJobs"'::regclass
       AND attname='Kind' AND NOT attisdropped) = 1);
""") == 't'


def identity(container, tenant, state, history, *, historical=True):
    spec = tenant_spec(tenant)
    proof = backup.metadata(container, 'tenant', spec, state['provision'], history)
    backup.access_rights(container, 'tenant', state['db'], spec[2])
    if historical and history[-1] == SOURCE:
        require(one(container, state['db'], """
SELECT to_regclass('public."TenantSessions"') IS NOT NULL
 AND to_regclass('public."PublicBookingBlocks"') IS NOT NULL
 AND to_regclass('public."PublicBookingOtpChallenges"') IS NOT NULL
 AND EXISTS (SELECT FROM public."PublicBookingOtpRestoreGate" WHERE "Id"=1)
 AND EXISTS(SELECT FROM pg_attribute WHERE attrelid='public."PublicBookingQuotaEvents"'::regclass
     AND attname='SessionHash' AND NOT attisdropped)
 AND to_regclass('public."IX_AppointmentMoveCommands_AuditSnapshot"') IS NOT NULL
 AND EXISTS(SELECT FROM pg_constraint WHERE conrelid='public."AppointmentMoveCommands"'::regclass
     AND conname='CK_AppointmentMoveCommands_Previous' AND convalidated);
""") == 't', 'Kaynak şema gözden geçirilmiş migration ile uyuşmuyor.')
        require(utility_consent_constraint(container, state['db'], scoped=True) and
                status_jobs_schema(container, state['db'], expanded=False), 'Kaynak WhatsApp izin veya iş şeması uyuşmuyor.')
    return proof


def credential_file(tenant, database):
    raw = backup.secret_bytes(backup.tenant_credential_path(tenant), 8192)
    return backup.credential(raw, tenant, database), sha(raw)


def runtime_role(tenant):
    return f'mt07_runtime_{tenant.hex}'


def role_limit(container, tenant):
    return int(one(container, 'postgres', f"SELECT rolconnlimit FROM pg_roles WHERE rolname='{runtime_role(tenant)}';"))


def wait_drained(container, tenant, database):
    require(role_limit(container, tenant) == BLOCKED, 'Yeni runtime oturumları açık.')
    deadline = time.monotonic() + 18
    while True:
        gate = one(container, database, f"""
SELECT pg_try_advisory_xact_lock({LOCK}) AND NOT EXISTS (
 SELECT FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid()
 AND backend_type='client backend') AND NOT EXISTS (
 SELECT FROM pg_prepared_xacts WHERE database=current_database());
""")
        if gate == 't':
            return
        require(time.monotonic() < deadline, 'Tenant işlemleri süre içinde boşalmadı. Bakım korunuyor.')
        time.sleep(.25)


def no_other_operation(container, operation, pilot, tenant, manifest=None):
    if manifest is not None:
        pending = sql(container, CONTROL, f"""
SELECT json_build_array(a."CorrelationId",a."InstallationId")::text FROM control."OperationAuditLogs" a
 WHERE a."Operation"='{AUDIT}' AND a."Outcome"='Maintenance' AND a."CorrelationId"<>'{operation}'
 AND NOT EXISTS (SELECT FROM control."OperationAuditLogs" z WHERE z."Operation"=a."Operation"
       AND z."CorrelationId"=a."CorrelationId" AND z."InstallationId"=a."InstallationId" AND z."Outcome"='Finalized');
""")
        for entry in pending:
            prior, id = map(UUID, json.loads(entry))
            saved = load(prior, 'intent')
            proof = load(prior, 'proved')
            drained = load(prior, 'drained')
            require(id != tenant and saved and proof and drained and load(prior, 'applied') and
                    saved['packageSha'] == manifest['packageSha'], 'Önceki migration doğrulanmadı. Yeni hedef durduruldu.')
            state = require_maintenance(container, id, prior, drained)
            verify_applied(container, SimpleNamespace(tenant=id), manifest, state, saved, proof)
        require(not pilot.int, 'Merkezi release hedefleri sıralı doğrulanır.')
        return None
    require(one(container, CONTROL, f"""
SELECT NOT EXISTS (SELECT FROM control."OperationAuditLogs" a
 WHERE a."Operation"='{AUDIT}' AND a."Outcome"='Maintenance' AND a."CorrelationId"<>'{operation}'
 AND NOT EXISTS (SELECT FROM control."OperationAuditLogs" z WHERE z."Operation"=a."Operation"
       AND z."CorrelationId"=a."CorrelationId" AND z."InstallationId"=a."InstallationId" AND z."Outcome"='Finalized'));
""") == 't', 'Önceki migration tamamlanmadı. Yeni dalga başlatılmadı.')
    if pilot.int:
        record = load(pilot, 'finalized')
        require(record and record['tenant'] != str(tenant)
                and one(container, CONTROL, f"""
SELECT EXISTS (SELECT FROM control."OperationAuditLogs" WHERE "Operation"='{AUDIT}'
 AND "CorrelationId"='{pilot}' AND "InstallationId"={lit(record['tenant'])} AND "Outcome"='Finalized');
""") == 't', 'Pilot doğrulaması eksik.')
        return record
    return None


def check_initial_version(args, state):
    require(state['version'] == str(args.version) and state['revision'] == args.routing_revision,
            'Onaylı Version veya RoutingRevision uyuşmuyor.')


def routing_proof(container, state):
    view = 'SuspendedFinanceTargets' if state['status'] == 'Suspended' else 'ProductRoutingTargets'
    result = sql(container, CONTROL, f'''SELECT "ProvisioningOperation"::text FROM control."{view}"
WHERE "TenantId"={lit(state['id'])};''')
    require(result == [state['provision']], 'Mevcut tenant yaşam döngüsü yetkisi doğrulanamadı.')


def preserved_data(container, database, contract=None):
    if contract is None:
        contract = sql(container, database, """
SELECT json_build_array(table_name,array_agg(column_name ORDER BY ordinal_position))::text
FROM information_schema.columns WHERE table_schema='public'
AND table_name <> '__EFMigrationsHistory' AND table_name IN
 (SELECT tablename FROM pg_tables WHERE schemaname='public')
GROUP BY table_name ORDER BY table_name COLLATE "C";
""")
    expressions = []
    for entry in contract:
        table, columns = json.loads(entry)
        quoted = lambda value: '"' + value.replace('"', '""') + '"'
        fields = ','.join('t.' + quoted(column) for column in columns)
        expressions.append(f"""SELECT encode(sha256(convert_to(coalesce(string_agg(row_hash,'' ORDER BY row_hash),''),'UTF8')),'hex')
FROM (SELECT encode(sha256(convert_to(row_to_json(p)::text,'UTF8')),'hex') AS row_hash
      FROM public.{quoted(table)} t CROSS JOIN LATERAL (SELECT {fields}) p) rows;""")
    sequence_proof = sql(container, database, backup.SEQUENCES_SQL)
    return {'columns': contract, 'rows': sha(packed(sql(container, database, '\n'.join(expressions)))),
            'sequences': sequence_proof}


def apply_sql(container, tenant, database, provision, oid, source, target, script, grants, *, isolated):
    spec = tenant_spec(tenant)
    migrator = f'mt07_migrator_{tenant.hex}'
    owner = spec[1]
    role = runtime_role(tenant)
    gate = ADMITTED if isolated else BLOCKED
    target_guard = f"""
current_database()={lit(database)} AND session_user='{migrator}' AND current_user='{owner}'
AND EXISTS(SELECT FROM pg_database d JOIN pg_db_role_setting s ON d.oid=s.setdatabase
 WHERE d.oid={int(oid)} AND d.datname=current_database() AND d.datdba=current_user::regrole AND s.setrole=0
 AND 'app.tenant_id={tenant}'=ANY(s.setconfig) AND 'app.mt07_operation_id={provision}'=ANY(s.setconfig))
AND EXISTS(SELECT FROM pg_roles WHERE rolname='{role}' AND rolconnlimit={gate})
AND NOT EXISTS(SELECT FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid()
 AND usesysid IS NOT NULL)
"""
    acl_sql = reviewed_bytes('deploy/release-schema-check.sql').decode()
    acl_sql = re.sub(r'\bapp_user\b', role, acl_sql).replace('migration_owner', owner)
    statements = f"""BEGIN;
SET LOCAL search_path TO public, pg_catalog;
SET LOCAL ROLE {owner};
{guard(f'pg_try_advisory_xact_lock({LOCK})', 'Tenant maintenance lock held')}
{guard(target_guard, 'Tenant migration target or drain mismatch')}
{history_guard(source)}
{transaction_sql(script)}
{transaction_sql(re.sub(r'\bapp_user\b', role, grants))}
{history_guard(target)}
{acl_sql}
COMMIT;
"""
    sql(container, database, statements, write=True, role=migrator)


def target_proof(container, tenant, state, manifest, old_data):
    identity(container, tenant, state, manifest['target'], historical=False)
    actual = preserved_data(container, state['db'], old_data['columns'])
    require(actual['rows'] == old_data['rows'] and set(old_data['sequences']) <= set(actual['sequences']),
            'İş, Identity, oturum veya mali veriler önceki şema projeksiyonuyla uyuşmuyor.')
    if manifest['format'] == 'mt08b-package-1':
        require(utility_consent_constraint(container, state['db'], scoped=True) and
                status_jobs_schema(container, state['db'], expanded=True), 'Hedef WhatsApp izin veya iş şeması doğrulanamadı.')
    return backup.fingerprint(container, 'tenant', state['db'])


def running_release(port, path, *, revision=None):
    if backup.STAGING:
        return backup.STAGING.ready(path, revision=revision)
    require(1024 <= port <= 65535 and port not in (9080, 9092, 56432), 'Ayrı sentetik uygulama loopback portu gerekli.')
    connection = http.client.HTTPConnection('127.0.0.1', port, timeout=6)
    try:
        connection.request('GET', path, headers={'Host': f'panel.firma.test:{port}'})
        response = connection.getresponse()
        require(response.status == 200 and
                (revision is None or response.getheader('X-Mt-Application-Revision') == revision),
                'Hedef sentetik uygulama sürümü veya readiness uyuşmuyor.')
    finally:
        connection.close()


def prepare(args, manifest, state, container, initial):
    operation, tenant = args.operation, args.tenant
    require(state['schema'] == manifest['sourceLast'], 'Platform kaynak şema sürümü uyuşmuyor.')
    central = manifest['format'] == 'mt12c-release-1'
    raw = identity(container, tenant, state, manifest['source'], historical=not central)
    credential, credential_sha = credential_file(tenant, state['db'])
    if initial is None:
        require(state['status'] in (('Active','Suspended') if central else ('Active',)) and
                not state['events'] and role_limit(container, tenant) == ADMITTED,
                'Yeni işlem için doğrulanmış erişim durumu gerekli.')
        if central:
            check_initial_version(args, state)
            routing_proof(container, state)
        pilot = no_other_operation(container, operation, args.pilot, tenant, manifest if central else None)
        require(not pilot or pilot['packageSha'] == manifest['packageSha'], 'Pilot farklı migration paketine ait.')
        backup.runtime_proof(container, tenant, state['db'], credential)
        initial = dict(tenant=str(tenant), operation=str(operation), oid=raw['oid'], original=state,
                       cluster=backup.cluster_identity(container), packageSha=manifest['packageSha'],
                       credentialSha=credential_sha, pilot=str(args.pilot))
        save(operation, 'intent', initial)
    require(raw['oid'] == initial['oid'] and credential_sha == initial['credentialSha'],
            'Bakım sırasında DB ya da credential değişmiş.')
    if state['status'] == initial['original']['status']:
        require(state == initial['original'] and role_limit(container, tenant) == ADMITTED,
                'Başlangıç platform kaydı değişti.')
        transition(container, state, operation, 'Maintenance', state['schema'], 'Maintenance')
        state = control_state(container, tenant, operation)
    original = initial['original']
    require(state['status'] == 'Maintenance' and state['events'] == ['Maintenance']
            and state['revision'] == original['revision'] + 1 and state['version'] != original['version']
            and all(state[key] == original[key] for key in ('id', 'slug', 'db', 'server', 'endpoint', 'secret', 'schema', 'provision')),
            'İşlem kendi bakım kaydını doğrulayamadı.')
    require(role_limit(container, tenant) == BLOCKED, 'Bakım runtime girişini kapatmamış.')
    started = time.monotonic()
    wait_drained(container, tenant, state['db'])
    existing = load(operation, 'drained')
    if existing is None:
        save(operation, 'drained', {'state': state, 'seconds': round(time.monotonic() - started, 3)})
    else:
        require(existing['state'] == state, 'Bakım routing kimliği değişmiş.')
    return {'result': 'drained', 'state': state}


def require_maintenance(container, tenant, operation, drained):
    current = control_state(container, tenant, operation)
    require(drained and current == drained['state'] and current['status'] == 'Maintenance'
            and role_limit(container, tenant) == BLOCKED, 'İşlem Version, RoutingRevision veya bakım kapısı değişmiş.')
    return current


def read_proof(args, binding, proof=None):
    tenant = args.tenant
    require(binding and args.key.int and str(args.key) == binding['keyId'], 'İşleme bağlı yedek anahtarı gerekli.')
    key = PRIVATE / 'keys' / f'{args.key.hex}.key'
    encrypted = backup.secret_bytes(PRIVATE / 'packages' / f"{binding['backupId']}.frbk", backup.LIMIT + 34)
    digest = sha(encrypted)
    require(proof is None or proof['binding'] == binding and proof['encryptedSha'] == digest,
            'Yedek checksum veya işlem bağı uyuşmuyor.')
    manifest, files = backup.read_bundle(tenant, binding['backupId'], key, maintenance=binding, encrypted=encrypted)
    require(manifest['clusters']['tenant'] == binding['cluster']
            and manifest['sources']['tenant']['oid'] == binding['oid'] and manifest['routing'] == binding['routing'],
            'Yedek DB kimliği veya bakım routing kaydı uyuşmuyor.')
    return manifest, files, digest


def make_proof(args, manifest, script, grants, container, initial, drained):
    tenant, operation = args.tenant, args.operation
    require(args.key.int, 'Prova için bağımsız yedek KeyId gerekli.')
    current = require_maintenance(container, tenant, operation, drained)
    wait_drained(container, tenant, current['db'])
    binding = load(operation, 'binding')
    if binding is None:
        binding = dict(backupId=uuid4().hex, tenant=str(tenant), operation=str(operation), keyId=str(args.key),
                       cluster=initial['cluster'], oid=initial['oid'], routing=current, source=manifest['source'],
                       targetCommit=manifest['targetCommit'], packageSha=manifest['packageSha'],
                       credentialSha=initial['credentialSha'])
        save(operation, 'binding', binding)
    require(binding['packageSha'] == manifest['packageSha'] and binding['routing'] == current
            and binding['keyId'] == str(args.key), 'Mevcut yedek bağı farklı.')
    previous = load(operation, 'proved')
    if previous is not None:
        read_proof(args, binding, previous)
        return previous
    archive = PRIVATE / 'packages' / f"{binding['backupId']}.frbk"
    key = PRIVATE / 'keys' / f'{args.key.hex}.key'
    if not archive.exists():
        backup_result = backup.source_backup(args, tenant, binding['backupId'], key, maintenance=binding,
                                            read_maintenance=lambda: require_maintenance(container, tenant, operation, drained))
    else:
        backup_result = {'result': 'reused-operation-backup'}
    restored, files, digest = read_proof(args, binding)
    source = restored['sources']['tenant']
    require(backup.fingerprint(container, 'tenant', current['db']) == source['proof'],
            'Yedek sonrası kaynak veri veya şema değişti.')
    central = manifest['format'] == 'mt12c-release-1'
    old_data = preserved_data(container, current['db'])

    def replay(isolated, database):
        started = time.monotonic()
        oid = identity(isolated, tenant, current, manifest['source'], historical=not central)['oid']
        apply_sql(isolated, tenant, database, current['provision'], oid, manifest['source'], manifest['target'],
                  script, grants, isolated=True)
        proof = target_proof(isolated, tenant, current, manifest, old_data)
        return {'proof': proof, 'seconds': round(time.monotonic() - started, 3)}

    report = backup.restore_bundle(tenant, restored, files, replay=replay)
    require(require_maintenance(container, tenant, operation, drained) == current
            and backup.fingerprint(container, 'tenant', current['db']) == source['proof'],
            'Prova sırasında kaynak veya routing değişti.')
    proof = dict(binding=binding, bindingSha=backup.sha(backup.packed(binding)), encryptedSha=digest, sourceProof=source['proof'],
                 business=old_data, target=report['databases']['tenant']['migration']['proof'],
                 backupResult=backup_result, restoreResult=report)
    save(operation, 'proved', proof)
    return proof


def apply(args, manifest, script, grants, container, initial, drained):
    tenant, operation = args.tenant, args.operation
    state = require_maintenance(container, tenant, operation, drained)
    proof = load(operation, 'proved')
    binding = load(operation, 'binding')
    require(proof and binding and binding['packageSha'] == manifest['packageSha'], 'Güncel izole prova gerekli.')
    read_proof(args, binding, proof)
    wait_drained(container, tenant, state['db'])
    history = sql(container, state['db'], HISTORY)
    intent = load(operation, 'apply')
    started = time.monotonic()
    sql_seconds = None
    if history == manifest['source']:
        require(identity(container, tenant, state, history, historical=manifest['format'] != 'mt12c-release-1')['oid'] == initial['oid']
                and backup.fingerprint(container, 'tenant', state['db']) == proof['sourceProof'],
                'Yedek sonrası kaynak veri veya şema değişti.')
        if intent is None:
            save(operation, 'apply', {'packageSha': manifest['packageSha'], 'encryptedSha': proof['encryptedSha']})
        ddl_started = time.monotonic()
        apply_sql(container, tenant, state['db'], state['provision'], initial['oid'], manifest['source'],
                  manifest['target'], script, grants, isolated=False)
        sql_seconds = round(time.monotonic() - ddl_started, 3)
    else:
        require(history == manifest['target'] and intent == {'packageSha': manifest['packageSha'],
                                                              'encryptedSha': proof['encryptedSha']},
                'Migration geçmişi bilinmiyor veya commit sonucu bu işleme ait değil.')
    verify_applied(container, args, manifest, state, initial, proof)
    result = load(operation, 'applied')
    if result is None:
        result = {'result': 'verified-applied', 'reconciled': history == manifest['target'],
                  'seconds': round(time.monotonic() - started, 3), 'sqlSeconds': sql_seconds}
        save(operation, 'applied', result)
    return result


def verify_applied(container, args, manifest, state, initial, proof):
    tenant = args.tenant
    require(identity(container, tenant, state, manifest['target'], historical=manifest['format'] != 'mt12c-release-1')['oid'] == initial['oid']
            and target_proof(container, tenant, state, manifest, proof['business']) == proof['target'],
            'Uygulanan şema, prova veya DB kimliğiyle uyuşmuyor.')


def finalize(args, manifest, container, initial, drained, state):
    tenant, operation = args.tenant, args.operation
    original_status = initial['original']['status']
    central = manifest['format'] == 'mt12c-release-1'
    completed = load(operation, 'finalized')
    if completed is not None:
        require(state['status'] == original_status and 'Finalized' in state['events'], 'Tamamlanan işlem kaydı değişmiş.')
        return completed
    proof = load(operation, 'proved')
    require(proof and load(operation, 'applied'), 'Doğrulanmış migration kaydı gerekli.')
    require(not central or state['status'] != 'Maintenance' or 'Finalized' not in state['events'],
            'Son HTTPS doğrulaması başarısız. Bakım korunuyor ve işlem inceleme gerektiriyor.')
    started = time.monotonic()
    if state['status'] == 'Maintenance':
        running_release(args.port, '/health/ready', revision=manifest['targetCommit'])
        verify_applied(container, args, manifest, state, initial, proof)
    base_state = drained['state']
    if state == base_state:
        transition(container, state, operation, 'Maintenance', manifest['targetLast'], 'SchemaVerified')
        state = control_state(container, tenant, operation)
    require(state['schema'] == manifest['targetLast'] and state['events'][:2] == ['Maintenance', 'SchemaVerified']
            and state['revision'] == base_state['revision'] + len(state['events']) - 1
            and all(state[key] == base_state[key] for key in ('id', 'slug', 'db', 'server', 'endpoint', 'secret', 'provision')),
            'Platform metadata doğrulanamadı.')
    credential, digest = credential_file(tenant, state['db'])
    require(digest == initial['credentialSha'], 'Runtime credential değişmiş.')
    if state['status'] == 'Maintenance':
        require(state['events'][-1] in ('SchemaVerified','HttpBlocked'), 'Bakım audit zinciri ayrışmış.')
        require(role_limit(container, tenant) == BLOCKED, 'Bakım runtime girişini kapatmamış.')
        transition(container, state, operation, original_status, manifest['targetLast'], 'Activated')
        state = control_state(container, tenant, operation)
    require(state['status'] == original_status and 'Activated' in state['events']
            and role_limit(container, tenant) == ADMITTED, 'Aktivasyon hedefi uyuşmuyor.')
    try:
        running_release(args.port, '/health/ready', revision=manifest['targetCommit'])
        backup.runtime_proof(container, tenant, state['db'], credential)
        if original_status == 'Active' and not central:
            running_release(args.port, f"/isletme/{state['slug']}/api/auth/csrf")
    except (RuntimeError, OSError, http.client.HTTPException):
        if central or 'Finalized' not in state['events']:
            transition(container, state, operation, 'Maintenance', manifest['targetLast'], 'HttpBlocked')
        raise
    if 'Finalized' not in state['events']:
        transition(container, state, operation, original_status, manifest['targetLast'], 'Finalized')
        state = control_state(container, tenant, operation)
    if central:
        try:
            # The production routing view requires the Finalized proof before admitting a request.
            routing_proof(container, state)
            if original_status == 'Active':
                running_release(args.port, f"/isletme/{state['slug']}/api/auth/csrf")
        except (RuntimeError, OSError, http.client.HTTPException):
            transition(container, state, operation, 'Maintenance', manifest['targetLast'], 'HttpBlocked')
            raise
    result = {'result': original_status.lower(), 'tenant': str(tenant), 'packageSha': manifest['packageSha'],
              'seconds': round(time.monotonic() - started, 3)}
    save(operation, 'finalized', result)
    return result


def execute(args, *, reviewed=None):
    tenant, operation = args.tenant, args.operation
    require(tenant.int and operation.int and len(set(args.sources)) == 3
            and all(re.fullmatch(r'[a-f0-9]{64}', item) for item in args.sources), 'Açık tenant ve MT hedefleri gerekli.')
    container = args.sources[0]
    backup.check_tools(container)
    backup.endpoint_address(container)
    cluster = backup.cluster_identity(container)
    manifest, script, grants = reviewed if reviewed is not None else migration_package()
    state = control_state(container, tenant, operation)
    initial = load(operation, 'intent')
    drained = load(operation, 'drained')
    if initial:
        require(initial['tenant'] == str(tenant) and initial['operation'] == str(operation)
                and initial['packageSha'] == manifest['packageSha'] and initial['cluster'] == cluster,
                'OperationId farklı tenant, PostgreSQL veya pakete ait.')
        if reviewed is not None:
            check_initial_version(args, initial['original'])
    if args.action in ('plan', 'status'):
        history = sql(container, state['db'], HISTORY)
        require(history in (manifest['source'], manifest['target']), 'DB geçmişi kaynak/hedef zinciriyle uyuşmuyor.')
        identity(container, tenant, state, history, historical=reviewed is None)
        if args.action == 'plan':
            require(history == manifest['source'] and state['schema'] == manifest['sourceLast']
                    and state['status'] in (('Active','Suspended') if reviewed is not None else ('Active',)),
                    'Plan için ileri geçişe hazır kaynak gerekli.')
            if reviewed is not None:
                check_initial_version(args, state)
                routing_proof(container, state)
            backup.runtime_proof(container, tenant, state['db'], credential_file(tenant, state['db'])[0])
        return {'result': args.action, 'manifest': manifest, 'state': state, 'runtimeLimit': role_limit(container, tenant),
                'history': history, 'proved': load(operation, 'proved') is not None,
                'applied': load(operation, 'applied'), 'finalized': load(operation, 'finalized')}
    if args.action == 'prepare' or args.action == 'resume' and not drained:
        if initial is None:
            require(args.action == 'prepare', 'Resume mevcut OperationId gerektirir.')
        return prepare(args, manifest, state, container, initial)
    require(initial and drained, 'Önce bu işlemle Prepare ve drain gerekli.')
    if args.action == 'prove' or args.action == 'resume' and not load(operation, 'proved'):
        return make_proof(args, manifest, script, grants, container, initial, drained)
    if args.action == 'apply' or args.action == 'resume' and not load(operation, 'applied'):
        return apply(args, manifest, script, grants, container, initial, drained)
    return finalize(args, manifest, container, initial, drained, state)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=('plan', 'prepare', 'prove', 'apply', 'resume', 'status', 'finalize'))
    for name in ('tenant', 'operation', 'key', 'pilot'):
        parser.add_argument(f'--{name}', type=UUID, required=True)
    parser.add_argument('--port', type=int, required=True)
    parser.add_argument('--sources', nargs=3, required=True)
    require(os.name == 'nt' and os.environ.get('FIRMA_MT08A_LOCAL') == '1', 'MT08B yerel PowerShell girişini gerektirir.')
    args = parser.parse_args()
    with management_lease():
        print(packed(execute(args)).decode())


if __name__ == '__main__':
    try:
        main()
    except RuntimeError as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, KeyError, zipfile.BadZipFile, http.client.HTTPException):
        sys.exit('MT08B dosya, bağlantı, paket veya katalog sözleşmesi doğrulanamadı.')
