"""MT07 provisioning lifecycle for the guarded STG01 Linux administration entry."""
import json
import os
import re
import secrets

import mt08a_backup as backup
from mt08a_backup import lit, require, sha
from staging_operations import APP_UID, SAFE_SLUG


CONTROL = 'firma_randevu_mt_platform'
RESERVED = set('admin api assets giris health isletme localhost operator panel randevu www favicon robots sitemap hatirlatma yonetim'.split())


def owned_private_directory(stage, path):
    if not path.exists():
        path.mkdir(mode=0o700)
        os.chown(path, APP_UID, APP_UID, follow_symlinks=False)
    stage.directory(path, APP_UID)


def pending_file(stage, path, raw):
    if not path.exists():
        backup.atomic(path, raw)
        os.chown(path, APP_UID, APP_UID, follow_symlinks=False)
    require(stage.read(path, 8192) == raw, 'Pending credential değişmiş.')
    # A crash before chown can leave a root-owned, unchanged intent. Repair only that verified file.
    if path.stat().st_uid == 0:
        os.chown(path, APP_UID, APP_UID, follow_symlinks=False)
    require(path.stat().st_uid == APP_UID, 'Pending credential runtime sahibi uyuşmuyor.')


def platform_state(container, tenant, operation):
    rows = backup.sql(container, CONTROL, f"""
SELECT json_build_object('id',i."Id",'slug',i."Code",'name',i."DisplayName",'status',i."Status",'db',i."DatabaseName",
 'revision',i."RoutingRevision",'version',i."Version",'schema',i."ObservedSchemaVersion",'server',i."ServerId",
 'reference',i."RuntimeSecretReference",'mode',i."RoutingMode",'events',ARRAY(
   SELECT a."Outcome" FROM control."OperationAuditLogs" a WHERE a."InstallationId"=i."Id"
    AND a."Operation"='MT07Provision' AND a."CorrelationId"='{operation}' ORDER BY a."OccurredAt",a."Id"))
FROM control."Installations" i WHERE i."Id"='{tenant}';
""")
    require(len(rows) <= 1, 'Staging tenant kaydı tekil olmalı.')
    return json.loads(rows[0]) if rows else None


def audit(operation, outcome, tenant, revision='NULL'):
    return f"""INSERT INTO control."OperationAuditLogs"
        ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId","ProofRevision")
        VALUES (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','{tenant}',
        'MT07Provision','{outcome}',clock_timestamp(),'{operation}',{revision});"""


def draft(container, args, db, reference):
    run = getattr(args, 'benchmark_run', None)
    registered = ''
    if run is not None:
        registered = f"""INSERT INTO control."OperationAuditLogs"
 ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId")
 VALUES (gen_random_uuid(),'00000000-0000-0000-0000-000000000000','{args.tenant}',
 'STG04Benchmark','Registered',clock_timestamp(),'{run}');"""
    backup.sql(container, CONTROL, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
DO $draft$ BEGIN
 IF NOT EXISTS (SELECT 1 FROM control."Servers" WHERE "Id"='{backup.SERVER}' AND "PostgresEndpointReference"='mt-local'
  AND "EnabledForProvisioning" AND "CoolifyServerUuid" IS NULL AND "ManagementReference" IS NULL)
 OR EXISTS (SELECT 1 FROM control."OperationAuditLogs" WHERE "Operation"='MT07Provision' AND "CorrelationId"='{args.operation}')
 THEN RAISE EXCEPTION 'Staging placement or operation mismatch'; END IF;
END $draft$;
INSERT INTO control."Installations" ("Id","Code","DisplayName","ServerId","Status","RoutingMode",
    "DatabaseName","RuntimeSecretReference","RoutingRevision","CreatedAt","UpdatedAt","Version")
VALUES ('{args.tenant}',{lit(args.slug)},{lit(args.name)},'{backup.SERVER}','Draft','CentralPath',
    '{db}','{reference}',0,now(),now(),gen_random_uuid());
{audit(args.operation, 'Draft', args.tenant)}
{registered}
COMMIT;
""", write=True)


def transition(container, args, source, target, outcome, schema=None):
    schema_value = 'NULL' if schema is None else lit(schema)
    revision = source['revision'] + 1
    backup.sql(container, CONTROL, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
DO $move$ BEGIN
 UPDATE control."Installations" SET "Status"='{target}',"Version"=gen_random_uuid(),"RoutingRevision"={revision},
   "ObservedSchemaVersion"={schema_value},"UpdatedAt"=now()
 WHERE "Id"='{args.tenant}' AND "Version"='{source['version']}' AND "Status"='{source['status']}'
  AND "RoutingRevision"={source['revision']};
 IF NOT FOUND THEN RAISE EXCEPTION 'Staging provisioning CAS failed'; END IF;
END $move$;
{audit(args.operation, outcome, args.tenant)}
COMMIT;
""", write=True)
    return platform_state(container, args.tenant, args.operation)


def database(container, args, spec, credential):
    db, owner, roles, marker, _, _ = spec
    runtime = credential['Role']
    migrator = next(name for name in roles if 'migrator' in name)
    password = credential['Password']
    marker_operation = f'app.mt07_operation_id={args.operation}'
    extra = [name for name in roles if name.startswith('mt09_finance_')]
    backup.sql(container, 'postgres', f"""
BEGIN;
SELECT pg_advisory_xact_lock(70407,2);
DO $roles$ BEGIN
 IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN ('{owner}','{migrator}','{runtime}')) THEN
   CREATE ROLE {owner} NOLOGIN NOINHERIT;
   CREATE ROLE {migrator} LOGIN NOINHERIT;
   CREATE ROLE {runtime} LOGIN NOINHERIT PASSWORD '{password}';
   GRANT {owner} TO {migrator} WITH INHERIT FALSE, SET TRUE;
 END IF;
 IF (SELECT count(*) FROM pg_roles WHERE rolname IN ('{owner}','{migrator}','{runtime}') AND rolcanlogin=(rolname<>'{owner}')
      AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit) AND rolconnlimit=-1)<>3
 OR (SELECT count(*) FROM pg_auth_members a JOIN pg_roles r ON r.oid=a.roleid OR r.oid=a.member
      WHERE r.rolname IN ('{owner}','{migrator}','{runtime}'))<>2
 OR NOT EXISTS (SELECT FROM pg_auth_members WHERE roleid='{owner}'::regrole AND member='{migrator}'::regrole
     AND grantor='postgres'::regrole AND NOT admin_option AND NOT inherit_option AND set_option)
 THEN RAISE EXCEPTION 'Staging tenant role reconciliation failed'; END IF;
END $roles$;
COMMIT;
SELECT NOT EXISTS (SELECT FROM pg_database WHERE datname='{db}') AS absent
\\gset
\\if :absent
CREATE DATABASE {db} OWNER {owner} TEMPLATE template0 ALLOW_CONNECTIONS false;
\\endif
BEGIN;
DO $db$ BEGIN
 IF NOT EXISTS (SELECT FROM pg_database d WHERE d.datname='{db}' AND pg_get_userbyid(d.datdba)='{owner}'
   AND ((NOT d.datallowconn AND NOT EXISTS (SELECT FROM pg_db_role_setting WHERE setdatabase=d.oid))
    OR (d.datallowconn AND EXISTS (SELECT FROM pg_db_role_setting s WHERE s.setdatabase=d.oid AND s.setrole=0
         AND s.setconfig @> ARRAY['{marker}','{marker_operation}'] AND cardinality(s.setconfig)=2)
     AND NOT EXISTS (SELECT FROM aclexplode(COALESCE(d.datacl,acldefault('d',d.datdba))) a
          WHERE a.grantee NOT IN (d.datdba,'{migrator}'::regrole,'{runtime}'::regrole)
             AND a.grantee::regrole::text <> ALL (ARRAY[{','.join(map(lit, extra))}]::text[])))))
 THEN RAISE EXCEPTION 'Staging DB identity mismatch'; END IF;
END $db$;
SELECT NOT datallowconn AS closed FROM pg_database WHERE datname='{db}'
\\gset
\\if :closed
REVOKE ALL ON DATABASE {db} FROM PUBLIC;
ALTER DATABASE {db} SET app.tenant_id='{args.tenant}';
ALTER DATABASE {db} SET app.mt07_operation_id='{args.operation}';
GRANT CONNECT ON DATABASE {db} TO {migrator},{runtime};
ALTER DATABASE {db} ALLOW_CONNECTIONS true;
\\endif
COMMIT;
""", write=True)
    return migrator


def provision(stage, args):
    import mt08b_migration as reviewed

    require(args.tenant.int and args.operation.int and 1 <= len(args.slug) <= 63 and
            re.fullmatch(SAFE_SLUG, args.slug) and args.slug not in RESERVED and
            (args.slug.startswith('stg04-') == (getattr(args, 'benchmark_run', None) is not None)) and
            args.name == args.name.strip() and 1 <= len(args.name) <= 160 and args.name.isprintable() and
            re.fullmatch(r'[A-Za-z0-9_.+\-]+@[A-Za-z0-9.\-]+\.test', args.email) and len(args.email) <= 254,
            'Açık staging tenant, slug, işletme adı ve .test Owner gerekli.')
    container = stage.containers['tenant']
    spec = backup.specs(args.tenant)
    backup.metadata(container, 'platform', spec['platform'], None, backup.migration_contract('platform'))
    pack = stage.package('stg01-package')
    history = backup.migration_contract('tenant', stage.revision)
    platform = backup.migration_contract('platform', stage.revision)
    sql_program = pack['Sql'].encode()
    require(len(history) == 44 and pack['Migrations'] == history and len(platform) == 4 and
            pack['PlatformMigrations'] + [pack['ProductPlatformMigration']] == platform and
            pack['Sha256'].lower() == sha(sql_program) and not re.search(rb'(?m)^\s*\\', sql_program),
            '44 migration paketi veya checksum uyuşmuyor.')
    grants = reviewed.reviewed_bytes('deploy/app-user-grants.sql')
    require(json.loads(reviewed.git('show', 'HEAD:deploy/release-migrations.json'))[history[-1]]['grants'] == sha(grants),
            'İncelenen runtime grants değişmiş.')
    stage.ready('/health/ready', revision=stage.revision)
    id_hex = args.tenant.hex
    db, owner, *_ = spec['tenant']
    reference = f'mt07-{id_hex}'
    intent_path = stage.root / 'operations' / f'{args.operation}.json'
    intent = dict(TenantId=str(args.tenant), OperationId=str(args.operation),
                  slug=args.slug, name=args.name, email=args.email, cluster=stage.clusters['tenant'],
                  revision=stage.revision, sql=sha(sql_program), grants=sha(grants))
    existing = platform_state(container, args.tenant, args.operation)
    if not intent_path.exists():
        require(existing is None, 'Yeni işlem mevcut tenant üzerinde başlatılamaz.')
        require(backup.one(container, 'postgres', f"""SELECT NOT EXISTS (SELECT FROM pg_database WHERE datname='{db}')
 AND NOT EXISTS (SELECT FROM pg_roles WHERE rolname IN ({','.join(map(lit, spec['tenant'][2]))}));""") == 't',
                'Yeni tenant DB veya rol adı kullanılıyor.')
        backup.atomic(intent_path, backup.packed({**intent, 'password': secrets.token_hex(32)}))
    saved = json.loads(stage.read(intent_path, 8192))
    credential = dict(TenantId=str(args.tenant), Database=db, Role=f'mt07_runtime_{id_hex}', EndpointReference='mt-local',
                      Password=saved.pop('password'))
    require(saved == intent, 'OperationId farklı tenant, cluster veya pakete ait.')
    raw = backup.packed(credential)
    backup.credential(raw, args.tenant, db)
    if existing is None:
        draft(container, args, db, reference)
        existing = platform_state(container, args.tenant, args.operation)
    require(existing['slug'] == args.slug and existing['name'] == args.name and existing['db'] == db and
            existing['server'] == backup.SERVER and existing['reference'] == reference and existing['mode'] == 'CentralPath' and
            existing['events'] in (['Draft'], ['Draft','Provisioning'], ['Draft','Provisioning','Activated'],
                                   ['Draft','Provisioning','Activated','Verified']), 'Staging platform işlem bağı uyuşmuyor.')
    live = backup.tenant_credential_path(args.tenant)
    pending = stage.app_config / 'pending' / live.name
    verified = existing['events'][-1] == 'Verified'
    if existing['status'] == 'Draft' and existing['events'] == ['Draft']:
        existing = transition(container, args, existing, 'Provisioning', 'Provisioning')
    if existing['status'] == 'Provisioning' and existing['events'] == ['Draft','Provisioning']:
        stage.ready(f'/{args.slug}/api/public-booking/catalog', status=404, booking=True)
        migrator = database(container, args, spec['tenant'], credential)
        runtime = credential['Role']
        installed = backup.sql(container, db, f"""
SET ROLE {owner};
SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL AS has_history
\\gset
\\if :has_history
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";
\\endif
""", role=migrator)
        require(installed == history[:len(installed)], 'Yarım kurulum migration zinciriyle uyuşmuyor.')
        scoped_grants = re.sub(r'\bapp_user\b', runtime, grants.decode())
        backup.sql(container, db, f"""
SET ROLE {owner};
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO {runtime};
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
{pack['Sql']}
BEGIN;
{scoped_grants}
UPDATE "BusinessProfiles" SET "Name"={lit(args.name)} WHERE "Id"=1 AND "Name"='';
COMMIT;
""", write=True, role=migrator)
        backup.metadata(container, 'tenant', spec['tenant'], str(args.operation), history)
        backup.access_rights(container, 'tenant', db, spec['tenant'][2])
        stage.runtime_proof(container, args.tenant, db, credential)
        owned_private_directory(stage, stage.app_keys / 'tenants' / id_hex)
        pending_file(stage, pending, raw)
        count = backup.one(container, db, 'SELECT count(*) FROM "AspNetUsers";')
        password = stage.read(stage.root / 'owner-passwords' / f'{args.operation}.txt', 1024).decode().rstrip('\r\n') if count == '0' else None
        stage.component('stg01-owner', backup.packed(dict(Id=str(args.tenant), OperationId=str(args.operation),
                        Slug=args.slug, Name=args.name, Email=args.email, Password=password)) + b'\n')
        if not live.exists():
            # Publish on the same mount while holding the host operation lease.
            os.rename(pending, live)
        require(stage.read(live, 8192) == raw, 'Yayımlanan runtime credential uyuşmuyor.')
        existing = transition(container, args, existing, 'Active', 'Activated', history[-1])
    require(existing['status'] == 'Active' and existing['schema'] == history[-1] and stage.read(live, 8192) == raw and
            existing['events'][-1] in ('Activated', 'Verified'), 'Staging aktivasyon zinciri uyuşmuyor.')
    if not verified:
        csrf = f'/isletme/{args.slug}/api/auth/csrf'
        catalog = f'/{args.slug}/api/public-booking/catalog'
        stage.ready(csrf)
        stage.ready(catalog, status=503, booking=True)
        backup.sql(container, CONTROL, f"""
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
DO $proof$ BEGIN
 IF NOT EXISTS (SELECT FROM control."Installations" WHERE "Id"='{args.tenant}' AND "Status"='Active'
     AND "Version"='{existing['version']}' AND "RoutingRevision"={existing['revision']})
 THEN RAISE EXCEPTION 'Staging verification CAS failed'; END IF;
END $proof$;
{audit(args.operation, 'Verified', args.tenant, existing['revision'])}
COMMIT;
""", write=True)
    stage.ready(f'/{args.slug}/api/public-booking/catalog', booking=True)
    return {'result': 'verified', 'tenant': str(args.tenant), 'operation': str(args.operation),
            'revision': stage.revision, 'migrations': len(history), 'sqlSha256': sha(sql_program)}
