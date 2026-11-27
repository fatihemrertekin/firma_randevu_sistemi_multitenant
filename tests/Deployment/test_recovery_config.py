"""The current recovery package accepts only the closed messaging configuration."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'deploy'))
import synthetic_recovery as recovery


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


if __name__ == '__main__':
    unittest.main()
