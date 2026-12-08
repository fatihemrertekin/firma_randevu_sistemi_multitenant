"""Daily FRBK01 backup of the approved Linux staging profile."""

import argparse
from datetime import date, datetime
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
from time import monotonic
from types import SimpleNamespace
from uuid import UUID, uuid4, uuid5
from zoneinfo import ZoneInfo


STAGING_ROOT = Path('/var/lib/firma-randevu-stg03')
SLICE_GROUP = '/firma.slice/firma-randevu.slice/firma-randevu-staging.slice'
SLICE = Path('/sys/fs/cgroup' + SLICE_GROUP)
DRIVE_FOLDER = '15aEGTbjQayQOo0e_jD3vzaFRyGLu1y4t'
DIGEST = re.compile(r'[a-f0-9]{64}')
DRIVE_ID = re.compile(r'[A-Za-z0-9_-]{10,128}')


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def private_file(path):
    item = path.lstat()
    require(path == path.resolve() and stat.S_ISREG(item.st_mode) and item.st_uid == 0
            and item.st_nlink == 1 and not item.st_mode & 0o077, 'Yedek dosyası sahipliği/izni uyuşmuyor.')
    return path


def save(path, value):
    tmp = path.with_name(f'.{path.name}.{uuid4().hex}.tmp')
    try:
        with tmp.open('x', encoding='utf-8') as stream:
            json.dump(value, stream, ensure_ascii=True, sort_keys=True)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)


def active_targets(backup, stage):
    production = getattr(stage, 'production', False)
    pending = '''WHEN i."Status"='Provisioning' THEN ARRAY(SELECT a."CorrelationId"::text
        FROM control."OperationAuditLogs" a WHERE a."InstallationId"=i."Id"
        AND a."Operation"='MT09BProgress' AND a."Outcome"='Prepared')''' if production else ''
    include_ready = '''OR (i."Status"='Provisioning' AND i."ObservedSchemaVersion" IS NOT NULL AND
        EXISTS (SELECT FROM control."OperationAuditLogs" a WHERE a."InstallationId"=i."Id"
                AND a."Operation"='MT09BProgress' AND a."Outcome"='Prepared'))''' if production else ''
    rows = backup.sql(stage.containers['tenant'], 'firma_randevu_mt_platform', f'''
SELECT json_build_array(i."Id", i."RoutingRevision", CASE {pending} WHEN i."Status"='Active' THEN ARRAY(
    SELECT p."ProvisioningOperation"::text FROM control."ProductRoutingTargets" p WHERE p."TenantId"=i."Id") END,
    i."Code", ARRAY(SELECT a."CorrelationId" FROM control."OperationAuditLogs" a WHERE a."InstallationId"=i."Id"
      AND a."Operation"='STG04Benchmark' AND a."Outcome"='Registered'))
FROM control."Installations" i WHERE i."Status"='Active' {include_ready}
ORDER BY i."Id";
''')
    targets = []
    for row in rows:
        tenant, revision, proofs, slug, runs = json.loads(row)
        if runs and not getattr(stage, 'production', False):
            from staging_benchmark import owns_backup_target
            if owns_backup_target(stage, tenant, slug, proofs, runs):
                continue
        require(len(proofs) == 1 and UUID(proofs[0]).int and UUID(tenant).int
                and type(revision) is int and revision > 0, 'Aktif tenant için tek doğrulanmış yönlendirme gerekli.')
        targets.append(dict(tenant=tenant, revision=revision, operation=proofs[0]))
    require(targets, 'Planlı yedek için doğrulanmış aktif tenant bulunamadı.')
    return targets


class Drive:
    def __init__(self, path, remote):
        private_file(path)
        require(re.fullmatch(r'[A-Za-z0-9_-]{1,64}', remote), 'Drive profili geçersiz.')
        self.remote = remote + ':'
        self.args = ['/usr/bin/rclone', '--config', str(path), '--drive-root-folder-id', DRIVE_FOLDER,
                     '--contimeout', '6s', '--timeout', '25s', '--retries', '1', '--low-level-retries', '1']
        require(isinstance(json.loads(self.call('lsjson', '--max-depth', '1', '--files-only', self.remote)), list),
                'Onaylı staging Drive klasörü okunamadı.')

    def call(self, *args, missing=False):
        result = subprocess.run([*self.args, *args], capture_output=True, timeout=65)
        if missing and result.returncode in (3, 4):
            return None
        require(result.returncode == 0, f'Drive {args[0]} işlemi başarısız (çıkış {result.returncode}).')
        return result.stdout

    def verify(self, entry, *, missing=False):
        target = self.remote + entry['name']
        response = self.call('lsjson', '--stat', target, missing=missing)
        if response is None:
            return None
        metadata = json.loads(response)
        size = entry['size']
        file_id = metadata.get('ID', '')
        require(DRIVE_ID.fullmatch(file_id) and not metadata.get('IsDir') and metadata['Size'] == size
                and entry.get('driveId', file_id) == file_id, 'Drive dosya kimliği veya boyutu uyuşmuyor.')
        body = self.call('cat', '--count', str(size + 1), target)
        require(len(body) == size and body.startswith(b'FRBK01') and hashlib.sha256(body).hexdigest() == entry['sha256'],
                'Drive FRBK01 SHA-256 doğrulanamadı.')
        return file_id

    def upload(self, path, entry):
        self.call('copyto', '--immutable', str(path), self.remote + entry['name'])
        return self.verify(entry)

    def trash(self, entry):
        if self.verify(entry, missing=True) is not None:
            self.call('deletefile', '--drive-use-trash=true', self.remote + entry['name'])


def keep_dates(days):
    newest = sorted(days, reverse=True)
    weeks = {}
    for day in newest:
        iso = day.isocalendar()
        weeks.setdefault((iso.year, iso.week), day)
    return set(newest[:7]) | set(list(weeks.values())[:4])


def read_receipt(path, *, complete=True, namespace='stg03'):
    payload = json.loads(private_file(path).read_text(encoding='utf-8'))
    day = date.fromisoformat(payload['date'])
    run = UUID(payload['run'])
    require(path.name == f'{day.isoformat()}.json' and run.int and payload['format'] == f'{namespace}-daily-1',
            'Yedek koşu kaydı uyuşmuyor.')
    names = set()
    for entry in payload['entries']:
        tenant, archive = UUID(entry['tenant']), UUID(entry['backup'])
        expected = f'{namespace}-{day}-{run.hex}-{tenant.hex}.frbk'
        require(archive == uuid5(run, str(tenant)) and entry['name'] == expected and expected not in names
                and DIGEST.fullmatch(entry['sha256']) and 34 < entry['size'] <= 64 * 1024**2 + 34
                and DRIVE_ID.fullmatch(entry['driveId']), 'Yedek dosya kaydı uyuşmuyor.')
        if namespace == 'mt12b':
            require(DIGEST.fullmatch(entry['centralSnapshot']) and datetime.fromisoformat(entry['capturedUtc']).tzinfo,
                    'Ortak production yedek parmak izi veya zamanı eksik.')
        names.add(expected)
    if complete:
        require(payload['complete'] and {entry['tenant'] for entry in payload['entries']} ==
                {target['tenant'] for target in payload['targets']}, 'Yedek seti eksik.')
        if namespace == 'mt12b':
            require(len({entry['centralSnapshot'] for entry in payload['entries']}) == 1,
                    'Platform ve Operatör snapshot seti uyuşmuyor.')
    return day, payload


def cleanup_local(packages, entries):
    for entry in entries:
        artifact = packages / (UUID(entry['backup']).hex + '.frbk')
        if artifact.exists():
            with private_file(artifact).open('rb') as stream:
                require(hashlib.file_digest(stream, 'sha256').hexdigest() == entry['sha256'],
                        'Geçici yerel yedek kimliği değişmiş.')
            artifact.unlink()


def expire(drive, receipts, retired, today, namespace='stg03'):
    archive = {item[0]: (path, item[1]) for path in receipts.glob('????-??-??.json')
               if (item := read_receipt(path, namespace=namespace))[0] <= today}
    expired = sorted(archive.keys() - keep_dates(archive))
    for day in expired:
        path, payload = archive[day]
        for entry in payload['entries']:
            drive.trash(entry)
        os.replace(path, retired / path.name)
    return len(expired)


def run_set(stage, backup, run_backup, drive, root, key, today, namespace='stg03'):
    args = SimpleNamespace(key=key, sources=tuple(stage.containers[kind] for kind in ('tenant', 'identity', 'operator')))
    receipts, pending, retired = (root / name for name in ('receipts', 'pending', 'retired'))
    for path in (receipts, pending, retired):
        path.mkdir(mode=0o700, exist_ok=True)
        stage.directory(path)
    receipt = receipts / f'{today}.json'
    if receipt.exists():
        result = read_receipt(receipt, namespace=namespace)[1]
        for entry in result['entries']:
            drive.verify(entry)
    else:
        targets = active_targets(backup, stage)
        # A retry on the same Istanbul calendar day reuses exactly the same archive IDs.
        track = pending / f'{today}.json'
        result = (read_receipt(track, complete=False, namespace=namespace)[1] if track.exists() else
                  dict(format=f'{namespace}-daily-1', date=str(today), run=str(uuid4()), targets=targets, entries=[], complete=False))
        require(result['targets'] == targets, 'Yarım setin aktif tenant envanteri değişmiş.')
        save(track, result)
        run = UUID(result['run'])
        uploaded = {entry['tenant']: entry for entry in result['entries']}
        for target in targets:
            tenant = target['tenant']
            if tenant in uploaded:
                drive.verify(uploaded[tenant])
                continue
            args.tenant, args.backup = UUID(tenant), uuid5(run, tenant)
            artifact = stage.backup_root / 'packages' / (args.backup.hex + '.frbk')
            if not artifact.exists():
                args.action = 'backup'
                require(run_backup(stage, args)['result'] == 'complete', 'FRBK01 oluşturulamadı.')
            args.action = 'verify'
            proof = run_backup(stage, args)
            require(proof['result'] == 'integrity-verified' and set(proof['databases']) == {'tenant', 'platform', 'operator'},
                    'FRBK01 kapsamı veya bütünlüğü uyuşmuyor.')
            with private_file(artifact).open('rb') as stream:
                checksum = hashlib.file_digest(stream, 'sha256').hexdigest()
            entry = dict(tenant=tenant, backup=str(args.backup), size=artifact.stat().st_size, sha256=checksum,
                         name=f'{namespace}-{today}-{run.hex}-{args.tenant.hex}.frbk')
            if namespace == 'mt12b':
                entry['centralSnapshot'] = proof['centralSnapshot']
                entry['capturedUtc'] = proof['capturedUtc']
                require(not result['entries'] or result['entries'][0]['centralSnapshot'] == entry['centralSnapshot'],
                        'Platform veya Operatör verisi yedek seti içinde değişti.')
            entry['driveId'] = drive.upload(artifact, entry)
            result['entries'].append(entry)
            save(track, result)
        require(active_targets(backup, stage) == targets, 'Yedek sırasında aktif tenant envanteri değişti.')
        result['complete'] = True
        save(receipt, result)
        track.unlink()
    cleanup_local(stage.backup_root / 'packages', result['entries'])
    expired = expire(drive, receipts, retired, today, namespace)
    report = dict(result='verified', date=str(today), tenants=len(result['entries']), expiredSets=expired,
                  remoteFiles=[{key: entry[key] for key in ('driveId', 'size', 'sha256')} for entry in result['entries']])
    if namespace == 'mt12b':
        report['utc'] = min(entry['capturedUtc'] for entry in result['entries'])
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--drive-config', required=True, type=Path)
    parser.add_argument('--drive-remote', required=True)
    parser.add_argument('--key', required=True, type=UUID)
    args = parser.parse_args()
    os.umask(0o077)
    require(sys.platform == 'linux' and os.geteuid() == 0 and args.key.int, 'Staging yedekleme yönetim sınırı.')
    require((SLICE / 'memory.max').read_text().strip() == '1610612736'
            and (SLICE / 'cpu.max').read_text().strip() == '100000 100000'
            and Path('/proc/self/cgroup').read_text().strip() == f'0::{SLICE_GROUP}/firma-randevu-stg03-backup.service',
            'Staging kaynak grubu doğrulanamadı.')
    for unit in ('firma-randevu-daily-backup.service', 'firma-randevu-config-backup.service'):
        active = subprocess.run(['/usr/bin/systemctl', 'show', '--value', '--property=ActiveState', unit],
                                capture_output=True, text=True, check=True, timeout=5).stdout.strip()
        require(active in ('inactive', 'failed'), 'Mevcut sunucu yedeği çalışırken staging yedeği başlatılmadı.')
    checkout = STAGING_ROOT / 'checkout'
    require(checkout == checkout.resolve() and (checkout / '.git').is_dir(), 'Staging checkout kimliği uyuşmuyor.')
    sys.path.insert(0, str(checkout / 'deploy'))
    import mt08a_backup as backup
    from staging_operations import Staging, run_backup

    stage = Staging(STAGING_ROOT / 'operations.json')
    backup.STAGING = stage
    backup.PRIVATE = stage.backup_root
    os.environ['FIRMA_STG01_OPERATIONS'] = '1'
    with stage.lease():
        stage.validate()
        root = stage.backup_root / 'scheduled'
        root.mkdir(mode=0o700, exist_ok=True)
        stage.directory(root)
        today = datetime.now(ZoneInfo('Europe/Istanbul')).date()
        started = monotonic()
        report = run_set(stage, backup, run_backup, Drive(args.drive_config, args.drive_remote), root, args.key, today)
        report['elapsedSeconds'] = round(monotonic() - started, 3)
        save(root / 'latest.json', report)
        print(json.dumps(report, ensure_ascii=True), flush=True)


if __name__ == '__main__':
    try:
        main()
    except (RuntimeError, OSError, ValueError, TypeError, KeyError, subprocess.SubprocessError) as error:
        detail = str(error) if isinstance(error, RuntimeError) else type(error).__name__
        sys.exit(f'STG03 planlı yedek başarısız. {detail}')
