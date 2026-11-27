const mtDocker = require('./mt-docker.cjs')
// This suite only writes synthetic data to the separately provisioned 9099 fixture.
const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const path = require('node:path')
const crypto = require('node:crypto')
const out = path.resolve('docs/ui-redesign/previews/appointments-phase3')
const widths = [360, 390, 768, 1024, 1440, 1920]
const base = '/yonetim/randevular'
const pause = ms => new Promise(resolve => setTimeout(resolve, ms))

async function settle(page) {
  await page.waitForLoadState('networkidle')
  await page.evaluate(() => document.fonts.ready)
}
async function navigate(page, url) {
  await page.goto(url)
  await settle(page)
  await page.locator('h1').waitFor()
}
async function choose(page, fixture, moving = false) {
  if (!moving) await page.getByLabel('Hizmet', { exact: true }).selectOption(fixture.service.id)
  const worker = page.getByLabel('Çalışan', { exact: true })
  if (await worker.inputValue() !== fixture.members[0].id) await worker.selectOption(fixture.members[0].id)
  await page.getByRole('radio').first().waitFor()
  await page.getByRole('radio').first().check()
  if (!moving) {
    await page.getByLabel('Ad soyad', { exact: true }).fill('Ayşe Yıldız')
    await page.getByLabel('Telefon', { exact: true }).fill('05000000002')
  }
  await settle(page)
}
async function geometry(page) {
  return page.evaluate(() => {
    const visible = el => !!el.getClientRects().length && getComputedStyle(el).visibility !== 'hidden'
    const main = document.querySelector('main')
    const controls = [...main.querySelectorAll('button,a[data-navigation],input,select,summary')].filter(visible)
    const failures = []
    const box = el => el.getBoundingClientRect()
    const openModal = document.querySelector('dialog[open]')
    const luminance = c => c.slice(0, 3).map(v => { v /= 255; return v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4 }).reduce((s, v, i) => s + v * [.2126, .7152, .0722][i], 0)
    const rgb = value => value.match(/[\d.]+/g).map(Number)
    function background(el) {
      if (!el) return [255, 255, 255]
      const c = rgb(getComputedStyle(el).backgroundColor), alpha = c[3] ?? 1
      return alpha === 1 ? c : c.slice(0, 3).map((v, i) => v * alpha + background(el.parentElement)[i] * (1 - alpha))
    }
    let textNodes = 0, minContrast = Infinity
    const walker = document.createTreeWalker(main, NodeFilter.SHOW_TEXT)
    while (walker.nextNode()) {
      const node = walker.currentNode, el = node.parentElement
      if (!node.textContent.trim() || !visible(el) || el.closest('option,button:disabled,fieldset:disabled,[aria-disabled=true]') || openModal && !openModal.contains(el)) continue
      const b = box(el), css = getComputedStyle(el)
      if (b.width <= 1 || b.height <= 1 || Number(css.opacity) < 1) continue
      const foreground = rgb(css.color), bg = background(el), a = luminance(foreground), c = luminance(bg)
      const ratio = (Math.max(a, c) + .05) / (Math.min(a, c) + .05)
      const threshold = parseFloat(css.fontSize) >= 24 || parseFloat(css.fontSize) >= 18.667 && Number(css.fontWeight) >= 700 ? 3 : 4.5
      textNodes++; minContrast = Math.min(minContrast, ratio)
      if (ratio + .01 < threshold) failures.push({ kind: 'contrast', text: node.textContent.trim().slice(0, 40), ratio, threshold })
    }
    for (const el of controls) {
      if (openModal && !openModal.contains(el)) continue
      // A native radio's associated label is its complete clickable touch target.
      const b = box(el.matches('input[type=radio]') ? el.closest('label') : el), name = el.getAttribute('aria-label') || el.closest('label')?.textContent.trim() || el.textContent.trim().slice(0, 60) || el.id
      if (b.left < -1 || b.right > innerWidth + 1) failures.push({ kind: 'outside', name, left: b.left, right: b.right })
      if (innerWidth <= 390 && (b.height < 43.5 || b.width < 43.5)) failures.push({ kind: 'touch', name, width: b.width, height: b.height })
    }
    const dialogs = [...document.querySelectorAll('dialog[open]')].map(el => {
      const b = box(el)
      return { left: b.left, right: b.right, top: b.top, bottom: b.bottom, focusInside: el.contains(document.activeElement) }
    })
    for (const b of dialogs) if (b.left < 0 || b.right > innerWidth || b.top < 0 || b.bottom > innerHeight || !b.focusInside) failures.push({ kind: 'dialog', ...b })
    // Adjacent grid controls must not cover one another; shared wrappers/radio labels are excluded.
    for (const fieldset of main.querySelectorAll('fieldset')) {
      const fields = [...fieldset.querySelectorAll('input:not([type=radio]),select')].filter(visible)
      for (let i = 0; i < fields.length; i++) for (let j = i + 1; j < fields.length; j++) {
        const a = box(fields[i]), b = box(fields[j])
        if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 1) failures.push({ kind: 'overlap', ids: [fields[i].id, fields[j].id] })
      }
    }
    return { width: innerWidth, scrollWidth: document.documentElement.scrollWidth, overflow: document.documentElement.scrollWidth > innerWidth + 1,
      failures, dialogs, headingFont: getComputedStyle(main.querySelector('h1')).fontFamily,
      bodyFont: getComputedStyle(main).fontFamily, controls: controls.length, textNodes, minContrast }
  })
}
async function shot(page, name, width, report, fullPage = true) {
  await settle(page)
  const measured = await geometry(page)
  await page.screenshot({ path: path.join(out, 'actual', `${name}-${width}.png`), fullPage })
  report.push({ screen: name, ...measured })
}
async function capture(state, selectedWidths, targets) {
  const { owner, fixture, origin, browser } = state
  await fs.mkdir(path.join(out, 'actual'), { recursive: true })
  await fs.mkdir(path.join(out, 'target'), { recursive: true })
  const report = [], page = await owner.newPage()
  const reference = targets ? await browser.newPage({ reducedMotion: 'reduce' }) : null
  let visits = 0
  try {
    for (const width of selectedWidths) {
      await page.setViewportSize({ width, height: 1000 })
      const search = '?tarih=' + fixture.date
      for (const screen of ['day', 'week', 'new', 'new-ready', 'detail', 'move']) {
        if (visits && visits % 8 === 0) { console.log('Waiting for unchanged API rate-limit window'); await pause(30500); await pause(30500) }
        const record = fixture.records[1]
        const route = screen === 'day' ? base + search : screen === 'week' ? base + search + '&gorunum=hafta'
          : screen.startsWith('new') ? base + '/yeni' + search : base + '/' + record.id + (screen === 'move' ? '/tasi' : '') + search
        await navigate(page, origin + route)
        if (screen === 'new-ready' || screen === 'move') await choose(page, fixture, screen === 'move')
        await shot(page, screen, width, report)
        visits++
      }
      if (reference) {
        await reference.setViewportSize({ width, height: 1000 })
        for (const screen of ['day', 'week', 'appointment-new']) {
          await reference.goto('http://127.0.0.1:6184/docs/ui-redesign/previews/v2-overhaul/index.html?screen=' + screen)
          await reference.addStyleTag({ content: '.review-bar{display:none!important}' })
          await settle(reference)
          await reference.screenshot({ path: path.join(out, 'target', `${screen}-${width}.png`), fullPage: true })
        }
      }
      console.log(JSON.stringify({ captured: width, screens: 6, defects: report.filter(r => r.width === width && (r.overflow || r.failures.length)).length }))
    }
  } finally { await page.close(); await reference?.close() }
  await fs.writeFile(path.join(out, targets ? 'visual-report.json' : 'inspection.json'), JSON.stringify({ timestamp: new Date().toISOString(), origin, widths: selectedWidths, results: report }, null, 2))
  return { captured: report.length, defects: report.filter(r => r.overflow || r.failures.length) }
}

async function regression(state) {
  const { owner, fixture, origin, post, get, browser } = state
  const checks = [], page = await owner.newPage()
  const expect = (condition, name) => { assert.ok(condition, name); checks.push(name) }
  try {
    await page.setViewportSize({ width: 390, height: 1000 })
    await navigate(page, origin + base + '?tarih=' + fixture.date)
    expect(await page.getByRole('link', { name: /randevusunun ayrıntıları/ }).count() >= 5, 'Real list shows synthetic customers')
    await page.getByLabel('Çalışan', { exact: true }).selectOption(fixture.members[0].id)
    await settle(page)
    expect(new URL(page.url()).searchParams.get('calisan') === fixture.members[0].id, 'Worker filter preserved in URL')
    expect(await page.getByRole('link', { name: /Mehmet Arslan.*ayrıntıları/ }).count() === 0, 'Worker filter uses server result')
    await page.reload(); await settle(page)
    expect(await page.getByLabel('Çalışan', { exact: true }).inputValue() === fixture.members[0].id, 'Filter survives reload')
    await page.getByRole('link', { name: 'Haftalık', exact: true }).click(); await settle(page)
    expect(new URL(page.url()).searchParams.get('gorunum') === 'hafta', 'Weekly view URL')
    const days = page.getByRole('group', { name: 'Haftanın günleri' }).getByRole('button')
    await days.first().waitFor()
    expect(await days.count() === 7 && (await days.evaluateAll(xs => xs.map(x => x.getAttribute('aria-label')))).every(x => /, \d+ randevu$/.test(x)), 'Seven real day-count selectors')
    await navigate(page, origin + base + '/yeni?tarih=' + fixture.date)
    await choose(page, fixture)
    const summary = page.locator('aside details')
    expect(!(await summary.getAttribute('open')), 'Secondary summary collapsed on mobile')
    await summary.locator('summary').click()
    expect((await summary.innerText()).includes('Saç kesimi'), 'Summary contains actual selection')
    const selected = page.getByRole('radio', { checked: true })
    const slotColor = await selected.evaluate(el => { const c = getComputedStyle(el.parentElement); return { color: c.color, background: c.backgroundColor } })
    expect(slotColor.color !== slotColor.background, 'Selected time remains readable')
    await page.getByLabel('Ad soyad', { exact: true }).fill('A')
    await page.getByRole('button', { name: 'Randevuyu kaydet', exact: true }).click()
    expect(await page.getByText('Ad 2–100 karakter olmalı.').isVisible(), 'Client validation preserves draft')
    await page.getByLabel('Ad soyad', { exact: true }).fill('Yeni Sentetik Müşteri')
    await page.getByLabel('Telefon', { exact: true }).fill('invalid')
    let response = page.waitForResponse(r => r.url().endsWith('/api/appointments/') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Randevuyu kaydet', exact: true }).click()
    expect((await response).status() === 400, 'Real backend phone validation400')
    expect(await page.getByLabel('Ad soyad', { exact: true }).inputValue() === 'Yeni Sentetik Müşteri', 'Server validation preserves customer')
    await shot(page, 'validation', 390, [])
    await page.getByLabel('Telefon', { exact: true }).fill('05000000003')
    response = page.waitForResponse(r => r.url().endsWith('/api/appointments/') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Randevuyu kaydet', exact: true }).click()
    const createdResponse = await response
    expect(createdResponse.status() === 201, 'Real UI create201')
    const created = await createdResponse.json(); fixture.created = created
    await page.getByRole('link', { name: /Yeni Sentetik Müşteri.*randevusunun ayrıntıları/ }).first().waitFor()
    expect((await page.locator('main').innerText()).includes('Yeni Sentetik Müşteri'), 'Saved list contains created customer')
    await navigate(page, origin + base + '/' + created.id + '/tasi?tarih=' + fixture.date)
    await choose(page, fixture, true)
    response = page.waitForResponse(r => r.url().endsWith('/move') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Yeni zamanı kaydet', exact: true }).click()
    expect((await response).status() === 200, 'Real UI move200')
    await settle(page)
    await navigate(page, origin + base + '/' + created.id + '?tarih=' + fixture.date)
    const cancel = page.getByRole('button', { name: 'İptal et', exact: true })
    await cancel.focus()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog', { name: 'Randevu durum onayı' })
    const dismiss = dialog.getByRole('button', { name: 'Vazgeç', exact: true })
    const confirm = dialog.getByRole('button', { name: 'Randevuyu iptal et', exact: true })
    expect(await dialog.isVisible(), 'Native destructive confirmation opens')
    expect(await dismiss.evaluate(el => el === document.activeElement), 'Cancellation starts on safe action')
    await page.keyboard.press('Tab')
    expect(await confirm.evaluate(el => el === document.activeElement), 'Tab wraps to confirmation')
    await page.keyboard.press('Shift+Tab')
    expect(await dismiss.evaluate(el => el === document.activeElement), 'Reverse Tab wraps to safe action')
    await shot(page, 'confirmation', 390, [], false)
    await page.keyboard.press('Space')
    expect(await dialog.count() === 0 && await cancel.evaluate(el => el === document.activeElement), 'Space dismisses and restores trigger focus')
    await page.keyboard.press('Space')
    await page.keyboard.press('Escape')
    expect(await dialog.count() === 0, 'Escape cancels without mutation')
    expect(await cancel.evaluate(el => el === document.activeElement), 'Modal restores opener focus')
    await page.keyboard.press('Enter')
    await page.keyboard.press('Tab')
    response = page.waitForResponse(r => r.url().endsWith('/cancel') && r.request().method() === 'POST')
    await page.keyboard.press('Enter')
    expect((await response).status() === 200, 'Real UI cancel200')
    await page.getByText('İptal edildi', { exact: true }).waitFor()
    expect(await page.getByText('İptal edildi', { exact: true }).isVisible(), 'Cancelled semantic badge')
    expect(await page.getByRole('link', { name: 'Randevuyu taşı', exact: true }).count() === 0, 'Cancelled record immutable in UI')
    const guest = await browser.newContext()
    expect((await guest.request.get(origin + '/api/appointments/?date=' + fixture.date)).status() === 401, 'Real unauthenticated401')
    expect((await post(guest, '/api/auth/login', { email: 'staff@example.test', password: 'Synthetic!Staff123' })).status() === 204, 'Synthetic Staff login')
    expect((await guest.request.get(origin + '/api/appointments/?date=' + fixture.date)).status() === 403, 'Real Staff403 list')
    expect((await post(guest, '/api/appointments/' + created.id + '/cancel', { version: created.version, requestKey: crypto.randomUUID() })).status() === 403, 'Real Staff403 write')
    await guest.close()
    expect((await owner.request.post(origin + '/api/appointments/', { data: {} })).status() === 400, 'Real CSRF rejection400')
    await fs.writeFile(path.join(out, 'regression-report.json'), JSON.stringify({ timestamp: new Date().toISOString(), origin, checks }, null, 2))
    return { passed: checks.length, checks }
  } catch (error) {
    await page.screenshot({ path: path.join(out, 'regression-failure.png'), fullPage: true })
    console.error((await page.locator('main').innerText()).slice(0, 1600))
    throw error
  } finally { await page.close() }
}

async function extended(state) {
  const { owner, fixture, origin, post, get } = state
  fixture.extended ??= { checks: [] }
  const checks = fixture.extended.checks, shots = [], page = await owner.newPage()
  const expect = (condition, name) => { assert.ok(condition, name); checks.push(name) }
  const day = offset => new Date(Date.parse(fixture.date + 'T12:00:00Z') + offset * 86400000).toISOString().slice(0, 10)
  async function create(date, time, name, member = fixture.members[0], pending = false, service = fixture.service) {
    const r = await post(owner, '/api/appointments/' + (pending ? 'pending' : ''), { requestKey: crypto.randomUUID(), serviceId: service.id, serviceVersion: service.version,
      staffMemberId: member.id, startsAt: date + 'T' + time + ':00+03:00', customerName: name, customerPhone: '05000000004' })
    assert.equal(r.status(), 201, 'Synthetic preparation via unchanged real API')
    return r.json()
  }
  try {
    // Stable preparation IDs stay in this process only so a failed assertion can be retried without resetting data.
    if (!fixture.long) {
      const r = await post(owner, '/api/services/', { id: crypto.randomUUID(), name: ('Uzun hizmet adı · ayrıntılı saç ve sakal bakımı ').repeat(3).slice(0, 100), durationMinutes: 25, price: '999999.99' })
      assert.equal(r.status(), 201); const service = await r.json()
      const member = await get(owner, '/api/staff-members/' + fixture.members[0].id)
      assert.equal((await post(owner, '/api/staff-members/' + member.id + '/services', { version: member.version,
        services: [{ id: service.id, version: service.version }, { id: fixture.service.id, version: fixture.service.version }] })).status(), 200)
      fixture.long = await create(day(1), '09:00', 'İpek' + 'Ç'.repeat(96), fixture.members[0], false, service)
    }
    fixture.many ??= []
    while (fixture.many.length < 25) {
      const i = fixture.many.length, minutes = 9 * 60 + Math.floor(i / 2) * 30
      fixture.many.push(await create(day(2), String(Math.floor(minutes / 60)).padStart(2, '0') + ':' + String(minutes % 60).padStart(2, '0'), 'Sayfalı müşteri ' + String(i + 1).padStart(2, '0'), fixture.members[i % 2]))
    }
    console.log('25 real records prepared; honoring unchanged appointments rate window')
    await pause(30500); await pause(30500)
    const pending = fixture.extended.pending ??= await create(day(3), '09:00', 'Onay Sentetik', fixture.members[0], true)
    await page.setViewportSize({ width: 390, height: 1000 })
    await navigate(page, origin + base + '/' + pending.id + '?tarih=' + day(3))
    if ((await get(owner, '/api/appointments/' + pending.id)).status === 'Pending') {
    await page.getByRole('button', { name: 'Onayla', exact: true }).click()
    let dialog = page.getByRole('dialog', { name: 'Randevu durum onayı' })
    // Chrome may focus its own toolbar (document.body); no background app control may receive focus.
    for (let i = 0; i < 4; i++) { await page.keyboard.press('Tab'); expect(await dialog.evaluate(el => el.contains(document.activeElement) || document.activeElement === document.body), 'Native dialog background inert on Tab ' + i) }
    await dialog.getByRole('button', { name: 'Randevuyu onayla', exact: true }).focus()
    await page.locator('h1').focus()
    expect(await dialog.evaluate(el => el.contains(document.activeElement)), 'Background heading cannot steal modal focus')
    let release, calls = 0, committed
    const gate = new Promise(resolve => { release = resolve })
    await page.route('**/api/appointments/*/confirm', async route => {
      calls++; const response = await route.fetch(); assert.equal(response.status(), 200); committed = await response.json(); await gate; await route.fulfill({ response })
    })
    await dialog.getByRole('button', { name: 'Randevuyu onayla', exact: true }).evaluate(el => { el.click(); el.click() })
    for (let i = 0; i < 300 && !committed; i++) await pause(50)
    assert.ok(committed, 'Held real status response must arrive within15 seconds')
    await page.keyboard.press('Escape')
    expect(await dialog.isVisible() && calls === 1, 'Busy status confirmation resists Escape and double submit')
    await shot(page, 'status-pending', 390, shots, false)
    release(); await page.getByText('Onaylı', { exact: true }).waitFor(); await page.unroute('**/api/appointments/*/confirm')
    }
    expect((await get(owner, '/api/appointments/' + pending.id)).status === 'Confirmed', 'Real Pending confirm200')
    expect((await post(owner, '/api/appointments/' + pending.id + '/cancel', { version: pending.version, requestKey: crypto.randomUUID() })).status() === 409, 'Real stale version409')
    const collision = await post(owner, '/api/appointments/', { requestKey: crypto.randomUUID(), serviceId: fixture.service.id, serviceVersion: fixture.service.version,
      staffMemberId: pending.staffMemberId, startsAt: pending.startsAt, customerName: 'Çakışan Sentetik', customerPhone: '05000000004' })
    expect(collision.status() === 409, 'Real conflicting appointment409')
    const past = fixture.extended.past ??= [await create(day(3), '10:00', 'Tamamlanan Sentetik'), await create(day(3), '11:00', 'Gelmeyen Sentetik')]
    // Existing schema; only these two newly created synthetic IDs are moved into the past for real status-API acceptance.
    const compose = '.local/appointments-v2/compose.yaml'
    assert.match(await fs.readFile(compose, 'utf8'), /^name: firma-randevu-mt-appointments-v2-test/)
    const ids = past.map(x => { assert.match(x.id, /^[0-9a-f-]{36}$/); return "'" + x.id + "'" }).join(',')
    const sql = `UPDATE "AppointmentTimeBlocks" SET "StartsAt"="StartsAt"-INTERVAL '7 days',"EndsAt"="EndsAt"-INTERVAL '7 days',"OccupiedStartsAt"="OccupiedStartsAt"-INTERVAL '7 days',"OccupiedEndsAt"="OccupiedEndsAt"-INTERVAL '7 days' WHERE "AppointmentId" IN (${ids}) RETURNING "AppointmentId";`
    if (!fixture.extended.pastSeeded) {
      const result = require('node:child_process').mtDocker(['compose', '-p', 'firma-randevu-mt-appointments-v2-test', '-f', compose, 'exec', '-T', 'db', 'psql', '-U', 'postgres', '-d', 'auth_design', '-v', 'ON_ERROR_STOP=1', '-At'], { input: sql, encoding: 'utf8' })
      expect(past.every(x => result.includes(x.id)), 'Two isolated synthetic past fixtures only; no schema or existing business data change')
      fixture.extended.pastSeeded = true
    }
    for (const [i, label, confirmation, status] of [[0, 'Tamamlandı', 'Tamamlandı olarak kaydet', 'Completed'], [1, 'Gelmedi', 'Gelmedi olarak kaydet', 'NoShow']]) {
      await navigate(page, origin + base + '/' + past[i].id)
      if ((await get(owner, '/api/appointments/' + past[i].id)).status === 'Confirmed') {
      await page.getByRole('button', { name: label, exact: true }).click()
      await page.getByRole('button', { name: confirmation, exact: true }).click()
      await page.locator('[data-status="' + status + '"]').waitFor()
      }
      expect((await get(owner, '/api/appointments/' + past[i].id)).status === status, 'Real UI status ' + status)
    }
    await navigate(page, origin + base + '/' + fixture.records[2].id)
    if (!(await get(owner, '/api/appointments/' + fixture.records[2].id + '/reminder')).suppressed) {
    await page.getByRole('button', { name: 'Bu randevuda hatırlatmayı kapat', exact: true }).click()
    await page.getByRole('button', { name: 'Hatırlatmayı kapat', exact: true }).click()
    await page.getByText('Bu randevunun hatırlatması kapalı.', { exact: true }).waitFor()
    }
    const reminder = await get(owner, '/api/appointments/' + fixture.records[2].id + '/reminder')
    expect(reminder.suppressed && !reminder.dispatchEnabled, 'Real reminder suppression; delivery remains disabled')
    await navigate(page, origin + base + '?tarih=' + day(2))
    const next = page.getByRole('button', { name: 'Sonraki sayfa', exact: true })
    await next.click(); await page.getByText('25 kayıttan 21–25', { exact: true }).waitFor()
    expect(new URL(page.url()).searchParams.get('sayfa') === '2', 'Real server pagination second page')
    await page.getByLabel('Çalışan', { exact: true }).selectOption(fixture.members[0].id)
    await page.getByText('13 kayıttan 1–13', { exact: true }).waitFor()
    expect(new URL(page.url()).searchParams.get('sayfa') !== '2', 'Worker filter resets page instead of misleading empty list')
    await navigate(page, origin + base + '?tarih=' + fixture.date)
    await page.getByRole('button', { name: "Excel'e aktar", exact: true }).click()
    const download = page.waitForEvent('download')
    await page.getByRole('button', { name: "Excel'i indir", exact: true }).click()
    const file = await download
    expect(file.suggestedFilename().endsWith('.xlsx') && !(await file.failure()), 'Real XLSX export download')
    await pause(30500); await pause(30500)
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 })
      for (const [name, route] of [['empty', base + '?tarih=' + day(5)], ['many', base + '?tarih=' + day(2)], ['long', base + '?tarih=' + day(1)], ['large-price', base + '/' + fixture.long.id]]) {
        await navigate(page, origin + route); await shot(page, name, width, shots)
      }
      await page.route('**/api/appointments/?*', route => route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"title":"Synthetic read failure"}' }))
      await navigate(page, origin + base + '?tarih=' + fixture.date)
      await page.getByRole('alert').waitFor(); await shot(page, 'error', width, shots)
      expect(await page.getByText('Günün ajandası boş', { exact: true }).count() === 0, 'Read error is not empty ' + width)
      await page.unroute('**/api/appointments/?*')
      let finish
      const held = new Promise(resolve => { finish = resolve })
      await page.route('**/api/appointments/?*', async route => { await held; await route.continue() })
      await page.goto(origin + base + '?tarih=' + fixture.date)
      await page.getByText('Randevular yükleniyor…', { exact: true }).waitFor()
      await page.evaluate(() => document.fonts.ready)
      const measured = await geometry(page)
      await page.screenshot({ path: path.join(out, 'actual', `loading-${width}.png`), fullPage: true })
      shots.push({ screen: 'loading', ...measured }); finish(); await settle(page); await page.unroute('**/api/appointments/?*')
      console.log(JSON.stringify({ extraWidth: width, screens: 6 }))
      await pause(30500); await pause(30500)
    }
    const uniqueChecks = [...new Set(checks)]
    await fs.writeFile(path.join(out, 'extended-report.json'), JSON.stringify({ timestamp: new Date().toISOString(), checks: uniqueChecks, results: shots,
      injected: ['error503', 'loading-held-read'], pastFixtureIds: past.map(x => x.id) }, null, 2))
    return { passed: uniqueChecks.length, images: shots.length, defects: shots.filter(r => r.overflow || r.failures.length) }
  } catch (error) {
    await page.screenshot({ path: path.join(out, 'extended-failure.png'), fullPage: true })
    console.error((await page.locator('main').innerText()).slice(0, 1600)); throw error
  } finally { await page.close() }
}

async function accessibility(state) {
  const { owner, fixture, origin } = state, page = await owner.newPage()
  try {
    await page.setViewportSize({ width: 390, height: 1000 })
    await navigate(page, origin + base + '/yeni?tarih=' + fixture.date)
    await choose(page, fixture)
    const measured = await geometry(page)
    assert.equal(measured.overflow, false); assert.deepEqual(measured.failures, [])
    assert.ok(measured.minContrast >= 4.5)
    const labels = await page.locator('main input:not([type=radio]),main select').evaluateAll(xs => xs.every(el => el.labels.length > 0))
    assert.ok(labels, 'Every form control has a real visible associated label')
    const selected = page.getByRole('radio', { checked: true }), old = await selected.inputValue()
    await selected.focus(); await page.keyboard.press('ArrowRight')
    const next = page.getByRole('radio', { checked: true })
    assert.notEqual(await next.inputValue(), old, 'Native keyboard time selection')
    const focus = await next.evaluate(el => { const css = getComputedStyle(el.parentElement); return { style: css.outlineStyle, width: parseFloat(css.outlineWidth) } })
    assert.ok(focus.style === 'solid' && focus.width >= 3, 'Selected radio has visible keyboard focus')
    await page.locator('aside summary').focus(); await page.keyboard.press('Enter')
    assert.notEqual(await page.locator('aside details').getAttribute('open'), null, 'Native disclosure keyboard access')
    const modals = []
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 })
      await navigate(page, origin + base + '/' + fixture.records[1].id + '?tarih=' + fixture.date)
      await page.getByRole('button', { name: 'İptal et', exact: true }).click()
      await shot(page, 'confirmation', width, modals, false)
      await page.keyboard.press('Escape')
    }
    assert.ok(modals.every(m => !m.overflow && m.failures.length === 0 && m.dialogs.length === 1))
    await fs.writeFile(path.join(out, 'accessibility-report.json'), JSON.stringify({ timestamp: new Date().toISOString(), measured, modals, labels, keyboardRadio: true, focus, keyboardSummary: true }, null, 2))
    return { passed: true, minContrast: measured.minContrast, sampledText: measured.textNodes, labels, focus, modalWidths: modals.map(m => m.width) }
  } finally { await page.close() }
}

async function refreshLists(state) {
  const { owner, origin, fixture } = state, page = await owner.newPage()
  const reports = ['visual-report', 'extended-report'].map(name => ({ name, data: require(path.join(out, name + '.json')) }))
  const day = offset => new Date(Date.parse(fixture.date + 'T12:00:00Z') + offset * 86400000).toISOString().slice(0, 10)
  try {
    for (const [i, width] of widths.entries()) {
      if (i === 3) { await pause(30500); await pause(30500) }
      await page.setViewportSize({ width, height: 1000 })
      for (const [screen, offset] of [['day', 0], ['week', 0], ['long', 1], ['many', 2]]) {
        await navigate(page, origin + base + '?tarih=' + day(offset) + (screen === 'week' ? '&gorunum=hafta' : ''))
        const rows = []; await shot(page, screen, width, rows)
        assert.ok(!rows[0].overflow && rows[0].failures.length === 0)
        if (screen === 'long') {
          const name = page.locator('main li strong[title]')
          const clipped = await name.evaluate(el => ({ height: el.getBoundingClientRect().height, line: parseFloat(getComputedStyle(el).lineHeight), title: el.title, text: el.textContent }))
          assert.ok(clipped.height <= clipped.line * 2 + 1 && clipped.title === fixture.long.customerName && clipped.text === fixture.long.customerName, 'Compact two-line preview retains full accessible name and detail link')
        }
        const report = reports.find(r => r.data.results.some(x => x.screen === screen))
        report.data.results = report.data.results.filter(x => x.screen !== screen || x.width !== width).concat(rows)
      }
      console.log(JSON.stringify({ refreshedLists: width }))
    }
    for (const report of reports) { report.data.listRefreshedAt = new Date().toISOString(); await fs.writeFile(path.join(out, report.name + '.json'), JSON.stringify(report.data, null, 2)) }
    return { passed: true, images: 24, fullNamePreserved: true }
  } finally { await page.close() }
}

module.exports.run = async (state, op) => {
  assert.equal(state.origin, 'http://127.0.0.1:6192', 'Only isolated Vite5192/API8099 fixture')
  if (op === 'inspect') return accessibility(state)
  if (op === 'visual') return state.fixture.long ? refreshLists(state) : capture(state, widths, true)
  if (op === 'capture') return extended(state)
  if (op === 'regression') return regression(state)
  throw Error('Unsupported operation')
}
module.exports.helpers = { geometry, choose, settle }

if (require.main === module) {
  const { chromium } = require('playwright')
  ;(async () => {
    const browser = await chromium.launch({ channel: 'chrome', headless: true })
    try {
      const state = await require('./appointments-v2-fixture.cjs')(browser)
      await module.exports.run({ ...state, browser }, 'visual')
      await module.exports.run({ ...state, browser }, 'regression')
      await module.exports.run({ ...state, browser }, 'capture')
      await module.exports.run({ ...state, browser }, 'inspect')
    } finally { await browser.close() }
  })().catch(error => { console.error(error); process.exitCode = 1 })
}
