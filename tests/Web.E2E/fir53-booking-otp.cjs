const assert = require('node:assert/strict')
const path = require('node:path')
const fs = require('node:fs/promises')
const { chromium } = require(process.env.FIR53_PLAYWRIGHT_MODULE || 'playwright')

async function main() {
  process.stdin.setEncoding('utf8')
  let input = ''
  for await (const chunk of process.stdin) input += chunk
  const { port, slug, carrierKey, otpEnabled = true, requiresApproval = true } = JSON.parse(input)
  assert(Number.isInteger(port) && port > 1024 && ![8080, 9080, 9092].includes(port))
  assert.equal(slug, 'fir53-synthetic')
  const origin = `https://randevu.firma.test:${port}`
  const artifacts = path.resolve('.local', 'fir53-mobile-acceptance')
  await fs.mkdir(artifacts, { recursive: true })
  const browser = await chromium.launch({
    channel: 'chrome',
    args: ['--host-resolver-rules=MAP randevu.firma.test 127.0.0.1', '--no-proxy-server'],
  })
  try {
    for (const [index, width] of [320, 390, 768, 1280].entries()) {
      const context = await browser.newContext({
        viewport: { width, height: 900 }, isMobile: width < 768, hasTouch: width < 768, ignoreHTTPSErrors: true,
      })
      try {
        await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort())
        const page = await context.newPage()
        const otpRequests = []
        page.on('request', request => {
          if (new URL(request.url()).pathname.includes('/otp/')) otpRequests.push(request.method())
        })
        page.on('pageerror', error => console.error(error.message))
        page.on('requestfailed', request => console.error(new URL(request.url()).pathname, request.failure()?.errorText))
        page.on('response', response => { if (response.status() >= 400 || response.url().endsWith('/catalog')) console.error(new URL(response.url()).pathname, response.status()) })
        const initial = await page.goto(`${origin}/${slug}`)
        assert.equal(initial?.status(), 200)
        const next = () => page.getByRole('button', { name: 'Devam et', exact: true }).click()
        await page.locator('input[name=service]').first().check()
        await next()
        await page.locator('input[name=member]').first().check()
        await next()
        await page.getByRole('group', { name: 'Gün seçimi' }).getByRole('button').nth(2).click()
        await page.locator('input[name=time]').nth(index).check()
        await next()
        await page.getByLabel('Adınız ve soyadınız').fill('Sentetik müşteri')
        await page.getByLabel('Cep telefonu').fill(`0500000001${index}`)
        if (otpEnabled) await verifyByOtp(page, context, port, carrierKey, artifacts, width, index)
        else {
          assert.equal(await page.getByRole('button', { name: /kod.*gönder|yeniden gönder|kodu doğrula/i }).count(), 0)
          assert.equal(await page.locator('[autocomplete="one-time-code"]').count(), 0)
          assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
          await page.screenshot({ path: path.join(artifacts, `otp-off-${width}.png`), fullPage: true })
        }
        await next()
        const created = page.waitForResponse(response => response.url().endsWith('/appointments') && response.request().method() === 'POST')
        await page.getByRole('button', { name: 'Randevu talebi gönder' }).click()
        assert.equal((await created).status(), 201)
        const status = requiresApproval ? 'İşletme onayı bekleniyor' : 'Randevunuz onaylandı'
        await page.getByRole('heading', { name: status }).waitFor()
        if (!otpEnabled) {
          await page.reload()
          await page.getByRole('heading', { name: status }).waitFor()
          await page.getByRole('button', { name: 'Randevuyu iptal et', exact: true }).click()
          await page.getByRole('button', { name: 'Evet, randevuyu iptal et' }).click()
          await page.getByRole('heading', { name: 'Randevu iptal edildi' }).waitFor()
          assert.deepEqual(otpRequests, [])
        }
        console.log(`Chrome ${width}px: ${otpEnabled ? 'OTP, yapıştırma, sekmeye dönüş, kayıt ve sonuç' : 'OTP çağrısı olmadan kayıt, yenileme ve iptal'} geçti.`)
      } finally { await context.close() }
    }
  } finally { await browser.close() }
}

async function verifyByOtp(page, context, port, carrierKey, artifacts, width, index) {
  const send = page.waitForResponse(response => response.url().endsWith('/otp/send'))
  await page.getByRole('button', { name: 'WhatsApp kodu gönder' }).click()
  const sent = await send
  assert.equal(sent.status(), 202)
  const { sendId } = sent.request().postDataJSON()
  const capture = await context.request.get(`https://127.0.0.1:${port}/fixture-otp/${sendId}`, {
    headers: { 'X-Fixture-Key': carrierKey }, maxRedirects: 0,
  })
  assert.equal(capture.status(), 200)
  const code = await capture.text()
  assert.match(code, /^[0-9]{6}$/)
  const otherTab = await context.newPage()
  await otherTab.bringToFront()
  await otherTab.close()
  await page.bringToFront()
  assert.equal(await page.getByLabel('Adınız ve soyadınız').inputValue(), 'Sentetik müşteri')
  assert.equal(await page.getByLabel('Cep telefonu').inputValue(), `0500000001${index}`)
  const field = page.getByLabel('6 haneli doğrulama kodu')
  await field.evaluate((input, value) => {
    const data = new DataTransfer()
    data.setData('text', value)
    input.dispatchEvent(new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: data }))
  }, code)
  assert(await field.inputValue() === code, 'Pasted code differs')
  assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
  await field.fill('')
  await page.screenshot({ path: path.join(artifacts, `otp-${width}.png`), fullPage: true })
  await field.fill(code)
  await page.getByRole('button', { name: 'Kodu doğrula' }).click()
  await page.getByText('Telefon numaranız doğrulandı.').waitFor()
}

main().catch(error => { console.error(error); process.exitCode = 1 })
