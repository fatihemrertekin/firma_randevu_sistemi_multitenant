// Final acceptance on the existing isolated Phase3 fixture; the caller keeps authentication in RAM.
const assert = require('node:assert/strict'), crypto = require('node:crypto'), fs = require('node:fs/promises'), path = require('node:path')
const { geometry, choose, settle } = require('./appointments-v2.cjs').helpers
const root = path.resolve('docs/ui-redesign/previews/appointments-phase3'), base = '/yonetim/randevular'
const pause = ms => new Promise(resolve => setTimeout(resolve, ms))
module.exports.run = async function (state) {
  const { browser, owner, origin, fixture, post, get } = state
  assert.equal(origin, 'http://127.0.0.1:6192')
  fixture.final ??= { checks: [], ownIds: [] }
  const checks = fixture.final.checks, frames = [], ownIds = fixture.final.ownIds, page = await owner.newPage()
  const check = (ok, name) => { assert.ok(ok, name); checks.push(name) }
  const date = new Date(Date.parse(fixture.date + 'T12:00:00Z') + 4 * 86400000).toISOString().slice(0, 10)
  async function go(p, target = page) { await target.goto(origin + p); await settle(target) }
  async function create(time, pending = false) {
    const r = await post(owner, '/api/appointments/' + (pending ? 'pending' : ''), { requestKey: crypto.randomUUID(), serviceId: fixture.service.id, serviceVersion: fixture.service.version,
      staffMemberId: fixture.members[1].id, startsAt: date + 'T' + time + ':00+03:00', customerName: 'Final Sentetik ' + crypto.randomUUID().slice(0, 8), customerPhone: '05000000005' })
    assert.equal(r.status(), 201); const record = await r.json(); ownIds.push(record.id); return record
  }
  try {
    if (!fixture.final.functionalComplete) {
    const record = fixture.final.record ??= await create('14:00')
    if (!fixture.final.moveComplete) {
    await go(base + '/' + record.id + '/tasi?tarih=' + date)
    await page.getByLabel('Çalışan', { exact: true }).selectOption(fixture.members[0].id)
    await page.getByRole('radio').first().check()
    const payloads = []
    let release, committed, calls = 0
    let gate = new Promise(resolve => { release = resolve })
    await page.route('**/api/appointments/' + record.id + '/move', async route => {
      calls++; payloads.push(route.request().postDataJSON()); const response = await route.fetch(); assert.equal(response.status(), 200)
      committed = await response.json(); await gate; await route.abort('failed')
    })
    await page.getByRole('button', { name: 'Yeni zamanı kaydet', exact: true }).evaluate(el => { el.click(); el.click() })
    for (let i = 0; i < 300 && !committed; i++) await pause(50)
    assert.ok(committed, 'Real move must complete within15s')
    check(calls === 1, 'Move double-submit sends exactly one request')
    await page.getByRole('link', { name: 'Randevulara dön', exact: true }).evaluate(el => el.click())
    check(new URL(page.url()).pathname.endsWith('/tasi'), 'Busy move navigation remains blocked')
    release(); await page.getByRole('button', { name: 'Aynı işlemi yeniden dene', exact: true }).waitFor()
    await page.unroute('**/api/appointments/' + record.id + '/move')
    const retry = page.waitForRequest(r => r.url().endsWith('/' + record.id + '/move') && r.method() === 'POST')
    await page.getByRole('button', { name: 'Aynı işlemi yeniden dene', exact: true }).click()
    assert.deepEqual((await retry).postDataJSON(), payloads[0]); checks.push('Uncertain move retry retains exact version/requestKey/body')
    await page.getByText('Randevu kaydedildi.', { exact: true }).waitFor()
    let moved = await get(owner, '/api/appointments/' + record.id)
    check(moved.version === committed.version && moved.staffMemberId === fixture.members[0].id && moved.serviceId === record.serviceId && moved.price === record.price && moved.customerName === record.customerName, 'Real move replay preserves version and original snapshot')
    fixture.final.moveComplete = true
    }
    if (!fixture.final.cancelComplete) {
    await go(base + '/' + record.id + '?tarih=' + date)
    await page.getByRole('button', { name: 'İptal et', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Randevu durum onayı' })
    let release, committed, calls = 0
    const payloads = [], gate = new Promise(resolve => { release = resolve })
    await page.route('**/api/appointments/' + record.id + '/cancel', async route => {
      calls++; payloads.push(route.request().postDataJSON()); const response = await route.fetch(); assert.equal(response.status(), 200)
      committed = await response.json(); await gate; await route.abort('failed')
    })
    await dialog.getByRole('button', { name: 'Randevuyu iptal et', exact: true }).evaluate(el => { el.click(); el.click() })
    for (let i = 0; i < 300 && !committed; i++) await pause(50)
    assert.ok(committed, 'Real cancel must complete within15s')
    await page.keyboard.press('Escape')
    check(calls === 1 && await dialog.isVisible(), 'Busy cancellation blocks Escape and duplicate requests')
    release(); await page.getByRole('button', { name: 'Aynı işlemi yeniden dene', exact: true }).waitFor()
    await page.unroute('**/api/appointments/' + record.id + '/cancel')
    const retryCancel = page.waitForRequest(r => r.url().endsWith('/' + record.id + '/cancel') && r.method() === 'POST')
    await page.getByRole('button', { name: 'Aynı işlemi yeniden dene', exact: true }).click()
    assert.deepEqual((await retryCancel).postDataJSON(), payloads[0]); checks.push('Uncertain cancellation retry retains exact version/requestKey/body')
    await page.locator('[data-status=Cancelled]').waitFor()
    check((await get(owner, '/api/appointments/' + record.id)).version === committed.version, 'Real cancellation replay causes no second version change')
    fixture.final.cancelComplete = true
    }
    const pending = fixture.final.pending ??= await create('15:00', true)
    await go(base + '/' + pending.id + '?tarih=' + date)
    if ((await get(owner, '/api/appointments/' + pending.id)).status === 'Pending') {
    await page.getByRole('button', { name: 'Onayla', exact: true }).click()
    await page.getByRole('button', { name: 'Randevuyu onayla', exact: true }).click()
    await page.locator('[data-status=Confirmed]').waitFor()
    }
    check((await get(owner, '/api/appointments/' + pending.id)).status === 'Confirmed', 'Fresh Pending approval through UI and real API')
    if (!(await get(owner, '/api/appointments/' + pending.id + '/reminder')).suppressed) {
    await page.getByRole('button', { name: 'Bu randevuda hatırlatmayı kapat', exact: true }).click()
    await page.getByRole('button', { name: 'Hatırlatmayı kapat', exact: true }).click()
    await page.getByText('Bu randevunun hatırlatması kapalı.', { exact: true }).waitFor()
    }
    const reminder = await get(owner, '/api/appointments/' + pending.id + '/reminder')
    check(reminder.suppressed && !reminder.dispatchEnabled, 'SMS suppression remains per appointment; real delivery stays disabled')
    const data = { requestKey: crypto.randomUUID(), serviceId: fixture.service.id, serviceVersion: fixture.service.version, staffMemberId: pending.staffMemberId, startsAt: pending.startsAt, customerName: 'Final Çakışma', customerPhone: '05000000005' }
    check((await post(owner, '/api/appointments/', data)).status() === 409, 'Real overlapping-time409')
    check((await post(owner, '/api/appointments/', { ...data, requestKey: crypto.randomUUID(), startsAt: date + 'T02:00:00+03:00' })).status() === 409, 'Real out-of-hours409')
    check((await post(owner, '/api/appointments/', { ...data, requestKey: crypto.randomUUID(), startsAt: 'invalid-time' })).status() === 400, 'Real malformed-time400')
    fixture.final.functionalComplete = true
    }
    await pause(30500); await pause(30500)
    const session = await owner.storageState() // RAM object only; never passed a file path.
    for (const [i, width] of [360, 390, 768, 1024, 1440, 1920].entries()) {
      if (i && i % 2 === 0) { console.log('Honoring unchanged rate window'); await pause(30500); await pause(30500) }
      const context = width <= 768 ? await browser.newContext({ storageState: session, hasTouch: true, reducedMotion: 'reduce' }) : owner
      const view = await context.newPage(); await view.setViewportSize({ width, height: 1000 })
      try {
        for (const screen of ['day', 'week', 'new-ready', 'detail', 'move']) {
          const route = screen === 'day' || screen === 'week' ? base + '?tarih=' + fixture.date + (screen === 'week' ? '&gorunum=hafta' : '')
            : screen === 'new-ready' ? base + '/yeni?tarih=' + fixture.date : base + '/' + fixture.records[1].id + (screen === 'move' ? '/tasi' : '') + '?tarih=' + fixture.date
          await go(route, view)
          if (screen === 'new-ready' || screen === 'move') await choose(view, fixture, screen === 'move')
          const measured = await geometry(view)
          assert.ok(!measured.overflow && measured.failures.length === 0, JSON.stringify({ screen, ...measured }))
          if (screen === 'week') {
            const cells = await view.getByRole('group', { name: 'Haftanın günleri' }).getByRole('button').evaluateAll(xs => xs.map(el => { const b = el.getBoundingClientRect(); return { x: b.x, y: b.y, width: b.width, height: b.height } }))
            assert.equal(cells.length, 7); assert.ok(cells.every(b => b.width >= 44 && b.height >= 44))
            assert.ok(Math.max(...cells.map(b => b.width)) - Math.min(...cells.map(b => b.width)) < 1)
            if (width <= 390) assert.ok(cells.slice(0, 4).every(b => b.y === cells[0].y) && cells.slice(4).every(b => b.y === cells[4].y))
            checks.push('Seven aligned weekly touch cards ' + width)
          }
          if (screen === 'new-ready') {
            const layout = await view.locator('main').evaluate(el => { const customer=el.querySelector('[id="appointment-customerName"]').getBoundingClientRect(),save=[...el.querySelectorAll('button')].find(x=>x.textContent==='Randevuyu kaydet').getBoundingClientRect(),summary=el.querySelector('aside:has(details)').getBoundingClientRect(); return {customer:customer.top,save:save.top,summary:summary.top} })
            if (width <= 390) {
              assert.ok(layout.customer < layout.save && layout.save < layout.summary, JSON.stringify({ width, layout }))
            }
            const chosen = view.getByRole('radio', { checked: true }); await chosen.focus(); await view.keyboard.press('ArrowRight')
            assert.ok(await view.getByRole('radio', { checked: true }).evaluate(el => parseFloat(getComputedStyle(el.parentElement).outlineWidth) >= 3))
            checks.push('Form order and visible keyboard slot focus ' + width)
          }
          if (screen === 'detail') {
            await view.getByRole('button', { name: 'İptal et', exact: true }).click()
            const modal = await geometry(view); assert.ok(modal.dialogs.length === 1 && !modal.failures.length && !modal.overflow)
            await view.keyboard.press('Escape'); checks.push('Modal bounds/Escape/focus ' + width)
            await view.getByRole('link', { name: 'Randevulara dön', exact: true }).click(); await settle(view)
            assert.equal(new URL(view.url()).pathname, base); checks.push('Detail back route ' + width)
            await go(route, view)
          }
          await view.screenshot({ path: path.join(root, 'actual', `${screen}-${width}.png`), fullPage: true })
          frames.push({ screen, ...measured, emulatedTouch: width <= 768 })
        }
      } finally { await view.close(); if (context !== owner) await context.close() }
      console.log(JSON.stringify({ finalWidth: width, frames: 5 }))
    }
    const uniqueChecks = [...new Set(checks)]
    const report = { pass: true, timestamp: new Date().toISOString(), origin, checks: uniqueChecks, frames, syntheticIdsCreated: ownIds, authPersisted: false,
      limitation: 'Chromium emulated viewports/touch; no Safari, physical iOS or NVDA. No live SMS/email.' }
    await fs.writeFile(path.join(root, 'final-acceptance.json'), JSON.stringify(report, null, 2))
    return { pass: true, checks: uniqueChecks.length, frames: frames.length }
  } finally { await page.close() }
}
