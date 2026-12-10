"""Run release and rollback against owned, disposable Linux production-profile databases."""
from datetime import date, timedelta
import json
import os
from pathlib import Path
from uuid import UUID, uuid4

def prepare_platform(run, cli, previous):
    from verify_stg01_compose import require

    forward = (run.app_image, run.op_image)
    previous = previous or (run.revision, *forward)
    source, *old_images = previous
    def image_ids(images):
        return [run.docker('image','inspect','--format','{{.Id}}',image).decode().strip() for image in images]
    common = ('--source',source,'--target',run.revision,'--images',*image_ids(forward),
              '--previous',*image_ids(old_images))
    def release(step,*flags,expected=True):
        return cli('release','--step',step,*common,*flags,expected=expected)

    package = release('package')
    require(len(package['target']) == 44 and len(package['platform']) == 4 and
            package['operatorIdentity']['target'] == [] and not package['migrations'],
            'Baseline chains or current no-EF-change release differ.')
    release('platform-plan','--approval','0'*64,expected=False)
    approval = ('--approval',package['packageSha'])
    release('platform-plan',*approval)
    key, operation = uuid4(), uuid4()
    cli('newkey','--key',key)
    flags = ('--key',key,'--operation',operation,*approval)
    platform = release('platform-apply',*flags)
    require(platform['result']=='platform-applied' and release('platform-apply',*flags)==platform,
            'Supplemental DDL and its repeat contract differ.')
    repeated = release('platform-apply','--key',key,'--operation',uuid4(),*approval)
    require(repeated['schemaSha']==platform['schemaSha'],'Reapplying ordered DDL changed the platform schema.')
    return package, release, key, forward, source, old_images


def verify(run, tenants, cli, command, profile, settings, prepared):
    from verify_stg01_compose import require
    import verify_stg01_linux as linux

    a, b = tenants
    package, release, key, forward, source, old_images = prepared
    approval = ('--approval',package['packageSha'])
    def operator(path, body=None, status=200):
        payload = dict(path=path, status=status)
        if body is not None:
            payload['body'] = body
        return json.loads(run.product_http('operator-onboarding', data=json.dumps(payload).encode()))

    for item in tenants:
        cli('finance-tenant','--tenant',item['id'])
    ledger = f"/api/targets/{a['id']}/subscription"
    revision = operator(ledger)['routingRevision']
    ends = date.today().replace(day=1)
    start = (ends - timedelta(days=1)).replace(day=1)
    period = dict(targetId=a['id'], requestKey=str(uuid4()), startsOn=str(start), endsOn=str(ends),
                  dueOn=str(start), amountTry='250.00')
    operator(f'{ledger}/periods?routingRevision={revision}', period)
    version = operator(ledger)['periods'][0]['version']
    operator(f'{ledger}/payments?routingRevision={revision}', dict(targetId=a['id'],
             periodId=period['requestKey'], version=version, paidOn=str(date.today()), amountTry='100.00',
             reference='mt12c-proof', requestKey=str(uuid4())))
    require(operator(ledger)['startedTotals']['outstandingTry']=='150.00','Synthetic overdue ledger differs.')
    lifecycle = f"/api/control/installations/{b['id']}/lifecycle"
    state = operator(lifecycle)
    operator(lifecycle+'/suspend',dict(version=state['version'], operationId=str(uuid4()),
                                      reason='MT12-C sentetik bakım kanıtı', confirmed=True),204)
    require(operator(lifecycle)['status']=='Suspended','Second tenant must remain suspended.')

    def switch(images, revision):
        rendered=json.loads(run.fixture.read_text(encoding='ascii'))
        for name,image in zip(('app','operator'),images,strict=True):
            rendered['services'][name]['image']=image
        run.fixture.write_text(json.dumps(rendered),encoding='ascii')
        run.up('app','operator')
        run.healthy('app')
        run.healthy('operator')
        run.write('inputs','/proof/operations.json',json.dumps({**settings,'revision':revision,'containers':{
            **settings['containers'],'app':run.proof('app'),'operator':run.proof('operator')}}))

    switch(old_images, source)
    release('cutover-check',*approval,'--targets',a['id'],expected=False)
    result=release('cutover-check',*approval,'--targets',a['id'],b['id'])
    require(result['result']=='cutover-ready','Full approved cohort was not recognized.')
    result=release('rollback-check',*approval,'--tenant',a['id'])
    require(result['result']=='rollback-compatible' and result['revision']==source,
            'Previous image did not pass compatibility and real HTTPS.')
    run.https(run.hosts[2],'/health/ready',200)
    suspended = operator(lifecycle)
    require(suspended['status']=='Suspended','Rollback changed sibling suspension.')
    operator(lifecycle+'/reactivate',dict(version=suspended['version'], operationId=str(uuid4()),
                                         reason='MT12-C sentetik izolasyon kanıtı', confirmed=True),204)
    code = Path(__file__).read_text(encoding='utf-8')
    entry = 'import sys; exec(sys.stdin.read())'
    # The target image checkout never contains the synthetic migration. Only this owned fixture injects its SQL.
    call = [*command[:-1],'-c',entry,command[-1],profile,*map(str,(key,a['id'],b['id'])),json.dumps(package)]
    result = linux.shell(call, data=(code+'\nexercise(*sys.argv[1:])\n').encode(), timeout=220)
    require(result.returncode==0,'MT12-C fixture failed: '+result.stderr.decode(errors='replace').splitlines()[-1][:240]
            if result.stderr else 'MT12-C fixture exited before evidence.')
    require(json.loads(result.stdout)['resume'],'Missing resume evidence.')
    switch(forward, run.revision)
    run.https(run.hosts[1],f"/{a['slug']}/api/public-booking/catalog",404)
    run.https(run.hosts[1],f"/{b['slug']}/api/public-booking/catalog",200)
    return dict(reviewedRelease=True,releaseDdlOrder=True,releaseRollback=True,releaseResume=True,
                releaseDataAndIsolation=True, releaseForwardFixture=True)


def exercise(cli_path, profile, key, first, second, package):
    import sys
    from types import SimpleNamespace
    from unittest.mock import patch
    sys.path.insert(0,str(Path(cli_path).parent))
    import mt08a_backup as backup
    import mt08b_migration as migration
    import mt12c_release as release
    from production_operations import Production
    os.umask(0o077)  # Match the production CLI's private operation journal.
    old=json.loads(package)
    stage=Production(Path(profile), old['sourceCommit'])
    if not stage.test_hosts or not stage.project.startswith('firma-randevu-mt12a-'):
        raise RuntimeError('Only the assigned synthetic Compose fixture may exercise the synthetic SQL.')
    backup.STAGING,backup.PRIVATE=stage,stage.backup_root
    migration.bind_private(stage.backup_root)
    stage.validate()
    tenant, other, operation = UUID(first), UUID(second), uuid4()
    key=UUID(key)
    container=stage.containers['tenant']
    history=backup.migration_contract('tenant')
    fixture='20990101000000_Mt12cForwardFixture'
    sql=f'''CREATE TABLE public."Mt12cForwardFixture" ("Id" integer PRIMARY KEY);
INSERT INTO public."__EFMigrationsHistory" VALUES ('{fixture}','10.0.12');'''
    manifest={**old,'target':[*history,fixture],'targetLast':fixture,'sql':backup.sha(sql.encode())}
    manifest['packageSha']=backup.sha(backup.packed({k:v for k,v in manifest.items() if k!='packageSha'}))
    reviewed=(manifest,sql,migration.reviewed_bytes(release.GRANTS).decode())
    state=migration.control_state(container,tenant,operation)
    arg=SimpleNamespace(tenant=tenant,operation=operation,key=key,pilot=UUID(int=0),version=UUID(state['version']),
                        routing_revision=state['revision'],approval=manifest['packageSha'])
    def step(name, expected=True, **overrides):
        args=SimpleNamespace(**(vars(arg)|dict(step=name)|overrides))
        try:
            response=release.execute(stage,args,reviewed)
        except RuntimeError as error:
            if expected:
                raise RuntimeError(f'{name}: {error}') from error
            return None
        if not expected:
            raise RuntimeError('Expected release rejection at '+name)
        return response
    with stage.lease():
        sibling=migration.control_state(container,other,operation)
        if sibling['status']!='Active':
            raise RuntimeError('Expected a separate reachable tenant.')
        stable=migration.preserved_data(container,state['db'])
        step('rollback-check',expected=False)
        step('plan',routing_revision=state['revision']+1,expected=False)
        step('plan',tenant=other,expected=False)
        step('plan',approval='0'*64,expected=False)
        step('plan')
        step('prepare')
        step('apply',expected=False)
        proof=step('prove')
        apply_sql=migration.apply_sql
        def lose_ack(*args,**kwargs):
            apply_sql(*args,**kwargs)
            raise RuntimeError('Fixture interrupted after commit acknowledgement boundary.')
        with patch.object(migration,'apply_sql',side_effect=lose_ack):
            step('apply',expected=False)
        result=step('resume')
        if not result['reconciled'] or migration.load(operation,'applied') is None:
            raise RuntimeError('Committed schema was not reconciled without repeating SQL.')
        current=migration.control_state(container,tenant,operation)
        actual=migration.preserved_data(container,state['db'],stable['columns'])
        if current['status']!='Maintenance' or migration.control_state(container,other,operation)!=sibling or actual!=stable:
            raise RuntimeError('Maintenance, unrelated tenant or data changed.')
        if proof['binding']['tenant']!=str(tenant):
            raise RuntimeError('Wrong tenant backup binding.')
        step('rollback-check',expected=False)
    print(json.dumps({'resume':True}))
