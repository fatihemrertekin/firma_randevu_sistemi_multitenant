// Browser-controlled edge states are not real API acceptance.
const assert=require('node:assert/strict'),fs=require('node:fs/promises'),path=require('node:path')
const {chromium}=require('playwright'),{check}=require('./personnel-v2.cjs')
const errorsOnly=process.argv.includes('--errors')
const out=path.resolve('docs/ui-redesign/previews/personnel-phase5'),origin='http://127.0.0.1:5194'
const id=n=>'00000000-0000-4000-8000-'+String(n).padStart(12,'0')
const member={id:id(1),version:id(2),name:'Seda Yılmaz',isActive:true},long='Çok Uzun Personel Adı ve İki Soyadı '.repeat(3).slice(0,100)
const services=Array.from({length:50},(_,i)=>({id:id(200+i),version:id(300+i),name:i===0?'Uzun hizmet açıklaması ve kapsamlı saç bakım uygulaması '.repeat(2).slice(0,100):'Hizmet '+(i+1),durationMinutes:1440,price:'999999.99',currency:'TRY',isActive:i!==1}))
const days=Array.from({length:7},(_,day)=>({day,isClosed:day===6,opensAt:day===6?null:'09:00',closesAt:day===6?null:'19:00'}))
const cases=[['list-long','list','long'],['list-empty','list','empty'],['list-loading','list','loading'],['list-error','list','error'],['profile-long','profile','long'],['profile-confirmation','profile','confirmation'],['create-validation','create','validation'],['create-api-error','create','saveError'],['services-long','services','long'],['services-empty','services','empty'],['services-error','services','error'],['hours-validation','hours','validation'],['hours-passive','hours','passive'],['hours-empty','hours','empty']]
function contrastInPage(){
 const rgb=v=>v.match(/[\d.]+/g)?.map(Number),lum=c=>{const a=c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4});return .2126*a[0]+.7152*a[1]+.0722*a[2]},failures=[];let samples=0,min=99
 for(const el of document.querySelectorAll('main h1,main h2,main p,main label,main strong,main a span,main button span,main summary,main [data-active]')){
  if(!el.getClientRects().length||el.closest('button:disabled,[aria-disabled=true]')||getComputedStyle(el).clipPath!=='none')continue
  const s=getComputedStyle(el),fg=rgb(s.color);let bg,node=el
  while(node){const c=rgb(getComputedStyle(node).backgroundColor);if(c?.[3]!==0){bg=c;break}node=node.parentElement}if(!fg||!bg)continue
  const a=lum(fg),b=lum(bg),ratio=(Math.max(a,b)+.05)/(Math.min(a,b)+.05),large=parseFloat(s.fontSize)>=24||(parseFloat(s.fontSize)>=18.66&&Number(s.fontWeight)>=700)
  samples++;min=Math.min(min,ratio);if(ratio+.01<(large?3:4.5))failures.push({text:el.textContent.slice(0,60),ratio})
 }return {samples,min,failures}
}
async function run(){
 await fs.mkdir(path.join(out,'states'),{recursive:true});const browser=await chromium.launch({channel:'chrome',headless:true}),frames=[],a11y=[]
 try{for(const width of [360,390,768,1024,1440,1920]){for(const [name,screen,mode] of (errorsOnly?cases.filter(c=>['validation','saveError'].includes(c[2])):cases)){
  const context=await browser.newContext({viewport:{width,height:1000},reducedMotion:'reduce'}),page=await context.newPage(),errors=[];page.on('pageerror',e=>errors.push(e.message))
  const m={...member,name:mode==='long'?long:member.name,isActive:mode!=='passive'}
  await context.route(origin+'/api/**',async route=>{
   const u=new URL(route.request().url()),p=u.pathname
   if(p==='/api/auth/me')return route.fulfill({json:{email:'owner@example.test',mfaEnabled:true,ownerAccess:true,staffAccess:false}})
   if(p==='/api/business-profile/')return route.fulfill({json:{name:'Atölye Bakım Salonu',phone:null,email:null,address:null,version:id(4)}})
   if(p==='/api/subscription/access')return route.fulfill({json:{restrictionsApplied:false}})
   if(p==='/api/auth/csrf')return route.fulfill({json:{token:'synthetic-browser-only'}})
   assert.ok(p.startsWith('/api/staff-members'))
   const relevant=screen==='list'?p==='/api/staff-members/':screen==='services'?p.endsWith('/services'):false
   if(relevant&&mode==='loading'){await new Promise(r=>setTimeout(r,2500));return route.fulfill({json:{items:[],page:1,pageSize:20,totalCount:0,hasMore:false}})}
   if(relevant&&mode==='error')return route.fulfill({status:503,json:{title:'Synthetic unavailable'}})
   if(route.request().method()==='POST')return route.fulfill({status:409,json:{title:'Synthetic version conflict'}})
   if(p.endsWith('/services')){const size=Number(u.searchParams.get('pageSize')||10),pageNo=Number(u.searchParams.get('page')||1),items=mode==='empty'?[]:services;return route.fulfill({json:{member:m,selected:mode==='empty'?[]:services.map(s=>({id:s.id,version:s.version})),items:items.slice((pageNo-1)*size,pageNo*size),page:pageNo,pageSize:size,totalCount:items.length,hasMore:pageNo*size<items.length}})}
   if(p.endsWith('/hours'))return route.fulfill({json:{member:m,version:m.version,isConfigured:mode!=='empty',timeZone:'Europe/Istanbul',days:mode==='empty'?[]:days}})
   if(p==='/api/staff-members/'){const items=mode==='empty'?[]:Array.from({length:20},(_,i)=>({...m,id:id(i+10),isActive:i%2===0}));return route.fulfill({json:{items,page:1,pageSize:20,totalCount:items.length,hasMore:false}})}
   return route.fulfill({json:m})
  })
  const route=screen==='list'?'/yonetim/personel':screen==='create'?'/yonetim/personel/yeni':'/yonetim/personel/'+member.id+(screen==='profile'?'':'/'+(screen==='services'?'hizmetler':'saatler'))
  await page.goto(origin+route)
  if(mode==='loading')await page.getByRole('status').filter({hasText:'Personel yükleniyor'}).waitFor()
  else if(mode==='error')await page.locator('main [role=alert]').waitFor()
  else if(screen==='list')await page.getByRole('navigation',{name:'Personel sayfaları'}).waitFor()
  else if(screen==='create'||screen==='profile')await page.locator('#member-name').waitFor()
  else if(screen==='hours')await page.locator('[data-field=day0Closed]').waitFor()
  else await page.locator('#assignment-info').waitFor()
  if(mode!=='loading')await page.waitForLoadState('networkidle');await page.evaluate(()=>document.fonts.ready)
  if(mode==='validation'){
   if(screen==='hours'){await page.locator('#hours-0-OpensAt').fill('18:00');await page.locator('#hours-0-ClosesAt').fill('09:00')}
   await page.getByRole('button',{name:screen==='hours'?'Haftayı kaydet':'Personeli ekle',exact:true}).click();await page.locator('[aria-invalid=true]').first().waitFor()
  }
  if(mode==='saveError'){await page.locator('#member-name').fill('Taslak personel');await page.getByRole('button',{name:'Personeli ekle',exact:true}).click();await page.locator('main [role=alert]').waitFor();assert.equal(await page.locator('#member-name').inputValue(),'Taslak personel')}
  if(mode==='confirmation'){await page.getByRole('button',{name:'Sil',exact:true}).click();await page.getByRole('group',{name:'Personel silme onayı'}).waitFor();await page.waitForTimeout(150);assert.equal(await page.getByRole('button',{name:'Personeli sil',exact:true}).evaluate(e=>e===document.activeElement),true)}
  if(['validation','saveError'].includes(mode)){const colors=await page.locator('main #member-field-error,main [role=alert]').evaluateAll(elements=>elements.map(el=>{const token=document.createElement('span');token.style.color='var(--error)';el.parentElement.append(token);const expected=getComputedStyle(token).color;token.remove();return {actual:getComputedStyle(el).color,expected}}));for(const color of colors)assert.equal(color.actual,color.expected)}
  const g=await check(page);assert.deepEqual(errors,[])
  const c=await page.evaluate(contrastInPage);assert.deepEqual(c.failures,[]);a11y.push({name,width,...c})
  const focus=page.locator('main input:visible:enabled,main button:visible:enabled,main a[data-navigation]:visible:not([aria-disabled=true])').first()
  if(await focus.count()){await page.keyboard.press('Tab');await focus.focus();const ring=await focus.evaluate(el=>{const s=getComputedStyle(el.closest('[data-ui-control]')||el);return {visible:el.matches(':focus-visible'),width:s.outlineWidth,style:s.outlineStyle}});assert.ok(ring.visible&&parseFloat(ring.width)>=2&&ring.style!=='none',JSON.stringify(ring))}
  if(width===390||width===1440)await page.screenshot({path:path.join(out,'states',name+'-'+width+'.png'),fullPage:true});frames.push({name,...g});await context.close()
 }console.log(JSON.stringify({edgesWidth:width,states:errorsOnly?3:cases.length}))}
 await fs.writeFile(path.join(out,errorsOnly?'validation-report.json':'edge-report.json'),JSON.stringify({pass:true,mode:'Controlled browser responses; no real API mutations',frames},null,2));await fs.writeFile(path.join(out,errorsOnly?'validation-accessibility-report.json':'accessibility-report.json'),JSON.stringify({pass:true,frames:a11y,safari:'not tested',realIOS:'not tested',nvda:'not tested',fullWCAGClaim:false},null,2));return {pass:true,states:frames.length}
 }finally{await browser.close()}
}
module.exports={run,contrastInPage};if(require.main===module)run().then(console.log).catch(e=>{console.error(e);process.exitCode=1})
