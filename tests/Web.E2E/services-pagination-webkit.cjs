const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const path = require('node:path')
const { devices, webkit } = require('playwright')

const webroot = path.resolve('src/Server/wwwroot')
const output = path.resolve('.local/services-pagination-webkit')
const origin = 'https://services.test'
const servicesPath = '/yonetim/hizmetler'
const auditPath = '/yonetim/degisiklik-kayitlari'
const owner = { email: 'owner@example.test', mfaEnabled: true, ownerAccess: true, staffAccess: false }
const id = index => 'a0000000-0000-4000-8000-' + String(index).padStart(12, '0')
const services = Array.from({ length: 24 }, (_, index) => ({
  id: id(index + 1), name: 'Örnek hizmet ' + (index + 1), durationMinutes: 45,
  price: '125.00', currency: 'TRY', isActive: true, version: id(30),
}))
const entries = Array.from({ length: 20 }, (_, index) => ({
  id: '1:' + id(index + 1), occurredAt: '2026-01-01T12:00:00Z', module: 'Hizmetler',
  action: 'Güncellendi', actor: owner.email, target: services[index].name,
}))

async function respond(route, { empty = false, failedEndpoint, release } = {}) {
  const request = route.request()
  const { origin: target, pathname, searchParams } = new URL(request.url())
  if (target !== origin || request.method() !== 'GET') return route.abort()
  const endpoint = pathname.replace(/\/$/u, '')
  if (endpoint === failedEndpoint) {
    await release
    return route.fulfill({ status: 503, json: {} })
  }
  if (endpoint === '/api/auth/me') return route.fulfill({ json: owner })
  if (endpoint === '/api/subscription/access') return route.fulfill({ json: { restrictionsApplied: false } })
  if (endpoint === '/api/services') {
    const pageSize = Number(searchParams.get('pageSize') ?? '20')
    const page = Number(searchParams.get('page') ?? '1')
    return route.fulfill({ json: {
      page, pageSize, totalCount: empty ? 0 : services.length,
      hasMore: !empty && page * pageSize < services.length,
      items: empty ? [] : services.slice((page - 1) * pageSize, page * pageSize),
    } })
  }
  if (endpoint === '/api/audit-log') {
    const category = searchParams.get('category')
    const cursor = searchParams.get('cursor') ?? 'first'
    const firstPage = category === 'all' && cursor === 'first'
    return route.fulfill({ json: {
      category, cursor, nextCursor: firstPage ? 'second' : null, timeZone: 'Europe/Istanbul',
      items: firstPage ? entries : [],
    } })
  }
  if (request.isNavigationRequest()) return route.fulfill({ path: path.join(webroot, 'index.html') })
  if (/^\/(assets\/[\w.-]+|favicon[\w.-]+)$/u.test(pathname)) {
    return route.fulfill({ path: path.join(webroot, pathname.slice(1)) })
  }
  return route.fulfill({ status: 404, json: {} })
}

async function visit(context, pathname, options) {
  const page = await context.newPage()
  await page.route('**/*', route => respond(route, options))
  await page.goto(origin + pathname)
  return page
}

async function viewport(page, width) {
  const [actual, scrollWidth] = await page.evaluate(() => [innerWidth, document.documentElement.scrollWidth])
  assert.equal(actual, width)
  assert.ok(scrollWidth <= width + 1, 'Sayfa yatayda taşmamalı')
}

async function servicesFlow(context, width) {
  const page = await visit(context, servicesPath)
  try {
    const nav = page.getByRole('navigation', { name: 'Hizmet sayfaları' })
    await nav.getByText('24 kayıttan 1–20', { exact: true }).waitFor()
    await page.evaluate(() => document.fonts.ready)
    const link = page.getByRole('link', { name: 'Yeni hizmet', exact: true })
    const cta = await link.evaluate(element => {
      const target = element.getBoundingClientRect()
      const header = element.parentElement
      const title = header.querySelector('h1').getBoundingClientRect()
      const description = header.querySelector('p').getBoundingClientRect()
      const label = [...element.querySelectorAll('span')].find(node => !node.children.length && node.textContent === 'Yeni hizmet')
      const contains = node => {
        const box = node.getBoundingClientRect()
        return box.width > 0 && box.height > 0 && box.left >= target.left && box.right <= target.right
          && box.top >= target.top && box.bottom <= target.bottom
      }
      return { size: [target.width, target.height], label: contains(label), icon: contains(element.querySelector('svg')),
        below: target.top >= description.bottom, beside: target.top < title.bottom && target.left >= title.right }
    })
    assert.ok(cta.label && cta.icon && cta.size.every(size => size >= 44))
    assert.ok(width === 320 ? cta.below : cta.beside)
    await viewport(page, width)
    await link.locator('..').screenshot({ path: path.join(output, `services-header-${width}.png`) })

    const next = nav.getByRole('button', { name: 'Sonraki sayfa' })
    await next.focus()
    assert.ok(await next.evaluate(button => button.matches(':focus-visible')))
    await next.press('Space')
    await nav.getByText('24 kayıttan 21–24', { exact: true }).waitFor()
    assert.equal(await nav.getByRole('button', { name: 'Sayfa 2' }).getAttribute('aria-current'), 'page')
    await viewport(page, width)
    await page.locator('a[aria-label="Yeni hizmet"]:not([aria-disabled="true"])').waitFor()
    if (width === 320) await link.press('Enter')
    else await link.tap()
    await page.getByRole('heading', { name: 'Yeni hizmet', exact: true }).waitFor()
    assert.equal(new URL(page.url()).pathname, servicesPath + '/yeni')
    return { case: 'services-filled-create', width, cta }
  } finally { await page.close() }
}

async function emptyServices(context, width) {
  const page = await visit(context, servicesPath, { empty: true })
  try {
    const nav = page.getByRole('navigation', { name: 'Hizmet sayfaları' })
    await nav.getByText('Kayıt yok', { exact: true }).waitFor()
    assert.doesNotMatch(await nav.innerText(), /0–0/u)
    await viewport(page, width)
    await nav.screenshot({ path: path.join(output, `services-empty-${width}.png`) })
    return { case: 'services-empty', width }
  } finally { await page.close() }
}

async function cursorFlow(context, width) {
  const page = await visit(context, auditPath)
  try {
    const nav = page.getByRole('navigation', { name: 'Kayıt sayfaları' })
    const first = nav.getByText('1–20 kayıt · Sayfa 1', { exact: true })
    await first.waitFor()
    await nav.getByRole('button', { name: 'Sonraki sayfa' }).tap()
    await nav.getByText('Bu sayfada kayıt yok', { exact: true }).waitFor()
    await nav.screenshot({ path: path.join(output, `cursor-empty-${width}.png`) })
    await nav.getByRole('button', { name: 'Önceki sayfa' }).tap()
    await first.waitFor()
    await page.getByLabel('Kayıt kategorisi').selectOption('security')
    await nav.getByText('Kayıt yok', { exact: true }).waitFor()
    assert.equal(await nav.getByRole('button', { name: 'Önceki sayfa' }).count(), 0)
    await viewport(page, width)
    return { case: 'cursor-empty-back-filter', width }
  } finally { await page.close() }
}

async function loadingAndError(context, width, pathname, failedEndpoint, loading, message) {
  const { promise, resolve } = Promise.withResolvers()
  const page = await visit(context, pathname, { failedEndpoint, release: promise })
  try {
    await page.getByText(loading, { exact: true }).waitFor()
    const missing = page.getByText(/Kayıt yok|0–0/u)
    assert.equal(await missing.count(), 0)
    const nav = page.getByRole('navigation', { name: 'Kayıt sayfaları' })
    if (pathname === auditPath) assert.equal(await nav.getAttribute('aria-busy'), 'true')
    resolve()
    await page.getByRole('alert').getByText(message, { exact: true }).waitFor()
    assert.equal(await missing.count(), 0)
    if (pathname === auditPath) assert.doesNotMatch(await nav.ariaSnapshot(), /Kayıt yok|0–0|—/u)
    await viewport(page, width)
    return { case: failedEndpoint + '-loading-503', width }
  } finally { resolve(); await page.close() }
}

async function run() {
  await fs.access(path.join(webroot, 'index.html'))
  await fs.mkdir(output, { recursive: true })
  const browser = await webkit.launch()
  const rows = []
  try {
    for (const width of [320, 390]) {
      const context = await browser.newContext({ ...devices['iPhone 13'], viewport: { width, height: 940 },
        deviceScaleFactor: 1, locale: 'tr-TR', serviceWorkers: 'block' })
      try {
        rows.push(await servicesFlow(context, width))
        rows.push(await emptyServices(context, width))
        rows.push(await cursorFlow(context, width))
        rows.push(await loadingAndError(context, width, servicesPath, '/api/services', 'Hizmetler yükleniyor…',
          'Sonuç doğrulanamadı. Güncel kaydı veya listeyi yükleyerek kontrol edin.'))
        rows.push(await loadingAndError(context, width, auditPath, '/api/audit-log', 'Kayıtlar yükleniyor…',
          'Kayıtlar alınamadı. Listeyi yenileyerek yeniden dene.'))
      } finally { await context.close() }
    }
    const report = { engine: browser.browserType().name(), version: browser.version(),
      head: process.env.TEST_HEAD_SHA, checkout: process.env.GITHUB_SHA, viewports: [320, 390], cases: rows.length, rows }
    await fs.writeFile(path.join(output, 'report.json'), JSON.stringify(report, null, 2))
    console.log(JSON.stringify(report))
  } finally { await browser.close() }
}

run().catch(error => { console.error(error); process.exitCode = 1 })
