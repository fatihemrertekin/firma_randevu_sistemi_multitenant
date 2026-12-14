const { chromium } = require('playwright')
const { X509Certificate } = require('node:crypto')
const { spawn } = require('node:child_process')
const { createServer } = require('node:http')
const { readFileSync, mkdirSync } = require('node:fs')
const { join } = require('node:path')
const { createInterface } = require('node:readline')

const [proxy, certificate, evidence, browserMode] = process.argv.slice(2)
const host = 'panel.firmarandevu.com'
const origin = 'https://' + host
const assert = (ok, reason = 'assertion') => { if (!ok) throw new Error(reason) }
const pipe = `
import os,select,socket
s=socket.create_connection(("127.0.0.1",443),timeout=10)
s.settimeout(None)
while True:
 for source in select.select([0,s],[],[],45)[0]:
  data=os.read(0,65536) if source==0 else s.recv(65536)
  if not data: raise SystemExit(0)
  if source==0: s.sendall(data)
  else:
   while data: data=data[os.write(1,data):]
 else: continue
`

async function run() {
  assert(/^[a-f0-9]{64}$/.test(proxy))
  const connections = new Set()
  const server = createServer((_request, response) => { response.writeHead(403).end() })
  server.on('connect', (request, socket, head) => {
    if (socket.remoteAddress !== '127.0.0.1' || request.url !== host + ':443') {
      socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n')
      return
    }
    const docker = process.platform === 'win32' ? ['--context', 'desktop-linux'] : ['--host', 'unix:///var/run/docker.sock']
    const child = spawn('docker', [...docker, 'exec', '-i', proxy, 'python', '-u', '-c', pipe], { stdio: ['pipe', 'pipe', 'ignore'] })
    connections.add(socket)
    socket.on('error', () => socket.destroy())
    child.on('error', () => socket.destroy())
    child.stdin.on('error', () => socket.destroy())
    socket.on('close', () => { child.kill(); connections.delete(socket) })
    socket.write('HTTP/1.1 200 Connection Established\r\n\r\n')
    if (head.length) child.stdin.write(head)
    child.stdout.pipe(socket)
    socket.pipe(child.stdin)
  })
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve))
  const cert = new X509Certificate(readFileSync(certificate))
  const pin = require('node:crypto').createHash('sha256').update(cert.publicKey.export({ type: 'spki', format: 'der' })).digest('base64')
  let browser
  try {
    browser = await chromium.launch({
      channel: browserMode === 'local-chrome' ? 'chrome' : undefined,
      proxy: { server: 'http://127.0.0.1:' + server.address().port },
      args: [
        '--host-resolver-rules=MAP panel.firmarandevu.com ~NOTFOUND', '--disable-background-networking', '--disable-translate',
        '--ignore-certificate-errors-spki-list=' + pin,
      ],
    })
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, serviceWorkers: 'block' })
    const page = await context.newPage()
    page.setDefaultTimeout(8000)
    let external = false
    const consoleErrors = []
    const consoleLeaks = []
    const sensitive = new Set()
    let smtpPilot = null
    page.on('console', message => {
      const content = message.text()
      if ([...sensitive].some(value => content.includes(value))) consoleLeaks.push(true)
      if (message.type() === 'error' && !content.includes('Failed to load resource')) consoleErrors.push(true)
    })
    page.on('pageerror', () => consoleErrors.push(true))
    await context.route('**/*', route => {
      const request = route.request()
      const url = new URL(request.url())
      if (url.origin === origin) {
        if (smtpPilot && !url.pathname.startsWith(`/isletme/${smtpPilot}/`) &&
          !url.pathname.startsWith('/assets/') && url.pathname !== '/health/ready') return route.abort()
        if (request.method() === 'POST' && /\/api\/owner-access\/(?:check|complete)$/.test(url.pathname)) {
          const body = request.postDataJSON()
          for (const value of [body.verifier, body.challenge, body.password]) {
            if (typeof value === 'string') sensitive.add(value)
          }
        }
        return route.continue()
      }
      external = true
      return route.abort()
    })
    const command = {
      async smtpPreflight({ slug, revision }) {
        assert(/^stg01-fixture-smtp-[a-f0-9]{12}$/.test(slug), 'smtp-fixture-slug')
        smtpPilot = slug
        const login = await page.goto(origin + `/isletme/${slug}/giris`)
        assert(login?.status() === 200, 'smtp-fixture-login')
        const path = `/isletme/${slug}/api/auth/password-reset-options`
        const check = await page.evaluate(async path => {
          const ready = await fetch('/health/ready')
          const options = await fetch(path)
          return { ready: ready.status, revision: ready.headers.get('x-mt-application-revision'),
            options: options.status, available: (await options.json()).available }
        }, path).catch(() => null)
        assert(check?.ready === 200 && check.revision === revision, 'smtp-fixture-revision')
        assert(check.options === 200 && check.available === false, 'smtp-fixture-disabled')
        let otherBlocked = false
        try { await page.goto(origin + path.replace(slug, 'other-tenant')) } catch (error) {
          otherBlocked = /net::ERR_FAILED/.test(error.message)
        }
        assert(otherBlocked, 'smtp-other-tenant-block')
        for (const socket of connections) socket.destroy()
        await new Promise(resolve => server.close(resolve))
        let noFallback = false
        try { await page.goto(origin + path) } catch (error) {
          noFallback = /net::ERR_(PROXY_CONNECTION_FAILED|TUNNEL_CONNECTION_FAILED|CONNECTION_REFUSED)/.test(error.message)
        }
        assert(noFallback, 'smtp-no-live-fallback')
        return { tlsFixture: true, disabled: true, otherTenantBlocked: true, noDirectFallback: true }
      },
      async open({ slug }) {
        assert(/^[a-z0-9-]+$/.test(slug))
        const response = await page.goto(origin + '/isletme/' + slug + '/hesap-kurulumu', { waitUntil: 'domcontentloaded' })
        assert(response.status() === 200, 'document-http-status')
        assert(response.headers()['cache-control']?.includes('no-store'), 'document-cache-policy')
        assert(response.headers()['referrer-policy'] === 'no-referrer', 'document-referrer-policy')
        await page.getByRole('heading', { name: 'Hesabınızı kurun' }).waitFor()
      },
      async generate({ renew }) {
        await page.getByRole('button', { name: renew ? 'Yeni doğrulama kodu oluştur' : 'Doğrulama kodu oluştur', exact: true }).click()
        const input = page.getByLabel('Doğrulama kodu', { exact: true })
        await input.waitFor()
        const digest = await input.inputValue()
        assert(/^[A-F0-9]{64}$/.test(digest))
        sensitive.add(digest)
        return digest
      },
      async check({ rejected }) {
        await page.getByRole('button', { name: 'Onayı kontrol et' }).click()
        if (rejected) {
          await page.getByRole('alert').filter({ hasText: 'Süresi dolan, kullanılan veya iptal edilen' }).waitFor()
          return
        }
        const input = page.getByLabel('Doğrulama uygulaması anahtarı', { exact: true })
        await input.waitFor()
        const key = await input.inputValue()
        assert(/^[A-Z2-7]{32}$/.test(key))
        sensitive.add(key)
        return key
      },
      async complete({ password, code, recovery }) {
        sensitive.add(password)
        await page.getByLabel('Yeni parola', { exact: true }).fill(password)
        await page.getByLabel('6 haneli kod').fill(code)
        await page.getByRole('button', { name: recovery ? 'Hesabı kurtar' : 'Hesap kurulumunu tamamla', exact: true }).click()
        const list = page.getByRole('list', { name: 'Kurtarma kodları', exact: true })
        await list.waitFor()
        const codes = await list.getByRole('listitem').allTextContents()
        assert(codes.length === 8)
        codes.forEach(value => sensitive.add(value))
        if (recovery) {
          await page.getByRole('link', { name: 'Yeni bilgilerle giriş yap' }).click()
          await page.getByRole('button', { name: 'Giriş yap', exact: true }).waitFor()
        } else {
          await page.getByText('İşletmenizin erişime açılması için destek ekibinin aktivasyonunu bekleyin.').waitFor()
          assert(await page.getByRole('link').count() === 0)
        }
        return codes[0]
      },
      async layout({ stage }) {
        const masks = ['Doğrulama kodu', 'Doğrulama uygulaması anahtarı', 'Yeni parola', '6 haneli kod']
          .map(name => page.getByLabel(name, { exact: true }))
        masks.push(page.getByRole('list', { name: 'Kurtarma kodları' }))
        assert(['kod', 'mfa', 'sonuc'].includes(stage))
        mkdirSync(evidence, { recursive: true })
        for (const width of [320, 390, 768, 1280]) {
          await page.setViewportSize({ width, height: 860 })
          assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'viewport-overflow')
          const controls = await page.getByRole('button').all()
          for (const control of controls) {
            const box = await control.boundingBox()
            assert(box && (width > 390 || box.height >= 44), 'touch-target')
          }
          await page.screenshot({ path: join(evidence, 'owner-' + stage + '-' + width + '.png'), fullPage: true, mask: masks })
        }
        await page.setViewportSize({ width: 390, height: 844 })
      },
      async privacy() {
        const state = await page.evaluate(() => JSON.stringify([Object.entries(localStorage), Object.entries(sessionStorage), location.href]))
        assert(![...sensitive].some(value => state.includes(value)))
        assert(await page.evaluate(() => !location.hash && !location.search))
        assert(!external && !consoleErrors.length && !consoleLeaks.length)
      },
    }
    for await (const line of createInterface({ input: process.stdin })) {
      const input = JSON.parse(line)
      try {
        assert(Object.hasOwn(command, input.command))
        const result = await command[input.command](input)
        process.stdout.write(JSON.stringify({ ok: true, value: result }) + '\n')
      } catch (error) {
        const reason = ['document-http-status', 'document-cache-policy', 'document-referrer-policy', 'viewport-overflow', 'touch-target',
          'smtp-fixture-slug', 'smtp-fixture-login', 'smtp-fixture-revision', 'smtp-fixture-disabled', 'smtp-other-tenant-block', 'smtp-no-live-fallback']
          .find(value => value === error.message)
        const transport = error.message.match(/net::ERR_[A-Z_]+/)?.[0]
        process.stdout.write(JSON.stringify({ ok: false, step: input.command,
          reason: reason ?? transport ?? (error.name === 'TimeoutError' ? 'timeout' : 'assertion') }) + '\n')
      }
    }
  } finally {
    if (browser) await browser.close()
    for (const socket of connections) socket.destroy()
    server.close()
  }
}
run().catch(() => { process.exitCode = 1 })
