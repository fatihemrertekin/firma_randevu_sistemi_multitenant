"""Run the production profile against two owned Linux Compose tenants with local TLS."""
import argparse
from contextlib import closing, nullcontext
import json
import os
from pathlib import Path
import re
import secrets
import sys
import tempfile
from uuid import UUID, uuid4

import verify_stg01_linux as linux
from verify_stg01_compose import ComposeRun, IDENTITY, LABEL, PLATFORM, ROOT, SERVER, require, required, wait

HOSTS = ('panel.firmarandevu.com', 'randevu.firmarandevu.com', 'operator.firmarandevu.com')
MODE = 'MultiTenantProduction'
CONFIG = '/run/mt-production-config'
KEYS = '/run/mt-production-keys'


class ProductionRun(ComposeRun):
    hosts = HOSTS

    def __init__(self, scratch, options):
        super().__init__(scratch, options)
        # The historical rollback image understands only the legacy ID. All current routing
        # acceptance uses an independently assigned ID, as the real deployment does.
        self.server_id = SERVER if options.central_release_only and options.previous_release_images else str(uuid4())
        self.project = 'firma-randevu-mt12a-' + self.run
        self.volume = self.project + '-inputs'
        self.fixture = scratch / 'production.compose.json'
        self.services.update(pg='mt-production-tenant-db', identity='mt-production-identity-db')
        self.postgres_digest = options.postgres_digest
        self.compose_source = ROOT / 'deploy/compose.mt-production.yaml'

    def compose(self, *args, data=None, timeout=150):
        return self.docker('compose', '--project-name', self.project, '--env-file', os.devnull,
                           '-f', str(self.fixture), *args, data=data, timeout=timeout,
                           name='MT12-A izole Compose')

    def render(self):
        variables = {
            'MT_PROD_APP_IMAGE': 'fixture.invalid/app', 'MT_PROD_APP_SHA256': 'a'*64,
            'MT_PROD_OPERATOR_IMAGE': 'fixture.invalid/operator', 'MT_PROD_OPERATOR_SHA256': 'b'*64,
            'MT_PROD_POSTGRES_SHA256': self.postgres_digest, 'MT_PROD_PROXY_IP': self.address+'.6',
            'MT_PROD_TENANT_DB_IP': self.database_ip+'.4', 'MT_PROD_TENANT_DB_SUBNET': self.database_ip+'.0/24',
            'MT_PROD_IDENTITY_DB_SUBNET': self.identity_ip+'.0/24', 'MT_PROD_IDENTITY_DB_IP': self.identity_ip+'.4',
            'MT_PROD_INGRESS_SUBNET': self.address+'.0/24'
        }
        fixture_env = self.work/'production.env'
        fixture_env.write_text(''.join(f'{name}={value}\n' for name,value in variables.items()), encoding='ascii')
        rendered = json.loads(self.docker('compose','--project-name',self.project,'--env-file',str(fixture_env),
                                          '-f',str(self.compose_source),'config','--format','json'))
        services = rendered['services']
        require(set(services)==set(self.services.values()) and all(
                '@sha256:' in service['image'] and not service.get('ports') and 'build' not in service and
                service['cgroup_parent']=='firma-randevu-production.slice' for service in services.values()),
                'Production Compose image and port contract differs.')
        require(all(network.get('internal') for network in rendered['networks'].values()) and
                set(services['app']['networks'])=={'tenant-db','ingress'} and
                set(services['operator']['networks'])=={'tenant-db','identity-db','ingress'},
                'Production network membership differs.')
        for service in services.values():
            # Fixture owns the volumes and networks. It has no systemd parent or real registry inputs.
            del service['cgroup_parent']
            service['restart']='no'
            for volume in service['volumes']:
                if volume['type']=='bind':
                    source=volume['source']
                    require(source.startswith('/var/lib/firma-randevu-mt-production/'), 'Unexpected production bind.')
                    volume['source']=self.volume_path+'/'+source.rsplit('/',1)[1]
        for kind,image in (('app',self.app_image),('operator',self.op_image)):
            runtime=services[kind]
            require(runtime['user']=='1654:1654' and runtime['read_only'] and runtime['cap_drop']==['ALL'],
                    'Production runtime hardening differs.')
            runtime['image']=image
        rendered['networks']['ingress']={'name':self.net,'external':True}
        self.fixture.write_text(json.dumps(rendered),encoding='ascii')

    def setup(self):
        self.identity_ip='172.29.'+str(secrets.randbelow(190)+32)
        self.network=self.docker('network','create','--internal','--subnet',self.address+'.0/24',
                                 '--label',f'{LABEL}={self.run}',self.net).decode().strip()
        self.inputs()
        self.render()
        self.up('pg','identity')
        self.healthy('pg')
        self.healthy('identity')
        linux.MARKER='firma-randevu-production-platform'
        self.install_platform('mt-production')
        self.operator_password=self.prepare_identity(self.services['identity'],CONFIG,KEYS)
        self.sql(IDENTITY,"ALTER DATABASE firma_randevu_mt_operator SET app.operator_identity='firma-randevu-production-operator';",
                 cluster='identity')
        for folder,name,value in (('app-config','platform-password',self.router),
                                  ('operator-config','platform-password',self.control),
                                  ('operator-config','identity-password',self.identity_password)):
            self.private_write(folder+'/'+name,value)
        self.private_write('app-config/server-id', self.server_id + '\n')
        self.private_write('app-config/booking-quota-keys', secrets.token_hex(32) + '\n')
        self.up('app','operator')
        self.healthy('app')
        self.healthy('operator')

    def private_write(self, name, value):
        self.write('inputs','/proof/'+name,value)
        self.exec('inputs','chmod','600','/proof/'+name)
        self.exec('inputs','chown','1654:1654','/proof/'+name)

    def prepare_tenant_files(self, tenant, database, runtime, secret):
        self.exec('inputs','install','-d','-o','1654','-g','1654','-m','700',f'/proof/app-keys/tenants/{tenant.hex}')
        self.private_write(f'app-config/credentials/{tenant.hex}.json',json.dumps(dict(
            TenantId=str(tenant), Database=database, Role=runtime, EndpointReference='mt-production', Password=secret)))

    def publish_tenant_files(self, tenant):
        # The ordinary HTTPS flow first creates this fixture's protected key material.
        pass

    def operation(self, command, data=None):
        if command=='stg01-package':
            return self.docker('exec','-i','-e','FIRMA_STG01_OPERATIONS=1','-e','DOTNET_ENVIRONMENT=Staging',
                               '-e','ASPNETCORE_ENVIRONMENT=Staging', self.proof('app'),
                               'dotnet','Server.dll',command,timeout=75)
        require(command=='stg01-owner','Unexpected fixture command.')
        owner=json.loads(data)
        tid=owner['Id'].replace('-','')
        require(re.fullmatch(r'[0-9a-f]{32}',tid) is not None,'Fixture owner ID differs.')
        credential=json.loads(self.exec('inputs','cat',f'/proof/app-config/credentials/{tid}.json'))
        conn=f"Host={self.services['pg']};Database={credential['Database']};Username={credential['Role']};Password={credential['Password']};SSL Mode=VerifyFull;Root Certificate={CONFIG}/postgres-ca.crt;Pooling=false"
        script="""IFS= read -r ConnectionStrings__AppDatabase
IFS= read -r APP_BOOTSTRAP_OWNER_EMAIL
IFS= read -r APP_BOOTSTRAP_OWNER_PASSWORD
export ConnectionStrings__AppDatabase APP_BOOTSTRAP_OWNER_EMAIL APP_BOOTSTRAP_OWNER_PASSWORD
export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development TenantRouting__Mode=SingleTenant
export Auth__KeysDirectory=/tmp/fixture-owner-keys
export IdentityEmail__Mode=Local
unset MultiTenantProduction__ConfigurationDirectory MultiTenantProduction__KeysDirectory MultiTenantProduction__EnablePlatformPool MultiTenantProduction__DatabaseAddress
unset TenantRouting__EnablePublicBooking ReverseProxy__Enabled ReverseProxy__KnownProxyIp
exec dotnet Server.dll bootstrap-owner
"""
        self.compose('run','--rm','--no-deps','-T','--entrypoint','/bin/sh','app','-ec',script,
                     data=('\n'.join([conn,owner['Email'],owner['Password']])+'\n').encode())

    def startup_negatives(self):
        def rejects(service, flags=()):
            args=['compose','--project-name',self.project,'--env-file',os.devnull,'-f',str(self.fixture),
                  'run','--rm','--no-deps','-T',*sum((['-e',item] for item in flags),[]),service]
            result=linux.shell([*self.engine,*args],timeout=20)
            require(result.returncode!=0 and b'InvalidOperationException' in result.stderr,
                    'Production startup did not fail closed.')

        for service,flags in (
            ('app',('MultiTenantProduction__ConfigurationDirectory=/run/staging-config',)),
            ('app',('TenantRouting__Mode=SingleTenant',)),
            ('app',('Staging__UseTestHosts=true',)),
            ('app',('TenantRouting__EnableWorkers=true',)),
            ('app',('MultiTenantProduction__EnablePlatformPool=true',)),
            ('app',('WhatsApp__Enabled=true',)),
            ('app',('ConnectionStrings__AppDatabase=Host=127.0.0.1',)),
            ('operator',('SubscriptionTargets__0__ConnectionString=Host=127.0.0.1',))
        ):
            rejects(service, flags)
        configured = '/proof/app-config/server-id'
        self.exec('inputs','mv',configured,configured+'.saved')
        try:
            rejects('app')
            for value in ('\n', str(UUID(int=0)), 'not-a-server-id'):
                self.private_write('app-config/server-id', value)
                rejects('app')
        finally:
            self.exec('inputs','mv','-f',configured+'.saved',configured)

    def product_http(self, *args, data=None):
        command=[*self.engine,'exec','-i',self.proof('proxy'),'python','/tmp/mt12a_product_http.py',*args]
        result=linux.shell(command,data=data,timeout=90)
        if result.returncode:
            # Report only the probe's synthetic route and status, without bodies or credentials.
            status=re.search(rb'RuntimeError: (/[a-zA-Z0-9/_-]+: HTTP \d{3}, expected \d{3})',result.stderr)
            raise RuntimeError(status[1].decode() if status else 'MT12-A synthetic product assertion failed.')
        return result.stdout

    def verify_runtime(self, operator_security=False):
        panel,booking,operator=self.hosts
        self.https(panel,'/health/ready',200,revision=True)
        self.https(panel,'/giris',200)
        self.https(booking,'/not-present/api/public-booking/catalog',404)
        self.https(operator,'/health/ready',200)
        self.https(operator,'/api/control/installations',401)
        self.https(operator,'/api/targets',401)
        wrong_host="""import http.client, socket, ssl, sys
host=sys.argv[1]
context=ssl.create_default_context(cafile='/tmp/http-ca.crt')
with socket.create_connection(('127.0.0.1',443),timeout=5) as peer:
    client=http.client.HTTPSConnection(host,context=context)
    client.sock=context.wrap_socket(peer,server_hostname=host)
    client.request('GET','/giris',headers={'Host':'firmarandevu.com'})
    assert client.getresponse().status in (400,404)
"""
        self.exec('proxy','python','-c',wrong_host,panel,name='Bilinmeyen production Host reddi')
        for kind in ('app','operator'):
            code=self.exec(kind,'bash','-ec',"""exec 3<>/dev/tcp/127.0.0.1/8080
printf 'GET /api/auth/csrf HTTP/1.1\r\nHost: %s\r\nConnection: close\r\n\r\n' "$1" >&3
head -n 1 <&3""",'probe',panel if kind=='app' else operator)
            require(b'403' in code,'Direct product access was not refused.')
        self.startup_negatives()
        package=json.loads(self.operation('stg01-package'))
        require(len(package['Migrations'])==46 and len(package['PlatformMigrations'])==3,'Migration package mismatch.')
        owners=[]
        for suffix in ('a','b'):
            password='Aa!9'+secrets.token_hex(20)
            slug,name=self.tenant(suffix,package,password)
            self.https(booking,f'/{slug}/api/public-booking/catalog',200)
            owners.append({'slug':slug,'name':name,'email':f'{slug}@fixture.test','password':password})
        self.copy('proxy',ROOT/'tests/Deployment/stg01_product_http.py','/tmp/stg01_product_http.py')
        self.copy('proxy',ROOT/'tests/Deployment/mt12a_product_http.py','/tmp/mt12a_product_http.py')
        self.product_http(data=json.dumps({'owners':owners,'operator':self.operator_password}).encode())
        self.compose('restart','app','operator')
        self.healthy('app')
        self.healthy('operator')
        self.product_http('check-tenant-sessions' if operator_security else 'after-restart')
        self.database_negative_controls(owners[0]['slug'])
        self.operator_platform_controls()
        if operator_security:
            self.verify_operator_sessions()

    def verify_smtp_preflight(self, evidence):
        sys.path.insert(0, str(ROOT / 'deploy'))
        from mt12c_release import QUOTA_ACL
        from verify_mt09e_browser import OwnerBrowser
        from mt12_smtp_runtime import NAME, SECTION

        sql = (ROOT / 'deploy/operator-control/owner-email-quota.sql').read_text(encoding='utf-8-sig')
        self.sql(PLATFORM, sql, role='operator_control_migrator')
        require(self.sql(PLATFORM, f'SELECT {QUOTA_ACL};') == 't', 'Fixture quota ACL differs.')
        require(self.sql(PLATFORM, 'SELECT control.reserve_owner_smtp_attempt();', role='operator_control_router') == 't',
                'Fixture quota reservation failed.')
        package = json.loads(self.operation('stg01-package'))
        slug, _ = self.tenant('smtp-' + self.run[:12], package)
        owner, database = self.sql(PLATFORM, f'''SELECT "Id", "DatabaseName" FROM control."Installations"
WHERE "Code"='{slug}';''').split('|')
        settings = json.dumps({SECTION: {'Enabled': False, 'Tenants': [owner]}})
        self.private_write(f'app-config/{NAME}', settings)
        require(self.sql(database, 'SELECT count(*) FROM public."__EFMigrationsHistory";') == '46', 'Fixture tenant migration count differs.')
        def database_identity(kind):
            container = self.proof(kind)
            identity = '{{.Id}}|{{.State.StartedAt}}|{{json .Mounts}}'
            cluster = self.sql('postgres', 'SELECT system_identifier FROM pg_control_system();', cluster=kind)
            return self.docker('inspect', '--format', identity, container), cluster
        postgres_ids = {kind: database_identity(kind) for kind in ('pg', 'identity')}
        runtime_ids = {kind: self.proof(kind) for kind in ('app', 'operator')}
        self.compose('up', '-d', '--force-recreate', '--no-deps', '--no-build', '--pull', 'never', 'app', 'operator')
        for kind in runtime_ids:
            self.compose_ids[kind] = self.compose('ps', '-q', self.services[kind]).decode().strip()
            require(self.proof(kind) != runtime_ids[kind], 'Expected isolated runtime switch did not occur.')
            self.healthy(kind)
        require(all(database_identity(kind) == identifier for kind, identifier in postgres_ids.items()), 'Old pair switch replaced a PostgreSQL container.')
        require(self.sql(PLATFORM, 'SELECT count(*),max("Attempts") FROM control."OwnerSmtpDailyAttempts";') == '1|1' and
                self.sql(PLATFORM, f'SELECT {QUOTA_ACL};') == 't', 'Old pair switch changed the SMTP quota.')
        require(self.exec('inputs', 'cat', f'/proof/app-config/{NAME}').decode() == settings, 'App runtime settings changed at cutover.')
        self.https(self.hosts[2], '/health/ready', 200)
        with closing(OwnerBrowser(self, evidence, local_chrome=os.name == 'nt')) as browser:
            proof = browser.call('smtpPreflight', slug=slug, revision=self.revision)
        return {'fixture': self.run, 'previousRevision': self.revision, 'previousAppAndOperatorHealthy': True,
                'postgresContainersPreserved': True, 'quotaPreserved': True, 'smtpRuntimePreserved': True, 'browser': proof}

    def verify_operator_sessions(self):
        # Reset only the disposable Operator's limiter, then prove its unchanged ticket survives restart.
        self.compose('restart','operator')
        self.healthy('operator')
        self.product_http('operator-revoke', data=json.dumps({'operator':self.operator_password}).encode())
        actor = self.sql(IDENTITY, 'SELECT "Id" FROM "AspNetUsers";', cluster='identity')
        require(str(UUID(actor)) == actor, 'Synthetic operator identity differs.')
        operation = uuid4()
        path = f'/tmp/mt09a-operator-{operation.hex}.grant'

        def recover(action, *, address=None, user=actor, data=None, success=True, extra=()):
            args = [*self.engine, 'exec', '-i', *extra, self.proof('operator'), 'dotnet', 'Operator.dll', 'recover-operator',
                    action, user, str(operation), address or self.identity_ip+'.4']
            result = linux.shell(args, data=data, timeout=40)
            require((result.returncode == 0) == success, f'Recovery {action} gate differs (exit {result.returncode}).')
            return result.stdout

        recover('issue', address=self.identity_ip+'.5', success=False)
        recover('issue', address=self.identity_ip+'.5',
                extra=('-e', 'MultiTenantProduction__IdentityAddress='+self.identity_ip+'.5'), success=False)
        recover('issue', user=str(uuid4()), success=False)
        recover('issue', extra=('-e', 'ConnectionStrings__OperatorIdentity=Host=wrong.invalid'), success=False)
        marker = "ALTER DATABASE firma_randevu_mt_operator SET app.operator_identity="
        self.sql(IDENTITY, marker + "'wrong-operator';", cluster='identity')
        try:
            recover('issue', success=False)
        finally:
            self.sql(IDENTITY, marker + "'firma-randevu-production-operator';", cluster='identity')
        self.sql(IDENTITY, 'GRANT TEMP ON DATABASE firma_randevu_mt_operator TO operator_identity_user;', cluster='identity')
        try:
            recover('issue', success=False)
        finally:
            self.sql(IDENTITY, 'REVOKE TEMP ON DATABASE firma_randevu_mt_operator FROM operator_identity_user;', cluster='identity')
        result = recover('issue')
        require(self.exec('operator','stat','-c','%a',path).strip() == b'600', 'Recovery handoff permissions differ.')
        secret = self.exec('operator','cat',path).strip()
        require(re.fullmatch(rb'[A-F0-9]{64}',secret) and secret not in result, 'Recovery handoff content or output differs.')
        try:
            self.product_http('operator-recovery-pending', data=json.dumps({'operator':self.operator_password}).encode())
            password='Aa!9'+secrets.token_hex(20)
            data=b'\n'.join((secret,password.encode(),b''))
            recover('complete', data=b'A'*64+b'\n'+password.encode()+b'\n', success=False)
            response = recover('complete', data=data)
            require(secret not in response and password.encode() not in response, 'Recovery exposed a credential.')
            recover('complete', data=data, success=False)
        finally:
            self.exec('operator','rm','--',path)
        # Renew the test limiter between phases. Only new MFA grants operator access after the password change.
        self.compose('restart','operator')
        self.healthy('operator')
        self.product_http('operator-login', data=json.dumps({'operator':password}).encode())
        self.product_http('after-restart')

    def operator_platform_controls(self):
        host=self.hosts[2]
        inventory="""SELECT count(*), (SELECT count(*) FROM control."OperationAuditLogs") FROM control."Installations";"""
        before=self.sql(PLATFORM,inventory)

        def expect_unavailable():
            self.https(host,'/health/ready',503)
            self.product_http('operator-platform-unavailable', data=json.dumps({'serverId': self.server_id}).encode())
            require(self.sql(PLATFORM,inventory)==before,'Rejected operator request changed inventory or audit.')

        original=self.fixture.read_text(encoding='ascii')
        changed=json.loads(original)
        changed['services']['operator']['environment']['MultiTenantProduction__DatabaseAddress']=self.database_ip+'.5'
        self.fixture.write_text(json.dumps(changed),encoding='ascii')
        try:
            self.up('operator')
            def unavailable():
                try:
                    self.https(host,'/health/ready',503)
                except RuntimeError:
                    return False
                return True
            wait(unavailable,'Mismatched platform endpoint did not make the operator unavailable.')
            expect_unavailable()
        finally:
            self.fixture.write_text(original,encoding='ascii')
            self.up('operator')
            self.healthy('operator')

        self.sql('postgres',f'GRANT TEMP ON DATABASE {PLATFORM} TO operator_control_user;')
        try:
            expect_unavailable()
        finally:
            self.sql('postgres',f'REVOKE TEMP ON DATABASE {PLATFORM} FROM operator_control_user;')

        missing='20261129204000_TenantProductReadiness'
        version=self.sql(PLATFORM,f"""SELECT "ProductVersion" FROM control."__EFMigrationsHistory" WHERE "MigrationId"='{missing}';""")
        require(re.fullmatch(r'10\.0\.\d+',version) is not None,'Fixture platform migration differs.')
        self.sql(PLATFORM,f"""DELETE FROM control."__EFMigrationsHistory" WHERE "MigrationId"='{missing}';""")
        try:
            expect_unavailable()
        finally:
            self.sql(PLATFORM,f"""INSERT INTO control."__EFMigrationsHistory" VALUES ('{missing}','{version}');""")
        self.https(host,'/health/ready',200)
        self.product_http('operator-platform-ready')

    def verify_recovery(self, tools_image):
        package = json.loads(self.operation('stg01-package'))
        owners = []
        tenants = []
        for suffix in ('a', 'b'):
            password = 'Aa!9' + secrets.token_hex(20)
            slug, name = self.tenant(suffix, package, password)
            owners.append(dict(slug=slug, name=name, password=password, email=f'{slug}@fixture.test'))
            tenant, operation = self.sql(PLATFORM, f'''SELECT p."TenantId",p."ProvisioningOperation"
                FROM control."ProductRoutingTargets" p JOIN control."RoutingTargets" r USING ("TenantId")
                WHERE r."Slug"='{slug}';''').split('|')
            tenants.append(tenant)
            file = f'/proof/operations/{UUID(operation)}.json'
            self.write('inputs', file, json.dumps({'TenantId': tenant, 'OperationId': operation}))
            self.exec('inputs', 'chmod', '600', file)
        self.copy('proxy', ROOT / 'tests/Deployment/stg01_product_http.py', '/tmp/stg01_product_http.py')
        self.copy('proxy', ROOT / 'tests/Deployment/mt12a_product_http.py', '/tmp/mt12a_product_http.py')
        self.product_http(data=json.dumps({'owners': owners, 'operator': self.operator_password}).encode())
        databases = ['firma_randevu_mt_tenant_' + UUID(tenant).hex for tenant in tenants]
        for db in databases:
            self.sql(db, '''WITH period AS (
                INSERT INTO "SubscriptionPeriods" ("Id","StartsOn","EndsOn","DueOn","AmountTry","Version","RecordedBy","RecordedAt")
                VALUES (gen_random_uuid(), '2031-01-01', '2031-02-01', '2031-01-05', 250.00, gen_random_uuid(), gen_random_uuid(), now())
                RETURNING "Id")
                INSERT INTO "SubscriptionPayments"
                    ("Id","PeriodId","AmountTry","PaidOn","Reference","RequestKey","RequestHash","RecordedBy","RecordedAt")
                SELECT gen_random_uuid(), "Id", 100.00, '2031-01-03', 'MT12B-fixture', gen_random_uuid(), repeat('A',64),
                    gen_random_uuid(), now() FROM period;''')
        statement = '''SELECT (SELECT count(*) FROM "AppointmentTimeBlocks"),
            (SELECT sum("AmountTry") FROM "SubscriptionPayments"), (SELECT count(*) FROM "TenantSessions");'''
        before = [self.sql(db, statement) for db in databases]
        require(all(value.startswith('1|100.00|') for value in before), 'Recovery fixture requires a booking and a payment.')
        data = {'project': self.project, 'containers': {'tenant': self.proof('pg'), 'identity': self.proof('identity'),
                'app': self.proof('app'), 'operator': self.proof('operator')}, 'clusters': {
            'tenant': self.sql('postgres', 'SELECT system_identifier FROM pg_control_system();'),
            'identity': self.sql('postgres', 'SELECT system_identifier FROM pg_control_system();', cluster='identity')},
            'tenantAddress': self.database_ip+'.4', 'identityAddress': self.identity_ip+'.4', 'serverId': self.server_id,
            'proxyAddress': self.address+'.6', 'ingressNetwork': self.network, 'testHosts': True, 'revision': self.revision}
        self.write('inputs', '/proof/operations.json', json.dumps(data))
        self.exec('inputs', 'chmod', '600', '/proof/operations.json')
        path = self.volume_path + '/operations.json'
        postgres = 'postgres:18.6-trixie@sha256:' + self.postgres_digest
        script = 'tests/Deployment/verify_mt12b_operations.py'
        if tools_image:
            require(os.name == 'nt' and tools_image == 'fr-mt12b-acceptance-tools:local', 'Unexpected local Linux helper.')
            self.start('admin', tools_image, 15, 'mt12b-admin', '1024m',
                       '--mount', 'type=bind,source=/var/run/docker.sock,target=/var/run/docker.sock',
                       '--mount', f'type=volume,source={self.volume},target={self.volume_path}',
                       '--tmpfs', '/recovery-test:rw,nosuid,nodev,size=64m,mode=0700')
            bundle = self.work / 'baseline.bundle'
            required(['git', 'bundle', 'create', str(bundle), 'refs/heads/main'], name='Sentetik checkout geçmişi', timeout=60)
            self.copy('admin', bundle, '/tmp/baseline.bundle')
            self.exec('admin', 'sh', '-ec', '''git init -q /proof-checkout
git -C /proof-checkout fetch -q /tmp/baseline.bundle refs/heads/main
git -C /proof-checkout checkout -q --detach FETCH_HEAD''', timeout=90)
            for name in ('deploy/Mt08aKeyProof.cs', 'deploy/mt08a_backup.py', 'deploy/staging_backup_schedule.py',
                         'deploy/staging_operations.py', 'deploy/production_operations.py', 'deploy/production_monitor.py', script):
                self.copy('admin', ROOT / name, '/proof-checkout/' + name)
            command = [*self.engine, 'exec', '-i', self.proof('admin'), 'python3', '-B', '/proof-checkout/' + script,
                       path, '/recovery-test', postgres, *tenants]
            result = linux.shell(command, timeout=540)
        else:
            require(os.name != 'nt', 'Windows recovery needs the dedicated Linux test tools.')
            with tempfile.TemporaryDirectory(prefix='mt12b-offsite-', dir='/run') as scratch:
                result = linux.shell([sys.executable, '-B', str(ROOT / script), path, scratch, postgres, *tenants], timeout=540)
        require(result.returncode == 0, 'MT12-B ' + result.stderr.decode(errors='replace').strip()[-360:])
        require([self.sql(db, statement) for db in databases] == before, 'Restore modified source tenant rows or session state.')
        self.product_http('after-restart')
        proof = json.loads(result.stdout)
        return {**proof, 'sourceTenantsUnchanged': True, 'activeSourceSessionPreserved': True, 'run': self.run}

    def database_negative_controls(self, slug):
        booking=self.hosts[1]
        path=f'/{slug}/api/public-booking/catalog'
        db=self.sql(PLATFORM,f"""SELECT "DatabaseName" FROM control."Installations" WHERE "Code"='{slug}';""")
        require(re.fullmatch('firma_randevu_mt_tenant_[0-9a-f]{32}',db) is not None,'Fixture DB scope differs.')
        tid=db.rsplit('_',1)[1]
        file=f'app-config/credentials/{tid}.json'
        credential=json.loads(self.exec('inputs','cat','/proof/'+file))
        self.private_write(file,json.dumps(credential|{'Password':secrets.token_hex(32)}))
        try:
            self.https(booking,path,503)
        finally:
            self.private_write(file,json.dumps(credential))
        tenant=credential['TenantId']
        self.sql('postgres',f"ALTER DATABASE {db} SET app.tenant_id='00000000-0000-0000-0000-000000000001';")
        try:
            self.https(booking,path,503)
        finally:
            self.sql('postgres',f"ALTER DATABASE {db} SET app.tenant_id='{tenant}';")
        last='20261216212357_TenantPublicBookingAbuse'
        self.sql(db,f"""DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId"='{last}';""")
        try:
            self.https(booking,path,503)
        finally:
            self.sql(db,f"""INSERT INTO "__EFMigrationsHistory" VALUES ('{last}','10.0.12');""")
        self.https(booking,path,200)
        ca=self.exec('inputs','cat','/proof/app-config/postgres-ca.crt')
        wrong,_=self.cert('untrusted-fixture-ca')
        self.private_write('app-config/postgres-ca.crt',wrong.read_bytes())
        try:
            self.https(self.hosts[0],'/health/ready',503)
        finally:
            self.private_write('app-config/postgres-ca.crt',ca)
        self.https(self.hosts[0],'/health/ready',200)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--openssl',default='openssl')
    parser.add_argument('--operator-platform-only',action='store_true')
    parser.add_argument('--operator-security',action='store_true')
    parser.add_argument('--recovery-only', action='store_true')
    parser.add_argument('--onboarding-only', action='store_true')
    parser.add_argument('--finance-only', action='store_true')
    parser.add_argument('--lifecycle-only', action='store_true')
    parser.add_argument('--owner-access-only', action='store_true')
    parser.add_argument('--central-release-only', action='store_true')
    parser.add_argument('--smtp-preflight-only', type=Path, metavar='EVIDENCE')
    parser.add_argument('--previous-release-images', nargs=3, metavar=('REVISION','APP','OPERATOR'))
    parser.add_argument('--owner-browser-evidence',type=Path)
    parser.add_argument('--local-linux-tools')
    for name in ('revision','app','operator','postgres-digest'):
        parser.add_argument('--'+name,required=True)
    options=parser.parse_args()
    require(re.fullmatch('[a-f0-9]{40}',options.revision) is not None and
            re.fullmatch('[a-f0-9]{64}',options.postgres_digest) is not None,'Revision or PostgreSQL digest differs.')
    require(not any(name.startswith(('DOCKER_','COMPOSE_','MT_PROD_')) for name in os.environ),
            'Fixture cannot inherit Docker or production environment settings.')
    local=ROOT/'.local'
    local.mkdir(exist_ok=True)
    require(not local.is_symlink() and not local.is_junction(),'Fixture scratch must stay inside the workspace.')
    engine=['docker','--context','desktop-linux'] if os.name=='nt' else ['docker','--host','unix:///var/run/docker.sock']
    if os.name=='nt':
        pipe=required(['docker','context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}'],name='Docker Desktop pipe')
        require(pipe.strip()==b'npipe:////./pipe/dockerDesktopLinuxEngine','Docker Desktop Linux required.')
    for image in (options.app,options.operator):
        revision=required([*engine,'image','inspect','--format','{{index .Config.Labels "org.opencontainers.image.revision"}}',
                           image],name='Image revision')
        require(revision.decode().strip()==options.revision,'Fixture image revision differs.')
    with tempfile.TemporaryDirectory(prefix='mt12a-',dir=local) as scratch:
        run=ProductionRun(Path(scratch),options)
        try:
            run.setup()
            if options.smtp_preflight_only is not None:
                print(json.dumps(run.verify_smtp_preflight(options.smtp_preflight_only)), flush=True)
                return
            if options.onboarding_only or options.finance_only or options.lifecycle_only or options.owner_access_only or options.central_release_only:
                from verify_mt09b_onboarding import verify
                browser = nullcontext()
                if options.owner_browser_evidence is not None:
                    from verify_mt09e_browser import OwnerBrowser
                    require(options.owner_access_only, 'Owner Chromium requires Owner acceptance scope.')
                    browser = closing(OwnerBrowser(run, options.owner_browser_evidence))
                with browser as driver:
                    result = verify(run, options.local_linux_tools, finance=options.finance_only,
                                    lifecycle=options.lifecycle_only, owner_access=options.owner_access_only, browser=driver,
                                    central_release=options.central_release_only,
                                    previous_release=options.previous_release_images)
                print(json.dumps(result, ensure_ascii=True), flush=True)
                return
            if options.recovery_only:
                print(json.dumps(run.verify_recovery(options.local_linux_tools), ensure_ascii=True), flush=True)
                return
            if options.operator_platform_only:
                run.copy('proxy',ROOT/'tests/Deployment/stg01_product_http.py','/tmp/stg01_product_http.py')
                run.copy('proxy',ROOT/'tests/Deployment/mt12a_product_http.py','/tmp/mt12a_product_http.py')
                run.product_http('operator-login',data=json.dumps({'operator':run.operator_password}).encode())
                run.operator_platform_controls()
            else:
                run.verify_runtime(options.operator_security)
            print(json.dumps({'ok':True,'revision':options.revision,'run':run.run,
                              'operatorPlatformGuard':True,'tenantCount':0 if options.operator_platform_only else 2,
                              'linuxProduction':True,'tlsAndProfileNegatives':not options.operator_platform_only,
                              'productAndSessionRestart':not options.operator_platform_only,
                              'operatorSessionAndRecovery': options.operator_security}))
        finally:
            run.cleanup()


if __name__=='__main__':
    main()
