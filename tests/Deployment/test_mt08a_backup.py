from concurrent.futures import ThreadPoolExecutor
import io
import json
from pathlib import Path
import sys
import time
import unittest
from unittest.mock import patch
from uuid import UUID, uuid4
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import mt08a_backup as recovery


class BackupManifestTests(unittest.TestCase):
    def setUp(self):
        self.tenant = uuid4()
        self.backup = uuid4().hex
        spec = recovery.specs(self.tenant)
        db, _, _, _, _, endpoint = spec['tenant']
        self.files = {name: b'PGDMP example' for name in recovery.MEMBERS}
        self.credential = dict(TenantId=str(self.tenant), Database=db, Role=f'mt07_runtime_{self.tenant.hex}',
                               EndpointReference=endpoint, Password='a' * 64)
        self.files['tenant-credential.json'] = recovery.packed(self.credential)
        for kind in ('tenant', 'panel', 'operator'):
            self.files[f'{kind}-keys.json'] = recovery.key_ring({f'key-{uuid4()}.xml': b'<key />'})
        revision = recovery.binary(['git', 'rev-parse', 'HEAD'], stage='Test source commit').decode().strip()
        self.manifest = {
            'format': 'mt08a-1', 'status': 'complete', 'tenant': str(self.tenant),
            'backupId': self.backup, 'postgres': recovery.VERSION, 'commit': revision,
            'sources': {kind: dict(db=entry[0], owner=entry[1], endpoint=entry[-1],
                                   migrations=recovery.migration_contract(kind, revision))
                        for kind, entry in spec.items()},
        }
        self.checksums()

    def checksums(self):
        self.manifest['files'] = {name: {'bytes': len(raw), 'sha256': recovery.sha(raw)}
                                  for name, raw in self.files.items()}

    def read(self, *, include_manifest=True):
        result = io.BytesIO()
        with zipfile.ZipFile(result, 'w') as archive:
            for name, value in self.files.items():
                archive.writestr(name, value)
            if include_manifest:
                archive.writestr('manifest.json', json.dumps(self.manifest))
        # These checks start after successful AES authentication. Nothing can connect to PostgreSQL.
        with patch.object(recovery, 'secret_bytes', return_value=b'encrypted'), \
             patch.object(recovery, 'crypt', return_value=result.getvalue()), \
             patch.object(recovery, 'docker', side_effect=AssertionError('Offline verification called Docker')):
            return recovery.read_bundle(self.tenant, self.backup, Path('mock.key'))

    def test_expected_bundle_passes(self):
        manifest, files = self.read()
        self.assertEqual(manifest, self.manifest)
        self.assertEqual(files, self.files)

    def test_missing_manifest_is_rejected(self):
        with self.assertRaisesRegex(RuntimeError, 'paket üyeleri'):
            self.read(include_manifest=False)

    def test_correctly_encrypted_partial_manifest_is_rejected(self):
        self.manifest['status'] = 'partial'
        with self.assertRaisesRegex(RuntimeError, 'Manifest'):
            self.read()

    def test_member_checksum_mismatch_is_rejected(self):
        self.files['platform.dump'] = b'PGDMP changed'
        with self.assertRaisesRegex(RuntimeError, 'SHA-256'):
            self.read()

    def test_missing_ring_is_rejected(self):
        self.files['tenant-keys.json'] = b'{}'
        self.checksums()
        with self.assertRaisesRegex(RuntimeError, 'Anahtar halkası'):
            self.read()

    def test_other_tenant_credential_is_rejected(self):
        self.credential['TenantId'] = str(uuid4())
        self.files['tenant-credential.json'] = recovery.packed(self.credential)
        self.checksums()
        with self.assertRaisesRegex(RuntimeError, 'Runtime credential'):
            self.read()

    def test_wrong_postgres_version_is_rejected(self):
        self.manifest['postgres'] = '170000'
        with self.assertRaisesRegex(RuntimeError, 'Manifest'):
            self.read()

    def test_incomplete_migration_history_is_rejected(self):
        self.manifest['sources']['tenant']['migrations'].pop()
        with self.assertRaisesRegex(RuntimeError, 'migration'):
            self.read()

    def test_traversal_member_is_rejected_without_extraction(self):
        self.files['../other.key'] = b'x'
        self.checksums()
        with self.assertRaisesRegex(RuntimeError, 'paket üyeleri'):
            self.read()


class RestoreDestinationTests(unittest.TestCase):
    def test_synthetic_ledger_is_fingerprinted_only_as_a_complete_local_set(self):
        base = recovery.TABLES['platform']
        ledger = recovery.CENTRAL_WHATSAPP_TABLES
        with patch.object(recovery, 'STAGING', None):
            recovery.require_fingerprint_tables('platform', base | ledger)
            with self.assertRaisesRegex(RuntimeError, 'tablo sözleşmesi'):
                recovery.require_fingerprint_tables('platform', base | {next(iter(ledger))})
        with patch.object(recovery, 'STAGING', type('Production', (), {'production': True})()):
            with self.assertRaisesRegex(RuntimeError, 'tablo sözleşmesi'):
                recovery.require_fingerprint_tables('platform', base | ledger)

    def test_live_or_unknown_instance_is_rejected_before_any_write(self):
        tenant = uuid4()
        spec = recovery.specs(tenant)['tenant']
        image = 'sha256:' + 'a' * 64
        with patch.object(recovery, 'docker', return_value=b'already-running-source|bridge'), \
             patch.object(recovery, 'sql', side_effect=AssertionError('Wrong target reached SQL')):
            with self.assertRaisesRegex(RuntimeError, 'restore hedefi'):
                recovery.restore_database('source', 'tenant', spec, {}, str(uuid4()), b'', uuid4().hex, image)

    def test_preexisting_database_is_rejected_without_sql_write(self):
        tenant = uuid4()
        spec = recovery.specs(tenant)['tenant']
        with patch.object(recovery, 'verify_container'), patch.object(recovery, 'one', return_value='1'), \
             patch.object(recovery, 'sql', side_effect=AssertionError('Existing DB reached a write')):
            with self.assertRaisesRegex(RuntimeError, 'adı çakışıyor'):
                recovery.restore_database('rehearsal', 'tenant', spec, {}, str(uuid4()), b'', uuid4().hex, 'image')


def interrupted_restore(tenant, backup, key):
    """Opt-in only from the MT07 local fixture. Interrupt the real database backend during archive replay."""
    manifest, files = recovery.read_bundle(tenant, backup.hex, recovery.PRIVATE / 'keys' / f'{key.hex}.key')
    database = manifest['sources']['tenant']['db']
    run_docker = recovery.docker
    label = f'label={recovery.LABEL}'
    initial = run_docker('ps', '-aq', '--filter', label, stage='Restore test envanteri')
    observed = False

    def with_interruption(*args, **kwargs):
        nonlocal observed
        if args[:2] != ('exec', '-i') or args[3] != 'pg_restore':
            return run_docker(*args, **kwargs)
        container = args[2]
        if args[args.index('--dbname') + 1] != database:
            raise AssertionError('Beklenmeyen kesinti hedefi.')
        recovery.sql(container, database, """
CREATE FUNCTION public.mt08a_test_wait() RETURNS event_trigger LANGUAGE plpgsql AS $$
BEGIN PERFORM pg_sleep(30); END $$;
CREATE EVENT TRIGGER mt08a_test_wait ON ddl_command_end WHEN TAG IN ('CREATE TABLE')
EXECUTE FUNCTION public.mt08a_test_wait();
""", write=True)
        with ThreadPoolExecutor(max_workers=1) as executor:
            task = executor.submit(run_docker, *args, **kwargs)
            deadline = time.monotonic() + 12
            while not task.done() and time.monotonic() < deadline:
                blocked = recovery.one(container, database, """
SELECT coalesce(max(pid),0) FROM pg_stat_activity
WHERE datname=current_database() AND application_name='pg_restore' AND wait_event='PgSleep';
""")
                if int(blocked) > 0:
                    terminated = recovery.sql(container, database, f'SELECT pg_terminate_backend({int(blocked)});', write=True)
                    if terminated != ['t']:
                        raise AssertionError('pg_restore backend kesilemedi.')
                    observed = True
                    break
                time.sleep(.15)
            try:
                task.result(timeout=15)
            except RuntimeError:
                if not observed or recovery.one(container, database, """
SELECT count(*) FROM pg_tables WHERE schemaname IN ('public','control');
""") != '0':
                    raise AssertionError('Kesintide restore rollback kanıtlanamadı.') from None
                raise
            raise AssertionError('Kesilen restore başarılı sayıldı.')

    with patch.object(recovery, 'docker', side_effect=with_interruption):
        try:
            recovery.restore_bundle(tenant, manifest, files)
        except RuntimeError:
            if not observed:
                raise
        else:
            raise AssertionError('Kesilen restore normal tamamlandı.')
    if initial != run_docker('ps', '-aq', '--filter', label, stage='Restore test temizliği'):
        raise AssertionError('Kesilen restore kaynak bıraktı.')
    if (recovery.PRIVATE / 'reports' / f'{backup.hex}.json').exists():
        raise AssertionError('Kesilen restore başarılı rapor üretti.')


if __name__ == '__main__':
    if len(sys.argv) == 5 and sys.argv[1] == '--interrupt-local':
        interrupted_restore(*map(UUID, sys.argv[2:]))
    else:
        unittest.main()
