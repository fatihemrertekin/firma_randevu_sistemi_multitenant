const assert = require('node:assert/strict')
const { createHash, X509Certificate } = require('node:crypto')
const { spawn } = require('node:child_process')
const { readFileSync } = require('node:fs')
const { createServer } = require('node:http')
const { chromium } = require('playwright')

const booking = 'https://randevu.firmarandevu.com'
const panel = 'https://panel.firmarandevu.com'
const origins = [booking, panel]
const targets = origins.map(origin => `${new URL(origin).hostname}:443`)
const relay = `
import os, select, socket
with socket.create_connection(('127.0.0.1', 443), timeout=8) as peer:
    peer.settimeout(None)
    while True:
        for source in select.select([0, peer], [], [], 30)[0]:
            data = os.read(0, 65536) if source == 0 else peer.recv(65536)
            if not data: raise SystemExit(0)
            if source == 0: peer.sendall(data)
            else:
                while data: data = data[os.write(1, data):]
`

async function verify({ proxy, certificate, tenants, date }) {
  assert.match(proxy, /^[a-f0-9]{64}$/u)
  assert.equal(tenants.length, 2)
  assert.ok(tenants.every(tenant => /^stg01-fixture-[ab]$/u.test(tenant.slug)))
  const cli = process.platform === 'win32' ? ['--context', 'desktop-linux'] : ['--host', 'unix:///var/run/docker.sock']
  const sockets = new Set()
  const tunnel = createServer((_, response) => response.writeHead(403).end())
  tunnel.on('connect', (request, socket, head) => {
    if (socket.remoteAddress !== '127.0.0.1' || !targets.includes(request.url)) {
      socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n')
      return
    }
    const child = spawn('docker', [...cli, 'exec', '-i', proxy, 'python', '-u', '-c', relay],
      { stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true })
    sockets.add(socket)
    child.on('error', () => socket.destroy())
    child.on('exit', () => socket.destroy())
    child.stdin.on('error', () => socket.destroy())
    socket.on('error', () => socket.destroy())
    socket.on('close', () => { sockets.delete(socket); child.kill() })
    socket.write('HTTP/1.1 200 Connection Established\r\n\r\n')
    if (head.length) child.stdin.write(head)
    child.stdout.pipe(socket)
    socket.pipe(child.stdin)
  })
  await new Promise((resolve, reject) => tunnel.once('error', reject).listen(0, '127.0.0.1', resolve))
  let browser
  try {
    const key = new X509Certificate(readFileSync(certificate)).publicKey.export({ type: 'spki', format: 'der' })
    const pin = createHash('sha256').update(key).digest('base64')
    browser = await chromium.launch({ channel: 'chrome', proxy: { server: `http://127.0.0.1:${tunnel.address().port}` },
      args: ['--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1', '--disable-background-networking',
        `--ignore-certificate-errors-spki-list=${pin}`] })
    const results = []
    const observed = []
    for (const [index, tenant] of tenants.entries()) {
      const base = `/${tenant.slug}`
      const api = `${base}/api/public-booking`
      const width = index === 0 ? 1280 : 390
      const context = await browser.newContext({ serviceWorkers: 'block', viewport: { width, height: 900 }, isMobile: index === 1, hasTouch: index === 1 })
      let stage = 'catalog'
      try {
        const requested = []
        await context.route('**/*', route => {
          const url = new URL(route.request().url())
          requested.push(url)
          return origins.includes(url.origin) ? route.continue() : route.abort()
        })
        const page = await context.newPage()
        page.setDefaultTimeout(10000)
        assert.equal((await page.goto(booking + base)).status(), 200)
        await page.getByRole('heading', { name: /Hizmet seçin|Sayfa bulunamadı/u }).waitFor()
        assert.equal(await page.getByRole('heading', { name: 'Sayfa bulunamadı', exact: true }).count(), 0,
          `${tenant.slug}: Chrome işletme panelinin Sayfa bulunamadı ekranına düştü`)
        assert.equal(await page.evaluate(() => isSecureContext &&
          document.getElementById('root').hasAttribute('data-mt-management') &&
          !document.getElementById('root').hasAttribute('data-mt05c')), true)
        await page.locator('header').getByText(tenant.business, { exact: true }).waitFor()
        const next = () => page.getByRole('button', { name: 'Devam et', exact: true }).click()
        await page.getByRole('radio', { name: /Sentetik hizmet/u }).check()
        await next()
        stage = 'staff'
        await page.getByRole('radio', { name: 'Sentetik çalışan', exact: true }).check()
        await next()
        stage = 'availability'
        await page.getByLabel('Tarih seçin').fill(date)
        await page.locator('label').filter({ has: page.getByRole('radio', { name: '11.00', exact: true }) }).click()
        await next()
        const customer = `Tarayıcı Sentetik ${index === 0 ? 'A' : 'B'}`
        await page.getByLabel('Adınız ve soyadınız').fill(customer)
        await page.getByLabel('Cep telefonu').fill(`0500000000${index + 2}`)
        await next()
        await page.getByRole('heading', { name: 'Son kontrol', exact: true }).waitFor()
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
        stage = 'submit'
        const [response] = await Promise.all([
          page.waitForResponse(r => r.url() === booking + api + '/appointments' && r.request().method() === 'POST', { timeout: 12000 }),
          page.getByRole('button', { name: 'Randevu talebi gönder', exact: true }).click(),
        ])
        assert.equal(response.status(), 201)
        const appointment = await response.json()
        const { accessSecret, accessGrant } = response.request().postDataJSON()
        assert.ok(accessGrant && accessSecret)
        assert.equal(appointment.status, 'Pending')
        assert.equal(Date.parse(appointment.startsAt), Date.parse(`${date}T11:00:00+03:00`))
        await page.waitForURL(`${booking}${base}/sonuc/${appointment.id}`)
        await page.getByRole('heading', { name: 'İşletme onayı bekleniyor', exact: true }).waitFor()
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true)
        assert.ok(requested.some(url => url.origin === booking && url.pathname === `${api}/csrf` && url.searchParams.get('intent') === 'true'))
        assert.ok(requested.every(url => origins.includes(url.origin) && (!url.pathname.includes('/api/') ||
          url.origin === booking && url.pathname.startsWith(`${api}/`) && !/whatsapp|reminders|verification/u.test(url.pathname))))

        stage = 'owner panel and tenant boundaries'
        const other = tenants[1 - index]
        const owner = await browser.newContext({ viewport: { width: 1280, height: 900 }, serviceWorkers: 'block' })
        try {
          await owner.route('**/*', route => new URL(route.request().url()).origin === panel ? route.continue() : route.abort())
          await owner.addCookies(Object.entries(tenant.cookies).map(([name, value]) => ({ name, value, url: panel })))
          const ownerPage = await owner.newPage()
          const panelBase = `/isletme/${tenant.slug}`
          const detailPath = `${panelBase}/api/appointments/${appointment.id}`
          const load = async () => (await Promise.all([
            ownerPage.waitForResponse(r => r.url() === panel + detailPath && r.request().method() === 'GET', { timeout: 12000 }),
            ownerPage.goto(`${panel}${panelBase}/yonetim/randevular/${appointment.id}?tarih=${date}`),
          ]))[0]
          let panelResponse = await load()
          if (panelResponse.status() === 429) {
            // The fixture proxy forwards a limited set of headers. The per-IP window is one minute.
            const seconds = Number(panelResponse.headers()['retry-after'] ?? 60)
            assert.ok(Number.isInteger(seconds) && seconds >= 1 && seconds <= 60, 'Owner panel retry window differs')
            await new Promise(resolve => setTimeout(resolve, (seconds + 1) * 1000))
            panelResponse = await load()
          }
          assert.equal(panelResponse.status(), 200, `Owner panel appointment detail API HTTP ${panelResponse.status()}`)
          const record = await panelResponse.json()
          assert.ok(record.id === appointment.id && record.customerName === customer &&
            Date.parse(record.startsAt) === Date.parse(appointment.startsAt), 'Owner panel record differs')
          await ownerPage.getByRole('heading', { name: customer, exact: true }).waitFor({ timeout: 12000 })
          assert.equal(await ownerPage.evaluate(async path => (await fetch(path, { redirect: 'error' })).status, `/isletme/${other.slug}/api/auth/me`), 401)
        } finally {
          await owner.close()
        }
        const readAppointment = slug => page.evaluate(async ({ path, proof }) =>
          (await fetch(path, { headers: { Authorization: `Bearer ${proof}` }, redirect: 'error' })).status,
        { path: `/${slug}/api/public-booking/appointments/${appointment.id}`, proof: accessSecret })
        assert.equal(await readAppointment(tenant.slug), 200)
        assert.equal(await readAppointment(other.slug), 403)
        observed.push(appointment.id)
        results.push({ tenant: tenant.slug, http: 201, width, ownerPanel: true, crossTenant: true })
      } catch (error) {
        throw new Error(`${tenant.slug} ${stage}: ${error.message.split('\n', 1)[0]}`)
      } finally {
        await context.close()
      }
    }
    return { results, appointments: observed }
  } finally {
    await browser?.close()
    for (const socket of sockets) socket.destroy()
    tunnel.close()
  }
}

verify(JSON.parse(readFileSync(0, 'utf8'))).then(result => console.log(JSON.stringify(result))).catch(error => {
  console.error(error.message.split('\n', 1)[0])
  process.exitCode = 1
})
