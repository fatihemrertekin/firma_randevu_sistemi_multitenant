"""Exercise the unmodified staging Compose file with owned resources and synthetic keys."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile

from verify_stg01_linux import (Fixture, ROOT, LABEL, PLATFORM, IDENTITY, PANEL, BOOKING, OPERATOR, SERVER,
                                PROXY, require, required, shell, wait)
from uuid import UUID, uuid4


class ComposeRun(Fixture):
    hosts = (PANEL, BOOKING, OPERATOR)
    def __init__(self, scratch, options):
        super().__init__(scratch, options.openssl)
        self.project = 'firma-randevu-stg01-' + self.run
        self.volume = self.project + '-inputs'
        self.services = {'pg': 'stg01-tenant-db', 'identity': 'stg01-identity-db', 'app': 'app', 'operator': 'operator'}
        self.compose_ids = {}
        self.envfile = scratch / 'compose.env'
        self.overlay = scratch / 'perf.compose.json'
        self.overlay_enabled = False
        self.revision, self.app_image, self.op_image = options.revision, options.app, options.operator
        self.engine = ['docker', '--context', 'desktop-linux'] if os.name == 'nt' else ['docker', '--host', 'unix:///var/run/docker.sock']
        self.volume_path = None
        self.compose_started = False
        self.database_ip = '172.31.' + str(secrets.randbelow(210) + 20)

    def docker(self, *args, name='Docker', data=None, timeout=45):
        return required([*self.engine, *args], name=name, data=data, timeout=timeout)

    def compose(self, *args, data=None, timeout=150):
        override = ('-f', str(self.overlay)) if self.overlay_enabled else ()
        return self.docker('compose','--project-name',self.project,'--env-file',str(self.envfile),
                           '-f',str(ROOT/'deploy/compose.staging.yaml'),*override,*args, data=data,
                           name='STG01 gerçek Compose', timeout=timeout)

    def prepare_tenant_files(self, tenant, database, runtime, secret):
        pending = f'/proof/app-config/pending/{tenant.hex}.json'
        self.exec('inputs','install','-d','-o','1654','-g','1654','-m','700',f'/proof/app-keys/tenants/{tenant.hex}')
        self.write('inputs', pending, json.dumps(dict(TenantId=str(tenant), Database=database, Role=runtime,
                                                     EndpointReference='mt-local', Password=secret)))
        self.exec('inputs','sh','-ec','chmod 600 "$1"; chown 1654:1654 "$1"','permissions',pending)

    def publish_tenant_files(self, tenant):
        self.exec('inputs','sh','-ec','grep -q "<encryptedSecret" "$1"/*.xml', 'key ring', f'/proof/app-keys/tenants/{tenant.hex}')
        self.exec('inputs','mv',f'/proof/app-config/pending/{tenant.hex}.json',f'/proof/app-config/credentials/{tenant.hex}.json')

    def operation(self, command, data=None):
        return self.docker('exec','-i','-e','FIRMA_STG01_OPERATIONS=1',self.proof('app'),
                           'dotnet','Server.dll',command,data=data,name=command,timeout=75)

    def proof(self, key):
        if key not in self.services:
            return super().proof(key)
        cid = self.compose_ids[key]
        template = ('{{index .Config.Labels "com.docker.compose.project"}}|'
                    '{{index .Config.Labels "com.docker.compose.service"}}|{{.HostConfig.Privileged}}|'
                    '{{len .HostConfig.PortBindings}}')
        proof = self.docker('inspect','--format',template,cid).decode().strip()
        require(proof == f'{self.project}|{self.services[key]}|false|0', 'Geçici Compose container kimliği uyuşmuyor.')
        return cid

    def mount_proof(self):
        label = self.docker('volume','inspect','--format',f'{{{{index .Labels "{LABEL}"}}}}',self.volume).decode().strip()
        require(label == self.run, 'Sentetik staging girdi volume sahipliği uyuşmuyor.')
        root = self.docker('volume','inspect','--format','{{.Mountpoint}}',self.volume).decode().strip()
        require(root == f'/var/lib/docker/volumes/{self.volume}/_data', 'Staging test dosyalarının Linux volume yolu uyuşmuyor.')
        return root

    def inputs(self):
        self.docker('volume','create','--label',f'{LABEL}={self.run}',self.volume)
        self.volume_path = self.mount_proof()
        self.start('inputs','python:3.12.14-slim-bookworm',None,None,'96m','--mount',f'type=volume,source={self.volume},target=/proof')
        ca, _ = self.cert('fixture-ca')
        proxy_cert, proxy_key = self.cert('fixture-proxy','fixture-ca',self.hosts)
        self.exec('inputs','mkdir','-p',*[f'/proof/{item}' for item in (
            'tenant-db','identity-db','app-config/credentials','app-config/pending','operator-config','app-keys/tenants',
            'app-keys/panel','operator-keys','backup/keys','backup/packages','backup/reports','backup/migrations',
            'operations','owner-passwords','recovery-certificates/app','recovery-certificates/operator')])
        for directory, alias in (('tenant-db',self.services['pg']),('identity-db',self.services['identity'])):
            cert, key = self.cert(alias,'fixture-ca',(alias,))
            for name, value in (('server.crt',cert),('server.key',key),('ca.crt',ca)):
                self.copy('inputs',value,f'/proof/{directory}/{name}')
            self.write('inputs',f'/proof/{directory}/admin-password',secrets.token_hex(32))
            self.write('inputs',f'/proof/{directory}/pg_hba.conf',
                       'local all all trust\nhostssl all all 172.16.0.0/12 scram-sha-256\nhostnossl all all 0.0.0.0/0 reject\n')
        for label in ('app','operator'):
            cert, key = self.cert(f'{label}-protection')
            self.copy('inputs',ca,f'/proof/{label}-config/postgres-ca.crt')
            for name, value in (('protection.crt',cert),('protection.key',key)):
                self.copy('inputs',value,f'/proof/{label}-config/{name}')
                self.copy('inputs',value,f'/proof/recovery-certificates/{label}/{name}')
        self.copy('inputs',ca,'/proof/ingress-ca.crt')
        self.exec('inputs','sh','-ec','find /proof -type d -exec chmod 700 {} +; find /proof -type f -exec chmod 600 {} +; '
                  'chown -R 999:999 /proof/tenant-db /proof/identity-db; '
                  'chown -R 1654:1654 /proof/app-config /proof/app-keys /proof/operator-config /proof/operator-keys')
        env = {'STG_POSTGRES_IMAGE':'firma-randevu-mt-postgres:18.6-trixie','STG_APP_IMAGE':self.app_image,
               'STG_OPERATOR_IMAGE':self.op_image,'STG_TENANT_DB_DIRECTORY':self.volume_path+'/tenant-db',
               'STG_IDENTITY_DB_DIRECTORY':self.volume_path+'/identity-db','STG_APP_CONFIGURATION':self.volume_path+'/app-config',
               'STG_APP_KEYS':self.volume_path+'/app-keys','STG_OPERATOR_CONFIGURATION':self.volume_path+'/operator-config',
               'STG_OPERATOR_KEYS':self.volume_path+'/operator-keys','STG_PROXY_ADDRESS':self.address+'.6',
               'STG_TENANT_DB_ADDRESS':self.database_ip+'.4','STG_TENANT_DB_SUBNET':self.database_ip+'.0/24',
               'STG_INGRESS_NETWORK':self.net,'STG_USE_TEST_HOSTS':'true','STG_PANEL_HEALTH_HOST':PANEL,
               'STG_OPERATOR_HEALTH_HOST':OPERATOR,'STG_SYNTHETIC_WORKERS':'true'}
        self.envfile.write_text(''.join(f'{name}={value}\n' for name,value in env.items()),encoding='ascii')
        self.start('proxy','python:3.12.14-slim-bookworm',6,'stg01-https-proxy','128m')
        self.copy('proxy',proxy_cert,'/tmp/proxy.crt')
        self.copy('proxy',proxy_key,'/tmp/proxy.key')
        self.copy('proxy',ca,'/tmp/http-ca.crt')
        proxy = PROXY.replace('stg01-operator','operator').replace('stg01-app','app').replace('8443','443')
        proxy = proxy.replace(OPERATOR,self.hosts[2])
        self.write('proxy','/tmp/proxy.py',proxy)
        self.docker('exec','-d',self.proof('proxy'),'python','/tmp/proxy.py')

    def up(self,*names):
        self.compose_started = True
        self.compose('up','-d','--pull','never','--no-build',*(self.services[key] for key in names))
        for key in names:
            self.compose_ids[key] = self.compose('ps','-q',self.services[key]).decode().strip()
            require(re.fullmatch(r'[a-f0-9]{64}', self.compose_ids[key]), 'Compose service kimliği eksik.')
            self.proof(key)

    def prepare_identity(self, alias='stg01-identity-db', config='/run/staging-config', keys='/app/keys'):
        self.identity_password, initial = secrets.token_hex(32), secrets.token_hex(32)
        self.sql(IDENTITY, f"""
REVOKE ALL ON DATABASE postgres,template0,template1,{IDENTITY} FROM PUBLIC;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
CREATE ROLE stg01_identity_init LOGIN NOINHERIT PASSWORD '{initial}';
CREATE ROLE operator_identity_user LOGIN NOINHERIT PASSWORD '{self.identity_password}';
GRANT CONNECT ON DATABASE {IDENTITY} TO stg01_identity_init,operator_identity_user;
GRANT USAGE, CREATE ON SCHEMA public TO stg01_identity_init;
ALTER DATABASE {IDENTITY} SET app.operator_identity='firma-randevu-staging-operator';
""", cluster='identity')
        # Initialize from the reviewed image. Reassign objects to the restorable DB owner; retire the temporary login.
        command = f"""IFS= read -r password; IFS= read -r OPERATOR_BOOTSTRAP_PASSWORD
export OPERATOR_BOOTSTRAP_PASSWORD OPERATOR_BOOTSTRAP_EMAIL=operator@fixture.test
export DOTNET_ENVIRONMENT=Development ASPNETCORE_ENVIRONMENT=Development Operator__StagingEnabled=false
export Operator__InstanceId=firma-randevu-staging-operator
export Operator__KeysDirectory={keys}
unset ReverseProxy__Enabled ReverseProxy__KnownProxyIp Operator__Mode MultiTenantProduction__ConfigurationDirectory MultiTenantProduction__KeysDirectory MultiTenantProduction__EnablePlatformPool MultiTenantProduction__DatabaseAddress MultiTenantProduction__IdentityAddress
export ConnectionStrings__OperatorIdentity="Host={alias};Database=firma_randevu_mt_operator;Username=stg01_identity_init;Password=$password;SSL Mode=VerifyFull;Root Certificate={config}/postgres-ca.crt;Pooling=false"
exec dotnet Operator.dll initialize-operator
"""
        owner='A!9a'+secrets.token_hex(20)
        self.compose('run','--rm','--no-deps','-T','--entrypoint','/bin/sh','operator','-ec',command,
                     data=(initial+'\n'+owner+'\n').encode())
        self.sql(IDENTITY, """
REASSIGN OWNED BY stg01_identity_init TO postgres;
REVOKE ALL ON SCHEMA public FROM stg01_identity_init;
REVOKE CONNECT ON DATABASE firma_randevu_mt_operator FROM stg01_identity_init;
ALTER ROLE stg01_identity_init NOLOGIN PASSWORD NULL;
GRANT USAGE ON SCHEMA public TO operator_identity_user;
GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA public TO operator_identity_user;
GRANT USAGE,SELECT ON ALL SEQUENCES IN SCHEMA public TO operator_identity_user;
""", cluster='identity')
        return owner

    def setup(self):
        self.network = self.docker('network','create','--internal','--subnet',self.address+'.0/24',
                                   '--label',f'{LABEL}={self.run}',self.net).decode().strip()
        require(re.fullmatch(r'[a-f0-9]{64}',self.network),'Staging ingress kimliği eksik.')
        self.inputs()
        self.up('pg','identity')
        for key in ('pg','identity'):
            self.healthy(key)
        self.install_platform()
        self.sql(PLATFORM, f"""SET ROLE operator_control_owner;
UPDATE control."Servers" SET "EnabledForProvisioning"=true WHERE "Id"='{SERVER}';""")
        self.prepare_identity()
        for folder, name, value in (('app-config','platform-password',self.router),('operator-config','platform-password',self.control),
                                    ('operator-config','identity-password',self.identity_password)):
            target = f'/proof/{folder}/{name}'
            self.write('inputs',target,value)
            self.exec('inputs','sh','-ec','chmod 600 "$1"; chown 1654:1654 "$1"','permissions',target)
        self.up('app','operator')
        for key in ('app','operator'):
            self.healthy(key)

    def healthy(self,key):
        cid = self.proof(key)
        wait(lambda: self.docker('inspect','--format','{{.State.Health.Status}}',cid).strip()==b'healthy',
             f'Staging Compose {key} readiness başarısız.', seconds=85)

    def https(self,host,path,code,*,revision=False):
        script = """import http.client, socket, ssl, sys
host,path = sys.argv[1:3]
ctx=ssl.create_default_context(cafile='/tmp/http-ca.crt')
with socket.create_connection(('127.0.0.1',443),timeout=8) as connection:
    client=http.client.HTTPSConnection(host,443,context=ctx,timeout=8)
    client.sock=ctx.wrap_socket(connection,server_hostname=host)
    client.request('GET',path,headers={'Host':host}); response=client.getresponse()
    print(response.status)
    if len(sys.argv)>3:
        print(response.getheader('X-Mt-Application-Revision',''))
    client.close()
"""
        value=self.exec('proxy','python','-c',script,host,path,*([self.revision] if revision else []),
                        name=f'Sentetik HTTPS {host}{path}').decode().splitlines()
        require(value==([str(code),self.revision] if revision else [str(code)]),
                f'{host}{path} staging HTTP kodu veya proxy revision başlığı uyuşmuyor.')
        if revision:
            check = self.exec('app','curl','--fail','--silent','-D','-','-o','/dev/null','-H',f'Host: {self.hosts[0]}',
                              'http://127.0.0.1:8080/health/ready').lower()
            require(f'x-mt-application-revision: {self.revision}'.encode() in check,'Çalışan assembly revision uyuşmuyor.')

    def verify_runtime(self):
        for key in ('app','operator'):
            cid=self.proof(key)
            shape=('{{.Config.User}}|{{.HostConfig.ReadonlyRootfs}}|{{json .HostConfig.CapDrop}}|'
                   '{{json .HostConfig.SecurityOpt}}|{{.HostConfig.NanoCpus}}|{{.HostConfig.Memory}}|'
                   '{{.HostConfig.LogConfig.Type}}|{{index .HostConfig.LogConfig.Config "max-size"}}|'
                   '{{index .HostConfig.LogConfig.Config "max-file"}}|{{index .Config.Labels "org.opencontainers.image.revision"}}')
            runtime=self.docker('inspect','--format',shape,cid).decode().strip().split('|')
            require(runtime[:7] == ['1654:1654','true','["ALL"]','["no-new-privileges:true"]','1000000000','536870912','json-file']
                    and runtime[7:] == ['10m','3',self.revision],'Non-root capability, kaynak, log veya imaj revision uyuşmuyor.')
            mounts=self.docker('inspect','--format','{{range .Mounts}}{{println .Destination .RW}}{{end}}',cid).decode().splitlines()
            require('/run/staging-config false' in mounts and '/app/keys true' in mounts and '/var/run/docker.sock true' not in mounts,
                    'Staging secret/key mount sınırı uyuşmuyor.')
        for suffix in ('tenant-db','identity-db'):
            require(self.docker('network','inspect','--format','{{.Internal}}',f'{self.project}_{suffix}').strip()==b'true','DB ağı internal değil.')
        self.https(PANEL,'/health/ready',200,revision=True)
        self.https(PANEL,'/giris',200)
        self.https(BOOKING,'/olmayan/api/public-booking/catalog',404)
        self.https(OPERATOR,'/health/ready',200)
        self.ingress_negative_controls()

    def ingress_negative_controls(self):
        scenario = """import http.client,sys
host, forwarded, proto = sys.argv[1:4]
client=http.client.HTTPConnection('app',8080,timeout=6)
client.request('GET','/giris',headers={'Host':host,'X-Forwarded-Host':forwarded,
    'X-Forwarded-For':'192.0.2.10','X-Forwarded-Proto':proto})
print(client.getresponse().status)
"""
        for host,forwarded,scheme,expected in ((PANEL,BOOKING,'https','403'),(PANEL,PANEL,'http','400'),
                                                ('outside.firma.test','outside.firma.test','https','400')):
            status=self.exec('proxy','python','-c',scenario,host,forwarded,scheme).decode().strip()
            require(status==expected,'Ayrı ingress host veya şema politikası uyuşmuyor.')
        direct=self.exec('pg','bash','-ec',
            "exec 3<>/dev/tcp/app/8080; printf 'GET /giris HTTP/1.1\\r\\nHost: panel-staging.firma.test\\r\\n"
            "Connection: close\\r\\n\\r\\n' >&3; head -n1 <&3").decode()
        require(' 403 ' in direct,'Doğrudan backend portu erişimi reddedilmedi.')
        other,_=self.cert('untrusted-fixture-ca')
        self.copy('pg',other,'/tmp/untrusted-fixture-ca.crt')
        pg=self.proof('pg')
        cmd="""IFS= read -r PGPASSWORD; export PGPASSWORD
exec psql -XqAtw -v ON_ERROR_STOP=1 \
 "host=$1 dbname=firma_randevu_mt_platform user=operator_control_router sslmode=$2 sslrootcert=$3 gssencmode=disable" \
 -c 'SELECT ssl FROM pg_stat_ssl WHERE pid=pg_backend_pid()'"""
        ca='/run/staging-db/ca.crt'
        for host,mode,certificate,success in (('stg01-tenant-db','verify-full',ca,True),
                    ('stg01-tenant-db','verify-full','/tmp/untrusted-fixture-ca.crt',False),
                    (self.database_ip+'.4','verify-full',ca,False),('stg01-tenant-db','disable',ca,False)):
            check=shell([*self.engine,'exec','-i',pg,'sh','-ec',cmd,'contract',host,mode,certificate],
                        data=(self.router+'\n').encode())
            require((check.returncode==0 and check.stdout.strip()==b't') if success else check.returncode!=0,
                    'PostgreSQL CA, hostname veya plaintext sonucu uyuşmuyor.')

    def administration(self):
        profile = Path(self.volume_path) / 'operations.json'
        data = {'project':self.project,'containers':{'tenant':self.proof('pg'),'identity':self.proof('identity'),
                'app':self.proof('app'),'operator':self.proof('operator')},'clusters':{
            'tenant': self.sql('postgres','SELECT system_identifier FROM pg_control_system();'),
            'identity': self.sql('postgres','SELECT system_identifier FROM pg_control_system();',cluster='identity')},
            'tenantAddress':self.database_ip+'.4','proxyAddress':self.address+'.6','ingressNetwork':self.network,
            'testHosts':True,'revision':self.revision}

        def save_profile(value):
            profile.write_text(json.dumps(value),encoding='utf-8')
            profile.chmod(0o600)

        def command(*args):
            return [sys.executable,'-B',str(ROOT/'deploy/staging_operations.py'),'--profile',str(profile),*args]

        def admin(*args, expected=True):
            result=shell(command(*args),timeout=480)
            message=result.stderr.decode(errors='replace').strip().splitlines()[-1:]
            if expected and result.returncode:
                # The entry emits only its own sanitized error messages.
                raise RuntimeError(f'Staging {args[:2]} başarısız ' + (message[0] if message else ''))
            require((result.returncode==0)==expected, 'Linux operasyon sonucu beklenen durum değil.')
            return json.loads(result.stdout) if expected else (message[0] if message else 'Sessiz hata')

        tenant, operation, key, archive, other_key = (uuid4() for _ in range(5))
        slug='stg01-compose-a'
        install=('provision','--tenant',str(tenant),'--operation',str(operation),'--slug',slug,
                 '--name','STG01 Compose Synthetic','--email','compose-a@fixture.test')
        target=f'/{slug}/api/public-booking/catalog'
        save_profile({**data,'clusters':{**data['clusters'],'tenant':'1000000001'}})
        wrong=admin(*install,expected=False)
        require('cluster kimliği uyuşmuyor' in wrong, 'Yanlış cluster denetimi beklenen aşamaya ulaşmadı. '+wrong)
        self.https(BOOKING,target,404)
        save_profile(data)
        # Missing private input interrupts after creation and before activation.
        partial=admin(*install,expected=False)
        status=self.sql(PLATFORM,f'''SELECT "Status" FROM control."Installations" WHERE "Id"='{tenant}';''')
        require(status=='Provisioning','Yarım kurulum durumu kayda geçmedi. '+partial)
        self.https(BOOKING,target,404)
        password=profile.parent/'owner-passwords'/f'{operation}.txt'
        owner_password='A!9a'+secrets.token_hex(20)
        password.write_text(owner_password,encoding='ascii')
        password.chmod(0o600)
        first=admin(*install)
        require(first==admin(*install) and first['result']=='verified','Aynı OperationId uzlaştırması başarısız.')
        admin(*('provision','--tenant',str(uuid4()),*install[3:]),expected=False)
        self.https(BOOKING,target,200)
        self.https(OPERATOR,'/api/auth/csrf',200)
        self.copy('proxy',ROOT/'tests/Deployment/stg01_product_http.py','/tmp/stg01_product_http.py')
        proxy=self.proof('proxy')
        with subprocess.Popen([*self.engine,'exec','-i',proxy,'python','/tmp/stg01_product_http.py'],cwd=ROOT,
                              stdin=subprocess.PIPE,stdout=subprocess.DEVNULL,stderr=subprocess.PIPE) as client:
            try:
                client.stdin.write(json.dumps({'slug':slug,'email':'compose-a@fixture.test','password':owner_password}).encode())
                client.stdin.close()

                def client_ready():
                    if client.poll() is not None:
                        raise RuntimeError('Sentetik HTTPS ürün provası başarısız. '+client.stderr.read().decode(errors='replace').strip())
                    return shell([*self.engine,'exec',proxy,'test','-f','/tmp/stg01-active-session']).returncode==0

                wait(client_ready,'HTTPS ürün probu restart öncesi hazır duruma ulaşmadı.',seconds=95)
                self.compose('restart','app','operator')
                self.healthy('app'); self.healthy('operator')
                self.exec('proxy','touch','/tmp/stg01-app-restarted')
                require(client.wait(timeout=15)==0,'Mevcut sentetik oturum restart sonrasında doğrulanamadı. '+
                        client.stderr.read().decode(errors='replace').strip())
            finally:
                if client.poll() is None:
                    client.kill()
        database=f'firma_randevu_mt_tenant_{tenant.hex}'
        require(self.sql(database,'SELECT "Status" FROM "AppointmentTimeBlocks";')=='Pending' and
                self.sql(database,'SELECT count(*) FROM "TenantSessions";')!='0' and
                self.sql(database,'SELECT sum("Attempts") FROM "IdentityEmailQuotas";')=='1',
                'Rezervasyon, kalıcı oturum veya sentetik e-posta kotası uyuşmuyor.')
        self.sql(database,"""UPDATE "AppointmentTimeBlocks" SET "PendingExpiresAt"=now()-interval '1 second' WHERE "Status"='Pending';""")
        wait(lambda:self.sql(database,'SELECT "Status" FROM "AppointmentTimeBlocks";')=='Cancelled','Sentetik tenant worker ilerlemedi.')
        for id_ in (key,other_key):
            admin('backup','newkey','--key',str(id_))
        request=('--tenant',str(tenant),'--backup',str(archive))
        admin('backup','backup',*request,'--key',str(key))
        admin('backup','verify',*request,'--key',str(other_key),expected=False)
        bundle=profile.parent/'backup'/'packages'/f'{archive.hex}.frbk'
        encrypted=bundle.read_bytes()
        bundle.write_bytes(encrypted[:-1]+bytes((encrypted[-1]^1,)))
        try:
            admin('backup','verify',*request,'--key',str(key),expected=False)
        finally:
            bundle.write_bytes(encrypted)
        result=admin('backup','restore',*request,'--key',str(key))
        require(result['result']=='verified-quarantined-removed' and len(result['databases'])==3 and
                all(row['closed'] and row['sourceDataAndSchemaMatch'] for row in result['databases'].values()) and
                result['databases']['tenant'].get('bookingOtpQuarantined') is True and
                result['databases']['tenant'].get('bookingLookupSessionsRevoked') is True,
                'Linux şifreli üç DB kurtarma kabulü uyuşmuyor.')
        self.recovery_certificate_negatives(profile, tenant, archive, key)
        self.migration_admin(profile, admin, command, key)
        self.benchmark_admin(profile, admin, command, database)
        require(result['databases']['tenant']['restoredSessionsInvalidated']>0,'Restore kalıcı oturum temizliğini kanıtlamadı.')
        return {'linuxProvisioning': True,'operationResume':True,'linuxEncryptedRestore':True,'linuxMigrationResume':True,
                'benchmarkCleanup':True,'httpsProduct':True,'sessionSurvivedRestart':True,'wrongRecoveryCertificateRejected':True}


    def benchmark_admin(self, profile, admin, command, preserved_db):
        from contextlib import contextmanager
        import mt08a_backup as backup
        from staging_backup_schedule import active_targets
        from staging_operations import Staging

        run, other = uuid4(), uuid4()
        options = ('--run', str(run))
        admin('benchmark', 'init', *options)
        admin('benchmark', 'init', '--run', str(other))
        owned = admin('benchmark', 'provision', *options, '--slot', '1')
        require(owned == admin('benchmark', 'provision', *options, '--slot', '1'),
                'Benchmark provisioning tekrarında kimlik değişti.')
        tenant = owned['tenant']
        slug = owned['slug']
        suffix = tenant.replace('-', '')
        db = f'firma_randevu_mt_tenant_{suffix}'
        runtime = 'mt07_runtime_' + suffix
        selection = (*options, '--tenant', tenant)
        root = profile.parent
        journal = root / 'benchmarks' / run.hex / suffix
        path = f'/{slug}/api/public-booking/catalog'
        protected = 'd3256591-c011-584b-9215-e75d87cf3508'
        before = self.sql(preserved_db, '''SELECT "Name" || '|' || (SELECT count(*) FROM "TenantSessions")
FROM "BusinessProfiles";''')
        admin('benchmark', 'apply', *options, '--tenant', protected, expected=False)
        admin('benchmark', 'apply', *options, '--tenant', str(uuid4()), expected=False)
        admin('benchmark', 'apply', '--run', str(other), '--tenant', tenant, expected=False)
        require(admin('benchmark','plan',*selection)['state']=='Active','Benchmark planı yazma yaptı.')
        stage = Staging(profile)
        backup.STAGING = stage
        backup_marker = uuid4()
        preserved_id = str(UUID(hex=preserved_db.removeprefix('firma_randevu_mt_tenant_')))
        self.sql(PLATFORM, f"""INSERT INTO control."OperationAuditLogs"
 ("Id","OperatorId","InstallationId","Operation","Outcome","OccurredAt","CorrelationId")
VALUES ('{backup_marker}','00000000-0000-0000-0000-000000000000','{preserved_id}',
 'STG04Benchmark','Registered',now(),'{run}');""")
        scheduled = {entry['tenant'] for entry in active_targets(backup, stage)}
        self.sql(PLATFORM, f"""DELETE FROM control."OperationAuditLogs" WHERE "Id"='{backup_marker}';""")
        require(tenant not in scheduled and preserved_id in scheduled,
                'Benchmark yedek dışlaması veya korunan tenant yedek seçimi uyuşmuyor.')

        @contextmanager
        def replaced(file, edit):
            original = file.read_bytes()
            try:
                value = json.loads(original)
                edit(value)
                file.write_text(json.dumps(value), encoding='utf-8')
                yield
            finally:
                file.write_bytes(original)

        negatives = (
            (profile, lambda d: d['clusters'].update(tenant='1000000001')),
            (journal/'intent.json', lambda d: d['paths'].update(credential=str(root/'app-config/credentials/other.json'))),
            (journal/'intent.json', lambda d: d['paths'].update(ring=str(root/'app-keys/tenants/other'))),
            (journal/'owned.json', lambda d: d['objects'].update(oid=d['objects']['oid']+1)),
            (journal/'owned.json', lambda d: d['objects']['roles'].__setitem__(runtime,d['objects']['roles'][runtime]+1)),
        )
        for file, edit in negatives:
            with replaced(file, edit):
                admin('benchmark', 'apply', *selection, expected=False)
        self.sql('postgres',f"ALTER DATABASE {db} SET app.tenant_id='{protected}';")
        try:
            admin('benchmark','apply',*selection,expected=False)
        finally:
            self.sql('postgres',f"ALTER DATABASE {db} SET app.tenant_id='{tenant}';")
        self.sql('postgres', f'GRANT CONNECT ON DATABASE {PLATFORM} TO {runtime};')
        try:
            admin('benchmark','apply',*selection,expected=False)
        finally:
            self.sql('postgres', f'REVOKE CONNECT ON DATABASE {PLATFORM} FROM {runtime};')
        self.https(BOOKING,path,200)
        require(admin('benchmark','status',*selection)['events']==[], 'Negatif işlemler audit durumunu değiştirdi.')

        owner = root/'owner-passwords'/f'{owned["operation"]}.txt'
        login = f'/isletme/{slug}/api/auth'
        self.exec('proxy', 'python', '-c', """import json, sys
sys.path.insert(0,'/tmp')
from stg01_product_http import BrowserSession, PANEL
b=BrowserSession(PANEL)
path=sys.argv[1]
csrf=b.call(path+'/csrf',200)['token']
b.call(path+'/login',204,json.load(sys.stdin),csrf)
b.call(path+'/me',200)
""", login, data=json.dumps({'email':f'owner@{slug}.test','password':owner.read_text(),
                               'rememberMe':False}).encode())
        ring=root/'app-keys'/'tenants'/suffix
        require(any(ring.glob('key-*.xml')), 'Benchmark şifreli key ring kullanılmadı.')
        require(admin('benchmark','plan',*selection)['state']=='Active','Oturum sonrası benchmark planı doğrulanamadı.')

        disconnect = """import os, sys
sys.path.insert(0, sys.argv.pop(1))
import staging_benchmark as benchmark
import staging_operations
perform=benchmark.sql
def stop_after_drop(container, database, query, **kwargs):
    result=perform(container, database, query, **kwargs)
    if database=='postgres' and query.startswith('DROP DATABASE '):
        os._exit(73)
    return result
benchmark.sql=stop_after_drop
staging_operations.main()
"""
        cutoff = [sys.executable,'-B','-c',disconnect,str(ROOT/'deploy'),*command('benchmark','apply',*selection)[3:]]
        # Hold one real catalog GET in its database query after request admission.
        with subprocess.Popen([*self.engine,'exec','-i',self.proof('pg'),'psql','-XqAt',
                               '-U','postgres','-d',db],cwd=ROOT,stdin=subprocess.PIPE,
                              stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL) as blocker:
            try:
                blocker.stdin.write(b'BEGIN; LOCK TABLE public."BusinessProfiles" IN ACCESS EXCLUSIVE MODE;\n')
                blocker.stdin.flush()
                wait(lambda:self.sql(db,'''SELECT EXISTS(SELECT FROM pg_locks
 WHERE relation='public."BusinessProfiles"'::regclass AND mode='AccessExclusiveLock' AND granted);''')=='t',
                     'Benchmark fixture tablosu kilitlenemedi.', seconds=8)
                with ThreadPoolExecutor(max_workers=2) as pool:
                    http=pool.submit(self.https,BOOKING,path,200)
                    try:
                        wait(lambda:self.sql('postgres',f"""SELECT EXISTS(SELECT FROM pg_stat_activity
 WHERE datname='{db}' AND usename='{runtime}' AND wait_event_type='Lock');""")=='t',
                             'Gerçek HTTPS isteği DB kilidini beklemedi.', seconds=8)
                        clearing=pool.submit(shell, cutoff, timeout=70)
                        def in_maintenance():
                            if clearing.done():
                                stopped = clearing.result()
                                detail = stopped.stderr.decode(errors='replace').strip().splitlines()[-1:]
                                raise RuntimeError('Bakım öncesi işlem durdu. '+
                                    (detail[0] if detail else f'Çıkış {stopped.returncode}'))
                            return self.sql(PLATFORM,f"""SELECT "Status" FROM control."Installations"
 WHERE "Id"='{tenant}';""")=='Maintenance'

                        wait(in_maintenance,'Bakım geçişi görülmedi.',seconds=9)
                        require(not http.done() and not clearing.done(), 'Drain açık HTTPS isteğini beklemedi.')
                        self.https(BOOKING,path,404)
                        require(self.sql(PLATFORM,f"""SELECT NOT EXISTS(SELECT FROM control."ProductRoutingTargets"
 WHERE "TenantId"='{tenant}') AND (SELECT rolconnlimit=0 FROM pg_roles WHERE rolname='{runtime}');""")=='t',
                                'Worker keşfi veya runtime admission kapısı açık.')
                    finally:
                        blocker.stdin.write(b'ROLLBACK;\\q\n')
                        blocker.stdin.flush()
                    http.result(timeout=12)
                    interrupted=clearing.result(timeout=60)
                    require(interrupted.returncode==73, 'Gerçek DB silme sonrası kesinti gerçekleşmedi. '+
                            interrupted.stderr.decode(errors='replace').strip())
            finally:
                if blocker.poll() is None:
                    blocker.terminate()
        require(self.sql('postgres',f"SELECT NOT EXISTS(SELECT 1 FROM pg_database WHERE datname='{db}') "
                         f"AND EXISTS(SELECT 1 FROM pg_roles WHERE rolname='{runtime}');")=='t',
                'Kesinti DB ve roller arasındaki gerçek durumu bırakmadı.')
        require(admin('benchmark','status',*selection)['state']=='Archived','Kesinti sonrası durum uyuşmuyor.')
        closed=admin('benchmark','apply',*selection)
        require(closed['events']==['Maintenance','Archived','Completed']
                and closed==admin('benchmark','apply',*selection)
                and closed==admin('benchmark','status',*selection),
                'Benchmark cleanup Resume veya idempotency uyuşmuyor.')
        require(not owner.exists() and not ring.exists() and
                self.sql(preserved_db,'''SELECT "Name" || '|' || (SELECT count(*) FROM "TenantSessions")
FROM "BusinessProfiles";''')==before, 'Benchmark dosya temizliği veya diğer tenant sürekliliği uyuşmuyor.')
        self.https(BOOKING,path,404)
        self.https(BOOKING,'/stg01-compose-a/api/public-booking/catalog',200)


    @staticmethod
    def recovery_certificate_negatives(profile, tenant, archive, key):
        sys.path.insert(0,str(ROOT/'deploy'))
        from staging_operations import Staging
        import mt08a_backup as backup

        stage=Staging(profile)
        backup.STAGING=stage
        backup.PRIVATE=stage.backup_root
        key_file=stage.backup_root/'keys'/f'{key.hex}.key'
        manifest,files=backup.read_bundle(tenant,archive.hex,key_file)
        first=profile.parent/'recovery-certificates'/'app'
        second=profile.parent/'recovery-certificates'/'operator'
        with stage.lease():
            for names in (('protection.key',),('protection.crt','protection.key')):
                originals={name:(first/name).read_bytes() for name in names}
                try:
                    for name in names:
                        if len(names)==1:
                            (first/name).unlink()
                        else:
                            (first/name).write_bytes((second/name).read_bytes())
                    try:
                        backup.key_proof(stage.backup_root,tenant,files,manifest['keyProof'])
                    except (OSError,RuntimeError):
                        continue
                    raise RuntimeError('Eksik veya yanlış ayrı kurtarma sertifikası kabul edildi.')
                finally:
                    for name,raw in originals.items():
                        (first/name).write_bytes(raw)
                        (first/name).chmod(0o600)

    def migration_admin(self, profile, admin, command, key):
        # İncelenen 46 → 47 geçişi için ayrı kaynak şeması.
        sys.path.insert(0,str(ROOT/'deploy'))
        from staging_operations import Staging, APP_UID
        import mt08a_backup as backup
        from staging_provision import database, draft, transition, platform_state, audit
        from types import SimpleNamespace

        stage=Staging(profile)
        backup.STAGING=stage
        tenant, installation, operation=(uuid4() for _ in range(3))
        slug='stg01-compose-legacy'
        source=SimpleNamespace(tenant=tenant,operation=installation,slug=slug,name='STG01 latest prefix fixture')
        root=profile.parent
        with stage.lease():
            stage.validate()
            package=stage.package('stg01-upgrade-package')
            require(len(package['Migrations']) == 47 and package['Migrations'][-2:] == [
                '20261217134431_TenantPublicBookingOtp', '20261217204153_TenantPublicBookingLookup'],
                'Fixture tenant migration source or target differs.')
            spec=backup.specs(tenant)['tenant']
            db, owner, *_=spec
            runtime=f'mt07_runtime_{tenant.hex}'
            credential=dict(TenantId=str(tenant),Database=db,Role=runtime,EndpointReference='mt-local',Password=secrets.token_hex(32))
            container=stage.containers['tenant']
            draft(container,source,db,f'mt07-{tenant.hex}')
            state=transition(container,source,platform_state(container,tenant,installation),'Provisioning','Provisioning')
            migrator=database(container,source,spec,credential)
            grants=re.sub(r'\bapp_user\b',runtime,(ROOT/'deploy/app-user-grants.sql').read_text(encoding='utf-8-sig'))
            backup.sql(container,db,f"""
SET ROLE {owner};
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO {runtime};
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
{package['SourceSql']}
{grants}
UPDATE "BusinessProfiles" SET "Name"='STG01 latest prefix fixture' WHERE "Id"=1;
""",write=True,role=migrator)
            intent=root/'operations'/f'{installation}.json'
            intent.write_bytes(backup.packed({'TenantId':str(tenant),'OperationId':str(installation)}))
            intent.chmod(0o600)
            cred=stage.credentials/f'{tenant.hex}.json'
            cred.write_bytes(backup.packed(credential)); cred.chmod(0o600); os.chown(cred,APP_UID,APP_UID)
            directory=stage.app_keys/'tenants'/tenant.hex
            directory.mkdir(mode=0o700)
            generator=self.work/'Fixture-key.cs'
            generator.write_text('''#:sdk Microsoft.NET.Sdk.Web
#:property PublishAot=false
#:property NuGetAudit=false
#:property RestoreSources=$(MSBuildSDKsPath)
#:property RestorePackagesWithLockFile=false
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using var certificate = X509Certificate2.CreateFromPemFile(args[1], args[2]);
var provider = DataProtectionProvider.Create(new DirectoryInfo(args[0]), builder =>
    builder.SetApplicationName(args[3]).ProtectKeysWithCertificate(certificate));
_ = provider.CreateProtector("STG01.Fixture").Protect("synthetic");
''',encoding='utf-8')
            required(['dotnet','run','--file',str(generator),'--',str(directory),str(stage.app_config/'protection.crt'),
                      str(stage.app_config/'protection.key'),f'FirmaRandevu.MT04B.Tenant.{tenant}'],
                     name='Ayrı sentetik 46 ring',timeout=90)
            for path in directory.iterdir():
                path.chmod(0o600); os.chown(path,APP_UID,APP_UID)
            os.chown(directory,APP_UID,APP_UID)
            state=transition(container,source,state,'Active','Activated',package['Migrations'][-2])
            backup.sql(container,PLATFORM,'SET ROLE operator_control_owner; '+audit(installation,'Verified',tenant,state['revision']),write=True)

        options=('--tenant',str(tenant),'--operation',str(operation),'--key',str(key))
        admin('migrate','plan',*options)
        admin('migrate','prepare',*options)
        self.https(BOOKING,f'/{slug}/api/public-booking/catalog',404)
        admin('migrate','prove',*options)
        interrupt = """import os, sys
sys.path.insert(0, sys.argv.pop(1))
import mt08b_migration as migration
import staging_operations
apply_sql = migration.apply_sql
def stop_after_commit(*args, **kwargs):
    apply_sql(*args, **kwargs)
    if not kwargs['isolated']:
        os._exit(73)
migration.apply_sql = stop_after_commit
staging_operations.main()
"""
        interrupted=shell([sys.executable,'-B','-c',interrupt,str(ROOT/'deploy'),*command('migrate','apply',*options)[3:]],
                          timeout=180)
        require(interrupted.returncode==73 and self.sql(db,'SELECT count(*) FROM "__EFMigrationsHistory";')=='47' and
                not (stage.backup_root/'migrations'/f'{operation.hex}-applied.json').exists(),
                'Gerçek migration commitinden sonra işlem kesintisi kaydedilemedi.')
        self.https(BOOKING,f'/{slug}/api/public-booking/catalog',404)
        applied=admin('migrate','resume',*options)
        require(applied['result']=='verified-applied' and applied['reconciled'],'Resume mevcut commit sonucunu uzlaştıramadı.')
        admin('migrate','finalize',*options)
        self.https(BOOKING,f'/{slug}/api/public-booking/catalog',200)
        require(self.sql(db,'SELECT "Name" FROM "BusinessProfiles";')==source.name,'46 → 47 ürün satırı değişti.')

    def cleanup(self):
        if self.compose_started:
            found=self.docker('ps','-aq','--filter',f'label=com.docker.compose.project={self.project}').decode().split()
            for cid in found:
                service=self.docker('inspect','--format','{{index .Config.Labels "com.docker.compose.service"}}',cid).decode().strip()
                require(service in self.services.values(), 'Beklenmeyen Compose servisi temizlenmedi.')
            self.compose('down','--volumes')
        super().cleanup()
        if self.volume_path is not None:
            self.mount_proof()
            self.docker('volume','rm',self.volume)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--openssl',default='openssl')
    parser.add_argument('--operations',action='store_true')
    parser.add_argument('--performance-security',action='store_true')
    parser.add_argument('--performance-tenants',type=int,choices=(3,10))
    parser.add_argument('--performance-controls-only',action='store_true')
    parser.add_argument('--performance-window',type=int,choices=(60,120,600),default=60)
    for name in ('revision','app','operator'):
        parser.add_argument(f'--{name}',required=True)
    options=parser.parse_args()
    require(not options.performance_controls_only or options.performance_tenants==3,
            'Sentetik worker kontrolü üç tenant fixture gerektirir.')
    head=required(['git','rev-parse','HEAD'],name='Git head').decode().strip()
    require(options.revision==head and re.fullmatch(r'[a-f0-9]{40}',head),'Checkout revision gerekli.')
    require(not any(name.startswith(('DOCKER_','COMPOSE_','STG_')) for name in os.environ),'Docker/Compose ortamı devralınamaz.')
    if os.name=='nt':
        context=required(['docker','context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}'],name='Yerel Docker pipe')
        require(context.strip()==b'npipe:////./pipe/dockerDesktopLinuxEngine','Docker Desktop Linux gerekli.')
    else:
        require(sys.platform=='linux' and os.geteuid()==0,'Ayrı Linux staging yöneticisi gerekli.')
    local=ROOT/'.local'
    local.mkdir(exist_ok=True)
    require(not local.is_symlink() and not local.is_junction(), 'Geçici staging dizini yönlendirilemez.')
    with tempfile.TemporaryDirectory(prefix='stg01b-compose-',dir=local) as scratch:
        run=ComposeRun(Path(scratch),options)
        try:
            run.setup()
            run.verify_runtime()
            operations = run.administration() if options.operations else {}
            if options.performance_security or options.performance_tenants:
                from mt11a_performance import benchmark, security
                if options.performance_tenants:
                    require(not options.operations,'Benchmark ve Linux operasyon fixture koşuları ayrı olmalıdır.')
                    operations['performance'] = benchmark(run, options.performance_tenants, options.performance_window,
                                                          options.performance_controls_only)
                if options.performance_security:
                    operations['platformPoolSecurity'] = security(run)
            print(json.dumps({'run':run.run,'revision':head,'compose':True,'appReadiness':True,'operatorReadiness':True,
                              'https':True,'isolation':True,'runtimeRestrictions':True,**operations}))
        finally:
            run.cleanup()


if __name__=='__main__':
    try:
        main()
    except (RuntimeError, OSError, subprocess.TimeoutExpired) as error:
        sys.exit(str(error) if isinstance(error, RuntimeError) else type(error).__name__)
