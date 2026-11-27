const {chromium}=require('../../../../tests/Web.E2E/node_modules/playwright');
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const base='http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/',output=path.join(__dirname,'evidence');
(async()=>{
 for(const target of ['http://127.0.0.1:5184/deploy/.env',base+'%2e%2e%2f%2e%2e%2f%2e%2e%2f%2e%2e%2fdeploy/.env','http://127.0.0.1:5184/src/Web/package.json'])assert.equal((await fetch(target)).status,403,'Only canonical allowed paths may be served');
 const browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})});
 const checks=[];
 try{
  const page=await browser.newPage({reducedMotion:'reduce'});let api=0;page.on('request',r=>{if(new URL(r.url()).pathname.startsWith('/api/'))api++});
  for(const screen of ['services','service-edit','day','appointment-new']){
   await page.setViewportSize({width:1280,height:1000});await page.goto(base+'index.html?screen='+screen);await page.evaluate(()=>document.fonts.ready);await page.screenshot({path:path.join(output,screen+'-1280.png'),fullPage:true});
  }
  for(const width of [390,1440]){
   await page.setViewportSize({width,height:1000});await page.goto(base+'index.html?screen=service-edit&state=error');await page.evaluate(()=>document.fonts.ready);
   await page.locator('#service-price-feedback').evaluate(el=>{el.textContent='Bu uzun doğrulama açıklaması, alanın yanında okunmalı ve aşağıdaki işlemlerle çakışmamalıdır. '.repeat(5)});
   const bounds=await page.evaluate(()=>({error:document.querySelector('#service-price-feedback').getBoundingClientRect().bottom,actions:document.querySelector('.action-bar').getBoundingClientRect().top,overflow:document.documentElement.scrollWidth-innerWidth}));
   assert.ok(bounds.error<=bounds.actions);assert.ok(bounds.overflow<=0,'No positive horizontal overflow');checks.push({kind:'long validation/helper text',width,...bounds});
   if(width===390)await page.screenshot({path:path.join(output,'service-error-long-390.png'),fullPage:true});
  }
  await page.goto(base+'index.html?screen=appointment-new');const options=await page.locator('#appointment-service option').allTextContents();assert.equal(options.length,4);assert.ok(!options.includes('Sakal tıraşı'));checks.push({kind:'inactive service excluded from new appointment choices',pass:true});
  await page.goto(base+'index.html?screen=service-edit&state=empty');assert.equal(await page.locator('form').count(),0);checks.push({kind:'missing service never replaced with fixture record',pass:true});
  await page.goto(base+'index.html?screen=booking');await page.locator('input[name=booking-service]').nth(1).check();assert.equal(await page.locator('#booking-summary-service').textContent(),'Saç ve sakal');await page.getByRole('button',{name:'Devam et',exact:true}).click();assert.equal(await page.locator('#booking-summary-service').textContent(),'Saç ve sakal');checks.push({kind:'local booking choice and summary stay in sync',pass:true});
  await page.goto(base+'index.html?screen=mfa');await page.getByRole('link',{name:'Kurtarma kodu kullan',exact:true}).click();assert.equal(await page.locator('label[for=mfa-code]').textContent(),'Tek kullanımlık kurtarma kodu');await page.getByRole('link',{name:'Doğrulama kodu kullan',exact:true}).click();assert.equal(await page.locator('#mfa-code').getAttribute('maxlength'),'6');checks.push({kind:'recovery/code preview toggles both ways',pass:true});
  for(const screen of ['services','service-edit','day','appointment-new','login'])for(const mode of ['desktop','mobile']){
   await page.goto(base+'comparison.html');await page.locator('#compare-screen').selectOption(screen);await page.locator('#compare-width').selectOption(mode);await page.waitForFunction(()=>[...document.images].every(img=>img.complete&&img.naturalWidth>0));checks.push({kind:'before/after image availability',screen,mode,pass:true});
  }
  for(const screen of ['appointment-new','booking']){
   await page.setViewportSize({width:390,height:1000});await page.goto(base+'index.html?screen='+screen);
   const details=page.locator('.responsive-details'),summary=details.locator('summary');assert.equal(await details.evaluate(x=>x.open),false);
   await summary.focus();assert.notEqual(await summary.evaluate(x=>getComputedStyle(x).outlineStyle),'none');await page.keyboard.press('Enter');assert.equal(await details.evaluate(x=>x.open),true);
   await page.keyboard.press('Enter');assert.equal(await details.evaluate(x=>x.open),false);checks.push({kind:'mobile secondary summary opens/closes with keyboard and visible focus',screen,pass:true});
   await page.setViewportSize({width:1440,height:1000});await page.reload();assert.equal(await details.evaluate(x=>x.open),true);checks.push({kind:'desktop secondary summary initially expanded',screen,pass:true});
  }
  assert.equal(api,0);fs.writeFileSync(path.join(output,'extra-checks.json'),JSON.stringify({passed:true,scope:'Prototype semantics/long copy/comparison and static-server guard',apiCalls:api,checks},null,2));console.log(JSON.stringify({passed:true,checks:checks.length,apiCalls:api}));
 }finally{await browser.close()}
})().catch(error=>{console.error(error);process.exitCode=1});
