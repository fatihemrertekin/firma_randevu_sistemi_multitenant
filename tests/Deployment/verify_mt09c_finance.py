"""Synthetic HTTPS and PostgreSQL acceptance for the two newly onboarded finance targets."""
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
from verify_stg01_compose import IDENTITY, PLATFORM, require


@contextmanager
def hold_transaction(run, database, cluster, lock):
    command = [*run.engine,'exec','-i',run.proof(cluster),'psql','-XqAt','-U','postgres',
               '-d',database,'-v','ON_ERROR_STOP=1']
    with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL) as holder:
        try:
            holder.stdin.write(f"BEGIN;\nSET LOCAL lock_timeout='4s';\n\\o /dev/null\n{lock}\n\\o\nSELECT pg_backend_pid();\n".encode())
            holder.stdin.flush()
            output = holder.stdout.readline().strip()
            require(output.isdigit(), 'Fixture lock owner was not established.')
            yield int(output), holder.stdin
        finally:
            try:
                holder.communicate(b'ROLLBACK;\n',timeout=15)
            except subprocess.TimeoutExpired:
                holder.kill()
                holder.communicate()


def wait_for_queue(run, database, cluster, owner, expected):
    deadline = time.monotonic() + 6
    while time.monotonic() < deadline:
        waiting = run.sql(database, f'''WITH RECURSIVE waiting(pid) AS (
            SELECT {owner} UNION SELECT a.pid FROM pg_stat_activity a JOIN waiting w ON w.pid=ANY(pg_blocking_pids(a.pid)))
            SELECT count(*)-1 FROM waiting;''',cluster=cluster)
        if int(waiting) >= expected:
            return
        time.sleep(.05)
    raise RuntimeError('Fixture did not observe the requested lock queue.')


def verify(run, tenants, cli, command):
    a, b = [row['id'] for row in tenants]
    db = 'firma_randevu_mt_tenant_' + UUID(a).hex
    other = 'firma_randevu_mt_tenant_' + UUID(b).hex
    role = 'mt09_finance_' + UUID(a).hex

    def api(path, status=200, body=None, **options):
        payload = dict(path=path, status=status, **options)
        if body is not None:
            payload['body'] = body
        return json.loads(run.product_http('operator-onboarding', data=json.dumps(payload).encode()))

    def ledger(tenant, path='', status=200, body=None, **options):
        return api(f'/api/targets/{tenant}/subscription{path}', status, body, **options)

    api('/api/subscription', 404)
    api('/api/targets', 401, authenticated=False)
    active = api('/api/targets?includeSummary=true')
    require({(row['id'], row['status']) for row in active['items']} == {(a, 'available'), (b, 'available')},
            'Only the two verified targets are expected.')
    ledger(str(uuid4()), status=404)
    ar, br = (ledger(tenant)['routingRevision'] for tenant in (a,b))
    now = date.today()
    # Use the previous complete month so the period and due date are unambiguously started in UTC and Istanbul.
    ends = now.replace(day=1)
    start = (ends - timedelta(days=1)).replace(day=1)
    common = dict(startsOn=str(start), endsOn=str(ends), dueOn=str(start))
    period_a = dict(common, targetId=a, requestKey=str(uuid4()), amountTry='250.00')
    period_b = dict(common, targetId=b, requestKey=str(uuid4()), amountTry='400.00')
    pa, pb = f'/periods?routingRevision={ar}', f'/periods?routingRevision={br}'
    ledger(a, '/periods', 409, period_a)
    ledger(a, '/periods?routingRevision=999', 409, period_a)
    ledger(a, pa, 400, period_a, csrf=False)
    ledger(a, pa, 404, period_b)
    require(ledger(a, pa, 200, period_a) == ledger(a, pa, 200, period_a), 'Period retry must return the committed ID.')
    ledger(a, pa, 409, period_a | {'amountTry': '175.00'})
    ledger(b, pb, 200, period_b)
    version = lambda tenant: ledger(tenant)['periods'][0]['version']
    pay = dict(targetId=a, periodId=period_a['requestKey'], version=version(a), paidOn=str(now),
               amountTry='100.00', reference='mt09c-A', requestKey=str(uuid4()))
    payment_a = f'/payments?routingRevision={ar}'
    with ThreadPoolExecutor(max_workers=2) as jobs:
        first, second = list(jobs.map(lambda _: ledger(a, payment_a, 200, pay), range(2)))
    require(first == second and ledger(a)['paymentCount'] == 1, 'Concurrent idempotent payment must commit one row.')
    require(ledger(b)['payments'] == [], 'A payment leaked into B.')
    ledger(b, f'/payments?routingRevision={br}', 404,
           pay | dict(targetId=b, requestKey=str(uuid4())))
    ledger(b, f'/payments?routingRevision={br}', 200,
           pay | dict(targetId=b, periodId=period_b['requestKey'], version=version(b), amountTry='400.00',
                      reference='mt09c-B', requestKey=str(uuid4())))
    require(ledger(a)['startedTotals']['outstandingTry'] == '150.00' and
            ledger(b)['startedTotals']['outstandingTry'] == '0.00', 'Partial and full payments must remain separate.')
    ledger(a, f'/payments/{first["id"]}/correct?routingRevision={ar}', 200,
           dict(targetId=a, requestKey=str(uuid4()), periodId=period_a['requestKey'], version=version(a),
                paidOn=str(now), amountTry='125.00', reason='Sentetik düzeltme'))
    current = ledger(a)
    require(current['startedTotals'] == dict(amountTry='250.00',paidTry='125.00',outstandingTry='125.00') and
            current['paymentCount'] == 3 and sum(row['reversed'] for row in current['payments']) == 1,
            'Correction must preserve the original and add a reversal plus replacement.')

    credential_path = 'operator-config/finance-' + UUID(a).hex
    actual = run.exec('inputs','cat','/proof/'+credential_path)
    try:
        run.private_write(credential_path, b'0'*64)
        ledger(a, status=503)
    finally:
        run.private_write(credential_path, actual)
    run.sql('postgres', f"ALTER DATABASE {db} SET app.tenant_id='{b}';")
    try:
        ledger(a, status=503)
    finally:
        run.sql('postgres', f"ALTER DATABASE {db} SET app.tenant_id='{a}';")
    duplicate_server = uuid4()
    run.sql(PLATFORM, f'''SET ROLE operator_control_owner; INSERT INTO control."Servers"
        ("Id","Code","DisplayName","PostgresEndpointReference","EnabledForProvisioning","CreatedAt","UpdatedAt","Version")
        VALUES ('{duplicate_server}','fixture-endpoint','Belirsiz sentetik hedef','mt-production',false,now(),now(),gen_random_uuid());''')
    try:
        ledger(a, status=404)
    finally:
        run.sql(PLATFORM, f'''SET ROLE operator_control_owner; DELETE FROM control."Servers" WHERE "Id"='{duplicate_server}';''')
    run.sql(db, f'GRANT SELECT ON public."AspNetUsers" TO {role};')
    try:
        ledger(a, status=503)
    finally:
        run.sql(db, f'REVOKE SELECT ON public."AspNetUsers" FROM {role};')
    require(run.sql('postgres', f"SELECT NOT has_database_privilege('{role}','{other}','CONNECT');") == 't',
            'Finance role must not connect to B.')
    checks = run.sql(db, f"""SELECT NOT has_any_column_privilege('{role}','public."Appointments"','SELECT,INSERT,UPDATE')
        AND NOT has_any_column_privilege('{role}','public."AspNetUsers"','SELECT,INSERT,UPDATE')
        AND NOT has_table_privilege('{role}','public."SubscriptionPayments"','UPDATE,DELETE,TRUNCATE');""")
    require(checks == 't', 'Finance role can reach unrelated or immutable data.')
    require(cli('finance-tenant','--tenant',a)['finance']=='verified', 'Finance upgrade must reconcile without rotation.')
    before = [ledger(tenant)['startedTotals'] for tenant in (a,b)]
    run.compose('restart','operator')
    run.healthy('operator')
    require([ledger(tenant)['startedTotals'] for tenant in (a,b)] == before, 'Finance data must survive process restart.')

    key, archive = uuid4(), uuid4()
    cli('newkey', '--key', key)
    captured = cli('backup', '--key', key, '--tenant', a, '--archive', archive)
    require(captured['result']=='complete', 'Encrypted finance capture failed.')
    image = 'postgres:18.6-trixie@sha256:' + run.postgres_digest
    if os.name == 'nt':
        root = '/production-recovery'
        run.exec('admin','sh','-ec','''umask 077
mkdir -p "$1/keys" "$1/packages" "$1/backup/reports"
cp "$2/backup/keys/$3.key" "$1/keys/"
cp "$2/backup/packages/$4.frbk" "$1/packages/"''','fixture',root,run.volume_path,key.hex,archive.hex)
        result = linux.shell([*command,'restore','--root',root,'--postgres-image',image,'--tenant',a,'--key',str(key),
                              '--archive',str(archive),'--tenant-only'],timeout=180)
    else:
        with tempfile.TemporaryDirectory(prefix='mt09c-restore-',dir='/run') as scratch:
            root = Path(scratch)/'production-recovery'
            subprocess.run(['sh','-ec','''umask 077
mkdir -p "$1/keys" "$1/packages" "$1/backup/reports"
cp "$2/backup/keys/$3.key" "$1/keys/"
cp "$2/backup/packages/$4.frbk" "$1/packages/"''','fixture',str(root),run.volume_path,key.hex,archive.hex],check=True)
            result = linux.shell([*command,'restore','--root',str(root),'--postgres-image',image,'--tenant',a,'--key',str(key),
                                  '--archive',str(archive),'--tenant-only'],timeout=180)
    require(result.returncode == 0, 'Finance restore: ' + result.stderr.decode(errors='replace')[-240:])
    restored = json.loads(result.stdout)
    require(restored['databases']['tenant']['sourceDataAndSchemaMatch'] and restored['databases']['tenant']['closed'],
            'Restored ledger or quarantine mismatch.')
    # The platform change is already in flight when an old-revision write enters the queue.
    with ThreadPoolExecutor(max_workers=1) as jobs:
        with hold_transaction(run, PLATFORM, 'pg',
             'SELECT pg_advisory_xact_lock(70407,1);') as (pid, connection):
            operation = jobs.submit(ledger,a,payment_a,404,pay | {'requestKey':str(uuid4())})
            wait_for_queue(run, PLATFORM, 'pg', pid, 1)
            connection.write(f'''SET LOCAL ROLE operator_control_owner;
                UPDATE control."Installations" SET "Status"='Maintenance',"Version"=gen_random_uuid(),
                "RoutingRevision"="RoutingRevision"+1 WHERE "Id"='{a}';
                COMMIT;\n'''.encode())
            connection.flush()
        operation.result(timeout=12)
    ledger(a, status=404)
    ledger(a, payment_a, 404, pay)
    require(ledger(b)['startedTotals'] == before[1], 'B ledger must stay available during A maintenance.')
    b_payment = pay | dict(targetId=b, periodId=period_b['requestKey'], version=version(b),
                           requestKey=str(uuid4()), reference='mt09c-logout')
    with ThreadPoolExecutor(max_workers=2) as jobs:
        with hold_transaction(run, IDENTITY, 'identity',
            'SELECT "Id" FROM "AspNetUsers" FOR UPDATE;') as (pid, connection):
            logout = jobs.submit(api,'/api/auth/logout',204,{})
            wait_for_queue(run, IDENTITY, 'identity', pid, 1)
            rejected = jobs.submit(ledger,b,f'/payments?routingRevision={br}',401,b_payment)
            wait_for_queue(run, IDENTITY, 'identity', pid, 2)
            connection.write(b'COMMIT;\n')
            connection.flush()
        logout.result(timeout=12)
        rejected.result(timeout=12)
    require(run.sql(other, f"""SELECT count(*) FROM "SubscriptionPayments"
        WHERE "RequestKey"='{b_payment["requestKey"]}';""") == '0', 'A revoked Operator session wrote a payment.')
    return {'financeLedger': True, 'financeIsolation': True, 'financeRestart': True, 'financeBackupRestore': True,
            'maintenanceFence': True, 'logoutFence': True}
