// Real shared components only; this is not backend/booking acceptance.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');
const root = path.resolve(__dirname, '../..');
const output = path.join(root, '.local/ui-foundation/browser');
const base = process.env.FOUNDATION_URL || 'http://127.0.0.1:6181';
if (base !== 'http://127.0.0.1:6181') throw new Error('Only the MT foundation origin is allowed.');
const widths = [360, 390, 768, 1024, 1440, 1920];
const report = { scope: 'Real React foundation; no API integration claim', widths: [], contrasts: [] };
let server, browser;
const near = (actual, expected, message) => assert.ok(Math.abs(actual - expected) < 1, `${message}: ${actual} vs ${expected}`);

async function main() {
  fs.mkdirSync(output, { recursive: true });
  if (!process.env.FOUNDATION_URL) {
    server = spawn(process.execPath, [path.join(root, 'src/Web/node_modules/vite/bin/vite.js'), '--host', '127.0.0.1', '--port', '6181', '--strictPort'], { cwd: path.join(root, 'src/Web'), stdio: 'ignore' });
    let ready = false;
    for (let i = 0; i < 100; i++) {
      try { ready = (await fetch(`${base}/foundation.html`, { signal: AbortSignal.timeout(1000) })).ok; } catch { /* Vite is starting. */ }
      if (ready) break;
      await new Promise(resolve => setTimeout(resolve, 100));
    }
    assert.ok(ready, 'Foundation Vite server did not start');
  }
  browser = await chromium.launch({ headless: true, ...(process.platform === 'win32' ? { channel: 'chrome' } : {}) });
  for (const width of widths) {
    const page = await browser.newPage({ viewport: { width, height: 1000 }, reducedMotion: 'reduce' });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(`${base}/foundation.html`);
    await page.evaluate(() => document.fonts.ready);
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    assert.ok(await page.evaluate(() => document.fonts.check('600 16px Onest') && document.fonts.check('600 32px "Bricolage Grotesque"')), 'Fonts failed');
    const geometry = await page.evaluate(() => {
      const rect = el => { const r = el.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height, right: r.right, bottom: r.bottom }; };
      const controls = [...document.querySelectorAll('[data-ui-control]')].map(el => ({ ...rect(el), compact: el.hasAttribute('data-compact'), cssSize: getComputedStyle(el).getPropertyValue('--control-size'), childHeight: getComputedStyle(el.querySelector('input,select')).height, id: el.querySelector('input,select').id, parent: rect(el.parentElement), label: rect(el.parentElement.querySelector('label')) }));
      const buttons = [...document.querySelectorAll('button[data-size]')].filter(el => el.checkVisibility()).map(el => ({ ...rect(el), size: el.dataset.size, surface: rect(el.firstElementChild), text: el.textContent, scroll: el.firstElementChild.scrollWidth, client: el.firstElementChild.clientWidth }));
      const grids = [...document.querySelectorAll('[data-columns]')].map(el => ({ columns: getComputedStyle(el).gridTemplateColumns.split(' ').length, children: [...el.children].map(rect) }));
      const escape = [...document.querySelectorAll('[data-ui-card], [data-ui-control], button')].filter(el => el.checkVisibility()).filter(el => { const r = el.getBoundingClientRect(); return r.left < -1 || r.right > innerWidth + 1; }).map(el => el.tagName + ':' + el.textContent.slice(0, 40));
      return { overflow: document.documentElement.scrollWidth - innerWidth, controls, buttons, grids, escape, fonts: [...document.fonts].filter(f => f.status === 'loaded').map(f => f.family) };
    });
    assert.equal(geometry.overflow, 0, `Page overflow ${width}`);
    assert.deepEqual(geometry.escape, [], `Elements outside viewport ${width}`);
    for (const c of geometry.controls) {
      near(c.h, width <= 900 ? 44 : c.compact ? 36 : 40, `Control ${c.id} height at ${width} (${c.cssSize}, child ${c.childHeight})`);
      assert.ok(c.x >= c.parent.x - 1 && c.right <= c.parent.right + 1, `Control containment ${c.id}`);
      assert.ok(c.y >= c.label.bottom, `Label collision ${c.id}`);
    }
    for (const c of geometry.controls) for (const other of geometry.controls) {
      if (c.id !== other.id && Math.abs(c.y - other.y) < 1) near(c.label.bottom, other.label.bottom, 'Same-row label alignment');
    }
    for (const b of geometry.buttons) {
      assert.ok(b.scroll <= b.client + 1, `Button text overflow: ${b.text}`);
      assert.ok(b.surface.w <= b.w + 1 && b.surface.h <= b.h + 1, 'Button surface containment');
      if (['XS', 'SM', 'MD', 'LG'].includes(b.text)) near(b.surface.h, { xs: 28, sm: 32, md: 36, lg: 42 }[b.size], 'Visual button height');
      if (width <= 900) assert.ok(b.w >= 44 && b.h >= 44, 'Touch target below 44');
    }
    for (const grid of geometry.grids) for (const c of grid.children) for (const other of grid.children) {
      if (Math.abs(c.y - other.y) < 1 && c !== other) near(c.h, other.h, 'Same-row card height');
    }
    const firstControls = geometry.controls.slice(0, 4);
    assert.equal(Math.abs(firstControls[0].y - firstControls[1].y) < 1, width >= 768, 'Two-column breakpoint');
    assert.equal(geometry.grids.at(-1).columns, width >= 1024 ? 3 : width >= 768 ? 2 : 1, 'Card grid breakpoint');
    const password = page.locator('#quality-password');
    const before = await password.locator('..').boundingBox();
    await page.getByRole('button', { name: 'Parolayı göster', exact: true }).click();
    assert.equal(await password.getAttribute('type'), 'text');
    near((await password.locator('..').boundingBox()).height, before.height, 'Password visibility height');
    await page.getByRole('button', { name: 'Alan hatasını değiştir' }).click();
    assert.equal(await page.locator('#quality-name').getAttribute('aria-invalid'), 'true');
    const textarea = page.locator('#quality-notes');
    assert.equal(await textarea.getAttribute('aria-invalid'), 'true');
    assert.equal(await textarea.evaluate(el => getComputedStyle(el).borderTopColor), await page.locator('#quality-notes-error').evaluate(el => getComputedStyle(el).color), 'Textarea error border');
    const disabledColor = await page.locator('#quality-disabled').locator('..').evaluate(el => getComputedStyle(el).backgroundColor);
    await textarea.evaluate(el => { el.disabled = true; });
    assert.equal(await textarea.evaluate(el => getComputedStyle(el).backgroundColor), disabledColor, 'Textarea disabled surface');
    const disabledBorder = await textarea.evaluate(el => getComputedStyle(el).borderTopColor);
    assert.notEqual(disabledBorder, await page.locator('#quality-notes-error').evaluate(el => getComputedStyle(el).color), 'Disabled border overrides error');
    await textarea.evaluate(el => { el.disabled = false; });
    const errorBox = await page.locator('#quality-name-error').boundingBox();
    assert.ok(errorBox.width > 0 && errorBox.x >= 0 && errorBox.x + errorBox.width <= width, 'Error containment');
    for (const kind of ['Modal', 'Drawer']) {
      const opener = page.getByRole('button', { name: `${kind} örneğini aç` });
      await opener.click();
      const dialog = page.locator('dialog[open]');
      const box = await dialog.boundingBox();
      assert.ok(box.x >= -1 && box.y >= -1 && box.x + box.width <= width + 1 && box.y + box.height <= 1001, `${kind} viewport`);
      for (let tab = 0; tab < 3; tab++) {
        await page.keyboard.press('Tab');
        assert.ok(await dialog.evaluate(el => el.contains(document.activeElement) || (document.activeElement === document.body && !document.hasFocus())), 'Native dialog must not focus background page controls');
      }
      await page.keyboard.press('Escape');
      assert.equal(await page.locator('dialog[open]').count(), 0);
      assert.ok(await opener.evaluate(el => el === document.activeElement), 'Dialog focus restoration');
    }
    await page.locator('#quality-name').focus();
    await page.keyboard.press('Tab');
    assert.equal(await page.evaluate(() => document.activeElement.id), 'quality-mode', 'Keyboard order');
    assert.ok(await page.locator('#quality-mode').locator('..').evaluate(el => getComputedStyle(el).outlineStyle !== 'none'), 'Visible focus');
    await page.getByRole('button', { name: 'Alan hatasını değiştir' }).click();
    await page.mouse.move(0, 0); await page.locator('h1').click();
    await page.screenshot({ path: path.join(output, `foundation-${width}.png`), fullPage: true });
    if (width === 1440) {
      for (const theme of ['Açık tema düğmeleri', 'Koyu tema düğmeleri']) {
        const card = page.getByRole('region', { name: theme });
        for (const variant of ['primary', 'secondary', 'outline', 'ghost', 'destructive']) {
          for (const state of ['default', 'hover', 'active', 'focus', 'disabled', 'loading']) {
            const button = card.locator(`button[data-variant="${variant}"]`).filter({ hasText: state === 'disabled' ? 'Kapalı' : state === 'loading' ? 'Bekliyor' : 'MD' }).first();
            await page.mouse.move(0, 0);
            if (state === 'hover' || state === 'active') await button.hover();
            if (state === 'active') await page.mouse.down();
            if (state === 'focus') { await button.focus(); await page.keyboard.press('Shift'); }
            if (state === 'hover') assert.ok(await button.evaluate(el => el.matches(':hover')), 'Hover state');
            if (state === 'active') assert.ok(await button.evaluate(el => el.matches(':active')), 'Active state');
            if (state === 'focus') assert.ok(await button.evaluate(el => el.matches(':focus-visible') && getComputedStyle(el).outlineStyle !== 'none'), 'Button visible focus');
            const contrast = await button.evaluate(el => {
              const span = el.firstElementChild;
              const rgb = value => value.match(/[\d.]+/g).slice(0, 3).map(Number);
              let bg = span, color;
              while (bg) { color = getComputedStyle(bg).backgroundColor; if (color !== 'rgba(0, 0, 0, 0)' && color !== 'transparent') break; bg = bg.parentElement; }
              const lum = c => rgb(c).map(v => { v /= 255; return v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4; }).reduce((a, v, i) => a + v * [.2126, .7152, .0722][i], 0);
              const a = lum(getComputedStyle(span).color), b = lum(color);
              return (Math.max(a, b) + .05) / (Math.min(a, b) + .05);
            });
            if (state === 'active') await page.mouse.up();
            assert.ok(contrast >= 4.5, `${theme}/${variant}/${state} contrast ${contrast}`);
            report.contrasts.push({ theme, variant, state, ratio: contrast });
          }
        }
      }
    }
    assert.deepEqual(errors, [], 'Browser runtime errors');
    report.widths.push({ width, ...geometry, keyboard: 'passed', modal: 'passed', drawer: 'passed' });
    await page.close();
  }
  report.passed = true;
  fs.writeFileSync(path.join(output, 'checks.json'), JSON.stringify(report, null, 2));
  console.log(`Foundation: ${widths.length} widths, ${report.contrasts.length} contrast states, geometry/keyboard/modal/drawer passed.`);
}
main().catch(error => { console.error(error); process.exitCode = 1; }).finally(async () => { await browser?.close(); server?.kill(); });
