const {chromium}=require('playwright');
const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict');
async function run(){
 const origin=process.env.WHATSAPP_TEST_ORIGIN;
 assert.ok(/^http:\/\/(localhost|127\.0\.0\.1):\d+$/.test(origin),'Only loopback synthetic host is allowed');
 const out=path.resolve('.local/whatsapp-acceptance/browser'); await fs.mkdir(out,{recursive:true});
 const browser=await chromium.launch({channel:'chrome',headless:true});
 const checks=[],external=[]; let page;
 try{
  const context=await browser.newContext();
  const cookies=process.env.WHATSAPP_TEST_COOKIE.split('; ').map(pair=>{const index=pair.indexOf('=');return {name:pair.slice(0,index),value:pair.slice(index+1),url:origin}});
  await context.addCookies(cookies);
  await context.route('**/*',route=>{const url=route.request().url();if(url.startsWith(origin+'/'))return route.continue();external.push(new URL(url).hostname);return route.abort()});
  page=await context.newPage(); const errors=[];page.on('pageerror',e=>errors.push(e.message));
  for(const width of [320,390,768,1280]){
   await page.setViewportSize({width,height:1000});await page.goto(origin+'/yonetim/isletme/whatsapp-hatirlatmalari');
   await page.getByRole('heading',{name:'WhatsApp bağlantısı',exact:true}).waitFor();
   await page.getByRole('heading',{name:'Gönderim geçmişi',exact:true}).waitFor();await page.evaluate(()=>document.fonts.ready);
   assert.equal(await page.locator('[data-state]').count(),0);assert.ok((await page.locator('main').textContent()).includes('2 kayıt'));
   assert.equal(await page.getByRole('checkbox',{name:'WhatsApp hatırlatmalarını etkinleştir'}).isChecked(),true);
   const geometry=await page.evaluate(()=>({width:innerWidth,scroll:document.documentElement.scrollWidth}));assert.ok(geometry.scroll<=geometry.width,`Overflow at ${width}`);
   const smallTargets=await page.locator('main button:visible').evaluateAll(nodes=>nodes.filter(n=>{const r=n.getBoundingClientRect();return r.width<44||r.height<44}).length);assert.equal(smallTargets,0);
   await page.screenshot({path:path.join(out,`settings-${width}.png`),fullPage:true});checks.push({width,overflow:false,targets44:true,actualApi:true});
  }
  await page.getByRole('checkbox',{name:'WhatsApp hatırlatmalarını etkinleştir'}).uncheck();
  await page.getByRole('button',{name:'Ayarları kaydet',exact:true}).click();await page.getByText('Hatırlatma ayarları kaydedildi.',{exact:true}).waitFor();
  await page.getByRole('button',{name:'Bağlantıyı kaldır',exact:true}).waitFor();assert.equal(await page.getByRole('checkbox',{name:'WhatsApp hatırlatmalarını etkinleştir'}).isChecked(),false);
  await page.getByRole('button',{name:'Bağlantıyı kaldır',exact:true}).click();
  assert.equal(await page.getByRole('button',{name:'Vazgeç',exact:true}).evaluate(n=>n.parentElement.parentElement===document.activeElement),true,'Confirmation receives focus');
  await page.getByRole('button',{name:'Vazgeç',exact:true}).click();
  assert.equal(await page.getByRole('button',{name:'Bağlantıyı kaldır',exact:true}).isVisible(),true);
  assert.equal(await page.getByRole('button',{name:'Bağlantıyı kaldır',exact:true}).evaluate(n=>n===document.activeElement),true,'Cancel restores focus');
  await page.keyboard.press('Tab');assert.equal(await page.getByRole('checkbox',{name:'WhatsApp hatırlatmalarını etkinleştir'}).evaluate(n=>n===document.activeElement),true,'Keyboard reaches reminder control');
  await page.evaluate(()=>document.documentElement.style.fontSize='200%');await page.getByRole('heading',{name:'Otomatik hatırlatma',exact:true}).waitFor({state:'visible'});
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'Text200 overflow');
  await page.screenshot({path:path.join(out,'text-200.png'),fullPage:true});
  const guestContext=await browser.newContext();
  await guestContext.route('**/*',route=>{const url=route.request().url();if(url.startsWith(origin+'/'))return route.continue();external.push(new URL(url).hostname);return route.abort()});
  const guest=await guestContext.newPage();guest.on('pageerror',e=>errors.push(e.message));
  const publicChecks=[];
  for(const width of [320,390,768,1280]){
   await guest.setViewportSize({width,height:1000});
   await guest.goto(origin+`/randevu/sonuc/${process.env.WHATSAPP_GUEST_APPOINTMENT}#erisim=${process.env.WHATSAPP_GUEST_TOKEN}`);
   await guest.getByRole('heading',{name:'Randevunuz onaylandı',exact:true}).waitFor();
   const consent=guest.getByRole('button',{name:'WhatsApp izin kodunu hazırla'});
   await consent.waitFor();await guest.evaluate(()=>document.fonts.ready);assert.equal(await guest.locator('input[type=checkbox]').count(),0);
   await guest.waitForFunction(()=>location.hash==='');
   assert.ok(await guest.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),`Consent overflow ${width}`);
   assert.ok(await guest.getByRole('button',{name:'WhatsApp izin kodunu hazırla'}).evaluate(n=>n.getBoundingClientRect().height>=44),'Consent touch target');
   await guest.screenshot({path:path.join(out,`consent-${width}.png`),fullPage:true});
   publicChecks.push({surface:'consent',width,overflow:false,unchecked:true,actualApi:true});
  }
  await guest.getByRole('button',{name:'WhatsApp izin kodunu hazırla'}).click();
  const consentMessage=await guest.locator('code').innerText();
  assert.equal(await guest.getByText('Bu randevu için WhatsApp izniniz gelen mesajla doğrulandı.',{exact:true}).count(),0);
  const payload=JSON.stringify({object:'whatsapp_business_account',entry:[{id:'200',changes:[{field:'messages',value:{metadata:{phone_number_id:'300'},contacts:[{wa_id:'905000000001'}],messages:[{from:'905000000001',id:'wamid.browser-proof',type:'text',timestamp:String(Date.parse('2026-10-17T06:00:00Z')/1000),text:{body:consentMessage}}]}}]}]});
  const signature=require('node:crypto').createHmac('sha256','synthetic-app-secret-32-characters').update(payload).digest('hex');
  const proof=await guestContext.request.post(origin+'/api/whatsapp-reminders/webhook',{data:payload,headers:{'Content-Type':'application/json','X-Hub-Signature-256':'sha256='+signature}});assert.equal(proof.status(),200);
  await guest.getByRole('button',{name:'İzin durumunu yenile'}).click();await guest.getByText('Bu randevu için WhatsApp izniniz gelen mesajla doğrulandı.',{exact:true}).waitFor();
  for(const width of [320,390,768,1280]){
   await guest.setViewportSize({width,height:1000});
   await guest.goto(origin+`/hatirlatma/${process.env.WHATSAPP_VIEW_JOB}#${process.env.WHATSAPP_VIEW_TOKEN}`);
   await guest.getByRole('button',{name:'WhatsApp iznimi geri al'}).waitFor();await guest.evaluate(()=>document.fonts.ready);
   await guest.waitForFunction(()=>location.hash==='');
   assert.ok(await guest.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),`Reminder view overflow ${width}`);
   assert.ok(await guest.getByRole('button',{name:'WhatsApp iznimi geri al'}).evaluate(n=>n.getBoundingClientRect().height>=44),'Revoke touch target');
   await guest.screenshot({path:path.join(out,`view-${width}.png`),fullPage:true});publicChecks.push({surface:'reminderView',width,overflow:false,actualApi:true});
  }
  await guest.getByRole('button',{name:'WhatsApp iznimi geri al'}).click();await guest.getByText('Bu randevu için WhatsApp izniniz geri alındı.',{exact:true}).waitFor();
  await guest.goto(origin+`/hatirlatma/${process.env.WHATSAPP_VIEW_JOB}`);await guest.reload();await guest.getByText('Bağlantı yetkisi bulunamadı.',{exact:false}).waitFor();
  assert.deepEqual(errors,[]);assert.deepEqual(external,[]);
  const reportFile=path.join(out,`report-${process.pid}.tmp`);
  await fs.writeFile(reportFile,JSON.stringify({pass:true,checks,publicChecks,realApiConsentSaved:true,realApiConsentRevoked:true,missingTokenDenied:true,realApiDisableKeptConnection:true,disconnectCancel:true,keyboardFocus:true,text200:true,externalRequests:0,metaCalls:0},null,2)+'\n');
  await fs.rename(reportFile,path.join(out,'report.json'));
  console.log(JSON.stringify({pass:true,screenshots:checks.length,realApiDisableKeptConnection:true}));
 }catch(error){if(page)await fs.writeFile(path.resolve('.local/whatsapp-acceptance/browser-failure.txt'),page.url()+'\n'+await page.locator('body').innerText());throw error}finally{await browser.close()}
}
async function tenantView() {
  let raw = ''
  for await (const chunk of process.stdin) raw += chunk
  const fixture = JSON.parse(raw)
  assert.ok(Number.isInteger(fixture.port) && fixture.port > 1024 && fixture.port < 65536)
  assert.ok(![8080, 9080, 9092, 56432].includes(fixture.port))
  assert.match(fixture.run, /^[a-f0-9]{32}$/)
  const origin = `http://randevu.firma.test:${fixture.port}`
  const panel = `http://panel.firma.test:${fixture.port}`
  const out = path.resolve('.local', `mt05c-screens-${fixture.run}`)
  await fs.mkdir(out, { recursive: false })
  const browser = await chromium.launch({ channel: 'chrome', args: [
    '--host-resolver-rules=MAP randevu.firma.test 127.0.0.1, MAP panel.firma.test 127.0.0.1',
    '--no-proxy-server', '--disable-background-networking',
  ] })
  try {
    const context = await browser.newContext()
    const blocked = [], errors = [], apiResponses = []
    await context.route('**/*', route => {
      const url = new URL(route.request().url())
      if (url.origin === origin || url.origin === panel) return route.continue()
      blocked.push(url.hostname)
      return route.abort()
    })
    const page = await context.newPage()
    page.on('pageerror', () => errors.push('pageerror'))
    page.on('response', response => {
      const name = new URL(response.url()).pathname
      if (name.includes('/api/appointments/')) apiResponses.push([name.endsWith('/reminder') ? 'reminder' : 'appointment', response.status()])
    })
    await context.addCookies(fixture.ownerCookies.map(pair => {
      const separator = pair.indexOf('=')
      return { name: pair.slice(0, separator), value: pair.slice(separator + 1), url: panel, httpOnly: true }
    }))
    const checks = [
      [origin + fixture.consent, 'WhatsApp hatırlatma tercihi', 'WhatsApp iznimi geri al', 'izin'],
      [origin + fixture.reminder, 'Randevu detayınız', 'WhatsApp iznimi geri al', 'hatirlatma'],
      [panel + fixture.reset, 'İşletme sahibi parola sıfırlama', null, 'parola'],
      [panel + fixture.settings, 'WhatsApp bağlantısı', 'Bağlantıyı kaldır', 'ayarlar'],
      [panel + fixture.appointment, 'WhatsApp hatırlatması', null, 'randevu'],
      [panel + fixture.verification, 'Hesap e-postasını doğrula', null, 'eposta'],
    ]
    for (const [link, heading, name, file] of checks) {
      console.log('Testing synthetic browser surface ' + file)
      await page.setViewportSize({ width: 1280, height: 950 })
      await page.goto(link, { waitUntil: 'domcontentloaded' })
      for (const width of [1280, 320, 390]) {
        await page.setViewportSize({ width, height: 950 })
        try {
          await page.getByRole('heading', { name: heading, exact: true }).waitFor({ timeout: 8000 })
        } catch {
          console.error(JSON.stringify({ surface: file, width, api: apiResponses.slice(-8),
            reminderSection: await page.locator('#appointment-reminder-title').textContent({ timeout: 1000 }).catch(() => null),
            alerts: await page.getByRole('alert').count() }))
          await page.screenshot({ path: path.join(out, `failed-${file}-${width}.png`), fullPage: true })
          throw new Error('Tenant screen was not verified')
        }
        await page.waitForFunction(() => !location.hash)
        if (name) {
          const action = page.getByRole('button', { name, exact: true })
          await action.waitFor({ timeout: 8000 })
          const target = await action.boundingBox()
          assert.ok(target.width >= 44 && target.height >= 44, `${file} ${width} px touch target`)
        }
        await page.evaluate(() => document.fonts.ready)
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${file} ${width} px overflow`)
        await page.screenshot({ path: path.join(out, `${file}-${width}.png`), fullPage: true })
      }
    }
    await page.goto(panel + fixture.verification)
    await page.getByRole('button', { name: 'E-postamı doğrula', exact: true }).click()
    await page.getByText('Hesap e-postanız doğrulandı. Hesabınıza dönebilirsiniz.', { exact: true }).waitFor({ timeout: 8000 })
    await page.goto(origin + fixture.reminder)
    await page.getByRole('button', { name: 'WhatsApp iznimi geri al' }).click()
    await page.getByText('Bu randevu için WhatsApp izniniz geri alındı.', { exact: true }).waitFor({ timeout: 8000 })
    await page.goto(origin + fixture.reminder.replace('/mt05a-a/', '/mt05a-b/'))
    await page.getByRole('alert').waitFor({ timeout: 8000 })
    assert.equal(await page.getByRole('button', { name: 'WhatsApp iznimi geri al' }).count(), 0)
    assert.deepEqual(errors, [])
    assert.deepEqual(blocked, [])
  } finally {
    await browser.close()
  }
}

(process.argv[2] === 'tenant-view' ? tenantView() : run()).catch(error => {
  // Tenant fixture links contain bearer fragments. Keep browser failure output free of URLs.
  console.error(process.argv[2] === 'tenant-view' ? error.name + ': ' + (error.message.includes('touch target') ? error.message.split('\n')[0] : 'Tenant browser check failed') : error.stack)
  process.exitCode = 1
})
