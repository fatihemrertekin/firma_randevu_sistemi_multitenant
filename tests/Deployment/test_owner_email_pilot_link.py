import hashlib
import unittest
from urllib.parse import parse_qs, urlsplit

from owner_email_pilot_link import RESET_PURPOSE, VERIFY_PURPOSE, parse_pilot_link, pending_verification_query


HOST = 'fir6.fixture.test'
PATH = '/isletme/pilot-a/eposta-dogrula'
FRAGMENT = f'#{VERIFY_PURPOSE}='
LINK = f'https://{HOST}{PATH}{FRAGMENT}'
TOKEN = 'A' * 40 + '-_0'
TENANT = 'cbc205d5-45ba-4ee7-95ab-a76132a6edc7'


class OwnerEmailPilotLinkTests(unittest.TestCase):
    def parse(self, link):
        return parse_pilot_link(link, host=HOST, path=PATH, purpose=VERIFY_PURPOSE)

    def test_old_clipboard_reader_forwarded_invalid_proofs(self):
        for damaged in (TOKEN[:-1], 'A' * 40 + '%252D%255F0', 'A' * 40 + '+/0'):
            with self.subTest(kind=len(damaged)):
                old_result = parse_qs(urlsplit(LINK + damaged).fragment)[VERIFY_PURPOSE][0]
                self.assertNotEqual(TOKEN, old_result)
                with self.assertRaisesRegex(ValueError, '^Invalid pilot proof format\\.$'):
                    self.parse(LINK + damaged)

    def test_decode_fragment_once_and_allow_quoted_address(self):
        self.assertEqual(TOKEN, self.parse(LINK + TOKEN))
        self.assertEqual(TOKEN, self.parse(' "' + LINK + ('A' * 40 + '%2D%5F0') + '" '))

    def test_reject_wrapping_redirect_cross_tenant_query_and_ambiguous_fragment(self):
        cases = (
            'https://scanner.example.test/?url=' + LINK + TOKEN,
            LINK.replace('/pilot-a/', '/pilot-b/') + TOKEN,
            LINK.replace('https:', 'http:') + TOKEN,
            LINK.replace(HOST, 'u@' + HOST) + TOKEN,
            LINK.replace(FRAGMENT, '?' + FRAGMENT) + TOKEN,
            LINK + TOKEN + '&' + VERIFY_PURPOSE + '=' + TOKEN,
            LINK + TOKEN[:12] + '\n' + TOKEN[12:],
            LINK,
        )
        for index, case in enumerate(cases):
            with self.subTest(case=index), self.assertRaises(ValueError):
                self.parse(case)

    def test_reset_stays_opaque_and_scoped_to_its_own_route(self):
        path = '/isletme/pilot-a/parola-yenile'
        proof = 'synthetic-protected-envelope_' * 12
        link = f'https://{HOST}{path}#{RESET_PURPOSE}={proof}'
        self.assertEqual(proof, parse_pilot_link(link, host=HOST, path=path, purpose=RESET_PURPOSE))
        with self.assertRaises(ValueError):
            self.parse(link)

    def test_fresh_grant_lookup_is_tenant_scoped_and_has_no_raw_token(self):
        query = pending_verification_query(TENANT, TOKEN)
        digest = hashlib.sha256(f'{TENANT}\n{TOKEN}'.encode('ascii')).hexdigest().upper()
        self.assertIn(f"current_setting('app.tenant_id', true) = '{TENANT}'", query)
        self.assertIn(f'"TokenHash" = \'{digest}\'', query)
        self.assertIn('"VerifiedAt" IS NULL', query)
        self.assertIn('"ExpiresAt" > clock_timestamp()', query)
        self.assertNotIn(TOKEN, query)
        with self.assertRaises(ValueError):
            pending_verification_query(TENANT, TOKEN[:-1])


if __name__ == '__main__':
    unittest.main()
