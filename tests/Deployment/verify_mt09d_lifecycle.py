"""Verify the MT09-D boundary on disposable Linux PostgreSQL and HTTPS fixtures."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from datetime import date, timedelta
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
from uuid import UUID, uuid4

import verify_stg01_linux as linux
from verify_mt09c_finance import hold_transaction, wait_for_queue
from verify_stg01_compose import PLATFORM, require


@contextmanager
def isolated_directory(run):
    if os.name == 'nt':
        root = '/mt09d-' + uuid4().hex
        run.exec('admin', 'mkdir', '-m', '700', root)
        yield root
    else:
        with tempfile.TemporaryDirectory(prefix='mt09d-',dir='/run') as root:
            yield root


def restore(run, command, key, archive, source, tenant=None):
    with isolated_directory(run) as scratch:
        root = scratch + '/production-recovery'
        script = '''umask 077
mkdir -p "$1/keys" "$1/packages" "$1/backup/reports"
cp "$2/backup/keys/$3.key" "$1/keys/"
cp "$4" "$1/packages/$5.frbk"'''
        args = ['sh','-ec',script,'fixture',root,run.volume_path,key.hex,source,archive.hex]
        if os.name == 'nt':
            run.exec('admin',*args)
        else:
            subprocess.run(args,check=True)
        scope = ['--central-only'] if tenant is None else ['--tenant', tenant, '--tenant-only']
        image = 'postgres:18.6-trixie@sha256:' + run.postgres_digest
        result = linux.shell([*command,'restore','--root',root,'--postgres-image',image,
                             '--key',str(key),'--archive',str(archive),*scope],timeout=180)
        require(result.returncode==0,'Lifecycle restore: '+result.stderr.decode(errors='replace')[-300:])
    proof = json.loads(result.stdout)
    databases = proof['databases']
    require(set(databases)==({'platform','operator'} if tenant is None else {'tenant'}) and
            all(item['sourceDataAndSchemaMatch'] and item['closed'] for item in databases.values()),
            'Lifecycle restore must verify archived data and quarantine.')
    return proof


def central(run, cli, command):
    key=uuid4()
    cli('newkey','--key',key)
    with isolated_directory(run) as mirror:
        result=cli('daily','--key',key,'--mirror',mirror)
        require(result['tenants']==0 and len(result['remoteFiles'])==1 and result['result']=='verified',
                'Zero tenants must still receive an encrypted central set.')
        receipt=f'backup/scheduled/receipts/{result["date"]}.json'
        data=json.loads(run.exec('inputs','cat','/proof/'+receipt))
        entry,=data['entries']
        require(UUID(entry['tenant']).int==0 and entry['sha256']==result['remoteFiles'][0]['sha256'],
                'Central manifest and verified mirror do not match.')
        proof=restore(run,command,key,UUID(entry['backup']),f'{mirror}/{entry["name"]}')
        require(proof['identitySeparateCluster'] and proof['databases']['operator']['operatorAccessQuarantined'],
                'Zero-tenant restore must retain the separate Identity quarantine.')


def verify(run, tenants, cli, command):
    a,b=tenants
    aid,bid=a['id'],b['id']
    adb,bdb=('firma_randevu_mt_tenant_'+UUID(item['id']).hex for item in tenants)

    def api(path, status=200, body=None, **options):
        payload=dict(path=path,status=status,**options)
        if body is not None:
            payload['body']=body
        return json.loads(run.product_http('operator-onboarding',data=json.dumps(payload).encode()))

    def ledger(tenant, path='', status=200, body=None):
        return api(f'/api/targets/{tenant}/subscription{path}',status,body)

    def lifecycle(tenant, path='', status=200, body=None, **options):
        return api(f'/api/control/installations/{tenant}/lifecycle{path}',status,body,**options)

    def owner(item, action, status):
        run.product_http('lifecycle-owner',data=json.dumps(dict(slug=item['slug'],action=action,status=status)).encode())

    def write(target, path, content, status=200, revision=None):
        revision=revision or ledger(target)['routingRevision']
        return ledger(target,f'/{path}?routingRevision={revision}',status,dict(targetId=target,**content))

    def payment(amount, reference):
        return dict(periodId=period,version=ledger(aid)['periods'][0]['version'],
                    paidOn=str(date.today()),reference=reference,amountTry=amount,requestKey=str(uuid4()))

    def reverse(payment_id):
        return write(aid,f'payments/{payment_id}/reverse',dict(periodId=period,
            version=ledger(aid)['periods'][0]['version'],requestKey=str(uuid4()),reason='Sentetik ters kayıt'))

    def restricted(expected):
        require(ledger(aid)['summary']['restrictionsApplied'] is expected,'Subscription restriction differs.')
        owner(a,'read',200)
        owner(a,'write',403 if expected else 200)

    period=str(uuid4())
    end=date.today().replace(day=1)
    start=(end-timedelta(days=1)).replace(day=1)
    write(aid,'periods',dict(requestKey=period,startsOn=str(start),endsOn=str(end),dueOn=str(start),amountTry='250.00'))
    restricted(True)
    owner(a,'book',403)
    write(aid,'payments',payment('100.00','MT09D-partial'))
    restricted(True)
    up_to_date=write(aid,'payments',payment('150.00','MT09D-full'))
    restricted(False)
    owner(a,'book',201)
    reverse(up_to_date['id'])
    restricted(True)
    require(ledger(bid)['startedTotals']['outstandingTry']=='0.00','A subscription cannot restrict B.')
    owner(b,'write',200)

    initial=lifecycle(aid)
    suspend=dict(version=initial['version'],operationId=str(uuid4()),reason='Sentetik işletme askı talebi',confirmed=True)
    lifecycle(aid,'/suspend',400,suspend|{'confirmed':False})
    lifecycle(aid,'/suspend',401,suspend,authenticated=False)
    lifecycle(aid,'/suspend',400,suspend,csrf=False)
    lifecycle(aid,'/suspend',409,suspend|{'version':str(uuid4())})
    previous=ledger(aid)['routingRevision']
    pending_payment=payment('25.00','MT09D-drain')
    with ThreadPoolExecutor(max_workers=2) as jobs:
        with hold_transaction(run,adb,'pg','SELECT pg_advisory_xact_lock(70703);') as (holder, connection):
            recorded=jobs.submit(write,aid,'payments',pending_payment,200,previous)
            wait_for_queue(run,adb,'pg',holder,1)
            suspended=jobs.submit(lifecycle,aid,'/suspend',204,suspend)
            connection.write(b'COMMIT;\n')
            connection.flush()
        recorded.result(timeout=12)
        suspended.result(timeout=12)
    lifecycle(aid,'/suspend',204,suspend)
    lifecycle(bid,'/suspend',409,suspend|{'version':lifecycle(bid)['version']})
    held=lifecycle(aid)
    require(held['status']=='Suspended' and len(held['events'])==1 and held['events'][0]['reason']==suspend['reason'],
            'Suspension must commit with its audit once.')
    owner(a,'read',404)
    owner(b,'read',200)
    run.https(run.hosts[1],f"/{a['slug']}/api/public-booking/catalog",404)
    run.https(run.hosts[1],f"/{b['slug']}/api/public-booking/catalog",200)
    require(ledger(aid)['lifecycleStatus']=='Suspended','Finance must remain available during business suspension.')
    write(aid,'payments',payment('125.00','MT09D-suspended'),409,previous)
    paid=write(aid,'payments',payment('125.00','MT09D-suspended'))
    require(ledger(aid)['startedTotals']['outstandingTry']=='0.00' and lifecycle(aid)['status']=='Suspended',
            'Payment must never remove manual suspension.')
    reverse(paid['id'])

    for db in (adb,bdb):
        run.sql(db,'''UPDATE "AppointmentTimeBlocks" SET "PendingExpiresAt"=now()-interval '1 minute'
            WHERE "Status"='Pending';''')
    deadline=time.monotonic()+25
    while run.sql(bdb,'''SELECT count(*) FROM "AppointmentAudits" WHERE "Kind"='Expired';''')=='0':
        require(time.monotonic()<deadline,'B worker stopped while A was suspended.')
        time.sleep(.5)
    require(run.sql(adb,'''SELECT count(*) FROM "AppointmentAudits" WHERE "Kind"='Expired';''')=='0',
            'Worker wrote to suspended A.')

    b_role='mt07_runtime_'+UUID(bid).hex
    run.sql(PLATFORM,f'''BEGIN; SELECT pg_advisory_xact_lock(70407,1);
        UPDATE control."Installations" SET "Version"=gen_random_uuid(),"Status"='Maintenance' WHERE "Id"='{bid}';
        ALTER ROLE {b_role} CONNECTION LIMIT 0; COMMIT;''')
    ledger(bid,status=404)
    key=uuid4()
    cli('newkey','--key',key)
    for tenant in (aid,bid):
        archive=uuid4()
        captured=cli('backup','--key',key,'--tenant',tenant,'--archive',archive)
        require(captured['result']=='complete','A suspended or maintenance tenant was excluded from backup.')
        restore(run,command,key,archive,f'{run.volume_path}/backup/packages/{archive.hex}.frbk',tenant)

    reset=dict(version=held['version'],operationId=str(uuid4()),reason='Sentetik yeniden etkinleştirme',confirmed=True)
    with hold_transaction(run,adb,'pg','SELECT pg_advisory_xact_lock_shared(70808,1);'):
        lifecycle(aid,'/reactivate',503,reset)
    lifecycle(aid,'/reactivate',204,reset)
    lifecycle(aid,'/reactivate',204,reset)
    require(len(lifecycle(aid)['events'])==2 and lifecycle(aid)['status']=='Active','Reactivation audit differs.')
    owner(a,'read',401)
    run.compose('restart','app','operator')
    run.healthy('app')
    run.healthy('operator')
    owner(a,'read',401)
    require(lifecycle(aid)['status']=='Active' and ledger(aid)['summary']['restrictionsApplied'],
            'Restart or reactivation removed the overdue restriction.')
    run.product_http('onboarded-owner',data=json.dumps(a).encode())
    owner(a,'write',403)
    owner(a,'book',403)
    return dict(subscriptionRestriction=True,manualSuspension=True,workerIsolation=True,drain=True,
                lifecycleArchives=True,centralOnlyArchive=True,oldSessionsRejected=True)
