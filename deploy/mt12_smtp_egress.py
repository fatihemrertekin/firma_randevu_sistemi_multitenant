"""Forward App Unix streams to a fresh, validated Gmail IPv4 endpoint."""

import errno
import ipaddress
import os
import re
import select
import socket
import struct
import subprocess
import sys
import threading
import time


HOST = 'smtp.gmail.com.'
PORT = 587
SOCKET_PATH = '/var/lib/firma-randevu-mt-production/smtp-relay/submit.sock'
APP_UID = 1654
DIG = '/usr/bin/dig'
TTL_CAP = 60
MAX_STREAMS = 8


def gmail_answers(reply):
    if len(reply) > 16384 or not re.search(r'^;; ->>HEADER<<-.*status: NOERROR,', reply, re.M):
        raise ValueError('SMTP DNS yanıtı geçerli değil.')
    aliases, addresses = {}, {}
    for line in reply.splitlines():
        if not line or line.startswith(';'):
            continue
        owner, ttl, record_class, kind, value = line.lower().split()
        if record_class != 'in' or kind not in ('cname', 'a') or not ttl.isdecimal() or not 1 <= int(ttl) <= 86400:
            raise ValueError('SMTP DNS kayıt biçimi geçersiz.')
        if kind == 'cname':
            if owner in aliases or not re.fullmatch(r'[a-z0-9.-]{1,253}\.', value):
                raise ValueError('SMTP DNS alias kaydı geçersiz.')
            aliases[owner] = (value, int(ttl))
        else:
            address = ipaddress.IPv4Address(value)
            if not address.is_global or address.is_multicast or address.is_reserved:
                raise ValueError('SMTP hedefi genel IPv4 olmalı.')
            addresses.setdefault(owner, []).append((address, int(ttl)))
    name, chain, limit = HOST, set(), TTL_CAP
    while name in aliases:
        if name in chain or len(chain) == 8:
            raise ValueError('SMTP DNS alias zinciri geçersiz.')
        chain.add(name)
        name, ttl = aliases[name]
        limit = min(ttl, limit)
    if set(aliases) != chain or set(addresses) != {name} or not 1 <= len(addresses[name]) <= 16:
        raise ValueError('SMTP DNS hedef listesi geçersiz.')
    limits = {}
    for address, ttl in addresses[name]:
        limits[address] = min(limits.get(address, limit), ttl)
    return limits


def resolve_gmail():
    # dig uses only the host administrator's resolver configuration. Ignore user .digrc.
    reply = subprocess.run((DIG, '-r', '-4', HOST, 'A', '+time=2', '+tries=1', '+noall',
                            '+comments', '+answer'), check=True, capture_output=True, text=True, timeout=5)
    return gmail_answers(reply.stdout)


def remaining(deadline):
    duration = deadline - time.monotonic()
    if duration <= 0:
        raise TimeoutError()
    return duration


def connect_gmail():
    started = time.monotonic()
    candidates = resolve_gmail()
    for address, ttl in candidates.items():
        deadline = started + ttl
        upstream = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        try:
            # An answer that belongs to this machine must never select a host service.
            try:
                upstream.bind((str(address), 0))
            except OSError as error:
                if error.errno != errno.EADDRNOTAVAIL:
                    raise
            else:
                raise ValueError('SMTP hedefi yerel bir adres.')
            upstream.settimeout(min(5, remaining(deadline)))
            upstream.connect((str(address), PORT))
            return upstream, deadline
        except OSError:
            upstream.close()
        except BaseException:
            upstream.close()
            raise
    raise ConnectionError('SMTP hedefi erişilebilir değil.')


def forward(client, upstream, deadline):
    peers = {client: upstream, upstream: client}
    while peers:
        ready, _, _ = select.select(list(peers), [], [], remaining(deadline))
        for source in ready:
            destination = peers[source]
            data = source.recv(16384)
            if not data:
                destination.shutdown(socket.SHUT_WR)
                del peers[source]
                continue
            destination.settimeout(remaining(deadline))
            destination.sendall(data)


def serve(listener):
    slots = threading.BoundedSemaphore(MAX_STREAMS)

    def relay(client):
        try:
            with client:
                credentials = client.getsockopt(socket.SOL_SOCKET, socket.SO_PEERCRED, struct.calcsize('3i'))
                _, uid, gid = struct.unpack('3i', credentials)
                if (uid, gid) != (APP_UID, APP_UID):
                    return
                upstream, deadline = connect_gmail()
                with upstream:
                    forward(client, upstream, deadline)
        except (OSError, ValueError, subprocess.SubprocessError):
            # Never write destinations, DNS responses or opaque SMTP payloads to logs.
            print('SMTP geçidi bağlantıyı kapattı.', file=sys.stderr)
        finally:
            slots.release()

    while True:
        client, _ = listener.accept()
        if slots.acquire(blocking=False):
            threading.Thread(target=relay, args=(client,), daemon=True).start()
        else:
            client.close()


def main():
    if (sys.platform != 'linux' or os.environ.get('LISTEN_PID') != str(os.getpid())
            or os.environ.get('LISTEN_FDS') != '1'):
        raise RuntimeError('Yalnız systemd soket etkinleştirmesi desteklenir.')
    with socket.socket(fileno=3) as listener:
        if (listener.family != socket.AF_UNIX or not listener.getsockopt(socket.SOL_SOCKET, socket.SO_ACCEPTCONN)
                or listener.getsockname() != SOCKET_PATH):
            raise RuntimeError('SMTP dinleme soketi doğrulanamadı.')
        serve(listener)


if __name__ == '__main__':
    main()
