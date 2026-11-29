"""Test-only handshake for MT08B HTTP admission against one disposable MT07 tenant."""
from pathlib import Path
import re
import sys
from uuid import UUID

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import mt08b_migration as migration


def checkpoint(send, expected):
    print(send, flush=True)
    migration.require(sys.stdin.readline().strip() == expected, 'Beklenmeyen HTTP kabul sinyali.')


def run(container, tenant, slug, operation):
    require = migration.require
    backup = migration.backup
    require(re.fullmatch(r'[a-f0-9]{64}', container) and tenant.int and operation.int, 'Fixture kimliği geçersiz.')
    backup.check_tools(container)
    backup.endpoint_address(container)
    with migration.management_lease():
        original = migration.control_state(container, tenant, operation)
        require(slug == original['slug'] == f"mt07-test-{UUID(original['provision']).hex}"
                and original['status'] == 'Active' and not original['events']
                and original['schema'] == migration.TARGET, 'Tam uyumlu sentetik fixture gerekli.')
        database = original['db']
        history = backup.migration_contract('tenant')
        require(history[-1] == migration.TARGET, 'HTTP fixture tam migration zinciri uyuşmuyor.')
        migration.identity(container, tenant, original, history)
        before = backup.fingerprint(container, 'tenant', database)
        checkpoint(f"ready {original['revision']}", 'close')
        migration.transition(container, original, operation, 'Maintenance', original['schema'], 'Maintenance')
        require(migration.role_limit(container, tenant) == migration.BLOCKED
                and migration.one(container, database, 'SELECT pg_try_advisory_xact_lock(70808,1);') == 'f',
                'Konuşma sırasında beklenen kapalı runtime ve devam eden HTTP kilidi yok.')
        print('closed', flush=True)
        migration.wait_drained(container, tenant, database)
        drained = migration.control_state(container, tenant, operation)
        require(drained['status'] == 'Maintenance' and drained['revision'] == original['revision'] + 1
                and drained['events'] == ['Maintenance'], 'Drain routing kaydı değişti.')
        require(migration.one(container, database, 'SELECT "Name" FROM public."BusinessProfiles" WHERE "Id"=1;')
                == 'MT08B HTTP committed', 'Tamamlanan yazı kaynakta yok.')
        after = backup.fingerprint(container, 'tenant', database)
        require(after['rows'] != before['rows'] and all(after[name] == before[name] for name in ('ddl', 'counts', 'sequences')),
                'Drain sonrası satır/şema kanıtı uyuşmuyor.')
        checkpoint(f"drained {after['rows']}", 'reopen')
        require(after == backup.fingerprint(container, 'tenant', database), 'Drain sonrası beklenmeyen yazı.')
        migration.transition(container, drained, operation, 'Active', original['schema'], 'Activated')
        active = migration.control_state(container, tenant, operation)
        require(active['status'] == 'Active' and active['revision'] == drained['revision'] + 1
                and migration.role_limit(container, tenant) == migration.ADMITTED,
                'Fixture yalnız yeni RoutingRevision ile açılmalı.')
        checkpoint(f"reopened {active['revision']}", 'verify')
        require(after == backup.fingerprint(container, 'tenant', database), 'Eski veya yeni okuma iş verisi yazdı.')
        require(migration.one(container, database, """
SELECT pg_try_advisory_xact_lock(70808,1) AND NOT EXISTS(
 SELECT FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid()
 AND backend_type='client backend');""") == 't', 'HTTP bağlantısı veya advisory lock kaldı.')
        print('clean', flush=True)


if __name__ == '__main__':
    try:
        run(sys.argv[1], UUID(sys.argv[2]), sys.argv[3], UUID(sys.argv[4]))
    except (RuntimeError, ValueError, OSError, KeyError):
        sys.exit('MT08B HTTP bakım fixture güvenlik sözleşmesi başarısız.')
