// Run only with the authenticated synthetic fixture on Vite5193 / local API8100.
// Cookies and MFA material stay in the caller's browser memory.
const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const path = require('node:path')
const { settle } = require('./appointments-v2.cjs').helpers
const output = path.resolve('docs/ui-redesign/previews/business-phase4')
const widths = [360, 390, 768, 1024, 1440, 1920]
const screens = [
  ['profile', '/yonetim/isletme', '#business-name'],
  ['hours', '/yonetim/isletme/saatler', '#hours-0-OpensAt'],
  ['policy', '/yonetim/rezervasyon-ayarlari', '#policy-leadMinutes'],
]
async function write(name, data) { await fs.writeFile(path.join(output, name + '.json'), JSON.stringify(data, null, 2)) }
async function geometry(page) {
  return page.evaluate(() => {
    const main = document.querySelector('main'), failures = []
    const visible = el => !!el.getClientRects().length && getComputedStyle(el).visibility !== 'hidden'
    const controls = [...main.querySelectorAll('input,textarea,button,summary')].filter(visible)
    const mobile = innerWidth <= 768
    for (const el of controls) {
      const target = ['checkbox', 'radio'].includes(el.type) ? el.closest('label') : el
      const r = target.getBoundingClientRect()
      if (r.x < -1 || r.right > innerWidth + 1) failures.push('Outside page: ' + (el.id || el.textContent))
      if (mobile && (r.width < 43.9 || r.height < 43.9)) failures.push('Small touch target: ' + (el.id || el.name || el.textContent))
    }
    const times = [...main.querySelectorAll('input[type=time]')].filter(visible).map(el => { const r = el.getBoundingClientRect(); return { width: r.width, height: r.height } })
    if (times.some(r => r.width > 132 || r.width < 80)) failures.push('Time width outside compact range')
    if (new Set(times.map(r => Math.round(r.width))).size > 1) failures.push('Unequal time widths')
    const firstTime = main.querySelector('#hours-0-OpensAt'), firstDay = main.querySelector('fieldset strong')
    if (innerWidth >= 768 && firstTime && firstDay && !main.querySelector('[aria-invalid=true]')) {
      const a = firstTime.getBoundingClientRect(), b = firstDay.getBoundingClientRect()
      if (Math.abs((a.top + a.bottom) / 2 - (b.top + b.bottom) / 2) > 2) failures.push('Hours switched to stacked layout despite room for aligned rows')
    }
    for (const input of main.querySelectorAll('input[type=number]')) {
      const unit = input.closest('[data-ui-control]')?.nextElementSibling
      if (!unit) continue
      const a = input.getBoundingClientRect(), b = unit.getBoundingClientRect()
      if (a.width > 105 || Math.abs((a.top + a.bottom) / 2 - (b.top + b.bottom) / 2) > 2 || b.height > 30) failures.push('Number/unit alignment')
    }
    const headings = [...main.querySelectorAll('h1,h2')].filter(el => visible(el) && getComputedStyle(el).clipPath === 'none')
    for (const el of headings) if (el.scrollWidth > el.clientWidth + 1) failures.push('Clipped heading: ' + el.textContent)
    return { width: innerWidth, overflow: document.documentElement.scrollWidth > innerWidth + 1, failures, controls: controls.length, times, fonts: document.fonts.check('16px Onest') && document.fonts.check('20px "Bricolage Grotesque"') }
  })
}
async function checkGeometry(page) {
  const g = await geometry(page)
  assert.equal(g.overflow, false, JSON.stringify(g)); assert.deepEqual(g.failures, []); assert.equal(g.fonts, true)
  return g
}
async function visit(page, origin, screen) { await page.goto(origin + screen[1]); await page.locator(screen[2]).waitFor(); await settle(page) }
async function prepareVisualData(state) {
  const { owner } = state
  let profile = await state.get(owner, '/api/business-profile/')
  assert.equal((await state.post(owner, '/api/business-profile/', { ...profile, name: 'Atölye Bakım Salonu', phone: '+905000000001', email: 'iletisim@example.test', address: 'Örnek Mahallesi, Atölye Sokak No: 12\nMerkez / İstanbul' })).status(), 200)
  let hours = await state.get(owner, '/api/business-hours/')
  const sunday = hours.days.find(d => d.day === 6)
  if (!sunday.isClosed) assert.equal((await state.post(owner, '/api/business-hours/', { version: hours.version, days: hours.days.map(d => d.day === 6 ? { day: 6, isClosed: true, opensAt: null, closesAt: null } : d) })).status(), 200)
  const policy = await state.get(owner, '/api/booking-policy/')
  assert.equal((await state.post(owner, '/api/booking-policy/', { ...policy, leadMinutes: 60, horizonDays: 30, slotMinutes: 15, customerCancellationLeadMinutes: 120, requiresBusinessApproval: true })).status(), 200)
}
async function capture(state) {
  const { owner, origin } = state
  await prepareVisualData(state)
  for (const folder of ['actual', 'target']) await fs.mkdir(path.join(output, folder), { recursive: true })
  const frames = [], errors = [], page = await owner.newPage()
  page.on('pageerror', e => errors.push(e.message))
  try {
    for (const width of widths) {
      // Touch media query in addition to narrow viewport, without persisting credentials.
      const session = await page.context().newCDPSession(page)
      await session.send('Emulation.setTouchEmulationEnabled', { enabled: width <= 768, maxTouchPoints: 1 }); await session.detach()
      await page.setViewportSize({ width, height: 1000 })
      for (const screen of screens) {
        await visit(page, origin, screen)
        const g = await checkGeometry(page)
        await page.screenshot({ path: path.join(output, 'actual', `${screen[0]}-${width}.png`), fullPage: true })
        const actual = await page.locator('main').boundingBox()
        const targetPath = path.join(output, 'target-' + screen[0] + '.html').replaceAll('\\', '/')
        await page.goto(origin + '/@fs/' + targetPath); await settle(page)
        assert.equal(await page.locator('h1').count(), 1)
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1), false)
        if (screen[0] === 'hours') assert.ok(await page.locator('input[type=time]').first().evaluate(el => parseFloat(getComputedStyle(el).fontSize) >= 14))
        await page.screenshot({ path: path.join(output, 'target', `${screen[0]}-${width}.png`), fullPage: true })
        frames.push({ screen: screen[0], ...g, actualMain: actual, targetMain: await page.locator('main').boundingBox() })
      }
      console.log(JSON.stringify({ realApiVisual: width, screens: 3 }))
    }
    assert.deepEqual(errors, [])
    await write('visual-report', { pass: true, frontend: origin, api: 'http://127.0.0.1:8100', mode: 'Actual React routes and real isolated synthetic API; independent static target HTML', frames, errors, main8080Reads: 0, productionAccess: false, authPersisted: false })
    return { pass: true, realApiFrames: frames.length, targetFrames: frames.length }
  } finally { await page.close() }
}
async function regression(state) {
  const { owner, origin, get, post, browser, fixture } = state, results = [], page = await owner.newPage()
  const checked = name => results.push({ name, pass: true }), successScreens = new Set()
  async function save(button, endpoint) {
    const r = page.waitForResponse(r => r.url() === origin + endpoint && r.request().method() === 'POST')
    await page.getByRole('button', { name: button, exact: true }).click()
    const response = await r; assert.equal(response.status(), 200, await response.text()); await settle(page)
    await checkGeometry(page)
    if (!successScreens.has(endpoint)) {
      successScreens.add(endpoint)
      const screen = endpoint.includes('profile') ? 'profile' : endpoint.includes('hours') ? 'hours' : 'policy'
      const viewport = page.viewportSize()
      for (const width of widths) {
        await page.setViewportSize({ width, height: 1000 }); await checkGeometry(page)
        await page.screenshot({ path: path.join(output, 'states', `actual-${screen}-success-${width}.png`), fullPage: true })
      }
      await page.setViewportSize(viewport)
    }
    return response.json()
  }
  async function stateImages(name) {
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 }); await checkGeometry(page)
      await page.screenshot({ path: path.join(output, 'states', `actual-${name}-${width}.png`), fullPage: true })
    }
  }
  try {
    await visit(page, origin, screens[0])
    await page.locator('#business-name').fill('  Atölye Bakım Salonu  ')
    const saved = await save('Profili kaydet', '/api/business-profile/')
    assert.equal(saved.name, 'Atölye Bakım Salonu'); assert.equal((await get(owner, '/api/business-profile/')).name, saved.name)
    assert.equal(await page.locator('[aria-label="İşletme bilgilerinin özeti"]').getByText(saved.name, { exact: true }).count(), 1)
    checked('Profile real save, normalization, summary and GET consistency')
    await page.locator('#business-phone').fill('gecersiz')
    const invalid = page.waitForResponse(r => r.url().endsWith('/api/business-profile/') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Profili kaydet', exact: true }).click(); assert.equal((await invalid).status(), 400)
    await page.locator('#business-phone[aria-invalid=true]').waitFor(); assert.equal(await page.locator('#business-phone').evaluate(el => document.activeElement === el), true)
    await stateImages('profile-validation')
    assert.equal((await get(owner, '/api/business-profile/')).phone, saved.phone); checked('Invalid profile: server400, field error/focus, saved data unchanged')
    await page.reload(); await page.locator('#business-name').waitFor()
    await page.locator('#business-name').fill('Korunan taslak')
    const concurrent = await get(owner, '/api/business-profile/')
    assert.equal((await post(owner, '/api/business-profile/', { ...concurrent, address: concurrent.address + ' ' })).status(), 200)
    const conflict = page.waitForResponse(r => r.url().endsWith('/api/business-profile/') && r.request().method() === 'POST')
    await page.getByRole('button', { name: 'Profili kaydet', exact: true }).click(); assert.equal((await conflict).status(), 409)
    await page.getByRole('button', { name: 'Güncel bilgileri yükle', exact: true }).click()
    await stateImages('profile-confirmation')
    await page.getByRole('button', { name: 'Değişiklikleri koru', exact: true }).click(); assert.equal(await page.locator('#business-name').inputValue(), 'Korunan taslak')
    await page.getByRole('button', { name: 'Güncel bilgileri yükle', exact: true }).click(); await page.getByRole('button', { name: 'Değişiklikleri sil ve yükle', exact: true }).click(); await settle(page)
    assert.equal(await page.locator('#business-name').inputValue(), saved.name); checked('Profile409 draft locked, explicit discard and focus-safe keep')
    await visit(page, origin, screens[1])
    await page.locator('[data-field=day6Closed]').uncheck()
    assert.equal(await page.locator('#hours-6-OpensAt').inputValue(), '')
    await page.locator('#hours-6-OpensAt').fill('19:00'); await page.locator('#hours-6-ClosesAt').fill('09:00')
    await page.getByRole('button', { name: 'Haftayı kaydet', exact: true }).click(); await page.locator('#hours-6-ClosesAt[aria-invalid=true]').waitFor()
    assert.equal(await page.locator('#hours-6-ClosesAt').evaluate(el => el === document.activeElement), true)
    await stateImages('hours-validation')
    await page.locator('#hours-6-OpensAt').fill('09:00'); await page.locator('#hours-6-ClosesAt').fill('19:00')
    await save('Haftayı kaydet', '/api/business-hours/')
    assert.equal((await get(owner, '/api/business-hours/')).days[6].opensAt, '09:00'); checked('Closed→open requires explicit times; invalid order and real hours save/GET')
    const schedule = await get(owner, '/api/business-hours/')
    const bad = await post(owner, '/api/business-hours/', { version: schedule.version, days: schedule.days.map(d => d.day === 6 ? { ...d, opensAt: '23:00', closesAt: '01:00' } : d) })
    assert.equal(bad.status(), 400); checked('Backend rejects unsupported overnight interval')
    const weekday = (new Date(fixture.date + 'T12:00:00Z').getUTCDay() + 6) % 7
    const blocked = await post(owner, '/api/business-hours/', { version: schedule.version, days: schedule.days.map(d => d.day === weekday ? { ...d, isClosed: true, opensAt: null, closesAt: null } : d) })
    assert.equal(blocked.status(), 409); assert.equal((await blocked.json()).code, 'appointments_outside_hours'); checked('Hours cannot exclude existing synthetic appointments')
    await page.locator('[data-field=day6Closed]').check(); await save('Haftayı kaydet', '/api/business-hours/')
    assert.equal((await get(owner, '/api/business-hours/')).days[6].opensAt, null); checked('Open→closed removes time inputs and persists null times')
    await visit(page, origin, screens[2])
    await page.locator('#policy-slotMinutes').fill('0'); await page.getByRole('button', { name: 'Ayarları kaydet', exact: true }).click()
    await page.locator('#policy-slotMinutes[aria-invalid=true]').waitFor(); assert.equal(await page.locator('#policy-slotMinutes').evaluate(el => el === document.activeElement), true)
    await stateImages('policy-validation')
    await page.locator('#policy-slotMinutes').fill('20'); await page.locator('#policy-horizonDays').fill('45')
    const policy = await save('Ayarları kaydet', '/api/booking-policy/')
    assert.equal(policy.slotMinutes, 20); assert.equal((await get(owner, '/api/booking-policy/')).horizonDays, 45); checked('Policy client validation/focus and real save/reload')
    assert.equal((await post(owner, '/api/booking-policy/', { ...policy, leadMinutes: 43201 })).status(), 400)
    assert.equal((await post(owner, '/api/booking-policy/', { ...policy, leadMinutes: 1440, horizonDays: 1 })).status(), 400); checked('Backend numeric/cross-field limits unchanged')
    const availabilityPath = '/api/appointments/availability?serviceId=' + fixture.service.id + '&staffMemberId=' + fixture.members[0].id + '&date=' + fixture.date
    const available = await get(owner, availabilityPath)
    assert.ok(Array.isArray(available.startsAt) && available.startsAt.length > 0, 'Real future availability must contain slots')
    await page.locator('input[name=requiresBusinessApproval][value=false]').check(); await save('Ayarları kaydet', '/api/booking-policy/')
    assert.equal((await get(owner, '/api/booking-policy/')).requiresBusinessApproval, false)
    assert.deepEqual((await get(owner, availabilityPath)).startsAt, available.startsAt); checked('Real approval change and unchanged availability slots for non-time setting')
    const guest = await browser.newContext()
    for (const endpoint of ['/api/business-profile/', '/api/business-hours/', '/api/booking-policy/']) {
      assert.equal((await guest.request.get(origin + endpoint)).status(), 401)
      assert.equal((await post(guest, endpoint, {})).status(), 401)
    }
    await guest.close(); checked('Anonymous GET/POST401 on all3 endpoints')
    const staff = await browser.newContext()
    assert.equal((await post(staff, '/api/auth/login', { email: 'staff@example.test', password: 'Synthetic!Staff123' })).status(), 204)
    for (const endpoint of ['/api/business-profile/', '/api/business-hours/', '/api/booking-policy/']) {
      assert.equal((await staff.request.get(origin + endpoint)).status(), 403)
      assert.equal((await post(staff, endpoint, {})).status(), 403)
    }
    const restricted = await staff.newPage(); await restricted.goto(origin + '/yonetim/isletme/saatler'); await settle(restricted)
    assert.equal(await restricted.locator('#hours-0-OpensAt').count(), 0); await staff.close(); checked('Staff GET/POST403 and no owner editor rendered')
    await write('api-report', { pass: true, origin, backend: 'localhost8100 only', productionAccess: false, mainDataWrites: 0, results, authPersisted: false })
    return { pass: true, realApiChecks: results.length }
  } finally { await page.close() }
}
async function edgeCases(state) {
  const { owner, origin, get } = state, frames = [], page = await owner.newPage()
  const data = {
    profile: await get(owner, '/api/business-profile/'),
    hours: await get(owner, '/api/business-hours/'),
    policy: await get(owner, '/api/booking-policy/'),
  }
  const endpoints = { profile: '/api/business-profile/', hours: '/api/business-hours/', policy: '/api/booking-policy/' }
  await fs.mkdir(path.join(output, 'states'), { recursive: true })
  try {
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 })
      for (const screen of screens) {
        const [name] = screen, endpoint = endpoints[name]
        let mode = 'loading', release
        await page.route(origin + endpoint, async route => {
          if (route.request().method() !== 'GET') return route.continue()
          if (mode === 'loading') await new Promise(resolve => { release = resolve })
          if (mode === 'error') return route.fulfill({ status: 503, json: { title: 'Controlled test outage' } })
          const value = mode === 'empty' ? name === 'profile' ? { ...data.profile, name: '', phone: null, email: null, address: null } : { ...data.hours, isConfigured: false, days: [] } : data[name]
          return route.fulfill({ json: value })
        })
        await page.goto(origin + screen[1]); await page.getByRole('status').filter({ hasText: /yükleniyor/u }).waitFor()
        let g = await checkGeometry(page)
        if ([390, 1440].includes(width)) await page.screenshot({ path: path.join(output, 'states', `${name}-loading-${width}.png`), fullPage: true })
        frames.push({ screen: name, state: 'controlled loading', ...g })
        mode = 'error'; release(); await page.getByRole('alert').waitFor()
        g = await checkGeometry(page)
        if ([390, 1440].includes(width)) await page.screenshot({ path: path.join(output, 'states', `${name}-error-${width}.png`), fullPage: true })
        frames.push({ screen: name, state: 'controlled503', ...g })
        if (name !== 'policy') {
          mode = 'empty'; await page.reload(); await page.getByText(name === 'profile' ? 'İşletme profili henüz doldurulmadı.' : /Saatler henüz belirlenmedi/u).waitFor()
          g = await checkGeometry(page)
          if ([390, 1440].includes(width)) await page.screenshot({ path: path.join(output, 'states', `${name}-empty-${width}.png`), fullPage: true })
          frames.push({ screen: name, state: 'unconfigured browser fixture', ...g })
        }
        await page.unroute(origin + endpoint)
      }
      // Long content is synthetic and supplied by the browser, never saved over user data.
      await page.route(origin + endpoints.profile, route => route.fulfill({ json: { ...data.profile, name: 'Atölye ' + 'Uzun İşletme Adı '.repeat(8), address: ('Uzun Cadde ve Mahalle Açıklaması No: 123, İstanbul. ').repeat(10).slice(0, 500) } }))
      await visit(page, origin, screens[0]); await page.locator('#business-email').fill('cok.uzun.iletisim.hesabi@example.test')
      const g = await checkGeometry(page)
      if ([390, 1440].includes(width)) await page.screenshot({ path: path.join(output, 'states', `profile-long-${width}.png`), fullPage: true })
      frames.push({ screen: 'profile', state: 'long name/address/contact draft', ...g })
      await page.unroute(origin + endpoints.profile)
    }
    await write('edge-report', { pass: true, mode: 'Controlled browser responses for loading/503/unconfigured/long content; real React code, not real API failure evidence', frames })
    return { pass: true, edgeFrames: frames.length }
  } finally { await page.close() }
}
async function accessibility(state) {
  const { owner, origin } = state, page = await owner.newPage(), results = []
  try {
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 })
      for (const screen of screens) {
        await visit(page, origin, screen)
        await page.keyboard.press('Tab'); await page.locator(screen[2]).focus()
        const focus = await page.locator(screen[2]).evaluate(el => {
          const style = getComputedStyle(el.closest('[data-ui-control]') || el)
          return { visible: el.matches(':focus-visible'), width: style.outlineWidth, style: style.outlineStyle }
        })
        assert.ok(focus.visible && parseFloat(focus.width) >= 2 && focus.style !== 'none', JSON.stringify(focus))
        if (screen[0] === 'profile' || screen[0] === 'policy') {
          await page.keyboard.press('Tab')
          assert.equal(await page.evaluate(() => document.activeElement.id), screen[0] === 'profile' ? 'business-phone' : 'policy-horizonDays')
        }
        const failures = await page.evaluate(() => {
          const rgb = value => value.match(/[\d.]+/g)?.map(Number)
          const luminance = color => { const c = color.slice(0, 3).map(n => { n /= 255; return n <= .04045 ? n / 12.92 : ((n + .055) / 1.055) ** 2.4 }); return .2126 * c[0] + .7152 * c[1] + .0722 * c[2] }
          const failures = []
          for (const el of document.querySelectorAll('main h1,main h2,main p,main label,main dt,main dd,main button span,main summary')) {
            if (!el.getClientRects().length || el.closest('button:disabled') || getComputedStyle(el).clipPath !== 'none') continue
            const s = getComputedStyle(el), fg = rgb(s.color)
            let bg = null, ancestor = el
            while (ancestor) { const color = rgb(getComputedStyle(ancestor).backgroundColor); if (color?.[3] !== 0) { bg = color; break } ancestor = ancestor.parentElement }
            if (!fg || !bg) continue
            const a = luminance(fg), b = luminance(bg), ratio = (Math.max(a, b) + .05) / (Math.min(a, b) + .05)
            const large = parseFloat(s.fontSize) >= 24 || (parseFloat(s.fontSize) >= 18.66 && Number(s.fontWeight) >= 700)
            if (ratio + .01 < (large ? 3 : 4.5)) failures.push({ text: el.textContent.slice(0, 70), ratio })
          }
          return failures
        })
        assert.deepEqual(failures, [])
        const labels = await page.locator('main input:visible,main textarea:visible').evaluateAll(inputs => inputs.filter(el => !el.labels?.length && !el.getAttribute('aria-label')).map(el => el.id))
        assert.deepEqual(labels, [])
        const extra = await page.evaluate(() => {
          const main = document.querySelector('main'), style = getComputedStyle(main)
          const color = name => { const el = document.createElement('span'); el.style.color = `var(${name})`; main.append(el); const value = getComputedStyle(el).color; el.remove(); return value }
          const radio = main.querySelector('input[name=requiresBusinessApproval]:checked'), selected = radio?.closest('label')
          const selectedStyle = selected && getComputedStyle(selected)
          const disabled = [...main.querySelectorAll('button:disabled')].map(el => ({ name: el.textContent.trim(), ariaBusy: el.getAttribute('aria-busy'), text: getComputedStyle(el.firstElementChild || el).color }))
          return { selected: selectedStyle && { bg: selectedStyle.backgroundColor, expectedBg: color('--ui-surface-subtle'), border: selectedStyle.borderColor, expectedBorder: color('--ui-selection-border'), borderWidth: selectedStyle.borderWidth, radio: getComputedStyle(radio).accentColor, errorBg: color('--ui-feedback-error-bg'), warningBg: color('--ui-feedback-warning-bg') }, disabled, text: style.color }
        })
        if (screen[0] === 'policy') {
          assert.equal(extra.selected.bg, extra.selected.expectedBg); assert.equal(extra.selected.border, extra.selected.expectedBorder)
          assert.notEqual(extra.selected.bg, extra.selected.errorBg); assert.notEqual(extra.selected.bg, extra.selected.warningBg)
          assert.equal(extra.disabled.some(button => button.name === 'Ayarları kaydet'), true)
        }
        if (screen[0] === 'hours') assert.equal(extra.disabled.some(button => button.name === 'Haftayı kaydet'), true)
        results.push({ screen: screen[0], width, focus, contrastFailures: failures, unnamedControls: labels, ...extra })
      }
    }
    await write('accessibility-report', { pass: true, results, safari: 'not tested', realIOS: 'not tested', nvda: 'not tested', automatedScanProvesFullWCAG: false })
    return { pass: true, accessibilityFrames: results.length }
  } finally { await page.close() }
}
async function recheckHours(state) {
  const page = await state.owner.newPage(), visual = JSON.parse(await fs.readFile(path.join(output, 'visual-report.json'))), edges = JSON.parse(await fs.readFile(path.join(output, 'edge-report.json')))
  const schedule = await state.get(state.owner, '/api/business-hours/')
  try {
    for (const width of widths) {
      await page.setViewportSize({ width, height: 1000 }); await visit(page, state.origin, screens[1])
      const g = await checkGeometry(page)
      await page.screenshot({ path: path.join(output, 'actual', `hours-${width}.png`), fullPage: true })
      Object.assign(visual.frames.find(f => f.screen === 'hours' && f.width === width), g, { actualMain: await page.locator('main').boundingBox() })
      await page.route(state.origin + '/api/business-hours/', r => r.fulfill({ json: { ...schedule, isConfigured: false, days: [] } }))
      await page.reload(); await page.getByText(/Saatler henüz belirlenmedi/u).waitFor()
      Object.assign(edges.frames.find(f => f.screen === 'hours' && f.width === width && f.state === 'unconfigured browser fixture'), await checkGeometry(page))
      await page.unroute(state.origin + '/api/business-hours/')
    }
    visual.hoursResponsiveRecheck = { pass: true, widths, reason: 'Business-only container threshold; retain compact rows at768/1024 without changing staff presentation' }
    await write('visual-report', visual); await write('edge-report', edges)
    return { pass: true, changedHoursFrames: 6, unconfiguredHoursFrames: 6 }
  } finally { await page.close() }
}
async function localInstanceIsolation(state) {
  const { execFileSync } = require('node:child_process')
  const context = execFileSync('docker', ['context', 'inspect', '--format', '{{.Endpoints.docker.Host}}'], { encoding: 'utf8' }).trim()
  assert.ok(context.startsWith('npipe:'), 'Manual Windows check requires the local Docker Desktop engine')
  const app = JSON.parse(execFileSync('docker', ['inspect', 'firma-randevu-local-app-1'], { encoding: 'utf8' }))[0]
  assert.equal(app.Config.Labels['com.docker.compose.project'], 'firma-randevu-local')
  assert.ok(app.Config.Env.some(value => value.startsWith('ConnectionStrings__AppDatabase=Host=db;') && value.includes('Database=firma_randevu;')))
  assert.ok(app.HostConfig.PortBindings['8080/tcp'].some(port => port.HostIp === '127.0.0.1' && port.HostPort === '8080'))
  const results = []
  for (const endpoint of ['/api/business-profile/', '/api/business-hours/', '/api/booking-policy/']) {
    const response = await state.owner.request.get('http://127.0.0.1:8080' + endpoint)
    assert.equal(response.status(), 401, 'A synthetic test-instance cookie must not authenticate in local main')
    results.push({ endpoint, status: response.status() })
  }
  await write('instance-isolation-report', { pass: true, manualWindowsLocalCheck: true, mainDataWrites: 0, productionAccess: false, results })
  return { pass: true, localCrossInstanceCookieRejections: results.length }
}
module.exports.run = async (state, op) => {
  assert.equal(state.origin, 'http://127.0.0.1:5193', 'Only the explicit isolated local test fixture is allowed')
  if (op === 'prepare') { await prepareVisualData(state); return { pass: true, syntheticVisualDataReady: true } }
  if (op === 'visual') return capture(state)
  if (op === 'regression') return regression(state)
  if (op === 'edges') return edgeCases(state)
  if (op === 'accessibility') return accessibility(state)
  if (op === 'hours') return recheckHours(state)
  if (op === 'isolation') return localInstanceIsolation(state)
  throw Error('Unsupported test operation')
}
module.exports.geometry = geometry

if (require.main === module) {
  const { chromium } = require('playwright')
  ;(async () => {
    const browser = await chromium.launch({ channel: 'chrome', headless: true })
    try {
      const state = { ...await require('./appointments-v2-fixture.cjs')(browser, 'http://127.0.0.1:5193'), browser }
      for (const op of ['visual', 'regression', 'edges', 'accessibility', 'prepare']) console.log(JSON.stringify(await module.exports.run(state, op)))
    } finally { await browser.close() }
  })().catch(error => { console.error(error); process.exitCode = 1 })
}
