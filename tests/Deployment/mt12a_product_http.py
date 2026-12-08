"""Normal product routes on the isolated MT12-A proxy, with no network listener."""
import json
from pathlib import Path
import sys

import stg01_product_http as product

product.PANEL='panel.firmarandevu.com'
product.BOOKING='randevu.firmarandevu.com'
SESSION=Path('/tmp/mt12a-session.json')
OPERATOR_SESSION=Path('/tmp/mt12a-operator-session.json')
OPERATOR_MFA=Path('/tmp/mt09a-operator-mfa.json')


def operator_login(password):
    operator=product.BrowserSession('operator.firmarandevu.com')

    def post(path, data, status):
        token=operator.call('/api/auth/csrf',200)['token']
        return operator.call('/api/auth'+path,status,data,token)

    login={'email':'operator@fixture.test','password':password}
    post('/login',login,204)
    operator.call('/api/control/installations',403)
    key=post('/mfa/setup',{'password':password},200)['key']
    recovery=post('/mfa/enable',{'password':password,'value':product.otp(key)},200)['recoveryCodes'][0]
    post('/login',login,202)
    post('/mfa/login',{'value':product.otp(key)},204)
    operator.call('/api/control/installations',200)
    operator.call('/api/targets',404)
    OPERATOR_SESSION.write_text(json.dumps(operator.cookies))
    OPERATOR_MFA.write_text(json.dumps({'key':key,'recovery':recovery}))
    return operator


if sys.argv[1:]==['operator-login']:
    operator_login(json.load(sys.stdin)['operator'])
elif sys.argv[1:]==['operator-platform-unavailable']:
    operator=product.BrowserSession('operator.firmarandevu.com')
    operator.cookies=json.loads(OPERATOR_SESSION.read_text())
    assert operator.call('/api/auth/me',200)['operatorAccess']
    csrf=operator.call('/api/auth/csrf',200)['token']
    operator.call('/api/control/installations',503)
    operator.call('/api/control/installations',503,
                  {'code':'fixture-rejected-draft','displayName':'Fixture rejected draft',
                   'serverId':'3d010824-71b6-4d35-9258-eb166eca4e2a'},csrf)
elif sys.argv[1:]==['operator-platform-ready']:
    operator=product.BrowserSession('operator.firmarandevu.com')
    operator.cookies=json.loads(OPERATOR_SESSION.read_text())
    operator.call('/api/control/installations',200)
elif sys.argv[1:]==['operator-revoke']:
    password=json.load(sys.stdin)['operator']
    mfa=json.loads(OPERATOR_MFA.read_text())
    active=product.BrowserSession('operator.firmarandevu.com')
    active.cookies=json.loads(OPERATOR_SESSION.read_text())
    active.call('/api/auth/me',200)

    def post(browser, path, body, status):
        token=browser.call('/api/auth/csrf',200)['token']
        return browser.call('/api/auth'+path, status, body, token)

    login={'email':'operator@fixture.test','password':password}
    pending=product.BrowserSession('operator.firmarandevu.com')
    post(pending,'/login',login,202)
    old=dict(active.cookies)
    post(active,'/logout',{},204)
    active.cookies=old
    active.call('/api/auth/me',401)
    post(pending,'/mfa/login',{'value':product.otp(mfa['key'])},401)
    fresh=product.BrowserSession('operator.firmarandevu.com')
    post(fresh,'/login',login,202)
    challenge=dict(fresh.cookies)
    code={'value':mfa['recovery'],'recovery':True}
    post(fresh,'/mfa/login',code,204)
    OPERATOR_SESSION.write_text(json.dumps(fresh.cookies))
    stale=product.BrowserSession('operator.firmarandevu.com')
    stale.cookies=challenge
    post(stale,'/mfa/login',code,401)
    another=product.BrowserSession('operator.firmarandevu.com')
    post(another,'/login',login,202)
    post(another,'/mfa/login',code,401)
elif sys.argv[1:]==['operator-recovery-pending']:
    signed=product.BrowserSession('operator.firmarandevu.com')
    signed.cookies=json.loads(OPERATOR_SESSION.read_text())
    signed.call('/api/auth/me',401)
    token=signed.call('/api/auth/csrf',200)['token']
    signed.call('/api/auth/login',401,{'email':'operator@fixture.test','password':json.load(sys.stdin)['operator']},token)
elif sys.argv[1:] in (['after-restart'], ['check-tenant-sessions']):
    state=json.loads(SESSION.read_text())
    if sys.argv[1:]==['after-restart']:
        SESSION.unlink()
    active=product.BrowserSession(product.PANEL)
    active.cookies=state['active']
    assert active.call(state['base']+'/auth/me',200)['ownerAccess']
    active.cookies=state['revoked']
    active.call(state['revokedBase']+'/auth/me',401)
else:
    fixture=json.load(sys.stdin)
    a,b=fixture['owners']
    owner_a,base_a=product.probe(a,production=True)
    owner_b,base_b=product.probe(b,production=True)
    owner_a.call(base_b+'/auth/me',401)
    owner_b.call(base_a+'/auth/me',401)
    for tenant in (a,b):
        book=product.BrowserSession(product.BOOKING)
        catalog=book.call(f"/{tenant['slug']}/api/public-booking/catalog",200)
        assert catalog['business']['name']==tenant['name']
    token=owner_a.call(base_a+'/auth/csrf',200)['token']
    revoked=dict(owner_a.cookies)
    owner_a.call(base_a+'/auth/logout',204,{},token)
    assert not any(name.startswith('FirmaRandevu.MT04B.App.') for name in owner_a.cookies)
    owner_a.cookies=revoked
    owner_a.call(base_a+'/auth/me',401)
    owner_b.call(base_b+'/auth/me',200)
    operator=operator_login(fixture['operator'])
    foreign=product.BrowserSession('operator.firmarandevu.com')
    foreign.cookies=dict(owner_b.cookies)
    foreign.call('/api/control/installations',401)
    foreign=product.BrowserSession(product.PANEL)
    foreign.cookies=dict(operator.cookies)
    foreign.call(base_b+'/auth/me',401)
    SESSION.write_text(json.dumps({'revoked':revoked,'revokedBase':base_a,
                                   'active':owner_b.cookies,'base':base_b}))
