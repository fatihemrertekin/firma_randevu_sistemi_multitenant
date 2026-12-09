"""Prove manual Owner recovery on two tenant databases through the production profile."""
import hashlib
import json
import secrets
from uuid import UUID, uuid4

from verify_mt09d_lifecycle import restore
from verify_stg01_compose import PLATFORM, require


def verify(run, a, b, api, cli, command, owner_http, browser=None):
    aid,bid=a['id'],b['id']
    db='firma_randevu_mt_tenant_'+UUID(aid).hex

    def state(tenant):
        return api(f'/{tenant}/onboarding',200)

    def approve(tenant, approval, status, *, authenticated=True, verified=True):
        payload={'operationId':str(approval),'version':state(tenant)['version'],'verifiedRecipient':verified}
        return api(f'/{tenant}/onboarding/owner-recovery',status,payload,authenticated)

    def provision(tenant, approval, verifier, *, expected=True, revoke=False, email=a['email'], digest=None):
        digest=digest or hashlib.sha256(f"{a['slug']}:{verifier}".encode()).hexdigest().upper()
        flags=['--revoke'] if revoke else []
        body=f"{email}\n{digest}\n".encode()
        return cli('owner-recovery','--tenant',tenant,'--approval',approval,'--verified-recipient',
                   *flags,body=body,expected=expected)

    def login_proof(**values):
        run.product_http('owner-recovery-proof', data=json.dumps(values).encode())

    def old_session(item, status):
        run.product_http('lifecycle-owner',data=json.dumps(dict(slug=item['slug'],action='read',status=status)).encode())

    approval=uuid4()
    verifier=secrets.token_hex(32).upper()
    login_proof(challenge=True,**a)
    approve(aid,approval,401,authenticated=False)
    approve(aid,approval,400,verified=False)
    provision(aid,approval,verifier,expected=False)
    approve(aid,approval,202)
    approve(aid,approval,202)
    approve(bid,approval,409)
    provision(bid,approval,verifier,expected=False,email=b['email'])
    provision(aid,approval,verifier,expected=False,email=b['email'])
    provision(aid,approval,verifier)
    owner_http(b,'check',400,verifier)
    provision(aid,approval,verifier,revoke=True)
    owner_http(a,'check',400,verifier)
    provision(aid,approval,verifier,expected=False)

    next_approval=uuid4()
    approve(aid,next_approval,202)
    browser_digest=None
    if browser is not None:
        browser.call('open',slug=a['slug'])
        browser_digest=browser.call('generate',renew=False)
    provision(aid,next_approval,verifier,digest=browser_digest)
    key,archive=uuid4(),uuid4()
    cli('newkey','--key',key)
    archive_proof=cli('backup','--key',key,'--tenant',aid,'--archive',archive)
    require(archive_proof['result']=='complete','Owner recovery archive not created.')
    restored=restore(run,command,key,archive,f'{run.volume_path}/backup/packages/{archive.hex}.frbk',aid)
    require(restored['databases']['tenant']['ownerAccessQuarantined'],'Restore permitted old Owner credentials.')

    run.compose('restart','app')
    run.healthy('app')
    old_session(b,200)
    new_password='Aa!9'+uuid4().hex
    if browser is not None:
        from verify_mt09b_onboarding import otp
        authenticator=browser.call('check',rejected=False)
        browser.call('complete',password=new_password,code=otp(authenticator),recovery=True)
        browser.call('privacy')
    else:
        checked=owner_http(a,'check',200,verifier)
        require(checked['recovery'],'An active Owner must use a recovery permit.')
        authenticator=checked['authenticator']
        owner_http(a,'complete',400,verifier,password=new_password,authenticator=authenticator,challenge='invalid')
        owner_http(a,'complete',400,verifier,password=a['password'],authenticator=authenticator,challenge=checked['challenge'])
        result=owner_http(a,'complete',200,verifier,password=new_password,authenticator=authenticator,challenge=checked['challenge'])
        require(result['recovery'] and len(result['recoveryCodes'])==8,'Recovery did not issue new MFA recovery codes.')
        owner_http(a,'complete',400,verifier,password=new_password,authenticator=authenticator,challenge=checked['challenge'])
    login_proof(slug=a['slug'],email=a['email'],password=new_password,authenticator=authenticator,
                oldPassword=a['password'],oldAuthenticator=a['authenticator'],oldRecovery=a['recovery'])
    old_session(b,200)
    require(run.sql(db,'''SELECT count(*) FROM "OwnerPasswordResetAudits" WHERE "Kind"='ManualCompleted';''')=='2',
            'Owner setup and recovery must each persist one completion audit.')
    for tenant,status in ((a,'Suspended'),(b,'Maintenance')):
        run.sql(PLATFORM,f'''UPDATE control."Installations" SET "Status"='{status}',"Version"=gen_random_uuid()
            WHERE "Id"='{tenant['id']}';''')
        approve(tenant['id'],uuid4(),409)
        owner_http(tenant,'check',404,verifier)
        run.https(run.hosts[1],f"/{tenant['slug']}/api/public-booking/catalog",404)
