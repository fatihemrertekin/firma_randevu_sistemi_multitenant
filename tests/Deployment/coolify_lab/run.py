"""Run the real Coolify acceptance suite on the disposable Actions VM."""

import base64
import hashlib
import http.client
import ipaddress
import json
import os
import re
import secrets
import socket
import ssl
import stat
import subprocess
import sys
import time
from pathlib import Path
from uuid import uuid4

from preflight import (COOLIFY, CONFIG, FIRM_DB, HELPER, MANAGEMENT_DB, MANIFEST, PYTHON, REDIS, TRAEFIK, VERSION, enough,
                       execute, hosted_guard, measure, registry_evidence, require)
from report import Evidence

HERE = Path(__file__).resolve().parent
INSTANCE = 'fr-synthetic-mt-p2b'
OPERATOR = f'{INSTANCE}-operator'
FIXTURE = Path('.local/synthetic') / INSTANCE
PRIVATE = FIXTURE.resolve() / 'private'
GATE = 'https://coolify-gate:9443'
CONTROL = 'https://127.0.0.1:18453'
UUID = re.compile(r'[a-zA-Z0-9][a-zA-Z0-9-]{0,79}\Z')
FIRMS = ('a', 'b')
PROXY = 'fr-p2b-http'


def dc(*args, **kwargs):
    return execute(['docker', 'compose', '-p', INSTANCE, '-f', str(FIXTURE / 'compose.json'), *args], **kwargs)


def docker(*args, **kwargs):
    return execute(['docker', *args], **kwargs)


def private_file(path, data):
    path.write_text(data, encoding='utf-8')
    path.chmod(0o600)


def env_file(path):
    return dict(line.split('=', 1) for line in path.read_text(encoding='utf-8').splitlines())


def request(origin, path, token=None, method='GET', body=None, ca=None, host=None, tls_peer=None):
    _, address = origin.split('://', 1)
    if origin.startswith('https://'):
        context = ssl.create_default_context(cafile=ca)
        conn = http.client.HTTPSConnection(address, timeout=6, context=context)
    else:
        require(tls_peer is None, 'TLS hedefi için HTTPS gerekli.')
        conn = http.client.HTTPConnection(address, timeout=6)
    headers = {'Accept': 'application/json'}
    if host:
        headers['Host'] = host
    if token is not None:
        headers['Authorization'] = f'Bearer {token}'
    if body is not None:
        headers['Content-Type'] = 'application/json'
    try:
        if tls_peer is not None:
            # Connect to the inspected bridge address, while verifying the DNS SAN and sending SNI.
            with socket.create_connection((tls_peer, conn.port), timeout=6) as peer:
                conn.sock = context.wrap_socket(peer, server_hostname=conn.host)
        conn.request(method, path, None if body is None else json.dumps(body), headers)
        result = conn.getresponse()
        payload = result.read(512 * 1024 + 1)
        require(len(payload) <= 512 * 1024, 'Laboratuvar HTTP yanıt sınırı aşıldı.')
        return result.status, payload
    finally:
        conn.close()


def status(call, expected):
    code, data = call
    require(code == expected, f'Beklenen HTTP {expected}, gözlenen HTTP {code}.')
    return data


def wait_for(action, seconds=150):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        try:
            if action():
                return
        except (OSError, RuntimeError, http.client.HTTPException, subprocess.SubprocessError):
            pass
        time.sleep(2)
    raise RuntimeError('Hazır olma süresi aşıldı.')


def mkdir(path, mode=0o700):
    path.mkdir(parents=True, mode=mode, exist_ok=True)


def cluster(work):
    def image_build(name, dockerfile):
        image = 'fr-p2b-' + name + ':lab'
        docker('build', '--file', dockerfile, '--tag', image, '.', timeout=720)
        return docker('image', 'inspect', image, '--format', '{{.Id}}').decode().strip()

    require(enough(measure()), 'Build için kaynak bütçesi yetersiz.')
    app = image_build('app', 'deploy/Dockerfile')
    operator = image_build('operator', 'deploy/Dockerfile.operator')
    docker('pull', '--quiet', FIRM_DB, timeout=120)
    pg = docker('image', 'inspect', FIRM_DB, '--format', '{{.Id}}').decode().strip()
    execute(['dotnet', 'tool', 'restore'], timeout=180)
    execute(['dotnet', 'restore', 'src/Server/Server.csproj', '--locked-mode'], timeout=180)
    execute(['dotnet', 'build', 'src/Server/Server.csproj', '--no-restore', '--disable-build-servers'], timeout=180)
    execute([sys.executable, '-B', 'deploy/initialize_synthetic.py', '--instance', INSTANCE, '--ports',
             '18451', '18452', '18453', '--app-image', app, '--operator-image', operator, '--postgres-image', pg], timeout=400)
    execute(['npm', 'ci', '--ignore-scripts', '--prefix', 'tests/Web.E2E'], timeout=180)
    execute(['tests/Web.E2E/node_modules/.bin/playwright', 'install', 'chromium'], timeout=240,
            env=dict(os.environ, PLAYWRIGHT_BROWSERS_PATH=str(work / 'browser')))
    require(min(measure()['docker_free_mib'], measure()['work_free_mib']) >= 4096, 'Kurulum öncesi en az 4 GiB alan kalmalı.')


def bind(path, target):
    return dict(type='bind', source=str(path), target=target, read_only=True)


SEED_DIAGNOSTIC = re.compile(
    rb'P2B_SEED last=([a-z-]+) step=([a-z-]+) class=([A-Za-z][A-Za-z0-9_\\]{0,127}) sqlstate=([0-9A-Z]{5}|n/a)'
)
SEED_STEPS = {
    b'none', b'bootstrap', b'input', b'api-settings', b'revoke-token', b'counts', b'user', b'teams',
    b'memberships', b'ssh-keys', b'server-primary', b'server-settings', b'server-empty', b'server-foreign',
    b'observer-settings', b'project', b'environment', b'destination', b'application', b'postgresql',
    b'token-read', b'token-revocable', b'token-scoped', b'token-setup', b'commit', b'encode',
}


def checked_command(operation, args, *, data=None, timeout=30, seed_diagnostics=False):
    def failure(category, code='n/a'):
        return RuntimeError(f'{operation} [category={category}, exit={code}]')

    try:
        result = subprocess.run(args, input=data, capture_output=True, timeout=timeout)
    except subprocess.TimeoutExpired:
        raise failure('timeout') from None
    except FileNotFoundError:
        raise failure('command-not-found') from None
    except PermissionError:
        raise failure('permission-denied') from None
    except OSError:
        raise failure('os-error') from None
    if result.returncode:
        if seed_diagnostics:
            for line in result.stderr.splitlines():
                match = SEED_DIAGNOSTIC.fullmatch(line)
                if match and set(match.groups()[:2]) <= SEED_STEPS:
                    last, step, error_class, state = (value.decode('ascii') for value in match.groups())
                    raise RuntimeError(f'{operation} [category=seed-error, exit={result.returncode}, '
                                       f'last={last}, step={step}, class={error_class}, sqlstate={state}]')
        stderr = result.stderr.lower()
        categories = (
            ('permission-denied', (b'permission denied', b'operation not permitted')),
            ('image-unavailable', (b'manifest unknown', b'pull access denied', b'failed to resolve reference', b'toomanyrequests')),
            ('healthcheck', (b'unhealthy', b'health check', b'healthcheck')),
            ('invalid-configuration', (b'validating ', b'env file', b'invalid compose project')),
            ('network', (b'connection refused', b'no route to host', b'network is unreachable', b'address already in use')),
        )
        category = next((name for name, markers in categories if any(marker in stderr for marker in markers)), 'command-failed')
        raise failure(category, result.returncode)
    return result.stdout


def compose_coolify(work, *args, timeout=240):
    return checked_command(f'coolify-compose-{args[0]}',
                           ['docker', 'compose', '-p', 'fr-p2b-management', '-f', str(work / 'management.json'), *args],
                           timeout=timeout)


def management_environment(management, values):
    runner_env = management / 'compose.env'
    container_env = management / 'coolify.env'
    private_file(runner_env, '\n'.join(f'{key}={value}' for key, value in values.items()) + '\n')
    checked_command('coolify-install-container-env',
                    ['sudo', '-n', 'install', '-o', '9999', '-g', '9999', '-m', '0600', '--', str(runner_env), str(container_env)])
    runner_info, container_info = runner_env.lstat(), container_env.lstat()
    require(stat.S_ISREG(runner_info.st_mode) and stat.S_IMODE(runner_info.st_mode) == 0o600
            and runner_info.st_uid == os.geteuid() and os.access(runner_env, os.R_OK),
            'coolify-compose-env [category=permission-denied, exit=n/a]')
    require(stat.S_ISREG(container_info.st_mode) and stat.S_IMODE(container_info.st_mode) == 0o600
            and (container_info.st_uid, container_info.st_gid) == (9999, 9999),
            'coolify-container-env [category=permission-denied, exit=n/a]')
    return str(runner_env), bind(container_env, '/var/www/html/.env')


def bridge_address(row, network):
    bridge = json.loads(docker('network', 'inspect', network))[0]
    endpoint = row['NetworkSettings']['Networks'].get(network, {})
    require(bridge['Driver'] == 'bridge' and bridge['Internal'] and endpoint.get('NetworkID') == bridge['Id'],
            'bridge-address [category=unexpected-network, exit=n/a]')
    ip = ipaddress.IPv4Address(endpoint['IPAddress'])
    ranges = ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16')
    require(any(ip in ipaddress.ip_network(block) for block in ranges)
            and any(ip in ipaddress.ip_network(cfg['Subnet']) for cfg in bridge['IPAM']['Config'])
            and all(str(ip) != cfg.get('Gateway') for cfg in bridge['IPAM']['Config'])
            and bridge['Containers'].get(row['Id'], {}).get('IPv4Address', '').split('/')[0] == str(ip),
            'bridge-address [category=invalid-address, exit=n/a]')
    return str(ip)


def management_diagnostics(work):
    services = {}
    for name in ('coolify', 'coolify-gate', 'postgres', 'redis'):
        try:
            ref = compose_coolify(work, 'ps', '-aq', name).decode().strip()
            if not ref:
                services[name] = {'state': 'absent'}
                continue
            row = inspect(ref)
            settings = row['NetworkSettings']
            services[name] = dict(state=row['State']['Status'], health=row['State'].get('Health', {}).get('Status', 'none'),
                                  networks=[n if n == 'coolify' else 'unexpected' for n in settings['Networks']],
                                  published=[dict(port=p, host_ip=str(ipaddress.ip_address(b['HostIp'])),
                                                  host_port=int(b['HostPort']))
                                             for p, bindings in (settings['Ports'] or {}).items() for b in bindings or []])
        except (RuntimeError, ValueError, KeyError, OSError, subprocess.SubprocessError):
            services[name] = {'state': 'unavailable'}
    return services


def setup_management(work, diagnostics):
    checked_command('coolify-network-create', ['docker', 'network', 'create', '--internal', '--label', 'fr.coolify.lab=management', 'coolify'])
    (work / 'management-network').touch()
    gateway = checked_command('coolify-network-gateway',
                              ['docker', 'network', 'inspect', 'coolify', '--format', '{{(index .IPAM.Config 0).Gateway}}']).decode().strip()
    try:
        private_gateway = ipaddress.IPv4Address(gateway).is_private
    except ValueError:
        private_gateway = False
    require(private_gateway, 'coolify-network-gateway [category=invalid-private-gateway, exit=n/a]')
    # Docker's internal bridge still exposes its own gateway to attached containers.
    ssh = work / 'ssh'
    mkdir(ssh)
    for name in ('coolify', 'foreign', 'host'):
        checked_command(f'coolify-ssh-keygen-{name}', ['ssh-keygen', '-q', '-t', 'ed25519', '-N', '', '-f', str(ssh / name)])
    checked_command('coolify-ssh-runtime-directory', ['sudo', '-n', 'install', '-d', '-m', '0755', '/run/sshd'])
    checked_command('coolify-sshd-start',
                    ['sudo', '-n', '/usr/sbin/sshd', '-f', '/dev/null', '-p', '18422', '-h', str(ssh / 'host'), '-o', f'ListenAddress={gateway}',
             '-o', f'PidFile={ssh / "pid"}', '-o', f'AuthorizedKeysFile={ssh / "coolify.pub"}', '-o', 'StrictModes=no',
             '-o', 'PasswordAuthentication=no', '-o', 'KbdInteractiveAuthentication=no', '-o', 'DisableForwarding=yes',
             '-o', 'PermitRootLogin=prohibit-password', '-o', 'UsePAM=yes', '-o', 'AllowUsers=root'])
    listeners = checked_command('coolify-sshd-listener', ['ss', '-Hlnt', 'sport = :18422']).decode().splitlines()
    require(len(listeners) == 1 and f'{gateway}:18422' in listeners[0].split(),
            'coolify-sshd-listener [category=invalid-listener, exit=n/a]')
    known_hosts = ssh / 'known_hosts'
    host_key = ' '.join((ssh / 'host.pub').read_text().split()[:2])
    private_file(known_hosts, f'[{gateway}]:18422 {host_key}\n')
    checked_command('coolify-ssh-authentication', ['ssh', '-p', '18422', '-i', str(ssh / 'coolify'), '-o', f'UserKnownHostsFile={known_hosts}',
             '-o', 'StrictHostKeyChecking=yes', '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=3', f'root@{gateway}', 'true'])
    # Coolify writes managed Compose files by SSH to its standard host directory.
    checked_command('coolify-ssh-services-directory', ['sudo', '-n', 'install', '-d', '-m', '0755', '/data/coolify/services'])
    cert = work / 'cert'
    mkdir(cert)
    checked_command('coolify-tls-ca', ['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=P2B fixture CA',
             '-keyout', str(cert / 'ca.key'), '-out', str(cert / 'ca.pem')])
    checked_command('coolify-tls-key', ['openssl', 'req', '-newkey', 'rsa:2048', '-nodes', '-subj', '/CN=coolify-gate',
             '-keyout', str(cert / 'leaf.key'), '-out', str(cert / 'leaf.csr')])
    extensions = cert / 'extensions'
    private_file(extensions, 'subjectAltName=DNS:coolify-gate\nextendedKeyUsage=serverAuth\n')
    checked_command('coolify-tls-sign', ['openssl', 'x509', '-req', '-in', str(cert / 'leaf.csr'), '-CA', str(cert / 'ca.pem'), '-CAkey', str(cert / 'ca.key'),
             '-CAcreateserial', '-days', '1', '-extfile', str(extensions), '-out', str(cert / 'leaf.pem')])
    ca = cert / 'ca.pem'
    cert.joinpath('leaf.key').chmod(0o400)
    checked_command('coolify-tls-key-owner', ['sudo', '-n', 'chown', '65534:65534', str(cert / 'leaf.key')])
    cert.joinpath('leaf.pem').chmod(0o444)
    ca.chmod(0o444)
    management = work / 'management'
    mkdir(management)
    dirs = ['ssh', 'applications', 'databases', 'services', 'backups', 'images']
    for name in dirs:
        mkdir(management / name)
    checked_command('coolify-storage-owner', ['sudo', '-n', 'chown', '9999:9999', *[str(management / name) for name in dirs]])
    db_password, redis_password = secrets.token_hex(24), secrets.token_hex(24)
    env = dict(APP_ID=secrets.token_hex(16), APP_NAME='Coolify-P2B', APP_ENV='production', APP_DEBUG='false', APP_URL='http://coolify:8080',
               AUTOUPDATE='false', APP_KEY='base64:' + base64.b64encode(secrets.token_bytes(32)).decode(),
               DB_HOST='postgres', DB_USERNAME='coolify', DB_DATABASE='coolify', DB_PASSWORD=db_password,
               REDIS_HOST='redis', REDIS_PASSWORD=redis_password, HELPER_IMAGE='fr-p2b-coolify-helper',
               ROOT_USERNAME='P2BFixture', ROOT_USER_EMAIL='coolify-lab-root@example.test',
               ROOT_USER_PASSWORD='Aa!' + secrets.token_hex(24),
               PUSHER_APP_ID=secrets.token_hex(12), PUSHER_APP_KEY=secrets.token_hex(16), PUSHER_APP_SECRET=secrets.token_hex(24),
               PHP_FPM_PM_MAX_SPARE_SERVERS='2')
    runner_env, container_env = management_environment(management, env)
    data = {
        'networks': {'management': {'name': 'coolify', 'external': True}},
        'volumes': {'management-db': {}, 'management-redis': {}},
        'services': {
            'coolify': dict(image=COOLIFY, container_name='coolify', networks=['management'], mem_limit='1536m',
                           env_file=[runner_env],
                           volumes=[container_env, *[
                               f'{management / name}:/var/www/html/storage/app/{name}' for name in dirs]],
                           healthcheck=dict(test=['CMD-SHELL', 'curl -fsS http://127.0.0.1:8080/api/health && curl -fsS http://127.0.0.1:6001/up'],
                                            interval='5s', timeout='2s', start_period='1m', retries=24),
                           depends_on={'postgres': {'condition': 'service_healthy'}, 'redis': {'condition': 'service_healthy'}}),
            'postgres': dict(image=MANAGEMENT_DB, networks=['management'], mem_limit='384m',
                             environment=dict(POSTGRES_USER='coolify', POSTGRES_DB='coolify', POSTGRES_PASSWORD=db_password),
                             volumes=['management-db:/var/lib/postgresql/data'],
                             healthcheck=dict(test=['CMD', 'pg_isready', '-h', '127.0.0.1', '-U', 'coolify', '-d', 'coolify'],
                                              interval='2s', timeout='2s', retries=30)),
            'redis': dict(image=REDIS, networks=['management'], mem_limit='128m',
                          command=['redis-server', '--requirepass', redis_password], volumes=['management-redis:/data'],
                          environment={'REDISCLI_AUTH': redis_password},
                          healthcheck=dict(test=['CMD-SHELL', 'redis-cli ping | grep -qx PONG'], interval='2s', timeout='2s', retries=30)),
            'coolify-gate': dict(image=PYTHON, container_name='fr-p2b-coolify-gate', networks=['management'],
                                read_only=True, user='65534:65534', cap_drop=['ALL'],
                                security_opt=['no-new-privileges:true'], mem_limit='96m', command=['python', '-B', '/gate.py'],
                                volumes=[bind(HERE / 'gate.py', '/gate.py'), bind(cert / 'leaf.pem', '/cert/leaf.pem'),
                                         bind(cert / 'leaf.key', '/cert/leaf.key')]),
        },
    }
    private_file(work / 'management.json', json.dumps(data))
    compose_coolify(work, 'config', '--quiet', timeout=30)
    # Coolify and fixture images are pulled only by platform manifest digest.
    checked_command('coolify-image-pull', ['docker', 'pull', '--quiet', COOLIFY], timeout=180)
    checked_command('coolify-helper-pull', ['docker', 'pull', '--quiet', HELPER], timeout=150)
    checked_command('coolify-helper-tag', ['docker', 'tag', HELPER, 'fr-p2b-coolify-helper:1.0.19'])
    image = json.loads(checked_command('coolify-image-inspect', ['docker', 'image', 'inspect', COOLIFY]))[0]
    require(pinned_image(image), 'coolify-image-inspect [category=digest-mismatch, exit=n/a]')
    compose_coolify(work, 'up', '-d', '--wait', '--wait-timeout', '150')
    web = 'http://' + bridge_address(inspect('coolify'), 'coolify') + ':8080'
    gate_ip = bridge_address(inspect('fr-p2b-coolify-gate'), 'coolify')

    def http_ready():
        try:
            code, _ = request(web, '/api/health')
        except (OSError, http.client.HTTPException) as error:
            diagnostics['http'] = type(error).__name__
            return False
        diagnostics['http'] = code
        return code == 200

    try:
        wait_for(http_ready)
    except RuntimeError:
        raise RuntimeError('coolify-http-readiness [category=timeout, exit=n/a]') from None
    checked_command('coolify-fixture-copy', ['docker', 'cp', str(HERE / 'seed.php'), 'coolify:/tmp/p2b-seed.php'])
    canary = secrets.token_hex(32)
    result = seed('seed', ssh_key=(ssh / 'coolify').read_text(), foreign_ssh_key=(ssh / 'foreign').read_text(), host_key=host_key,
                  ssh_host=gateway, canary=canary, user_password=secrets.token_hex(32))
    require(all(isinstance(result.get(key), str) and re.fullmatch(r'[0-9]+\|[A-Za-z0-9_]+', result[key])
                for key in ('read', 'revoked', 'scoped', 'setup')),
            'coolify-fixture-seed [category=invalid-token-shape, exit=0]')
    result.update(canary=canary, web=web, gate_ip=gate_ip)
    for key in ('server', 'empty', 'foreign', 'project', 'environment', 'application', 'database'):
        value = result.get(key)
        require(isinstance(value, str) and UUID.fullmatch(value), 'coolify-fixture-seed [category=invalid-identifier, exit=0]')
    runtime = json.loads(checked_command('coolify-container-inspect', ['docker', 'inspect', 'coolify']))[0]
    require(runtime['Config']['Image'] == COOLIFY and runtime['Image'] == image['Id'],
            'coolify-container-inspect [category=digest-mismatch, exit=n/a]')
    return result, ca, image['Id']


def pinned_image(image):
    return (image['Id'] in {CONFIG, MANIFEST} and image['Architecture'] == 'amd64' and image['Os'] == 'linux'
            and any(ref.endswith('@' + MANIFEST) for ref in image['RepoDigests']))


def seed(action, **fields):
    operation = f'coolify-fixture-{action}'
    payload = checked_command(operation, ['docker', 'exec', '-i', 'coolify', 'php', '/tmp/p2b-seed.php'],
                              data=json.dumps(dict(action=action, **fields)).encode(), seed_diagnostics=True)
    require(payload.strip(), f'{operation} [category=empty-output, exit=0]')
    try:
        result = json.loads(payload)
    except ValueError:
        raise RuntimeError(f'{operation} [category=invalid-json, exit=0]') from None
    require(isinstance(result, dict), f'{operation} [category=unexpected-json-type, exit=0]')
    if action == 'counts':
        require(set(result) == {'services', 'applications', 'databases', 'deployments'}
                and all(type(value) is int and value >= 0 for value in result.values()),
                f'{operation} [category=invalid-counts, exit=0]')
    return result


def api(info, path, token, method='GET', body=None):
    return request(info['web'], '/api/v1' + path, token, method, body)


def server_path(uuid):
    require(UUID.fullmatch(uuid), 'Geçersiz uzak UUID.')
    return f'/servers/{uuid}?resources=true'


def tls_rejected(host, peer, ca=None):
    try:
        request(host, '/api/v1/version', ca=ca, tls_peer=peer)
    except ssl.SSLCertVerificationError as error:
        if ca is not None:
            require(error.verify_code == 62, 'Beklenen TLS hostname reddi gözlenmedi.')
        return
    raise RuntimeError('Beklenen TLS reddi gerçekleşmedi.')


def api_suite(e, info, ca):
    read, server, empty, foreign = (info[key] for key in ('read', 'server', 'empty', 'foreign'))
    version = '/version'
    path = server_path(server)
    get = lambda suffix=path, token=read: api(info, suffix, token)
    e.test('D01', lambda: (seed('api', enabled=False), status(get(version), 403)))
    e.test('D02', lambda: (seed('api', enabled=True), status(get(version), 200)))
    e.test('D03', lambda: (status(get(version), 200), status(get(), 200)), server)
    e.test('D04', lambda: status(get(version, '1|not-a-lab-token'), 401))

    def revoked():
        status(get(version, info['revoked']), 200)
        seed('revoke')
        status(get(version, info['revoked']), 401)

    e.test('D05', revoked)
    e.test('D06', lambda: (status(get(version, info['scoped']), 200), status(get(path, info['scoped']), 403)), server)
    e.test('D07', lambda: status(get(server_path(foreign)), 404), foreign)
    e.test('D08', lambda: status(get(), 200), server)
    unknown = uuid4().hex
    e.test('D09', lambda: status(get(server_path(unknown)), 404), unknown)

    def inventory(target):
        return json.loads(status(get(server_path(target)), 200))

    def identity():
        a, b = inventory(server), inventory(empty)
        require(a['uuid'] == server and b['uuid'] == empty and a['name'] == b['name'], 'UUID ve ad ayrımı sağlanmadı.')

    def blank():
        require(inventory(empty)['resources'] == [], 'Boş envanter dönmedi.')

    def kinds():
        rows = {(item['uuid'], item['type']) for item in inventory(server)['resources']}
        require({(info['application'], 'application'), (info['database'], 'standalone-postgresql')} <= rows,
                'Beklenen kaynak türleri dönmedi.')

    def raw_version():
        require(status(get(version), 200) == VERSION.encode(), 'Ham sürüm gövdesi beklenenden farklı.')

    def schema():
        row = inventory(server)
        require(row['uuid'] == server and isinstance(row['name'], str) and isinstance(row['resources'], list),
                'Sunucu JSON sözleşmesi uyuşmadı.')
        fields = ('uuid', 'name', 'type', 'created_at', 'updated_at', 'status')
        require(all(type(item['id']) is int and all(isinstance(item[key], str) for key in fields)
                    and UUID.fullmatch(item['uuid']) for item in row['resources']), 'Kaynak JSON sözleşmesi uyuşmadı.')

    def budget():
        started = time.monotonic()
        require(status(request(GATE, '/api/v1/version', read, ca=ca, tls_peer=info['gate_ip']), 200) == VERSION.encode(), 'TLS sürüm yanıtı uyuşmadı.')
        status(request(GATE, '/api/v1' + path, read, ca=ca, tls_peer=info['gate_ip']), 200)
        elapsed = time.monotonic() - started
        require(elapsed < 3, f'İki HTTPS çağrısı {elapsed:.3f} saniye sürdü.')
        return f'İki TLS okuması HTTP 200, toplam {elapsed:.3f} saniye'

    e.test('D10', identity, server, empty)
    e.test('D11', blank, empty)
    e.test('D12', kinds, info['application'], info['database'])
    e.test('D13', raw_version)
    e.test('D14', schema, server)
    e.test('D16', lambda: tls_rejected(GATE, info['gate_ip']))
    e.test('D17', lambda: tls_rejected('https://wrong-gate:9443', info['gate_ip'], ca))
    e.test('D18', budget, server)


def install_control(work, info, ca, firms):
    role = secrets.token_hex(32)
    for name in ('check-target', 'install', 'migrations', 'bootstrap-server'):
        dc('cp', f'deploy/operator-control/{name}.sql', f'db-i:/tmp/{name}.sql')
    dc('exec', '-T', 'db-i', 'psql', '-Xq', '-U', 'postgres', '-d', 'operator_identity', '-v', 'ON_ERROR_STOP=1',
       data=(f"CREATE ROLE operator_control_user LOGIN PASSWORD '{role}';\n"
             "CREATE ROLE operator_control_migrator LOGIN;\n"
             "GRANT CONNECT, CREATE ON DATABASE operator_identity TO operator_control_migrator;\n"
             "GRANT CONNECT ON DATABASE operator_identity TO operator_control_user;\n").encode())
    command = ['exec', '-T', 'db-i', 'psql', '-Xq', '-U', 'operator_control_migrator', '-d', 'operator_identity',
               '-v', 'database_name=operator_identity', '-v', f'instance_id={INSTANCE}-operator']
    dc(*command, '-f', '/tmp/install.sql')
    rows = {}
    for code, label, uuid, ref in [('real', 'Gerçek Coolify', info['server'], 'p2b-read'),
                                  ('wrong', 'Yanlış UUID', uuid4().hex, 'p2b-read'),
                                  ('tls', 'Yanlış TLS adı', info['empty'], 'p2b-tls')]:
        rows[code] = str(uuid4())
        dc(*command, '-v', f'server_id={rows[code]}', '-v', f'code={code}', '-v', f'display_name={label}',
           '-v', f'coolify_server_uuid={uuid}', '-v', f'management_reference={ref}', '-f', '/tmp/bootstrap-server.sql')
    env = env_file(PRIVATE / 'operator.env')
    for index, suffix in enumerate(FIRMS):
        key = f'SubscriptionTargets__{index}__ConnectionString'
        env[key] = env[key].replace(f'Host=db-{suffix};', f"Host={firms[suffix]['hostname']};").replace(
            'Root Certificate=/tls/ca.pem', 'Root Certificate=/tls/firm-ca.pem')
    env.update({'ConnectionStrings__OperatorControl': f'Host=db-i;Database=operator_identity;Username=operator_control_user;Password={role};SSL Mode=VerifyFull;Root Certificate=/tls/ca.pem;GSS Encryption Mode=Disable;Timeout=3',
                'Operator__Coolify__p2b-read__BaseUrl': 'https://coolify-gate:9443',
                'Operator__Coolify__p2b-tls__BaseUrl': 'https://wrong-gate:9443',
                'Operator__Coolify__p2b-read__ApiTokenSecretReference': 'read',
                'Operator__Coolify__p2b-tls__ApiTokenSecretReference': 'read',
                'Operator__CoolifySecrets__read': info['read'], 'SSL_CERT_FILE': '/tls/coolify-ca.pem'})
    private_file(PRIVATE / 'operator.env', ''.join(f'{k}={v}\n' for k, v in env.items()))
    compose_file = FIXTURE / 'compose.json'
    compose = json.loads(compose_file.read_text())
    compose['services']['operator']['volumes'].extend([bind(ca, '/tls/coolify-ca.pem'),
                                                      bind(work / 'firms-ca.pem', '/tls/firm-ca.pem')])
    compose['services']['operator']['networks'] = ['a', 'b', 'identity']
    private_file(compose_file, json.dumps(compose))
    docker('network', 'connect', '--alias', 'coolify-gate', '--alias', 'wrong-gate', f'{INSTANCE}-identity', 'fr-p2b-coolify-gate')
    dc('up', '-d', '--no-deps', '--force-recreate', 'operator')
    bindings = inspect(OPERATOR)['NetworkSettings']['Ports']
    require({p: b for p, b in bindings.items() if b} == {'8443/tcp': [{'HostIp': '127.0.0.1', 'HostPort': '18453'}]},
            'Operator portu beklenen loopback adresine bağlı değil.')
    wait_for(lambda: request(CONTROL, '/health/ready', ca=PRIVATE / 'ca.pem')[0] == 200)
    credentials = env_file(PRIVATE / 'operator-bootstrap.env')
    tls = execute(['openssl', 'pkcs12', '-in', str(PRIVATE / 'operator.pfx'),
                   '-passin', f'file:{PRIVATE / "tls-password"}', '-clcerts', '-nokeys'])
    pem = execute(['openssl', 'x509', '-pubkey', '-noout'], data=tls)
    der = execute(['openssl', 'pkey', '-pubin', '-outform', 'DER'], data=pem)
    private_file(work / 'browser.json', json.dumps(dict(ids=rows, spki=base64.b64encode(hashlib.sha256(der).digest()).decode(),
                                                       email=credentials['OPERATOR_BOOTSTRAP_EMAIL'],
                                                       password=credentials['OPERATOR_BOOTSTRAP_PASSWORD'], canary=info['canary'])))
    return rows


def inspect(ref):
    return json.loads(docker('inspect', ref))[0]


def project_containers(uuid, *, running=True):
    require(UUID.fullmatch(uuid), 'Coolify Compose proje kimliği geçersiz.')
    return docker('ps', '-q' if running else '-aq', '--no-trunc', '--filter',
                  f'label=com.docker.compose.project={uuid}').decode().splitlines()


def compose_payload(compose):
    return dict(docker_compose_raw=base64.b64encode(json.dumps(compose).encode()).decode())


def create_service(info, name, compose):
    payload = dict(name=name, project_uuid=info['project'], environment_uuid=info['environment'],
                   server_uuid=info['server'], instant_deploy=False, connect_to_docker_network=False,
                   redact_all_env_values_in_logs=True, **compose_payload(compose))
    uuid = json.loads(status(api(info, '/services', info['setup'], 'POST', payload), 201))['uuid']
    require(UUID.fullmatch(uuid), 'Coolify yeni hizmet kimliği geçersiz.')
    return uuid


def read_only_boundary(info, projects):
    uuid = create_service(info, 'P2B permission probe', {'services': {'probe': dict(image=PYTHON, command=['sleep', '30'])}})
    projects.append(uuid)
    path = f'/services/{uuid}'
    before = seed('counts')
    original = json.loads(status(api(info, path, info['read']), 200))
    require(not project_containers(uuid, running=False), 'Yetki probu başlangıçta çalışıyor.')
    for method, endpoint, data in [('PATCH', path, {'name': 'forbidden-change'}),
                                   ('POST', f'{path}/start', {}),
                                   ('POST', '/deploy', {'uuid': uuid}),
                                   ('DELETE', path, None)]:
        status(api(info, endpoint, info['read'], method, data), 403)
    now = json.loads(status(api(info, path, info['read']), 200))
    require(seed('counts') == before and original == now and not project_containers(uuid, running=False),
            'Yetki isteğinden sonra kaynak veya deployment değişti.')
    return 'PATCH, POST start, POST deploy ve DELETE HTTP 403. Kaynak sayıları ve çalışma durumu aynı.'


def psql(ref, sql, *, user='postgres', password=None, host=None):
    # Keep SQL errors and credentials in memory. Evidence is constructed from fixed messages only.
    command = ['docker', 'exec', '-i']
    if password is not None:
        command.extend(['-e', 'PGPASSWORD=' + password])
    command.extend([ref, 'psql', '-XAtq', '-v', 'ON_ERROR_STOP=1', '-U', user, '-d', host or 'firma_randevu'])
    return subprocess.run(command, input=sql.encode(), capture_output=True, timeout=15)


def sql_ok(ref, sql, **kwargs):
    result = psql(ref, sql, **kwargs)
    require(result.returncode == 0, 'Sentetik PostgreSQL SQL işlemi başarısız.')
    return result.stdout.decode().strip()


def sql_rejected(ref, sql, message, **kwargs):
    result = psql(ref, sql, **kwargs)
    require(result.returncode != 0 and message in result.stderr, 'Beklenen PostgreSQL reddi gerçekleşmedi.')


def start_proxy(work):
    docker('network', 'create', '--internal', '--label', 'fr.coolify.lab=proxy', PROXY)
    (work / 'proxy-network').touch()
    http = {'routers': {}, 'services': {}}
    for firm in FIRMS:
        http['routers'][firm] = dict(rule=f'Host(`firm-{firm}.lab.test`)', service=firm)
        http['services'][firm] = dict(loadBalancer=dict(servers=[{'url': f'http://app-{firm}:8080'}]))
    routes = work / 'traefik.yml'
    private_file(routes, json.dumps({'http': http}))
    routes.chmod(0o444)
    docker('create', '--name', 'coolify-proxy', '--network', PROXY, '--memory', '128m',
           '--mount', f'type=bind,src={routes},dst=/routes.yml,readonly',
           TRAEFIK, '--entryPoints.fixture.address=:8080', '--providers.file.filename=/routes.yml', '--api=false', timeout=120)
    (work / 'proxy-created').touch()
    docker('start', 'coolify-proxy')


def setup_firms(work, info, projects):
    original = json.loads((FIXTURE / 'compose.json').read_text())
    firms = {}
    start_proxy(work)
    tenant_ca = work / 'firms-ca.pem'
    ca_key = work / 'firms-ca.key'
    execute(['openssl', 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '1', '-subj', '/CN=P2B tenant CA',
             '-keyout', str(ca_key), '-out', str(tenant_ca)])
    tenant_ca.chmod(0o444)
    for suffix in FIRMS:
        label = f'{INSTANCE}-{suffix}'
        migrator, migrator_password = f'migration_{suffix}', secrets.token_hex(24)
        fixture_id, record = uuid4().hex, uuid4().hex
        firm = dict(id=fixture_id, record=record, migrator=migrator, migration_password=migrator_password, suffix=suffix)
        firm['billing_password'] = re.search(r'Password=([^;]+);', env_file(PRIVATE / 'operator.env')[
            f'SubscriptionTargets__{FIRMS.index(suffix)}__ConnectionString'])[1]
        services = {}
        tenant_network = original['networks'][suffix]['name']
        cert = work / f'db-{suffix}.pem'
        key = work / f'db-{suffix}.key'
        for kind, image in [('app', 'fr-p2b-app:lab'), ('db', FIRM_DB)]:
            name = f'{kind}-{suffix}'
            service = original['services'][name].copy()
            service.pop('container_name')
            service['environment'] = service['environment'] | env_file(Path(service.pop('env_file')[0]))
            service['image'] = image
            service['volumes'] = [entry for entry in service['volumes'] if isinstance(entry, str)]
            if kind == 'app':
                service['environment']['Release__Instance'] = label
                service['networks'] = {suffix: {'aliases': [name]}}
                service['networks']['http'] = {'aliases': [name]}
                service['volumes'].append(bind(tenant_ca, '/tls/ca.pem'))
                firm['runtime_password'] = re.search(r'Password=([^;]+);', service['environment']['ConnectionStrings__AppDatabase'])[1]
                service.pop('ports')
            else:
                service.pop('networks')
                # The pinned Coolify parser otherwise joins every service to the UUID network and connects Traefik.
                service['network_mode'] = tenant_network
                service['volumes'].extend([bind(cert, '/tls/db.crt'), bind(key, '/tls/db.key'), bind(tenant_ca, '/tls/ca.pem')])
            services[name] = service
        networks = {suffix: {'name': tenant_network, 'external': True}, 'http': {'name': PROXY, 'external': True}}
        volumes = {name: {} for name in (f'db_{suffix}', f'keys_{suffix}')}
        firm['network'] = tenant_network
        firm['compose'] = dict(services=services, networks=networks, volumes=volumes)
        firm['cert'], firm['key'] = cert, key
        firms[suffix] = firm
    # Reuse the tenant network, then provision fresh database and key volumes through Coolify.
    for command in [('stop',), ('rm', '-f')]:
        dc(*command, 'app-a', 'app-b', 'db-a', 'db-b', timeout=100)
    for suffix, firm in firms.items():
        compose = firm.pop('compose')
        uuid = create_service(info, f'P2B firm {suffix.upper()}', compose)
        projects.append(uuid)
        firm['uuid'] = uuid
        hostname = f'db-{suffix}-{uuid}'
        firm['hostname'] = hostname
        csr = work / f'db-{suffix}.csr'
        extension = work / f'db-{suffix}.ext'
        private_file(extension, f'subjectAltName=DNS:{hostname}\nextendedKeyUsage=serverAuth\n')
        execute(['openssl', 'req', '-newkey', 'rsa:2048', '-nodes', '-subj', f'/CN={hostname}', '-keyout',
                 str(firm['key']), '-out', str(csr)])
        execute(['openssl', 'x509', '-req', '-in', str(csr), '-CA', str(tenant_ca), '-CAkey', str(ca_key),
                 '-CAcreateserial', '-days', '1', '-extfile', str(extension), '-out', str(firm['cert'])])
        firm['cert'].chmod(0o444)
        environment = compose['services'][f'app-{suffix}']['environment']
        environment['ConnectionStrings__AppDatabase'] = environment['ConnectionStrings__AppDatabase'].replace(
            f'Host=db-{suffix};', f'Host={hostname};')
        status(api(info, f'/services/{uuid}', info['setup'], 'PATCH', compose_payload(compose)), 200)
        action(info, firm, 'start')
    migration = (PRIVATE / 'migration.sql').read_text(encoding='utf-8')
    grants = Path('deploy/app-user-grants.sql').read_text(encoding='utf-8-sig')
    billing = Path('deploy/subscription-operator-target.sql').read_text(encoding='utf-8-sig')
    for suffix, firm in firms.items():
        wait_for(lambda: db_ready(firm), 150)
        _, db = tenant_containers(firm)
        ref = db['Id']
        label = f'{INSTANCE}-{suffix}'
        sql_ok(ref, f"CREATE ROLE app_user LOGIN PASSWORD '{firm['runtime_password']}';\n{migration}\n{grants}")
        sql_ok(ref, f"\\set database_name firma_randevu\n\\set instance_id {label}\n"
                    f"\\set target_password {firm['billing_password']}\n{billing}")
        sql_ok(ref, f"""ALTER DATABASE firma_randevu SET app.release_instance = '{label}';
            CREATE ROLE {firm['migrator']} LOGIN PASSWORD '{firm['migration_password']}';
            GRANT USAGE, CREATE ON SCHEMA public TO {firm['migrator']};
            CREATE TABLE p2b_lab_record (id text PRIMARY KEY, installation text NOT NULL);
            INSERT INTO p2b_lab_record VALUES ('{firm['record']}', '{firm['id']}');
            """)
    wait_for(lambda: all(healthy(firm) for firm in firms.values()), 210)
    return firms


def db_ready(firm):
    _, db = tenant_containers(firm)
    docker('exec', db['Id'], 'pg_isready', '-h', '127.0.0.1', '-U', 'postgres', '-d', 'firma_randevu')
    return True


def action(info, firm, verb, body=None):
    status(api(info, f"/services/{firm['uuid']}/{verb}", info['setup'], 'POST', body or {}), 200)


def firm_readiness(firm):
    app, _ = tenant_containers(firm)
    address = bridge_address(app, PROXY)
    require(not any((app['NetworkSettings']['Ports'] or {}).values()), 'Firma HTTP portu host üzerinde yayınlanmış.')
    return request(f'http://{address}:8080', '/health/ready', host='127.0.0.1')


def healthy(firm):
    code, payload = firm_readiness(firm)
    return code == 200 and json.loads(payload)['instance'] == f"{INSTANCE}-{firm['suffix']}"


def tenant_containers(firm):
    rows = {row['Config']['Labels']['com.docker.compose.service']: row
            for row in map(inspect, project_containers(firm['uuid']))}
    suffix = firm['suffix']
    require(set(rows) == {f'app-{suffix}', f'db-{suffix}'}, 'Coolify firma konteynerleri eksik veya fazla.')
    return rows[f'app-{suffix}'], rows[f'db-{suffix}']


def tcp(ref, host, port):
    try:
        docker('exec', ref, 'timeout', '2', 'bash', '-c', 'exec 3<>"/dev/tcp/$1/$2"', '_', host, str(port), timeout=8)
        return True
    except RuntimeError:
        # Failed docker exec must not be mistaken for isolation.
        docker('exec', ref, 'bash', '-c', 'command -v timeout >/dev/null')
        return False


def network_ip(row, network):
    address = row['NetworkSettings']['Networks'][network]['IPAddress']
    return str(ipaddress.IPv4Address(address))


def tenant_isolation(firms, *, own=False, cross=False, topology=False):
    containers = {key: tenant_containers(firm) for key, firm in firms.items()}
    proxy = inspect('coolify-proxy')
    proxy_networks = set(proxy['NetworkSettings']['Networks'])
    matrix = {}
    for suffix, firm in firms.items():
        other = 'b' if suffix == 'a' else 'a'
        app, db = containers[suffix]
        foreign_db = containers[other][1]
        network = firm['network']
        db_networks = set(db['NetworkSettings']['Networks'])
        probes = dict(own=tcp(app['Id'], firm['hostname'], 5432)) if own or cross else {}
        if cross:
            probes |= dict(cross_dns=tcp(app['Id'], firms[other]['hostname'], 5432),
                           cross_ip=tcp(app['Id'], network_ip(foreign_db, firms[other]['network']), 5432))
        if own or cross:
            require(probes['own'] and healthy(firm), 'Firma uygulaması kendi PostgreSQL hedefine erişemiyor.')
        if cross:
            require(not probes['cross_dns'] and not probes['cross_ip'], 'Firmalar arası PostgreSQL TCP erişimi açık.')
        if topology:
            app_networks = set(app['NetworkSettings']['Networks'])
            require(db_networks == {network} and {network, PROXY, firm['uuid']} <= app_networks
                    and not db_networks.intersection(proxy_networks | {'coolify', f'{INSTANCE}-identity'})
                    and not db_networks.intersection(foreign_db['NetworkSettings']['Networks'])
                    and not db['HostConfig']['PortBindings'] and not db['HostConfig']['PublishAllPorts'],
                    'Canlı DB ağ, proxy veya port sınırı uyuşmuyor.')
            require(not any((proxy['NetworkSettings']['Ports'] or {}).values()), 'Traefik host portu yayınlanmış.')
            proxy_ip = bridge_address(proxy, PROXY)
            status(request(f'http://{proxy_ip}:8080', '/health/ready', host=f'firm-{suffix}.lab.test'), 200)
        matrix[suffix] = dict(probes=probes, app=app['Id'], db=db['Id'], networks=sorted(db_networks))
    return matrix


def deny_tenant_admin(firms, *, operator_connected=False):
    manager = inspect('coolify')
    gate = inspect('fr-p2b-coolify-gate')
    identity = f'{INSTANCE}-identity'
    expected = {'coolify', identity} if operator_connected else {'coolify'}
    require(set(manager['NetworkSettings']['Networks']) == {'coolify'} and set(gate['NetworkSettings']['Networks']) == expected,
            'Yönetim ağ üyelikleri uyuşmuyor.')
    require(not any((gate['NetworkSettings']['Ports'] or {}).values()), 'TLS geçidi host portu yayınlanmış.')
    targets = [('coolify', 8080), (network_ip(manager, 'coolify'), 8080),
               ('coolify-gate', 9443), ('fr-p2b-coolify-gate', 9443), (network_ip(gate, 'coolify'), 9443)]
    if operator_connected:
        targets.extend([('wrong-gate', 9443), (network_ip(gate, identity), 9443)])
    for firm in firms.values():
        app, _ = tenant_containers(firm)
        require(not set(app['NetworkSettings']['Networks']).intersection(expected | {identity}),
                'Firma uygulaması yönetim veya kimlik ağına bağlı.')
        require(tcp(app['Id'], firm['hostname'], 5432), 'Ağ denetimi pozitif kontrolü başarısız.')
        for host, port in targets:
            require(not tcp(app['Id'], host, port), 'Firma ağından yönetim API erişimi açık.')
    return 'A ve B kendi PostgreSQL hedefine ulaştı. TLS geçidi ve Coolify erişimi ad ve IP ile reddedildi.'


def db_connection(firm, *, host=None, ca='/tls/ca.pem'):
    _, db = tenant_containers(firm)
    ip = network_ip(db, firm['network'])
    return f"host={host or firm['hostname']} hostaddr={ip} dbname=firma_randevu sslmode=verify-full sslrootcert={ca} connect_timeout=3"


def db_boundary(firms, ca, kind):
    for suffix, firm in firms.items():
        _, db = tenant_containers(firm)
        ref = db['Id']
        runtime = dict(user='app_user', password=firm['runtime_password'], host=db_connection(firm))
        require(sql_ok(ref, 'SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid();', **runtime) == 't',
                'Doğru kimlik ve TLS ile PostgreSQL oturumu açılamadı.')
        other = firms['b' if suffix == 'a' else 'a']
        if kind == 'identity':
            sql_rejected(ref, 'SELECT 1;', b'password authentication failed', **(runtime | {'password': other['runtime_password']}))
            try:
                sql_ok(ref, "ALTER DATABASE firma_randevu SET app.release_instance = 'wrong-fixture';")
                status(firm_readiness(firm), 503)
            finally:
                sql_ok(ref, f"ALTER DATABASE firma_randevu SET app.release_instance = '{INSTANCE}-{suffix}';")
            wait_for(lambda: healthy(firm), 30)
        elif kind == 'tls':
            docker('cp', str(ca), ref + ':/tmp/p2b-wrong-ca.pem')
            sql_rejected(ref, 'SELECT 1;', b'certificate verify failed',
                         **(runtime | {'host': db_connection(firm, ca='/tmp/p2b-wrong-ca.pem')}))
            sql_rejected(ref, 'SELECT 1;', b'does not match host name',
                         **(runtime | {'host': db_connection(firm, host='wrong-tenant.lab.test')}))
        else:
            statement = 'BEGIN; CREATE TABLE p2b_ddl_probe(id integer); ROLLBACK;'
            sql_rejected(ref, statement, b'permission denied', **runtime)
            sql_ok(ref, statement, user=firm['migrator'], password=firm['migration_password'], host=runtime['host'])
            sql_rejected(ref, statement, b'password authentication failed',
                         user=other['migrator'], password=other['migration_password'], host=runtime['host'])


def durable_state(firms):
    state = {}
    for suffix, firm in firms.items():
        app, db = tenant_containers(firm)
        volumes = {row['Destination']: row['Name'] for container in (app, db) for row in container['Mounts'] if row['Type'] == 'volume'}
        require(set(volumes) == {'/app/keys', '/var/lib/postgresql'}
                and len(set(volumes.values())) == 2
                and all(inspect(name)['Labels']['com.docker.compose.project'] == firm['uuid'] for name in volumes.values()),
                'Coolify işine ait iki kalıcı volume gerekli.')
        keys = docker('exec', app['Id'], 'sh', '-c', "find /app/keys -name 'key-*.xml' -type f -print0 | sort -z | xargs -0 -r sha256sum")
        require(keys, 'Data Protection anahtarı yok.')
        records = sql_ok(db['Id'], 'SELECT id, installation FROM p2b_lab_record;')
        require(records == f"{firm['record']}|{firm['id']}", 'Kalıcı sentetik kayıt/kurulum kimliği uyuşmuyor.')
        state[suffix] = dict(volumes=volumes, key_fingerprint=hashlib.sha256(keys).hexdigest(),
                             installation_id=firm['id'])
    return state


def lifecycle(e, info, firms, operation, baseline):
    old = {suffix: project_containers(firm['uuid']) for suffix, firm in firms.items()}
    for firm in firms.values():
        if operation == 'redeploy':
            status(api(info, '/deploy', info['setup'], 'POST', {'uuid': firm['uuid']}), 200)
        elif operation == 'recreate':
            action(info, firm, 'stop', {'docker_cleanup': False})
            wait_for(lambda: not project_containers(firm['uuid']), 105)
            action(info, firm, 'start')
        else:
            action(info, firm, 'restart', {'latest': False})
    wait_for(lambda: all(set(old[suffix]).isdisjoint(project_containers(firm['uuid'])) and healthy(firm)
                         for suffix, firm in firms.items()), 180)
    require(durable_state(firms) == baseline, 'Coolify yaşam döngüsü sonrasında kalıcı durum değişti.')
    e.metrics[operation] = tenant_isolation(firms, own=True, cross=True, topology=True)


def browser(work, output, stage):
    result = execute(['node', str(HERE / 'browser.cjs'), str(work), str(output), stage], timeout=120,
                     env=dict(os.environ, PLAYWRIGHT_BROWSERS_PATH=str(work / 'browser'),
                              NODE_EXTRA_CA_CERTS=str(PRIVATE / 'ca.pem')))
    return json.loads(result) if result.strip() else None


def cleanup(work, projects):
    commands = []
    failures = []

    def attempt(operation, command):
        try:
            return checked_command(operation, command, timeout=75)
        except RuntimeError as error:
            failures.append(dict(operation=operation, reason=str(error)))
            print(f'Cleanup: {error}', flush=True)
            return b''

    lookups = 0
    for uuid in projects:
        require(UUID.fullmatch(uuid), 'cleanup-service-project [category=invalid-identifier, exit=n/a]')
        label = f'label=com.docker.compose.project={uuid}'
        for kind, search, remove in (
            ('containers', ['docker', 'ps', '-aq', '--no-trunc', '--filter', label], ['docker', 'rm', '-f']),
            ('volumes', ['docker', 'volume', 'ls', '-q', '--filter', label], ['docker', 'volume', 'rm']),
            ('networks', ['docker', 'network', 'ls', '-q', '--filter', f'name=^{uuid}$'], ['docker', 'network', 'rm']),
        ):
            found = attempt(f'cleanup-list-service-{kind}', search).decode().splitlines()
            lookups += 1
            if found:
                commands.append((f'cleanup-remove-service-{kind}', [*remove, *found]))
    if (work / 'proxy-created').exists():
        commands.append(('cleanup-proxy-container', ['docker', 'rm', '-f', 'coolify-proxy']))
    if (work / 'proxy-network').exists():
        commands.append(('cleanup-proxy-network', ['docker', 'network', 'rm', PROXY]))
    if (work / 'management.json').exists():
        commands.append(('cleanup-management-compose', ['docker', 'compose', '-p', 'fr-p2b-management', '-f',
                                                         str(work / 'management.json'), 'down', '--volumes']))
    if (FIXTURE / 'compose.json').exists():
        commands.append(('cleanup-fixture-compose', ['docker', 'compose', '-p', INSTANCE, '-f', str(FIXTURE / 'compose.json'),
                                                      'down', '--volumes']))
    if (work / 'management-network').exists():
        commands.append(('cleanup-management-network', ['docker', 'network', 'rm', 'coolify']))
    ssh_pid = work / 'ssh' / 'pid'
    if ssh_pid.is_file():
        pid = ssh_pid.read_text().strip()
        process = Path(f'/proc/{pid}/comm')
        if pid.isdecimal() and process.is_file() and process.read_text().strip() == 'sshd':
            commands.append(('cleanup-sshd', ['sudo', '-n', 'kill', '--', pid]))
    for operation, command in commands:
        attempt(operation, command)
    return dict(commands=len(commands) + lookups, failed=len(failures), failures=failures, runner_disposal='GitHub-hosted VM')


def main():
    hosted_guard()
    mode = os.environ['LAB_MODE']
    require(mode in {'targeted', 'full'}, 'Kabul modu açıkça seçilmeli.')
    os.umask(0o077)
    output = Path(os.environ['LAB_EVIDENCE'])
    work = Path(os.environ['LAB_PRIVATE'])
    work.mkdir(mode=0o700, parents=True)
    preflight = json.loads((output / 'preflight.json').read_text())
    e = Evidence(output, mode)
    projects = []
    failed = False

    def record_capacity(point):
        try:
            e.metrics[point] = measure()
            return True
        except (RuntimeError, OSError, ValueError, subprocess.SubprocessError):
            print(f'{point} [category=measurement-failed, exit=n/a]', flush=True)
            return False

    try:
        require(preflight['status'] == 'Passed' and preflight['mode'] == mode and preflight['image'] == registry_evidence(),
                'Bu çalışma için başarılı preflight gerekli.')
        e.metrics['start'] = measure()
        e.metrics['registry'] = preflight['image']
        e.metrics['support_images'] = [MANAGEMENT_DB, REDIS, HELPER, PYTHON]
        if mode == 'full':
            e.metrics['support_images'].extend([FIRM_DB, TRAEFIK])
            e.test('C01', lambda: cluster(work))
            e.metrics['fixture'] = measure()
        management = []

        def management_ready():
            diagnostics = e.metrics['c02'] = {'http': 'not-probed'}
            try:
                management.extend(setup_management(work, diagnostics))
            except RuntimeError as error:
                print(f'C02: {error}', flush=True)
                raise
            finally:
                diagnostics['services'] = management_diagnostics(work)
                print('C02 diagnostics:', json.dumps(diagnostics), flush=True)
            require(all(s.get('networks') == ['coolify'] and s.get('published') == []
                        for s in diagnostics['services'].values()), 'Yönetim servislerinin ağ veya port sınırı uyuşmuyor.')

        e.test('C02', management_ready)
        info, ca, runtime_id = management
        e.metrics['management'] = measure()
        e.metrics['coolify_image_id'] = runtime_id
        api_suite(e, info, ca)
        e.test('D20', lambda: read_only_boundary(info, projects))
        e.rows['D20']['resources'] = [projects[-1]]
        if mode == 'full':
            firms = {}

            def own():
                firms.update(setup_firms(work, info, projects))
                e.rows['E01']['resources'] = [firm['uuid'] for firm in firms.values()]
                e.metrics['own_connection'] = tenant_isolation(firms, own=True)

            e.test('E01', own)
            ids = [firm['uuid'] for firm in firms.values()]
            e.test('D19', lambda: deny_tenant_admin(firms), *ids)
            e.test('E02', lambda: e.metrics.update(initial_isolation=tenant_isolation(firms, cross=True)), *ids)
            e.test('E03', lambda: tenant_isolation(firms, topology=True), *ids)
            for key, kind in [('E04', 'identity'), ('E05', 'tls'), ('E06', 'roles')]:
                e.test(key, lambda: db_boundary(firms, ca, kind), *ids)
            baseline = durable_state(firms)
            e.metrics['persistence'] = baseline

            def update_cycle():
                for operation in ('restart', 'redeploy'):
                    lifecycle(e, info, firms, operation, baseline)

            e.test('E07', update_cycle, *ids)
            e.test('E08', lambda: lifecycle(e, info, firms, 'recreate', baseline), *ids)
            e.metrics['firms'] = measure()
            rows = install_control(work, info, ca, firms)
            e.metrics['post_operator_isolation'] = deny_tenant_admin(firms, operator_connected=True)
            result = {}
            e.test('F01', lambda: result.update(browser(work, output, 'verified')), rows['real'], info['server'])
            e.rows['F01']['actual'] = f"Coolify 4.7.6 ve MFA doğrulandı. Gerçek Operatör HTTP isteği {result['seconds']:.3f} saniye."
            e.test('D15', lambda: browser(work, output, 'projection'), rows['real'])
            e.test('F02', lambda: browser(work, output, 'errors'), rows['wrong'], rows['tls'])

            def outage():
                compose_coolify(work, 'stop', 'coolify')
                require(not inspect('coolify')['State']['Running'], 'Coolify kesintisi gerçek değil.')
                status(request(CONTROL, '/health/ready', ca=PRIVATE / 'ca.pem'), 200)
                browser(work, output, 'outage')
                return 'Coolify durmuşken readiness 200, dönem ve ödeme 200, taslak 201.'

            e.test('F03', outage, rows['real'])
    except (RuntimeError, OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        print(str(error) if type(error) is RuntimeError else type(error).__name__, flush=True)
        failed = True
    finally:
        before_recorded = record_capacity('before_cleanup')
        try:
            e.metrics['cleanup'] = cleanup(work, projects)
        except (RuntimeError, OSError, subprocess.SubprocessError):
            reason = 'cleanup-plan [category=operation-failed, exit=n/a]'
            print(f'Cleanup: {reason}', flush=True)
            e.metrics['cleanup'] = dict(failed=1, failures=[dict(operation='cleanup-plan', reason=reason)],
                                        runner_disposal='GitHub-hosted VM')
        end_recorded = record_capacity('end')
        e.save()
    return int(failed or not before_recorded or not end_recorded or e.metrics['cleanup']['failed'] > 0)


if __name__ == '__main__':
    sys.exit(main())
