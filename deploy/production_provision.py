"""Operate an approved MT09-B installation from the verified production administration host."""
import json
import os
import re
import secrets
import sys
from types import SimpleNamespace
from uuid import UUID

import mt08a_backup as backup
import mt08b_migration as reviewed
import production_finance
from mt08a_backup import lit, packed, require, sha
from staging_provision import CONTROL, database, owned_private_directory, pending_file


def load(stage, tenant, operation):
    container = stage.containers['tenant']
    return json.loads(backup.one(container, CONTROL, f'''
SELECT json_build_object('id',i."Id",'slug',i."Code",'name',i."DisplayName",'status',i."Status",'db',i."DatabaseName",
 'revision',i."RoutingRevision",'version',i."Version",'schema',i."ObservedSchemaVersion",'server',i."ServerId",
 'reference',i."RuntimeSecretReference",'endpoint',s."PostgresEndpointReference",'enabled',s."EnabledForProvisioning",
 'domain',i."Domain",'billing',i."SubscriptionTargetId",'mode',i."RoutingMode",'events',ARRAY(
    SELECT json_build_array(a."Outcome",a."OperatorId") FROM control."OperationAuditLogs" a
    WHERE a."InstallationId"=i."Id" AND a."Operation" IN ('MT09BRequest','MT09BProgress')
      AND a."CorrelationId"='{operation}' ORDER BY a."OccurredAt",a."Id"))
FROM control."Installations" i JOIN control."Servers" s ON s."Id"=i."ServerId" WHERE i."Id"='{tenant}';
'''))


def event(state, outcome):
    values = [actor for name, actor in state['events'] if name == outcome]
    require(len(set(values)) <= 1, 'Onboarding actor uyuşmuyor.')
    return values[0] if values else None


def prepared_actor(state):
    chain = state['events']
    actors = [[actor for name, actor in chain if name == outcome]
              for outcome in ('Provision', 'Started', 'Prepared')]
    require(actors[0] and actors[0][0] and actors == [actors[0]] * 3 and len(actors[0]) == 1,
            'Tekil ve aynı Operatöre bağlı hazırlık kanıtı gerekli.')
    progress_events = [name for name, _ in chain if name in ('Provision', 'Started', 'Prepared', 'NeedsReview')]
    require(progress_events[:2] == ['Provision', 'Started'] and progress_events[-1] == 'Prepared',
            'Tamamlanmamış veya inceleme bekleyen provisioning işlemi.')
    return actors[0][0]


def verify_prepared_revision(state, actor, source, target):
    if source == target:
        return
    require(isinstance(source, str) and re.fullmatch(r'[a-f0-9]{40}', source) and
            prepared_actor(state) == actor and reviewed.git('merge-base', source, target).decode().strip() == source,
            'Kurulum revision değişikliği doğrulanamadı.')
    require(all(backup.migration_contract(kind, source) == backup.migration_contract(kind, target)
                for kind in ('tenant', 'platform', 'operator')) and
            not reviewed.git('diff', '--name-only', source, target, '--',
                             'deploy/operator-control', 'deploy/app-user-grants.sql'),
            'Hazırlık sonrası release şema veya rol sözleşmesini değiştirmiş.')


def read_intent(stage, tenant, operation, state, actor, *, allow_forward=False):
    path = stage.root / 'operations' / f'{operation}.json'
    saved = json.loads(stage.read(path, 8192))
    expected = dict(TenantId=str(tenant), OperationId=str(operation), actor=actor,
                    server=stage.server_id, cluster=stage.clusters['tenant'], slug=state['slug'], name=state['name'])
    require(all(saved.get(key) == value for key, value in expected.items()),
            'Kurulum işlemi farklı kimliğe veya hedefe bağlı.')
    source = saved.get('revision')
    require(source == stage.revision or allow_forward, 'Provisioning hazırlığı aynı revision ile sürdürülmeli.')
    verify_prepared_revision(state, actor, source, stage.revision)
    return saved


def runtime_credential(tenant, db, saved):
    return dict(TenantId=str(tenant), Database=db, Role=f'mt07_runtime_{tenant.hex}',
                EndpointReference='mt-production', Password=saved['password'])


def require_operator(stage, actor):
    require(actor and backup.one(stage.containers['identity'], 'firma_randevu_mt_operator', f'''
SELECT EXISTS (SELECT FROM public."AspNetUsers" u
 JOIN public."AspNetUserRoles" ur ON ur."UserId"=u."Id"
 JOIN public."AspNetRoles" r ON r."Id"=ur."RoleId" WHERE u."Id"={lit(actor)}::uuid
 AND u."EmailConfirmed" AND u."TwoFactorEnabled" AND u."PasswordHash" IS NOT NULL
 AND (NOT u."LockoutEnabled" OR u."LockoutEnd" IS NULL OR u."LockoutEnd" <= now())
 AND r."NormalizedName"='OPERATOR');''') == 't', 'Kurulum onayı etkin ve MFA doğrulanmış Operatör hesabı gerektirir.')


def progress(args, kind, actor, *, proof=None):
    name, outcome = ('MT07Provision', 'Verified') if proof else ('MT09BProgress', kind)
    return f'''INSERT INTO control."OperationAuditLogs"
        ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId","ProofRevision")
        VALUES (gen_random_uuid(),'{actor}','{args.tenant}','{name}','{outcome}',clock_timestamp(),'{args.operation}',{proof or 'NULL'});'''


def transition(stage, args, state, status, outcome, actor, *, schema=None, ready_proof=False):
    db, reference = backup.specs(args.tenant)['tenant'][0], f'mt07-{args.tenant.hex}'
    revision = state['revision'] + (status != state['status'])
    version = state['version']
    sql = f'''
BEGIN;
SET LOCAL ROLE operator_control_owner;
SELECT pg_advisory_xact_lock(70407,1);
DO $onboarding$ BEGIN
 UPDATE control."Installations" SET "Status"='{status}', "RoutingMode"='CentralPath', "DatabaseName"='{db}',
   "RuntimeSecretReference"='{reference}', "Version"=gen_random_uuid(), "RoutingRevision"={revision},
   "ObservedSchemaVersion"={lit(schema) if schema else 'NULL'}, "UpdatedAt"=clock_timestamp()
 WHERE "Id"='{args.tenant}' AND "Version"='{version}' AND "Status"='{state['status']}'
   AND "RoutingRevision"={state['revision']};
 IF NOT FOUND THEN RAISE EXCEPTION 'Onboarding CAS failed'; END IF;
END $onboarding$;
{progress(args, outcome, actor)}
{progress(args, outcome, actor, proof=revision) if ready_proof else ''}
COMMIT;'''
    backup.sql(stage.containers['tenant'], CONTROL, sql, write=True)
    return load(stage, args.tenant, args.operation)


def component(stage, action, args, state, email, **payload):
    stage.docker('exec', '-i', '-e', 'FIRMA_MT09B_OPERATIONS=1', stage.containers['app'], 'dotnet', 'Server.dll', 'mt09b-owner',
                 data=packed(dict(Id=str(args.tenant), OperationId=str(args.operation), Slug=state['slug'], Name=state['name'],
                                  Email=email, Action=action, **payload)) + b'\n', stage='Üretim Owner teslimi', timeout=55)


def read_digest():
    require(not sys.stdin.isatty(), 'Yalnız Owner doğrulama kodu gizli stdin üzerinden alınır.')
    digest = sys.stdin.readline(66).strip()
    require(re.fullmatch(r'[0-9A-F]{64}', digest) and not sys.stdin.read(1), 'Owner doğrulama kodu geçersiz.')
    return digest


def recover(stage, args):
    require(args.tenant.int and args.approval.int and args.verified_recipient and not sys.stdin.isatty(),
            'Açık tenant, Operatör kurtarma onayı ve bağımsız kimlik/e-posta doğrulaması gerekli.')
    container = stage.containers['tenant']
    spec = backup.specs(args.tenant, finance=True)
    backup.metadata(container, 'platform', spec['platform'], None, backup.migration_contract('platform'))
    bound = json.loads(backup.one(container, CONTROL, f'''
SELECT json_build_object('operation',t."ProvisioningOperation",'actor',a."OperatorId",'revision',i."RoutingRevision",
   'slug',i."Code",'name',i."DisplayName")
FROM control."OwnerAccessTargets" t JOIN control."Installations" i ON i."Id"=t."TenantId"
JOIN control."OwnerRecoveryApprovals" a ON a."InstallationId"=i."Id"
WHERE t."TenantId"='{args.tenant}' AND t."Recovery" AND i."ServerId"='{stage.server_id}'
  AND a."CorrelationId"='{args.approval.hex}'||replace(i."Version"::text,'-','')
  AND ({'true' if args.revoke else '''a."OccurredAt" BETWEEN now()-interval '20 minutes' AND now()'''});'''))
    require_operator(stage, bound['actor'])
    email = sys.stdin.readline(256).strip()
    require(email and len(email) <= 254 and re.fullmatch(r'[^\s@]+@[^\s@]+\.[^\s@]+', email) and
            (not stage.test_hosts or email.lower().endswith('.test')), 'Bağımsız doğrulanan Owner adresi gerekli.')
    backup.metadata(container, 'tenant', spec['tenant'], bound['operation'], backup.migration_contract('tenant'))
    backup.access_rights(container, 'tenant', spec['tenant'][0], spec['tenant'][2])
    component(stage, 'revoke-recovery' if args.revoke else 'recover',
              SimpleNamespace(tenant=args.tenant, operation=UUID(bound['operation'])), bound, email,
              Digest=None if args.revoke else read_digest(), ApprovalId=str(args.approval),
              OperatorId=bound['actor'], Revision=bound['revision'])
    return dict(tenant=str(args.tenant), approval=str(args.approval), revoked=args.revoke)


def install(stage, args, state, spec, credential, history, package, grants):
    container = stage.containers['tenant']
    db, owner, *_ = spec
    migrator = database(container, args, spec, credential)
    runtime = credential['Role']
    installed = backup.sql(container, db, f'''
SET ROLE {owner};
SELECT to_regclass('public."__EFMigrationsHistory"') IS NOT NULL AS has_history
\\gset
\\if :has_history
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";
\\endif
''', role=migrator)
    require(installed == history[:len(installed)], 'Provisioning migration zinciri uyuşmuyor.')
    scoped_grants = re.sub(r'\bapp_user\b', runtime, grants.decode())
    backup.sql(container, db, f'''
SET ROLE {owner};
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO {runtime};
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
{package['Sql']}
BEGIN;
{scoped_grants}
UPDATE "BusinessProfiles" SET "Name"={lit(state['name'])} WHERE "Id"=1 AND "Name"='';
COMMIT;''', write=True, role=migrator)


def execute(stage, args):
    require(args.tenant.int and args.operation.int, 'Açık TenantId ve OperationId gerekli.')
    container = stage.containers['tenant']
    spec = backup.specs(args.tenant)
    backup.metadata(container, 'platform', spec['platform'], None, backup.migration_contract('platform'))
    state = load(stage, args.tenant, args.operation)
    actor = event(state, 'Provision')
    require(actor and state['server'] == stage.server_id and state['endpoint'] == 'mt-production' and state['enabled'] and
            not state['domain'] and not state['billing'], 'Operatör onayı veya production yerleşimi uyuşmuyor.')
    require_operator(stage, actor)
    require(state['status'] in ('Draft', 'Provisioning', 'ReadyForActivation', 'Active'), 'Kurulum durumu kapalı.')
    intent_path = stage.root / 'operations' / f'{args.operation}.json'
    history = backup.migration_contract('tenant')
    platform = backup.migration_contract('platform')
    db = spec['tenant'][0]
    if not intent_path.exists():
        require(args.step == 'prepare' and state['status'] == 'Draft', 'Yeni provisioning taslak ve onay gerektirir.')
        require(backup.one(container, 'postgres', f'''SELECT NOT EXISTS (SELECT FROM pg_database WHERE datname='{db}')
          AND NOT EXISTS (SELECT FROM pg_roles WHERE rolname IN ({','.join(map(lit,spec['tenant'][2]))}));''') == 't',
                'Tenant DB veya rol zaten mevcut.')
        email = args.owner_email
        require(email and len(email) <= 254 and re.fullmatch(r'[^\s@]+@[^\s@]+\.[^\s@]+', email) and
                (not stage.test_hosts or email.lower().endswith('.test')), 'Doğrulanmış Owner adresi gerekli.')
        backup.atomic(intent_path, packed(dict(TenantId=str(args.tenant), OperationId=str(args.operation),
            email=email, actor=actor, revision=stage.revision, server=stage.server_id, cluster=stage.clusters['tenant'],
            slug=state['slug'], name=state['name'], password=secrets.token_hex(32))))
    saved = read_intent(stage, args.tenant, args.operation, state, actor, allow_forward=args.step != 'prepare')
    require(not args.owner_email or args.owner_email == saved['email'], 'Owner adresi kurulum işlemiyle uyuşmuyor.')
    email = saved['email']
    credential = runtime_credential(args.tenant, db, saved)
    raw = packed(credential)
    backup.credential(raw, args.tenant, db)
    live = backup.tenant_credential_path(args.tenant)

    if args.step == 'prepare' and state['status'] in ('Draft', 'Provisioning') and not event(state, 'Prepared'):
        package = stage.package('stg01-package')
        program = package['Sql'].encode()
        grants = reviewed.reviewed_bytes('deploy/app-user-grants.sql')
        require(package['Migrations'] == history and
                package['PlatformMigrations'] + [package['ProductPlatformMigration']] == platform and
                package['Sha256'].lower() == sha(program) and not re.search(rb'(?m)^\s*\\', program) and
                json.loads(reviewed.git('show', 'HEAD:deploy/release-migrations.json'))[history[-1]]['grants'] == sha(grants),
                'İncelenmiş production migration veya grant paketi uyuşmuyor.')
        if state['status'] == 'Draft':
            state = transition(stage, args, state, 'Provisioning', 'Started', actor)
        require(event(state, 'Started') == actor, 'Kurulumun başlangıç kaydı bu işlemle eşleşmiyor.')
        try:
            install(stage, args, state, backup.specs(args.tenant, finance=True)['tenant'], credential, history, package, grants)
            stage.runtime_proof(container, args.tenant, db, credential)
            owned_private_directory(stage, stage.app_keys / 'tenants' / args.tenant.hex)
            pending = stage.app_config / 'pending' / live.name
            if not live.exists():
                pending_file(stage, pending, raw)
                os.rename(pending, live)
            require(stage.read(live, 8192) == raw, 'Production runtime credential uyuşmuyor.')
            component(stage, 'prepare', args, state, email)
            production_finance.install(stage, args.tenant, args.operation)
        except (RuntimeError, OSError):
            if not event(state, 'NeedsReview'):
                transition(stage, args, state, 'Provisioning', 'NeedsReview', actor)
            raise
        state = transition(stage, args, state, 'Provisioning', 'Prepared', actor, schema=history[-1])

    require(state['status'] in ('Provisioning', 'Active') and state['schema'] == history[-1] and
            state['mode'] == 'CentralPath' and state['db'] == db and event(state, 'Prepared') == actor and
            stage.read(live, 8192) == raw, 'Tamamlanmış ve doğrulanmış kurulum gerekli.')
    finance = (stage.root / 'operator-config' / f'finance-{args.tenant.hex}').exists()
    tenant_spec = backup.specs(args.tenant, finance=finance)['tenant']
    backup.metadata(container, 'tenant', tenant_spec, str(args.operation), history)
    backup.access_rights(container, 'tenant', db, tenant_spec[2])
    stage.runtime_proof(container, args.tenant, db, credential)

    if args.step in ('issue-owner', 'renew-owner', 'revoke-owner', 'confirm-owner'):
        require(state['status'] == 'Provisioning', 'Owner teslimi yalnız hazırlığı tamamlanmış işletmede mümkündür.')
        if args.step == 'confirm-owner':
            component(stage, 'verify', args, state, email)
            if not event(state, 'OwnerReady'):
                require(event(state, 'OwnerIssued') == actor, 'Owner teslim kaydı bulunamadı.')
                state = transition(stage, args, state, state['status'], 'OwnerReady', actor, schema=history[-1])
        else:
            require(args.verified_recipient and args.approval and args.approval.int and not event(state, 'OwnerReady'),
                    'Bağımsız kimlik ve e-posta doğrulaması ile tekil onay kimliği gerekli.')
            action = {'issue-owner': 'issue', 'renew-owner': 'renew', 'revoke-owner': 'revoke-initial'}[args.step]
            digest = None if action == 'revoke-initial' else read_digest()
            component(stage, action, args, state, email, Digest=digest, ApprovalId=str(args.approval), OperatorId=actor)
            if not event(state, 'OwnerIssued') and action != 'revoke-initial':
                state = transition(stage, args, state, state['status'], 'OwnerIssued', actor, schema=history[-1])
    if args.step == 'activate':
        approved = event(state, 'Activate')
        require(approved and event(state, 'OwnerReady'), 'Açık Operatör aktivasyonu ve Owner teslimi gerekli.')
        require_operator(stage, approved)
        component(stage, 'verify', args, state, email)
        if state['status'] == 'Provisioning':
            state = transition(stage, args, state, 'Active', 'Activated', approved, schema=history[-1], ready_proof=True)
        require(event(state, 'Activated') == approved, 'Aktivasyon işlem kaydı uyuşmuyor.')
        require(backup.one(container, CONTROL, f'''SELECT "ProvisioningOperation" FROM control."ProductRoutingTargets"
                         WHERE "TenantId"='{args.tenant}';''') == str(args.operation), 'Aktif routing kanıtı uyuşmuyor.')
    status = 'ReadyForActivation' if state['status'] == 'Provisioning' else state['status']
    return dict(tenant=str(args.tenant), operation=str(args.operation), status=status, routingRevision=state['revision'])
