const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const path = require('node:path')
const { devices, webkit } = require('playwright')

const webroot = path.resolve('src/Server/wwwroot')
const output = path.resolve('.local/weekly-hours-webkit')
const origin = 'http://hours.test'
const member = { id: 'a0000000-0000-4000-8000-000000000003', name: 'Deneme çalışanı', isActive: true, version: 'a0000000-0000-4000-8000-000000000009' }
const schedule = {
  version: member.version, timeZone: 'Europe/Istanbul', isConfigured: true,
  days: Array.from({ length: 7 }, (_, day) => ({ day, isClosed: false, opensAt: '09:00', closesAt: '22:00' })),
}
const memberPath = '/api/staff-members/' + member.id
const responses = new Map([
  ['/api/auth/me', { email: 'owner@example.test', mfaEnabled: true, ownerAccess: true, staffAccess: false }],
  ['/api/auth/csrf', { token: 'synthetic' }],
  ['/api/subscription/access', { restrictionsApplied: false }],
  ['/api/business-hours', schedule],
  [memberPath, member],
  [memberPath + '/hours', { ...schedule, member }],
])

async function respond(route) {
  const { origin: target, pathname } = new URL(route.request().url())
  if (target !== origin || route.request().method() !== 'GET') return route.abort()
  const response = responses.get(pathname.replace(/\/$/u, ''))
  if (response) return route.fulfill({ json: response })
  if (route.request().isNavigationRequest()) return route.fulfill({ path: path.join(webroot, 'index.html') })
  if (/^\/(assets\/[\w.-]+|favicon[\w.-]+)$/u.test(pathname)) {
    return route.fulfill({ path: path.join(webroot, pathname.slice(1)) })
  }
  return route.fulfill({ status: 404, json: {} })
}

async function inspect(page, screen, width) {
  const start = page.locator('#hours-0-OpensAt')
  const end = page.locator('#hours-0-ClosesAt')
  await start.waitFor()
  await page.evaluate(() => document.fonts.ready)
  assert.equal(await start.inputValue(), '09:00')
  assert.equal(await end.inputValue(), '22:00')
  const metrics = await page.evaluate(() => {
    const measure = selector => {
      const input = document.querySelector(selector)
      const { x, y, width, height } = input.getBoundingClientRect()
      const style = getComputedStyle(input)
      return { x, y, width, height, type: input.type, display: style.display, alignItems: style.alignItems }
    }
    return {
      start: measure('#hours-0-OpensAt'), end: measure('#hours-0-ClosesAt'),
      windowWidth: innerWidth, scrollWidth: document.documentElement.scrollWidth,
    }
  })
  assert.equal(metrics.windowWidth, width)
  assert.ok(metrics.scrollWidth <= width + 1)
  for (const value of [metrics.start, metrics.end]) {
    assert.equal(value.type, 'time', 'WebKit build must support a native time input')
    assert.match(value.display, /flex/u)
    assert.equal(value.alignItems, 'center')
    assert.ok(value.width >= 44 && value.height >= 44)
  }
  for (const key of ['y', 'width', 'height']) assert.ok(Math.abs(metrics.start[key] - metrics.end[key]) < 1, key)
  await start.locator('../..').locator('..').screenshot({ path: path.join(output, `${screen}-detail-${width}.png`) })
  await start.fill('10:15')
  assert.equal(await start.inputValue(), '10:15')
  return { screen, width, ...metrics }
}

async function run() {
  await fs.mkdir(output, { recursive: true })
  const browser = await webkit.launch()
  const rows = []
  try {
    for (const width of [320, 375, 390]) {
      const context = await browser.newContext({ ...devices['iPhone 13'], viewport: { width, height: 940 }, deviceScaleFactor: 1, locale: 'tr-TR', serviceWorkers: 'block' })
      try {
        await context.route('**/*', respond)
        const page = await context.newPage()
        for (const [screen, route] of [['business', '/yonetim/isletme/saatler'], ['staff', '/yonetim/personel/' + member.id + '/saatler']]) {
          await page.goto(origin + route)
          rows.push(await inspect(page, screen, width))
        }
      } finally {
        await context.close()
      }
    }
    await fs.writeFile(path.join(output, 'report.json'), JSON.stringify({ browser: browser.version(), rows }, null, 2))
    console.log(JSON.stringify({ webkit: browser.version(), nativeTimeCases: rows.length }))
  } finally {
    await browser.close()
  }
}

run().catch(error => { console.error(error); process.exitCode = 1 })
