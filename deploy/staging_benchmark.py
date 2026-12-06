"""Run-owned synthetic tenant lifecycle for the Linux staging operator."""
import json
import os
from pathlib import Path
import re
import secrets
import stat
from types import SimpleNamespace
from uuid import NAMESPACE_URL, UUID, uuid5

import mt08a_backup as backup
import mt08b_migration as migration
import staging_provision as provisioning
from mt08a_backup import id_sql, lit, one, packed, require, sha, sql
from staging_operations import APP_UID


AUDIT = 'STG04Benchmark'
CONTROL = provisioning.CONTROL
PROTECTED = {uuid5(NAMESPACE_URL, 'firma-randevu-stg03:' + name) for name in
             ('ahmet-kuafor-test', 'mehmet-berber-test', 'elit-guzellik-test')}


def record(stage, path, value=None):
    stage.directory(path.parent)
    if value is not None and not os.path.lexists(path):
        backup.atomic(path, packed(value))
    require(path.lstat().st_uid == 0, 'Benchmark belgesi root sahibi olmalı.')
    saved = json.loads(stage.read(path, 32768))
    require(value is None or saved == value, 'Benchmark belgesi mevcut işlemle uyuşmuyor.')
    return saved


def paths_for(stage, tenant, operation):
    credential = backup.tenant_credential_path(tenant, directory=stage.credentials)
    return dict(
        credential=credential,
        pending=stage.app_config / 'pending' / credential.name,
        ring=stage.app_keys / 'tenants' / tenant.hex,
        owner=stage.root / 'owner-passwords' / f'{operation}.txt',
        intent=stage.root / 'operations' / f'{operation}.json',
    )


def identity(stage, run, slot):
    tenant = uuid5(run, f'stg04-tenant-{slot}')
    operation = uuid5(run, f'stg04-provision-{slot}')
    require(tenant not in PROTECTED, 'Korunan STG03 tenant işlemi reddedildi.')
    return dict(run=str(run), slot=slot, tenant=str(tenant), operation=str(operation),
                cleanup=str(uuid5(run, f'stg04-cleanup-{slot}')),
                slug=f'stg04-{run.hex}-{slot}', cluster=stage.clusters['tenant'],
                revision=stage.revision, platform=str(tenant),
                database=backup.specs(tenant)['tenant'][0],
                paths={key: str(path) for key, path in paths_for(stage, tenant, operation).items()})


def state_for(container, manifest):
    tenant, run = UUID(manifest['tenant']), UUID(manifest['run'])
    state = migration.control_state(container, tenant, UUID(manifest['cleanup']), audit=AUDIT)
    registered = one(container, CONTROL, f"""
SELECT count(*)=1 AND bool_and("CorrelationId"='{run}')
FROM control."OperationAuditLogs" WHERE "InstallationId"='{tenant}'
 AND "Operation"='{AUDIT}' AND "Outcome"='Registered';
""")
    require(registered == 't' and state['provision'] == manifest['operation'] and
            state['slug'] == manifest['slug'] and state['db'] == manifest['database'] and
            state['productProof'], 'Benchmark platform sahipliği doğrulanamadı.')
    return state


def owns_backup_target(stage, tenant, slug, proofs, runs):
    match = re.fullmatch(r'stg04-([a-f0-9]{32})-([1-9][0-9]?)', slug)
    if not match:
        return False
    run, slot = UUID(hex=match[1]), int(match[2])
    if run.version != 4 or slot > 97 or runs != [str(run)]:
        return False
    target = identity(stage, run, slot)
    if target['tenant'] != tenant or proofs != [target['operation']]:
        return False
    directory = stage.root / 'benchmarks' / run.hex
    intent = directory / UUID(tenant).hex / 'intent.json'
    if not os.path.lexists(intent):
        return False
    binding = record(stage, directory / 'run.json')
    require(binding['run'] == str(run) and binding['cluster'] == stage.clusters['tenant'] and
            binding['project'] == stage.project and re.fullmatch(r'[a-f0-9]{40}', binding['revision']),
            'Yedek benchmark çalışma kaydı uyuşmuyor.')
    record(stage, intent, {**target, 'revision': binding['revision']})
    return True


def attest(container, manifest, kind, content, *, create=False):
    tenant = UUID(manifest['tenant'])
    proof_id = UUID(hex=sha(packed(content))[:32])
    selector = f""""InstallationId"='{tenant}' AND "Operation"='{AUDIT}'
 AND "Outcome"={lit(kind)}"""
    if create:
        sql(container, CONTROL, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
INSERT INTO control."OperationAuditLogs"
 ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId")
SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000','{tenant}',
 '{AUDIT}',{lit(kind)},now(),'{proof_id}'
WHERE NOT EXISTS(SELECT FROM control."OperationAuditLogs" WHERE {selector});
COMMIT;
""", write=True)
    require(one(container, CONTROL, f"""
SELECT count(*)=1 AND bool_and("CorrelationId"='{proof_id}')
FROM control."OperationAuditLogs" WHERE {selector};
""") == 't', 'Benchmark manifesti platform parmak iziyle uyuşmuyor.')


def catalog(container, manifest):
    tenant = UUID(manifest['tenant'])
    db, owner, roles, marker, _, _ = backup.specs(tenant)['tenant']
    role_names = ','.join(map(lit, roles))
    raw = json.loads(one(container, 'postgres', f"""
WITH d AS (SELECT oid,datdba,datallowconn,datacl FROM pg_database WHERE datname={lit(db)}),
r AS (SELECT oid,rolname,rolcanlogin,rolconnlimit,rolinherit,rolsuper,rolcreatedb,
             rolcreaterole,rolreplication,rolbypassrls FROM pg_roles WHERE rolname IN ({role_names}))
SELECT json_build_object(
 'db',(SELECT json_build_object('oid',oid::bigint,'owner',datdba::bigint,'open',datallowconn,
  'marker',(SELECT setconfig FROM pg_db_role_setting WHERE setdatabase=d.oid AND setrole=0),
  'acl',NOT EXISTS(SELECT FROM aclexplode(coalesce(datacl,acldefault('d',datdba))) a
                   WHERE a.grantee NOT IN (SELECT oid FROM r))) FROM d),
 'roles',coalesce((SELECT json_object_agg(rolname,json_build_object('oid',oid::bigint,'login',rolcanlogin,
                  'limit',rolconnlimit,'restricted',NOT (rolinherit OR rolsuper OR rolcreatedb OR rolcreaterole
                     OR rolreplication OR rolbypassrls))) FROM r),'{{}}'::json),
 'membership', NOT EXISTS(SELECT FROM pg_auth_members m
                   WHERE (m.roleid IN (SELECT oid FROM r) OR m.member IN (SELECT oid FROM r)
                          OR m.grantor IN (SELECT oid FROM r))
                   AND NOT (m.roleid=(SELECT oid FROM r WHERE rolname={lit(owner)})
                        AND m.member=(SELECT oid FROM r WHERE rolname={lit(f'mt07_migrator_{tenant.hex}')})
                        AND m.grantor='postgres'::regrole AND NOT m.admin_option AND NOT m.inherit_option AND m.set_option)),
 'outside', EXISTS(SELECT FROM pg_shdepend s WHERE s.refclassid='pg_authid'::regclass
                   AND s.refobjid IN (SELECT oid FROM r)
                   AND NOT (coalesce(s.dbid=(SELECT oid FROM d),false)
                         OR (s.dbid=0 AND s.classid='pg_database'::regclass
                             AND coalesce(s.objid=(SELECT oid FROM d),false))
                         OR (s.dbid=0 AND s.classid='pg_auth_members'::regclass)))
            OR EXISTS(SELECT FROM pg_db_role_setting s WHERE s.setrole IN (SELECT oid FROM r))
            OR EXISTS(SELECT FROM pg_database other CROSS JOIN r
                      WHERE other.datname<>{lit(db)} AND (other.datdba=r.oid
                         OR has_database_privilege(r.oid,other.oid,'CONNECT,CREATE,TEMP'))));
"""))
    require(not raw['outside'] and raw['membership'] and
            all(role['restricted'] for role in raw['roles'].values()), 'Benchmark rolünün kapsam dışı bağımlılığı var.')
    if raw['db']:
        require(set(raw['roles']) == roles.keys() and raw['db']['acl'] and
                raw['db']['owner'] == raw['roles'][owner]['oid'] and
                isinstance(raw['db']['marker'], list) and
                sorted(raw['db']['marker']) == sorted([marker, 'app.mt07_operation_id=' + manifest['operation']]),
                'Benchmark DB marker, sahip veya rol kimliği uyuşmuyor.')
        require(one(container, 'postgres', f"""
SELECT EXISTS(SELECT FROM pg_auth_members WHERE roleid={lit(owner)}::regrole
 AND member={lit(f'mt07_migrator_{tenant.hex}')}::regrole);
""") == 't', 'Benchmark migrator üyeliği uyuşmuyor.')
    return raw


def object_ids(objects):
    return dict(oid=objects['db']['oid'] if objects['db'] else None,
                roles={name: row['oid'] for name, row in objects['roles'].items()})


def file_mark(stage, path):
    data = stage.read(path, 65536)
    st = path.lstat()
    return [st.st_dev, st.st_ino, st.st_uid, sha(data)]


def key_files(stage, ring):
    stage.directory(ring, APP_UID)
    keys = {}
    paths = sorted(ring.iterdir())
    require(len(paths) <= 64, 'Benchmark key ring boyutu uyuşmuyor.')
    for path in paths:
        require(backup.KEY_FILE.fullmatch(path.name),
                'Benchmark key ring içinde beklenmeyen dosya var.')
        mark = file_mark(stage, path)
        require(mark[2] == APP_UID and
                (not path.name.startswith('key-') or b'<encryptedSecret' in stage.read(path, 65536)),
                'Benchmark key ring sahibi veya şifreleme sözleşmesi uyuşmuyor.')
        keys[path.name] = mark
    return keys


def seal(stage, manifest, *, armed=False, missing=False):
    paths = {key: Path(value) for key, value in manifest['paths'].items()}
    require(not os.path.lexists(paths.pop('pending')), 'Bekleyen benchmark credential bulundu.')
    ring = paths.pop('ring')
    files = {}
    for key, path in paths.items():
        if missing and not os.path.lexists(path):
            continue
        files[key] = file_mark(stage, path)
        require(files[key][2] == (APP_UID if key == 'credential' else 0), 'Benchmark dosya sahibi uyuşmuyor.')
    if 'credential' in files:
        backup.credential(stage.read(paths['credential'], 8192), UUID(manifest['tenant']), manifest['database'])
    directory, keys = None, {}
    if not missing or os.path.lexists(ring):
        keys = key_files(stage, ring)
        st = ring.lstat()
        directory = [st.st_dev, st.st_ino]
    result = dict(files=files, ring=directory)
    if armed:
        result['keys'] = keys
    return result


def check_seal(current, expected, *, partial=False):
    require((current['ring'] is None and partial or current['ring'] == expected['ring']) and
            all(expected['files'].get(k) == v for k, v in current['files'].items()) and
            all(expected.get('keys', {}).get(k) == v for k, v in current.get('keys', {}).items()) and
            (partial or current == expected), 'Benchmark credential veya key ring kimliği uyuşmuyor.')


def ensure_idle(container, manifest, oid):
    require(one(container, 'postgres', f"""
SELECT NOT EXISTS(SELECT FROM pg_stat_activity WHERE datid={oid}) AND
 NOT EXISTS(SELECT FROM pg_prepared_xacts WHERE database={lit(manifest['database'])}) AND
 NOT EXISTS(SELECT FROM pg_locks WHERE database={oid} AND locktype='advisory');
""") == 't', 'Benchmark DB bağlantısı veya işlem kilidi halen açık.')


def close_database(container, manifest, oid):
    db = id_sql(manifest['database'])
    tenant = UUID(manifest['tenant'])
    runtime, migrator = (id_sql(f'mt07_{role}_{tenant.hex}') for role in ('runtime','migrator'))
    sql(container, 'postgres', rf"""
BEGIN;
SELECT pg_advisory_xact_lock(70407,2);
SELECT EXISTS(SELECT FROM pg_database WHERE oid={oid} AND datname={lit(manifest['database'])})
 AND NOT EXISTS(SELECT FROM pg_stat_activity WHERE datid={oid}) AS close_ok \gset
\if :close_ok
ALTER ROLE {runtime} NOLOGIN;
ALTER ROLE {migrator} NOLOGIN;
ALTER DATABASE {db} ALLOW_CONNECTIONS false;
\else
ROLLBACK;
\quit 3
\endif
COMMIT;
""", write=True)


def remove_files(stage, manifest, authorized):
    current = seal(stage, manifest, armed=True, missing=True)
    check_seal(current, authorized, partial=True)
    paths = {key: Path(value) for key, value in manifest['paths'].items()}
    ring = paths['ring']
    if current['ring']:
        # The fd pins the directory while checking and unlinking its specific files.
        fd = os.open(ring, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            st = os.fstat(fd)
            require([st.st_dev, st.st_ino] == authorized['ring'], 'Benchmark key ring değişti.')
            for name, expected in current['keys'].items():
                entry = os.stat(name, dir_fd=fd, follow_symlinks=False)
                require([entry.st_dev, entry.st_ino] == expected[:2] and entry.st_nlink == 1 and
                        stat.S_ISREG(entry.st_mode), 'Benchmark key dosyası değişti.')
                os.unlink(name, dir_fd=fd)
        finally:
            os.close(fd)
        ring.rmdir()
    for key in current['files']:
        require(file_mark(stage, paths[key]) == authorized['files'][key], 'Benchmark dosyası değişti.')
        paths[key].unlink()


def provision(stage, container, folder, manifest):
    start = folder / 'intent.json'
    tenant, operation, slug = UUID(manifest['tenant']), UUID(manifest['operation']), manifest['slug']
    owner = Path(manifest['paths']['owner'])
    if not os.path.lexists(start):
        objects = catalog(container, manifest)
        require(objects['db'] is None and not objects['roles'] and
                not any(os.path.lexists(path) for path in manifest['paths'].values()) and
                one(container, CONTROL, f"""
SELECT NOT EXISTS(SELECT FROM control."Installations" WHERE "Id"='{tenant}' OR "Code"={lit(slug)}
 OR "DatabaseName"={lit(manifest['database'])})
 AND NOT EXISTS(SELECT FROM control."OperationAuditLogs" WHERE "CorrelationId"='{operation}');
""") == 't', 'Benchmark manifesti mevcut bir kaynağa bağlanamaz.')
    record(stage, start, manifest)
    prior = provisioning.platform_state(container, tenant, operation)
    if prior is not None:
        require(one(container, CONTROL, f"""
SELECT EXISTS(SELECT FROM control."OperationAuditLogs" WHERE "InstallationId"='{tenant}'
  AND "Operation"='{AUDIT}' AND "Outcome"='Registered' AND "CorrelationId"='{manifest['run']}');
""") == 't', 'Benchmark kayıt audit bağı bulunamadı.')
        require(prior['status'] in ('Draft', 'Provisioning', 'Active'), 'Benchmark kurulum durumu kapalı.')
    owned = folder / 'owned.json'
    if not os.path.lexists(owned):
        if not os.path.lexists(owner):
            require(prior is None, 'Başlamış benchmark Owner dosyası eksik.')
            backup.atomic(owner, ('Aa!9' + secrets.token_hex(22)).encode())
        args = SimpleNamespace(tenant=tenant, operation=operation, slug=slug, name=slug,
                               email=f'owner@{slug}.test', benchmark_run=UUID(manifest['run']))
        provisioning.provision(stage, args)
        state = state_for(container, manifest)
        object_proof = object_ids(catalog(container, manifest))
        require(object_proof['oid'] and state['status']=='Active', 'Benchmark kurulumu doğrulanamadı.')
        record(stage, owned, dict(target=manifest, objects=object_proof,
                                  startRevision=state['revision'], files=seal(stage, manifest)))
    info = record(stage, owned)
    require(info['target'] == manifest, 'Benchmark tamamlanan kurulum kaydı uyuşmuyor.')
    require(object_ids(catalog(container, manifest)) == info['objects'],
            'Benchmark kurulum DB veya rol kimliği değişti.')
    check_seal(seal(stage, manifest), info['files'])
    attest(container, manifest, 'Owned', info, create=True)
    return dict(result='verified', tenant=str(tenant), slug=slug, operation=str(operation), run=manifest['run'])


def cleanup(stage, container, folder, manifest, action):
    owned = record(stage, folder / 'owned.json')
    require(owned['target'] == manifest, 'Benchmark sahiplik belgesi farklı hedefte.')
    state = state_for(container, manifest)
    attest(container, manifest, 'Owned', owned)
    operation = UUID(manifest['cleanup'])
    target_revision = owned['startRevision']
    events = state['events']
    state_map = {(): ('Active',0), ('Maintenance',): ('Maintenance',1),
                 ('Maintenance','Archived'): ('Archived',2),
                 ('Maintenance','Archived','Completed'): ('Archived',2)}
    require(tuple(events) in state_map and (state['status'],state['revision']-target_revision)==state_map[tuple(events)],
            'Benchmark yaşam döngüsü beklenen revision ve audit zincirinde değil.')
    objects = catalog(container, manifest)
    ids = object_ids(objects)
    initial = owned['objects']
    allow_missing = state['status'] == 'Archived'
    require(ids['oid'] == initial['oid'] or allow_missing and ids['oid'] is None, 'Benchmark DB OID uyuşmuyor.')
    require(ids['roles'] == initial['roles'] or allow_missing and ids['oid'] is None and not ids['roles'],
            'Benchmark rol OID uyuşmuyor.')
    require(not events or not objects['roles'] or objects['roles'][migration.runtime_role(UUID(manifest['tenant']))]['limit']==0,
            'Benchmark runtime bağlantı kapısı uyuşmuyor.')
    armed = folder / 'drained.json'
    if os.path.lexists(armed):
        proof = record(stage, armed)
        require(proof['target'] == manifest and proof['objects']==initial and proof['revision']==target_revision+1,
                'Benchmark drain belgesi uyuşmuyor.')
        check_seal(seal(stage, manifest, armed=True, missing=allow_missing and not ids['roles']),
                   proof['files'], partial=allow_missing and not ids['roles'])
        if allow_missing:
            attest(container, manifest, 'Drained', proof)
    else:
        require(not allow_missing, 'Benchmark drain kanıtı eksik.')
        check_seal(seal(stage, manifest), owned['files'])
    if events and events[-1]=='Completed':
        paths = manifest['paths']
        require(not ids['oid'] and not ids['roles'] and not any(os.path.lexists(path) for path in paths.values()),
                'Bitmiş benchmark hedefi yeniden ortaya çıktı.')
        return dict(result='completed', tenant=manifest['tenant'], events=events)
    if action != 'apply':
        return dict(result='planned' if action=='plan' else 'pending', tenant=manifest['tenant'],
                    state=state['status'], events=events, objects=ids)
    if state['status']=='Active':
        migration.no_other_operation(container, operation, UUID(int=0), UUID(manifest['tenant']))
        migration.transition(container, state, operation, 'Maintenance', state['schema'], 'Maintenance', audit=AUDIT)
        state = state_for(container, manifest)
    db = manifest['database']
    if state['status']=='Maintenance':
        stage.ready(f'/{manifest["slug"]}/api/public-booking/catalog', status=404, booking=True)
        if objects['db']['open']:
            migration.wait_drained(container, UUID(manifest['tenant']), db)
        ensure_idle(container, manifest, initial['oid'])
        proof = record(stage, armed, dict(target=manifest, objects=initial, revision=state['revision'],
                                          files=seal(stage, manifest, armed=True)))
        if objects['db']['open']:
            close_database(container, manifest, initial['oid'])
        ensure_idle(container, manifest, initial['oid'])
        attest(container, manifest, 'Drained', proof, create=True)
        migration.transition(container, state, operation, 'Archived', state['schema'], 'Archived', audit=AUDIT)
    require(isinstance(proof,dict), 'Benchmark drain kanıtı eksik.')
    current = catalog(container, manifest)
    remaining = object_ids(current)
    require(remaining['roles'] == initial['roles'] or not remaining['roles'] and remaining['oid'] is None,
            'Benchmark rol OID uyuşmuyor.')
    if remaining['oid'] is not None:
        require(remaining['oid']==initial['oid'] and not current['db']['open'] and
                not any(role['login'] for role in current['roles'].values()), 'Benchmark DB silme kapısı kapalı.')
        ensure_idle(container, manifest, initial['oid'])
        sql(container, 'postgres', f'DROP DATABASE {id_sql(db)};', write=True)
    if remaining['roles']:
        require(object_ids(catalog(container,manifest)) == dict(oid=None,roles=initial['roles']),
                'Benchmark rolleri izolasyona alınamadı.')
        names = ', '.join(map(id_sql, remaining['roles']))
        sql(container, 'postgres', f'BEGIN; DROP ROLE {names}; COMMIT;', write=True)
    require(object_ids(catalog(container,manifest))==dict(oid=None,roles={}), 'Benchmark DB veya roller halen var.')
    remove_files(stage, manifest, proof['files'])
    finish(container, manifest, operation)
    stage.ready(f'/{manifest["slug"]}/api/public-booking/catalog', status=404, booking=True)
    return dict(result='completed', tenant=manifest['tenant'], events=state_for(container,manifest)['events'])


def finish(container, manifest, operation):
    tenant = UUID(manifest['tenant'])
    sql(container, CONTROL, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
INSERT INTO control."OperationAuditLogs"
 ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId","ProofRevision")
SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000000',"Id",'{AUDIT}','Completed',now(),
 '{operation}',"RoutingRevision" FROM control."Installations"
WHERE "Id"='{tenant}' AND "Status"='Archived' AND NOT EXISTS(SELECT FROM control."OperationAuditLogs"
 WHERE "InstallationId"='{tenant}' AND "Operation"='{AUDIT}' AND "Outcome"='Completed' AND "CorrelationId"='{operation}');
COMMIT;
""", write=True)
    require(state_for(container,manifest)['events']==['Maintenance','Archived','Completed'],
            'Benchmark kapanış auditi uyuşmuyor.')


def execute(stage, args):
    require(args.run.version==4, 'Benzersiz benchmark UUIDv4 RunId gerekli.')
    base = stage.root / 'benchmarks'
    run = base / args.run.hex
    cluster = stage.containers['tenant']
    require(backup.cluster_identity(cluster)==stage.clusters['tenant'], 'Benchmark cluster kimliği uyuşmuyor.')
    binding = dict(run=str(args.run), cluster=stage.clusters['tenant'], project=stage.project, revision=stage.revision)
    if args.action=='init':
        require(args.tenant is None and args.slot is None, 'Run başlangıcı hedef tenant kabul etmez.')
        for folder in (base, run):
            folder.mkdir(mode=0o700,exist_ok=True)
            stage.directory(folder)
        record(stage, run/'run.json', binding)
        return dict(result='initialized', **binding)
    stage.directory(run)
    record(stage, run/'run.json', binding)
    if args.action=='provision':
        require(args.tenant is None and args.slot is not None and 1 <= args.slot <= 97,
                'Kurulum için 1-97 arasında açık benchmark slotu gerekli.')
        manifest = identity(stage, args.run, args.slot)
        folder = run / UUID(manifest['tenant']).hex
        folder.mkdir(mode=0o700,exist_ok=True)
        stage.directory(folder)
        return provision(stage, cluster, folder, manifest)
    require(args.slot is None and args.tenant and args.tenant.int and args.tenant not in PROTECTED,
            'Açık benchmark TenantId gerekli. Korunan STG03 tenant işlemi reddedildi.')
    folder = run / args.tenant.hex
    manifest = record(stage, folder/'intent.json')
    require(type(manifest['slot']) is int and 1 <= manifest['slot'] <= 97 and
            manifest == identity(stage, args.run, manifest['slot']) and manifest['tenant']==str(args.tenant),
            'RunId veya TenantId benchmark bağlamıyla uyuşmuyor.')
    return cleanup(stage, cluster, folder, manifest, args.action)
