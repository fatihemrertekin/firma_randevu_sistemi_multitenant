"""Scoped Linux Compose performance and platform-pool acceptance for MT11-A."""

from collections import Counter
import json
import math
import re
import secrets
import subprocess
import time

from verify_stg01_linux import BOOKING, MARKER, PANEL, PLATFORM, ROOT, require, required, wait


VARIANTS = {'A':'', 'B':'Batch', 'C':'PlatformPool', 'D':'Combined'}
WINDOW = '/proof/app-config/perf-window'


def configure(fixture, experiment='', *, metrics=False, workers=False, address=None, private_pool=False):
    env = {'Staging__PerformanceExperiment':experiment, 'TenantRouting__PerformanceMetrics':str(metrics).lower(),
           'TenantRouting__EnableWorkers':str(workers).lower(),
           'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command':'Warning'}
    if metrics:
        env['DOTNET_STARTUP_HOOKS'] = '/run/staging-config/mt11a-hook.dll'
    if address is not None:
        env['Staging__DatabaseAddress'] = address
    app = {'environment':env}
    if private_pool:
        env.update(Staging__UseTestHosts='false', Staging__EnablePlatformPool='true')
        app['healthcheck'] = {'test':['CMD','curl','--fail','--silent','--header',
                                     'Host: panel-staging.firmarandevu.com','http://127.0.0.1:8080/health/ready']}
    fixture.overlay.write_text(json.dumps({'services':{'app':app}}),encoding='ascii')
    fixture.overlay_enabled = True
    fixture.up('app')


def load_hook(fixture):
    project = fixture.work/'perf-hook'
    project.mkdir()
    (project/'MeasurementHook.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>
<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>''',encoding='ascii')
    (project/'StartupHook.cs').write_bytes((ROOT/'tests/Deployment/mt11a_perf_hook.cs').read_bytes())
    required(['dotnet','build',str(project/'MeasurementHook.csproj'),'-c','Release','--nologo'],name='MT11-A fixture ölçüm derlemesi',timeout=75)
    hook = '/proof/app-config/mt11a-hook.dll'
    fixture.copy('inputs',project/'bin/Release/net10.0/MeasurementHook.dll',hook)
    fixture.exec('inputs','sh','-ec','chmod 600 "$1"; chown 1654:1654 "$1"','permissions',hook)


CLIENT = r'''
from stg01_product_http import BOOKING, TLS, Connection
from concurrent.futures import ThreadPoolExecutor
import json, math, sys, threading, time

targets, length, rate = json.loads(sys.argv[1])
peer=threading.local()
samples=[]
def request(i, due):
    slug, profile = targets[i % len(targets)]
    if not hasattr(peer,'client'):
        peer.client=Connection(BOOKING,443,context=TLS,timeout=5)
    try:
        peer.client.request('GET',f'/{slug}/api/public-booking/catalog?pageSize=5')
        with peer.client.getresponse() as response:
            body=response.read()
            outcome=str(response.status)
            if outcome=='200' and json.loads(body)['business']['name']!=profile:
                outcome='wrong-tenant'
    except (OSError,TimeoutError,ValueError) as error:
        peer.client.close(); outcome='timeout' if isinstance(error,TimeoutError) else type(error).__name__
    return [outcome,(time.monotonic()-due)*1000]

count=math.floor(length*rate)
with ThreadPoolExecutor(max_workers=4) as pool:
    start=time.monotonic()+.15
    for i in range(count):
        due=start+i/rate
        time.sleep(max(0,due-time.monotonic()))
        samples.append(pool.submit(request,i,due))
    time.sleep(max(0,start+length-time.monotonic()))
    samples=[item.result() for item in samples]
print(json.dumps([time.monotonic()-start,samples]))
'''


def stats(fixture):
    query = '''SELECT json_build_object(
 'platformSessions',sum(sessions) FILTER (WHERE datname='firma_randevu_mt_platform'),
 'tenantSessions',sum(sessions) FILTER (WHERE datname LIKE 'firma_randevu_mt_tenant_%'),
 'wal',pg_current_wal_lsn()-'0/0'::pg_lsn,
 'active',(SELECT count(*) FROM pg_stat_activity WHERE usename='operator_control_router' AND state='active'),
 'idle',(SELECT count(*) FROM pg_stat_activity WHERE usename='operator_control_router' AND state='idle'),
 'openTenant',(SELECT count(*) FROM pg_stat_activity WHERE usename LIKE 'mt07_runtime_%'),
 'max',current_setting('max_connections')::int,
 'reserved',current_setting('reserved_connections')::int+current_setting('superuser_reserved_connections')::int)
 FROM pg_stat_database;'''
    return json.loads(fixture.sql('postgres',query))


def usage(fixture,key):
    raw = fixture.exec(key,'sh','-ec','cat /sys/fs/cgroup/cpu.stat; printf "ram "; cat /sys/fs/cgroup/memory.current; printf "peak "; cat /sys/fs/cgroup/memory.peak')
    return {line.split()[0]:int(line.split()[1]) for line in raw.decode().splitlines()}


def traffic(fixture, targets, length):
    raw = fixture.exec('proxy','python','/tmp/mt11a-load.py',json.dumps([targets,length,.8]),timeout=length+18)
    duration, samples = json.loads(raw)
    status = Counter(x[0] for x in samples)
    ordered = sorted(x[1] for x in samples if x[0]=='200')
    require(not status.get('wrong-tenant'),'MT11-A katalog tenant kimliği uyuşmuyor.')
    def at(p):
        return round(ordered[math.ceil(len(ordered)*p)-1],3) if ordered else None
    return dict(duration=round(duration,3),n=len(samples),status=dict(status),rps=round(len(ordered)/duration,3),
                p50=at(.5),p95=at(.95),p99=at(.99),errorRate=(len(samples)-len(ordered))/len(samples))


def capture(fixture, variant, targets, length, *, metrics=True, workers=False):
    configure(fixture, VARIANTS[variant], metrics=metrics, workers=workers)
    fixture.healthy('app')
    warm = traffic(fixture,targets,15)
    require(warm['errorRate']==0,'MT11-A ısınma sırasında hata gözlendi.')
    before = stats(fixture)
    cpu_before = {key:usage(fixture,key) for key in ('app','pg')}
    if metrics:
        fixture.exec('inputs','touch',WINDOW)
        time.sleep(.25)
    try:
        result = traffic(fixture, targets, length)
    finally:
        if metrics:
            fixture.exec('inputs','rm',WINDOW)
    cpu_after = {key:usage(fixture,key) for key in ('app','pg')}
    after = stats(fixture)
    require(after['active']+after['idle']<= (2 if variant in ('C','D') else 1) and after['max']-after['reserved']>=10,
            'Platform bağlantı bütçesi aşıldı.')
    result['pg'] = {k:after[k]-before[k] for k in ('platformSessions','tenantSessions','wal')}
    result['pg']['immediateIdle'] = after['idle']
    result['usage'] = {key:{'meanCpuPctOneCore':round((cpu_after[key]['usage_usec']-cpu_before[key]['usage_usec'])/(10_000*result['duration']),2),
                            'ramEndMiB':round(cpu_after[key]['ram']/2**20,2),'containerLifetimePeakMiB':round(cpu_after[key]['peak']/2**20,2)}
                       for key in cpu_before}
    if metrics:
        def summary():
            logs = fixture.docker('logs',fixture.proof('app')).decode(errors='replace').splitlines()
            found = [line[len('MT11A_PERF '):] for line in logs if line.startswith('MT11A_PERF ')]
            return json.loads(found[-1]) if found else None
        wait(summary,'MT11-A ölçüm dinleyicisi sonuç üretmedi.',seconds=8)
        result['stages'] = summary()
    return result


def benchmark(fixture, maximum, window_seconds, controls_only=False):
    load_hook(fixture)
    configure(fixture)
    fixture.healthy('app')
    fixture.copy('proxy',ROOT/'tests/Deployment/stg01_product_http.py','/tmp/stg01_product_http.py')
    fixture.write('proxy','/tmp/mt11a-load.py',CLIENT)
    package = json.loads(fixture.operation('stg01-package'))
    targets = []
    databases = []
    report = {}
    for level in (3,10):
        if level > maximum:
            break
        for index in range(len(targets)+1,level+1):
            slug,profile = fixture.tenant(f'p{index:02d}',package)
            database = fixture.sql(PLATFORM,f'''SELECT "DatabaseName" FROM control."Installations" WHERE "Code"='{slug}' ''')
            require(re.fullmatch('firma_randevu_mt_tenant_[a-f0-9]{32}',database),'Benchmark DB fixture kimliği uyuşmuyor.')
            seed = (ROOT/'deploy/mt04a-performance-seed.sql').read_text(encoding='utf-8-sig')
            seed = seed.replace("TIMESTAMPTZ '2026-11-27 06:00:00Z'", "(CURRENT_DATE + TIME '06:00:00') AT TIME ZONE 'UTC'")
            fixture.sql(database,seed,name='MT11-A sentetik benchmark verisi')
            targets.append([slug,profile])
            databases.append(database)
        if controls_only:
            break
        values = {}
        for variant in ('A','B','C','D'):
            values[variant] = capture(fixture,variant,targets,window_seconds)
            print('MT11A_CASE '+json.dumps({'tenants':level,'variant':variant,**values[variant]}),flush=True)
        report[str(level)] = values
        if any(case['p95'] is None or case['p95']>250 or case['p99']>500 or case['errorRate']>.001 for case in values.values()):
            break
    three = targets[:3]
    if three:
        jobs = []
        if controls_only:
            for database in databases[:3]:
                line = fixture.sql(database,'''UPDATE "AppointmentTimeBlocks" SET
 "Status"='Pending', "PendingExpiresAt"=clock_timestamp()-interval '1 second'
WHERE "AppointmentId"=(SELECT "AppointmentId" FROM "AppointmentTimeBlocks" ORDER BY "StartsAt" DESC LIMIT 1)
RETURNING "AppointmentId";''')
                require(re.fullmatch(r'[a-f0-9-]{36}',line),'Bekleyen sentetik worker randevusu hazırlanamadı.')
                jobs.append((database,line))
        off = capture(fixture,'A',three,window_seconds,metrics=False)
        require(all(fixture.sql(database,f'''SELECT "Status" FROM "AppointmentTimeBlocks" WHERE "AppointmentId"='{job}';''')=='Pending'
                    for database,job in jobs),'Worker kapalıyken sentetik randevu değişti.')
        if jobs:
            # The off run establishes an untouched backlog. Give the on run the same expiry offset.
            for database,job in jobs:
                fixture.sql(database,f'''UPDATE "AppointmentTimeBlocks" SET "PendingExpiresAt"=clock_timestamp()-interval '1 second'
 WHERE "AppointmentId"='{job}' AND "Status"='Pending';''')
        worker = capture(fixture,'A',three,window_seconds,workers=True)
        require(worker['stages'].get('worker.discovery',{}).get('count',0)>0 and worker['stages'].get('worker.batch',{}).get('count',0)>0,
                'MT11-A sentetik worker keşfi veya batch ölçümü eksik.')
        report['controls'] = {'withoutInstrumentation':off,'workersOn':worker}
        if jobs:
            delays = [fixture.sql(database,f'''SELECT round(extract(epoch FROM
 (a."OccurredAt"-t."PendingExpiresAt"))*1000) FROM "AppointmentAudits" a
 JOIN "AppointmentTimeBlocks" t ON a."AppointmentId"=t."AppointmentId"
 WHERE a."AppointmentId"='{job}' AND a."Kind"='Expired' AND t."Status"='Cancelled';''') for database,job in jobs]
            require(all(re.fullmatch(r'\d+',delay) for delay in delays),'Worker sentetik expiry zinciri tamamlanmadı.')
            report['controls']['expiry'] = {'before':len(jobs),'after':0,'milliseconds':[int(delay) for delay in delays]}
        print('MT11A_CONTROLS '+json.dumps(report['controls']),flush=True)
    configure(fixture,'PlatformPool')
    fixture.healthy('app')
    # The health check opens platform sessions periodically, so a true idle window is verified after shutdown.
    fixture.compose('stop','app')
    wait(lambda:stats(fixture)['idle']==0 and stats(fixture)['active']==0,'Platform pool uygulama kapanışında temizlenmedi.',seconds=10)
    return report


def security(fixture):
    configure(fixture,'Combined')
    fixture.healthy('app')
    readiness=lambda code: fixture.https(PANEL,'/health/ready',code)
    readiness(200)
    cases={}
    history='control."__EFMigrationsHistory"'
    head='20261129204000_TenantProductReadiness'
    version=fixture.sql(PLATFORM,f"SELECT \"ProductVersion\" FROM {history} WHERE \"MigrationId\"='{head}';")
    require(re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+',version),'Platform fixture migration sürümü bulunamadı.')
    for name,db,change,restore in (
        ('marker','postgres',f"ALTER DATABASE {PLATFORM} SET app.platform_instance='wrong-mt11a-fixture';",
         f"ALTER DATABASE {PLATFORM} SET app.platform_instance='{MARKER}';"),
        ('CONNECT_Baska_DB','postgres','GRANT CONNECT ON DATABASE postgres TO operator_control_router;',
         'REVOKE CONNECT ON DATABASE postgres FROM operator_control_router;'),
        ('role','postgres','ALTER ROLE operator_control_router CREATEROLE;',
         'ALTER ROLE operator_control_router NOCREATEROLE;'),
        ('role_identity','postgres','ALTER ROLE operator_control_router RENAME TO mt11a_fixture_renamed;',
         'ALTER ROLE mt11a_fixture_renamed RENAME TO operator_control_router;'),
        ('history_missing',PLATFORM,f"DELETE FROM {history} WHERE \"MigrationId\"='{head}';",
         f"INSERT INTO {history} VALUES ('{head}','{version}');"),
        ('history_extra',PLATFORM,f"INSERT INTO {history} VALUES ('29990101000000_Extra','10.0.12');",
         f"DELETE FROM {history} WHERE \"MigrationId\"='29990101000000_Extra';"),
        ('history_wrong',PLATFORM,f"UPDATE {history} SET \"MigrationId\"='20261129204000_Wrong' WHERE \"MigrationId\"='{head}';",
         f"UPDATE {history} SET \"MigrationId\"='{head}' WHERE \"MigrationId\"='20261129204000_Wrong';"),
    ):
        fixture.sql(db,change)
        try:
            readiness(503)
        finally:
            fixture.sql(db,restore)
        readiness(200)
        cases[name]=True

    # Hold a table lock on the fixture while a real routed platform command waits. The
    # application deadline must fail closed and the following checkout must be usable.
    with subprocess.Popen([*fixture.engine,'exec',fixture.proof('pg'),'psql','-XqAtw','-v','ON_ERROR_STOP=1',
                           '-U','postgres','-d',PLATFORM,'-c',
                           f'BEGIN; LOCK TABLE {history} IN ACCESS EXCLUSIVE MODE; SELECT pg_sleep(8); COMMIT;'],
                          stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL) as blocker:
        try:
            wait(lambda:fixture.sql(PLATFORM,f"""SELECT EXISTS(SELECT FROM pg_locks
 WHERE relation='{history}'::regclass AND mode='AccessExclusiveLock' AND granted);""")=='t',
                 'Platform test kilidi alınmadı.', seconds=4)
            readiness(503)
            require(blocker.wait(timeout=12)==0,'Platform test kilidi bitmedi.')
        finally:
            if blocker.poll() is None: blocker.kill()
    readiness(200)
    require(fixture.sql('postgres',"""SELECT count(*) FROM pg_stat_activity
 WHERE usename='operator_control_router' AND state LIKE 'idle in transaction%';""")=='0',
            'Platform timeout sonrası açık transaction kaldı.')
    cases['timeout_reuses_clean_pool']=True

    # The existing TLS hostname still reaches the same DB. The pinned endpoint proof must reject it.
    configure(fixture,'Combined',address=fixture.database_ip+'.5')
    def live():
        try:
            fixture.https(PANEL,'/health/live',200)
            return True
        except RuntimeError:
            return False
    wait(live,'Yanlış endpoint deneyi için Kestrel başlamadı.',seconds=20)
    readiness(503)
    configure(fixture,'Combined')
    fixture.healthy('app')
    cases['endpoint']=True

    fixture.compose('stop','stg01-tenant-db')
    readiness(503)
    fixture.up('pg')
    fixture.healthy('pg')
    fixture.healthy('app')
    readiness(200)
    cases['platform_outage']=True

    credential='/proof/app-config/platform-password'
    rotated=secrets.token_hex(32)
    def publish(secret):
        temporary=credential+'.mt11a'
        fixture.write('inputs',temporary,secret)
        fixture.exec('inputs','sh','-ec','chmod 600 "$1"; chown 1654:1654 "$1"; mv "$1" "$2"','rotation',temporary,credential)

    readiness(200)
    require(stats(fixture)['idle']>0,'Credential rotasyonu öncesi fiziksel platform bağlantısı bulunamadı.')
    publish(rotated)
    readiness(503)
    wait(lambda:stats(fixture)['idle']==0,'Eski platform havuzu kapanmadı.',seconds=8)
    publish(fixture.router)
    readiness(503)
    fixture.compose('restart','app')
    fixture.healthy('app')
    readiness(200)
    cases['credential_fence_and_restart']=True
    private_pool_gate(fixture)
    cases['private_pool_permit_gate']=True
    return cases


def private_pool_gate(fixture):
    permit='/proof/app-config/platform-pool-permit'
    address=fixture.database_ip+'.4'
    proxy=fixture.address+'.6'
    def publish(revision):
        temporary=permit+'.next'
        fixture.write('inputs',temporary,f'{revision}\n{proxy}\n{address}\n')
        fixture.exec('inputs','sh','-ec','chmod 600 "$1"; chown 1654:1654 "$1"; mv "$1" "$2"',
                     'permit',temporary,permit)

    publish(fixture.revision)
    try:
        configure(fixture,private_pool=True)
        fixture.healthy('app')
        require(stats(fixture)['idle'] in (1,2),'Staging permit did not activate a bounded pool.')
        publish('0'*40)
        wait(lambda:stats(fixture)['idle']==0,'Revoked staging permit did not retire the pool.',seconds=24)
        publish(fixture.revision)
        result=fixture.exec('app','curl','--silent','--output','/dev/null','--write-out','%{http_code}',
                            '--header','Host: panel-staging.firmarandevu.com','http://127.0.0.1:8080/health/ready')
        require(result==b'503','Restoring a permit reactivated a retired pool.')
    finally:
        fixture.exec('inputs','rm','-f',permit)
        configure(fixture)
        fixture.healthy('app')
