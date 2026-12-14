"""SMTP bridge contract and packets in an isolated Linux router namespace, never the Docker host firewall."""

from contextlib import contextmanager
import json
import os
import re
import subprocess
import time

from verify_mt12_smtp_operations import CONTEXT, LABEL, RUN, ROOT, docker, egress


def assert_compose():
    env = {key: value for key, value in os.environ.items() if not key.startswith(('MT_PROD_', 'MT_SMTP_', 'COMPOSE_', 'DOCKER_'))}
    env.update(MT_PROD_APP_IMAGE='fixture.invalid/app', MT_PROD_OPERATOR_IMAGE='fixture.invalid/operator',
               MT_PROD_APP_SHA256='a' * 64, MT_PROD_OPERATOR_SHA256='b' * 64, MT_PROD_POSTGRES_SHA256='c' * 64,
               MT_PROD_PROXY_IP='172.18.3.3', MT_PROD_TENANT_DB_IP='172.18.1.3', MT_PROD_IDENTITY_DB_IP='172.18.2.3',
               MT_PROD_TENANT_DB_SUBNET='172.18.1.0/24', MT_PROD_IDENTITY_DB_SUBNET='172.18.2.0/24',
               MT_PROD_INGRESS_SUBNET='172.18.3.0/24', MT_SMTP_DNS_IP='192.168.20.10', MT_SMTP_APP_IP='172.22.3.2')
    base = ('-f', str(ROOT / 'deploy/compose.mt-production.yaml'))
    def render(files):
        result = subprocess.run((*CONTEXT, 'compose', '--env-file', os.devnull, '--project-name', f'fr-mt12-smtp-{RUN}',
                                 *files, 'config', '--format', 'json'), env=env, check=True, capture_output=True, timeout=20)
        return json.loads(result.stdout)
    previous = render(base)
    merged = render((*base, '-f', str(ROOT / 'deploy/compose.mt-production.smtp.yaml')))
    assert merged['networks']['smtp-egress']['external'] is True
    assert all(merged['networks'][key] == value and value['internal'] for key, value in previous['networks'].items())
    for key, service in previous['services'].items():
        updated = merged['services'][key]
        if key != 'app':
            assert updated == service
            continue
        assert not updated.get('ports') and updated['dns'] == [env['MT_SMTP_DNS_IP']]
        assert updated['networks']['smtp-egress']['gw_priority'] == 100
        assert updated['networks']['smtp-egress']['ipv4_address'] == env['MT_SMTP_APP_IP']
        for network, value in service['networks'].items():
            assert updated['networks'][network] == value
        assert all(updated[key] == value for key, value in service.items() if key not in ('networks', 'dns'))


@contextmanager
def namespace_fixture(image):
    identifier = docker('run', '-d', '--rm', '--pull=never', '--network=none', '--label', f'{LABEL}={RUN}',
                        '--cap-drop', 'ALL', '--cap-add', 'NET_ADMIN', '--cap-add', 'SYS_ADMIN', '--cap-add', 'NET_BIND_SERVICE',
                        '--security-opt', 'seccomp=unconfined', '--security-opt', 'no-new-privileges',
                        '--sysctl', 'net.ipv4.ip_forward=1', '--sysctl', 'net.ipv6.conf.all.forwarding=1',
                        '--name', f'fr-mt12-smtp-{RUN}', image, 'sleep', '150').decode().strip()
    assert re.fullmatch('[a-f0-9]{64}', identifier)
    try:
        item, = json.loads(docker('inspect', identifier))
        assert item['Config']['Labels'][LABEL] == RUN and not item['HostConfig']['Privileged']
        assert item['HostConfig']['NetworkMode'] == 'none' and not item['HostConfig']['PortBindings'] and not item['HostConfig']['Binds']
        yield identifier
    finally:
        if docker('inspect', '--format', '{{index .Config.Labels "' + LABEL + '"}}', identifier).strip().decode() == RUN:
            docker('stop', '--time', '3', identifier)


def execute(container, *args, data=None, expected=True):
    return docker('exec', '-i', container, *args, data=data, expected=expected)


def packets():
    image = 'fr-mt12-smtp-network-fixture:local'
    image_id = docker('image', 'inspect', '--format', '{{.Id}}|{{index .Config.Labels "tr.firmarandevu.purpose"}}', image).decode().strip()
    assert re.fullmatch(r'sha256:[a-f0-9]{64}\|mt12-smtp-fixture', image_id)
    app_ip, inside, outside, server_ip = '10.73.1.2', '10.73.1.1', '10.73.2.1', '10.73.2.2'
    app6, inside6, outside6, server6 = 'fd73:1::2', 'fd73:1::1', 'fd73:2::1', 'fd73:2::2'
    with namespace_fixture(image_id.split('|')[0]) as route:
        for ns, interface, gateway, endpoint, gateway6, endpoint6 in (
                ('app', egress.BRIDGE, inside, app_ip, inside6, app6),
                ('peer', 'smtp-uplink', outside, server_ip, outside6, server6)):
            execute(route, 'ip', 'netns', 'add', ns)
            execute(route, 'ip', 'link', 'add', interface, 'type', 'veth', 'peer', 'name', 'eth0', 'netns', ns)
            execute(route, 'ip', 'addr', 'add', gateway + '/29', 'dev', interface)
            execute(route, 'ip', '-6', 'addr', 'add', gateway6 + '/64', 'dev', interface, 'nodad')
            execute(route, 'ip', 'link', 'set', interface, 'up')
            execute(route, 'ip', '-n', ns, 'addr', 'add', endpoint + '/29', 'dev', 'eth0')
            execute(route, 'ip', '-n', ns, '-6', 'addr', 'add', endpoint6 + '/64', 'dev', 'eth0', 'nodad')
            execute(route, 'ip', '-n', ns, 'link', 'set', 'eth0', 'up')
            execute(route, 'ip', '-n', ns, 'route', 'add', 'default', 'via', gateway)
            execute(route, 'ip', '-n', ns, '-6', 'route', 'add', 'default', 'via', gateway6)

        def socket_test(destination, port, *, namespace='app', allowed=True):
            prefix = ('ip', 'netns', 'exec', namespace) if namespace else ()
            execute(route, *prefix, 'python', '-c',
                    'import socket,sys; s=socket.create_connection((sys.argv[1],int(sys.argv[2])),1.25); assert s.recv(2)==b"ok"',
                    destination, str(port), expected=allowed)

        listener = '''import selectors,socket
s=selectors.DefaultSelector()
for port in (53,587,2525):
    listener=socket.create_server(('::',port),family=socket.AF_INET6,dualstack_ipv6=True)
    s.register(listener,selectors.EVENT_READ)
while True:
    for key,_ in s.select():
        connection,_=key.fileobj.accept()
        with connection: connection.sendall(b'ok')
'''
        docker('exec', '-d', route, 'ip', 'netns', 'exec', 'peer', 'python', '-c', listener)
        docker('exec', '-d', route, 'python', '-c', listener)
        execute(route, 'nft', '-f', '-', data=egress.baseline(app_ip, server_ip).encode())
        # The same earlier drop applies with later iptables and native nftables base chains present.
        execute(route, 'iptables', '-P', 'FORWARD', 'ACCEPT')
        execute(route, 'nft', '-f', '-', data=b'table inet docker_fixture {\n chain forwarding { type filter hook forward priority 0; policy accept; }\n}\n')
        socket_test(server_ip, 53)
        socket_test(server_ip, 587, allowed=False)
        socket_test(server_ip, 2525, allowed=False)
        socket_test(inside, 587, allowed=False)
        execute(route, 'nft', '-f', '-', data=f'add element inet {egress.TABLE} gmail4 {{ {server_ip} timeout 10s }}\n'.encode())
        socket_test(server_ip, 587)
        socket_test(server_ip, 2525, allowed=False)
        # Reinstall after a restart must begin with an empty, closed set.
        execute(route, 'nft', '-f', '-', data=egress.baseline(app_ip, server_ip).encode())
        socket_test(server_ip, 587, allowed=False)
        execute(route, 'nft', '-f', '-', data=f'add element inet {egress.TABLE} gmail4 {{ {server_ip} timeout 2s }}\n'.encode())
        socket_test(server_ip, 587)
        time.sleep(2.25)
        socket_test(server_ip, 587, allowed=False)
        socket_test(server6, 587, namespace=None)  # Listener and IPv6 route work from the other interface.
        socket_test(server6, 587, allowed=False)


def gateway_selection():
    image = 'fr-mt12-smtp-network-fixture:local'
    prefix = f'fr-mt12-smtp-gw-{RUN}'
    networks = []
    container = None
    try:
        for suffix, flags in (('internal', ('--internal',)),
                              ('egress', ('--opt', 'com.docker.network.bridge.enable_ip_masquerade=false'))):
            identifier = docker('network', 'create', '--label', f'{LABEL}={RUN}', *flags, prefix + '-' + suffix).decode().strip()
            assert re.fullmatch('[a-f0-9]{64}', identifier)
            networks.append(identifier)
        container = docker('run', '-d', '--rm', '--pull=never', '--network', networks[0], '--cap-drop', 'ALL',
                           '--label', f'{LABEL}={RUN}', '--name', prefix, image, 'sleep', '50').decode().strip()
        assert re.fullmatch('[a-f0-9]{64}', container)
        assert not json.loads(execute(container, 'ip', '-j', 'route', 'show', 'default'))
        docker('network', 'connect', '--gw-priority', '100', networks[1], container)
        info, = json.loads(docker('network', 'inspect', networks[1]))
        default, = json.loads(execute(container, 'ip', '-j', 'route', 'show', 'default'))
        assert default['gateway'] == info['IPAM']['Config'][0]['Gateway'] and not info['EnableIPv6']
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
    assert docker('info', '--format', '{{.OSType}}').strip() == b'linux'
    assert_compose()
    packets()
    gateway_selection()
    print(json.dumps({'composeAppOnly': True, 'nftPackets': True, 'restartClosed': True, 'ttlClosed': True,
                      'ipv6Denied': True, 'dockerGatewayPriority': True}))
