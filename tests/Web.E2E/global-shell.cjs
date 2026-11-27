// Isolated real ASP.NET/PostgreSQL fixture only; never the main Owner or production.
const {chromium}=require('./node_modules/playwright')
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto')
const origin='http://127.0.0.1:9097',phase=process.argv[2]
assert.ok(['before','after'].includes(phase),'Use before or after on the dedicated shell-test fixture')
const folder=path.resolve(__dirname,'../../.local/global-app-shell'),out=path.resolve(__dirname,'../../docs/ui-redesign/previews/global-shell',phase)
fs.mkdirSync(out,{recursive:true})
const widths=[360,390,768,1024,1440,1920],report={phase,realAPI:true,synthetic:true,widths,states:[],checks:[],errors:[],pass:false}
function totp(secret){let bits=0,value=0;const bytes=[];for(const ch of secret){value=(value<<5)|'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(ch);bits+=5;if(bits>=8){bits-=8;bytes.push((value>>bits)&255)}}const c=Buffer.alloc(8);c.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));const h=crypto.createHmac('sha1',Buffer.from(bytes)).update(c).digest(),o=h[19]&15;return String((h.readUInt32BE(o)&0x7fffffff)%1000000).padStart(6,'0')}
async function post(ctx,url,data){const csrf=await ctx.request.get(origin+'/api/auth/csrf');assert.equal(csrf.status(),200);return ctx.request.post(origin+url,{data,headers:{'X-CSRF-TOKEN':(await csrf.json()).token}})}
async function settle(page){await page.evaluate(()=>document.fonts.ready);await page.waitForLoadState('networkidle')}
async function inspect(page,name){
 for(const width of widths){
  await page.setViewportSize({width,height:1000});await settle(page)
  const m=await page.evaluate(()=>{
   const main=document.querySelector('#management-main'),top=document.querySelector('[data-app-topbar]')||document.querySelector('header'),nav=document.querySelector('#management-navigation'),r=main.getBoundingClientRect()
   const visible=el=>el.checkVisibility()&&el.getBoundingClientRect().width>0
   return {overflow:document.documentElement.scrollWidth-innerWidth,main:{x:r.x,width:r.width,right:r.right},topbarHeight:top.getBoundingClientRect().height,navColor:getComputedStyle(nav).backgroundColor,escaping:[...document.querySelectorAll('#management-main input,#management-main select,#management-main button,#management-main form')].filter(visible).filter(el=>{const a=el.getBoundingClientRect();return a.x<r.x-1||a.right>r.right+1}).map(el=>el.tagName+':'+el.id)}
  })
  assert.ok(m.overflow<=0,name+' horizontal overflow '+width);assert.deepEqual(m.escaping,[],name+' escaping controls '+width)
  if(phase==='after'){
   assert.equal(m.navColor,'rgb(53, 10, 16)');assert.ok(m.topbarHeight<=72,'compact topbar')
   if(width>900)assert.ok(m.main.width<=1280,'bounded content')
  }
  const file=name+'-'+width+'.png';await page.screenshot({path:path.join(out,file),fullPage:true});report.states.push({name,width,file,...m})
 }
}
(async()=>{
 const browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})})
 try{
  const owner=await browser.newContext(),staff=await browser.newContext(),guest=await browser.newContext(),page=await owner.newPage()
  page.on('pageerror',e=>report.errors.push(e.message))
  let key
  {
   assert.equal((await post(owner,'/api/auth/login',{email:'owner@example.test',password:'Synthetic!Owner123'})).status(),204)
   const setup=await post(owner,'/api/auth/mfa/setup',{password:'Synthetic!Owner123'});assert.equal(setup.status(),200);key=(await setup.json()).key
   assert.equal((await post(owner,'/api/auth/mfa/enable',{password:'Synthetic!Owner123',code:totp(key)})).status(),200)
   assert.equal((await post(owner,'/api/auth/login',{email:'owner@example.test',password:'Synthetic!Owner123'})).status(),202)
   assert.equal((await post(owner,'/api/auth/mfa/login',{code:totp(key)})).status(),204)
   const profile=await (await owner.request.get(origin+'/api/business-profile/')).json()
   assert.equal((await post(owner,'/api/business-profile/',{...profile,name:'Örnek işletme',phone:null,email:null,address:null})).status(),200)
   for(const [name,durationMinutes,price] of [['Saç kesimi',30,'350.00'],['Saç ve sakal',45,'500.00'],['Saç bakımı',45,'600.00'],['Saç boyama',90,'1200.00']])assert.equal((await post(owner,'/api/services/',{id:crypto.randomUUID(),name,durationMinutes,price})).status(),201)
   const invite=await post(owner,'/api/staff-invitations/',{email:'staff@example.test',verifiedRecipient:true});assert.equal(invite.status(),200)
   assert.equal((await post(staff,'/api/staff-invitations/accept',{email:'staff@example.test',token:(await invite.json()).token,password:'Synthetic!Staff123',confirmPassword:'Synthetic!Staff123'})).status(),204)
  }
  for(const [url,title,name] of [['/yonetim/hizmetler','Hizmetler','services'],['/yonetim/isletme','İşletme bilgileri','business'],['/yonetim/randevular','Randevular','appointments']]){
   await page.goto(origin+url);await page.getByRole('heading',{name:title,exact:true,level:1}).waitFor();await inspect(page,name)
  }
  await page.goto(origin+'/yonetim/hizmetler');await settle(page)
  for(const width of [360,390,768]){
   await page.setViewportSize({width,height:1000});await settle(page);await page.getByRole('button',{name:'Menü',exact:true}).click()
   if(phase==='after'){
    const drawer=page.getByRole('dialog',{name:'Yönetim menüsü'});assert.equal(await drawer.evaluate(x=>x.matches(':modal')),true)
    assert.equal(await page.evaluate(()=>document.body.style.overflow),'hidden')
    // Native modal permits the browser chrome focus sentinel (body), never background page controls.
    for(let i=0;i<16;i++){await page.keyboard.press('Tab');assert.equal(await drawer.evaluate(x=>x.contains(document.activeElement)||document.activeElement===document.body),true,'no background page focus')}
    await drawer.getByRole('button',{name:'Menüyü kapat'}).focus();await page.locator('main button').first().evaluate(x=>x.focus());assert.equal(await drawer.evaluate(x=>x.contains(document.activeElement)),true,'native inert background rejects programmatic focus')
   }
   await page.screenshot({path:path.join(out,'drawer-'+width+'.png'),fullPage:true})
   await page.keyboard.press('Escape');await settle(page)
   assert.equal(await page.getByRole('button',{name:'Menü',exact:true}).evaluate(x=>x===document.activeElement),true)
  }
  await page.setViewportSize({width:1440,height:1000});await settle(page)
  const routes=[...await page.locator('#management-navigation a[data-navigation]').evaluateAll(xs=>xs.map(a=>({href:a.getAttribute('href'),name:a.getAttribute('aria-label')})))]
  assert.equal(routes.length,10)
  for(const {href,name} of routes){await page.getByRole('navigation',{name:'Yönetim',exact:true}).getByRole('link',{name,exact:true}).click().catch(async error=>{if(name==='Değişiklik kayıtları')await page.getByRole('link',{name,exact:true}).click();else throw error});await settle(page);assert.equal(new URL(page.url()).pathname,href);assert.equal(await page.locator('#management-navigation a[aria-current=page]').count(),1)}
  report.checks.push('all 10 existing Owner routes and active menu')
  await page.goto(origin+'/yonetim/hizmetler?boyut=10');await settle(page);await page.reload();await settle(page);assert.equal(new URL(page.url()).search,'?boyut=10')
  await page.getByRole('button',{name:'Menüyü daralt',exact:true}).click();await page.getByRole('link',{name:'Hizmetler',exact:true}).focus();await page.keyboard.press('Escape');assert.equal(await page.getByRole('button',{name:'Menüyü genişlet',exact:true}).evaluate(x=>x===document.activeElement),true)
  if(phase==='after'){
   await page.setViewportSize({width:390,height:1000});await page.getByRole('button',{name:'Menü',exact:true}).click();await page.getByRole('link',{name:'Hizmetler',exact:true}).click();await settle(page);assert.equal(await page.locator('dialog[open]').count(),0);assert.equal(await page.locator('h1').evaluate(x=>x===document.activeElement),true)
   await page.getByRole('button',{name:'Menü',exact:true}).click();await page.setViewportSize({width:1024,height:1000});await settle(page);assert.equal(await page.locator('dialog[open]').count(),0);assert.notEqual(await page.evaluate(()=>document.body.style.overflow),'hidden')
  }
  assert.equal((await post(staff,'/api/auth/login',{email:'staff@example.test',password:'Synthetic!Staff123'})).status(),204)
  const staffPage=await staff.newPage();staffPage.on('pageerror',e=>report.errors.push(e.message))
  for(const route of ['/yonetim/hizmetler','/yonetim/randevular','/yonetim/abonelik']){await staffPage.goto(origin+route);await staffPage.getByRole('heading',{name:'Erişim izni yok',exact:true}).waitFor();assert.equal(await staffPage.locator('#management-navigation a[data-navigation]').count(),1)}
  assert.equal((await staff.request.get(origin+'/api/services/')).status(),403)
  await staffPage.goto(origin+'/yonetim/hesap');await staffPage.getByRole('heading',{name:'Hesap ve güvenlik',exact:true}).waitFor();await inspect(staffPage,'staff-security')
  assert.equal((await guest.request.get(origin+'/api/services/')).status(),401)
  const gp=await guest.newPage();await gp.goto(origin+'/yonetim/hizmetler');await gp.getByRole('heading',{name:'İşletme girişi',exact:true}).waitFor()
  assert.equal((await post(staff,'/api/auth/logout',{})).status(),204);assert.equal((await staff.request.get(origin+'/api/services/')).status(),401)
  report.checks.push('real MFA challenge/verify, Staff only permitted screen, direct forbidden routes and API403, guest401, logout revocation, F5/query preservation, collapse/Escape, drawer focus/resize')
  assert.deepEqual(report.errors,[]);report.pass=true;console.log(JSON.stringify({phase,pass:true,realAPI:true,states:report.states.length,errors:report.errors.length}))
 }finally{fs.writeFileSync(path.join(out,'report.json'),JSON.stringify(report,null,2));await browser.close()}
})().catch(e=>{console.error(e.stack);process.exitCode=1})
