"""Ordinary HTTPS product operations for the synthetic staging Compose fixture."""
import base64
from datetime import date, timedelta
import hashlib
import hmac
import http.client
from http.cookies import SimpleCookie
import json
from pathlib import Path
import secrets
import socket
import ssl
import struct
import sys
import time
from uuid import uuid4


PANEL = 'panel-staging.firma.test'
BOOKING = 'randevu-staging.firma.test'
TLS = ssl.create_default_context(cafile='/tmp/http-ca.crt')


class Connection(http.client.HTTPSConnection):
    def connect(self):
        transport = socket.create_connection(('127.0.0.1',443),timeout=10)
        self.sock = TLS.wrap_socket(transport,server_hostname=self.host)


class BrowserSession:
    def __init__(self, host):
        self.host = host
        self.cookies = {}

    def call(self, path, expected, data=None, token=None, access_token=None):
        headers = {'Host':self.host}
        if self.cookies:
            headers['Cookie'] = '; '.join(f'{key}={value}' for key,value in self.cookies.items())
        if access_token:
            headers['Authorization'] = 'Bearer ' + access_token
        if data is not None:
            headers.update({'Origin':'https://'+self.host,'Content-Type':'application/json'})
            if token:
                headers['X-CSRF-TOKEN'] = token
        connection=Connection(self.host,443,context=TLS,timeout=10)
        try:
            connection.request('GET' if data is None else 'POST',path,
                               body=None if data is None else json.dumps(data),headers=headers)
            response=connection.getresponse()
            if response.status != expected:
                raise RuntimeError(f'{path.partition("?")[0]}: HTTP {response.status}, expected {expected}')
            for name,value in response.getheaders():
                if name.lower() == 'set-cookie':
                    for key,morsel in SimpleCookie(value).items():
                        if morsel.value and morsel['max-age']!='0':
                            assert not morsel['domain'] and morsel['secure'] and morsel['httponly'] and morsel['samesite']
                            self.cookies[key]=morsel.value
                        else:
                            self.cookies.pop(key,None)
            if path == '/giris':
                assert response.getheader('Strict-Transport-Security') and response.getheader('Content-Security-Policy')
            body=response.read()
            return json.loads(body) if body.startswith(b'{') else None
        finally:
            connection.close()


def otp(secret):
    padded=secret+'='*(-len(secret)%8)
    digest=hmac.new(base64.b32decode(padded.upper()),struct.pack('>Q',int(time.time()//30)),hashlib.sha1).digest()
    offset=digest[-1]&15
    return f'{(struct.unpack(">I",digest[offset:offset+4])[0]&0x7fffffff)%1000000:06d}'


def probe(tenant, production=False):
    panel=BrowserSession(PANEL)
    booking=BrowserSession(BOOKING)
    slug=tenant['slug']
    base=f'/isletme/{slug}/api'
    password=tenant['password']
    login={'email':tenant['email'],'password':password,'rememberMe':False}

    def post(path, data, expected=200):
        token=panel.call(base+'/auth/csrf',200)['token']
        return panel.call(base+path,expected,data,token)

    panel.call('/giris',200)
    panel.call(base+'/auth/login',400,login)
    post('/auth/login',login,204)
    key=post('/auth/mfa/setup',{'password':password})['key']
    post('/auth/mfa/enable',{'password':password,'code':otp(key)})
    post('/auth/login',login,202)
    post('/auth/mfa/login',{'code':otp(key)},204)
    assert panel.call(base+'/auth/me',200)['ownerAccess']
    if not production:
        assert post('/auth/recovery-email/request',{})['expiresAt']
    hours=[{'day':i,'isClosed':False,'opensAt':'09:00','closesAt':'19:00'} for i in range(7)]
    post('/business-hours/',{'version':panel.call(base+'/business-hours/',200)['version'],'days':hours})
    service=post('/services/',{'id':'11111111-1111-4111-8111-111111111111','name':'Sentetik hizmet','durationMinutes':30,'price':'400.00'},201)
    member=post('/staff-members/',{'id':'22222222-2222-4222-8222-222222222222','name':'Sentetik çalışan'},201)
    member_path='/staff-members/'+member['id']
    post(member_path+'/services',{'version':member['version'],'services':[{'id':service['id'],'version':service['version']}]})
    post(member_path+'/hours',{'version':panel.call(base+member_path,200)['version'],'days':hours})
    policy=post('/booking-policy/',{'version':panel.call(base+'/booking-policy/',200)['version'],'leadMinutes':10,
                'horizonDays':30,'slotMinutes':30,'customerCancellationLeadMinutes':30,'requiresBusinessApproval':True})
    public=f'/{slug}/api/public-booking'
    seal=booking.call(public+'/csrf?intent=true',200)
    token=seal.pop('token')
    starts=str(date.today()+timedelta(days=2))+'T10:00:00+03:00'
    appointment=booking.call(public+'/appointments',201,{**seal,'serviceId':service['id'],'staffMemberId':member['id'],
                 'serviceVersion':service['version'],'policyVersion':policy['version'],'startsAt':starts,
                 'customerName':'STG01 Synthetic','customerPhone':'05000000001'},token)
    assert panel.call(base+'/appointments/'+appointment['id'],200)['status']=='Pending'
    if production:
        access = booking.call(public+'/appointments/'+appointment['id']+'/access', 200,
                              {'requestKey':seal['requestKey'],'accessSecret':seal['accessSecret'],'replaceExisting':True}, token)
        cancelled = booking.call(public+'/appointments/'+appointment['id']+'/cancel', 200,
                                  {'version':appointment['version'],'requestKey':str(uuid4())}, token, access['token'])
        assert cancelled['status']=='Cancelled'
        return panel, base
    staff_email='compose-staff@fixture.test'
    invitation=post('/staff-invitations/',{'email':staff_email,'verifiedRecipient':True})
    staff=BrowserSession(PANEL)
    staff_password='Aa!9'+secrets.token_hex(20)
    token=staff.call(base+'/auth/csrf',200)['token']
    staff.call(base+'/staff-invitations/accept',204,{'email':staff_email,'token':invitation['token'],
               'password':staff_password,'confirmPassword':staff_password},token)
    token=staff.call(base+'/auth/csrf',200)['token']
    staff.call(base+'/auth/login',204,{'email':staff_email,'password':staff_password,'rememberMe':False},token)
    staff_account=staff.call(base+'/auth/me',200)
    assert staff_account['staffAccess'] and not staff_account['ownerAccess']
    staff.call(base+'/business-hours/',403)
    return panel, base


if __name__ == '__main__':
    try:
        panel, base = probe(json.loads(sys.stdin.read()))
        Path('/tmp/stg01-active-session').touch()
        limit=time.monotonic()+110
        while not Path('/tmp/stg01-app-restarted').is_file():
            if time.monotonic()>=limit:
                raise RuntimeError('Sentetik Compose restart süresi doldu.')
            time.sleep(.25)
        assert panel.call(base+'/auth/me',200)['ownerAccess']
    except (RuntimeError, AssertionError, OSError, KeyError) as error:
        sys.exit(str(error) if isinstance(error,RuntimeError) else f'Synthetic product probe: {type(error).__name__}')
