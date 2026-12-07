"""Normal product routes on the isolated MT12-A proxy, with no network listener."""
import json
from pathlib import Path
import sys

import stg01_product_http as product

product.PANEL='panel.firmarandevu.com'
product.BOOKING='randevu.firmarandevu.com'
SESSION=Path('/tmp/mt12a-session.json')

if sys.argv[1:]==['after-restart']:
    state=json.loads(SESSION.read_text())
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
    operator=product.BrowserSession('operator.firmarandevu.com')

    def operator_post(path, data, status):
        token=operator.call('/api/auth/csrf',200)['token']
        return operator.call('/api/auth'+path,status,data,token)

    password=fixture['operator']
    login={'email':'operator@fixture.test','password':password}
    operator_post('/login',login,204)
    operator.call('/api/control/installations',403)
    key=operator_post('/mfa/setup',{'password':password},200)['key']
    operator_post('/mfa/enable',{'password':password,'value':product.otp(key)},200)
    operator_post('/login',login,202)
    operator_post('/mfa/login',{'value':product.otp(key)},204)
    operator.call('/api/control/installations',200)
    operator.call('/api/targets',404)
    foreign=product.BrowserSession('operator.firmarandevu.com')
    foreign.cookies=dict(owner_b.cookies)
    foreign.call('/api/control/installations',401)
    foreign=product.BrowserSession(product.PANEL)
    foreign.cookies=dict(operator.cookies)
    foreign.call(base_b+'/auth/me',401)
    SESSION.write_text(json.dumps({'revoked':revoked,'revokedBase':base_a,
                                   'active':owner_b.cookies,'base':base_b}))
