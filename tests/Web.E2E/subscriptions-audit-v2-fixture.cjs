// Fresh isolated Phase7 test environment only; identity secrets remain in memory.
// Fresh local subscriptions-audit-v2-test API8103 only. Tokens, passwords and cookies stay in RAM.
const assert = require('node:assert/strict'), crypto = require('node:crypto'), { execFileSync } = require('node:child_process');
const origin = 'http://127.0.0.1:5196', project = 'firma-randevu-subscriptions-audit-v2-test', db = project + '-db-1';
function guard() { assert.ok(execFileSync('docker', ['context', 'inspect', '--format', '{{.Endpoints.docker.Host}}'], { encoding: 'utf8' }).trim().startsWith('npipe:')); const a = JSON.parse(execFileSync('docker', ['inspect', project + '-app-1'], { encoding: 'utf8' }))[0], d = JSON.parse(execFileSync('docker', ['inspect', db], { encoding: 'utf8' }))[0]; assert.equal(a.Config.Labels['com.docker.compose.project'], project); assert.equal(d.Config.Labels['com.docker.compose.project'], project); assert.ok(d.Config.Env.includes('POSTGRES_DB=auth_design')); assert.ok(Object.hasOwn(d.HostConfig.Tmpfs, '/var/lib/postgresql')); assert.ok(a.HostConfig.PortBindings['8080/tcp'].some(p => p.HostIp === '127.0.0.1' && p.HostPort === '8103')); assert.ok(a.Config.Env.includes('ASPNETCORE_ENVIRONMENT=Development')); assert.equal(d.NetworkSettings.Ports['5432/tcp'], null); assert.ok(a.Config.Env.includes('IdentityEmail__Mode=Local')); assert.ok(a.Config.Env.includes('Auth__InstanceId=subscriptions-audit-v2-test')); assert.ok(a.Config.Env.some(v => v.startsWith('ConnectionStrings__AppDatabase=Host=db;Database=auth_design;'))); assert.ok(!a.Config.Env.some(v => /^.*(?:Smtp|Netgsm).*(?:Password|Token|UserCode|Host)=.+/i.test(v))); return true; }
const { totp } = require('./access-v2-fixture.cjs').helpers;
function sql(query) { guard(); return execFileSync('docker', ['exec', '-i', db, 'psql', '-U', 'postgres', '-d', 'auth_design', '-At', '-v', 'ON_ERROR_STOP=1'], { input: query, encoding: 'utf8' }).trim(); }
async function post(ctx, p, data) { const t = await ctx.request.get(origin + '/api/auth/csrf'); assert.equal(t.status(), 200); return ctx.request.post(origin + p, { data, headers: { 'X-CSRF-TOKEN': (await t.json()).token } }); }
async function get(ctx, p) { const r = await ctx.request.get(origin + p); assert.equal(r.status(), 200, p); return r.json(); }
module.exports = async (browser) => {
    guard();
    const owner = await browser.newContext({ reducedMotion: 'reduce' });
    assert.equal((await post(owner, '/api/auth/login', { email: 'owner@example.test', password: 'Synthetic!Owner123' })).status(), 204);
    let r = await post(owner, '/api/auth/mfa/setup', { password: 'Synthetic!Owner123' });
    assert.equal(r.status(), 200);
    const key = (await r.json()).key;
    assert.equal((await post(owner, '/api/auth/mfa/enable', { password: 'Synthetic!Owner123', code: totp(key) })).status(), 200);
    assert.equal((await post(owner, '/api/auth/login', { email: 'owner@example.test', password: 'Synthetic!Owner123' })).status(), 202);
    assert.equal((await post(owner, '/api/auth/mfa/login', { code: totp(key) })).status(), 204);
    const ownerId = sql(`SELECT "Id" FROM "AspNetUsers" WHERE "Email"='owner@example.test';`);
    assert.match(ownerId, /^[0-9a-f-]{36}$/);
    sql(`INSERT INTO "SubscriptionPeriods" ("Id","StartsOn","EndsOn","DueOn","AmountTry","Version","RecordedBy","RecordedAt") SELECT gen_random_uuid(),(date_trunc('month',now() AT TIME ZONE 'Europe/Istanbul')-n*interval '1 month')::date,(date_trunc('month',now() AT TIME ZONE 'Europe/Istanbul')+(1-n)*interval '1 month')::date,(date_trunc('month',now() AT TIME ZONE 'Europe/Istanbul')-n*interval '1 month'+interval '14 days')::date,3500,gen_random_uuid(),'${ownerId}',now() FROM generate_series(0,14) n; INSERT INTO "SubscriptionPayments" ("Id","PeriodId","AmountTry","PaidOn","Reference","RequestKey","RequestHash","RecordedBy","RecordedAt") SELECT gen_random_uuid(),"Id",CASE WHEN "StartsOn"=date_trunc('month',now() AT TIME ZONE 'Europe/Istanbul')::date THEN 2000 ELSE 3500 END,"StartsOn",'SYNTHETIC-PRIVATE-'||"Id"::text,gen_random_uuid(),repeat('A',64),'${ownerId}',now() FROM "SubscriptionPeriods";`);
    for (let i = 0; i < 24; i++) {
        r = await post(owner, '/api/services/', { id: crypto.randomUUID(), name: i === 0 ? 'Saç kesimi' : 'Bakım hizmeti ' + String(i + 1).padStart(2, '0'), durationMinutes: 30, price: '450.00' });
        assert.equal(r.status(), 201);
    }
    for (const email of ['davet.bir@example.test', 'davet.iki@example.test']) {
        r = await post(owner, '/api/staff-invitations/', { email, verifiedRecipient: true });
        assert.equal(r.status(), 200);
    }
    return { owner, origin, post, get, sql, guard, ownerId };
};
module.exports.helpers = { totp, post, get, sql, guard, origin };
