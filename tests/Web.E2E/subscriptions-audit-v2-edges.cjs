// Controlled browser states are separate from real API acceptance.
const { chromium } = require('playwright'), assert = require('node:assert/strict'), fs = require('node:fs/promises'), path = require('node:path'), { check } = require('./personnel-v2.cjs'), { contrastInPage } = require('./personnel-v2-edges.cjs');
const front = 'http://127.0.0.1:6196', out = path.resolve('docs/ui-redesign/previews/subscriptions-audit-phase7'), fixture = require('../../docs/ui-redesign/previews/subscriptions-audit-phase7/controlled-fixture.json');
const cases = ['sub-empty', 'sub-no-current', 'sub-restricted', 'sub-error', 'sub-loading', 'sub-huge', 'sub-paid', 'audit-empty', 'audit-error', 'audit-loading', 'audit-long', 'audit-retry'];
(async () => {
    const browser = await chromium.launch({ channel: 'chrome', headless: true }), frames = [], a11y = [];
    await fs.mkdir(path.join(out, 'states'), { recursive: true });
    try {
        for (const width of [360, 390, 768, 1024, 1440, 1920]) {
            for (const mode of cases) {
                const ctx = await browser.newContext({ viewport: { width, height: 1000 }, reducedMotion: 'reduce' }), page = await ctx.newPage();
                let reads = 0;
                const errors = [];
                page.on('pageerror', e => errors.push(e.message));
                await ctx.route(front + '/api/**', async (route) => {
                    const p = new URL(route.request().url()).pathname;
                    assert.equal(route.request().method(), 'GET');
                    if (p === '/api/auth/me')
                        return route.fulfill({ json: { email: 'owner@example.test', mfaEnabled: true, ownerAccess: true, staffAccess: false } });
                    if (p === '/api/business-profile/')
                        return route.fulfill({ json: { name: 'Örnek işletme', phone: null, email: null, address: null, version: '00000000-0000-4000-8000-000000000001' } });
                    if (p === '/api/subscription/access')
                        return route.fulfill({ json: { restrictionsApplied: false } });
                    if (p === '/api/subscription') {
                        let s = structuredClone(fixture.subscription);
                        if (mode === 'sub-error')
                            return route.fulfill({ status: 503, json: { title: 'Synthetic unavailable' } });
                        if (mode === 'sub-loading')
                            await new Promise(r => setTimeout(r, 2500));
                        if (mode === 'sub-empty')
                            s = { ...s, recorded: false, currentPeriod: null, periods: [], totalCount: 0, hasMore: false };
                        if (mode === 'sub-no-current')
                            s.currentPeriod = null;
                        if (mode === 'sub-restricted')
                            s.restrictionsApplied = true;
                        if (mode === 'sub-huge' || mode === 'sub-paid') {
                            const transform = p => ({ ...p, amountTry: mode === 'sub-huge' ? '9999999999.99' : p.amountTry, paidTry: mode === 'sub-paid' ? p.amountTry : '0.00', outstandingTry: mode === 'sub-huge' ? '9999999999.99' : '0.00', paymentState: mode === 'sub-paid' ? 'Paid' : 'Unpaid', overdue: false });
                            s.currentPeriod = transform(s.currentPeriod);
                            s.periods = s.periods.map(transform);
                            s.planName = 'SYNTHETIC-UNSUPPORTED-PACKAGE';
                        }
                        return route.fulfill({ json: s });
                    }
                    if (p === '/api/audit-log/') {
                        reads++;
                        if (mode === 'audit-loading')
                            await new Promise(r => setTimeout(r, 2500));
                        if (mode === 'audit-retry' && reads === 1)
                            return route.fulfill({ status: 429, headers: { 'Retry-After': '2' }, json: { title: 'Synthetic limit' } });
                        if (mode === 'audit-error' && reads > 1)
                            return route.fulfill({ status: 503, json: { title: 'Synthetic unavailable' } });
                        let a = structuredClone(fixture.audit);
                        if (mode === 'audit-empty')
                            a = { ...a, items: [], nextCursor: null };
                        if (mode === 'audit-long')
                            a.items = a.items.map((e, i) => ({ ...e, actor: 'uzun.hesap.' + 'a'.repeat(220) + '@example.test', target: 'H'.repeat(400) + ' <script>çalıştırma</script>', action: i === 0 ? 'Hesap pasifleştirildi' : e.action }));
                        return route.fulfill({ json: a });
                    }
                    throw new Error('Unexpected controlled path ' + p);
                });
                const audit = mode.startsWith('audit');
                await page.goto(front + (audit ? '/yonetim/degisiklik-kayitlari' : '/yonetim/abonelik'));
                await page.locator('main h1').waitFor();
                if (mode.endsWith('loading'))
                    await page.getByRole('status').filter({ hasText: 'yükleniyor' }).first().waitFor();
                else if (mode === 'sub-error' || mode === 'audit-retry')
                    await page.getByRole('alert').waitFor();
                else if (mode === 'audit-empty')
                    await page.getByText('Bu kategoride işlem kaydı yok.', { exact: true }).waitFor();
                else
                    await page.locator(audit ? 'ol[aria-label="Değişiklik kayıtları"]' : '#subscription-current-title').waitFor();
                if (mode === 'audit-error') {
                    await page.locator('ol[aria-label="Değişiklik kayıtları"]').waitFor();
                    await page.getByRole('button', { name: 'Listeyi yenile', exact: true }).click();
                    await page.getByRole('alert').waitFor();
                    assert.ok((await page.locator('main').innerText()).includes('Önceki sonuçlar'));
                }
                if (mode === 'sub-huge') {
                    await page.locator('details summary').click();
                    await page.locator('ul[aria-label="Abonelik dönemleri"]').waitFor();
                    assert.ok(!(await page.locator('main').innerText()).includes('SYNTHETIC-UNSUPPORTED-PACKAGE'));
                }
                await page.evaluate(() => document.fonts.ready);
                await page.waitForTimeout(60);
                const g = await check(page);
                assert.equal(await page.locator('main h1').count(), 1);
                assert.equal(await page.locator('main script').count(), 0);
                const money = await page.locator('main dd').evaluateAll(nodes => nodes.filter(e => getComputedStyle(e).whiteSpace === 'nowrap').map(e => ({ bad: e.scrollWidth > e.clientWidth + 1 })));
                assert.ok(money.every(v => !v.bad), 'Unbroken money must fit');
                const c = await page.evaluate(contrastInPage);
                assert.deepEqual(c.failures, []);
                const focus = page.locator('main button:visible:enabled,main select:visible:enabled,main summary:visible').first();
                let focused = false;
                if (await focus.count()) {
                    await page.keyboard.press('Tab');
                    await focus.focus();
                    const ring = await focus.evaluate(e => { const s = getComputedStyle(e.closest('[data-ui-control]') || e); return { visible: e.matches(':focus-visible'), width: parseFloat(s.outlineWidth), style: s.outlineStyle }; });
                    assert.ok(ring.visible && ring.width >= 2 && ring.style !== 'none', JSON.stringify({ mode, width, ring }));
                    focused = true;
                }
                assert.deepEqual(errors, []);
                frames.push({ mode, width, ...g, focusVisible: focused });
                a11y.push({ mode, width, ...c });
                if (width === 390 || width === 1440)
                    await page.screenshot({ path: path.join(out, 'states', mode + '-' + width + '.png'), fullPage: true });
                if (mode === 'audit-retry') {
                    await page.waitForTimeout(2100);
                    assert.equal(reads, 1);
                    await page.getByRole('button', { name: 'Listeyi yenile', exact: true }).click();
                    await page.locator('ol[aria-label="Değişiklik kayıtları"]').waitFor();
                    assert.equal(reads, 2);
                }
                await ctx.close();
            }
            console.log(JSON.stringify({ controlledWidth: width, cases: cases.length }));
        }
        await fs.writeFile(path.join(out, 'edge-report.json'), JSON.stringify({ pass: true, mode: 'Controlled browser responses, not real API acceptance', frames }, null, 2));
        await fs.writeFile(path.join(out, 'accessibility-report.json'), JSON.stringify({ pass: true, frames: a11y }, null, 2));
        console.log(JSON.stringify({ pass: true, controlledFrames: frames.length }));
    }
    finally {
        await browser.close();
    }
})().catch(e => { console.error(e.stack); process.exitCode = 1; });
