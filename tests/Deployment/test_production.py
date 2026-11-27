"""Production Compose contract checks; docker compose config needs no daemon."""
import json
import os
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[2]
VARIABLES = dict(INSTANCE_ID='fr-production-test', APP_HOST='pilot.example.test',
                 APP_IMAGE='registry.example.test/firma', APP_IMAGE_SHA256='a' * 64,
                 POSTGRES_IMAGE_SHA256='b' * 64, POSTGRES_PASSWORD='c' * 64,
                 APP_DB_PASSWORD='d' * 64, TRUSTED_PROXY_IP='172.30.42.2',
                 DB_TLS_DIRECTORY='/srv/fr-production-test/tls',
                 DB_CA_FILE='/srv/fr-production-test/ca.crt')


def config(values):
    env = {k: v for k, v in os.environ.items() if k not in VARIABLES
           and not k.lower().startswith(('identityemail__', 'ownerpasswordreset__', 'recoveryemail__'))}
    env.update(values)
    return subprocess.run(['docker', 'compose', '--env-file', os.devnull,
                           '-f', 'deploy/compose.production.yaml', 'config', '--format', 'json'],
                          cwd=ROOT, env=env, capture_output=True, text=True, timeout=30)


class ProductionComposeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        result = config(VARIABLES)
        if result.returncode:
            raise RuntimeError('Production Compose could not be parsed (output suppressed).')
        cls.document = json.loads(result.stdout)

    def test_required_values_fail_closed(self):
        for key in VARIABLES:
            with self.subTest(key=key):
                values = VARIABLES.copy()
                del values[key]
                self.assertNotEqual(0, config(values).returncode)

    def test_no_build_ports_operator_or_shared_storage(self):
        self.assertEqual({'app', 'db'}, set(self.document['services']))
        for service in self.document['services'].values():
            self.assertNotIn('ports', service)
            self.assertNotIn('build', service)
            self.assertIn('@sha256:', service['image'])
        for volume in self.document['volumes'].values():
            self.assertTrue(volume['external'])
            self.assertTrue(volume['name'].startswith(VARIABLES['INSTANCE_ID']))
        self.assertEqual({'database'}, set(self.document['services']['db']['networks']))
        self.assertEqual({'database', 'ingress'}, set(self.document['services']['app']['networks']))

    def test_runtime_hardening_and_closed_delivery(self):
        app = self.document['services']['app']
        self.assertTrue(app['read_only'])
        self.assertEqual('1654:1654', app['user'])
        self.assertEqual(['ALL'], app['cap_drop'])
        for service in self.document['services'].values():
            self.assertGreater(int(service['mem_limit']), 0)
            self.assertGreater(float(service['cpus']), 0)
            self.assertEqual('10m', service['logging']['options']['max-size'])
            self.assertIn('healthcheck', service)
        env = app['environment']
        self.assertEqual('Production', env['ASPNETCORE_ENVIRONMENT'])
        self.assertIn('SSL Mode=VerifyFull', env['ConnectionStrings__AppDatabase'])
        self.assertNotIn('POSTGRES_PASSWORD', env)
        self.assertEqual('Local', env['IdentityEmail__Mode'])
        self.assertEqual('', env['RecoveryEmail__LocalPickupDirectory'])
        for key in ['PublicOrigin', 'Smtp__Host', 'Smtp__Username', 'Smtp__Password', 'Smtp__FromAddress']:
            self.assertEqual('', env['IdentityEmail__' + key])
        self.assertEqual('587', env['IdentityEmail__Smtp__Port'])
        self.assertEqual('50', env['IdentityEmail__Smtp__DailyLimit'])
        for key in ['OwnerPasswordReset__Enabled', 'OwnerPasswordReset__LocalEnabled',
                    'WhatsApp__Enabled', 'WhatsApp__DispatchEnabled']:
            self.assertEqual('false', env[key])
        self.assertEqual('true', env['PublicBooking__AccessEnabled'])
        self.assertFalse(any(key.startswith(('BookingVerification__','BookingSms__','Netgsm__','AppointmentReminders__')) for key in env))

    def test_smtp_runtime_settings_reach_only_app_without_changing_storage_or_other_delivery(self):
        smtp = dict(IdentityEmail__Mode='Smtp', OwnerPasswordReset__Enabled='true',
                    IdentityEmail__PublicOrigin='https://firmarandevu.com',
                    IdentityEmail__Smtp__Host='smtp.gmail.com', IdentityEmail__Smtp__Port='587',
                    IdentityEmail__Smtp__Username='sender@example.test',
                    IdentityEmail__Smtp__Password='synthetic-only-app-password',
                    IdentityEmail__Smtp__FromAddress='sender@example.test', IdentityEmail__Smtp__DailyLimit='50')
        result = config(VARIABLES | smtp)
        self.assertEqual(0, result.returncode, 'SMTP Compose could not be parsed (output suppressed).')
        document = json.loads(result.stdout)
        app = document['services']['app']
        for key, value in smtp.items():
            self.assertEqual(value, app['environment'][key], key)
            self.assertNotIn(key, document['services']['db']['environment'])
        # Check the resolved document too, including labels, command, storage and any other variable names.
        del app['environment']['IdentityEmail__Smtp__Password']
        self.assertNotIn(smtp['IdentityEmail__Smtp__Password'], json.dumps(document))
        self.assertEqual(self.document['services']['db'], document['services']['db'])
        self.assertEqual(self.document['volumes'], document['volumes'])
        self.assertEqual(self.document['services']['app']['volumes'], app['volumes'])
        default_env = self.document['services']['app']['environment']
        self.assertEqual({key: value for key, value in default_env.items() if key not in smtp},
                         {key: value for key, value in app['environment'].items() if key not in smtp})

    def test_only_runtime_ca_is_mounted_and_no_startup_migration(self):
        app = self.document['services']['app']
        self.assertIsNone(app.get('command'))
        self.assertIsNone(app.get('entrypoint'))
        mounts = {v['target']: v for v in app['volumes']}
        self.assertEqual({'/app/keys', '/run/db-tls/ca.crt'}, set(mounts))
        self.assertTrue(mounts['/run/db-tls/ca.crt']['read_only'])
        self.assertFalse(mounts['/run/db-tls/ca.crt']['bind'].get('create_host_path', False))
        labels = app['labels']
        self.assertEqual('fr-production-test-ingress', labels['traefik.docker.network'])
        self.assertEqual('true', labels['traefik.http.routers.fr-production-test.tls'])


if __name__ == '__main__':
    unittest.main()
