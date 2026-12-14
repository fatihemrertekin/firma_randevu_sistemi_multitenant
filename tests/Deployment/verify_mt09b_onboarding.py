"""Two synthetic customers traverse the production-profile operator and provisioning contracts."""
import base64
import hashlib
import hmac
import json
import os
import secrets
import struct
import sys
import time
from uuid import UUID, uuid4

import verify_stg01_linux as linux
from verify_stg01_compose import IDENTITY, PLATFORM, ROOT, SERVER, require, required, wait


def otp(key):
    mac = hmac.new(base64.b32decode(key), struct.pack('>Q', int(time.time()) // 30), hashlib.sha1).digest()
    offset = mac[-1] & 15
    return str((struct.unpack('>I', mac[offset:offset + 4])[0] & 0x7fffffff) % 1_000_000).zfill(6)


def owner_digest(item, verifier):
    return hashlib.sha256(f"{item['slug']}:{verifier}".encode()).hexdigest().upper().encode() + b'\n'


def verify_server_binding(run, active, prepared, cli):
    tenant = UUID(active['id'])
    database = 'firma_randevu_mt_tenant_' + tenant.hex
    session_id = uuid4()
    session = f'''SELECT count(*) FROM "TenantSessions" WHERE "SessionId"='{session_id}';'''
    product_path = f"/{active['slug']}/api/public-booking/catalog"
    owner_path = f"/isletme/{prepared['slug']}/hesap-kurulumu"
    file = 'app-config/server-id'

    run.compose('stop', 'app')
    run.sql(database, f'''INSERT INTO "TenantSessions"
        ("TenantId","FamilyId","IsChallenge","SessionId","UserId","ProofHash","Version","IssuedAt","ExpiresAt")
        VALUES ('{tenant}','{uuid4()}',false,'{session_id}','{tenant}',repeat('A',64),1,
                now()-interval '2 hours',now()-interval '1 hour');''')
    run.private_write(file, (SERVER if run.server_id != SERVER else str(uuid4())) + '\n')
    try:
        run.up('app')
        run.healthy('app')
        run.https(run.hosts[1], product_path, 503)
        run.https(run.hosts[0], owner_path, 503)
        cli('onboarding-schema', expected=False)
        cid = run.proof('app')
        started = run.docker('inspect', '--format', '{{.State.StartedAt}}', cid).decode().strip()
        wait(lambda: b'Bir tenant i' in run.docker('logs', '--since', started, cid),
             'Worker did not exercise the mismatched server route.', seconds=25)
        require(run.sql(database, session) == '1', 'Worker wrote to a tenant with the wrong server ID.')
    finally:
        run.private_write(file, run.server_id + '\n')
        run.compose('restart', 'app')
        run.healthy('app')
    run.https(run.hosts[1], product_path, 200)
    run.https(run.hosts[0], owner_path, 200)
    wait(lambda: run.sql(database, session) == '0',
         'Worker did not purge the expired tenant session under the approved server ID.', seconds=25)


def verify(run, tools_image, *, finance=False, lifecycle=False, owner_access=False, browser=None,
           central_release=False, previous_release=None):
    run.copy('proxy', ROOT/'tests/Deployment/stg01_product_http.py', '/tmp/stg01_product_http.py')
    run.copy('proxy', ROOT/'tests/Deployment/mt12a_product_http.py', '/tmp/mt12a_product_http.py')
    run.product_http('operator-login', data=json.dumps({'operator': run.operator_password}).encode())
    run.sql(PLATFORM, f'''SET ROLE operator_control_owner; UPDATE control."Servers"
        SET "EnabledForProvisioning"=true WHERE "Id"='{run.server_id}';''')
    data = {'project':run.project,'containers':{'tenant':run.proof('pg'),'identity':run.proof('identity'),
            'app':run.proof('app'),'operator':run.proof('operator')},'clusters':{
            'tenant':run.sql('postgres','SELECT system_identifier FROM pg_control_system();'),
            'identity':run.sql('postgres','SELECT system_identifier FROM pg_control_system();',cluster='identity')},
            'tenantAddress':run.database_ip+'.4','identityAddress':run.identity_ip+'.4','serverId':run.server_id,
            'proxyAddress':run.address+'.6','ingressNetwork':run.network,'testHosts':True,'revision':run.revision}
    profile = run.volume_path+'/operations.json'
    run.write('inputs','/proof/operations.json',json.dumps(data))
    run.exec('inputs','chmod','600','/proof/operations.json')
    command = [sys.executable,'-B',str(ROOT/'deploy/production_operations.py')]
    if os.name=='nt':
        require(tools_image in ('fr-mt09b-acceptance:local','fr-mt09c-acceptance:local','fr-mt09d-acceptance:local',
                               'fr-mt09e-acceptance:local','fr-mt12c-acceptance:local'),
                'Explicit Linux fixture image required.')
        run.start('admin',tools_image,15,'mt09b-admin','896m',
                  '--mount','type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock',
                  '--mount',f'type=volume,source={run.volume},target={run.volume_path}')
        bundle=run.work/'onboarding.bundle'
        head=required(['git','symbolic-ref','HEAD'],name='Fixture checkout ref').decode().strip()
        require(head.startswith(('refs/heads/codex/mt09b-', 'refs/heads/codex/mt09c-', 'refs/heads/codex/mt09d-', 'refs/heads/codex/mt09e-',
                                 'refs/heads/codex/mt12c-', 'refs/heads/codex/mt12d-')),
                'Expected local MT09 fixture branch.')
        required(['git','bundle','create',str(bundle),head],name='Fixture checkout history',timeout=90)
        run.copy('admin',bundle,'/tmp/onboarding.bundle')
        run.exec('admin','sh','-ec','''git init -q /proof-checkout
git -C /proof-checkout fetch -q /tmp/onboarding.bundle "$1"
git -C /proof-checkout checkout -q --detach FETCH_HEAD''','fixture',head,timeout=120)
        command=[*run.engine,'exec','-i',run.proof('admin'),'python3','-B','/proof-checkout/deploy/production_operations.py']

    def cli(action,*args,expected=True,expected_error=None,body=None,target=profile):
        result=linux.shell([*command,action,'--profile',target,*map(str,args)],data=body,timeout=160)
        error=result.stderr.decode(errors='replace').strip()
        require((result.returncode==0)==expected and (expected_error is None or expected_error in error),
                action+': '+error[-300:])
        return json.loads(result.stdout) if expected else None

    def api(path,status,body=None,authenticated=True):
        payload=dict(path='/api/control/installations'+path,status=status,authenticated=authenticated)
        if body is not None: payload['body']=body
        return json.loads(run.product_http('operator-onboarding',data=json.dumps(payload).encode()))

    def phase(item,step,*,approval=None,**options):
        options_list=['--step',step,'--tenant',item['id'],'--operation',item['operation']]
        if approval is not None: options_list += ['--verified-recipient','--approval',approval]
        return cli('provision',*options_list,**options)

    if central_release:
        from verify_mt12c_release import prepare_platform
        release_fixture = prepare_platform(run, cli, previous_release)
    else:
        cli('onboarding-schema')
        cli('onboarding-schema')
        cli('lifecycle-schema')
        cli('owner-access-schema')
        cli('owner-access-schema')
    if lifecycle:
        from verify_mt09d_lifecycle import central
        cli('lifecycle-schema')
        central(run, cli, command)
    items=[]
    for code in ('onboarding-a','onboarding-b'):
        draft=dict(code=code,displayName=f'Sentetik {code}',serverId=run.server_id,domain=None,subscriptionTargetId=None)
        row=api('',201,draft)
        api('',409,draft)
        row.update(slug=code,operation=str(uuid4()),email=f'{code}@fixture.test')
        items.append(row)
    a,b=items
    def api_request(item,action,status,operation=None,authenticated=True):
        latest=api(f"/{item['id']}/onboarding",200)
        return api(f"/{item['id']}/onboarding/{action}",status,
                   {'operationId':operation or item['operation'],'version':latest['version']},authenticated)

    api_request(a,'provision',202)
    api_request(a,'provision',202)
    api_request(b,'provision',409,a['operation'])
    api_request(b,'provision',202)
    api_request(a,'activate',409)
    api_request(a,'activate',401,authenticated=False)
    def owner_http(item, action, status, verifier, **values):
        data=dict(slug=item['slug'],action=action,status=status,verifier=verifier,**values)
        return json.loads(run.product_http('owner-access',data=json.dumps(data).encode()) or b'null')

    prior_completion=None
    retained_intent = None
    for item in items:
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        run.https(run.hosts[0],f"/isletme/{item['slug']}/api/auth/csrf",404)
        owner=(item['email']+'\n').encode()
        if item is a and not central_release:
            invalid={**data,'clusters':{**data['clusters'],'tenant':'1000000001'}}
            try:
                run.write('inputs','/proof/operations.json',json.dumps(invalid))
                phase(item,'prepare',body=owner,expected=False)
            finally:
                run.write('inputs','/proof/operations.json',json.dumps(data))
            interrupt='''import os
import secrets,sys
from pathlib import Path
sys.path.insert(0,str(Path(sys.argv[1]).parent))
del sys.argv[0]
import production_operations,production_provision
original=production_provision.install
def interrupt(*args):
    original(*args)
    os._exit(73)
production_provision.install=interrupt
production_operations.main()
'''
            stopped=linux.shell([*command[:-1],'-c',interrupt,command[-1],'provision','--profile',profile,'--step','prepare',
                                 '--tenant',item['id'],'--operation',item['operation']],data=owner,timeout=160)
            require(stopped.returncode==73,'Fixture process did not stop after creating the owned DB.')
            require(api(f"/{item['id']}/onboarding",200)['status']=='Provisioning','Interrupted preparation did not remain closed.')
            run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        ready=phase(item,'prepare',body=owner)
        require(ready['status']=='ReadyForActivation' and phase(item,'prepare',body=owner)==ready,'Preparation was not idempotent.')
        if item is b and central_release:
            from verify_mt12c_release import verify_prepared
            retained_intent = verify_prepared(run, a, b, cli, data, release_fixture)
        if item is a and not central_release:
            key, archive = uuid4(), uuid4()
            cli('newkey', '--key', key)
            captured = cli('backup', '--key', key, '--tenant', item['id'], '--archive', archive)
            require(captured['result']=='complete' and set(captured['databases'])=={'tenant','platform','operator'},
                    'Prepared but inactive tenant could not be backed up.')
            credential=f"/proof/app-config/credentials/{UUID(item['id']).hex}.json"
            saved=run.exec('inputs','cat',credential)
            try:
                changed=json.loads(saved)
                changed['Password']='0'*64
                run.write('inputs',credential,json.dumps(changed))
                phase(item,'issue-owner',approval=uuid4(),body=b'D'*64+b'\n',expected=False)
            finally:
                run.write('inputs',credential,saved)
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        run.https(run.hosts[0],f"/isletme/{item['slug']}/api/auth/csrf",404)
        run.https(run.hosts[0],f"/isletme/{item['slug']}/hesap-kurulumu",200)
        if item is b:
            verify_server_binding(run, a, b, cli)
        api_request(item,'activate',409)
        if browser is not None and item is a:
            from verify_mt09e_browser import initial
            initial(browser, run, item, phase, otp)
        else:
            prior_completion = prove_initial_http(item, None if central_release else a, phase, run, owner_http, prior_completion)
        phase(item,'confirm-owner')
        phase(item,'confirm-owner')
        phase(item,'activate',expected=False)
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        api_request(item,'activate',202)
        if item is a and not central_release:
            run.sql(IDENTITY,'''UPDATE "AspNetUsers" SET "LockoutEnabled"=true,"LockoutEnd"=now()+interval '5 minutes';''',cluster='identity')
            try:
                phase(item,'activate',expected=False)
            finally:
                run.sql(IDENTITY,'''UPDATE "AspNetUsers" SET "LockoutEnd"=NULL;''',cluster='identity')
        active=phase(item,'activate')
        require(active['status']=='Active' and phase(item,'activate')==active,'Activation was not idempotent.')
        if item is b and retained_intent:
            path, original = retained_intent
            require(run.exec('inputs', 'cat', path).decode() == original, 'The source provisioning intent was rewritten.')
        state=api(f"/{item['id']}/onboarding",200)
        require({event['outcome'] for event in state['events']}=={'Provision','Prepared','Started','OwnerIssued','OwnerReady','Activate','Activated'},
                'Onboarding audit does not match the installation.')
    for item,other in ((a,b),(b,a)):
        run.product_http('onboarded-owner',data=json.dumps({**item,'other':other['slug'],'seed':True}).encode())
    run.compose('restart','app','operator')
    run.healthy('app')
    run.healthy('operator')
    for item in items:
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",200)
        db='firma_randevu_mt_tenant_'+UUID(item['id']).hex
        require(run.sql(db,'SELECT count(*) FROM "Appointments";')=='1','Tenant booking count differs.')
    if owner_access:
        from verify_mt09e_owner_access import verify as verify_owner_access
        verify_owner_access(run, a, b, api, cli, command, owner_http, browser)
    billing = {}
    if central_release:
        from verify_mt12c_release import verify as verify_release
        billing = verify_release(run, items, cli, command, profile, data, release_fixture)
        quota_changed = release_fixture[0]['ownerEmailQuotaChanged']
        billing['preparedTenantCutover'] = retained_intent is not None and not quota_changed
        billing['preparedTenantCutoverBlockedByQuotaRelease'] = retained_intent is not None and quota_changed
    if finance:
        from verify_mt09c_finance import verify as verify_finance
        billing = verify_finance(run, items, cli, command)
    if lifecycle:
        from verify_mt09d_lifecycle import verify as verify_lifecycle
        billing = verify_lifecycle(run, items, cli, command)
    return {'ok':True,'run':run.run,'tenantCount':2,'operatorProvisioning':True,'ownerMfa':True,
            'isolatedBookings':True,'serverScopedOwnerProductAndWorker':True,
            'manualOwnerRecovery':owner_access,'chromiumOwnerAccess':browser is not None,**billing}


def prove_initial_http(item, a, phase, run, owner_http, prior_completion):
    approval = uuid4()
    verifier = secrets.token_hex(32).upper()
    digest = owner_digest(item, verifier)
    phase(item,'issue-owner',approval=approval,body=digest)

    if prior_completion:
        owner_http(item,'check',400,prior_completion)
    if item is a:
        owner_http(item,'check',400,'0'*64)
        owner_http(item,'check',400,verifier,csrf=False)
        db='firma_randevu_mt_tenant_'+UUID(item['id']).hex
        run.sql(db,'''UPDATE "AspNetUserTokens" SET "Value"=
            jsonb_set("Value"::jsonb,'{Expires}','"2000-01-01T00:00:00+00:00"')::text
            WHERE "LoginProvider"='FirmaRandevu.ProductionOwnerHandoff' AND "Name"='Permit';''')
        owner_http(item,'check',400,verifier)
        approval = uuid4()
        verifier = secrets.token_hex(32).upper()
        digest = owner_digest(item, verifier)
        phase(item,'renew-owner',approval=approval,body=digest)
        phase(item,'revoke-owner',approval=approval)
        owner_http(item,'check',400,verifier)
        approval = uuid4()
        verifier = secrets.token_hex(32).upper()
        digest = owner_digest(item, verifier)
        phase(item,'renew-owner',approval=approval,body=digest)
    phase(item,'confirm-owner',expected=False)
    item['password']='Aa!9'+uuid4().hex
    proof=owner_http(item,'check',200,verifier)
    item['authenticator']=proof['authenticator']
    result=owner_http(item,'complete',200,verifier,password=item['password'],
                      authenticator=item['authenticator'],challenge=proof['challenge'])
    require(len(result['recoveryCodes'])==8 and not result['recovery'],'Owner initial MFA and recovery codes missing.')
    item['recovery']=result['recoveryCodes'][0]
    owner_http(item,'check',400,verifier)
    return verifier
