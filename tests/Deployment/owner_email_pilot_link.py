"""Input checks for an isolated Owner email pilot. Do not log the link or proof."""

import hashlib
import re
from urllib.parse import parse_qs, urlsplit
from uuid import UUID


VERIFY_PURPOSE = 'verify-owner-email'
RESET_PURPOSE = 'reset-owner-password'


def parse_pilot_link(value, *, host, path, purpose):
    if purpose not in {VERIFY_PURPOSE, RESET_PURPOSE}:
        raise ValueError('Unknown pilot proof purpose.')
    value = value.strip(' \t')
    if value.startswith('"') and value.endswith('"'):
        value = value[1:-1]
    if len(value) > 9000 or any(ord(char) < 33 or ord(char) > 126 for char in value):
        raise ValueError('Invalid pilot link input.')
    try:
        url = urlsplit(value)
        if url.scheme != 'https' or url.netloc != host or url.path != path or '?' in value.split('#', 1)[0]:
            raise ValueError
        parameters = parse_qs(url.fragment, strict_parsing=True, encoding='ascii', errors='strict', max_num_fields=1)
    except ValueError:
        raise ValueError('Invalid pilot link target or fragment.') from None
    proof = parameters.get(purpose, [])
    if len(proof) != 1:
        raise ValueError('Missing pilot proof.')
    length = '{43}' if purpose == VERIFY_PURPOSE else '{1,8192}'
    if not re.fullmatch(r'[A-Za-z0-9_-]' + length, proof[0]):
        raise ValueError('Invalid pilot proof format.')
    return proof[0]


def pending_verification_query(tenant_id, token):
    tenant = str(UUID(tenant_id))
    if not re.fullmatch(r'[A-Za-z0-9_-]{43}', token):
        raise ValueError('Invalid pilot proof format.')
    # Keep the same tenant salt as IdentityBoundary. The query returns one boolean only.
    digest = hashlib.sha256(f'{tenant}\n{token}'.encode('ascii')).hexdigest().upper()
    return f'''SELECT coalesce(current_setting('app.tenant_id', true) = '{tenant}', false)
        AND EXISTS (SELECT 1 FROM "OwnerRecoveryEmails"
            WHERE "TokenHash" = '{digest}' AND "VerifiedAt" IS NULL
              AND "ExpiresAt" > clock_timestamp());'''
