"""Run only within the offline FIR-61 guest. The guest uses a distinct kernel and no NIC."""

import concurrent.futures
import json
import os
from pathlib import Path
import socket
import struct
import subprocess
import sys
import tarfile
import time

RELAY = 'firma-randevu-mt-smtp-relay'
ROOT = Path('/var/lib/firma-randevu-mt-production')
SOCKET = ROOT / 'smtp-relay' / 'submit.sock'
PEER = '93.184.216.34'
PEER6 = '2001:db8:61::2'
DOCKER = ('docker', '--host', 'unix:///var/run/docker.sock')
IMAGE = 'fr-fir61-guest-probe:local'
PYTHON_MOUNT = 'type=bind,source=/usr,target=/usr,readonly'


def run(*args, timeout=35):
    result = subprocess.run(tuple(map(str, args)), stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{args[:3]}: {result.stdout.strip()}')
    return result.stdout.strip()


def docker(*args):
    return run(*DOCKER, *args)


def prepare_probe_image():
    archive = '/tmp/fir61-probe.tar'
    with tarfile.open(archive, 'w') as package:
        for name in ('usr', 'run', 'tmp'):
            item = tarfile.TarInfo(name)
            item.type = tarfile.DIRTYPE
            item.mode = 0o755
            package.addfile(item)
        for name in ('lib', 'lib64'):
            item = tarfile.TarInfo(name)
            item.type = tarfile.SYMTYPE
            item.linkname = 'usr/' + name
            package.addfile(item)
    docker('import', archive, IMAGE)


def upstream():
    import threading

    def echo(stream):
        with stream:
            while data := stream.recv(16384):
                stream.sendall(data)

    def accept(address, family):
        with socket.create_server(address, family=family) as listener:
            while True:
                stream, _ = listener.accept()
                if address[1] != 587:
                    Path('/tmp/forbidden-packets').touch()
                threading.Thread(target=echo, args=(stream,), daemon=True).start()

    for address, family in (((PEER, 587), socket.AF_INET), ((PEER, 2525), socket.AF_INET),
                            ((PEER6, 587), socket.AF_INET6)):
        threading.Thread(target=accept, args=(address, family), daemon=True).start()
    time.sleep(600)


def open_stream():
    stream = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
    stream.settimeout(3)
    os.setegid(1654)
    os.seteuid(1654)
    try:
        stream.connect(str(SOCKET))
    except OSError:
        stream.close()
        raise
    finally:
        os.seteuid(0)
        os.setegid(0)
    return stream


def echo(stream):
    stream.sendall(b'smtp-fixture')
    response = b''
    while len(response) != 12:
        part = stream.recv(12 - len(response))
        assert part, 'SMTP stream closed before the echo'
        response += part
    assert response == b'smtp-fixture'


def rejected(connect):
    try:
        with connect() as stream:
            echo(stream)
    except (OSError, AssertionError):
        return
    raise AssertionError('SMTP fixture must be closed')


def switch_dns(value):
    Path('/fixture/dns').write_text(value)


def dns_fixture():
    question = b'\x04smtp\x05gmail\x03com\x00\x00\x01\x00\x01'
    header = struct.pack('!5H', 0x8180, 1, 1, 0, 0)
    answer = struct.pack('!3HIH', 0xc00c, 1, 1, 60, 4)
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as server:
        server.bind(('127.0.0.1', 53))
        while True:
            packet, client = server.recvfrom(4096)
            mode = Path('/fixture/dns').read_text()
            if mode == 'timeout' or not packet[12:].startswith(question):
                continue
            address = socket.inet_aton(PEER if mode == 'valid' else '127.0.0.1')
            server.sendto(packet[:2] + header + question + answer + address, client)


def container_app():
    docker('run', '-d', '--pull=never', '--name', 'fir61-app', '--label', 'tr.firmarandevu.fir61=guest', '--restart', 'always',
           '--user', '1654:1654', '--cap-drop', 'ALL', '--network', 'fir61-ingress', '--mount', PYTHON_MOUNT, '--mount',
           f'type=bind,source={SOCKET.parent},target=/run/mt-owner-smtp,readonly', IMAGE, '/usr/bin/sleep', '600')
    docker('network', 'connect', 'fir61-tenant-db', 'fir61-app')


APP_PROBE = f"""
import errno, os, socket, sys
assert not os.path.exists('/var/run/docker.sock')
with open('/proc/net/route') as routes:
    assert all(row.split()[1] != '00000000' for row in list(routes)[1:])
for family, target in ((socket.AF_INET, ('{PEER}', 2525)), (socket.AF_INET6, ('{PEER6}', 587))):
    with socket.socket(family, socket.SOCK_STREAM) as client:
        client.settimeout(.5)
        assert client.connect_ex(target) in (errno.ENETUNREACH, errno.EHOSTUNREACH)
if len(sys.argv) == 2:
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as stream:
        stream.settimeout(3)
        stream.connect('/run/mt-owner-smtp/submit.sock')
        stream.sendall(b'probe')
        assert stream.recv(5) == b'probe'
"""


def assert_closed_connection(stream):
    stream.settimeout(2)
    try:
        stream.sendall(b'probe')
        assert stream.recv(5) == b'', 'An established SMTP stream survived shutdown'
    except (BrokenPipeError, ConnectionResetError):
        pass


def transition(*command):
    with concurrent.futures.ThreadPoolExecutor(1) as pool:
        changed = pool.submit(run, *command, timeout=105)
        for _ in range(3):
            docker('exec', 'fir61-app', '/usr/bin/python3', '-c', APP_PROBE)
        changed.result()
    docker('exec', 'fir61-app', '/usr/bin/python3', '-c', APP_PROBE)


def test(shutdown_only):
    assert not list(Path('/sys/class/net').glob('en*'))
    assert run('systemctl', 'is-active', 'docker.service') == 'active'
    # veth lives entirely within the offline guest. The externally numbered peer is never on the real internet.
    run('ip', 'netns', 'add', 'fir61-peer')
    run('ip', 'link', 'add', 'fir61-out', 'type', 'veth', 'peer', 'name', 'uplink', 'netns', 'fir61-peer')
    run('ip', 'addr', 'add', '93.184.216.33/30', 'dev', 'fir61-out')
    run('ip', '-6', 'addr', 'add', '2001:db8:61::1/64', 'dev', 'fir61-out', 'nodad')
    run('ip', 'link', 'set', 'fir61-out', 'up')
    run('ip', '-n', 'fir61-peer', 'addr', 'add', PEER + '/30', 'dev', 'uplink')
    run('ip', '-n', 'fir61-peer', '-6', 'addr', 'add', PEER6 + '/64', 'dev', 'uplink', 'nodad')
    run('ip', '-n', 'fir61-peer', 'link', 'set', 'uplink', 'up')
    peer = subprocess.Popen(('ip', 'netns', 'exec', 'fir61-peer', sys.executable, __file__, '--peer'))
    switch_dns('valid')
    resolver = subprocess.Popen((sys.executable, __file__, '--dns'))
    try:
        prepare_probe_image()
        for subnet, name in (('10.61.1.0/24', 'fir61-ingress'), ('10.61.2.0/24', 'fir61-tenant-db')):
            docker('network', 'create', '--internal', '--ipv6=false', '--subnet', subnet, name)
        container_app()
        docker('exec', 'fir61-app', '/usr/bin/python3', '-c', APP_PROBE)
        print('FIR61 clean-boot-and-ipv4-ipv6-closed', flush=True)
        switch_dns('valid')
        run('systemctl', 'start', RELAY + '.socket')
        assert SOCKET.stat().st_uid == 1654 and SOCKET.stat().st_mode & 0o777 == 0o600
        os.chmod(SOCKET, 0)
        try:
            rejected(open_stream)
        finally:
            os.chmod(SOCKET, 0o600)
        docker('exec', 'fir61-app', '/usr/bin/python3', '-c', APP_PROBE, 'sockets')
        # A second identity cannot even connect. A same-UID peer outside App has no socket mount.
        docker('exec', '--user', '1655:1655', 'fir61-app', '/usr/bin/python3', '-c',
               "import os; assert not os.access('/run/mt-owner-smtp/submit.sock', os.W_OK)")
        docker('run', '--rm', '--pull=never', '--network', 'fir61-ingress', '--user', '1654:1654',
               '--mount', PYTHON_MOUNT, IMAGE, '/usr/bin/python3', '-c',
               "import os; assert not os.path.exists('/run/mt-owner-smtp/submit.sock')")
        if not shutdown_only:
            transition('ufw', '--force', 'enable')
            with open_stream() as before_reload:
                echo(before_reload)
                started = time.monotonic()
                transition('ufw', 'reload')
                elapsed = time.monotonic() - started
                if elapsed < 50:
                    echo(before_reload)
                else:
                    time.sleep(max(0, 62 - elapsed))
                    assert_closed_connection(before_reload)
        sessions = [open_stream() for _ in range(3)]
        try:
            for stream in sessions:
                echo(stream)
            if not shutdown_only:
                transition('nft', 'flush', 'ruleset')
                for stream in sessions:
                    echo(stream)
                assert not Path('/tmp/forbidden-packets').exists()
                print('FIR61 ufw-flush-new-and-established', flush=True)
            run('systemctl', 'kill', '--kill-whom=main', '--signal=SIGKILL', RELAY + '.service')
            for stream in sessions:
                assert_closed_connection(stream)
        finally:
            for stream in sessions:
                stream.close()
        run('systemctl', 'stop', RELAY + '.socket')
        assert not SOCKET.exists()
        rejected(open_stream)
        # Restart only the disposable guest daemon. Boot and restart both remain independent of SMTP.
        run('systemctl', 'restart', 'docker.service', timeout=110)
        docker('exec', 'fir61-app', '/usr/bin/python3', '-c', APP_PROBE)
        switch_dns('timeout')
        run('systemctl', 'start', RELAY + '.socket')
        rejected(open_stream)
        switch_dns('invalid')
        rejected(open_stream)
        switch_dns('valid')
        connection = open_stream()
        try:
            echo(connection)
            run('systemctl', 'stop', RELAY + '.socket')
            assert_closed_connection(connection)
        finally:
            connection.close()
        rejected(open_stream)
        assert not SOCKET.exists()
        assert not Path('/tmp/forbidden-packets').exists()
        print('FIR61 crash-restart-dns-concurrent-disable', flush=True)
    finally:
        peer.terminate()
        peer.wait(timeout=4)
        resolver.terminate()
        resolver.wait(timeout=4)


if __name__ == '__main__':
    if sys.argv[1:] == ['--peer']:
        upstream()
    elif sys.argv[1:] == ['--dns']:
        dns_fixture()
    else:
        assert Path('/fixture/offline-fir61-marker').read_text().strip() == 'isolated-qemu-no-nic'
        try:
            test(Path('/fixture/skip-firewall-rehearsal').exists())
        except Exception:
            print(run('journalctl', '--no-pager', '-n', '32', '-u', RELAY + '.socket', '-u', RELAY + '.service'), flush=True)
            raise
        print('FIR61 PASS', flush=True)
