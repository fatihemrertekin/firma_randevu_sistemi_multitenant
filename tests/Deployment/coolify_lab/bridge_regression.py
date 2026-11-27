"""Exercise host and tenant reachability on the disposable Linux CI engine."""

from contextlib import ExitStack
import os
from pathlib import Path
import socket
import subprocess
import tempfile
from uuid import uuid4

from run import GATE, PYTHON, bridge_address, docker, inspect, network_ip, request, require, tls_rejected, wait_for


def main():
    require(os.environ.get('GITHUB_ACTIONS') == 'true' and os.environ.get('RUNNER_ENVIRONMENT') == 'github-hosted'
            and os.environ.get('GITHUB_EVENT_NAME') in {'pull_request', 'push'}
            and not os.environ.get('DOCKER_HOST') and not os.environ.get('DOCKER_CONTEXT')
            and docker('context', 'inspect', '--format', '{{.Endpoints.docker.Host}}').strip() == b'unix:///var/run/docker.sock',
            'Geçici GitHub-hosted Docker motoru gerekli.')
    print('Docker Engine', docker('version', '--format', '{{.Server.Version}}').decode().strip(), flush=True)
    docker('pull', '--quiet', PYTHON, timeout=120)
    prefix = 'fr-bridge-' + uuid4().hex[:12]
    with ExitStack() as resources:
        def network(suffix, *, internal=False):
            name = prefix + '-' + suffix
            docker('network', 'create', *(['--internal'] if internal else []), name)
            resources.callback(docker, 'network', 'rm', name)
            return name

        management = network('management', internal=True)
        identity, tenant_a, tenant_b = map(network, ('identity', 'a', 'b'))

        def container(net, options, command):
            ref = docker('run', '-d', '--network', net, '--memory', '48m', '--cap-drop', 'ALL', '--workdir', '/tmp',
                         *options, PYTHON, *command).decode().strip()
            resources.callback(docker, 'rm', '-f', ref)
            return ref

        http = ['python', '-m', 'http.server', '8080']
        legacy = container(management, ['-p', '127.0.0.1:18400:8080'], http)
        ip = bridge_address(inspect(legacy), management)
        wait_for(lambda: request(f'http://{ip}:8080', '/')[0] == 200, 15)
        with socket.socket() as probe:
            probe.settimeout(2)
            require(probe.connect_ex(('127.0.0.1', 18400)) != 0, 'Eski host portu beklenmedik biçimde erişilebilir.')
        print('Old internal-only HTTP: service healthy, runner loopback unreachable.', flush=True)

        manager = container(management, ['--network-alias', 'coolify'], http)
        manager_ip = bridge_address(inspect(manager), management)
        wait_for(lambda: request(f'http://{manager_ip}:8080', '/')[0] == 200, 15)
        folder = Path(resources.enter_context(tempfile.TemporaryDirectory()))
        ca, key = folder / 'cert.pem', folder / 'key.pem'
        subprocess.run(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1',
                        '-subj', '/CN=coolify-gate', '-addext', 'subjectAltName=DNS:coolify-gate',
                        '-keyout', str(key), '-out', str(ca)], check=True, capture_output=True, timeout=15)
        tls_server = """import http.server, ssl
server = http.server.HTTPServer(('', 9443), http.server.SimpleHTTPRequestHandler)
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain('/tls/cert.pem', '/tls/key.pem')
server.socket = context.wrap_socket(server.socket, server_side=True)
server.serve_forever()"""
        gate = container(management, ['--network-alias', 'coolify-gate', '--user', f'{os.getuid()}:{os.getgid()}',
                                      '-v', f'{folder}:/tls:ro'],
                         ['python', '-c', tls_server])
        gate_ip = bridge_address(inspect(gate), management)
        wait_for(lambda: request(GATE, '/', ca=ca, tls_peer=gate_ip)[0] == 200, 15)
        tls_rejected(GATE, gate_ip)
        tls_rejected('https://wrong-gate:9443', gate_ip, ca)
        for ref in (manager, gate):
            require(not any((inspect(ref)['NetworkSettings']['Ports'] or {}).values()), 'Beklenmeyen port yayını.')
        print('New bridge: HTTP 200, trusted TLS 200, wrong CA and hostname rejected, no published ports.', flush=True)

        clients = [container(net, [], http) for net in (tenant_a, tenant_b)]
        for connected in (False, True):
            targets = [('coolify', 8080), (manager_ip, 8080), ('coolify-gate', 9443), (gate_ip, 9443)]
            if connected:
                docker('network', 'connect', '--alias', 'coolify-gate', '--alias', 'wrong-gate', identity, gate)
                identity_ip = network_ip(inspect(gate), identity)
                targets.extend([('wrong-gate', 9443), (identity_ip, 9443)])
                require(request(GATE, '/', ca=ca, tls_peer=identity_ip)[0] == 200, 'İkinci geçit adresi hazır değil.')
                require(not any((inspect(gate)['NetworkSettings']['Ports'] or {}).values()), 'Kimlik ağı port yayınladı.')
            for ref in clients:
                wait_for(lambda: docker('exec', ref, 'python', '-c',
                                        "import socket; socket.create_connection(('127.0.0.1',8080),1).close()") == b'', 10)
                for host, port in targets:
                    docker('exec', ref, 'python', '-c', """import socket, sys
try: socket.create_connection((sys.argv[1], int(sys.argv[2])), 1).close()
except OSError: sys.exit(0)
sys.exit(1)""", host, str(port))
            print(f'A/B DNS and IP denial passed, identity connected={connected}.', flush=True)


if __name__ == '__main__':
    main()
