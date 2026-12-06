"""Compare the Coolify manifest with the reviewed portable staging deployment."""

import json
import os
from pathlib import Path
import subprocess


ROOT = Path(__file__).resolve().parents[2]
PROJECT = 'firma-randevu-stg01'
STAGING = '/var/lib/firma-randevu-stg03'
SAMPLE_UUID = 'stg03composecomparisononly'


def verify():
    variables = dict(
        STG_POSTGRES_IMAGE='firma-randevu-mt-postgres:18.6-trixie',
        STG_APP_IMAGE='fr-stg03-app:reviewed', STG_OPERATOR_IMAGE='fr-stg03-operator:reviewed',
        STG_TENANT_DB_DIRECTORY=f'{STAGING}/tenant-db', STG_IDENTITY_DB_DIRECTORY=f'{STAGING}/identity-db',
        STG_APP_CONFIGURATION=f'{STAGING}/app-config', STG_APP_KEYS=f'{STAGING}/app-keys',
        STG_OPERATOR_CONFIGURATION=f'{STAGING}/operator-config', STG_OPERATOR_KEYS=f'{STAGING}/operator-keys',
        STG_TENANT_DB_ADDRESS='172.30.193.4', STG_TENANT_DB_SUBNET='172.30.193.0/24',
        STG_INGRESS_NETWORK='firma-randevu-stg03-ingress', STG_PROXY_ADDRESS='172.30.194.6',
        STG_USE_TEST_HOSTS='false', STG_SYNTHETIC_WORKERS='false', STG_COOLIFY_APPLICATION_UUID=SAMPLE_UUID,
        COMPOSE_DISABLE_ENV_FILE='1',
    )
    env = {key: value for key, value in os.environ.items() if not key.startswith(('STG_', 'COMPOSE_'))}
    env.update(variables)
    labels = {'coolify.applicationUuid': SAMPLE_UUID, 'coolify.managed': 'true', 'coolify.type': 'application'}
    overlay = {'services': {key: dict(cgroup_parent='firma-randevu-staging.slice', pull_policy='never', labels=labels)
                            for key in ('stg01-tenant-db', 'stg01-identity-db', 'app', 'operator')},
               'networks': {'identity-db': {'ipam': {'config': [{'subnet': '172.30.195.0/24'}]}}}}
    for role, address in (('app', '172.30.194.11'), ('operator', '172.30.194.12')):
        overlay['services'][role]['networks'] = {'ingress': {'ipv4_address': address}}

    def render(filename, override=None):
        args = ['docker', 'compose', '--project-name', PROJECT, '--project-directory', str(ROOT),
                '-f', str(ROOT / 'deploy' / filename)]
        if override is not None:
            args.extend(('-f', '-'))
        result = subprocess.run([*args, 'config', '--format', 'json'], cwd=ROOT, env=env, check=True,
                                input=json.dumps(override) if override is not None else None,
                                capture_output=True, text=True, timeout=30)
        model = {key: value for key, value in json.loads(result.stdout).items() if not key.startswith('x-')}
        for service in model['services'].values():
            networks = service.get('networks', {})
            for name in networks:
                if networks[name] is None:
                    networks[name] = {}
        return model

    portable = render('compose.staging.yaml', overlay)
    coolify = render('compose.coolify-staging.yaml')
    if portable != coolify:
        mismatched = sorted(key for key in portable.keys() | coolify.keys() if portable.get(key) != coolify.get(key))
        raise SystemExit(f'Coolify Compose does not match the approved staging layout: {", ".join(mismatched)}')
    print('Portable staging plus approved settings and Coolify render match.')


if __name__ == '__main__':
    verify()
