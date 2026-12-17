const assert = require('node:assert/strict')
const path = require('node:path')
const fs = require('node:fs/promises')
const { chromium } = require(process.env.FIR53_PLAYWRIGHT_MODULE || 'playwright')

async function main() {
  process.stdin.setEncoding('utf8')
  let input = ''
  for await (const chunk of process.stdin) input += chunk
  const { port, slug, carrierKey, widths } = JSON.parse(input)
  assert(Number.isInteger(port) && port > 1024 && ![8080, 9080, 9092].includes(port))
  assert.equal(slug, 'fir53-synthetic')
  const origin = `https://randevu.firma.test:${port}`
  const artifacts = path.resolve('.local', 'fir69-pr-review-acceptance')
  await fs.mkdir(artifacts, { recursive: true })
  const browser = await chromium.launch({
    channel: 'chrome',
    args: ['--host-resolver-rules=MAP randevu.firma.test 127.0.0.1', '--no-proxy-server'],
  })
  try {
    for (const [index, width] of widths.entries()) {
      const context = await browser.newContext({
        viewport: { width, height: 900 }, isMobile: width < 768, hasTouch: width < 768, ignoreHTTPSErrors: true,
      })
      try {
        await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort())
        const page = await context.newPage()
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
        await next()
        const created = page.waitForResponse(response => response.url().endsWith('/appointments') && response.request().method() === 'POST')
        await page.getByRole('button', { name: 'Randevu talebi gönder' }).click()
        assert.equal((await created).status(), 201)
        await page.getByText('İşletme onayı bekleniyor', { exact: false }).first().waitFor()
        const lookup = `${origin}/${slug}/randevularim`
        assert.equal(await page.getByRole('link', { name: 'Randevularım' }).getAttribute('href'), `/${slug}/randevularim`)
        const advance = await context.request.post(`https://127.0.0.1:${port}/fixture-clock`, {
          headers: { 'X-Fixture-Key': carrierKey }, maxRedirects: 0,
        })
        assert.equal(advance.status(), 204)
        const otherDevice = await browser.newContext({
          viewport: { width, height: 900 }, isMobile: width < 768, hasTouch: width < 768, ignoreHTTPSErrors: true,
        })
        try {
          await otherDevice.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort())
          const mine = await otherDevice.newPage()
          mine.on('response', response => { if (response.status() >= 400 && !(response.status() === 403 && response.request().method() === 'GET')) console.error(new URL(response.url()).pathname, response.status()) })
          assert.equal((await mine.goto(lookup))?.status(), 200)
          await mine.getByText('Sentetik Randevu İşletmesi', { exact: true }).waitFor()
          assert.equal(await mine.getByRole('link', { name: 'işletmeyi arayın' }).getAttribute('href'), 'tel:+905000000080')
          await mine.getByLabel('Cep telefonu').fill(`0500000001${index}`)
          const sentAgain = mine.waitForResponse(response => response.url().endsWith('/my-appointments/otp/send'))
          await mine.getByRole('button', { name: 'WhatsApp kodu gönder' }).click()
          const response = await sentAgain
          assert.equal(response.status(), 202)
          const lookupCapture = await otherDevice.request.get(`https://127.0.0.1:${port}/fixture-otp/${response.request().postDataJSON().sendId}`, {
            headers: { 'X-Fixture-Key': carrierKey }, maxRedirects: 0,
          })
          assert.equal(lookupCapture.status(), 200)
          const otpField = mine.getByLabel('WhatsApp doğrulama kodu')
          await otpField.waitFor()
          assert(await mine.getByRole('button', { name: /Yeni kod için \d+:[0-5]\d bekleyin/ }).isDisabled())
          await mine.screenshot({ path: path.join(artifacts, `dogrulama-${width}.png`), fullPage: true })
          await otpField.evaluate((input, value) => {
            const data = new DataTransfer()
            data.setData('text', value)
            input.dispatchEvent(new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: data }))
          }, await lookupCapture.text())
          await mine.getByRole('button', { name: 'Kodu doğrula' }).click()
          await mine.getByText('Onay bekliyor', { exact: true }).waitFor()
          assert.match(await mine.locator('time').textContent(), /^\d{1,2} \p{L}+ \d{4} \d{2}:\d{2}$/u)
          assert(await mine.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
          assert(await mine.evaluate(() => !location.search && !location.hash && !localStorage.length && !sessionStorage.length))
          await mine.reload()
          await mine.getByText('Onay bekliyor', { exact: true }).waitFor()
          await mine.screenshot({ path: path.join(artifacts, `liste-${width}.png`), fullPage: true })
          await mine.getByRole('button', { name: 'Randevuyu iptal et' }).click()
          await mine.screenshot({ path: path.join(artifacts, `iptal-${width}.png`), fullPage: true })
          await mine.getByRole('button', { name: 'Evet, randevuyu iptal et' }).click()
          await mine.getByText('İptal edildi', { exact: true }).waitFor()
          const extraTab = width === 390 ? await otherDevice.newPage() : null
          if (extraTab) {
            await extraTab.goto(lookup)
            await extraTab.getByText('İptal edildi', { exact: true }).waitFor()
          }
          await mine.getByRole('button', { name: 'Oturumu kapat' }).click()
          await mine.getByLabel('Cep telefonu').waitFor()
          if (extraTab) {
            await extraTab.getByLabel('Cep telefonu').waitFor()
            await extraTab.close()
          }
          await mine.reload()
          await mine.getByLabel('Cep telefonu').waitFor()
        } finally { await otherDevice.close() }
        console.log(`Chrome ${width}px: rezervasyon, ikinci tarayıcı, OTP, yenileme, iptal, çıkış ve taşma kontrolü geçti.`)
      } finally { await context.close() }
    }
  } finally { await browser.close() }
}

main().catch(error => { console.error(error); process.exitCode = 1 })
