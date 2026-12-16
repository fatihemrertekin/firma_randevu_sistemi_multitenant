"""The current recovery package accepts only the closed messaging configuration."""
import base64
import json
from pathlib import Path
import ssl
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import synthetic_recovery as recovery
from production_operations import Production


class RecoveryConfigTests(unittest.TestCase):
    def setUp(self):
        self.env = dict(ASPNETCORE_ENVIRONMENT='Development', Auth__InstanceId='synthetic-a', Auth__KeysDirectory='/app/keys',
                        ConnectionStrings__AppDatabase='Host=db-a;Database=firma_randevu;Username=app_user;Password=' + 'a' * 64 + ';SSL Mode=VerifyFull;Root Certificate=/tls/ca.pem;GSS Encryption Mode=Disable;Timeout=3',
                        IdentityEmail__Mode='Local', PublicBooking__AccessEnabled='false',
                        WhatsApp__Enabled='false', WhatsApp__DispatchEnabled='false')

    def test_current_archive_rejects_open_missing_or_unknown_delivery_settings(self):
        recovery.validate_env(self.env, 'synthetic-a')
        for key in ('WhatsApp__Enabled', 'WhatsApp__DispatchEnabled'):
            with self.subTest(key=key), self.assertRaises(RuntimeError):
                recovery.validate_env(dict(self.env, **{key: 'true'}), 'synthetic-a')
            with self.subTest(missing=key), self.assertRaises(RuntimeError):
                recovery.validate_env({k: v for k, v in self.env.items() if k != key}, 'synthetic-a')
        with self.assertRaises(RuntimeError):
            recovery.validate_env(dict(self.env, Unknown__Dispatch='true'), 'synthetic-a')

    def test_current_archive_rejects_legacy_sms_configuration(self):
        for key in ('BookingVerification__Enabled', 'BookingSms__DispatchEnabled', 'AppointmentReminders__Enabled',
                    'Netgsm__Enabled', 'BookingVerification__HmacKey'):
            with self.subTest(key=key), self.assertRaises(RuntimeError):
                recovery.validate_env(dict(self.env, **{key: 'false'}), 'synthetic-a')

    def test_production_quota_keys_round_trip_with_previous_archives_and_rotation(self):
        ca = ssl.DER_cert_to_PEM_cert(ssl.create_default_context().get_ca_certs(binary_form=True)[0]).encode()
        files = {f'{kind}/{name}': base64.b64encode(ca).decode()
                 for kind in ('app-config', 'operator-config')
                 for name in ('postgres-ca.crt', 'protection.crt', 'protection.key')}
        key_path = 'app-config/booking-quota-keys'
        def validate(material):
            return Production.validate_recovery_credentials(json.dumps({'credentials': {}, 'files': material}).encode())

        with patch('production_operations.Staging.validate_recovery_credentials'):
            self.assertNotIn(key_path, validate(files))
            for keys in (b'a' * 64, b'a' * 64 + b'\n' + b'b' * 64):
                encoded = dict(files, **{key_path: base64.b64encode(keys).decode()})
                self.assertEqual(keys, validate(encoded)[key_path])
            for invalid in (b'', b'n' * 64, b'a' * 64 + b'\n' + b'a' * 64, b'a' * 64 + b'\n' * 2, b'a' * 64 + b'\r'):
                with self.subTest(length=len(invalid)), self.assertRaises(RuntimeError):
                    validate(dict(files, **{key_path: base64.b64encode(invalid).decode()}))
            with self.assertRaises(RuntimeError):
                validate(dict(files, **{'operator-config/booking-quota-keys': base64.b64encode(b'a' * 64).decode()}))


if __name__ == '__main__':
    unittest.main()
