const assert = require('node:assert/strict')
const { readFileSync } = require('node:fs')
const { chromium } = require('playwright')
let stage = 'Chrome başlatma'
const events = []

async function run() {
  const { port, email, a, b } = JSON.parse(readFileSync(0, 'utf8'))
  const panel = `http://panel.firma.test:${port}`
  const booking = `http://randevu.firma.test:${port}`
  const tenantPath = tenant => `/isletme/${tenant.Slug}`
  const browser = await chromium.launch({
    channel: 'chrome',
    args: ['--host-resolver-rules=MAP panel.firma.test 127.0.0.1, MAP randevu.firma.test 127.0.0.1', '--no-proxy-server'],
  })
  let releaseHeldResponse = () => {}
  try {
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, serviceWorkers: 'block' })
    context.on('page', page => {
      page.on('pageerror', error => events.push(`JavaScript:${error.name}`))
      page.on('response', response => {
        const pathname = new URL(response.url()).pathname
        if (pathname.includes('/api/auth/') || response.request().resourceType() === 'document')
          events.push(`${response.status()} ${pathname}`)
      })
    })
    await context.route('**/*', route => {
      const origin = new URL(route.request().url()).origin
      return origin === panel || origin === booking ? route.continue() : route.abort()
    })
    const first = await context.newPage()
    const heading = async (page, name) => {
      stage = `Başlık: ${name}`
      try {
        await page.getByRole('heading', { name, exact: true, level: 1 }).waitFor({ timeout: 10000 })
      } catch (error) {
        const known = ['İşletme girişi', 'İkinci adımı tamamlayın', 'İşletme oturumu açık', 'İki aşamalı girişi kurun']
        const headings = (await page.locator('h1').allTextContents()).filter(text => known.includes(text))
        events.push(`Başlıklar: ${headings.join(', ')}`)
        throw error
      } finally {
        stage += ` (${new URL(page.url()).pathname})`
      }
    }
    const login = async (page, tenant, common) => {
      await heading(page, 'İşletme girişi')
      if (common) await page.getByLabel('İşletme kodu', { exact: true }).fill(tenant.Slug)
      await page.getByLabel('E-posta', { exact: true }).fill(email)
      await page.getByLabel('Parola', { exact: true }).fill(tenant.password)
      const posted = page.waitForResponse(response => response.url() === panel + tenantPath(tenant) + '/api/auth/login')
      await page.getByRole('button', { name: 'Giriş yap', exact: true }).click()
      assert.equal((await posted).status(), 202)
      await heading(page, 'İkinci adımı tamamlayın')
      assert.equal(new URL(page.url()).pathname, tenantPath(tenant) + '/giris')
      await page.reload()
      await heading(page, 'İkinci adımı tamamlayın')
      await page.getByRole('button', { name: 'Kurtarma kodu kullan', exact: true }).click()
      await page.getByLabel('Kurtarma kodu', { exact: true }).fill(tenant.recovery)
      await page.getByRole('button', { name: 'Doğrula', exact: true }).click()
      await heading(page, 'İşletme oturumu açık')
    }
    const home = await first.goto(panel + '/giris')
    assert.equal(home.status(), 200)
    assert.equal(home.headers()['cache-control'], 'no-store')
    assert.equal(home.headers()['referrer-policy'], 'no-referrer')
    assert.match(home.headers()['content-security-policy'], /frame-ancestors 'none'/)
    await login(first, a, true)
    assert.match(await first.locator('body').innerText(), /İşletme sahibi/)
    assert.equal(await first.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)

    const second = await context.newPage()
    await second.setViewportSize({ width: 1280, height: 900 })
    await second.goto(panel + tenantPath(b) + '/giris?returnUrl=https://outside.example.test')
    assert.equal(await first.getByRole('heading', { name: 'İşletme oturumu açık' }).count(), 1)
    const accountPath = tenantPath(a) + '/api/auth/me'
    const oldAccount = await first.evaluate(async path => (await fetch(path)).json(), accountPath)
    assert.equal(oldAccount.ownerAccess, true)
    const giveResponse = new Promise(resolve => { releaseHeldResponse = resolve })
    const isHeld = url => url.pathname === accountPath && url.searchParams.has('held-response')
    const requestHeld = first.waitForRequest(request => isHeld(new URL(request.url())), { timeout: 10000 })
    await first.route(isHeld, async route => {
      await giveResponse
      await route.fulfill({ json: oldAccount }).catch(() => {})
    })
    await first.evaluate(path => {
      void fetch(path + '?held-response=1').then(response => response.json()).then(() => {
        document.body.dataset.oldTenantResponse = 'received'
      }).catch(() => {})
    }, accountPath)
    await requestHeld
    await login(second, b, false)
    assert.match(await second.locator('body').innerText(), /Çalışan/)
    await heading(first, 'İşletme girişi')
    releaseHeldResponse()
    assert.equal(await first.locator('[data-old-tenant-response]').count(), 0)
    assert.equal(await first.evaluate(async prefix => {
      const { token } = await (await fetch(prefix + '/api/auth/csrf', { cache: 'no-store' })).json()
      const response = await fetch(prefix + '/api/auth/logout', {
        method: 'POST', headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token }, body: '{}',
      })
      return response.status
    }, tenantPath(a)), 401)
    await first.goBack()
    await heading(first, 'İşletme girişi')
    await second.reload()
    await heading(second, 'İşletme oturumu açık')
    assert.equal(await second.evaluate(async () => localStorage.length === 0 && sessionStorage.length === 0 &&
      (await globalThis.caches?.keys() || []).length === 0 && (await navigator.serviceWorker?.getRegistrations() || []).length === 0), true)
    for (const path of ['/api/auth/me', '/isletme/admin/giris', '/isletme/unknown-mt04b/giris', tenantPath(b) + '/api/appointments']) {
      assert.equal(await second.evaluate(async path => (await fetch(path)).status, path), 404)
    }
    const bookingPage = await context.newPage()
    assert.equal((await bookingPage.goto(booking + '/health/live')).status(), 200)
    assert.equal(await bookingPage.evaluate(async path => (await fetch(path, { method: 'POST' })).status,
      tenantPath(b) + '/api/auth/logout'), 404)
    await second.getByRole('button', { name: 'Çıkış yap', exact: true }).click()
    await heading(second, 'İşletme girişi')
    assert.equal(await second.evaluate(async () => (await fetch(location.pathname.replace(/\/giris$/, '/api/auth/me'))).status), 401)
  } finally {
    releaseHeldResponse()
    await browser.close()
  }
}

// Avoid dumping Playwright trace, form snapshots, or generated fixture secrets on failure.
run().catch(error => {
  console.error(stage + ' — ' + error.name + ': ' + String(error.message).split('\n')[0], ...events.slice(-16))
  process.exitCode = 1
})
