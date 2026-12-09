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
    operator.call('/api/targets',503)
    OPERATOR_SESSION.write_text(json.dumps(operator.cookies))
    OPERATOR_MFA.write_text(json.dumps({'key':key,'recovery':recovery}))
    return operator


if sys.argv[1:]==['operator-login']:
    operator_login(json.load(sys.stdin)['operator'])
elif sys.argv[1:]==['operator-onboarding']:
    request=json.load(sys.stdin)
    browser=product.BrowserSession('operator.firmarandevu.com')
    if request.get('authenticated',True):
        browser.cookies=json.loads(OPERATOR_SESSION.read_text())
    csrf=browser.call('/api/auth/csrf',200)['token'] if 'body' in request and request.get('csrf',True) else None
    result=browser.call(request['path'],request['status'],request.get('body'),csrf)
    print(json.dumps(result))
elif sys.argv[1:]==['owner-access']:
    request=json.load(sys.stdin)
    browser=product.BrowserSession(product.PANEL)
    base=f"/isletme/{request['slug']}/api/owner-access"
    status=request['status']
    if request.get('csrf',True):
        csrf=browser.call(base+'/csrf',404 if status==404 else 200)
        if status==404:
            sys.exit(0)
        csrf=csrf['token']
    else:
        csrf=None
    data={'verifier':request['verifier']}
    if request['action']=='complete':
        data.update(password=request['password'],authenticator=request['authenticator'],code=product.otp(request['authenticator']))
    result=browser.call(base+'/'+request['action'],status,data,csrf)
    print(json.dumps(result))
elif sys.argv[1:]==['owner-recovery-proof']:
    request=json.load(sys.stdin)
    browser=product.BrowserSession(product.PANEL)
    slug=request['slug']
    base=f'/isletme/{slug}/api/auth'
    def auth(path, body, status):
        csrf=browser.call(base+'/csrf',200)['token']
        return browser.call(base+path,status,body,csrf)
    login={'email':request['email'],'password':request['password'],'rememberMe':False}
    if request.get('challenge'):
        auth('/login',login,202)
        Path('/tmp/mt09e-old-challenge.json').write_text(json.dumps(browser.cookies))
    else:
        browser.cookies=json.loads(Path(f'/tmp/session-{slug}.json').read_text())
        browser.call(base+'/me',401)
        browser.cookies=json.loads(Path('/tmp/mt09e-old-challenge.json').read_text())
        auth('/mfa/login',{'code':product.otp(request['oldAuthenticator'])},401)
        browser.cookies.clear()
        auth('/login',{**login,'password':request['oldPassword']},401)
        auth('/login',login,202)
        auth('/mfa/recovery-login',{'code':request['oldRecovery']},401)
        auth('/mfa/login',{'code':product.otp(request['authenticator'])},204)
        browser.call(base+'/me',200)
elif sys.argv[1:]==['onboarded-owner']:
    owner=json.load(sys.stdin)
    browser=product.BrowserSession(product.PANEL)
    base=f"/isletme/{owner['slug']}/api"
    def post(path, data, expect):
        csrf=browser.call(base+'/auth/csrf',200)['token']
        return browser.call(base+path,expect,data,csrf)
    post('/auth/login',{'email':owner['email'],'password':owner['password'],'rememberMe':False},202)
    post('/auth/mfa/login',{'code':product.otp(owner['authenticator'])},204)
    assert browser.call(base+'/auth/me',200)['ownerAccess']
    Path(f"/tmp/session-{owner['slug']}.json").write_text(json.dumps(browser.cookies))
    if owner.get('other'):
        browser.call(f"/isletme/{owner['other']}/api/auth/me",401)
    if owner.get('seed'):
        hours=[{'day':i,'isClosed':False,'opensAt':'09:00','closesAt':'19:00'} for i in range(7)]
        post('/business-hours/',{'version':browser.call(base+'/business-hours/',200)['version'],'days':hours},200)
        service=post('/services/',{'id':'11111111-1111-4111-8111-111111111111','name':'Kurulum hizmeti','durationMinutes':30,'price':'400.00'},201)
        member=post('/staff-members/',{'id':'22222222-2222-4222-8222-222222222222','name':'Kurulum çalışanı'},201)
        member_path='/staff-members/'+member['id']
        post(member_path+'/services',{'version':member['version'],'services':[{'id':service['id'],'version':service['version']}]},200)
        post(member_path+'/hours',{'version':browser.call(base+member_path,200)['version'],'days':hours},200)
        policy=post('/booking-policy/',{'version':browser.call(base+'/booking-policy/',200)['version'],'leadMinutes':10,
            'horizonDays':30,'slotMinutes':30,'customerCancellationLeadMinutes':30,'requiresBusinessApproval':True},200)
        booking=product.BrowserSession(product.BOOKING)
        public=f"/{owner['slug']}/api/public-booking"
        seal=booking.call(public+'/csrf?intent=true',200)
        csrf=seal.pop('token')
        from datetime import date,timedelta
        starts=str(date.today()+timedelta(days=2))+'T10:00:00+03:00'
        appointment=booking.call(public+'/appointments',201,{**seal,'serviceId':service['id'],'staffMemberId':member['id'],
            'serviceVersion':service['version'],'policyVersion':policy['version'],'startsAt':starts,
            'customerName':'Kurulum Sentetik','customerPhone':'05000000001'},csrf)
        assert browser.call(base+'/appointments/'+appointment['id'],200)['status']=='Pending'
elif sys.argv[1:]==['lifecycle-owner']:
    request=json.load(sys.stdin)
    slug=request['slug']
    browser=product.BrowserSession(product.PANEL)
    browser.cookies=json.loads(Path(f'/tmp/session-{slug}.json').read_text())
    base=f'/isletme/{slug}/api'
    if request['action']=='write':
        policy=browser.call(base+'/booking-policy/',200)
        token=browser.call(base+'/auth/csrf',200)['token']
        browser.call(base+'/booking-policy/',request['status'],{key:policy[key] for key in (
            'version','leadMinutes','horizonDays','slotMinutes','customerCancellationLeadMinutes','requiresBusinessApproval')},token)
    elif request['action']=='book':
        booking=product.BrowserSession(product.BOOKING)
        path=f'/{slug}/api/public-booking'
        seal=booking.call(path+'/csrf?intent=true',200)
        token=seal.pop('token')
        from datetime import date,timedelta
        service=browser.call(base+'/services/',200)
        staff=browser.call(base+'/staff-members/',200)
        policy=browser.call(base+'/booking-policy/',200)
        booking.call(path+'/appointments',request['status'],{**seal,'serviceId':service['items'][0]['id'],
                     'staffMemberId':staff['items'][0]['id'],'serviceVersion':service['items'][0]['version'],
                     'policyVersion':policy['version'],'startsAt':str(date.today()+timedelta(days=3))+'T11:00:00+03:00',
                     'customerName':'Yaşam Döngüsü Sentetik','customerPhone':'05000000002'},token)
    else:
        browser.call(base+'/auth/me',request['status'])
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
