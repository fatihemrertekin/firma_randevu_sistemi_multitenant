"""Local MT08A only. Invoke through Invoke-Mt08aBackup.ps1."""
import argparse
import base64
from contextlib import contextmanager, ExitStack
from datetime import datetime, timezone
import hashlib
import hmac
import io
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tarfile
import time
from uuid import UUID, uuid4
import zipfile

from initialize_synthetic import no_links, require
from synthetic_recovery import crypt, LIMIT


ROOT = Path(__file__).resolve().parent.parent
PRIVATE = ROOT / '.local/mt/mt08a'
STAGING = None
IMAGE = 'firma-randevu-mt-postgres:18.6-trixie'
VERSION = '180006'
PRODUCT_PLATFORM_MIGRATION = '20261129204000_TenantProductReadiness'
TENANT_SESSION_MIGRATION = '20261201203123_TenantServerSessions'
SERVER = '3d010824-71b6-4d35-9258-eb166eca4e2a'
ZERO = UUID(int=0).hex
LABEL = 'tr.firmarandevu.mt08a-run'
KEY_FILE = re.compile(r'(?:key|revocation)-[0-9a-f-]{36}\.xml', re.ASCII)
MEMBERS = ('tenant.dump', 'platform.dump', 'operator.dump', 'tenant-credential.json',
           'tenant-keys.json', 'panel-keys.json', 'operator-keys.json')
DB_SQL = """
SELECT json_build_object(
 'oid', d.oid, 'owner', pg_get_userbyid(d.datdba), 'locale', d.datlocprovider::text,
 'collate', d.datcollate, 'ctype', d.datctype, 'encoding', pg_encoding_to_char(d.encoding),
 'settings', ARRAY(SELECT config FROM pg_db_role_setting s
     CROSS JOIN LATERAL unnest(s.setconfig) config
     WHERE s.setdatabase=d.oid AND s.setrole=0 ORDER BY config),
 'role_settings', (SELECT count(*) FROM pg_db_role_setting WHERE setdatabase=d.oid AND setrole<>0),
 'acl', (SELECT json_agg(json_build_array(
       CASE WHEN a.grantee=0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END,
       pg_get_userbyid(a.grantor), a.privilege_type, a.is_grantable)
       ORDER BY a.grantee=0 DESC, pg_get_userbyid(a.grantee), pg_get_userbyid(a.grantor), a.privilege_type)
       FROM aclexplode(COALESCE(d.datacl, acldefault('d',d.datdba))) a),
 'size', pg_database_size(d.oid), 'allow', d.datallowconn)
FROM pg_database d WHERE d.datname=current_database();
"""
ROWS_SQL = r"""
SELECT format($q$SELECT json_build_array(%L,count(*),
  encode(sha256(convert_to(coalesce(string_agg(
    encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex'),''
    ORDER BY encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex') COLLATE "C"),''),'UTF8')),'hex'))
  FROM %I.%I t;$q$,schemaname||'.'||tablename,schemaname,tablename)
FROM pg_tables WHERE schemaname IN ('public','control') ORDER BY schemaname,tablename
\gexec
"""
SEQUENCES_SQL = r"""
SELECT format('SELECT json_build_array(%L,last_value,is_called) FROM %I.%I;',
              schemaname||'.'||sequencename,schemaname,sequencename)
FROM pg_sequences WHERE schemaname IN ('public','control') ORDER BY schemaname,sequencename
\gexec
"""
SCHEMA_SQL = """
WITH ns AS (SELECT * FROM pg_namespace WHERE nspname IN ('public','control')),
rels AS (
 SELECT c.*, n.nspname,
   COALESCE(c.relacl, CASE WHEN c.relkind='S' THEN acldefault('s', c.relowner)
      WHEN c.relkind IN ('r','p','v','m','f') THEN acldefault('r', c.relowner) END) AS effectiveacl
 FROM pg_class c JOIN ns n ON n.oid=c.relnamespace
),
objects AS (
 SELECT jsonb_build_array('schema',nspname,pg_get_userbyid(nspowner),acl(nspacl)) AS entry FROM ns
 UNION ALL SELECT jsonb_build_array('relation',nspname,relname,relkind,pg_get_userbyid(relowner),
   relpersistence,relrowsecurity,relforcerowsecurity,relreplident,reloptions,acl(effectiveacl)) FROM rels
 UNION ALL SELECT jsonb_build_array('column',r.nspname,r.relname,a.attname,
   pg_catalog.format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,a.attstorage,acl(a.attacl),
   pg_get_expr(d.adbin,d.adrelid)) FROM rels r JOIN pg_attribute a ON a.attrelid=r.oid
   LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
   WHERE a.attnum>0 AND NOT a.attisdropped
 UNION ALL SELECT jsonb_build_array('constraint',r.nspname,r.relname,c.conname,c.contype,c.convalidated,
   c.conenforced,c.condeferrable,c.condeferred,c.connoinherit,
   CASE WHEN c.contype<>'c' THEN pg_get_constraintdef(c.oid) END)
   FROM rels r JOIN pg_constraint c ON c.conrelid=r.oid
 UNION ALL SELECT jsonb_build_array('index',r.nspname,r.relname,i.indisvalid,pg_get_indexdef(i.indexrelid))
   FROM rels r JOIN pg_index i ON i.indrelid=r.oid
 UNION ALL SELECT jsonb_build_array('trigger',r.nspname,r.relname,t.tgname,t.tgenabled,pg_get_triggerdef(t.oid))
   FROM rels r JOIN pg_trigger t ON t.tgrelid=r.oid WHERE NOT t.tgisinternal
 UNION ALL SELECT jsonb_build_array('function',n.nspname,p.proname,pg_get_userbyid(p.proowner),
   pg_get_functiondef(p.oid),acl(p.proacl)) FROM ns n JOIN pg_proc p ON p.pronamespace=n.oid
   WHERE p.prokind<>'a'
 UNION ALL SELECT jsonb_build_array('view',nspname,relname,pg_get_viewdef(oid,false))
   FROM rels WHERE relkind IN ('v','m')
 UNION ALL SELECT jsonb_build_array('default-acl',coalesce(n.nspname,''),pg_get_userbyid(d.defaclrole),d.defaclobjtype,
   acl(d.defaclacl)) FROM pg_default_acl d LEFT JOIN ns n ON n.oid=d.defaclnamespace
   WHERE d.defaclnamespace=0 OR n.oid IS NOT NULL
 UNION ALL SELECT jsonb_build_array('sequence-owner',s.nspname,s.relname,r.nspname,r.relname,a.attname)
   FROM rels s JOIN pg_depend d ON d.objid=s.oid AND d.classid='pg_class'::regclass
   JOIN rels r ON r.oid=d.refobjid JOIN pg_attribute a ON a.attrelid=r.oid AND a.attnum=d.refobjsubid
   WHERE s.relkind='S' AND d.deptype IN ('a','i')
 UNION ALL SELECT jsonb_build_array('sequence-definition',schemaname,sequencename,data_type,start_value,min_value,
   max_value,increment_by,cycle,cache_size) FROM pg_sequences WHERE schemaname IN ('public','control')
)
SELECT entry FROM objects ORDER BY entry::text COLLATE "C";
"""
CHECKS_SQL = r"""
SELECT format('EXPLAIN (VERBOSE, COSTS OFF, FORMAT JSON) SELECT (%s) FROM ONLY %I.%I;',
              pg_get_expr(c.conbin,c.conrelid,true),n.nspname,r.relname)
FROM pg_constraint c JOIN pg_class r ON r.oid=c.conrelid JOIN pg_namespace n ON n.oid=r.relnamespace
WHERE c.contype='c' AND n.nspname IN ('public','control')
ORDER BY n.nspname,r.relname,c.conname COLLATE "C"
\gexec
"""
TABLES = dict(
    tenant={'public.BusinessProfiles', 'public.Appointments', 'public.StaffMembers', 'public.AspNetUsers',
            'public.AspNetRoles', 'public.AspNetUserRoles', 'public.SubscriptionPayments',
            'public.SubscriptionPeriods', 'public.AppointmentAudits'},
    platform={'control.Servers', 'control.Installations', 'control.OperationAuditLogs',
              'control.__EFMigrationsHistory'},
    operator={f'public.AspNet{x}' for x in ('Users', 'Roles', 'UserClaims', 'RoleClaims', 'UserRoles',
                                           'UserLogins', 'UserTokens')},
)


def binary(args, data=None, *, stage, timeout=120, env=None, output_limit=LIMIT):
    try:
        result = subprocess.run(args, input=data, stdin=subprocess.DEVNULL if data is None else None,
                                capture_output=True, cwd=ROOT, timeout=timeout, env=env)
    except (OSError, subprocess.TimeoutExpired):
        raise RuntimeError(f'{stage}: işlem başlatılamadı veya zaman aşımı.') from None
    if result.returncode:
        # Never echo SQL, dumps, credentials, keys or provider diagnostics.
        states = re.findall(rb'(?:ERROR|FATAL):\s+([0-9A-Z]{5})\b', result.stderr)
        state = f', SQLSTATE {states[0].decode()}' if states else ''
        raise RuntimeError(f'{stage}: işlem başarısız (çıkış {result.returncode}{state}).')
    require(len(result.stdout) <= output_limit, f'{stage}: çıktı boyutu sınırı.')
    return result.stdout


def docker(*args, data=None, stage, timeout=120):
    if STAGING is not None:
        return STAGING.docker(*args, data=data, stage=stage, timeout=timeout)
    return binary(['docker', '--context', 'desktop-linux', *args], data, stage=stage, timeout=timeout)


def sql(container, db, query, *, write=False, role='postgres'):
    prefix = "SET statement_timeout='60s'; SET lock_timeout='5s'; SET timezone='UTC';"
    if not write:
        prefix += ' SET default_transaction_read_only=on;'
    data = (prefix + '\n' + query + '\n').encode()
    output = docker('exec', '-i', container, 'psql', '-X', '-qAt', '-h', '/var/run/postgresql',
                    '-U', role, '-d', db, '-v', 'ON_ERROR_STOP=1', '-v', 'VERBOSITY=sqlstate',
                    data=data, stage=f'{db} katalog/SQL')
    return output.decode().splitlines()


def one(container, db, query):
    rows = sql(container, db, query)
    require(len(rows) == 1, f'{db} tekil katalog sonucu bekleniyor.')
    return rows[0]


def sha(data):
    return hashlib.sha256(data).hexdigest()


def packed(value):
    return json.dumps(value, ensure_ascii=True, sort_keys=True, separators=(',', ':')).encode()


def secret_bytes(path, limit):
    if STAGING is not None:
        return STAGING.read(path, limit)
    no_links(path)
    for item in (path, *path.parents):
        attrs = getattr(item.lstat(), 'st_file_attributes', 0)
        require(not attrs & stat.FILE_ATTRIBUTE_REPARSE_POINT, 'Yönlendirilmiş yedek/anahtar yolu reddedildi.')
    require(path.is_file() and 0 < path.stat().st_size <= limit, 'Gerekli özel dosya eksik veya boyut sınırı dışında.')
    return path.read_bytes()


def atomic(path, value):
    no_links(path)
    temporary = path.with_name(f'{uuid4().hex}.partial')
    try:
        with temporary.open('xb') as stream:
            stream.write(value)
            stream.flush()
            os.fsync(stream.fileno())
        if path.exists():
            raise RuntimeError('Mevcut paket/rapor üzerine yazılamaz.')
        temporary.rename(path)
    finally:
        temporary.unlink(missing_ok=True)


def id_sql(value):
    require(re.fullmatch(r'[a-z][a-z0-9_]{0,62}', value), 'PostgreSQL nesne adı sözleşmesi uyuşmuyor.')
    return '"' + value + '"'


def lit(value):
    return "'" + value.replace("'", "''") + "'"


def finance_role(tenant):
    return f'mt09_finance_{tenant.hex}'


def specs(tenant, *, finance=False):
    suffix = tenant.hex
    production = getattr(STAGING, 'production', False)
    endpoint = 'mt-production' if production else 'mt-local'
    instance = 'production' if production else 'staging'
    result = {
        'tenant': (f'firma_randevu_mt_tenant_{suffix}', f'mt07_owner_{suffix}',
                   {f'mt07_migrator_{suffix}': True, f'mt07_owner_{suffix}': False, f'mt07_runtime_{suffix}': True,
                    **({finance_role(tenant): True} if finance else {})},
                   f'app.tenant_id={tenant}', 'public', endpoint),
        'platform': ('firma_randevu_mt_platform', 'operator_control_owner',
                     {'operator_control_migrator': True, 'operator_control_owner': False,
                      'operator_control_user': True, 'operator_control_router': True},
                     f'app.platform_instance=firma-randevu-{instance}-platform' if STAGING else
                     'app.platform_instance=firma-randevu-mt-platform', 'control', endpoint),
        'operator': ('firma_randevu_mt_operator', 'postgres', {'operator_identity_user': True},
                     f'app.operator_identity=firma-randevu-{instance}-operator' if STAGING else
                     'app.operator_identity=firma-randevu-mt-operator', 'public', 'mt-operator-identity'),
    }
    if production and tenant.int == 0:
        del result['tenant']
    return result


def migration_contract(kind, revision='HEAD'):
    if kind == 'operator':
        return []
    location = 'src/Operator/Control/Migrations' if kind == 'platform' else 'src/Server/Infrastructure/Migrations'
    paths = binary(['git', 'ls-tree', '-r', '--name-only', revision, '--', location],
                   stage='Git migration envanteri').decode().splitlines()
    result = sorted(Path(path).stem for path in paths if re.fullmatch(r'\d{14}_[A-Za-z0-9_]+', Path(path).stem))
    require(result and len(result) == len(set(result)), 'Git migration sözleşmesi bulunamadı.')
    return result


def matches_migration_contract(kind, history, expected):
    # Existing local platform backups and tools keep their exact pre-MT05A contract.
    return history == expected or (STAGING is None and kind == 'platform' and expected[-1:] == [PRODUCT_PLATFORM_MIGRATION]
                                   and history == expected[:-1])


def metadata(container, kind, spec, operation, history_contract=None):
    db, owner, roles, marker, schema, endpoint = spec
    raw = json.loads(one(container, db, DB_SQL))
    expected_settings = [marker]
    if kind == 'tenant':
        expected_settings.append(f'app.mt07_operation_id={operation}')
    require(raw['settings'] == sorted(expected_settings) and raw['owner'] == owner and raw['allow']
            and raw['role_settings'] == 0 and raw['locale'] == 'c'
            and raw['encoding'] == 'UTF8' and raw['collate'] == raw['ctype'] == 'en_US.utf8',
            f'{kind}: kalıcı DB marker, owner veya DB ayarı uyuşmuyor.')
    names = ','.join(map(lit, sorted(roles)))
    role_rows = [json.loads(row) for row in sql(container, db, f"""
SELECT json_build_array(rolname,rolcanlogin,rolinherit,rolsuper,rolcreatedb,rolcreaterole,rolreplication,rolbypassrls)
FROM pg_roles WHERE rolname IN ({names}) ORDER BY rolname;
""")]
    require(role_rows == [[name, login, False, False, False, False, False, False]
                         for name, login in sorted(roles.items())], f'{kind}: rol tanımı eksik veya geniş.')
    memberships = [json.loads(row) for row in sql(container, db, f"""
SELECT json_build_array(r.rolname,m.rolname,pg_get_userbyid(a.grantor),a.admin_option,a.inherit_option,a.set_option)
FROM pg_auth_members a JOIN pg_roles r ON r.oid=a.roleid JOIN pg_roles m ON m.oid=a.member
WHERE r.rolname IN ({names}) OR m.rolname IN ({names}) ORDER BY r.rolname,m.rolname;
""")]
    expected_memberships = [] if kind == 'operator' else [
        [owner, next(name for name in roles if 'migrator' in name), 'postgres', False, False, True]]
    require(memberships == expected_memberships, f'{kind}: rol üyelikleri uyuşmuyor.')
    expected_acl = sorted([[owner, owner, privilege, False] for privilege in ('CONNECT', 'CREATE', 'TEMPORARY')]
                          + [[name, owner, 'CONNECT', False] for name in roles if name != owner])
    acl = raw['acl']
    if kind == 'operator' and not getattr(STAGING, 'production', False) and any(item[0] == 'PUBLIC' for item in acl):
        expected_acl += [['PUBLIC', owner, 'CONNECT', False], ['PUBLIC', owner, 'TEMPORARY', False]]
    require(sorted(acl) == sorted(expected_acl), f'{kind}: DB ACL uyuşmuyor.')
    history = [] if kind == 'operator' else sql(
        container, db, f'SELECT "MigrationId" FROM {schema}."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";')
    expected_history = migration_contract(kind) if history_contract is None else history_contract
    require(history == expected_history if history_contract is not None else matches_migration_contract(kind, history, expected_history),
            f'{kind}: migration geçmişi uyuşmuyor.')
    schemas = sql(container, db, "SELECT nspname FROM pg_namespace WHERE nspname NOT LIKE 'pg_%' "
                                "AND nspname<>'information_schema' ORDER BY nspname;")
    require(schemas == (['control', 'public'] if kind == 'platform' else ['public']),
            f'{kind}: beklenmeyen uygulama şeması.')
    extensions = [json.loads(row) for row in sql(container, db, """
SELECT json_build_array(extname, pg_get_userbyid(extowner), nspname, extversion)
FROM pg_extension JOIN pg_namespace ON extnamespace=pg_namespace.oid ORDER BY extname;
""")]
    expected_extensions = [['plpgsql', 'postgres', 'pg_catalog', '1.0']]
    if kind == 'tenant':
        expected_extensions.insert(0, ['btree_gist', owner, 'public', '1.8'])
    require(extensions == expected_extensions, f'{kind}: extension ve sahiplik sözleşmesi uyuşmuyor.')
    return dict(db=db, endpoint=endpoint, owner=owner, settings=raw['settings'], acl=acl, oid=raw['oid'],
                bytes=raw['size'], roles=role_rows, memberships=memberships, migrations=history,
                extensions=extensions)


def check_tools(container):
    require(one(container, 'postgres', "SELECT current_setting('server_version_num');") == VERSION,
            'PostgreSQL sunucu sürümü uyuşmuyor.')
    for tool in ('pg_dump', 'pg_restore'):
        version = docker('exec', container, tool, '--version', stage='PostgreSQL araç sürümü').decode()
        require(re.match(rf'{tool} \(PostgreSQL\) 18\.6(?:\D|$)', version), 'PostgreSQL araç sürümü uyuşmuyor.')


def cluster_identity(container):
    identifier = one(container, 'postgres', 'SELECT system_identifier FROM pg_control_system();')
    require(re.fullmatch(r'[0-9]{10,20}', identifier), 'PostgreSQL cluster kimliği okunamadı.')
    return identifier


def schema_dump(container, db, *args):
    return docker('exec', container, 'pg_dump', '-h', '/var/run/postgresql', '-U', 'postgres',
                  '--lock-wait-timeout=5s', '--no-password', '-d', db, *args, stage=f'{db} pg_dump')


CENTRAL_WHATSAPP_TABLES = {'control.CentralWhatsAppPolicy', 'control.CentralWhatsAppTenantLimits',
                          'control.CentralWhatsAppDispatches'}


def require_fingerprint_tables(kind, tables):
    optional = set()
    if kind == 'platform':
        if getattr(STAGING, 'production', False):
            # Pre-release backups can lack supplemental tables.
            optional = {'control.LifecycleEvents', 'control.OwnerSmtpDailyAttempts'}
        elif CENTRAL_WHATSAPP_TABLES <= tables:
            # Include the complete synthetic ledger in the raw source/restore fingerprint.
            optional = CENTRAL_WHATSAPP_TABLES
    require(TABLES[kind] <= tables and (kind == 'tenant' or tables <= TABLES[kind] | optional),
            f'{kind}: beklenen tablo sözleşmesi uyuşmuyor.')


def fingerprint(container, kind, db):
    # Normalize ACL membership order without relying on pg_dump's statement order or today's physical OIDs.
    ddl = re.sub(r'\bacl\((\w+(?:\.\w+)?)\)', lambda match:
        '(SELECT coalesce(jsonb_agg(item::text ORDER BY item::text),\'[]\'::jsonb) '
        f'FROM unnest({match[1]}) item)', SCHEMA_SQL)
    schema = sql(container, db, 'SET search_path=pg_catalog;\n' + ddl)
    # pg_dump reparses CHECKs. PostgreSQL may redistribute binary-compatible array casts or
    # flatten equivalent Boolean groups. Compare PostgreSQL's planned expressions without executing them.
    plans = '\n'.join(sql(container, db, 'SET search_path=pg_catalog;\n' + CHECKS_SQL)).strip()
    check_outputs = []
    decoder = json.JSONDecoder()
    for entry in (json.loads(line) for line in schema):
        if entry[0] == 'constraint' and entry[4] == 'c':
            require(plans, f'{kind}: CHECK planı eksik.')
            plan, end = decoder.raw_decode(plans)
            check_outputs.append(plan[0]['Plan']['Output'])
            plans = plans[end:].lstrip()
    require(not plans, f'{kind}: beklenmeyen CHECK planı.')
    rows = [json.loads(row) for row in sql(container, db, ROWS_SQL)]
    tables = {row[0] for row in rows}
    require_fingerprint_tables(kind, tables)
    sequences = [json.loads(row) for row in sql(container, db, SEQUENCES_SQL)]
    return dict(ddl=sha(packed([schema, check_outputs])), tables=len(tables), rows=sha(packed(rows)),
                sequences=sha(packed(sequences)), counts={name: count for name, count, _ in rows})


def key_ring(files):
    require(0 < len(files) <= 64 and any(name.startswith('key-') for name in files)
            and all(KEY_FILE.fullmatch(name) and 0 < len(raw) <= 65536 for name, raw in files.items()),
            'Anahtar halkası eksik veya biçimi güvenilmiyor.')
    return packed({name: base64.b64encode(raw).decode() for name, raw in files.items()})


def file_keys(directory, *, allow_empty=False):
    no_links(directory)
    entries = {file.name: secret_bytes(file, 65536) for file in directory.iterdir()} if directory.exists() else {}
    return packed({}) if allow_empty and not entries else key_ring(entries)


def operator_keys(container):
    mount = docker('inspect', '--type', 'container', '--format',
                   '{{range .Mounts}}{{if eq .Destination "/app/keys"}}{{.Type}}|{{.Name}}{{end}}{{end}}',
                   container, stage='Operatör anahtar volume kimliği').decode().strip()
    require(mount == 'volume|firma-randevu-mt-operator_operator_keys', 'Operatör key ring volume uyuşmuyor.')
    raw = docker('exec', container, 'tar', '-C', '/app/keys', '-cf', '-', '.', stage='Operatör key ring okuma')
    files = {}
    with tarfile.open(fileobj=io.BytesIO(raw), mode='r:') as contents:
        for entry in contents:
            if entry.name == '.' and entry.isdir():
                continue
            name = entry.name.removeprefix('./')
            require(entry.isfile() and KEY_FILE.fullmatch(name) and name not in files and 0 < entry.size <= 65536,
                    'Operatör anahtar dosyası güvenilmiyor.')
            with contents.extractfile(entry) as source:
                files[name] = source.read()
    return key_ring(files)


def credential(raw, tenant, db):
    content = json.loads(raw)
    require(set(content) == {'TenantId', 'Database', 'Role', 'EndpointReference', 'Password'}
            and content['TenantId'] == str(tenant) and content['Database'] == db
            and content['EndpointReference'] == specs(tenant)['tenant'][-1]
            and content['Role'] == f'mt07_runtime_{tenant.hex}' and re.fullmatch(r'[0-9a-f]{64}', content['Password']),
            'Runtime credential tenant/DB/rol sözleşmesi uyuşmuyor.')
    return content


def route(container, tenant, spec):
    db = spec['tenant'][0]
    production = getattr(STAGING, 'production', False)
    if production:
        targets = production_backup_targets(container, tenant)
        require(len(targets) == 1, 'Production yedek hedefi tekil ve doğrulanmış olmalı.')
        raw = targets[0]
    else:
        raw = json.loads(one(container, spec['platform'][0], f"""
SELECT json_build_object('id', r."TenantId", 'slug',r."Slug", 'server',r."ServerId",
 'db',r."DatabaseName", 'endpoint',r."PostgresEndpointReference", 'secret',r."RuntimeSecretReference",
 'schema',r."ObservedSchemaVersion", 'revision',r."RoutingRevision")
FROM control."RoutingTargets" r WHERE r."TenantId"='{tenant}'::uuid;
"""))
    server = STAGING.server_id if getattr(STAGING, 'production', False) else SERVER
    require(raw['id'] == str(tenant) and raw['server'] == server and raw['db'] == db
            and raw['endpoint'] == spec['tenant'][-1] and raw['secret'] == f'mt07-{tenant.hex}'
            and raw['schema'] == migration_contract('tenant')[-1] and raw['revision'] > 0
            and re.fullmatch(r'[a-z0-9]+(?:-[a-z0-9]+)*', raw['slug']), 'Platform routing kimliği uyuşmuyor.')
    return raw


def production_backup_targets(container, tenant=None):
    platform = 'firma_randevu_mt_platform'
    suspended = one(container, platform, """SELECT to_regclass('control."SuspendedFinanceTargets"') IS NOT NULL;""") == 't'
    closed_source = '''WHEN i."Status"='Suspended' THEN ARRAY(SELECT p."ProvisioningOperation"::text
       FROM control."SuspendedFinanceTargets" p WHERE p."TenantId"=i."Id")''' if suspended else ''
    scope = '' if tenant is None else f'AND i."Id"={lit(str(tenant))}::uuid'
    rows = sql(container, platform, f'''
SELECT json_build_object('id',i."Id",'slug',i."Code",'server',i."ServerId",'db',i."DatabaseName",
 'endpoint',s."PostgresEndpointReference",'secret',i."RuntimeSecretReference",'schema',i."ObservedSchemaVersion",
 'revision',i."RoutingRevision",'status',i."Status",'proof',CASE
 WHEN i."Status"='Active' THEN ARRAY(SELECT p."ProvisioningOperation"::text
   FROM control."ProductRoutingTargets" p WHERE p."TenantId"=i."Id")
 {closed_source}
 WHEN i."Status"='Maintenance' THEN ARRAY(SELECT a."CorrelationId" FROM control."OperationAuditLogs" a
   WHERE a."InstallationId"=i."Id" AND a."Operation"='MT07Provision' AND a."Outcome"='Verified'
     AND a."ProofRevision" < i."RoutingRevision")
 WHEN i."Status"='Provisioning' THEN ARRAY(SELECT a."CorrelationId" FROM control."OperationAuditLogs" a
   WHERE a."InstallationId"=i."Id" AND a."Operation"='MT09BProgress' AND a."Outcome"='Prepared') END)
FROM control."Installations" i JOIN control."Servers" s ON s."Id"=i."ServerId"
WHERE (i."Status" IN ('Active','Suspended','Maintenance') OR
      (i."Status"='Provisioning' AND i."ObservedSchemaVersion" IS NOT NULL)) {scope}
ORDER BY i."Id";
''')
    results = []
    for row in map(json.loads, rows):
        proof = row.pop('proof')
        require(proof is not None and len(proof) == 1 and UUID(proof[0]).int and UUID(row['id']).int
                and row['revision'] > 0, 'Saklanan tenant için tek doğrulanmış kurulum gerekli.')
        row['operation'] = proof[0]
        results.append(row)
    return results


def verify_closed_runtime(container, role, password):
    raw = one(container, 'postgres', f'SELECT rolpassword FROM pg_authid WHERE rolname={lit(role)} AND rolconnlimit=0;')
    match = re.fullmatch(r'SCRAM-SHA-256\$(\d+):([^$]+)\$([^:]+):(.+)', raw)
    require(match is not None and 4096 <= int(match[1]) <= 1000000, 'Bakım runtime rolü kapalı ve SCRAM olmalı.')
    secret = hashlib.pbkdf2_hmac('sha256', password.encode(), base64.b64decode(match[2], validate=True), int(match[1]))
    client = hashlib.sha256(hmac.digest(secret, b'Client Key', 'sha256')).digest()
    server = hmac.digest(secret, b'Server Key', 'sha256')
    require(hmac.compare_digest(client, base64.b64decode(match[3], validate=True)) and
            hmac.compare_digest(server, base64.b64decode(match[4], validate=True)), 'Bakım runtime credential uyuşmuyor.')


def endpoint_address(container):
    if STAGING is not None:
        return STAGING.endpoint(container)
    address = docker('inspect', '--format',
                     '{{(index .NetworkSettings.Networks "firma-randevu-mt-local_default").IPAddress}}',
                     container, stage='Tenant endpoint kimliği').decode().strip()
    profile = json.loads(secret_bytes(ROOT / '.local/mt/mt04a/routing.json', LIMIT))
    require(re.fullmatch(r'172\.\d+\.\d+\.\d+', address)
            and profile['Endpoints']['mt-local']['ServerAddress'] == address
            and profile['Endpoints']['mt-local']['LoopbackPort'] == 56432, 'Tenant PostgreSQL endpoint uyuşmuyor.')
    return address


def runtime_proof(container, tenant, db, current):
    if STAGING is not None:
        return STAGING.runtime_proof(container, tenant, db, current)
    address = endpoint_address(container)
    # Password travels over stdin only. No environment override reaches the host or Docker configuration.
    script = ('IFS= read -r PGPASSWORD; export PGPASSWORD; export PGCONNECT_TIMEOUT=5; '
              'exec psql -X -qAt -w -v ON_ERROR_STOP=1 -h "$1" -d "$2" -U "$3" '
              '-c "SELECT current_database(),session_user,current_user,host(inet_server_addr()),inet_server_port()"')
    proof = docker('exec', '-i', container, 'sh', '-ceu', script, 'mt08a', address, db, current['Role'],
                   data=(current['Password'] + '\n').encode(), stage='Tenant runtime credential doğrulaması')
    require(proof.decode().strip() == f'{db}|{current["Role"]}|{current["Role"]}|{address}|5432'
            and current['TenantId'] == str(tenant), 'Tenant runtime bağlantısı uyuşmuyor.')


def key_proof(private, tenant, files, samples=None):
    # File-based .NET 10 app uses the shared framework only and receives keys through stdin.
    message = {'tenant': str(tenant), 'root': str(private), 'samples': samples,
               'rings': {kind: ring for kind in ('tenant', 'panel', 'operator')
                         if (ring := json.loads(files.get(f'{kind}-keys.json', b'{}')))}}
    if getattr(STAGING, 'production', False):
        return STAGING.prove_keys(message, files['production-material.json'])
    if STAGING is not None:
        return STAGING.prove_keys(message)
    return json.loads(binary(['dotnet', 'run', '--file', str(ROOT / 'deploy/Mt08aKeyProof.cs')],
                             packed(message), stage='Data Protection anahtar provası'))


def source_backup(args, tenant, backup_id, key, *, maintenance=None, read_maintenance=None):
    containers = dict(zip(('tenant', 'operator', 'operator_app'), args.sources, strict=True))
    containers['platform'] = containers['tenant']
    for name in ('tenant', 'operator'):
        check_tools(containers[name])
    clusters = {name: cluster_identity(containers[name]) for name in ('tenant', 'operator')}
    require(len(set(clusters.values())) == 2, 'Operatör Identity ve tenant kaynak instance kimlikleri uyuşmuyor.')
    production = getattr(STAGING, 'production', False)
    central = production and tenant.int == 0
    finance_path = STAGING.root / 'operator-config' / f'finance-{tenant.hex}' if production and not central else None
    has_finance = finance_path is not None and finance_path.exists()
    spec = specs(tenant, finance=has_finance)
    require((maintenance is None) == (read_maintenance is None), 'Bakım yedeği yetkisi eksik.')
    if central and maintenance is None:
        def read_route():
            require(not production_backup_targets(containers['platform']), 'Merkezi set sırasında tenant kapsamı değişti.')
            return None
    else:
        read_route = read_maintenance or (lambda: route(containers['platform'], tenant, spec))
    routing = read_route()
    history = maintenance.get('source') if maintenance else None
    keys = STAGING.app_keys if STAGING else ROOT / '.local/mt/mt04b/keys'
    files = {}
    operation = None
    if not central:
        marker = json.loads(one(containers['tenant'], spec['tenant'][0], DB_SQL))['settings']
        operations = [item.split('=', 1)[1] for item in marker if item.startswith('app.mt07_operation_id=')]
        require(len(operations) == 1 and str(UUID(operations[0])) == operations[0], 'MT07 kalıcı işlem marker eksik.')
        operation = operations[0]
        if production:
            require(routing.get('operation', routing.get('provision')) == operation,
                    'Production tenant kurulum kanıtı DB marker ile uyuşmuyor.')
        tenant_run = ((STAGING.root / 'operations') if STAGING else ROOT / '.local/mt/mt07/operations') / f'{operation}.json'
        intent = json.loads(secret_bytes(tenant_run, 8192))
        require(intent['TenantId'] == str(tenant) and intent['OperationId'] == operation, 'MT07 yerel kurulum kaydı uyuşmuyor.')
        files['tenant-credential.json'] = secret_bytes(tenant_credential_path(tenant), 8192)
        current = credential(files['tenant-credential.json'], tenant, spec['tenant'][0])
        if maintenance is not None:
            require(maintenance['credentialSha'] == sha(files['tenant-credential.json']),
                    'Bakım öncesi doğrulanan runtime credential değişmiş.')
        elif production and routing['status'] == 'Maintenance' and one(containers['tenant'], 'postgres',
                f"SELECT rolconnlimit FROM pg_roles WHERE rolname={lit(current['Role'])};") == '0':
            verify_closed_runtime(containers['tenant'], current['Role'], current['Password'])
        else:
            runtime_proof(containers['tenant'], tenant, spec['tenant'][0], current)
        files['tenant-keys.json'] = file_keys(keys / 'tenants' / tenant.hex)
    files['panel-keys.json'] = file_keys(keys / 'panel', allow_empty=central)
    files['operator-keys.json'] = (file_keys(STAGING.operator_keys, allow_empty=central) if STAGING else operator_keys(containers['operator_app']))
    if production:
        files['production-material.json'] = STAGING.recovery_credentials()
        if has_finance:
            files['finance-password'] = STAGING.read(finance_path, 66)
            STAGING.verify_tls_role('tenant', spec['tenant'][0], finance_role(tenant), files['finance-password'])
    elif STAGING:
        files['staging-credentials.json'] = STAGING.recovery_credentials()
    def expected_history(kind):
        if kind == 'tenant':
            return history
        return maintenance.get('sourcePlatform') if kind == 'platform' and maintenance is not None else None

    sources = {kind: metadata(containers[kind], kind, entry, operation, expected_history(kind))
               for kind, entry in spec.items()}
    for kind in spec if production else ('tenant', 'platform'):
        access_rights(containers[kind], kind, spec[kind][0], spec[kind][2])
    require(sum(value['bytes'] for value in sources.values()) < 192 * 1024**2, 'Sentetik DB bütçesi aşıldı.')
    if args.action == 'plan':
        return {'result': 'validated', 'sources': sources, 'tenant': str(tenant), 'routingRevision': routing['revision'] if routing else None}
    capture = datetime.now(timezone.utc).isoformat()
    started = time.monotonic()
    for kind, source in sources.items():
        container, db = containers[kind], source['db']
        before = fingerprint(container, kind, db)
        now = time.monotonic()
        files[f'{kind}.dump'] = schema_dump(container, db, '--format=custom')
        source['dumpSeconds'] = round(time.monotonic() - now, 3)
        after = fingerprint(container, kind, db)
        require(before == after, f'{kind}: yedek aralığında içerik değişti.')
        stable = metadata(container, kind, spec[kind], operation, expected_history(kind))
        require({k: v for k, v in source.items() if k not in ('bytes', 'dumpSeconds')}
                == {k: v for k, v in stable.items() if k != 'bytes'}, f'{kind}: yedek aralığında DB kimliği değişti.')
        source['proof'] = before
    require(routing == read_route(), 'Yedek aralığında routing kaydı değişti.')
    head = binary(['git', 'rev-parse', 'HEAD', 'HEAD^{tree}'], stage='Git sürümü').decode().splitlines()
    samples = key_proof(PRIVATE, tenant, files)
    sdk = binary(['dotnet', '--version'], stage='SDK sürümü').decode().strip()
    manifest = dict(format='mt12b-central-1' if central else 'mt12b-1' if production else 'mt08a-1',
                    status='complete', backupId=backup_id,
                    utc=capture,
                    commit=head[0], tree=head[1], application={'sourceRevision': head[0], 'dotnetSdk': sdk},
                    postgres=VERSION, clusters=clusters, tenant=str(tenant),
                    operation=operation, sources=sources, routing=routing, keyProof=samples,
                    backupSeconds=round(time.monotonic() - started, 3),
                    files={name: {'bytes': len(raw), 'sha256': sha(raw)} for name, raw in files.items()})
    if maintenance is not None:
        manifest.update(format='mt12c-central-1' if central else 'mt12c-tenant-1' if production else 'mt08b-1',
                        maintenance=maintenance)
    archive = io.BytesIO()
    with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED) as output:
        for name, value in {**files, 'manifest.json': packed(manifest)}.items():
            output.writestr(name, value)
    require(len(archive.getvalue()) <= LIMIT and sum(map(len, files.values())) <= LIMIT, 'Paket boyut sınırı aşıldı.')
    encrypted = (STAGING.crypt if STAGING else crypt)(archive.getvalue(), key, 'Encrypt')
    atomic(PRIVATE / 'packages' / f'{backup_id}.frbk', encrypted)
    return {'result': 'complete', 'backupId': backup_id, 'encryptedBytes': len(encrypted),
            'backupSeconds': manifest['backupSeconds'], 'databases': {
                name: {'dumpBytes': len(files[f'{name}.dump']), 'dumpSeconds': value['dumpSeconds']}
                for name, value in sources.items()}}


def tenant_credential_path(tenant, *, directory=None):
    if directory is None:
        directory = STAGING.credentials if STAGING else ROOT / '.local/mt/mt07/credentials'
    return directory / f'{tenant.hex}.json'


def read_bundle(tenant, backup_id, key, *, maintenance=None, encrypted=None):
    if encrypted is None:
        encrypted = secret_bytes(PRIVATE / 'packages' / f'{backup_id}.frbk', LIMIT + 34)
    raw = (STAGING.crypt if STAGING else crypt)(encrypted, key, 'Decrypt')
    production = getattr(STAGING, 'production', False)
    central = production and tenant.int == 0
    members = (*MEMBERS, 'production-material.json') if production else (
        (*MEMBERS, 'staging-credentials.json') if STAGING else MEMBERS)
    if central:
        members = tuple(name for name in members if not name.startswith('tenant'))
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        entries = archive.infolist()
        if production and not central and 'finance-password' in archive.namelist():
            members = (*members, 'finance-password')
        require(sorted(entry.filename for entry in entries) == sorted((*members, 'manifest.json'))
                and sum(entry.file_size for entry in entries) <= LIMIT, 'Eksik veya geçersiz paket üyeleri.')
        manifest = json.loads(archive.read('manifest.json'))
        expected_format = (('mt12c-central-1' if central else 'mt12c-tenant-1') if maintenance is not None else
                           ('mt12b-central-1' if central else 'mt12b-1')) if production else (
            'mt08b-1' if maintenance is not None else 'mt08a-1')
        require(manifest['format'] == expected_format and manifest['status'] == 'complete'
                and manifest['backupId'] == backup_id and manifest['tenant'] == str(tenant)
                and manifest['postgres'] == VERSION and manifest.get('maintenance') == maintenance,
                'Manifest yedek/tenant/sürüm kimliği uyuşmuyor.')
        files = {name: archive.read(name) for name in members}
    require(manifest['files'] == {name: {'bytes': len(value), 'sha256': sha(value)} for name, value in files.items()},
            'Paket üyesi SHA-256 veya boyut uyuşmazlığı.')
    finance = files.get('finance-password')
    expected = specs(tenant, finance=finance is not None)
    if production and not central:
        require((finance is None or re.fullmatch(rb'[a-f0-9]{64}', finance)) and
                (finance_role(tenant) in {row[0] for row in manifest['sources']['tenant']['roles']}) == (finance is not None),
                'Mali rol ve şifreli credential üyeliği uyuşmuyor.')
    require(set(manifest['sources']) == set(expected) and
            (not central or manifest['operation'] is None and manifest['routing'] is None), 'Arşiv DB kapsamı uyuşmuyor.')
    for kind, source in manifest['sources'].items():
        if maintenance is not None:
            history = (maintenance['source'] if kind == 'tenant' else
                       maintenance['sourcePlatform'] if kind == 'platform' and 'sourcePlatform' in maintenance else
                       migration_contract(kind, maintenance['targetCommit']))
        else:
            # Legacy v1 packages carry their source commit. Its tracked chain remains verifiable after an upgrade.
            revision = manifest.get('commit', '7d4a21f552b283d291408e61862fdb3f306c5744')
            require(re.fullmatch(r'[a-f0-9]{40}', revision), 'Yedek kaynak commit kimliği geçersiz.')
            history = migration_contract(kind, revision)
        require((source['db'], source['owner'], source['endpoint']) ==
                (expected[kind][0], expected[kind][1], expected[kind][-1])
                and matches_migration_contract(kind, source['migrations'], history), 'Manifest DB veya migration sözleşmesi uyuşmuyor.')
        require(files[f'{kind}.dump'].startswith(b'PGDMP'), 'PostgreSQL custom arşivi gerekli.')
    if not central:
        credential(files['tenant-credential.json'], tenant, expected['tenant'][0])
    if production:
        STAGING.validate_recovery_credentials(files['production-material.json'])
    elif STAGING:
        STAGING.validate_recovery_credentials(files['staging-credentials.json'])
    for kind in ('panel', 'operator') if central else ('tenant', 'panel', 'operator'):
        entries = json.loads(files[f'{kind}-keys.json'])
        if not central or entries != {}:
            key_ring({name: base64.b64decode(raw, validate=True) for name, raw in entries.items()})
    return manifest, files


def verify_container(container, run, image):
    # Inspect only safe fields. Never log the source container's environment.
    fmt = ('{{.Image}}|{{index .Config.Labels "' + LABEL + '"}}|{{.HostConfig.NetworkMode}}|'
           '{{len .HostConfig.PortBindings}}|{{.HostConfig.AutoRemove}}|'
           '{{.HostConfig.Privileged}}|{{.Name}}|{{range $name,$info := .NetworkSettings.Networks}}'
           '{{$name}}/{{$info.IPAddress}}{{end}}')
    proof = docker('inspect', '--type', 'container', '--format', fmt, container, stage='Restore container doğrulaması')
    base = f'{image}|{run}|none|0|true|false|/fr-mt08a-{run}|none/'
    require(proof.decode().strip() in (base, base + 'invalid IP'),
            'Doğrulanmamış PostgreSQL restore hedefi.')
    mount = docker('inspect', '--format',
                   '{{json .HostConfig.Tmpfs}}|{{range .Mounts}}{{.Type}}:{{.Destination}}{{end}}',
                   container, stage='Restore geçici disk doğrulaması')
    tmpfs, bindings = mount.decode().strip().split('|')
    require(json.loads(tmpfs) == {'/var/lib/postgresql': 'rw,nosuid,nodev,size=512m'}
            and bindings in ('', 'tmpfs:/var/lib/postgresql'), 'Restore hedefi yalnız tmpfs kullanmalı.')


def access_rights(container, kind, db, roles):
    if kind == 'tenant':
        runtime = next(name for name in roles if name.startswith('mt07_runtime_'))
        query = f"""
SELECT has_database_privilege('{runtime}',current_database(),'CONNECT')
  AND NOT has_database_privilege('{runtime}',current_database(),'CREATE,TEMP')
  AND NOT has_schema_privilege('{runtime}','public','CREATE')
  AND NOT EXISTS(SELECT 1 FROM pg_class WHERE relowner='{runtime}'::regrole)
  AND has_table_privilege('{runtime}','public."SubscriptionPayments"','SELECT')
  AND NOT has_table_privilege('{runtime}','public."SubscriptionPayments"','INSERT,UPDATE,DELETE,TRUNCATE')
  AND NOT has_table_privilege('{runtime}','public."SubscriptionPeriods"','INSERT,UPDATE,DELETE,TRUNCATE');
"""
    elif kind == 'platform':
        query = """
SELECT has_table_privilege('operator_control_router','control."RoutingTargets"','SELECT')
  AND NOT has_table_privilege('operator_control_router','control."RoutingTargets"','INSERT,UPDATE,DELETE')
  AND CASE WHEN to_regclass('control."ProductRoutingTargets"') IS NULL THEN true ELSE
      has_table_privilege('operator_control_router',to_regclass('control."ProductRoutingTargets"'),'SELECT')
      AND NOT has_table_privilege('operator_control_router',to_regclass('control."ProductRoutingTargets"'),'INSERT,UPDATE,DELETE') END
  AND NOT has_table_privilege('operator_control_router','control."OperationAuditLogs"','SELECT')
  AND NOT has_table_privilege('operator_control_router','control."Installations"','SELECT,INSERT,UPDATE,DELETE')
  AND NOT has_database_privilege('operator_control_router',current_database(),'CREATE,TEMP');
"""
    else:
        query = """
SELECT has_table_privilege('operator_identity_user','public."AspNetUsers"','SELECT,INSERT,UPDATE,DELETE')
  AND NOT has_database_privilege('operator_identity_user',current_database(),'CREATE,TEMP')
  AND NOT has_schema_privilege('operator_identity_user','public','CREATE');
"""
    require(one(container, db, query) == 't', f'{kind}: restore nesne yetkileri uyuşmuyor.')
    finance = next((role for role in roles if role.startswith('mt09_finance_')), None)
    if finance:
        require(one(container, db, f"""
SELECT has_table_privilege('{finance}', 'public."SubscriptionPeriods"', 'SELECT')
  AND has_table_privilege('{finance}', 'public."SubscriptionPeriods"', 'INSERT')
  AND has_table_privilege('{finance}', 'public."SubscriptionPayments"', 'SELECT')
  AND has_table_privilege('{finance}', 'public."SubscriptionPayments"', 'INSERT')
  AND has_column_privilege('{finance}', 'public."SubscriptionPeriods"', 'Version','UPDATE')
  AND NOT has_any_column_privilege('{finance}', 'public."SubscriptionPayments"', 'UPDATE')
  AND NOT has_any_column_privilege('{finance}', 'public."AspNetUsers"', 'SELECT,INSERT,UPDATE')
  AND NOT has_any_column_privilege('{finance}', 'public."Appointments"', 'SELECT,INSERT,UPDATE')
  AND NOT has_database_privilege('{finance}', current_database(), 'CREATE,TEMP');
""") == 't', 'Mali rolün geri yüklenen yetkileri uyuşmuyor.')


def confirm_closed(container, database):
    # An actual Unix-socket attempt using postgres must also fail after ALLOW_CONNECTIONS=false.
    try:
        one(container, database, 'SELECT 1;')
    except RuntimeError:
        pass
    else:
        raise RuntimeError('Karantinadaki veritabanı bağlantı kabul etti.')
    require(one(container, 'postgres', f"""
SELECT NOT datallowconn AND NOT EXISTS (SELECT FROM pg_stat_activity WHERE datname={lit(database)})
FROM pg_database WHERE datname={lit(database)};
""") == 't', 'Restore hedefi karantinaya alınamadı.')


def restore_database(container, kind, spec, source, operation, archive, run, image, *, replay=None):
    verify_container(container, run, image)
    db, owner, roles, _, _, _ = spec
    quoted = id_sql(db)
    require(one(container, 'postgres', f'SELECT count(*) FROM pg_database WHERE datname={lit(db)};') == '0',
            'Restore DB adı çakışıyor.')
    # Default connections stay closed until PUBLIC is revoked. Only local socket administration is available.
    sql(container, 'postgres',
        f"CREATE DATABASE {quoted} OWNER {id_sql(owner)} TEMPLATE template0 ALLOW_CONNECTIONS false;",
        write=True)
    settings = []
    for setting in source['settings']:
        name, value = setting.split('=', 1)
        require(name in ('app.tenant_id', 'app.mt07_operation_id', 'app.platform_instance', 'app.operator_identity'),
                'Restore DB ayarı allowlist dışında.')
        settings.append(f'ALTER DATABASE {quoted} SET {name}={lit(value)};')
    sql(container, 'postgres', f"""
REVOKE ALL ON DATABASE {quoted} FROM PUBLIC;
SET ROLE {id_sql(owner)};
GRANT CONNECT ON DATABASE {quoted} TO {','.join(id_sql(name) for name in roles if name != owner)};
RESET ROLE;
{''.join(settings)}
ALTER DATABASE {quoted} ALLOW_CONNECTIONS true;
""", write=True)
    if kind == 'tenant':
        sql(container, db, f"SET ROLE {id_sql(owner)}; CREATE EXTENSION btree_gist WITH SCHEMA public VERSION '1.8';",
            write=True)
    started = time.monotonic()
    docker('exec', '-i', container, 'pg_restore', '-h', '/var/run/postgresql', '-U', 'postgres',
           '--dbname', db, '--single-transaction', '--exit-on-error', '--no-password',
           data=archive, stage=f'{kind} izole pg_restore')
    elapsed = round(time.monotonic() - started, 3)
    started = time.monotonic()
    restored = metadata(container, kind, spec, operation, source['migrations'])
    expected = {k: source[k] for k in ('db', 'endpoint', 'owner', 'settings', 'roles', 'memberships', 'migrations',
                                      'extensions')}
    require({k: restored[k] for k in expected} == expected and
            restored['acl'] == [acl for acl in source['acl'] if acl[0] != 'PUBLIC'],
            f'{kind}: restore edilen marker, rol veya ACL uyuşmuyor.')
    proof = fingerprint(container, kind, db)
    mismatches = sorted(name for name in proof if proof[name] != source['proof'][name])
    require(not mismatches, f'{kind}: restore parmak izi uyuşmuyor ({",".join(mismatches)}).')
    access_rights(container, kind, db, roles)
    replay_step = replay.get(kind) if isinstance(replay, dict) else replay if kind == 'tenant' else None
    # The network-less migration rehearsal compares original rows. The ordinary restore still quarantines access.
    replay_proof = replay_step(container, db) if replay_step is not None else None
    sessions_invalidated = None
    owner_access_quarantined = False
    booking_otp_quarantined = False
    booking_lookup_revoked = False
    central_whatsapp_quarantined = False
    if kind == 'tenant' and TENANT_SESSION_MIGRATION in restored['migrations'] and replay_step is None:
        session_table = 'public.TenantSessions'
        other_rows = ROWS_SQL.replace('ORDER BY schemaname,tablename',
                                      "AND NOT (schemaname='public' AND tablename='TenantSessions') ORDER BY schemaname,tablename")
        before = sql(container, db, other_rows)
        sessions_invalidated = proof['counts'][session_table]
        sql(container, db, 'DELETE FROM public."TenantSessions";', write=True)
        after = fingerprint(container, kind, db)
        require(after['counts'] == {**proof['counts'], session_table: 0}
                and after['ddl'] == proof['ddl'] and after['sequences'] == proof['sequences']
                and sql(container, db, other_rows) == before,
                'Restore oturum iptali diğer tenant verilerini değiştirdi.')
        if getattr(STAGING, 'production', False):
            # A backup may predate a manual Owner recovery. Never revive that account's old credentials or permits.
            owner_id = next(setting.split('=', 1)[1] for setting in source['settings'] if setting.startswith('app.tenant_id='))
            account = lit(str(UUID(owner_id)))
            scope = f'''"UserId"={account}::uuid AND (
                "LoginProvider"='[AspNetUserStore]' AND "Name" IN ('AuthenticatorKey','RecoveryCodes') OR
                "LoginProvider"='FirmaRandevu.ProductionOwnerHandoff' AND
                    ("Name"='Recovery' OR "Name"='Permit' AND "Value" NOT LIKE '%:completed'))'''
            other_security_rows = f'''
SELECT encode(sha256(convert_to(coalesce(jsonb_agg(to_jsonb(t) ORDER BY "Id")::text,''),'UTF8')),'hex')
  FROM public."AspNetUsers" t WHERE "Id"<>{account}::uuid;
SELECT encode(sha256(convert_to(coalesce(jsonb_agg(to_jsonb(t) ORDER BY "UserId","LoginProvider","Name")::text,''),'UTF8')),'hex')
  FROM public."AspNetUserTokens" t WHERE ({scope}) IS NOT TRUE;
'''
            unaffected = sql(container, db, other_security_rows)
            sql(container, db, f'''BEGIN;
UPDATE public."AspNetUsers" SET "PasswordHash"=NULL, "TwoFactorEnabled"=false,
    "SecurityStamp"=gen_random_uuid()::text, "ConcurrencyStamp"=gen_random_uuid()::text WHERE "Id"={account}::uuid;
DELETE FROM public."AspNetUserTokens" WHERE {scope};
COMMIT;''', write=True)
            require(sql(container, db, other_security_rows) == unaffected and one(container, db, f'''
SELECT NOT EXISTS(SELECT FROM public."AspNetUsers" WHERE "Id"={account}::uuid AND
        ("PasswordHash" IS NOT NULL OR "TwoFactorEnabled"))
   AND NOT EXISTS(SELECT FROM public."AspNetUserTokens" WHERE {scope});''') == 't',
                    'Restore Owner erişim karantinası doğrulanamadı.')
            owner_access_quarantined = True
    if kind == 'tenant' and '20261217134431_TenantPublicBookingOtp' in restored['migrations'] and replay_step is None:
        sql(container, db, 'SELECT public.quarantine_restored_booking_otp();', write=True)
        require(one(container, db, '''
SELECT EXISTS (SELECT FROM public."PublicBookingOtpRestoreGate" WHERE "Id"=1 AND "SuspendedUntil">clock_timestamp())
   AND NOT EXISTS (SELECT FROM public."PublicBookingOtpChallenges" WHERE "ConsumedAt" IS NULL
                   AND ("CodeHash" IS NOT NULL OR "VerifiedAt" IS NOT NULL));''') == 't',
                'Restore telefon doğrulama karantinası doğrulanamadı.')
        booking_otp_quarantined = True
        if '20261217204153_TenantPublicBookingLookup' in restored['migrations']:
            sql(container, db, 'SELECT public.revoke_restored_booking_lookup_sessions();', write=True)
            require(one(container, db, '''
SELECT NOT EXISTS (SELECT FROM public."PublicBookingLookupSessions" WHERE "RevokedAt" IS NULL);''') == 't',
                    'Restore müşteri randevu oturumları kapatılamadı.')
            booking_lookup_revoked = True
    if kind == 'platform' and replay_step is None and CENTRAL_WHATSAPP_TABLES <= proof['counts'].keys():
        sql(container, db, 'SELECT control.quarantine_restored_central_whatsapp();', write=True)
        require(one(container, db, '''
SELECT NOT EXISTS (SELECT FROM control."CentralWhatsAppPolicy"
                    WHERE "Enabled" OR "ResumeAfter" IS NULL OR "ResumeAfter"<=clock_timestamp())
   AND NOT EXISTS (SELECT FROM control."CentralWhatsAppDispatches" WHERE "StartedAt" IS NULL AND NOT "Abandoned");''') == 't',
                'Restore merkezi WhatsApp bütçe karantinası doğrulanamadı.')
        central_whatsapp_quarantined = True
    if kind == 'operator' and getattr(STAGING, 'production', False):
        # The dump is verified first. Recovered Operator accounts cannot authenticate until separately re-enrolled.
        sql(container, db, '''BEGIN;
UPDATE public."AspNetUsers" SET "PasswordHash"=NULL, "LockoutEnabled"=true,
    "LockoutEnd"=TIMESTAMPTZ '9999-12-31 23:59:59+00',
    "SecurityStamp"=gen_random_uuid()::text, "ConcurrencyStamp"=gen_random_uuid()::text,
    "TwoFactorEnabled"=false;
DELETE FROM public."AspNetUserTokens" WHERE NOT (
    "LoginProvider"='FirmaRandevu.OperatorAccess' AND "Name" LIKE 'recovery:audit:%');
COMMIT;''', write=True)
        require(one(container, db, '''SELECT NOT EXISTS (SELECT FROM public."AspNetUsers"
            WHERE "PasswordHash" IS NOT NULL OR "TwoFactorEnabled" OR NOT "LockoutEnabled"
                OR "LockoutEnd" IS NULL OR "LockoutEnd" < now())
            AND NOT EXISTS (SELECT FROM public."AspNetUserTokens" WHERE NOT (
                "LoginProvider"='FirmaRandevu.OperatorAccess' AND "Name" LIKE 'recovery:audit:%'));''') == 't',
                'Kurtarılan Operatör erişimi karantinaya alınamadı.')
    sql(container, 'postgres', f"""
ALTER DATABASE {quoted} SET app.mt08a_restore_run={lit(run)};
ALTER DATABASE {quoted} ALLOW_CONNECTIONS false;""", write=True)
    confirm_closed(container, db)
    return {'restoreSeconds': elapsed, 'verificationSeconds': round(time.monotonic() - started, 3),
            'tables': proof['tables'], 'databaseBytes': restored['bytes'], 'sourceDataAndSchemaMatch': True,
            'rows': sum(proof['counts'].values()), 'migrations': len(restored['migrations']), 'closed': True,
            **({'migration': replay_proof} if replay_proof is not None else {}),
            **({'restoredSessionsInvalidated': sessions_invalidated} if sessions_invalidated is not None else {}),
            **({'ownerAccessQuarantined': True} if owner_access_quarantined else {}),
            **({'bookingOtpQuarantined': True} if booking_otp_quarantined else {}),
            **({'bookingLookupSessionsRevoked': True} if booking_lookup_revoked else {}),
            **({'centralWhatsAppQuarantined': True} if central_whatsapp_quarantined else {}),
            **({'operatorAccessQuarantined': True} if kind == 'operator' and getattr(STAGING, 'production', False) else {})}


@contextmanager
def restore_target(image, source_clusters):
    run = uuid4().hex
    name = f'fr-mt08a-{run}'
    container = None
    try:
        container = docker('run', '--detach', '--rm', '--pull=never', '--name', name, '--label', f'{LABEL}={run}',
                           '--network', 'none', '--tmpfs', '/var/lib/postgresql:rw,nosuid,nodev,size=512m',
                           '--memory', '768m', '--cpus', '2', '--security-opt', 'no-new-privileges',
                           '--env', 'POSTGRES_HOST_AUTH_METHOD=trust', '--entrypoint', '/usr/bin/timeout',
                           image, '360s', '/usr/local/bin/docker-entrypoint.sh', 'postgres',
                           '-c', 'listen_addresses=', stage='İzole restore PostgreSQL').decode().strip()
        require(re.fullmatch(r'[a-f0-9]{64}', container), 'Restore container kimliği doğrulanamadı.')
        verify_container(container, run, image)
        deadline = time.monotonic() + 45
        while True:
            try:
                # The temporary init server can also be adopted by PID 1. Check the final server's arguments.
                docker('exec', container, 'sh', '-ec',
                       'pid=$(head -1 "$PGDATA/postmaster.pid"); '
                       'test "$(tr "\\000" "\\n" < "/proc/$pid/cmdline")" = '
                       '"$(printf "%s\\n" postgres -c listen_addresses=)" && '
                       'pg_isready -h /var/run/postgresql -U postgres -d postgres',
                       stage='İzole PostgreSQL readiness', timeout=5)
                break
            except RuntimeError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(.5)
        check_tools(container)
        cluster = cluster_identity(container)
        require(cluster not in source_clusters, 'Restore cluster kaynakla aynı.')
        require(one(container, 'postgres', "SELECT count(*) FROM pg_database WHERE NOT datistemplate;") == '1',
                'Restore cluster boş değil.')
        yield container, run, cluster
    finally:
        if container and re.fullmatch(r'[a-f0-9]{64}', container):
            verify_container(container, run, image)
            docker('rm', '--force', container, stage='MT08A koşu container temizliği')


def restore_cluster(container, run, image, spec, manifest, files, replay):
    roles = {name: login for item in spec.values() for name, login in item[2].items()}
    commands = ['REVOKE ALL ON DATABASE postgres,template0,template1 FROM PUBLIC;']
    commands += [f"CREATE ROLE {id_sql(name)} {'LOGIN' if login else 'NOLOGIN'} NOINHERIT;"
                 for name, login in roles.items()]
    commands += [f'GRANT {id_sql(role)} TO {id_sql(member)} WITH INHERIT FALSE, SET TRUE;'
                 for kind in spec for role, member, *_ in manifest['sources'][kind]['memberships']]
    sql(container, 'postgres', '\n'.join(commands), write=True)
    if 'tenant' in spec and 'finance-password' in files:
        tenant = UUID(manifest['tenant'])
        password = files['finance-password']
        require(re.fullmatch(rb'[a-f0-9]{64}', password) and finance_role(tenant) in roles,
                'Restore mali credential kapsamı uyuşmuyor.')
        role = finance_role(tenant)
        sql(container, 'postgres', f"ALTER ROLE {id_sql(role)} PASSWORD {lit(password.decode())};", write=True)
        require(one(container, 'postgres', f"SELECT rolpassword LIKE 'SCRAM-SHA-256$%' FROM pg_authid WHERE rolname={lit(role)};") == 't',
                'Restore mali rol SCRAM credential doğrulanamadı.')
    result = {kind: restore_database(container, kind, item, manifest['sources'][kind], manifest['operation'],
                                     files[f'{kind}.dump'], run, image, replay=replay)
              for kind, item in spec.items()}
    for db, _, local_roles, *_ in spec.values():
        outside = ','.join(map(lit, set(roles) - set(local_roles)))
        if outside:
            require(one(container, 'postgres', f"""
SELECT NOT EXISTS (SELECT FROM pg_roles WHERE rolname IN ({outside})
                   AND has_database_privilege(rolname,{lit(db)},'CONNECT'));
""") == 't', 'Restore DB çapraz rol erişimine açık.')
    return result


def restore_bundle(tenant, manifest, files, *, replay=None, tenant_only=False):
    backup_id = manifest['backupId']
    report_path = PRIVATE / 'reports' / f'{backup_id}{"-tenant" if tenant_only else ""}.json'
    no_links(report_path)
    require(replay is not None or not report_path.exists(), 'Bu yedek için sonuç raporu var.')
    started = time.monotonic()
    image_ref = STAGING.postgres_image if STAGING else IMAGE
    image = docker('image', 'inspect', image_ref, '--format', '{{.Id}}', stage='Yerel PostgreSQL imajı').decode().strip()
    require(re.fullmatch(r'sha256:[a-f0-9]{64}', image), 'Yerel PostgreSQL imaj kimliği doğrulanamadı.')
    production = getattr(STAGING, 'production', False)
    spec = specs(tenant, finance='finance-password' in files)
    operator = {'operator': spec.pop('operator')} if production and not tenant_only else None
    if tenant_only:
        require(production and tenant.int and (replay is None or callable(replay)),
                'Tek tenant kapsamı production yedek provası gerektirir.')
        spec = {'tenant': spec['tenant']}
    source_clusters = list(manifest['clusters'].values())
    with ExitStack() as stack:
        container, run, cluster = stack.enter_context(restore_target(image, source_clusters))
        result = restore_cluster(container, run, image, spec, manifest, files, replay)
        if operator:
            identity, identity_run, _ = stack.enter_context(restore_target(image, [*source_clusters, cluster]))
            result.update(restore_cluster(identity, identity_run, image, operator, manifest, files, replay))
        previous = time.monotonic()
        keys = key_proof(PRIVATE, tenant, files, manifest['keyProof'])
        expected_keys = {'panel': True, 'operator': True, 'crossScope': True}
        if tenant.int:
            expected_keys.update(tenant=True, wrongTenant=True)
        else:
            expected_keys = {kind: True for kind in ('panel','operator') if json.loads(files[f'{kind}-keys.json'])}
            expected_keys['crossScope'] = len(expected_keys) == 2
        require(keys == expected_keys,
                'Data Protection anahtar sürekliliği doğrulanamadı.')
        key_elapsed = round(time.monotonic() - previous, 3)
    report = {'result': 'verified-quarantined-removed', 'backupId': backup_id, 'run': run, 'tenant': str(tenant),
              'databases': result, 'keyProof': keys, 'keyVerificationSeconds': key_elapsed,
              'restoreTotalSeconds': round(time.monotonic() - started, 3), 'scope': 'local-synthetic'}
    if production:
        report['identitySeparateCluster'] = operator is not None
    if replay is None:
        atomic(report_path, packed(report))
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=('plan', 'newkey', 'backup', 'verify', 'restore', 'report'))
    parser.add_argument('--tenant', type=UUID, required=True)
    parser.add_argument('--key', type=UUID, required=True)
    parser.add_argument('--backup', type=UUID, required=True)
    parser.add_argument('--sources', nargs=3)
    args = parser.parse_args()
    require(os.name == 'nt' and os.environ.get('FIRMA_MT08A_LOCAL') == '1',
            'MT08A doğrulanmış yerel PowerShell girişinden çalıştırılmalı.')
    no_links(PRIVATE)
    backup_id = args.backup.hex if args.backup.hex != ZERO else uuid4().hex
    key_id = args.key.hex
    if args.action == 'newkey' and key_id == ZERO:
        key_id = uuid4().hex
    key = PRIVATE / 'keys' / f'{key_id}.key'
    if args.action == 'newkey':
        atomic(key, os.urandom(32))
        result = {'keyId': key_id}
    elif args.action in ('plan', 'backup'):
        require(args.tenant.hex != ZERO and args.sources and
                len(set(args.sources)) == 3 and all(re.fullmatch(r'[a-f0-9]{64}', value) for value in args.sources),
                'Doğrulanmış yerel kaynak container kimlikleri gerekli.')
        result = source_backup(args, args.tenant, backup_id, key)
    elif args.action == 'report':
        result = json.loads(secret_bytes(PRIVATE / 'reports' / f'{backup_id}.json', LIMIT))
    else:
        require(args.tenant.hex != ZERO and args.backup.hex != ZERO and key_id != ZERO, 'Beklenen yedek ve tenant kimliği gerekli.')
        manifest, files = read_bundle(args.tenant, backup_id, key)
        result = (restore_bundle(args.tenant, manifest, files) if args.action == 'restore' else
                  {'result': 'integrity-verified', 'backupId': backup_id, 'tenant': str(args.tenant),
                   'databases': sorted(manifest['sources']), 'commit': manifest['commit'], 'tree': manifest['tree']})
    print(packed(result).decode())


if __name__ == '__main__':
    try:
        main()
    except RuntimeError as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, KeyError, zipfile.BadZipFile, tarfile.TarError):
        sys.exit('MT08A dosya, paket veya katalog biçimi doğrulanamadı.')
