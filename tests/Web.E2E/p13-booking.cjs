const {chromium}=require('playwright');
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path');
async function chooseBooking(page, date, time) {
 await page.getByRole('heading',{name:'Hizmet seçin'}).waitFor();
 await page.locator('input[name=service]').first().check();await page.getByRole('button',{name:'Devam et',exact:true}).click();
 await page.locator('input[name=member]').first().check();await page.getByRole('button',{name:'Devam et',exact:true}).click();
 if(date) await page.getByLabel('Tarih seçin').fill(date);
 if(time) await page.locator('label').filter({has:page.getByRole('radio',{name:time.replace(':','.'),exact:true})}).click();
 else await page.locator('input[name=time]').first().check();
 await page.getByRole('button',{name:'Devam et',exact:true}).click();
}
async function run(){
 const origin=process.env.WHATSAPP_TEST_ORIGIN;
 assert.ok(/^http:\/\/(localhost|127\.0\.0\.1):\d+$/.test(origin));
 const saveEvidence=process.env.FIRMA_MT06_NO_SCREENSHOTS!=='1';
 const out=path.resolve('.local/mt/public-booking-e2e');if(saveEvidence)await fs.mkdir(out,{recursive:true});
 const browser=await chromium.launch({channel:'chrome',headless:true});const external=[],writes=[],errors=[];
 try{
  const context=await browser.newContext();await context.route('**/*',route=>{if(route.request().url().startsWith(origin+'/'))return route.continue();external.push(new URL(route.request().url()).hostname);return route.abort()});
  const page=await context.newPage();page.on('pageerror',error=>errors.push(error.message));
  await page.clock.install({time:new Date('2026-10-17T06:00:00Z')});
  page.on('request',request=>{if(request.method()==='POST')writes.push(new URL(request.url()).pathname)});
  await page.setViewportSize({width:390,height:900});await page.goto(origin+'/randevu');
  await chooseBooking(page);
  await page.getByLabel('Adınız ve soyadınız').fill('Sentetik Online Müşteri');await page.getByLabel('Cep telefonu').fill('05000000001');
  for(const width of [320,390,768,1280]){
   await page.setViewportSize({width,height:900});await page.evaluate(()=>document.fonts.ready);
   assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   assert.equal(await page.locator('[autocomplete=one-time-code]').count(),0);
   if(saveEvidence)await page.screenshot({path:path.join(out,`booking-contact-${width}.png`),fullPage:true});
  }
  await page.getByRole('button',{name:'Devam et',exact:true}).click();
  await page.getByRole('heading',{name:'Son kontrol',exact:true}).waitFor();assert.equal(await page.locator('[autocomplete=one-time-code]').count(),0);
  for(const width of [320,390,768,1280]){
   await page.setViewportSize({width,height:900});assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   if(saveEvidence)await page.screenshot({path:path.join(out,`booking-review-${width}.png`),fullPage:true});
  }
  const response=page.waitForResponse(r=>r.url()===origin+'/api/public-booking/appointments'&&r.request().method()==='POST');
  await page.getByRole('button',{name:'Randevu talebi gönder',exact:true}).click();const created=await response;assert.equal(created.status(),201);const result=await created.json();
  await page.getByRole('heading',{name:'İşletme onayı bekleniyor',exact:true}).waitFor();
  await page.getByText('WhatsApp bağlantısı kullanıma açık değil. Randevunuz etkilenmez.',{exact:true}).waitFor();
  assert.ok(writes.includes('/api/public-booking/appointments'));assert.equal(writes.some(x=>/verification|whatsapp/.test(x)),false);
  for(const width of [320,390,768,1280]){
   await page.setViewportSize({width,height:900});await page.evaluate(()=>document.fonts.ready);assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
   const targets=await page.getByRole('button').evaluateAll(nodes=>nodes.map(n=>({text:n.textContent,width:n.getBoundingClientRect().width,height:n.getBoundingClientRect().height})));
   assert.ok(targets.every(n=>n.height>=44&&n.width>=44),JSON.stringify({width,targets}));
   if(saveEvidence)await page.screenshot({path:path.join(out,`booking-result-${width}.png`),fullPage:true});
  }
  const owner=await browser.newContext();await owner.addCookies(process.env.WHATSAPP_TEST_COOKIE.split('; ').map(pair=>{const i=pair.indexOf('=');return{name:pair.slice(0,i),value:pair.slice(i+1),url:origin}}));
  await owner.route('**/*',route=>{if(route.request().url().startsWith(origin+'/'))return route.continue();external.push(new URL(route.request().url()).hostname);return route.abort()});
  const panel=await owner.newPage();await panel.clock.install({time:new Date('2026-10-17T06:00:00Z')});await panel.setViewportSize({width:1280,height:900});
  await panel.goto(origin+'/yonetim/randevular?tarih=2026-10-17');await panel.getByText('Sentetik Online Müşteri',{exact:true}).waitFor();
  if(saveEvidence)await panel.screenshot({path:path.join(out,'owner-sees-booking-1280.png'),fullPage:true});
  assert.deepEqual(errors,[]);assert.deepEqual(external,[]);
  if(saveEvidence)await fs.writeFile(path.join(out,'report.json'),JSON.stringify({pass:true,scenario:'service-staff-time-contact-create-owner-panel',smsRequired:false,whatsappRequired:false,phoneVerified:false,ownerSawBooking:true,publicStatus:result.status,widths:[320,390,768,1280],externalRequests:0,realMetaCalls:0},null,2)+'\n');
 }finally{await browser.close()}
}
module.exports={chooseBooking};
if(require.main===module) run().catch(error=>{console.error(error.stack);process.exitCode=1});
