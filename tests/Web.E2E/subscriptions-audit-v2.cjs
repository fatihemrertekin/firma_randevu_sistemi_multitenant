const fs = require('node:fs/promises'), path = require('node:path'), assert = require('node:assert/strict'), { check } = require('./personnel-v2.cjs');
const output = path.resolve('docs/ui-redesign/previews/subscriptions-audit-phase7'), widths = [360, 390, 768, 1024, 1440, 1920], front = 'http://127.0.0.1:5196';
async function capture(state, phase, viewportWidths = widths) {
    assert.equal(state.origin, front);
    state.guard();
    await fs.mkdir(path.join(output, phase), { recursive: true });
    const page = await state.owner.newPage(), frames = [];
    try {
        for (const screen of ['subscription', 'history', 'audit']) {
            if (screen === 'history') {
                await page.locator('details summary').click();
            }
            else {
                await page.goto(front + (screen === 'audit' ? '/yonetim/degisiklik-kayitlari' : '/yonetim/abonelik'));
                await page.locator(screen === 'audit' ? 'ol[aria-label="Değişiklik kayıtları"]' : 'details summary').waitFor();
            }
            await page.evaluate(() => document.fonts.ready);
            for (const width of viewportWidths) {
                await page.setViewportSize({ width, height: 1000 });
                await page.waitForTimeout(100);
                await page.evaluate(() => scrollTo(0, 0));
                if (phase !== 'before')
                    frames.push({ screen, ...await check(page) });
                await page.screenshot({ path: path.join(output, phase, screen + '-' + width + '.png'), fullPage: true });
            }
        }
        const r = { pass: true, mode: phase === 'before' ? 'Unmodified main633c actual React/real isolated synthetic API baseline' : 'Current branch React/real isolated synthetic API', frames, count: viewportWidths.length * 3 };
        await fs.writeFile(path.join(output, phase + '-report.json'), JSON.stringify(r, null, 2));
        return { pass: true, phase, images: viewportWidths.length * 3 };
    }
    finally {
        await page.close();
    }
}
async function run(state, op) { if (op === 'filtered')
    return filtered(state); if (op === 'fixture') {
    const subscription = await state.get(state.owner, '/api/subscription?page=1&pageSize=12'), audit = await state.get(state.owner, '/api/audit-log/?category=all');
    await fs.writeFile('.local/subscriptions-audit-v2/safe-fixture.json', JSON.stringify({ subscription, audit }, null, 2));
    return { pass: true, safeFixtureSaved: true };
} if (op === 'supplemental')
    return capture(state, 'supplemental', [320, 1280]); if (op === 'regression')
    return regression(state); if (['before', 'actual'].includes(op))
    return capture(state, op); throw new Error('Unknown operation'); }
module.exports = { run, widths, output, capture };
async function regression(state) {
    state.guard();
    const { owner, post, get, origin, sql } = state, checks = [], page = await owner.newPage(), guest = await state.browser.newContext(), staff = await state.browser.newContext();
    await fs.mkdir(path.join(output, 'states'), { recursive: true });
    try {
        const sub = await get(owner, '/api/subscription?page=1&pageSize=12');
        assert.equal(sub.totalCount, 15);
        assert.equal(sub.periods.length, 12);
        assert.equal(sub.currentPeriod.paymentState, 'Partial');
        assert.ok(!JSON.stringify(sub).includes('SYNTHETIC-PRIVATE-'));
        assert.ok(sub.periods.every((p, i, a) => !i || p.startsOn < a[i - 1].startsOn));
        const last = await get(owner, '/api/subscription?page=2&pageSize=12');
        assert.equal(last.periods.length, 3);
        assert.equal((await get(owner, '/api/subscription?page=999&pageSize=12')).page, 2);
        for (const query of ['page=0', 'pageSize=25', 'targetId=foreign'])
            assert.equal((await owner.request.get(origin + '/api/subscription?' + query)).status(), 400);
        await page.goto(origin + '/yonetim/abonelik');
        await page.locator('details summary').waitFor();
        await page.locator('details summary').click();
        await page.getByRole('button', { name: 'Sonraki sayfa', exact: true }).click();
        await page.waitForURL('**?sayfa=2');
        await page.locator('details[open]').waitFor();
        assert.equal(await page.locator('[aria-label="Abonelik dönemleri"] li').count(), 3);
        await page.goBack();
        await page.locator('details:not([open])').waitFor();
        checks.push('Real subscription current/amount/status, descending history15/12+3, server clamp, forbidden query400, UI PaginationV2/URL back/collapsed history; private payment references absent');
        const audit = await get(owner, '/api/audit-log/?category=all');
        assert.equal(audit.items.length, 20);
        assert.ok(audit.nextCursor);
        const secrets = JSON.parse(sql(`SELECT json_build_array((SELECT "PasswordHash" FROM "AspNetUsers" WHERE "Email"='owner@example.test'),(SELECT t."Value" FROM "AspNetUserTokens" t JOIN "AspNetUsers" u ON u."Id"=t."UserId" WHERE u."Email"='owner@example.test' AND t."Name"='AuthenticatorKey'),(SELECT "TokenHash" FROM "StaffInvitations" LIMIT 1),(SELECT "Reference" FROM "SubscriptionPayments" LIMIT 1));`)).filter(Boolean);
        const rawReadJson = JSON.stringify({sub,audit});
        assert.ok(secrets.every(value => !rawReadJson.includes(value)), 'Private fixture value leaked into read DTO');
        assert.ok(!['Synthetic!App123','Synthetic!Postgres123','ConnectionStrings__AppDatabase'].some(value => rawReadJson.includes(value)));
        const next = await get(owner, '/api/audit-log/?category=all&cursor=' + audit.nextCursor);
        assert.equal(next.items.length, 6);
        assert.ok(next.items.every(e => !audit.items.some(x => x.id === e.id)));
        assert.ok([...audit.items, ...next.items].every((e, i, a) => !i || Date.parse(e.occurredAt) <= Date.parse(a[i - 1].occurredAt)));
        assert.ok(audit.items.every(e => JSON.stringify(Object.keys(e).sort()) === JSON.stringify(['id', 'occurredAt', 'module', 'action', 'actor', 'target'].sort())));
        assert.equal((await get(owner, '/api/audit-log/?category=security')).items.length, 2);
        assert.equal((await get(owner, '/api/audit-log/?category=definitions')).items.length, 20);
        for (const query of ['category=bad', 'pageSize=51', 'category=security&cursor=' + audit.nextCursor])
            assert.equal((await owner.request.get(origin + '/api/audit-log/?' + query)).status(), 400);
        await page.goto(origin + '/yonetim/degisiklik-kayitlari');
        await page.locator('ol[aria-label="Değişiklik kayıtları"]').waitFor();
        await page.getByRole('button', { name: 'Sonraki sayfa', exact: true }).click();
        await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 6);
        await page.locator('#audit-category').selectOption('security');
        await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 2);
        assert.equal(await page.getByRole('button', { name: 'Önceki sayfa', exact: true }).count(), 0);
        await page.locator('#audit-category').selectOption('definitions');
        await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 20);
        await page.getByRole('combobox', { name: 'Sayfadaki kayıt sayısı', exact: true }).selectOption('10');
        await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 10);
        await page.getByRole('button', { name: 'Sonraki sayfa', exact: true }).click();
        await page.waitForFunction(() => document.activeElement?.id === 'audit-title');
        assert.equal(await page.locator('#audit-category').inputValue(), 'definitions');
        assert.equal(await page.getByRole('combobox', { name: 'Sayfadaki kayıt sayısı', exact: true }).inputValue(), '10');
        await page.locator('#audit-category').selectOption('security');
        await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 2);
        checks.push('Real audit20+6 cursor order/disjoint pages; categories, invalid query400, category-bound cursor400; UI pager/filter resets; filter and page size retained after page change; six allowlisted fields and private password/MFA/hash/reference/environment values absent from raw responses, no detail endpoint');
        for (const p of ['/api/subscription', '/api/audit-log/'])
            assert.equal((await guest.request.get(origin + p)).status(), 401);
        const hash = sql(`SELECT "PasswordHash" FROM "AspNetUsers" WHERE "Email"='owner@example.test';`), sid = sql(`SELECT "Id" FROM "AspNetUsers" WHERE "Email"='staff.phase7@example.test';`) || require('node:crypto').randomUUID();
        assert.ok(/^[A-Za-z0-9+/=]+$/.test(hash));
        sql(`INSERT INTO "AspNetUsers" ("Id","UserName","NormalizedUserName","Email","NormalizedEmail","EmailConfirmed","PasswordHash","SecurityStamp","ConcurrencyStamp","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount","IsActive") VALUES ('${sid}','staff.phase7@example.test','STAFF.PHASE7@EXAMPLE.TEST','staff.phase7@example.test','STAFF.PHASE7@EXAMPLE.TEST',true,'${hash}','${sid}','${sid}',false,false,true,0,true) ON CONFLICT ("Id") DO NOTHING; INSERT INTO "AspNetUserRoles" ("UserId","RoleId") SELECT '${sid}',"Id" FROM "AspNetRoles" WHERE "NormalizedName"='STAFF' ON CONFLICT DO NOTHING;`);
        assert.equal((await post(staff, '/api/auth/login', { email: 'staff.phase7@example.test', password: 'Synthetic!Owner123' })).status(), 204);
        for (const p of ['/api/subscription', '/api/audit-log/'])
            assert.equal((await staff.request.get(origin + p)).status(), 403);
        const mid = sql(`SELECT "Id" FROM "AspNetUsers" WHERE "Email"='nomfa.phase7@example.test';`) || require('node:crypto').randomUUID();
        sql(`INSERT INTO "AspNetUsers" SELECT (jsonb_populate_record(NULL::"AspNetUsers",to_jsonb(u)||jsonb_build_object('Id','${mid}','UserName','nomfa.phase7@example.test','NormalizedUserName','NOMFA.PHASE7@EXAMPLE.TEST','Email','nomfa.phase7@example.test','NormalizedEmail','NOMFA.PHASE7@EXAMPLE.TEST','SecurityStamp','${mid}','ConcurrencyStamp','${mid}'))).* FROM "AspNetUsers" u WHERE "Id"='${sid}' ON CONFLICT ("Id") DO NOTHING; INSERT INTO "AspNetUserRoles" ("UserId","RoleId") SELECT '${mid}',"Id" FROM "AspNetRoles" WHERE "NormalizedName"='OWNER' ON CONFLICT DO NOTHING;`);
        const noMfa = await state.browser.newContext();
        try { assert.equal((await post(noMfa, '/api/auth/login', {email:'nomfa.phase7@example.test',password:'Synthetic!Owner123'})).status(),204);
          const ledgerSnapshot=()=>sql(`SELECT md5(jsonb_build_object('periods',(SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "SubscriptionPeriods" t),'payments',(SELECT jsonb_agg(to_jsonb(t) ORDER BY "Id") FROM "SubscriptionPayments" t))::text);`);
          const beforeWrites=ledgerSnapshot();
          for (const p of ['/api/subscription','/api/audit-log/']) {
            assert.equal((await noMfa.request.get(origin+p)).status(),403);
            for (const method of ['post','delete']) assert.equal((await owner.request[method](origin+p,{data:{}})).status(),404);
          }
          assert.equal(ledgerSnapshot(),beforeWrites,'Unsupported writes must not change financial records');
        } finally { await noMfa.close(); }
        checks.push('Real anonymous401/Staff403/Owner without MFA403; normal Owner MFA authentication; unsupported POST/DELETE404 from existing API fallback with unchanged financial snapshot for both read APIs');
        const { execFileSync } = require('node:child_process');
        const main = JSON.parse(execFileSync('docker', ['inspect', 'firma-randevu-local-app-1'], { encoding: 'utf8' }))[0];
        assert.ok(main.Config.Env.includes('Auth__InstanceId=firma-randevu-local'));
        assert.equal(main.Config.Labels['com.docker.compose.project'], 'firma-randevu-local');
        assert.ok(main.HostConfig.PortBindings['8080/tcp'].some(p => p.HostIp === '127.0.0.1' && p.HostPort === '8080'));
        for (const p of ['/api/subscription', '/api/audit-log/'])
            assert.equal((await owner.request.get('http://127.0.0.1:8080' + p)).status(), 401);
        checks.push('Separate local main instance rejects F7 cookie401 on subscription+audit; no main data read or changed, no tenant selector/fallback');
        const periods = JSON.parse(sql('SELECT jsonb_agg(to_jsonb(t)) FROM "SubscriptionPeriods" t;')), payments = JSON.parse(sql('SELECT jsonb_agg(to_jsonb(t)) FROM "SubscriptionPayments" t;')), quoted = v => JSON.stringify(v).replaceAll("'", "''");
        try {
            for (const mode of ['empty', 'no-current', 'restricted']) {
                sql('BEGIN; TRUNCATE "SubscriptionPayments", "SubscriptionPeriods"; COMMIT;');
                if (mode !== 'empty') {
                    sql(`INSERT INTO "SubscriptionPeriods" SELECT * FROM jsonb_populate_recordset(NULL::"SubscriptionPeriods",'${quoted(mode === 'no-current' ? periods.filter(p => p.Id !== sub.currentPeriod.id) : periods)}'); INSERT INTO "SubscriptionPayments" SELECT * FROM jsonb_populate_recordset(NULL::"SubscriptionPayments",'${quoted(payments.filter(p => p.PeriodId !== sub.currentPeriod.id && (mode !== 'restricted' || p.PeriodId !== periods.at(-1).Id)))}');`);
                }
                const r = await get(owner, '/api/subscription?page=1&pageSize=12');
                if (mode === 'empty')
                    assert.equal(r.recorded, false);
                if (mode === 'no-current')
                    assert.equal(r.currentPeriod, null);
                if (mode === 'restricted')
                    assert.equal(r.restrictionsApplied, true);
                for (const width of [1440, 390]) {
                    await page.setViewportSize({ width, height: 1000 });
                    await page.goto(origin + '/yonetim/abonelik');
                    await page.getByRole('heading', { name: mode === 'empty' ? 'Henüz abonelik kaydı yok' : mode === 'no-current' ? 'Bugün için tanımlanmış dönem yok' : 'Mevcut dönem', exact: true }).waitFor();
                    await check(page);
                    await page.screenshot({ path: path.join(output, 'states', 'real-subscription-' + mode + '-' + width + '.png'), fullPage: true });
                }
            }
        }
        finally {
            sql(`BEGIN; TRUNCATE "SubscriptionPayments", "SubscriptionPeriods"; INSERT INTO "SubscriptionPeriods" SELECT * FROM jsonb_populate_recordset(NULL::"SubscriptionPeriods",'${quoted(periods)}'); INSERT INTO "SubscriptionPayments" SELECT * FROM jsonb_populate_recordset(NULL::"SubscriptionPayments",'${quoted(payments)}'); COMMIT;`);
        }
        checks.push('Real isolated fixture no records/no current period/restriction states rendered1440+390; original synthetic period/payment rows restored exactly; no billing API/payment operation');
        await fs.writeFile(path.join(output, 'api-report.json'), JSON.stringify({ pass: true, origin, backend: 'Isolated real API8103 / synthetic fixtures', noRealPayments: true, noExternalMessages: true, noSecretsWritten: true, mainWrites: 0, checks }, null, 2));
        return { pass: true, realApiGroups: checks.length };
    }
    finally {
        await page.close();
        await guest.close();
        await staff.close();
    }
}
async function filtered(state) { state.guard(); const page = await state.owner.newPage(), frames = []; try {
    await page.goto(front + '/yonetim/degisiklik-kayitlari');
    await page.locator('ol[aria-label="Değişiklik kayıtları"]').waitFor();
    await page.locator('#audit-category').selectOption('security');
    await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 2);
    for (const width of [390, 1440]) {
        await page.setViewportSize({ width, height: 1000 });
        frames.push({ screen: 'audit-security', ...await check(page) });
        await page.screenshot({ path: path.join(output, 'states', 'real-audit-security-' + width + '.png'), fullPage: true });
    }
    await page.locator('#audit-category').selectOption('all');
    await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 20);
    await page.getByRole('button', { name: 'Sonraki sayfa', exact: true }).click();
    await page.waitForFunction(() => document.querySelector('ol[aria-label="Değişiklik kayıtları"]')?.children.length === 6);
    for (const width of [390, 1440]) {
        await page.setViewportSize({ width, height: 1000 });
        frames.push({ screen: 'audit-page2', ...await check(page) });
        await page.screenshot({ path: path.join(output, 'states', 'real-audit-page2-' + width + '.png'), fullPage: true });
    }
    await page.goto(front + '/yonetim/abonelik?sayfa=2');
    await page.locator('details[open]').waitFor();
    for (const width of [390, 1440]) {
        await page.setViewportSize({ width, height: 1000 });
        frames.push({ screen: 'subscription-page2', ...await check(page) });
        await page.screenshot({ path: path.join(output, 'states', 'real-subscription-page2-' + width + '.png'), fullPage: true });
    }
    await fs.writeFile(path.join(output, 'filtered-report.json'), JSON.stringify({ pass: true, mode: 'Actual isolated API filter/page2 states', frames }, null, 2));
    return { pass: true, filteredFrames: 6 };
}
finally {
    await page.close();
} }
if (require.main === module) {
    const { chromium } = require('playwright');
    (async () => { const browser = await chromium.launch({ channel: 'chrome', headless: true }); try {
        const state = { ...await require('./subscriptions-audit-v2-fixture.cjs')(browser), browser };
        for (const op of ['actual', 'regression', 'supplemental', 'filtered'])
            console.log(JSON.stringify(await run(state, op)));
    }
    finally {
        await browser.close();
    } })().catch(e => { console.error(e.stack); process.exitCode = 1; });
}
