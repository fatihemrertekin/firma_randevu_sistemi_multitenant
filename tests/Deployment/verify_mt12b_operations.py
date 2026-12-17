"""Production operation acceptance, against only the caller's two owned Linux Compose tenants."""
from datetime import date, timedelta
import hashlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import os
from pathlib import Path
import subprocess
import sys
from threading import Thread
from time import monotonic
from uuid import UUID, uuid4


ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'deploy'))
from production_operations import Production, require  # noqa: E402
from production_monitor import conditions, scan  # noqa: E402
from staging_backup_schedule import keep_dates  # noqa: E402


def private(path, data):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, 'wb') as stream:
        stream.write(data)


def operation(*args, expected=True):
    completed = subprocess.run([sys.executable, '-B', str(ROOT / 'deploy/production_operations.py'), *map(str, args)],
                               capture_output=True, timeout=340)
    require((completed.returncode == 0) == expected,
            f'Production operation {args[0]}: ' + completed.stderr.decode(errors='replace').strip()[-240:])
    return json.loads(completed.stdout) if expected else completed.stderr.decode(errors='replace').strip()


def verify(profile, archive_root, image, tenants):
    os.umask(0o077)
    stage = Production(profile)
    require(stage.test_hosts and len(tenants) == 2 and len(set(tenants)) == 2, 'Two owned tenants required.')
    mirror = archive_root / 'mirror'
    offline = archive_root / 'production-recovery'
    for directory in (mirror, offline, offline / 'backup', offline / 'backup' / 'reports', offline / 'keys', offline / 'packages'):
        directory.mkdir(mode=0o700)
    key, wrong_key = uuid4(), uuid4()
    operation('newkey', '--profile', profile, '--key', key)
    production_args = ('daily', '--profile', profile, '--key', key, '--mirror', mirror)
    t0 = monotonic()
    latest = operation(*production_args)
    backup_time = monotonic() - t0
    require(latest['result'] == 'verified' and latest['tenants'] == 2 and len(latest['remoteFiles']) == 2,
            'Full daily two-tenant backup set required.')
    require(operation(*production_args) == latest, 'Same-date retry must verify unchanged existing ciphertext.')
    require(not list((stage.backup_root / 'packages').glob('*.frbk')), 'Uploaded source packages must be removed.')
    receipt = json.loads((stage.backup_root / 'scheduled' / 'receipts' / f'{latest["date"]}.json').read_bytes())
    recovery = {}
    for entry in receipt['entries']:
        archive = UUID(entry['backup'])
        ciphertext = (mirror / entry['name']).read_bytes()
        require(ciphertext.startswith(b'FRBK01') and hashlib.sha256(ciphertext).hexdigest() == entry['sha256'],
                'Ciphertext recovery checksum mismatch.')
        path = offline / 'packages' / f'{archive.hex}.frbk'
        private(path, ciphertext)
        recovery[UUID(entry['tenant'])] = (archive, path)
    require(set(recovery) == set(tenants), 'Archive tenant set differs.')
    source_key = stage.backup_root / 'keys' / f'{key.hex}.key'
    private(offline / 'keys' / f'{key.hex}.key', source_key.read_bytes())
    private(offline / 'keys' / f'{wrong_key.hex}.key', os.urandom(32))
    restore = ('restore', '--root', offline, '--postgres-image', image)
    a, b = tenants
    a_archive, a_path = recovery[a]
    b_archive, _ = recovery[b]
    selected = (*restore, '--archive', a_archive, '--tenant', a, '--key', key)
    # All changes from here on are in the offline copy only. There is no source profile on its CLI.
    operation(*restore, '--archive', a_archive, '--tenant', b, '--key', key, expected=False)
    operation(*restore, '--archive', a_archive, '--tenant', a, '--key', wrong_key, expected=False)
    operation('restore', '--root', stage.root, '--postgres-image', image,
              '--archive', a_archive, '--tenant', a, '--key', key, expected=False)
    original = a_path.read_bytes()
    try:
        a_path.write_bytes(original[:-1] + bytes([original[-1] ^ 1]))
        operation(*selected, expected=False)
    finally:
        a_path.write_bytes(original)
    full = operation(*selected)
    other = operation(*restore, '--archive', b_archive, '--tenant', b, '--key', key, '--tenant-only')
    require(set(full['databases']) == {'tenant', 'platform', 'operator'} and full['identitySeparateCluster']
            and full['databases']['tenant']['migrations'] == 47 and full['databases']['platform']['migrations'] == 4
            and full['databases']['operator']['operatorAccessQuarantined'] and set(other['databases']) == {'tenant'},
            'Full and per-tenant quarantine scope differs.')
    for result in (full, other):
        require(all(db['closed'] and db['sourceDataAndSchemaMatch'] for db in result['databases'].values())
                and all(result['keyProof'].values()) and result['databases']['tenant']['restoredSessionsInvalidated'] > 0
                and result['databases']['tenant'].get('bookingOtpQuarantined') is True
                and result['databases']['tenant'].get('bookingLookupSessionsRevoked') is True,
                'Recovery data, cryptography, session purge or OTP quarantine proof differs.')
    require(stage.engine('ps', '-aq', '--filter', 'label=tr.firmarandevu.mt08a-run=' + full['run'],
                         stage='Restore resource cleanup').strip() == b'', 'Restore target still exists.')

    # Exercise the same backup-age condition and actual loopback delivery. Neither test sends to an external provider.
    received = []

    class Receiver(BaseHTTPRequestHandler):
        def do_POST(self):
            body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
            received.extend(body)
            response = json.dumps({'accepted': [event['id'] for event in body]}).encode()
            self.send_response(200)
            self.send_header('Content-Length', str(len(response)))
            self.end_headers()
            self.wfile.write(response)

        def log_message(self, *_):
            pass

    with HTTPServer(('127.0.0.1', 0), Receiver) as server:
        thread = Thread(target=server.serve_forever, daemon=True)
        thread.start()
        status = stage.backup_root / 'scheduled' / 'latest.json'
        try:
            good = scan(stage, server.server_port)
            require(good['samples']['app_ready'] and good['samples']['operator_ready']
                    and all(good['samples'][key] is not None for key in ('pg_tenant', 'pg_identity', 'tls_days', 'ram')),
                    'Monitor verified prerequisites differ.')
            require('backup_age' not in good['active'] and 'backup_failure' not in good['active'], 'Good backup shows an alarm.')
            unavailable = status.with_suffix('.fixture-hidden')
            status.rename(unavailable)
            try:
                failed = scan(stage, server.server_port)
                require(failed['active']['backup_age'] == 'critical', 'Backup age alarm failed to open.')
            finally:
                unavailable.rename(status)
            healed = scan(stage, server.server_port)
            require('backup_age' not in healed['active'] and healed['delivery'] == 'acknowledged', 'Backup alarm failed to close.')
        finally:
            server.shutdown()
            thread.join(timeout=5)
    require([event['level'] for event in received if event['signal'] == 'backup_age'] == ['critical', 'resolved'],
            'Both alarm transitions must reach the loopback receiver.')
    triggers = conditions({'events': {'http_5xx': 5, 'policy_429': 20, 'worker_progress': 0, 'worker_error': 1},
                           'cpu': 72, 'ram': 80, 'disk': 83, 'oom': True, 'pg_tenant': 90, 'pg_identity': None})
    require({'http_5xx', 'policy_429', 'worker_progress', 'worker_error', 'cpu', 'ram', 'disk', 'oom',
             'pg_tenant', 'pg_identity'} <= triggers.keys() and triggers['policy_429'] == 'warning',
            'Monitor threshold or policy severity differs.')
    days = {date.fromisoformat(latest['date']) - timedelta(days=i) for i in range(31)}
    retained = keep_dates(days)
    require(len(retained) < len(days) and sorted(retained, reverse=True)[:7] == sorted(days, reverse=True)[:7]
            and len({value.isocalendar()[:2] for value in retained}) >= 4, 'Expected daily and weekly retention.')
    print(json.dumps({'ok': True, 'tenantCount': 2, 'backupSeconds': round(backup_time, 2),
                      'ciphertextBytes': sum(entry['size'] for entry in receipt['entries']),
                      'sampleArchiveAgeSeconds': full['sampleArchiveAgeSeconds'],
                      'fullRestoreSeconds': full['restoreTotalSeconds'], 'tenantRestoreSeconds': other['restoreTotalSeconds'],
                      'operatorSeparateCluster': True, 'backupAlarmDeliveredAndResolved': True,
                      'wrongTenantKeyCiphertextAndSourceRejected': True, 'retentionDaysKept': len(retained),
                      'httpSignalsThresholds': True}), flush=True)


if __name__ == '__main__':
    verify(Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3], tuple(UUID(item) for item in sys.argv[4:]))
