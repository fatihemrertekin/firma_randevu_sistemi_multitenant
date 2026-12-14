"""App-only SMTP egress. Run on the Linux host, outside the App container."""

import argparse
import ipaddress
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys


TABLE = 'fr_mt_smtp'
BRIDGE = 'fr-mt-smtp'
NETWORK = 'firma-randevu-mt-production-smtp'
HOST = 'smtp.gmail.com.'
CONFIG = Path('/var/lib/firma-randevu-mt-production/policy/smtp-egress.json')
NFT = '/usr/sbin/nft'
DIG = '/usr/bin/dig'
DOCKER = '/usr/bin/docker'
TTL_CAP = 60


def read_policy(path):
    with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), 'rb') as stream:
        info = os.fstat(stream.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid or info.st_nlink != 1 or info.st_mode & 0o077 or not 1 <= info.st_size <= 4096:
            raise ValueError('SMTP ağ ilkesi root erişimli özel dosya olmalı.')
        policy = json.load(stream)
    if set(policy) != {'subnet', 'app', 'dns'}:
        raise ValueError('SMTP ağ ilkesi alanları uyuşmuyor.')
    subnet = ipaddress.IPv4Network(policy['subnet'])
    app = ipaddress.IPv4Address(policy['app'])
    dns = ipaddress.IPv4Address(policy['dns'])
    if (subnet.prefixlen != 29 or not any(subnet.subnet_of(ipaddress.IPv4Network(block))
            for block in ('10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16')) or app != subnet.network_address + 2 or
            dns in subnet or dns.is_loopback or dns.is_link_local or dns.is_unspecified or dns.is_multicast or dns.is_reserved):
        raise ValueError('SMTP ağı /29 özel alt ağ, sabit App adresi ve ayrı güvenilir DNS gerektirir.')
    return subnet, app, dns


def run(program, *args, data=None, timeout=10):
    result = subprocess.run((program, *args), input=data, text=True, capture_output=True, timeout=timeout)
    if result.returncode:
        raise RuntimeError(f'{Path(program).name} SMTP ağ işlemi başarısız.')
    return result.stdout


def baseline(app, dns):
    # The table is replaced in a single transaction. No Docker or host tables are touched.
    return f'''add table inet {TABLE}
delete table inet {TABLE}
table inet {TABLE} {{
    set gmail4 {{ type ipv4_addr; flags timeout; }}
    chain from_bridge_to_host {{
        type filter hook input priority -160; policy accept;
        iifname "{BRIDGE}" drop
    }}
    chain from_host_to_bridge {{
        type filter hook output priority -160; policy accept;
        oifname "{BRIDGE}" drop
    }}
    chain smtp_forward {{
        type filter hook forward priority -160; policy accept;
        iifname "{BRIDGE}" oifname "{BRIDGE}" drop
        iifname "{BRIDGE}" ip saddr {app} ip daddr {dns} udp dport 53 ct state {{ new, established }} accept
        iifname "{BRIDGE}" ip saddr {app} ip daddr {dns} tcp dport 53 ct state {{ new, established }} accept
        iifname "{BRIDGE}" ip saddr {app} ip daddr @gmail4 tcp dport 587 ct state {{ new, established }} accept
        iifname "{BRIDGE}" drop
        oifname "{BRIDGE}" ip saddr {dns} ip daddr {app} udp sport 53 ct state established accept
        oifname "{BRIDGE}" ip saddr {dns} ip daddr {app} tcp sport 53 ct state established accept
        oifname "{BRIDGE}" ip saddr @gmail4 ip daddr {app} tcp sport 587 ct state established accept
        oifname "{BRIDGE}" drop
    }}
}}'''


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


def refresh(dns):
    clear = f'flush set inet {TABLE} gmail4\n'
    try:
        reply = run(DIG, '-r', f'@{dns}', HOST, 'A', '+time=2', '+tries=1', '+noall', '+comments', '+answer', timeout=5)
        entries = ', '.join(f'{address} timeout {ttl}s' for address, ttl in sorted(gmail_answers(reply).items()))
        run(NFT, '-f', '-', data=clear + f'add element inet {TABLE} gmail4 {{ {entries} }}\n')
    except (ValueError, RuntimeError, OSError, subprocess.TimeoutExpired):
        # Expiry in the kernel is a second fence when even clearing the set fails.
        run(NFT, '-f', '-', data=clear)
        raise RuntimeError('SMTP DNS veya filtre yenilemesi başarısız. Çıkış kapatıldı.') from None


def prepare_network(subnet, app, dns):
    run(NFT, '-f', '-', data=baseline(app, dns))
    names = run(DOCKER, '--host', 'unix:///var/run/docker.sock', 'network', 'ls', '--format', '{{.Name}}').splitlines()
    options = {'com.docker.network.bridge.name': BRIDGE, 'com.docker.network.bridge.enable_icc': 'false',
               'com.docker.network.bridge.enable_ip_masquerade': 'true'}
    label = 'tr.firmarandevu.purpose=smtp-app-only'
    docker = ('--host', 'unix:///var/run/docker.sock', 'network')
    if NETWORK not in names:
        flags = tuple(item for key, value in options.items() for item in ('--opt', f'{key}={value}'))
        run(DOCKER, *docker, 'create', '--driver', 'bridge', '--ipv6=false', '--subnet', str(subnet), '--label', label, *flags, NETWORK)
    network, = json.loads(run(DOCKER, *docker, 'inspect', NETWORK))
    endpoints = network['Containers'] or {}
    expected = {'Name': NETWORK, 'Driver': 'bridge', 'Internal': False, 'EnableIPv6': False}
    if (any(network[key] != value for key, value in expected.items()) or network['Options'] != options or
            network['Labels'] != dict([label.split('=', 1)]) or
            network['IPAM']['Config'] != [{'Subnet': str(subnet), 'Gateway': str(subnet.network_address + 1)}] or
            any(item['IPv4Address'] != f'{app}/{subnet.prefixlen}' or item['IPv6Address'] for item in endpoints.values()) or len(endpoints) > 1):
        raise ValueError('SMTP bridge kimliği veya App adresi uyuşmuyor.')
    if endpoints:
        identity, = endpoints
        actual = run(DOCKER, '--host', 'unix:///var/run/docker.sock', 'inspect', '--format',
                     '{{index .Config.Labels "com.docker.compose.project"}}|{{index .Config.Labels "com.docker.compose.service"}}|{{len .HostConfig.PortBindings}}', identity)
        if actual.strip() != 'firma-randevu-mt-production|app|0':
            raise ValueError('SMTP bridge yalnız production App için ayrılmıştır.')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('action', choices=('baseline', 'refresh', 'prepare-network'))
    args = parser.parse_args()
    if sys.platform != 'linux' or os.geteuid() != 0:
        raise RuntimeError('SMTP dış ağ ilkesi için yerel Linux root gerekli.')
    if CONFIG.parent != CONFIG.parent.resolve() or any(
            path.stat().st_uid or path.stat().st_mode & 0o022 for path in (CONFIG.parent, *CONFIG.parent.parents)):
        raise ValueError('SMTP ağ ilkesi dizini doğrulanamadı.')
    subnet, app, dns = read_policy(CONFIG)
    if args.action == 'baseline':
        run(NFT, '-f', '-', data=baseline(app, dns))
    elif args.action == 'refresh':
        refresh(dns)
    else:
        prepare_network(subnet, app, dns)


if __name__ == '__main__':
    try:
        main()
    except (ValueError, OSError, RuntimeError, KeyError, TypeError, subprocess.TimeoutExpired):
        sys.exit('SMTP ağ politikası tamamlanamadı. Koruma ve yapılandırmayı doğrulayın.')
