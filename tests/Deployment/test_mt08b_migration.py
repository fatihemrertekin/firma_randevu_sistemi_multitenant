from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import sys
import time
from types import SimpleNamespace
import unittest
from unittest.mock import patch
from uuid import UUID

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import mt08b_migration as migration
import mt12c_release as release


def cut_apply(container, tenant, operation, key, mode):
    """Operate only on the MT07 test fixture checked against its audit and operation-bound backup."""
    state = migration.control_state(container, tenant, operation)
    fixture = state['slug'].removeprefix('mt07-test-')
    assert fixture == UUID(state['provision']).hex and state['status'] == 'Maintenance'
    current = migration.load(operation, 'drained')['state']
    binding = migration.load(operation, 'binding')
    assert current == state and binding['tenant'] == str(tenant)
    assert binding['operation'] == str(operation) and binding['keyId'] == str(key)
    database = state['db']
    manifest, script, grants = migration.migration_package()
    intent = migration.load(operation, 'intent')
    proof = migration.load(operation, 'proved')
    assert intent['cluster'] == migration.backup.cluster_identity(container)
    migration.identity(container, tenant, state, manifest['source'])
    migration.wait_drained(container, tenant, database)
    main_sql = migration.sql
    args = type('Args', (), {'tenant': tenant, 'key': key, 'operation': operation})

    def intercepted(target, db, query, **options):
        if db != database or not options.get('role', '').startswith('mt07_migrator_'):
            return main_sql(target, db, query, **options)
        if mode == 'ack':
            main_sql(target, db, query, **options)
            raise RuntimeError('fixture lost commit acknowledgement')
        # Inject a bounded pause after executing the reviewed DDL and checks, before COMMIT.
        application = f'mt08b-test-{operation.hex}'
        paused = f"SET application_name='{application}';\n" + query
        paused = paused.removesuffix('COMMIT;\n') + 'SELECT pg_sleep(25);\nCOMMIT;\n'
        with ThreadPoolExecutor(max_workers=1) as executor:
            task = executor.submit(main_sql, target, db, paused, **options)
            deadline = time.monotonic() + 15
            while not task.done() and time.monotonic() < deadline:
                pid = main_sql(container, db, f"""
SELECT coalesce(max(pid),0) FROM pg_stat_activity WHERE datname=current_database()
 AND application_name='{application}' AND usename='mt07_migrator_{tenant.hex}' AND wait_event='PgSleep';
""")[0]
                if int(pid):
                    assert main_sql(container, db, f'SELECT pg_terminate_backend({int(pid)});', write=True) == ['t']
                    try:
                        task.result(timeout=8)
                    except RuntimeError:
                        raise RuntimeError('fixture interrupted migration transaction') from None
                    raise AssertionError('Interrupted migration returned success')
                time.sleep(.15)
        raise AssertionError('Migration commit boundary was not reached')

    with patch.object(migration, 'sql', side_effect=intercepted):
        try:
            migration.apply(args, manifest, script, grants, container, intent, {'state': state})
        except RuntimeError as error:
            assert str(error).startswith('fixture '), str(error)
        else:
            raise AssertionError('Expected interruption was not reported')
    assert migration.load(operation, 'applied') is None
    db_history = main_sql(container, database, migration.HISTORY)
    if mode == 'interrupt':
        assert db_history == manifest['source']
        assert migration.backup.fingerprint(container, 'tenant', database) == proof['sourceProof']
    else:
        assert db_history == manifest['target']
        assert migration.backup.fingerprint(container, 'tenant', database) == proof['target']
    assert migration.control_state(container, tenant, operation) == state
    print(mode + ' verified')


class MigrationAdmissionTests(unittest.TestCase):
    def test_reviewed_prefix_requires_booking_abuse_as_the_next_migration(self):
        revision, tree = 'a' * 40, 'b' * 40
        source, grants = b'migration-partial', b'reviewed grants'
        sql = 'SELECT 1;'
        chain = ['20261120005532_StaffAppointmentMoveAudit', migration.SOURCE, migration.TARGET]
        platform = ['20261127161141_CentralTenantRoutes']
        review = {migration.TARGET: {'mode': 'maintenance', 'source': migration.sha(source * 2),
                                     'sql': migration.sha(sql.encode()), 'grants': migration.sha(grants)}}
        compiled = {'Revision': revision, 'Migrations': chain, 'PlatformMigrations': platform,
                    'Ef': '10.0.16', 'Sql': sql}
        with patch.object(migration, 'git', side_effect=[f'{revision}\n{tree}\n'.encode(), b'', json.dumps(review).encode()]), \
             patch.object(migration, 'reviewed_bytes', side_effect=[grants, source, source, b'reviewed ACL']), \
             patch.object(migration.backup, 'binary', return_value=json.dumps(compiled).encode()), \
             patch.object(migration.backup, 'migration_contract', side_effect=[chain, platform]), \
             patch.dict(migration.os.environ):
            package, _, _ = migration.migration_package()
        self.assertEqual(package['source'], chain[:-1])
        self.assertEqual(package['target'], chain)

        compiled['Migrations'] = chain[:-1]
        with patch.object(migration, 'git', side_effect=[f'{revision}\n{tree}\n'.encode(), b'']), \
             patch.object(migration.backup, 'binary', return_value=json.dumps(compiled).encode()), \
             patch.object(migration.backup, 'migration_contract', side_effect=[chain, platform]), \
             patch.dict(migration.os.environ):
            with self.assertRaisesRegex(RuntimeError, 'migration zinciri uyuşmuyor'):
                migration.migration_package()

    def test_central_package_rejects_different_compiled_sql(self):
        source, target, tree = 'a'*40, 'b'*40, 'c'*40
        chain = [migration.SOURCE, migration.TARGET]
        sql = 'SELECT 1;'
        grants, change = b'reviewed grants', b'reviewed C#'
        review = {chain[-1]: dict(mode='maintenance', source=migration.sha(change*2),
                                  sql=migration.sha(sql.encode()), grants=migration.sha(grants))}
        identity = SimpleNamespace(source=source, target=target, previous=['app-a', 'operator-a'],
                                   images=['app-b', 'operator-b'])
        platform = ['platform-start']
        fixture = SimpleNamespace(engine=lambda *_, **__: json.dumps(dict(Revision=target, Migrations=chain,
            PlatformMigrations=platform, Ef='10.0.12', Steps=[dict(Id=chain[-1], Sql='SELECT 2;')])).encode())

        def git(operation, *_):
            return {'rev-parse': target.encode(), 'merge-base': source.encode()}.get(operation, b'')

        def migrations(kind, revision):
            return [] if kind == 'operator' else platform if kind == 'platform' else chain[:1] if revision == source else chain

        def tracked(path):
            if path == 'deploy/release-migrations.json':
                return json.dumps(review).encode()
            return change if path.endswith('.cs') else grants

        with patch.object(release, 'revision_tree', return_value=tree), \
             patch.object(release, 'image', side_effect=lambda _, digest, rev: dict(digest=digest, revision=rev)), \
             patch.object(migration, 'git', side_effect=git), patch.object(migration, 'reviewed_bytes', side_effect=tracked), \
             patch.object(migration.backup, 'migration_contract', side_effect=migrations):
            with self.assertRaisesRegex(RuntimeError, 'SQL veya grant hash'):
                release.package(fixture, identity)

    def test_modified_generated_sql_cannot_enter_a_reviewed_package(self):
        revision, tree = 'a' * 40, 'b' * 40
        source, grants = b'migration-partial', b'reviewed grants'
        chain = [migration.SOURCE, migration.TARGET]
        platform = ['20261127161141_CentralTenantRoutes']
        decision = {migration.TARGET: {'mode': 'maintenance', 'source': migration.sha(source * 2),
                                        'sql': migration.sha(b'reviewed'), 'grants': migration.sha(grants)}}
        package = {'Revision': revision, 'Migrations': chain, 'PlatformMigrations': platform,
                   'Ef': '10.0.12', 'Sql': 'modified'}
        with patch.object(migration, 'git', side_effect=[f'{revision}\n{tree}\n'.encode(), b'', json.dumps(decision).encode()]), \
             patch.object(migration, 'reviewed_bytes', side_effect=[grants, source, source]), \
             patch.object(migration.backup, 'binary', return_value=json.dumps(package).encode()), \
             patch.object(migration.backup, 'migration_contract', side_effect=[chain, platform]), \
             patch.dict(migration.os.environ):
            with self.assertRaisesRegex(RuntimeError, 'checksum'):
                migration.migration_package()

    def test_maintenance_requires_exact_version_and_routing_revision(self):
        current = {'status': 'Maintenance', 'revision': 11, 'version': 'current'}
        with patch.object(migration, 'control_state', return_value=current), \
             patch.object(migration, 'role_limit', return_value=0):
            self.assertEqual(migration.require_maintenance('local', None, None, {'state': current}), current)
            for updated in ({**current, 'version': 'stale'}, {**current, 'revision': 10}):
                with self.assertRaisesRegex(RuntimeError, 'RoutingRevision'):
                    migration.require_maintenance('local', None, None, {'state': updated})

    def test_maintenance_rejects_open_runtime_admission(self):
        current = {'status': 'Maintenance'}
        with patch.object(migration, 'control_state', return_value=current), \
             patch.object(migration, 'role_limit', return_value=-1):
            with self.assertRaisesRegex(RuntimeError, 'bakım kapısı'):
                migration.require_maintenance('local', None, None, {'state': current})

    def test_failed_previous_operation_stops_next_wave(self):
        with patch.object(migration, 'one', return_value='f'), self.assertRaisesRegex(RuntimeError, 'dalga'):
            migration.no_other_operation('local', UUID(int=1), UUID(int=2), UUID(int=3))

    def test_missing_proof_stops_before_ddl(self):
        args = type('Args', (), {'tenant': UUID(int=1), 'operation': UUID(int=2)})
        with patch.object(migration, 'require_maintenance'), patch.object(migration, 'load', return_value=None), \
             patch.object(migration, 'apply_sql', side_effect=AssertionError('no proof reached DDL')):
            with self.assertRaisesRegex(RuntimeError, 'izole prova'):
                migration.apply(args, {}, '', '', 'local', {}, {})

    def test_production_http_is_checked_after_finalized_proof_and_failure_closes_admission(self):
        args = SimpleNamespace(tenant=UUID(int=1), operation=UUID(int=2), port=443)
        state = dict(status='Maintenance', revision=7, schema='after', slug='synthetic', db='synthetic',
                     id=str(args.tenant), server='test', endpoint='test', secret='test', provision='test',
                     events=['Maintenance', 'SchemaVerified'])
        drained = {'state': dict(state, revision=6, schema='before', events=['Maintenance'])}
        manifest = dict(format='mt12c-release-1', targetCommit='target', targetLast='after')

        def transition(_container, previous, _operation, status, schema, event):
            self.assertEqual(previous, state)
            state.update(status=status, schema=schema, revision=state['revision']+1,
                         events=[*state['events'], event])

        def ready(_port, path, **_kwargs):
            if path != '/health/ready':
                self.assertEqual(state['events'][-1], 'Finalized')
                raise RuntimeError('HTTPS denied')

        initial = dict(original=dict(status='Active'), credentialSha='credential')
        with patch.object(migration, 'load', side_effect=lambda _, key: None if key == 'finalized' else True), \
             patch.object(migration, 'control_state', side_effect=lambda *_: state.copy()), \
             patch.object(migration, 'verify_applied'), patch.object(migration, 'routing_proof'), \
             patch.object(migration, 'transition', side_effect=transition), \
             patch.object(migration, 'running_release', side_effect=ready), \
             patch.object(migration, 'credential_file', return_value=({}, 'credential')), \
             patch.object(migration, 'role_limit', side_effect=lambda *_: 0 if state['status']=='Maintenance' else -1), \
             patch.object(migration.backup, 'runtime_proof'), patch.object(migration, 'save') as save:
            with self.assertRaisesRegex(RuntimeError, 'HTTPS denied'):
                migration.finalize(args, manifest, 'synthetic', initial, drained, state.copy())
            self.assertEqual(state['events'], ['Maintenance', 'SchemaVerified', 'Activated', 'Finalized', 'HttpBlocked'])
            self.assertEqual(state['status'], 'Maintenance')
            with self.assertRaisesRegex(RuntimeError, 'işlem inceleme gerektiriyor'):
                migration.finalize(args, manifest, 'synthetic', initial, drained, state.copy())
            save.assert_not_called()

    def test_stale_success_cannot_authorize_another_operation_backup(self):
        key = UUID(int=4)
        args = SimpleNamespace(tenant=UUID(int=1), key=key)
        binding = {'keyId': str(key), 'backupId': UUID(int=3).hex, 'operation': str(UUID(int=2))}
        stale = {'binding': {**binding, 'operation': str(UUID(int=8))}, 'encryptedSha': migration.sha(b'ciphertext')}
        with patch.object(migration.backup, 'secret_bytes', return_value=b'ciphertext'), \
             patch.object(migration.backup, 'read_bundle', side_effect=AssertionError('Stale report reached decryption')):
            with self.assertRaisesRegex(RuntimeError, 'işlem bağı'):
                migration.read_proof(args, binding, stale)

    def test_changed_ciphertext_is_rejected_before_replay(self):
        key = UUID(int=4)
        args = SimpleNamespace(tenant=UUID(int=1), key=key)
        binding = {'keyId': str(key), 'backupId': UUID(int=3).hex}
        proof = {'binding': binding, 'encryptedSha': migration.sha(b'original')}
        with patch.object(migration.backup, 'secret_bytes', return_value=b'changed'), \
             patch.object(migration.backup, 'read_bundle', side_effect=AssertionError('Changed backup reached replay')):
            with self.assertRaisesRegex(RuntimeError, 'checksum'):
                migration.read_proof(args, binding, proof)

    def test_wrong_cluster_is_rejected_before_maintenance(self):
        operation, tenant = UUID(int=1), UUID(int=2)
        args = SimpleNamespace(tenant=tenant, operation=operation, action='resume',
                               sources=[digit * 64 for digit in 'abc'])
        record = {'operation': str(operation), 'tenant': str(tenant), 'packageSha': 'sha', 'cluster': 'other'}
        with patch.object(migration.backup, 'check_tools'), patch.object(migration.backup, 'endpoint_address'), \
             patch.object(migration.backup, 'cluster_identity', return_value='expected'), \
             patch.object(migration, 'migration_package', return_value=({'packageSha': 'sha'}, '', '')), \
             patch.object(migration, 'control_state'), patch.object(migration, 'load', side_effect=[record, None]), \
             patch.object(migration, 'prepare', side_effect=AssertionError('Wrong cluster reached Prepare')):
            with self.assertRaisesRegex(RuntimeError, 'farklı tenant, PostgreSQL'):
                migration.execute(args)


if __name__ == '__main__':
    if len(sys.argv) == 7 and sys.argv[1] == '--cut-local':
        sys.exit('Eski MT08B kesinti kabulü için doğrulanmış geçici hedef bağdaştırıcısı gerekli.')
    else:
        unittest.main()
