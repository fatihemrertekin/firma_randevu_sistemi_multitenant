"""Use an isolated browser on the existing synthetic HTTPS fixture."""
import json
import subprocess
from uuid import UUID, uuid4

from verify_stg01_compose import ROOT, require


class OwnerBrowser:
    def __init__(self, run, evidence, *, local_chrome=False):
        self.process = subprocess.Popen(
            ['node', str(ROOT / 'tests/Web.E2E/owner-account-setup.cjs'), run.proof('proxy'),
             str(run.work / 'fixture-proxy.crt'), str(evidence), *(['local-chrome'] if local_chrome else [])],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            encoding='utf-8', cwd=ROOT)

    def call(self, step, **args):
        self.process.stdin.write(json.dumps(dict(command=step, **args)) + '\n')
        self.process.stdin.flush()
        line = self.process.stdout.readline()
        require(line, 'Owner Chromium exited before ' + step)
        result = json.loads(line)
        require(result['ok'], 'Owner Chromium assertion failed at ' + step + ' (' + result.get('reason', 'assertion') + ')')
        return result.get('value')

    def close(self):
        self.process.stdin.close()
        try:
            self.process.wait(timeout=20)
        except subprocess.TimeoutExpired:
            self.process.kill()
            self.process.wait()
        finally:
            self.process.stdout.close()


def initial(browser, run, item, phase, otp):
    browser.call('open', slug=item['slug'])
    digest = browser.call('generate', renew=False)
    browser.call('layout', stage='kod')
    browser.call('check', rejected=True)
    phase(item,'issue-owner',approval=uuid4(),body=(digest+'\n').encode())
    db='firma_randevu_mt_tenant_'+UUID(item['id']).hex
    run.sql(db,'''UPDATE "AspNetUserTokens" SET "Value"=
        jsonb_set("Value"::jsonb,'{Expires}','"2000-01-01T00:00:00+00:00"')::text
        WHERE "LoginProvider"='FirmaRandevu.ProductionOwnerHandoff' AND "Name"='Permit';''')
    browser.call('check', rejected=True)
    digest = browser.call('generate', renew=True)
    phase(item,'renew-owner',approval=uuid4(),body=(digest+'\n').encode())
    phase(item,'confirm-owner',expected=False)
    item['password']='Aa!9'+uuid4().hex
    item['authenticator']=browser.call('check',rejected=False)
    browser.call('layout',stage='mfa')
    item['recovery']=browser.call('complete',password=item['password'],code=otp(item['authenticator']),recovery=False)
    browser.call('layout',stage='sonuc')
    browser.call('privacy')
