"""Validate the App-only socket mount and real disposable Docker internal routes."""

import json
import os
import re
import subprocess

from verify_mt12_smtp_operations import CONTEXT, LABEL, RUN, ROOT, docker


def assert_compose():
    env = {key: value for key, value in os.environ.items() if not key.startswith(('MT_PROD_', 'MT_SMTP_', 'COMPOSE_', 'DOCKER_'))}
    env.update(MT_PROD_APP_IMAGE='fixture.invalid/app', MT_PROD_OPERATOR_IMAGE='fixture.invalid/operator',
               MT_PROD_APP_SHA256='a' * 64, MT_PROD_OPERATOR_SHA256='b' * 64, MT_PROD_POSTGRES_SHA256='c' * 64,
               MT_PROD_PROXY_IP='172.18.3.3', MT_PROD_TENANT_DB_IP='172.18.1.3', MT_PROD_IDENTITY_DB_IP='172.18.2.3',
               MT_PROD_TENANT_DB_SUBNET='172.18.1.0/24', MT_PROD_IDENTITY_DB_SUBNET='172.18.2.0/24',
               MT_PROD_INGRESS_SUBNET='172.18.3.0/24')
    base = ('-f', str(ROOT / 'deploy/compose.mt-production.yaml'))
    def render(files):
        result = subprocess.run((*CONTEXT, 'compose', '--env-file', os.devnull, '--project-name', f'fr-mt12-smtp-{RUN}',
                                 *files, 'config', '--format', 'json'), env=env, check=True, capture_output=True, timeout=20)
        return json.loads(result.stdout)
    previous = render(base)
    merged = render((*base, '-f', str(ROOT / 'deploy/compose.mt-production.smtp.yaml')))
    assert merged['networks'] == previous['networks']
    assert all(network['internal'] for network in merged['networks'].values())
    for key, service in previous['services'].items():
        updated = merged['services'][key].copy()
        if key == 'app':
            allowed_mounts = {
                '/run/mt-owner-smtp': '/var/lib/firma-randevu-mt-production/smtp-relay',
                '/home/app/.dotnet/corefx/cryptography/crls': '/var/lib/firma-randevu-mt-production/smtp-crls',
            }
            for target, source in allowed_mounts.items():
                mount, = [item for item in updated['volumes'] if item['target'] == target]
                assert mount['type'] == 'bind' and mount['read_only'] is True
                assert mount['source'] == source
                assert mount.get('bind', {}).get('create_host_path', False) is False
                updated['volumes'].remove(mount)
            assert (ROOT / 'deploy/compose.mt-production.smtp.yaml').read_text().count('create_host_path: false') == 2
            assert not updated.get('ports') and not updated.get('dns')
        assert updated == service


def real_docker():
    image = 'python:3.12.14-slim-bookworm'
    image_id = docker('image', 'inspect', '--format', '{{.Id}}', image).decode().strip()
    assert re.fullmatch(r'sha256:[a-f0-9]{64}', image_id)
    prefix = f'fr-mt12-smtp-{RUN}'
    networks = []
    container = None
    try:
        for suffix in ('tenant-db', 'ingress'):
            identifier = docker('network', 'create', '--internal', '--ipv6=false', '--label',
                                f'{LABEL}={RUN}', f'{prefix}-{suffix}').decode().strip()
            assert re.fullmatch('[a-f0-9]{64}', identifier)
            networks.append(identifier)
        container = docker('run', '-d', '--rm', '--pull=never', '--network', networks[0], '--cap-drop', 'ALL',
                           '--user', '1654:1654', '--label', f'{LABEL}={RUN}', '--name', prefix,
                           image_id, 'sleep', '45').decode().strip()
        assert re.fullmatch('[a-f0-9]{64}', container)
        docker('network', 'connect', networks[1], container)
        item, = json.loads(docker('inspect', container))
        assert item['Image'] == image_id and item['Config']['Labels'][LABEL] == RUN
        assert not item['Mounts'] and not item['HostConfig']['PortBindings']
        assert len(item['NetworkSettings']['Networks']) == 2
        docker('exec', '-i', container, 'python', '-', data=b'''
import errno, socket
with open('/proc/net/route') as routes:
    assert all(row.split()[1] != '00000000' for row in list(routes)[1:])
for family, address in ((socket.AF_INET, '192.0.2.1'), (socket.AF_INET6, '2001:db8::1')):
    with socket.socket(family, socket.SOCK_STREAM) as client:
        client.settimeout(1)
        assert client.connect_ex((address, 587)) in (errno.ENETUNREACH, errno.EHOSTUNREACH)
''')
    finally:
        if container and docker('inspect', '--format', '{{index .Config.Labels "' + LABEL + '"}}', container).strip().decode() == RUN:
            docker('stop', '--time', '3', container)
        for identifier in reversed(networks):
            if docker('network', 'inspect', '--format', '{{index .Labels "' + LABEL + '"}}', identifier).strip().decode() == RUN:
                docker('network', 'rm', identifier)


if __name__ == '__main__':
    assert not any(os.getenv(key) for key in ('DOCKER_HOST', 'DOCKER_CONTEXT', 'DOCKER_CONFIG'))
    if os.name == 'nt':
        assert subprocess.check_output(('docker', 'context', 'show')).strip() == b'desktop-linux'
    assert_compose()
    real_docker()
    print(json.dumps({'composeAppOnly': True, 'internalNetworks': True, 'ipv4Denied': True, 'ipv6Denied': True}))
