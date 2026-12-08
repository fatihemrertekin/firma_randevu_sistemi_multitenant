"""Two synthetic customers traverse the production-profile operator and provisioning contracts."""
import base64
import hashlib
import hmac
import json
import os
import struct
import sys
import time
from uuid import UUID, uuid4

import verify_stg01_linux as linux
from verify_stg01_compose import IDENTITY, PLATFORM, ROOT, SERVER, require, required


def otp(key):
    mac = hmac.new(base64.b32decode(key), struct.pack('>Q', int(time.time()) // 30), hashlib.sha1).digest()
    offset = mac[-1] & 15
    return str((struct.unpack('>I', mac[offset:offset + 4])[0] & 0x7fffffff) % 1_000_000).zfill(6)


def verify(run, tools_image, *, finance=False, lifecycle=False):
    run.copy('proxy', ROOT/'tests/Deployment/stg01_product_http.py', '/tmp/stg01_product_http.py')
    run.copy('proxy', ROOT/'tests/Deployment/mt12a_product_http.py', '/tmp/mt12a_product_http.py')
    run.product_http('operator-login', data=json.dumps({'operator': run.operator_password}).encode())
    run.sql(PLATFORM, f'''SET ROLE operator_control_owner; UPDATE control."Servers"
        SET "EnabledForProvisioning"=true WHERE "Id"='{SERVER}';''')
    data = {'project':run.project,'containers':{'tenant':run.proof('pg'),'identity':run.proof('identity'),
            'app':run.proof('app'),'operator':run.proof('operator')},'clusters':{
            'tenant':run.sql('postgres','SELECT system_identifier FROM pg_control_system();'),
            'identity':run.sql('postgres','SELECT system_identifier FROM pg_control_system();',cluster='identity')},
            'tenantAddress':run.database_ip+'.4','identityAddress':run.identity_ip+'.4','serverId':SERVER,
            'proxyAddress':run.address+'.6','ingressNetwork':run.network,'testHosts':True,'revision':run.revision}
    profile = run.volume_path+'/operations.json'
    run.write('inputs','/proof/operations.json',json.dumps(data))
    run.exec('inputs','chmod','600','/proof/operations.json')
    command = [sys.executable,'-B',str(ROOT/'deploy/production_operations.py')]
    if os.name=='nt':
        require(tools_image in ('fr-mt09b-acceptance:local','fr-mt09c-acceptance:local','fr-mt09d-acceptance:local'),
                'Explicit Linux fixture image required.')
        run.start('admin',tools_image,15,'mt09b-admin','896m',
                  '--mount','type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock',
                  '--mount',f'type=volume,source={run.volume},target={run.volume_path}')
        bundle=run.work/'onboarding.bundle'
        head=required(['git','symbolic-ref','HEAD'],name='Fixture checkout ref').decode().strip()
        require(head.startswith(('refs/heads/codex/mt09b-', 'refs/heads/codex/mt09c-', 'refs/heads/codex/mt09d-')),
                'Expected local MT09 fixture branch.')
        required(['git','bundle','create',str(bundle),head],name='Fixture checkout history',timeout=90)
        run.copy('admin',bundle,'/tmp/onboarding.bundle')
        run.exec('admin','sh','-ec','''git init -q /proof-checkout
git -C /proof-checkout fetch -q /tmp/onboarding.bundle "$1"
git -C /proof-checkout checkout -q --detach FETCH_HEAD''','fixture',head,timeout=120)
        command=[*run.engine,'exec','-i',run.proof('admin'),'python3','-B','/proof-checkout/deploy/production_operations.py']

    def cli(action,*args,expected=True,body=None,target=profile):
        result=linux.shell([*command,action,'--profile',target,*map(str,args)],data=body,timeout=160)
        require((result.returncode==0)==expected, (action+': '+result.stderr.decode(errors='replace').strip()[-300:]))
        return json.loads(result.stdout) if expected else None

    def api(path,status,body=None,authenticated=True):
        payload=dict(path='/api/control/installations'+path,status=status,authenticated=authenticated)
        if body is not None: payload['body']=body
        return json.loads(run.product_http('operator-onboarding',data=json.dumps(payload).encode()))

    def phase(item,step,**options):
        options_list=['--step',step,'--tenant',item['id'],'--operation',item['operation']]
        if step in ('issue-owner','renew-owner','complete-owner'): options_list.append('--verified-recipient')
        return cli('provision',*options_list,**options)

    cli('onboarding-schema')
    cli('onboarding-schema')
    if lifecycle:
        from verify_mt09d_lifecycle import central
        cli('lifecycle-schema')
        cli('lifecycle-schema')
        central(run, cli, command)
    items=[]
    for code in ('onboarding-a','onboarding-b'):
        draft=dict(code=code,displayName=f'Sentetik {code}',serverId=SERVER,domain=None,subscriptionTargetId=None)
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
    prior_completion=None
    for item in items:
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        run.https(run.hosts[0],f"/isletme/{item['slug']}/api/auth/csrf",404)
        owner=(item['email']+'\n').encode()
        if item is a:
            invalid={**data,'clusters':{**data['clusters'],'tenant':'1000000001'}}
            try:
                run.write('inputs','/proof/operations.json',json.dumps(invalid))
                phase(item,'prepare',body=owner,expected=False)
            finally:
                run.write('inputs','/proof/operations.json',json.dumps(data))
            interrupt='''import os,sys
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
        if item is a:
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
                phase(item,'issue-owner',expected=False)
            finally:
                run.write('inputs',credential,saved)
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        run.https(run.hosts[0],f"/isletme/{item['slug']}/api/auth/csrf",404)
        api_request(item,'activate',409)
        phase(item,'issue-owner')
        name=f"/proof/owner-passwords/{UUID(item['operation']).hex}.handoff.json"
        permit=json.loads(run.exec('inputs','cat',name))
        require(run.exec('inputs','stat','-c','%a',name).strip()==b'600','Owner handoff must be private.')
        item['password']='Aa!9'+uuid4().hex
        item['authenticator']=permit['Authenticator']
        completion={**permit,'Password':item['password'],'Code':otp(item['authenticator'])}
        phase(item,'complete-owner',expected=False,body=json.dumps({**completion,'Grant':'0'*64}).encode()+b'\n')
        if prior_completion:
            phase(item,'complete-owner',expected=False,body=json.dumps(prior_completion).encode()+b'\n')
        if item is a:
            db='firma_randevu_mt_tenant_'+UUID(item['id']).hex
            run.sql(db,'''UPDATE "AspNetUserTokens" SET "Value"=split_part("Value",':',1)||':1:'||split_part("Value",':',3)
                WHERE "LoginProvider"='FirmaRandevu.ProductionOwnerHandoff' AND "Name"='Permit';''')
            phase(item,'complete-owner',expected=False,body=json.dumps(completion).encode()+b'\n')
            phase(item,'renew-owner')
            newer=json.loads(run.exec('inputs','cat',name))
            require(newer!=permit,'Expired Owner grant was reused.')
            phase(item,'complete-owner',expected=False,body=json.dumps(completion).encode()+b'\n')
            item['authenticator']=newer['Authenticator']
            completion={**newer,'Password':item['password'],'Code':otp(item['authenticator'])}
        phase(item,'complete-owner',body=json.dumps(completion).encode()+b'\n')
        prior_completion=completion
        phase(item,'complete-owner',expected=False,body=json.dumps(completion).encode()+b'\n')
        phase(item,'activate',expected=False)
        run.https(run.hosts[1],f"/{item['slug']}/api/public-booking/catalog",404)
        api_request(item,'activate',202)
        if item is a:
            run.sql(IDENTITY,'''UPDATE "AspNetUsers" SET "LockoutEnabled"=true,"LockoutEnd"=now()+interval '5 minutes';''',cluster='identity')
            try:
                phase(item,'activate',expected=False)
            finally:
                run.sql(IDENTITY,'''UPDATE "AspNetUsers" SET "LockoutEnd"=NULL;''',cluster='identity')
        active=phase(item,'activate')
        require(active['status']=='Active' and phase(item,'activate')==active,'Activation was not idempotent.')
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
    billing = {}
    if finance:
        from verify_mt09c_finance import verify as verify_finance
        billing = verify_finance(run, items, cli, command)
    if lifecycle:
        from verify_mt09d_lifecycle import verify as verify_lifecycle
        billing = verify_lifecycle(run, items, cli, command)
    return {'ok':True,'run':run.run,'tenantCount':2,'operatorProvisioning':True,'ownerMfa':True,'isolatedBookings':True,**billing}
