"""Exercise the public booking UI on the existing isolated Production Compose fixture."""
import argparse
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
from uuid import UUID

from verify_mt12a_production import ProductionRun
from verify_stg01_compose import PLATFORM, ROOT, require, required


class BookingRun(ProductionRun):
    def __init__(self, scratch, options):
        super().__init__(scratch, options)
        self.web_root = options.web_root

    def render(self):
        super().render()
        if self.web_root is None:
            return
        self.exec('inputs', 'install', '-d', '-m', '755', '/proof/booking-web')
        self.copy('inputs', f'{self.web_root}/.', '/proof/booking-web')
        self.exec('inputs', 'chmod', '-R', 'a+rX', '/proof/booking-web')
        compose = json.loads(self.fixture.read_text(encoding='ascii'))
        compose['services']['app']['volumes'].append(dict(type='bind', source=self.volume_path+'/booking-web',
                                                          target='/app/wwwroot', read_only=True))
        self.fixture.write_text(json.dumps(compose), encoding='ascii')

    def verify_booking(self):
        package = json.loads(self.operation('stg01-package'))
        require(len(package['Migrations']) == 44, 'Tenant migration fixture differs.')
        for ddl in ('onboarding', 'lifecycle', 'owner-access', 'release-routing'):
            sql = (ROOT/'deploy/operator-control'/f'{ddl}.sql').read_text(encoding='utf-8-sig')
            self.sql(PLATFORM, sql, 'operator_control_migrator', name=f'Fixture {ddl} schema')
        self.copy('proxy', ROOT/'tests/Deployment/stg01_product_http.py', '/tmp/stg01_product_http.py')
        seed = """import json,sys,stg01_product_http as product
product.PANEL,product.BOOKING=sys.argv[1:]
owner,_=product.probe(json.load(sys.stdin),production=True)
connection=product.Connection(product.BOOKING,443,context=product.TLS,timeout=8)
try:
    connection.request('GET','/',headers={'Host':'incorrect.fixture.test'})
    status=connection.getresponse().status
    assert status in (400,403,404), f'Unexpected wrong Host status {status}'
finally:
    connection.close()
print(json.dumps(owner.cookies))
"""
        panel, booking, _ = self.hosts
        tenants = []
        databases = []
        for suffix in ('a', 'b'):
            password = 'Aa!9'+secrets.token_hex(20)
            slug, business = self.tenant(suffix, package, password)
            database = self.sql(PLATFORM, f'''SELECT "DatabaseName" FROM control."Installations" WHERE "Code"='{slug}';''')
            require(re.fullmatch(r'firma_randevu_mt_tenant_[a-f0-9]{32}', database), 'Fixture database identity differs.')
            require(self.sql(database, 'SELECT "Name" FROM "BusinessProfiles";') == business, 'Fixture tenant mismatch.')
            target = dict(slug=slug, name=business, email=f'{slug}@fixture.test', password=password)
            result = subprocess.run([*self.engine, 'exec', '-i', '-w', '/tmp', self.proof('proxy'), 'python', '-c', seed, panel, booking],
                                    input=json.dumps(target), text=True, capture_output=True, timeout=60)
            status = re.search(r'(?:RuntimeError|AssertionError): (/[a-zA-Z0-9/_-]+: HTTP \d{3}, expected \d{3}|Unexpected wrong Host status \d{3})', result.stderr)
            frames = re.findall(r'File "(?:/tmp/stg01_product_http.py|<string>)", line (\d+), in ([a-zA-Z0-9_<>]+)', result.stderr)
            exception = re.search(r'^([A-Za-z]+Error)(?::|$)', result.stderr, re.M)
            reason = status[1] if status else f'Synthetic Owner and public catalog setup failed ({exception[1] if exception else result.returncode}, {frames}).'
            require(result.returncode == 0, reason)
            tenants.append(dict(slug=slug, business=business, cookies=json.loads(result.stdout)))
            databases.append(database)
        self.https(booking, '/', 404)
        self.https(booking, '/api/public-booking/catalog', 404)
        self.https(booking, '/unassigned-fixture', 404)
        self.https(booking, '/unassigned-fixture/api/public-booking/catalog', 404)
        self.https(panel, f"/{tenants[0]['slug']}/api/public-booking/catalog", 404)
        date = (datetime.now(timezone(timedelta(hours=3))).date() + timedelta(days=2)).isoformat()
        inputs = dict(proxy=self.proof('proxy'), certificate=str(self.work/'fixture-proxy.crt'), tenants=tenants, date=date)
        browser = subprocess.run(['node', str(ROOT/'tests/Web.E2E/production-booking.cjs')], cwd=ROOT,
                                 input=json.dumps(inputs), capture_output=True, text=True, timeout=220)
        require(browser.returncode == 0, browser.stderr.strip() or 'Production booking Chrome failed.')
        evidence = json.loads(browser.stdout)
        for index, appointment in enumerate(evidence['appointments']):
            identifier = UUID(appointment)
            query = f'''SELECT count(*) FROM "Appointments" WHERE "Id"='{identifier}';'''
            require(self.sql(databases[index], query) == '1' and self.sql(databases[1-index], query) == '0',
                    'The browser booking is not in exactly one tenant database.')
        return dict(ok=True, chrome=evidence['results'], exclusiveTenantDatabase=True,
                    missingSlug=404, unknownSlug=404, wrongHostRejected=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--openssl', default='openssl')
    parser.add_argument('--web-root', type=Path)
    for name in ('revision', 'app', 'operator', 'postgres-digest'):
        parser.add_argument('--'+name, required=True)
    parser.set_defaults(central_release_only=False)
    options = parser.parse_args()
    require(not any(name.startswith(('DOCKER_', 'COMPOSE_', 'MT_PROD_')) for name in os.environ),
            'Fixture cannot inherit Docker or production settings.')
    require(re.fullmatch(r'[a-f0-9]{40}', options.revision) and re.fullmatch(r'[a-f0-9]{64}', options.postgres_digest),
            'Fixture revision or digest differs.')
    local = ROOT/'.local'
    local.mkdir(exist_ok=True)
    require(not local.is_symlink() and not local.is_junction(), 'Fixture scratch must stay inside the workspace.')
    if options.web_root is not None:
        options.web_root = options.web_root.resolve(strict=True)
        require(options.web_root.is_relative_to(local) and (options.web_root/'index.html').is_file(),
                'Candidate web build must be in the local fixture directory.')
    with tempfile.TemporaryDirectory(prefix='mt12-booking-', dir=local) as scratch:
        run = BookingRun(Path(scratch), options)
        if os.name == 'nt':
            endpoint = required(['docker', 'context', 'inspect', 'desktop-linux', '--format', '{{.Endpoints.docker.Host}}'],
                                name='Local Docker Desktop endpoint')
            require(endpoint.strip() == b'npipe:////./pipe/dockerDesktopLinuxEngine', 'Docker Desktop Linux required.')
        for image in (options.app, options.operator):
            revision = run.docker('image', 'inspect', '--format', '{{index .Config.Labels "org.opencontainers.image.revision"}}', image)
            require(revision.decode().strip() == options.revision, 'Fixture image revision differs.')
        try:
            run.setup()
            print(json.dumps(run.verify_booking()))
        finally:
            run.cleanup()


if __name__ == '__main__':
    try:
        main()
    except RuntimeError as error:
        sys.exit(str(error))
