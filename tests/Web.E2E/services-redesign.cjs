// Dedicated synthetic fixture only. Real API CRUD; injected read faults are labelled separately.
const {chromium}=require('./node_modules/playwright'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto')
const final=process.env.PAGINATION_V2==='true',origin=final?'http://127.0.0.1:6190':'http://127.0.0.1:9098',reference='http://127.0.0.1:6184/docs/ui-redesign/previews/v2-overhaul/',widths=[360,390,768,1024,1440,1920]
const output=path.resolve(__dirname,'../../docs/ui-redesign/previews/services-phase2'+(final?'/final':''));fs.mkdirSync(output,{recursive:true})
const report={pass:false,realAPI:true,synthetic:true,widths,images:[],checks:[],api:[],errors:[],measures:[],comparisons:[],contrastSamples:0,minContrast:Infinity}
const delay=ms=>new Promise(r=>setTimeout(r,ms))
async function windowReset(){console.log('Sentetik hizmet API limit penceresi bekleniyor.');await delay(30500);await delay(30500)}
function totp(key){let v=0,bits=0;const bytes=[];for(const ch of key){v=(v<<5)|'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(ch);bits+=5;if(bits>=8){bits-=8;bytes.push((v>>bits)&255)}}const c=Buffer.alloc(8);c.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));const h=crypto.createHmac('sha1',Buffer.from(bytes)).update(c).digest(),o=h[19]&15;return String((h.readUInt32BE(o)&0x7fffffff)%1000000).padStart(6,'0')}
async function post(ctx,url,data){const csrf=await ctx.request.get(origin+'/api/auth/csrf');assert.equal(csrf.status(),200);const r=await ctx.request.post(origin+url,{data,headers:{'X-CSRF-TOKEN':(await csrf.json()).token}});report.api.push({url,status:r.status()});return r}
async function get(ctx,url){const r=await ctx.request.get(origin+url);assert.equal(r.status(),200,url);return r.json()}
async function ready(page){await page.evaluate(()=>document.fonts.ready);await page.waitForLoadState('networkidle')}
async function capture(page,name,refScreen=null,{pending=false,source='real-api'}={}){
 for(const width of widths){
  await page.setViewportSize({width,height:1000});await page.mouse.move(0,0);if(pending)await page.evaluate(()=>document.fonts.ready);else await ready(page)
  const m=await page.evaluate(()=>{
   const visible=x=>x.checkVisibility()&&x.getBoundingClientRect().width>0,main=document.querySelector('#management-main'),box=main.getBoundingClientRect()
   const controls=[...main.querySelectorAll('input,select')].filter(visible).map(x=>({id:x.id,height:x.getBoundingClientRect().height,width:x.getBoundingClientRect().width,inPager:!!x.closest('nav')}))
   const escaping=[...main.querySelectorAll('input,select,form,li,a[data-navigation]')].filter(visible).filter(x=>{const b=x.getBoundingClientRect();return b.left<box.left-1||b.right>box.right+1}).map(x=>x.tagName+':'+x.id)
   const pagerEscapes=[...main.querySelectorAll('nav[aria-label]')].filter(visible).flatMap(nav=>{const a=nav.getBoundingClientRect();return [...nav.querySelectorAll('button,select')].filter(visible).filter(x=>{const b=x.getBoundingClientRect();return b.left<a.left-1||b.right>a.right+1}).map(x=>x.getAttribute('aria-label'))})
   const prices=[...main.querySelectorAll('li strong+div>span:last-child')].filter(visible).map(x=>{const r=x.getBoundingClientRect();return {right:r.right,scroll:x.scrollWidth,client:x.clientWidth,nowrap:getComputedStyle(x).whiteSpace}})
   const text=[...main.querySelectorAll('h1,h2,h3,p,label,strong,[data-active],button>span,a[data-navigation]>span')].filter(x=>visible(x)&&x.textContent.trim()&&!x.closest(':disabled,[aria-disabled=true]'))
   const rgb=s=>s.match(/[\d.]+/g).map(Number),lum=c=>c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4}).reduce((s,v,i)=>s+v*[.2126,.7152,.0722][i],0)
   const contrasts=text.map(x=>{let n=x,bg='rgb(245,245,247)';while(n){const c=getComputedStyle(n).backgroundColor;if(rgb(c)[3]!==0){bg=c;break}n=n.parentElement}const a=lum(rgb(getComputedStyle(x).color)),b=lum(rgb(bg));return {text:x.textContent.slice(0,45),ratio:(Math.max(a,b)+.05)/(Math.min(a,b)+.05)}})
   return {overflow:document.documentElement.scrollWidth-innerWidth,escaping,pagerEscapes,controls,prices,contrasts,h1Font:getComputedStyle(main.querySelector('h1')).fontFamily,bodyFont:getComputedStyle(main).fontFamily}
  })
  assert.ok(m.overflow<=0,name+' document overflow '+width);assert.deepEqual(m.escaping,[],name+' controls escape '+width);assert.deepEqual(m.pagerEscapes,[],name+' pager escapes '+width)
  for(const c of m.controls)assert.ok(Math.abs(c.height-(width<=900?44:c.inPager?36:40))<1,`${name} ${c.id} control size ${width}: ${c.height}`)
  for(const p of m.prices){assert.equal(p.nowrap,'nowrap');assert.ok(p.scroll<=p.client+1,name+' price clipping '+width)}
  if(width>=1024&&m.prices.length)assert.ok(Math.max(...m.prices.map(p=>p.right))-Math.min(...m.prices.map(p=>p.right))<1,'aligned price column')
  for(const c of m.contrasts)assert.ok(c.ratio>=4.5,name+' text contrast '+width+' '+c.text+' '+c.ratio)
  assert.match(m.h1Font,/Bricolage/);assert.match(m.bodyFont,/Onest/)
  report.contrastSamples+=m.contrasts.length;report.minContrast=Math.min(report.minContrast,...m.contrasts.map(c=>c.ratio));report.measures.push({name,width,...m,contrasts:undefined})
  const file=`${name}-${width}.png`;await page.screenshot({path:path.join(output,file),fullPage:await page.locator('dialog[open]').count()===0});report.images.push({name,width,file,source})
  if(refScreen){
   const actualGeometry=await page.evaluate(kind=>{const card=kind==='services'?document.querySelector('main ul').parentElement:document.querySelector('form[aria-label="Hizmet ekle"],form[aria-label="Hizmeti düzenle"]'),h=document.querySelector('main h1'),r=card.getBoundingClientRect(),input=card.querySelector('input'),row=card.querySelector('li'),helper=kind==='services'?null:card.parentElement.children[1];return {width:r.width,radius:getComputedStyle(card).borderRadius,background:getComputedStyle(card).backgroundColor,titleGap:r.top-h.getBoundingClientRect().bottom,sectionGap:r.top-h.parentElement.parentElement.getBoundingClientRect().bottom,fontSize:getComputedStyle(h).fontSize,inputHeight:input?.getBoundingClientRect().height,rowHeight:row?.getBoundingClientRect().height,helperWidth:helper?.getBoundingClientRect().width}},refScreen);
   const ref=await page.context().browser().newPage({viewport:{width,height:1000},reducedMotion:'reduce'});await ref.goto(reference+'index.html?screen='+refScreen);await ref.evaluate(()=>{document.querySelector('.review-bar').hidden=true});await ref.evaluate(()=>document.fonts.ready);const refFile=`reference-${name}-${width}.png`;await ref.screenshot({path:path.join(output,refFile),fullPage:true});const referenceGeometry=await ref.evaluate(kind=>{const card=document.querySelector(kind==='services'?'.list-surface':'form'),h=document.querySelector('h1'),r=card.getBoundingClientRect(),input=card.querySelector('input'),row=card.querySelector('li'),helper=kind==='services'?null:document.querySelector('.form-layout aside');return {width:r.width,radius:getComputedStyle(card).borderRadius,background:getComputedStyle(card).backgroundColor,titleGap:r.top-h.getBoundingClientRect().bottom,sectionGap:r.top-h.parentElement.parentElement.getBoundingClientRect().bottom,fontSize:getComputedStyle(h).fontSize,inputHeight:input?.getBoundingClientRect().height,rowHeight:row?.getBoundingClientRect().height,helperWidth:helper?.getBoundingClientRect().width}},refScreen);
   assert.equal(actualGeometry.radius,referenceGeometry.radius,'reference card radius');assert.equal(actualGeometry.background,referenceGeometry.background,'reference white surface');assert.equal(actualGeometry.fontSize,referenceGeometry.fontSize,'reference heading scale '+name+' '+width);assert.ok(Math.abs(actualGeometry.sectionGap-referenceGeometry.sectionGap)<1.1,'reference description/card spacing '+name+' '+width);
   assert.ok(Math.abs(actualGeometry.width-referenceGeometry.width)<16,'reference card width; prototype reserves15px scrollbar gutter');if(actualGeometry.inputHeight)assert.equal(actualGeometry.inputHeight,referenceGeometry.inputHeight,'reference input height');if(actualGeometry.rowHeight)assert.ok(Math.abs(actualGeometry.rowHeight-referenceGeometry.rowHeight)<1.1,'reference row density');
   report.comparisons.push({name,width,actual:file,reference:refFile,actualGeometry,referenceGeometry});await ref.close()}
 }
}
module.exports={capture,ready,post,get,totp,report,output,origin,windowReset};
if(require.main===module) (async()=>{
 const browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})})
 try{
  const owner=await browser.newContext(),page=await owner.newPage(),guest=await browser.newContext();page.on('pageerror',e=>report.errors.push(e.message))
  assert.equal((await post(owner,'/api/auth/login',{email:'owner@example.test',password:'Synthetic!Owner123'})).status(),204)
  const setup=await post(owner,'/api/auth/mfa/setup',{password:'Synthetic!Owner123'});assert.equal(setup.status(),200);const key=(await setup.json()).key
  assert.equal((await post(owner,'/api/auth/mfa/enable',{password:'Synthetic!Owner123',code:totp(key)})).status(),200)
  assert.equal((await post(owner,'/api/auth/login',{email:'owner@example.test',password:'Synthetic!Owner123'})).status(),202)
  assert.equal((await post(owner,'/api/auth/mfa/login',{code:totp(key)})).status(),204)
  const profile=await get(owner,'/api/business-profile/');assert.equal((await post(owner,'/api/business-profile/',{...profile,name:'Örnek işletme',phone:null,email:null,address:null})).status(),200)
  await page.goto(origin+'/yonetim/hizmetler');await page.getByText('Bu sayfada hizmet yok.',{exact:false}).waitFor();await capture(page,'empty')
  const items=[]
  for(const [name,durationMinutes,price] of [['Saç kesimi',30,'350.00'],['Saç ve sakal',45,'500.00'],['Saç bakımı',45,'600.00'],['Sakal tıraşı',15,'250.00'],['Saç boyama',90,'1200.00']]){const r=await post(owner,'/api/services/',{id:crypto.randomUUID(),name,durationMinutes,price});assert.equal(r.status(),201);items.push(await r.json())}
  assert.equal((await post(owner,`/api/services/${items[3].id}/status`,{version:items[3].version,isActive:false})).status(),200)
  await page.reload();await page.getByRole('link',{name:'Saç kesimi hizmetini düzenle',exact:true}).waitFor();await capture(page,'list','services')
  await page.getByRole('link',{name:'Yeni hizmet',exact:true}).click();await page.locator('#service-name').waitFor();await capture(page,'create','service-new')
  await page.getByRole('link',{name:'Listeye dön',exact:true}).click();await page.getByRole('link',{name:'Saç kesimi hizmetini düzenle',exact:true}).click();await page.locator('#service-name').waitFor();await ready(page);await capture(page,'edit','service-edit')
  let current=await get(owner,`/api/services/${items[0].id}`)
  const longName='Uzun hizmet adı örneği: kişiye özel kesim, bakım ve şekillendirme uygulaması'
  let r=await post(owner,`/api/services/${current.id}`,{name:longName,durationMinutes:1440,price:'999999.99',version:current.version});assert.equal(r.status(),200);current=await r.json()
  await page.goto(origin+'/yonetim/hizmetler');await ready(page);await capture(page,'long-large-price')
  r=await post(owner,`/api/services/${current.id}`,{name:items[0].name,durationMinutes:30,price:'350.00',version:current.version});assert.equal(r.status(),200)
  report.checks.push('real empty/normal/create/edit/long-name/max-price at six widths; three prototype comparisons at identical widths')
  await windowReset()
  await page.goto(origin+'/yonetim/hizmetler/yeni');await page.locator('#service-name').waitFor();await page.getByRole('button',{name:'Kaydet',exact:true}).click();assert.equal(await page.locator('#service-name').evaluate(x=>x===document.activeElement),true)
  await capture(page,'validation')
  await page.locator('#service-name').fill('Sentetik UI hizmeti');await page.locator('#service-duration').fill('45');await page.locator('#service-price').fill('1,005');await page.getByRole('button',{name:'Kaydet',exact:true}).click();assert.equal(await page.locator('#service-price').getAttribute('aria-invalid'),'true')
  await page.locator('#service-price').fill('499,99');const saved=page.waitForResponse(r=>r.url().endsWith('/api/services/')&&r.request().method()==='POST');await page.getByRole('button',{name:'Kaydet',exact:true}).click();r=await saved;assert.equal(r.status(),201);let created=await r.json();await page.getByRole('heading',{name:'Hizmetler',exact:true,level:1}).waitFor();assert.equal((await get(owner,`/api/services/${created.id}`)).price,'499.99')
  await page.getByRole('link',{name:'Sentetik UI hizmeti hizmetini düzenle',exact:true}).click();await ready(page);await page.locator('#service-name').fill('Güncellenmiş UI hizmeti');await page.getByRole('button',{name:'Kaydet',exact:true}).click();await page.getByRole('heading',{name:'Hizmetler',exact:true,level:1}).waitFor();await page.getByRole('link',{name:'Güncellenmiş UI hizmeti hizmetini düzenle',exact:true}).click();await ready(page)
  await page.getByRole('button',{name:'Pasifleştir',exact:true}).click();const dialog=page.getByRole('dialog',{name:'Hizmet durum değişikliği onayı',exact:true});assert.equal(await dialog.evaluate(x=>x.matches(':modal')),true);assert.equal(await page.evaluate(()=>getComputedStyle(document.body).overflow),'hidden');await capture(page,'status-confirm')
  await page.keyboard.press('Escape');assert.equal(await page.locator('dialog[open]').count(),0);assert.equal(await page.getByRole('button',{name:'Pasifleştir',exact:true}).evaluate(x=>x===document.activeElement),true)
  await page.getByRole('button',{name:'Pasifleştir',exact:true}).click();await page.getByRole('button',{name:'Durumu değiştir',exact:true}).click();await page.getByRole('button',{name:'Aktifleştir',exact:true}).waitFor();await capture(page,'inactive')
  assert.equal((await get(owner,`/api/services/${created.id}`)).isActive,false)
  await page.getByRole('button',{name:'Aktifleştir',exact:true}).click();await page.getByRole('button',{name:'Durumu değiştir',exact:true}).click();await page.getByRole('button',{name:'Pasifleştir',exact:true}).waitFor()
  current=await get(owner,`/api/services/${created.id}`);r=await post(owner,`/api/services/${created.id}`,{name:current.name,durationMinutes:60,price:'500.00',version:current.version});assert.equal(r.status(),200)
  await page.locator('#service-price').fill('650,00');await page.getByRole('button',{name:'Kaydet',exact:true}).click();await page.getByRole('alert').waitFor();assert.equal(await page.locator('#service-price').inputValue(),'650,00');assert.equal(await page.getByRole('button',{name:'Kaydet',exact:true}).isDisabled(),true)
  page.once('dialog',d=>d.accept());await page.getByRole('button',{name:'Güncel kaydı yükle',exact:true}).click();await page.waitForFunction(()=>document.querySelector('#service-price').value==='500,00')
  await page.getByRole('button',{name:'Sil',exact:true}).click();await capture(page,'delete-confirm');
  let releaseDelete,enteredDelete,deleteCalls=0;const holdDelete=new Promise(r=>{releaseDelete=r}),deleteStarted=new Promise(r=>{enteredDelete=r}),deletePattern='**/api/services/'+created.id+'/delete';
  await page.route(deletePattern,async route=>{deleteCalls++;enteredDelete();await holdDelete;await route.continue()});
  const deleted=page.waitForResponse(r=>r.url().endsWith('/'+created.id+'/delete'));await page.getByRole('button',{name:'Hizmeti sil',exact:true}).evaluate(x=>{x.click();x.click()});await deleteStarted;await page.keyboard.press('Escape');assert.equal(await page.locator('dialog[open]').count(),1);await capture(page,'delete-pending',null,{pending:true,source:'real-api-held-write'});releaseDelete();assert.equal((await deleted).status(),204);assert.equal(deleteCalls,1);await page.unroute(deletePattern);await page.getByRole('heading',{name:'Hizmetler',exact:true,level:1}).waitFor();assert.equal((await owner.request.get(origin+`/api/services/${created.id}`)).status(),404)
  assert.equal((await post(owner,'/api/services/',{id:crypto.randomUUID(),name:'',durationMinutes:0,price:'-1.00'})).status(),400)
  report.checks.push('real validation/focus, exact decimal create/update, inactive/active, native confirmation/Escape/focus return,409 draft preservation/reload,204 delete and subsequent404,server400')
  await windowReset()
  for(let i=0;i<21;i++)assert.equal((await post(owner,'/api/services/',{id:crypto.randomUUID(),name:'Çok kayıt '+String(i).padStart(2,'0'),durationMinutes:30,price:'350.00'})).status(),201)
  await page.goto(origin+'/yonetim/hizmetler?boyut=10');await ready(page);await capture(page,'many')
  const pager=page.getByRole('navigation',{name:'Hizmet sayfaları',exact:true});await pager.getByRole('button',{name:'Sonraki sayfa',exact:true}).click();await ready(page);assert.equal(new URL(page.url()).searchParams.get('sayfa'),'2');await page.reload();await ready(page);assert.equal(new URL(page.url()).searchParams.get('sayfa'),'2')
  assert.equal(await page.getByLabel('Sayfadaki kayıt sayısı',{exact:true}).count(),1);await page.getByLabel('Sayfadaki kayıt sayısı',{exact:true}).selectOption('50');await ready(page);assert.equal(new URL(page.url()).searchParams.get('sayfa'),null);assert.equal(new URL(page.url()).searchParams.get('boyut'),'50')
  report.checks.push('real26 records, page-size control appears once, next/F5 and size resets page without changing API contract')
  const raw=await get(owner,'/api/services/?page=1')
  await page.route('**/api/services/**',route=>route.fulfill({status:500}));await page.goto(origin+'/yonetim/hizmetler');await page.getByRole('alert').waitFor();await capture(page,'read-error',null,{source:'injected-read-500'});await page.unroute('**/api/services/**')
  let release;const held=new Promise(resolve=>{release=resolve});await page.route('**/api/services/**',async route=>{await held;await route.fulfill({status:200,contentType:'application/json',body:JSON.stringify(raw)})});await page.goto(origin+'/yonetim/hizmetler');await page.getByText('Hizmetler yükleniyor…',{exact:true}).waitFor();await capture(page,'loading',null,{pending:true,source:'injected-held-read'});release();await ready(page);await page.unroute('**/api/services/**')
  await page.goto(origin+'/yonetim/hizmetler/'+crypto.randomUUID()+'/duzenle');await page.getByRole('alert').waitFor();assert.equal(await page.locator('#service-name').count(),0);await capture(page,'missing')
  const staff=await browser.newContext(),invitation=await post(owner,'/api/staff-invitations/',{email:'staff@example.test',verifiedRecipient:true});assert.equal(invitation.status(),200)
  assert.equal((await post(staff,'/api/staff-invitations/accept',{email:'staff@example.test',token:(await invitation.json()).token,password:'Synthetic!Staff123',confirmPassword:'Synthetic!Staff123'})).status(),204)
  assert.equal((await post(staff,'/api/auth/login',{email:'staff@example.test',password:'Synthetic!Staff123'})).status(),204);assert.equal((await staff.request.get(origin+'/api/services/')).status(),403)
  const staffPage=await staff.newPage();await staffPage.goto(origin+'/yonetim/hizmetler');await staffPage.getByRole('heading',{name:'Erişim izni yok',exact:true}).waitFor()
  assert.equal((await guest.request.get(origin+'/api/services/')).status(),401)
  report.checks.push('real missing404 has no fallback form; Staff403 and forbidden UI; guest401')
  assert.deepEqual(report.errors,[]);report.pass=true;console.log(JSON.stringify({pass:true,images:report.images.length,comparisons:report.comparisons.length,contrastSamples:report.contrastSamples,minContrast:report.minContrast,checks:report.checks.length}))
 }finally{fs.writeFileSync(path.join(output,'report.json'),JSON.stringify(report,null,2));await browser.close()}
})().catch(e=>{console.error(e.stack);process.exitCode=1})
