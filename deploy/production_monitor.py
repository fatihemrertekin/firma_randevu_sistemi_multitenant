"""Read-only MT production observations and local, persistent alarm transitions."""
import argparse
from datetime import datetime, timezone
import http.client
import json
import os
from pathlib import Path
import shutil
import socket
import ssl
import sys
from time import time

import mt08a_backup as backup
from monitor_synthetic import advance, send
from production_operations import Production
from staging_backup_schedule import private_file, save
from staging_operations import require


HOSTS = ('panel.firmarandevu.com', 'randevu.firmarandevu.com', 'operator.firmarandevu.com')
EVENTS = {('FirmaRandevu.ProductionHttp', 12001): 'http_5xx',
          ('FirmaRandevu.ProductionHttp', 12002): 'policy_429',
          ('Server.Infrastructure.TenantWorkers', 12003): 'worker_progress',
          ('Server.Infrastructure.TenantWorkers', 12004): 'worker_error'}
SLICE = Path('/sys/fs/cgroup/firma.slice/firma-randevu.slice/firma-randevu-production.slice')


def probe(stage, host):
    context = ssl.create_default_context(cadata=stage.read(stage.root / 'ingress-ca.crt', 65536).decode())
    with socket.create_connection((stage.proxy, 443), timeout=4) as transport:
        with context.wrap_socket(transport, server_hostname=host) as tls:
            expires = ssl.cert_time_to_seconds(tls.getpeercert()['notAfter'])
            client = http.client.HTTPSConnection(host, timeout=4, context=context)
            client.sock = tls
            client.request('GET', '/health/ready', headers={'Host': host, 'Connection': 'close'})
            return client.getresponse().status == 200, expires


def observe(operation, default):
    try:
        return operation()
    except (RuntimeError, OSError, ValueError, IndexError, KeyError, http.client.HTTPException):
        return default


def events(stage, containers):
    counts = dict.fromkeys(EVENTS.values(), 0)
    for kind in ('app', 'operator'):
        raw = stage.engine('logs', '--since', '5m', '--tail', '8192', containers[kind],
                           stage='Production olay sayacı', output_limit=4 * 1024**2)
        for line in raw.splitlines():
            def parse():
                payload = json.loads(line)
                label = EVENTS.get((payload.get('Category'), payload.get('EventId'))) if isinstance(payload, dict) else None
                if label is not None:
                    counts[label] += 1
            observe(parse, None)
    return counts


def pg_pressure(stage, kind):
    name = stage.container(kind)
    raw = stage.docker('exec', '-i', name, 'psql', '-XqAtw', '-h', '/var/run/postgresql', '-U', 'postgres',
                       '-d', 'postgres', '-v', 'ON_ERROR_STOP=1', data=b"""
        SET statement_timeout='5s'; SET default_transaction_read_only=on;
        SELECT (SELECT system_identifier FROM pg_control_system()),
               count(*) FILTER (WHERE backend_type='client backend'), current_setting('max_connections')
        FROM pg_stat_activity;
        """, stage='İzleme PostgreSQL erişimi ve bağlantı sayısı', timeout=7)
    cluster, active, maximum = raw.decode().strip().split('|')
    require(cluster == stage.clusters[kind], 'İzleme PostgreSQL cluster kimliği uyuşmuyor.')
    return 100 * int(active) / int(maximum)


def collect(stage, previous, now):
    samples = {}
    ingress = observe(lambda: (stage.verify_proxy(), True)[1], False)
    readiness = [observe(lambda: probe(stage, host), (False, None)) if ingress else (False, None) for host in HOSTS]
    samples['app_ready'] = all(value[0] for value in readiness[:2])
    samples['operator_ready'] = readiness[2][0]
    expiry = [value[1] for value in readiness]
    samples['tls_days'] = (min(expiry) - now) / 86400 if all(value is not None for value in expiry) else None
    for kind in ('tenant', 'identity'):
        samples['pg_' + kind] = observe(lambda: pg_pressure(stage, kind), None)
    containers = {kind: observe(lambda: stage.container(kind), None) for kind in stage.services}
    samples['events'] = observe(lambda: events(stage, containers), None) if all(containers[k] for k in ('app', 'operator')) else None
    usage = shutil.disk_usage(stage.root)
    samples['disk'] = 100 * usage.used / usage.total

    # The fixture has no systemd parent. Its Docker stats are kept separate from production slice limits.
    if stage.test_hosts:
        def container_pressure():
            rows = stage.engine('stats', '--no-stream', '--format', '{{json .}}', *containers.values(),
                                stage='Sentetik container kaynakları', timeout=8).splitlines()
            stats = [json.loads(row) for row in rows]
            return {'cpu': sum(float(value['CPUPerc'].strip('%')) for value in stats),
                    'ram': max(float(value['MemPerc'].strip('%')) for value in stats), 'oom_count': None}
        resources = observe(container_pressure, {}) if all(containers.values()) else {}
    else:
        def slice_pressure():
            quota, period = map(int, (SLICE / 'cpu.max').read_text().split())
            counters = dict(line.split() for line in (SLICE / 'cpu.stat').read_text().splitlines())
            usage_us = int(counters['usage_usec'])
            elapsed = now - previous.get('sampleAt', now)
            delta = usage_us - previous.get('cpu_usage_usec', usage_us)
            used = 100 * delta / (elapsed * 1_000_000 * quota / period) if elapsed > 0 and delta >= 0 else None
            ram = 100 * int((SLICE / 'memory.current').read_text()) / int((SLICE / 'memory.max').read_text())
            oom = dict(line.split() for line in (SLICE / 'memory.events').read_text().splitlines())
            return {'cpu': used, 'cpu_usage_usec': usage_us, 'ram': ram, 'oom_count': int(oom['oom_kill']),
                    'cpu_throttled_usec': int(counters['throttled_usec'])}
        resources = observe(slice_pressure, {})
    samples.update(resources)
    samples['oom'] = observe(lambda: b'true' in stage.engine('inspect', '--format', '{{.State.OOMKilled}}',
                      *containers.values(), stage='Production OOM'), None) if all(containers.values()) else None
    if samples.get('oom_count') is not None and previous.get('oom_count') is not None:
        samples['oom'] = bool(samples['oom'] or samples['oom_count'] > previous['oom_count'])

    scheduled = stage.backup_root / 'scheduled'
    good = observe(lambda: json.loads(private_file(scheduled / 'latest.json').read_bytes()), None)
    attempt = observe(lambda: json.loads(private_file(scheduled / 'attempt.json').read_bytes()), None)
    samples['backup_age'] = ((now - datetime.fromisoformat(good['utc']).timestamp()) / 3600
                             if good and good.get('result') == 'verified' else None)
    attempt_age = observe(lambda: now - datetime.fromisoformat(attempt['utc']).timestamp(), None) if attempt else None
    samples['backup_ok'] = bool(attempt_age is not None and attempt_age >= 0 and
        (attempt.get('state') == 'complete' or attempt.get('state') == 'running' and attempt_age < 3600))
    samples['sampleAt'] = now
    return samples


def conditions(samples):
    active = {key: 'critical' for key in ('app_ready', 'operator_ready') if not samples.get(key)}
    for key in ('pg_tenant', 'pg_identity'):
        pressure = samples.get(key)
        if pressure is None:
            active[key] = 'critical'
        elif pressure >= 80:
            active[key] = 'warning'
    for key, limit in (('cpu', 70), ('ram', 75), ('disk', 80)):
        if samples.get(key) is not None and samples[key] >= limit:
            active[key] = 'warning'
    if samples.get('oom'):
        active['oom'] = 'critical'
    if samples.get('ram') is None or samples.get('oom') is None or samples.get('events') is None:
        active['observer'] = 'critical'
    days = samples.get('tls_days')
    if days is None or days < 1:
        active['tls'] = 'critical'
    elif days < 14:
        active['tls'] = 'warning'
    if samples.get('backup_age') is None or not 0 <= samples['backup_age'] <= 24:
        active['backup_age'] = 'critical'
    if not samples.get('backup_ok'):
        active['backup_failure'] = 'critical'
    counts = samples.get('events')
    if counts is not None:
        if counts['http_5xx'] >= 5:
            active['http_5xx'] = 'critical'
        if counts['policy_429'] >= 20:
            active['policy_429'] = 'warning'
        if not counts['worker_progress']:
            active['worker_progress'] = 'warning'
        if counts['worker_error']:
            active['worker_error'] = 'warning'
    return active


def scan(stage, receiver=None):
    require(receiver is None or stage.test_hosts and 1024 <= receiver <= 65535 and receiver not in (8080, 8081, 9080, 9092),
            'Sahte alarm alıcısı yalnız ayrı sentetik loopback portunda çalışır.')
    with stage.lease('monitor.lock'):
        path = stage.root / 'monitor.json'
        state = json.loads(private_file(path).read_bytes()) if path.exists() else dict(
            firm=stage.project, active={}, pending=[], previous={})
        require(state['firm'] == stage.project, 'Alarm kaydı farklı projeye ait.')
        now = time()
        state['previous'] = samples = collect(stage, state['previous'], now)
        advance(state, conditions(samples), now)
        save(path, state)
        if state['pending']:
            if receiver is not None:
                send(receiver, state['pending'])
            else:
                lines = '\n'.join(json.dumps(event) for event in state['pending']) + '\n'
                backup.binary(['/usr/bin/systemd-cat', '--identifier=firma-randevu-mt-production', '--priority=warning'],
                              lines.encode(), stage='Yerel Operatör alarm günlüğü', timeout=5)
            state['pending'] = []
            save(path, state)
        return {'active': state['active'], 'samples': samples, 'delivery': 'acknowledged'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--profile', required=True, type=Path)
    parser.add_argument('--synthetic-loopback-receiver', type=int)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        result = scan(Production(args.profile), args.synthetic_loopback_receiver)
        print(json.dumps(result))
        sys.exit(2 if result['active'] else 0)
    except (RuntimeError, OSError, ValueError, KeyError):
        print('Production izleme işlemi başarısız veya alarm onayı bekliyor.', file=sys.stderr)
        sys.exit(1)
