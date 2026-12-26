"""Validate the App-only runtime file and prepare its disabled recovery copy."""

import json
from datetime import date
from pathlib import Path
import re
import stat
import subprocess
from uuid import UUID

from mt08a_backup import atomic, packed, require, sha


NAME = 'owner-smtp-settings.json'
SECTION = 'TenantOwnerEmail'
RELAY_MOUNT = '/run/mt-owner-smtp'
CRL_MOUNT = '/home/app/.dotnet/corefx/cryptography/crls'
RELAY_UNIT = 'firma-randevu-mt-smtp-relay'
ARTIFACTS = (
    'deploy/compose.mt-production.smtp.yaml', 'deploy/mt12_smtp_egress.py',
    'deploy/prepare_smtp_crl_snapshot.py',
    'deploy/maintain_smtp_crls.py',
    'deploy/systemd/firma-randevu-mt-smtp-crl-refresh.service',
    'deploy/systemd/firma-randevu-mt-smtp-crl-refresh.timer',
    'deploy/systemd/firma-randevu-mt-smtp-crl-monitor.service',
    'deploy/systemd/firma-randevu-mt-smtp-crl-monitor.timer',
    f'deploy/systemd/{RELAY_UNIT}.socket', f'deploy/systemd/{RELAY_UNIT}.service',
    'deploy/operator-control/owner-email-quota.sql',
    'docs/MT12C-RELEASE.md',
)


def parse(data):
    def unique(pairs):
        require(len({key for key, _ in pairs}) == len(pairs), 'Owner e-posta dosyasında yinelenen alan var.')
        return dict(pairs)

    try:
        root = json.loads(data, object_pairs_hook=unique)
        require(isinstance(root, dict) and set(root) == {SECTION} and isinstance(root[SECTION], dict),
                'Owner e-posta runtime dosyası geçersiz.')
        values = root[SECTION]
        require(set(values) <= {'Enabled', 'Tenants', 'Username', 'FromAddress', 'TenantDailyLimit', 'NotBeforeUtcDay'} and
                type(values.get('Enabled')) is bool, 'Owner e-posta ayar alanı geçersiz.')
        tenants = values.get('Tenants', [])
        require(isinstance(tenants, list) and all(isinstance(item, str) and UUID(item).int and str(UUID(item)) == item for item in tenants) and
                len(set(tenants)) == len(tenants) and (not values['Enabled'] or tenants), 'Owner e-posta tenant listesi geçersiz.')
        for key in ('Username', 'FromAddress'):
            if values['Enabled'] or key in values:
                item = values.get(key)
                require(isinstance(item, str) and len(item) <= 254 and re.fullmatch(r'[^\s@]+@[^\s@]+\.[^\s@]+', item),
                        'Owner e-posta yapılandırması eksik.')
        limit = values.get('TenantDailyLimit', 10)
        require(type(limit) is int and 1 <= limit <= 500, 'Owner e-posta günlük kota ayarı geçersiz.')
        if 'NotBeforeUtcDay' in values:
            require(date.fromisoformat(values['NotBeforeUtcDay']).isoformat() == values['NotBeforeUtcDay'],
                    'Owner e-posta UTC açılış günü geçersiz.')
        return values
    except (ValueError, TypeError, KeyError):
        raise ValueError('Owner e-posta runtime dosyası geçersiz.') from None


def current(stage):
    require(not any((stage.operator_config / entry).is_symlink() or (stage.operator_config / entry).exists()
                    for entry in (NAME, 'owner-smtp-app-password')), 'Owner SMTP yapılandırması yalnız App mount kapsamındadır.')
    path = stage.app_config / NAME
    if not path.exists() and not path.is_symlink():
        return None
    return stage.read(path, 8192)


def socket_directory(stage):
    path = stage.root / 'smtp-relay'
    entry = path.lstat()
    require(path.resolve() == path and stat.S_ISDIR(entry.st_mode) and
            (entry.st_uid, entry.st_gid, stat.S_IMODE(entry.st_mode)) == (0, 1654, 0o750),
            'SMTP soket dizini root:1654 ve 0750 olmalı.')
    return path


def crl_directory(stage):
    path = stage.root / 'smtp-crls'
    entry = path.lstat()
    require(path.resolve() == path and stat.S_ISDIR(entry.st_mode) and
            (entry.st_uid, entry.st_gid, stat.S_IMODE(entry.st_mode)) == (0, 0, 0o755),
            'SMTP CRL dizini root:root ve 0755 olmalı.')
    return path


def app_mounts(stage):
    return {f'{RELAY_MOUNT} {socket_directory(stage)} false',
            f'{CRL_MOUNT} {crl_directory(stage)} false'}


def service_state(suffix):
    unit = f'{RELAY_UNIT}.{suffix}'
    result = subprocess.run(('/usr/bin/systemctl', 'show', '--property=ActiveState', '--value', unit),
                            check=True, capture_output=True, text=True, timeout=5)
    return result.stdout.strip()


def proof(stage, *, closed=False):
    data = current(stage)
    enabled = parse(data)['Enabled'] if data else False
    require(not closed or not enabled, 'Cutover ve rollback öncesinde Owner SMTP kapalı olmalı.')
    if not stage.test_hosts:
        app = stage.containers['app']
        networks = stage.engine('inspect', '--format', '{{json .NetworkSettings.Networks}}', app, stage='SMTP App ağları')
        require(set(json.loads(networks)) == {stage.project + '_tenant-db', stage.ingress},
                'SMTP için dış ağ veya ek App ağı kullanılamaz.')
        for name in json.loads(networks):
            actual = stage.engine('network', 'inspect', '--format', '{{.Internal}}|{{.EnableIPv6}}',
                                  name, stage='SMTP App ağ izolasyonu')
            require(actual.strip() == b'true|false', 'App IPv4 internal ağlarında kalmalı.')
        socket = stage.root / 'smtp-relay' / 'submit.sock'
        listener = service_state('socket')
        relay = service_state('service')
        if enabled:
            socket_directory(stage)
            entry = socket.lstat()
            require(listener == 'active' and stat.S_ISSOCK(entry.st_mode) and
                    (entry.st_uid, entry.st_gid, stat.S_IMODE(entry.st_mode)) == (1654, 1654, 0o600),
                    'App SMTP soketi etkin veya güvenli değil.')
            mounts = json.loads(stage.engine('inspect', '--format', '{{json .Mounts}}', app, stage='SMTP App mount'))
            actual = {f"{item['Destination']} {item['Source']} {str(item['RW']).lower()}"
                      for item in mounts if item['Type'] == 'bind'}
            require(app_mounts(stage) <= actual, 'SMTP soketi ve CRL App salt okunur bağlama gerektirir.')
        else:
            require(listener in ('inactive', 'failed') and relay in ('inactive', 'failed') and
                    not socket.exists() and not socket.is_symlink(), 'SMTP soketi ve açık geçit oturumları kapatılmalı.')
    return {'sha256': sha(data) if data else None, 'configured': bool(data), 'enabled': enabled}


def recovery_fragment(stage, output, reviewed_bytes):
    """Private allowlisted inputs to the existing encrypted deployment kit, without the SMTP password."""
    root = stage.backup_root.resolve(strict=True)
    require(output.is_absolute() and output.parent == root and re.fullmatch(r'smtp-kit-[a-f0-9]{32}', output.name),
            'SMTP kit parçası yalnız korumalı backup kökünde yeni bir dizin olabilir.')
    stage.directory(root)
    data = current(stage)
    values = parse(data) if data else {}
    values['Enabled'] = False
    members = {Path(path).name: reviewed_bytes(path) for path in ARTIFACTS}
    members[NAME] = packed({SECTION: values})
    output.mkdir(mode=0o700)
    hashes = {name: sha(content) for name, content in members.items()}
    for name, content in members.items():
        atomic(output / name, content)
    atomic(output / 'smtp-kit-sha256.json', packed(hashes))
    return {'format': 'mt12-smtp-kit-fragment-2', 'sha256': sha(packed(hashes)), 'members': len(hashes), 'smtpEnabled': False}
