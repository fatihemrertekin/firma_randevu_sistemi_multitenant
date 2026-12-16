"""Reviewed, forward-only MT release contracts for the production operations CLI."""
import json
import re
from types import SimpleNamespace
from uuid import UUID, uuid4

import mt08a_backup as backup
import mt08b_migration as migration
import production_provision as provision
from mt08a_backup import lit, packed, require, sha
from mt12_smtp_runtime import ARTIFACTS as SMTP_ARTIFACTS, proof as smtp_runtime_proof
from production_release import guard, transaction_sql


SUPPLEMENTAL = ('onboarding', 'lifecycle', 'owner-access', 'release-routing', 'owner-email-quota')
QUOTA_SQL = 'deploy/operator-control/owner-email-quota.sql'
QUOTA_ACL = """
EXISTS (
    SELECT FROM pg_class c, pg_proc p
    WHERE c.oid=to_regclass('control."OwnerSmtpDailyAttempts"') AND c.relkind='r'
      AND p.oid=to_regprocedure('control.reserve_owner_smtp_attempt()') AND p.prokind='f'
      AND c.relowner='operator_control_owner'::regrole AND p.proowner=c.relowner
      AND p.prosecdef AND p.prorettype='boolean'::regtype AND p.proconfig=ARRAY['search_path=pg_catalog']
      AND has_function_privilege('operator_control_router',p.oid,'EXECUTE')
      AND NOT EXISTS (SELECT FROM aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) a
          WHERE a.privilege_type='EXECUTE' AND (a.grantee NOT IN (p.proowner,'operator_control_router'::regrole)
            OR a.grantee='operator_control_router'::regrole AND a.is_grantable))
      AND NOT EXISTS (SELECT FROM aclexplode(COALESCE(c.relacl,acldefault('r',c.relowner))) a WHERE a.grantee<>c.relowner)
      AND NOT EXISTS (SELECT FROM pg_attribute WHERE attrelid=c.oid AND attnum>0 AND NOT attisdropped AND attacl IS NOT NULL)
      AND NOT EXISTS (SELECT FROM pg_roles r WHERE r.rolname IN ('operator_control_router','operator_control_user')
        AND (has_table_privilege(r.oid,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
          OR has_any_column_privilege(r.oid,c.oid,'SELECT,INSERT,UPDATE,REFERENCES')
          OR (r.rolname='operator_control_user' AND has_function_privilege(r.oid,p.oid,'EXECUTE'))))
)
""".strip()
SCHEMA_CHECK = 'deploy/release-schema-check.sql'
GRANTS = 'deploy/app-user-grants.sql'
REV = r'[a-f0-9]{40}'
DIGEST = r'sha256:[a-f0-9]{64}'


def revision_tree(revision):
    require(re.fullmatch(REV, revision), 'Tam Git commit kimliği gerekli.')
    return migration.git('rev-parse', f'{revision}^{{tree}}').decode().strip()


def image(stage, digest, revision):
    require(re.fullmatch(DIGEST, digest), 'Tam OCI imaj config digest gerekli.')
    actual = stage.engine('image', 'inspect', '--format',
                          '{{.Id}}|{{index .Config.Labels "org.opencontainers.image.revision"}}',
                          digest, stage='Release imaj kimliği').decode().strip()
    require(actual == f'{digest}|{revision}', 'İmaj digest veya revision uyuşmuyor.')
    return dict(revision=revision, digest=digest)


def package(stage, args):
    current = migration.git('rev-parse', 'HEAD').decode().strip()
    source, target = args.source, args.target
    source_tree, target_tree = revision_tree(source), revision_tree(target)
    require(target == current and re.fullmatch(REV, source_tree) and re.fullmatch(REV, target_tree),
            'Hedef incelenmiş checkout revision ile eşleşmeli.')
    require(migration.git('merge-base', source, target).decode().strip() == source and
            not migration.git('status', '--porcelain', '--', 'deploy', 'src'),
            'Temiz checkout ve doğrulanmış ileri Git zinciri gerekli.')
    previous = dict(zip(('app', 'operator'), (image(stage, item, source) for item in args.previous), strict=True))
    approved = dict(zip(('app', 'operator'), (image(stage, item, target) for item in args.images), strict=True))
    before = {kind: backup.migration_contract(kind, source) for kind in ('tenant', 'platform', 'operator')}
    after = {kind: backup.migration_contract(kind, target) for kind in before}
    require(all(after[kind][:len(chain)] == chain for kind, chain in before.items()),
            'Kaynak migration zinciri hedefin tam öneki olmalı.')
    identity_paths = ('src/Operator/OperatorIdentity.cs', 'src/Operator/OperatorSessions.cs',
                      'src/Operator/Identity/Migrations', 'src/Operator/IdentityMigrations')
    require(not migration.git('diff', '--name-only', source, target, '--', *identity_paths),
            'Operatör Identity değişikliği ayrı incelenmiş ve uygulanabilir şema sözleşmesi gerektirir.')
    grants = migration.reviewed_bytes(GRANTS)
    acl = migration.reviewed_bytes(SCHEMA_CHECK)
    output = stage.engine('run', '--rm', '-i', '--pull=never', '--network=none', '--read-only', '--cap-drop=ALL',
                           '--security-opt=no-new-privileges', '--tmpfs', '/tmp:rw,nosuid,nodev,size=32m',
                           '-e', 'FIRMA_STG01_OPERATIONS=1', '-e', 'DOTNET_ENVIRONMENT=Staging',
                           '-e', 'ASPNETCORE_ENVIRONMENT=Staging', '--entrypoint', 'dotnet', approved['app']['digest'],
                           'Server.dll', 'mt12c-package', data=(before['tenant'][-1]+'\n').encode(), stage='Çevrimdışı EF release paketi')
    compiled = json.loads(output)
    require(compiled['Revision'] == target and compiled['Migrations'] == after['tenant'] and
            compiled['PlatformMigrations'] == after['platform'] and re.fullmatch(r'10\.0\.\d+', compiled['Ef']),
            'Derlenmiş EF migration zinciri uyuşmuyor.')
    steps = compiled['Steps']
    require([step['Id'] for step in steps] == after['tenant'][len(before['tenant']):],
            'Derlenmiş SQL adımları eksik veya sırasız.')
    reviews = json.loads(migration.reviewed_bytes('deploy/release-migrations.json'))
    hashes = []
    for step in steps:
        name, script = step['Id'], step['Sql'].encode()
        sources = b''.join(migration.reviewed_bytes(f'src/Server/Infrastructure/Migrations/{name}{suffix}.cs')
                           for suffix in ('', '.Designer'))
        review = reviews.get(name, {})
        require(review.get('mode') in ('maintenance', 'expand') and review.get('source') == sha(sources) and
                review.get('sql') == sha(script) and review.get('grants') == sha(grants) and
                not re.search(rb'(?m)^\s*\\', script), 'İncelenmiş tenant SQL veya grant hash uyuşmuyor.')
        hashes.append(dict(id=name, source=sha(sources), sql=sha(script)))
    ddl = [dict(version=index, name=name, sha256=sha(migration.reviewed_bytes(f'deploy/operator-control/{name}.sql')))
           for index, name in enumerate(SUPPLEMENTAL, 1)]
    manifest = dict(format='mt12c-release-1', sourceCommit=source, sourceTree=source_tree,
                    targetCommit=target, targetTree=target_tree, images=approved, previousImages=previous,
                    source=before['tenant'], target=after['tenant'], sourceLast=before['tenant'][-1],
                    targetLast=after['tenant'][-1], platform=after['platform'], sourcePlatform=before['platform'],
                    operatorIdentity=dict(mode='ensure-created-baseline', source=before['operator'], target=after['operator'],
                                          model=sha(migration.reviewed_bytes('src/Operator/OperatorIdentity.cs'))),
                    postgres=backup.VERSION, ef=compiled['Ef'], migrations=hashes,
                    sql=sha('\n'.join(step['Sql'] for step in steps).encode()), grants=sha(grants), aclCheck=sha(acl),
                    platformEf=sha(migration.reviewed_bytes('deploy/operator-control/migrations.sql')),
                    platformDdl=ddl, ownerEmailQuotaChanged=bool(migration.git('diff', '--name-only', source, target, '--', QUOTA_SQL)),
                    ownerSmtpArtifacts={path: sha(migration.reviewed_bytes(path)) for path in SMTP_ARTIFACTS},
                    compatibility='exact-ordered-schema', rollback='image-only-if-compatible',
                    backup='encrypted-frbk01-and-isolated-restore')
    manifest['packageSha'] = sha(packed(manifest))
    return manifest, '\n'.join(step['Sql'] for step in steps), grants.decode()


def verify_images(stage, manifest, previous=False):
    expected = manifest['previousImages' if previous else 'images']
    for kind, approved in expected.items():
        actual = stage.engine('inspect', '--type', 'container', '--format', '{{.Image}}', stage.containers[kind],
                              stage='Çalışan release imajı').decode().strip()
        require(actual == approved['digest'] and stage.revision == approved['revision'], 'Çalışan imaj onaylı release ile uyuşmuyor.')


def assert_schema(stage, manifest, previous=False):
    container = stage.containers['tenant']
    spec = backup.specs(UUID(int=0))
    require(manifest['operatorIdentity']['source'] == manifest['operatorIdentity']['target'] == [],
            'Operatör Identity EF geçişi ayrı tanımlı bir şema sözleşmesi gerektirir.')
    for kind, target in (('platform', container), ('operator', stage.containers['identity'])):
        history = (manifest['sourcePlatform' if previous else 'platform'] if kind == 'platform' else [])
        backup.metadata(target, kind, spec[kind], None, history)
        backup.access_rights(target, kind, spec[kind][0], spec[kind][2])


def platform_history(history):
    items = ','.join(map(lit, history))
    return f"""ARRAY(SELECT "MigrationId" FROM control."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C")::text[]
    = ARRAY[{items}]::text[]"""


def verify_quota_acl(container):
    require(backup.one(container, migration.CONTROL, f'SELECT {QUOTA_ACL};') == 't',
            'Ortak Owner e-posta kotası sahiplik veya erişim sınırı uyuşmuyor.')


def platform_sql(manifest):
    ef = migration.reviewed_bytes('deploy/operator-control/migrations.sql').decode()
    require(sha(ef.encode()) == manifest['platformEf'] and not re.search(r'^\s*\\', ef, re.M),
            'Platform EF SQL checksum uyuşmuyor.')
    supplemental = []
    for step in manifest['platformDdl']:
        reviewed = migration.reviewed_bytes(f"deploy/operator-control/{step['name']}.sql")
        program = re.sub(r'\A(?:[ \t]*--[^\n]*\n)+', '', reviewed.decode()).strip()
        require(sha(reviewed) == step['sha256']
                and program.startswith('BEGIN;\n') and program.endswith('\nCOMMIT;')
                and not re.search(r'^\s*\\', program, re.M), 'Platform ek DDL checksum veya transaction sınırı uyuşmuyor.')
        supplemental.append(transaction_sql(program.removeprefix('BEGIN;\n').removesuffix('\nCOMMIT;')
                                            .replace('SET LOCAL ROLE operator_control_owner;\n', '', 1)))
    return f"""BEGIN;
SET LOCAL ROLE operator_control_owner;
SET LOCAL search_path=pg_catalog;
SELECT pg_advisory_xact_lock(70407,1);
{guard(platform_history(manifest['sourcePlatform']), 'Platform source history mismatch')}
{transaction_sql(ef)}
{''.join(supplemental)}
{guard(platform_history(manifest['platform']), 'Platform target history mismatch')}
{guard(QUOTA_ACL, 'Owner SMTP quota ACL mismatch')}
COMMIT;"""


def platform(stage, args, manifest):
    container = stage.containers['tenant']
    db = migration.CONTROL
    zero = UUID(int=0)
    spec = backup.specs(zero)
    history = manifest['sourcePlatform']
    program = platform_sql(manifest)
    current = backup.fingerprint(container, 'platform', db)
    if args.step == 'platform-plan':
        assert_schema(stage, manifest, previous=True)
        return {'result': 'platform-plan', 'packageSha': manifest['packageSha'], 'schemaSha': current['ddl']}
    require(args.operation and args.operation.int and args.key and args.key.int and
            manifest['operatorIdentity']['source'] == manifest['operatorIdentity']['target'] == [],
            'Platform işlemi ve şifreli yedek anahtarı gerekli.')
    operation = args.operation
    completed = migration.load(operation, 'platform-applied')
    if completed is not None:
        require(completed['packageSha'] == manifest['packageSha'] and completed['schemaSha'] == current['ddl'],
                'Platform tamamlanma kaydı veya şema değişti.')
        assert_schema(stage, manifest)
        verify_quota_acl(container)
        return completed
    if stage.revision == manifest['sourceCommit']:
        verify_images(stage, manifest, previous=True)
    else:
        verify_images(stage, manifest)
    sources = tuple(stage.containers[kind] for kind in ('tenant', 'identity', 'operator'))
    args.sources = sources
    binding = migration.load(operation, 'platform-backup')
    if binding is None:
        assert_schema(stage, manifest, previous=True)
        binding = dict(backupId=uuid4().hex, sourcePlatform=history, targetCommit=manifest['targetCommit'],
                       packageSha=manifest['packageSha'], keyId=str(args.key), clusters=stage.clusters, sourceProof=current)
        migration.save(operation, 'platform-backup', binding)
    require(binding['packageSha'] == manifest['packageSha'] and binding['keyId'] == str(args.key)
            and binding['clusters'] == stage.clusters, 'Platform yedek bağı uyuşmuyor.')
    key = stage.backup_root / 'keys' / f'{args.key.hex}.key'
    archive = stage.backup_root / 'packages' / f"{binding['backupId']}.frbk"
    if not archive.exists():
        require(current == binding['sourceProof'], 'Platform kaynak durumu yedekten önce değişti.')
        backup.source_backup(args, zero, binding['backupId'], key, maintenance=binding, read_maintenance=lambda: None)
    encrypted = backup.secret_bytes(archive, backup.LIMIT + 34)
    original, files = backup.read_bundle(zero, binding['backupId'], key, maintenance=binding, encrypted=encrypted)
    require(original['sources']['platform']['proof'] == binding['sourceProof'], 'Platform yedeği başlangıç kanıtıyla uyuşmuyor.')
    proof = migration.load(operation, 'platform-proved')
    if proof is None:
        require(current == binding['sourceProof'], 'Platform kaynak durumu provadan önce değişti.')

        def replay(isolated, database):
            backup.sql(isolated, database, program, write=True, role='operator_control_migrator')
            backup.metadata(isolated, 'platform', spec['platform'], None, manifest['platform'])
            verify_quota_acl(isolated)
            return backup.fingerprint(isolated, 'platform', database)

        report = backup.restore_bundle(zero, original, files, replay={'platform': replay})
        proof = dict(encryptedSha=sha(encrypted), target=report['databases']['platform']['migration'])
        migration.save(operation, 'platform-proved', proof)
    require(proof['encryptedSha'] == sha(encrypted), 'Platform yedek checksum değişmiş.')
    if current == binding['sourceProof']:
        backup.sql(container, db, program, write=True, role='operator_control_migrator')
    else:
        require(current == proof['target'], 'Platform yarıda kaldı veya değişti. Yeniden uygulama durduruldu.')
    assert_schema(stage, manifest)
    verify_quota_acl(container)
    actual = backup.fingerprint(container, 'platform', db)
    require(actual == proof['target'], 'Platform SQL sonucu izole provayla uyuşmuyor.')
    result = dict(result='platform-applied', packageSha=manifest['packageSha'], schemaSha=actual['ddl'],
                  encryptedSha=sha(encrypted), backupId=binding['backupId'], bindingSha=sha(packed(binding)))
    migration.save(operation, 'platform-applied', result)
    return result


def execute(stage, args, reviewed):
    manifest, script, grants = reviewed
    if args.step == 'package':
        return manifest
    require(args.approval == manifest['packageSha'], 'Açık incelenmiş release paket SHA-256 gerekli.')
    if args.step == 'prepare-server-id':
        verify_images(stage, manifest, previous=True)
        stage.prepare_server_id()
        return {'result': 'server-id-verified', 'packageSha': manifest['packageSha']}
    if args.step == 'rollback-check':
        return rollback_check(stage, args, manifest)
    if args.step in ('platform-plan', 'platform-apply'):
        return platform(stage, args, manifest)
    if args.step == 'cutover-check':
        return cutover_check(stage, args, manifest)
    require(args.tenant and args.tenant.int and args.operation and args.operation.int and args.key and args.key.int and
            args.version and args.version.int and args.routing_revision and args.routing_revision > 0,
            'Açık tenant, işlem, yedek anahtarı ve envanter sürümü gerekli.')
    require(manifest['source'] != manifest['target'], 'Bu release tenant EF değişikliği içermiyor.')
    assert_schema(stage, manifest)
    verify_images(stage, manifest, previous=stage.revision == manifest['sourceCommit'])
    if args.step in ('plan', 'prepare', 'prove', 'apply') and manifest['sourceCommit'] != manifest['targetCommit']:
        require(stage.revision == manifest['sourceCommit'], 'Tenant hazırlığı önceki imajlar çalışırken yapılmalı.')
    args.action, args.port = args.step, 443
    args.sources = tuple(stage.containers[kind] for kind in ('tenant', 'identity', 'operator'))
    return migration.execute(args, reviewed=reviewed)


def prepared_check(stage, tenant, state, manifest, revision):
    require(manifest['source'] == manifest['target'] and manifest['sourcePlatform'] == manifest['platform'],
            'Hazırlanmış tenant yalnız şema değişikliği olmayan release ile taşınabilir.')
    container = stage.containers['tenant']
    target = backup.route(container, tenant, backup.specs(tenant))
    require(target['operation'] == state['provision'] and target['revision'] == state['revision'],
            'Hazırlık ve yedek envanteri aynı provisioning işlemine bağlı olmalı.')
    operation = UUID(target['operation'])
    prepared = provision.load(stage, tenant, operation)
    require(prepared['status'] == 'Provisioning' and prepared['version'] == state['version'] and
            not prepared['enabled'] and not prepared['domain'] and not prepared['billing'],
            'Hazırlanmış tenant için provisioning ve genel erişim kapalı olmalı.')
    actor = provision.prepared_actor(prepared)
    require(backup.one(container, migration.CONTROL, f'''
SELECT NOT EXISTS (SELECT FROM control."OwnerAccessTargets" WHERE "TenantId"='{tenant}')
   AND NOT EXISTS (SELECT FROM control."ProductRoutingTargets" WHERE "TenantId"='{tenant}')
   AND NOT EXISTS (SELECT FROM control."OperationAuditLogs" WHERE "InstallationId"='{tenant}'
                   AND "Operation"='MT07Provision' AND "Outcome"='Verified');''') == 't',
            'Hazırlanmış tenant için aktivasyon kanıtı ve erişim rotaları bulunmamalı.')
    saved = provision.read_intent(stage, tenant, operation, prepared, actor, allow_forward=True)
    provision.verify_prepared_revision(prepared, actor, saved['revision'], revision)
    credential, _ = migration.credential_file(tenant, state['db'])
    require(credential == provision.runtime_credential(tenant, state['db'], saved),
            'Hazırlık ve canlı credential uyuşmuyor.')
    spec = backup.specs(tenant, finance=True)['tenant']
    backup.metadata(container, 'tenant', spec, state['provision'], manifest['target'])
    backup.access_rights(container, 'tenant', state['db'], spec[2])
    stage.runtime_proof(container, tenant, state['db'], credential)
    finance = stage.read(stage.root / 'operator-config' / f'finance-{tenant.hex}', 66).strip()
    stage.verify_tls_role('tenant', state['db'], backup.finance_role(tenant), finance)


def cutover_check(stage, args, manifest):
    assert_schema(stage, manifest)
    verify_images(stage, manifest, previous=True)
    verify_quota_acl(stage.containers['tenant'])
    if manifest['ownerEmailQuotaChanged']:
        require(args.operation and args.operation.int, 'Ortak e-posta kotası platform işlem kimliği gerekli.')
        applied = migration.load(args.operation, 'platform-applied')
        require(applied and applied['packageSha'] == manifest['packageSha'] and
                applied['schemaSha'] == backup.fingerprint(stage.containers['tenant'], 'platform', migration.CONTROL)['ddl'],
                'Bu release için FRBK01 prova ve platform uygulama kaydı eksik.')
    requested = args.targets or []
    require(1 <= len(requested) <= 3 and len(set(requested)) == len(requested) and all(item.int for item in requested),
            'Cutover için bir ila üç benzersiz tenant kimliği gerekli.')
    container = stage.containers['tenant']
    actual = backup.sql(container, migration.CONTROL, """
SELECT "Id" FROM control."Installations"
WHERE "Status" IN ('Active','Suspended','Maintenance','Provisioning','ReadyForActivation')
   OR ("Status"='Failed' AND "DatabaseName" IS NOT NULL)
ORDER BY "Id";""")
    require(set(actual) == set(map(str, requested)), 'Cutover seçimi mevcut hazırlanmış tenant kümesiyle eşleşmiyor.')
    operations = {}
    prepared = []
    for tenant in requested:
        candidates = backup.sql(container, migration.CONTROL, f"""
SELECT a."CorrelationId" FROM control."OperationAuditLogs" a
WHERE a."InstallationId"='{tenant}' AND a."Operation"='MT08BMigration' AND a."Outcome"='Maintenance'
AND NOT EXISTS (SELECT FROM control."OperationAuditLogs" z WHERE z."InstallationId"=a."InstallationId"
AND z."Operation"=a."Operation" AND z."CorrelationId"=a."CorrelationId" AND z."Outcome"='Finalized');""")
        if manifest['source'] == manifest['target']:
            state = migration.control_state(container, tenant, UUID(int=0), prepared=True)
            require(state['status'] in ('Active', 'Suspended', 'Provisioning') and state['schema'] == manifest['targetLast'],
                    'Tenant mevcut şema cutover koşulunu karşılamıyor.')
            if state['status'] == 'Provisioning':
                require(not candidates, 'Hazırlanmış tenant için bitmemiş migration işlemi var.')
                prepared_check(stage, tenant, state, manifest, manifest['targetCommit'])
                prepared.append(str(tenant))
            else:
                migration.identity(container, tenant, state, manifest['target'], historical=False)
                migration.routing_proof(container, state)
        else:
            require(len(candidates) == 1, 'Bir tenant için devam eden release işlemi bulunamadı.')
            operation = UUID(candidates[0])
            saved, proof, drained = (migration.load(operation, name) for name in ('intent', 'proved', 'drained'))
            require(saved and proof and drained and migration.load(operation, 'applied') and
                    saved['packageSha'] == manifest['packageSha'], 'Bir tenant henüz uygulanıp doğrulanmamış.')
            state = migration.require_maintenance(container, tenant, operation, drained)
            migration.verify_applied(container, SimpleNamespace(tenant=tenant), manifest, state, saved, proof)
            operations[str(tenant)] = str(operation)
    return {'result': 'cutover-ready', 'packageSha': manifest['packageSha'],
            'targets': [str(item) for item in requested], 'maintenanceOperations': operations,
            'preparedClosed': prepared, 'ownerSmtpRuntime': smtp_runtime_proof(stage, closed=True)}


def rollback_check(stage, args, manifest):
    smtp_runtime_proof(stage, closed=True)
    require(manifest['sourcePlatform'] == manifest['platform'] and manifest['operatorIdentity']['source'] == [] and
            manifest['source'] == manifest['target'], 'Önceki imaj hedef şemayla uyumsuz. Bakım korunmalı.')
    assert_schema(stage, manifest, previous=True)
    verify_quota_acl(stage.containers['tenant'])
    require(args.tenant and args.tenant.int, 'Rollback kanıtı için açık tenant gerekli.')
    container = stage.containers['tenant']
    state = migration.control_state(container, args.tenant, UUID(int=0), prepared=True)
    require(state['status'] in ('Active', 'Suspended', 'Provisioning') and state['schema'] == manifest['sourceLast'],
            'Önceki imajla tenant şeması uyuşmuyor.')
    if state['status'] == 'Provisioning':
        prepared_check(stage, args.tenant, state, manifest, manifest['sourceCommit'])
    else:
        migration.identity(container, args.tenant, state, manifest['source'], historical=False)
        migration.routing_proof(container, state)
    verify_images(stage, manifest, previous=True)
    stage.ready('/health/ready', revision=manifest['sourceCommit'])
    stage.ready('/health/ready', operator=True)
    if state['status'] == 'Active':
        stage.ready(f"/{state['slug']}/api/public-booking/catalog", booking=True)
    if state['status'] == 'Provisioning':
        stage.ready(f"/isletme/{state['slug']}/hesap-kurulumu", status=404)
        stage.ready(f"/{state['slug']}/api/public-booking/catalog", booking=True, status=404)
    return {'result': 'rollback-compatible', 'tenant': str(args.tenant), 'revision': stage.revision}
