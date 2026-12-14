"""Validate the App-only runtime file and prepare its disabled recovery copy."""

import json
from datetime import date
from pathlib import Path
import re
from uuid import UUID

from mt08a_backup import atomic, packed, require, sha


NAME = 'owner-smtp-settings.json'
SECTION = 'TenantOwnerEmail'
ARTIFACTS = (
    'deploy/compose.mt-production.smtp.yaml', 'deploy/mt12_smtp_egress.py',
    'deploy/systemd/firma-randevu-mt-smtp-guard.service', 'deploy/systemd/firma-randevu-mt-smtp-refresh.service',
    'deploy/systemd/firma-randevu-mt-smtp-refresh.timer', 'deploy/operator-control/owner-email-quota.sql',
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


def proof(stage):
    data = current(stage)
    return {'sha256': sha(data) if data else None, 'configured': bool(data), 'enabled': parse(data)['Enabled'] if data else False}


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
    policy = stage.root / 'policy' / 'smtp-egress.json'
    if policy.exists() or policy.is_symlink():
        from mt12_smtp_egress import read_policy
        read_policy(policy)
        members[policy.name] = stage.read(policy, 4096)
    members[NAME] = packed({SECTION: values})
    output.mkdir(mode=0o700)
    hashes = {name: sha(content) for name, content in members.items()}
    for name, content in members.items():
        atomic(output / name, content)
    atomic(output / 'smtp-kit-sha256.json', packed(hashes))
    return {'format': 'mt12-smtp-kit-fragment-1', 'sha256': sha(packed(hashes)), 'members': len(hashes), 'smtpEnabled': False}
