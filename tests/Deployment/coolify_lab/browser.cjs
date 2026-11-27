const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { createHmac, randomUUID } = require('node:crypto')
const { performance } = require('node:perf_hooks')
const { chromium } = require('../../Web.E2E/node_modules/playwright')

const [privateDir, evidence, stage] = process.argv.slice(2)
const settings = JSON.parse(fs.readFileSync(path.join(privateDir, 'browser.json')))
const session = path.join(privateDir, 'browser-session.json')
const base = 'https://127.0.0.1:18453'
const button = (page, name) => page.getByRole('button', { name, exact: true })
const heading = (page, name) => page.getByRole('heading', { level: 1, name, exact: true }).waitFor()
const screenshot = (page, name) => page.screenshot({ path: path.join(evidence, name + '.png'), animations: 'disabled' })

function totp(secret) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
  const bits = [...secret.toUpperCase().replace(/\s|=/g, '')]
    .map(letter => alphabet.indexOf(letter).toString(2).padStart(5, '0')).join('')
  const key = Buffer.from(bits.match(/.{8}/g).map(byte => parseInt(byte, 2)))
  const counter = Buffer.alloc(8)
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000)))
  const digest = createHmac('sha1', key).update(counter).digest()
  return String((digest.readUInt32BE(digest.at(-1) & 15) & 0x7fffffff) % 1000000).padStart(6, '0')
}

async function login(page) {
  const password = () => page.locator('#operator-password').fill(settings.password)
  const credentials = async () => {
    await heading(page, 'Operatör paneline giriş')
    await page.locator('#operator-email').fill(settings.email)
    await password()
    await button(page, 'Giriş yap').click()
  }
  await credentials()
  await heading(page, 'İki aşamalı girişi kurun')
  await password()
  const setup = page.waitForResponse(r => r.url() === base + '/api/auth/mfa/setup' && r.status() === 200)
  await button(page, 'Kuruluma başla').click()
  const { key } = await (await setup).json()
  await password()
  await page.locator('#operator-code').fill(totp(key))
  await button(page, 'İki aşamalı girişi aç').click()
  await heading(page, 'Kurtarma kodlarını saklayın')
  await button(page, 'Kodları kaydettim').click()
  await credentials()
  await heading(page, 'İkinci adımı tamamlayın')
  assert.equal((await page.request.get(base + '/api/control/servers')).status(), 401)
  await page.locator('#operator-code').fill(totp(key))
  await button(page, 'Doğrula').click()
  await heading(page, 'İşletmeler')
  await page.context().storageState({ path: session })
  fs.chmodSync(session, 0o600)
}

async function check(page, code, label, statuses) {
  const row = page.getByRole('row').filter({ has: page.getByRole('rowheader', { name: label, exact: true }) })
  const endpoint = `/api/control/servers/${settings.ids[code]}/connection`
  const reply = page.waitForResponse(r => r.url() === base + endpoint)
  const started = performance.now()
  await button(row, `Bağlantıyı kontrol et · ${label}`).click()
  const response = await reply
  const seconds = (performance.now() - started) / 1000
  assert.equal(response.status(), 200)
  const text = await response.text()
  const data = JSON.parse(text)
  assert.deepEqual(Object.keys(data).sort(), ['checkedAt', 'coolifyVersion', 'serverId', 'status'])
  assert.equal(data.serverId, settings.ids[code])
  assert.ok(!text.includes(settings.canary))
  assert.ok(statuses.includes(data.status))
  assert.equal(data.coolifyVersion, data.status === 'Verified' ? '4.7.6' : null)
  return { row, seconds }
}

async function billing(page) {
  assert.equal((await page.request.get(base + '/health/ready')).status(), 200)
  await button(page, 'Abonelik ve ödemeler').click()
  await heading(page, 'Firmalar')
  await button(page, 'Sentetik A Salon firmasını aç').waitFor()
  const targets = await page.request.get(base + '/api/targets')
  assert.equal(targets.status(), 200)
  const { items } = await targets.json()
  assert.equal(items.length, 2)
  const targetId = items.find(item => item.name === 'Sentetik A Salon').id
  const other = items.find(item => item.id !== targetId).id
  const ledger = id => `${base}/api/targets/${id}/subscription`
  const read = async id => {
    const response = await page.request.get(ledger(id))
    assert.equal(response.status(), 200)
    return response.json()
  }
  const token = await page.request.get(base + '/api/auth/csrf')
  assert.equal(token.status(), 200)
  const headers = { 'X-CSRF-Token': (await token.json()).token, Origin: base }
  const now = await read(targetId)
  const before = await read(other)
  const [year, month] = now.asOf.split('-').map(Number)
  const startsOn = now.asOf.slice(0, 7) + '-01'
  const endsOn = new Date(Date.UTC(year, month, 1)).toISOString().slice(0, 10)
  const periodId = randomUUID()
  const post = async (suffix, data) => {
    const response = await page.request.post(ledger(targetId) + suffix, { headers, data: { targetId, ...data } })
    assert.equal(response.status(), 200)
    return response.json()
  }
  assert.equal((await post('/periods', { requestKey: periodId, startsOn, endsOn, dueOn: startsOn, amountTry: '100.00' })).id, periodId)
  const period = (await read(targetId)).periods.find(value => value.id === periodId)
  const payment = await post('/payments', { requestKey: randomUUID(), periodId, version: period.version,
    paidOn: now.asOf, amountTry: '25.00', reference: 'P2B-fixture-payment' })
  assert.ok((await read(targetId)).payments.some(value => value.id === payment.id && value.amountTry === '25.00'))
  const after = await read(other)
  assert.deepEqual(after.periods, before.periods)
  assert.deepEqual(after.payments, before.payments)
  await button(page, 'İşletmeler').click()
  await heading(page, 'İşletmeler')
  await button(page, 'Yeni işletme taslağı').click()
  await page.locator('#draft-displayName').fill('P2B Sentetik İşletme')
  await page.locator('#draft-serverId').selectOption({ label: 'Gerçek Coolify' })
  const draft = page.waitForResponse(r => r.request().method() === 'POST' && r.url() === base + '/api/control/installations')
  await button(page, 'Taslak oluştur').click()
  assert.equal((await draft).status(), 201)
  await page.getByText('İşletme taslağı oluşturuldu.', { exact: true }).waitFor()
}

async function main() {
  // Trust only this fixture's UI public key in Chromium. The Operator-to-Coolify TLS policy stays independent.
  const browser = await chromium.launch({ args: [`--ignore-certificate-errors-spki-list=${settings.spki}`] })
  try {
    const page = await browser.newPage({ viewport: { width: 1440, height: 980 },
      ...(stage === 'verified' ? {} : { storageState: session }) })
    page.setDefaultTimeout(15000)
    await page.goto(base)
    if (stage === 'verified') await login(page)
    await button(page, 'Sunucular').click()
    await heading(page, 'Sunucular')
    if (stage === 'verified' || stage === 'projection') {
      const { row, seconds } = await check(page, 'real', 'Gerçek Coolify', ['Verified'])
      await row.getByText('Coolify 4.7.6', { exact: true }).waitFor()
      if (stage === 'verified') {
        await screenshot(page, 'coolify-4-7-6')
        process.stdout.write(JSON.stringify({ seconds }))
      }
    } else if (stage === 'errors') {
      const missing = await check(page, 'wrong', 'Yanlış UUID', ['NotFound'])
      await missing.row.getByText('Coolify sunucu kaydı bulunamadı.', { exact: true }).waitFor()
      const tls = await check(page, 'tls', 'Yanlış TLS adı', ['Unavailable'])
      await tls.row.getByText('Coolify şu anda erişilemiyor.', { exact: true }).waitFor()
      await screenshot(page, 'coolify-uuid-tls')
    } else if (stage === 'outage') {
      const outage = await check(page, 'real', 'Gerçek Coolify', ['UpstreamError', 'Unavailable', 'Timeout'])
      await outage.row.getByText(/Coolify (geçici bir sunucu hatası|şu anda erişilemiyor|bağlantısı zaman aşımına)/).waitFor()
      await screenshot(page, 'coolify-outage')
      await billing(page)
    } else {
      throw new Error('Unknown browser stage')
    }
  } finally {
    await browser.close()
  }
}

main().catch(() => {
  process.exitCode = 1
})
