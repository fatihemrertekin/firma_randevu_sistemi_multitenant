// Yalnız statik taslak; ürün veya Meta API kabulü değildir.
const fs = require('node:fs/promises');
const path = require('node:path');
const assert = require('node:assert/strict');
const { pathToFileURL } = require('node:url');
const { chromium } = require('../../../../tests/Web.E2E/node_modules/playwright');

async function run() {
  const browser = await chromium.launch({ channel: 'chrome', headless: true });
  const checks = [];
  const pageErrors = [];
  const externalRequests = [];
  try {
    const page = await browser.newPage();
    page.on('pageerror', error => pageErrors.push(error.message));
    await page.route('http://**/*', route => { externalRequests.push(route.request().url()); return route.abort(); });
    await page.route('https://**/*', route => { externalRequests.push(route.request().url()); return route.abort(); });
    for (const width of [320, 390, 768, 1280]) {
      await page.setViewportSize({ width, height: 1000 });
      await page.goto(pathToFileURL(path.join(__dirname, 'index.html')).href);
      await page.evaluate(() => document.fonts.ready);
      assert.equal(await page.locator('h1').textContent(), 'WhatsApp Hatırlatmaları');
      assert.equal(await page.evaluate(() => getComputedStyle(document.body).getPropertyValue('--brand-burgundy').trim()), '#7A0C15');
      assert.equal(await page.locator('#enabled').isChecked(), false);
      await page.keyboard.press('Tab');
      assert.equal(await page.evaluate(() => document.activeElement?.dataset.state), 'off');
      assert.notEqual(await page.locator('[data-state="off"]').evaluate(el => getComputedStyle(el).outlineStyle), 'none');
      for (const state of ['off', 'ready', 'active', 'incomplete', 'unsupported', 'revoked', 'loading', 'error']) {
        await page.locator(`[data-state="${state}"]`).click();
        const geometry = await page.evaluate(() => ({ width: innerWidth, scroll: document.documentElement.scrollWidth }));
        assert.ok(geometry.scroll <= geometry.width, `${width}/${state}: horizontal overflow`);
        assert.equal(await page.locator(`[data-state="${state}"]`).getAttribute('aria-pressed'), 'true');
        if (state === 'active') {
          assert.equal(await page.locator('#history-list li').count(), 5);
          assert.equal(await page.locator('#enabled').isChecked(), true);
        }
        if (state === 'off') assert.equal(await page.locator('#number').isVisible(), false);
        if (state === 'loading' || state === 'error') assert.equal(await page.locator('#content').isVisible(), false);
        checks.push({ width, state, overflow: false });
        if (state === 'off' || state === 'active') await page.screenshot({ path: path.join(__dirname, `${state === 'off' ? 'preview' : 'active'}-${width}.png`), fullPage: true });
      }
    }
    assert.deepEqual(pageErrors, []);
    assert.deepEqual(externalRequests, []);
    const report = { pass: true, type: 'static-design-preview-only', checks, externalRequests: 0, pageErrors, productApiTested: false, metaTested: false };
    await fs.writeFile(path.join(__dirname, 'preview-report.json'), JSON.stringify(report, null, 2) + '\n');
    console.log(JSON.stringify({ pass: true, staticStates: checks.length, screenshots: 8, externalRequests: 0 }));
  } finally { await browser.close(); }
}
run().catch(error => { console.error(error.message); process.exitCode = 1; });
