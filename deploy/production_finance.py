"""Add a tenant-local subscription role from the verified production administration profile."""
import os
import re
import secrets
from pathlib import Path

import mt08a_backup as backup
from mt08a_backup import lit, require
from staging_provision import CONTROL, pending_file


def install(stage, tenant, operation):
    container = stage.containers['tenant']
    db, owner, *_ = backup.specs(tenant)['tenant']
    name = backup.finance_role(tenant)
    history = backup.migration_contract('tenant')
    metrics = backup.metadata
    target = stage.root / 'operator-config' / f'finance-{tenant.hex}'
    intent = stage.root / 'operations' / f'{operation}-finance.secret'
    existing = backup.one(container, 'postgres', f"SELECT EXISTS(SELECT FROM pg_roles WHERE rolname={lit(name)});") == 't'
    require(target.exists() or not existing or intent.exists(), 'Mali rol kurulum işlemiyle eşleşmiyor.')
    # The base shape must match before granting anything. A committed role is reconciled by its immutable intent.
    metrics(container, 'tenant', backup.specs(tenant, finance=existing)['tenant'], str(operation), history)
    if target.exists():
        password = stage.read(target, 66)
        require(existing, 'Mali credential için beklenen rol bulunamadı.')
    else:
        if not intent.exists():
            backup.atomic(intent, secrets.token_hex(32).encode())
        password = stage.read(intent, 66)
    require(re.fullmatch(rb'[a-f0-9]{64}', password), 'Mali credential biçimi geçersiz.')
    if not existing:
        backup.sql(container, db, f'''
BEGIN;
DO $finance$ BEGIN
 IF NOT pg_try_advisory_xact_lock(70808,1) THEN RAISE EXCEPTION 'Tenant operation still active'; END IF;
END $finance$;
CREATE ROLE {name} LOGIN NOINHERIT PASSWORD '{password.decode()}';
SET LOCAL ROLE {owner};
GRANT CONNECT ON DATABASE {db} TO {name};
GRANT USAGE ON SCHEMA public TO {name};
GRANT SELECT ("MigrationId") ON public."__EFMigrationsHistory" TO {name};
GRANT SELECT, INSERT ON public."SubscriptionPeriods", public."SubscriptionPayments" TO {name};
GRANT UPDATE ("Version") ON public."SubscriptionPeriods" TO {name};
COMMIT;
''', write=True)
    spec = backup.specs(tenant, finance=True)['tenant']
    metrics(container, 'tenant', spec, str(operation), history)
    backup.access_rights(container, 'tenant', db, spec[2])
    stage.verify_tls_role('tenant', db, name, password)
    if not target.exists():
        pending = Path(str(target) + '.pending')
        pending_file(stage, pending, password)
        os.replace(pending, target)
    require(stage.read(target, 66) == password, 'Mali credential yayını doğrulanamadı.')
    intent.unlink(missing_ok=True)


def upgrade(stage, tenant):
    require(tenant.int, 'Açık TenantId gerekli.')
    spec = backup.specs(tenant)
    backup.metadata(stage.containers['tenant'], 'platform', spec['platform'], None)
    route = backup.route(stage.containers['tenant'], tenant, spec)
    require(route['server'] == stage.server_id, 'Mali kurulum sunucu kimliği uyuşmuyor.')
    operation = backup.one(stage.containers['tenant'], CONTROL, f'''
        SELECT "ProvisioningOperation" FROM control."ProductRoutingTargets" WHERE "TenantId" = '{tenant}';
    ''')
    from uuid import UUID
    install(stage, tenant, UUID(operation))
    return {'tenant': str(tenant), 'finance': 'verified'}
