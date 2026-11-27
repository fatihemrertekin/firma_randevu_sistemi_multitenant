// Local synthetic API8101 only; authenticated state lives in the caller's memory.
const assert = require('node:assert/strict'),fs = require('node:fs/promises'),path = require('node:path')
const {settle} = require('./appointments-v2.cjs').helpers
const output = path.resolve('docs/ui-redesign/previews/personnel-phase5')
const widths = [360,390,768,1024,1440,1920]
function screens(id) { return [ ['list','/yonetim/personel','[aria-label="Personel listesi"]'], ['create','/yonetim/personel/yeni','#member-name'], ['profile','/yonetim/personel/'+id,'#member-name'], ['services','/yonetim/personel/'+id+'/hizmetler','[aria-label="Personelin hizmet seçimleri"] input'], ['hours','/yonetim/personel/'+id+'/saatler','#hours-0-OpensAt'] ] }
async function geometry(page) {
 return page.evaluate(()=>{
  const main=document.querySelector('main'),failures=[],visible=e=>!!e.getClientRects().length && getComputedStyle(e).visibility!=='hidden'
  for(const e of [...main.querySelectorAll('input,button,select,summary,a[data-navigation]')].filter(visible)) {
   const target=['checkbox','radio'].includes(e.type)?e.closest('label'):e,r=target.getBoundingClientRect()
   if(r.x < -1 || r.right>innerWidth+1) failures.push('Outside: '+(e.id||e.textContent))
   if(innerWidth<=768 && (r.height<43.9||r.width<43.9)) failures.push('Touch: '+(e.id||e.textContent))
   if(e.tagName==='INPUT'&&!e.labels?.length&&!e.getAttribute('aria-label')) failures.push('Unlabelled: '+e.id)
  }
  for(const e of main.querySelectorAll('h1,h2')) if(visible(e)&&getComputedStyle(e).clipPath==='none'&&e.scrollWidth>e.clientWidth+1) failures.push('Heading: '+e.textContent)
  const forms=[...main.querySelectorAll('form[aria-label="Personelin hizmet seçimleri"],form[aria-label="Personel ekle"],form[aria-label="Personel adını düzenle"]')]
  if(forms.some(f=>getComputedStyle(f).rowGap!=='0px'))failures.push('Inherited generic form gap')
  const selection=main.querySelector('form[aria-label="Personelin hizmet seçimleri"]'),priceEdges=[]
  for(const row of selection?.querySelectorAll('fieldset label')||[]) {
   const price=row.children[2];if(!price)continue
   if(getComputedStyle(price).whiteSpace!=='nowrap'||price.scrollWidth>price.clientWidth+1)failures.push('Price clipped or wrapped')
   priceEdges.push(Math.round(price.getBoundingClientRect().right))
  }
  if(new Set(priceEdges).size>1)failures.push('Unequal price alignment')
  const targets=[...main.querySelectorAll('button,a[data-navigation]')].filter(visible)
  for(let i=0;i<targets.length;i++)for(let j=i+1;j<targets.length;j++){
   const a=targets[i].getBoundingClientRect(),b=targets[j].getBoundingClientRect()
   if(Math.min(a.right,b.right)-Math.max(a.left,b.left)>1&&Math.min(a.bottom,b.bottom)-Math.max(a.top,b.top)>1)failures.push('Overlapping actions')
  }
  const times=[...main.querySelectorAll('input[type=time]')].filter(visible).map(e=>e.getBoundingClientRect().width)
  if(times.some(w=>w<80||w>132)||new Set(times.map(Math.round)).size>1) failures.push('Time width')
  return {width:innerWidth,overflow:document.documentElement.scrollWidth>innerWidth+1,failures,fonts:document.fonts.check('16px Onest')&&document.fonts.check('20px "Bricolage Grotesque"')}
 })
}
async function check(page) {const g=await geometry(page);assert.equal(g.overflow,false,JSON.stringify(g));assert.deepEqual(g.failures,[]);assert.equal(g.fonts,true);return g}
async function visit(page,origin,screen) {await page.goto(origin+screen[1]);await page.locator(screen[2]).first().waitFor();await settle(page)}
async function run(state,op) {
 assert.equal(state.origin,'http://127.0.0.1:5194')
 await fs.mkdir(path.join(output,'actual'),{recursive:true})
 if(op==='final-acceptance') return finalAcceptance(state)
 if(op==='supplemental') return supplemental(state)
 if(op==='availability') return availability(state)
 if(op==='foreign-id') return foreignId(state)
 if(op==='capture-validation') {const page=await state.owner.newPage();try{await page.setViewportSize({width:390,height:1000});await visit(page,state.origin,screens(state.fixture.memberId)[1]);await page.getByRole('button',{name:'Personeli ekle',exact:true}).click();await page.locator('#member-name[aria-invalid=true]').waitFor();await check(page);await page.screenshot({path:path.join(output,'states','actual-create-validation-390.png'),fullPage:true});return {realUIValidationImage:true}}finally{await page.close()}}
 if(op==='isolation') return isolation(state)
 if(op==='regression') return regression(state)
 if(op==='probe') {const page=await state.owner.newPage();try {await page.setViewportSize({width:1440,height:1000});await visit(page,state.origin,screens(state.fixture.memberId)[3]);await page.screenshot({path:path.join(output,'probe.png'),fullPage:true});return await geometry(page)}finally{await page.close()}}
 if(op==='visuals') {
  const frames=[],page=await state.owner.newPage();const errors=[];page.on('pageerror',e=>errors.push(e.message));
  try {console.log(JSON.stringify({rateWindow:'Visual capture waits for existing30/min limit'}));await page.waitForTimeout(61000);for(const width of widths) {await page.setViewportSize({width,height:1000});for(const screen of screens(state.fixture.memberId)) {await visit(page,state.origin,screen);const g=await check(page);await page.screenshot({path:path.join(output,'actual',screen[0]+'-'+width+'.png'),fullPage:true});frames.push({screen:screen[0],...g})}console.log(JSON.stringify({actualWidth:width,screens:5}));await page.waitForTimeout(20000)}assert.deepEqual(errors,[]);await fs.writeFile(path.join(output,'visual-report.json'),JSON.stringify({mode:'Actual React source / real isolated ASP.NET API8101 / synthetic PostgreSQL data',frames,errors},null,2));return {visuals:frames.length,pass:true}}finally{await page.close()}
 }
 throw new Error('Unknown operation '+op)
}
module.exports={run,geometry,check,visit,screens}
const crypto=require('node:crypto')
async function regression(state) {
 const {owner,origin,fixture,post,get,browser}=state,results=[],page=await owner.newPage()
 const noted=message=>{results.push(message);console.log(JSON.stringify({api:message}))}
 const pause=async()=>{console.log(JSON.stringify({rateWindow:'Respecting existing staff-management30/min; no backend limit changes'}));await page.waitForTimeout(61000)}
 async function saved(name,endpoint) {
  const response=page.waitForResponse(r=>r.request().method()==='POST'&&new URL(r.url()).pathname===endpoint)
  await page.getByRole('button',{name,exact:true}).click();const r=await response;assert.equal(r.status(),200);await settle(page);return r.json()
 }
 try {
  await page.setViewportSize({width:390,height:1000})
  await pause()
  await visit(page,origin,screens(fixture.memberId)[1]);await page.getByRole('button',{name:'Personeli ekle',exact:true}).click()
  await page.locator('#member-name[aria-invalid=true]').waitFor();assert.equal(await page.locator('#member-name').evaluate(e=>e===document.activeElement),true)
  await fs.mkdir(path.join(output,'states'),{recursive:true});await page.screenshot({path:path.join(output,'states','actual-create-validation-390.png'),fullPage:true})
  const name='Sentetik Kabul Personeli';await page.locator('#member-name').fill(name)
  const response=page.waitForResponse(r=>r.request().method()==='POST'&&new URL(r.url()).pathname==='/api/staff-members/')
  await page.getByRole('button',{name:'Personeli ekle',exact:true}).click();const r=await response;assert.equal(r.status(),201);let member=await r.json()
  await page.locator('h1').filter({hasText:name}).waitFor();assert.equal((await get(owner,'/api/staff-members/'+member.id)).name,name)
  noted('UI create + required validation/focus + server GET + profile navigation')
  const prefix='/api/staff-members/'+member.id
  await page.locator('#member-name').fill('Sentetik Kabul Personeli Düzenlendi');member=await saved('Adı kaydet',prefix)
  assert.equal((await get(owner,prefix)).name,member.name)
  const stale=await post(owner,prefix,{name:'Çatışan ad',version:crypto.randomUUID()});assert.equal(stale.status(),409)
  assert.equal((await post(owner,prefix,{name:'',version:member.version})).status(),400)
  noted('UI rename/reload; backend empty name400 and stale version409')
  await page.getByRole('navigation',{name:'Personel görevleri'}).getByRole('link',{name:'Hizmetler',exact:true}).click();await settle(page)
  const form=page.getByRole('form',{name:'Personelin hizmet seçimleri'});await form.locator('input[type=checkbox]').first().waitFor()
  const first=form.locator('input[type=checkbox]:enabled').first();const firstLabel=await first.getAttribute('aria-label');await first.check()
  await page.getByRole('button',{name:'Sonraki sayfa',exact:true}).click();await settle(page)
  await form.locator('input[type=checkbox]:enabled').last().check();assert.match(await form.locator('#assignment-info').innerText(),/Seçili: 2/)
  await page.getByRole('button',{name:'Önceki sayfa',exact:true}).click();await settle(page);assert.equal(await page.getByRole('checkbox',{name:firstLabel,exact:true}).isChecked(),true)
  await saved('Seçimleri kaydet',prefix+'/services');let assignments=await get(owner,prefix+'/services');assert.equal(assignments.selected.length,2)
  noted('UI services selection across both SQL pages; return retains draft; real save/GET2 links')
  await pause()
  await page.reload();await settle(page);assert.match(await page.locator('#assignment-info').innerText(),/Seçili: 2/)
  await page.getByRole('checkbox',{name:firstLabel,exact:true}).uncheck();await saved('Seçimleri kaydet',prefix+'/services');assignments=await get(owner,prefix+'/services');assert.equal(assignments.selected.length,1)
  noted('UI persisted selection reload and remove service; backend selected count1')
  await page.getByRole('link',{name:'Saatler',exact:true}).click();await page.locator('[data-field=day0Closed]').waitFor();await settle(page);if(await page.locator('[data-field=day0Closed]').isChecked())await page.locator('[data-field=day0Closed]').uncheck()
  await page.locator('#hours-0-OpensAt').fill('18:00');await page.locator('#hours-0-ClosesAt').fill('09:00');await page.getByRole('button',{name:'Haftayı kaydet',exact:true}).click()
  await page.locator('input[aria-invalid=true]').first().waitFor();assert.equal(await page.locator('input[aria-invalid=true]').first().evaluate(e=>e===document.activeElement),true)
  for(let i=0;i<7;i++){const closed=page.locator('[data-field=day'+i+'Closed]');if(await closed.isChecked())await closed.uncheck();await page.locator('#hours-'+i+'-OpensAt').fill('09:00');await page.locator('#hours-'+i+'-ClosesAt').fill('19:00')}
  await saved('Haftayı kaydet',prefix+'/hours');let schedule=await get(owner,prefix+'/hours');assert.equal(schedule.days[0].opensAt,'09:00')
  await page.locator('[data-field=day6Closed]').check();await saved('Haftayı kaydet',prefix+'/hours');schedule=await get(owner,prefix+'/hours');assert.equal(schedule.days[6].opensAt,null)
  await page.reload();await page.locator('[data-field=day6Closed]').waitFor();assert.equal(await page.locator('[data-field=day6Closed]').isChecked(),true)
  assert.equal((await post(owner,prefix+'/hours',{version:schedule.version,days:schedule.days.map(d=>d.day===0?{...d,opensAt:'23:00',closesAt:'01:00'}:d)})).status(),400)
  noted('UI staff hours invalid range/focus; save; open→closed persists null; reload; backend overnight400')
  const original=await get(owner,'/api/staff-members/'+fixture.memberId+'/hours'),weekday=(new Date(fixture.date+'T12:00:00Z').getUTCDay()+6)%7
  const blocked=await post(owner,'/api/staff-members/'+fixture.memberId+'/hours',{version:original.version,days:original.days.map(d=>d.day===weekday?{day:d.day,isClosed:true,opensAt:null,closesAt:null}:d)})
  assert.equal(blocked.status(),409);assert.equal((await blocked.json()).code,'appointments_outside_hours')
  const availability='/api/appointments/availability?serviceId='+fixture.service.id+'&staffMemberId='+fixture.memberId+'&date='+fixture.date
  const before=await get(owner,availability);assert.ok(before.startsAt.length>0);assert.deepEqual((await get(owner,availability)).startsAt,before.startsAt)
  noted('Existing appointments block closed-day mutation409; real future availability remains available')
  await pause()
  await page.getByRole('link',{name:'Bilgiler',exact:true}).click();await page.locator('#member-name').waitFor();await settle(page)
  await page.getByRole('button',{name:'Pasifleştir',exact:true}).click();const confirmation=page.getByRole('group',{name:'Personel durum değişikliği onayı'});await confirmation.waitFor();await settle(page)
  assert.equal(await page.getByRole('button',{name:'Durumu değiştir',exact:true}).evaluate(e=>e===document.activeElement),true)
  await page.getByRole('button',{name:'Vazgeç',exact:true}).click();await page.locator('#member-name').waitFor();assert.equal((await get(owner,prefix)).isActive,true)
  await page.getByRole('button',{name:'Pasifleştir',exact:true}).click();await settle(page);member=await saved('Durumu değiştir',prefix+'/status');assert.equal(member.isActive,false)
  await page.getByRole('link',{name:'Saatler',exact:true}).click();await page.locator('[data-field=day0Closed]').waitFor();await settle(page)
  assert.equal(await page.locator('#hours-0-OpensAt').isDisabled(),true);assert.equal(await page.getByRole('button',{name:'Haftayı kaydet',exact:true}).count(),0)
  schedule=await get(owner,prefix+'/hours');assert.equal((await post(owner,prefix+'/hours',{version:schedule.version,days:schedule.days})).status(),409)
  noted('Inline status confirmation focus/cancel; UI passivation; passive hours readOnly and API409')
  member=await get(owner,prefix);const activate=await post(owner,prefix+'/status',{version:member.version,isActive:true});assert.equal(activate.status(),200)
  await page.goto(origin+'/yonetim/personel/'+member.id);await page.locator('#member-name').waitFor();await settle(page)
  await page.getByRole('button',{name:'Sil',exact:true}).click();await settle(page)
  const deleted=page.waitForResponse(r=>r.request().method()==='POST'&&new URL(r.url()).pathname===prefix+'/delete');await page.getByRole('button',{name:'Personeli sil',exact:true}).click();assert.equal((await deleted).status(),204);await page.locator('[aria-label="Personel listesi"]').waitFor()
  assert.equal((await owner.request.get(origin+prefix)).status(),404)
  noted('Reactivation and confirmed UI soft-delete204; GET404; list navigation; only synthetic record changed')
  await pause()
  const list=await get(owner,'/api/staff-members/?page=999&pageSize=10');assert.equal(list.page,2);assert.equal(list.items.length,2);assert.equal(list.totalCount,12)
  await page.goto(origin+'/yonetim/personel?sayfa=999&boyut=10');await settle(page)
  const guest=await browser.newContext(),staff=await browser.newContext()
  assert.equal((await post(staff,'/api/auth/login',{email:'staff@example.test',password:'Synthetic!Staff123'})).status(),204)
  const endpoints=['/api/staff-members/','/api/staff-members/'+fixture.memberId,'/api/staff-members/'+fixture.memberId+'/services','/api/staff-members/'+fixture.memberId+'/hours']
  for(const ep of endpoints){assert.equal((await guest.request.get(origin+ep)).status(),401);assert.equal((await staff.request.get(origin+ep)).status(),403)}
  for(const ep of [endpoints[0],endpoints[1],endpoints[1]+'/status',endpoints[1]+'/delete',endpoints[2],endpoints[3]]){assert.equal((await post(guest,ep,{})).status(),401);assert.equal((await post(staff,ep,{})).status(),403)}
  const restricted=await staff.newPage();await restricted.goto(origin+'/yonetim/personel/'+fixture.memberId+'/saatler');await settle(restricted);assert.equal(await restricted.locator('#hours-0-OpensAt').count(),0)
  await guest.close();await staff.close();noted('Server list clamp999→2/12 records; all personnel read/write endpoints anonymous401 / Staff403; owner UI absent for Staff')
  const report={pass:true,origin,backend:'Local isolated API8101; synthetic data only',mainWrites:0,productionAccess:false,results,authPersisted:false}
  await fs.writeFile(path.join(output,'api-report.json'),JSON.stringify(report,null,2));return {pass:true,realApiGroups:results.length}
 } finally {await page.close()}
}
module.exports.regression=regression
async function availability(state){
 const {owner,post,get,fixture}=state,id=crypto.randomUUID(),prefix='/api/staff-members/'+id,checks=[]
 let created=false
 console.log(JSON.stringify({rateWindow:'Availability fixture waits for existing30/min limit'}));await new Promise(r=>setTimeout(r,61000))
 try {
  let r=await post(owner,'/api/staff-members/',{id,name:'Sentetik Uygunluk Personeli'});assert.equal(r.status(),201);created=true;let m=await r.json()
  r=await post(owner,prefix+'/services',{version:m.version,services:[{id:fixture.service.id,version:fixture.service.version}]});assert.equal(r.status(),200)
  m=await get(owner,prefix);let days=Array.from({length:7},(_,day)=>({day,isClosed:false,opensAt:'08:00',closesAt:'20:00'}))
  r=await post(owner,prefix+'/hours',{version:m.version,days});assert.equal(r.status(),200)
  let schedule=await get(owner,prefix+'/hours')
  const query='?serviceId='+fixture.service.id+'&staffMemberId='+id+'&date='+fixture.date
  const before=await get(owner,'/api/appointments/availability'+query),publicBefore=await get(owner,'/api/public-booking/availability'+query)
  assert.ok(before.startsAt.length>0);assert.deepEqual(publicBefore.startsAt,before.startsAt)
  assert.ok(before.startsAt.every(t=>{const time=new Date(new Date(t).getTime()+3*3600000).toISOString().slice(11,16);return time>='09:00'&&time<'19:00'}));checks.push('Staff08–20 saved; real owner/public availability intersects business09–19')
  const weekday=(new Date(fixture.date+'T12:00:00Z').getUTCDay()+6)%7
  r=await post(owner,prefix+'/hours',{version:schedule.version,days:days.map(d=>d.day===weekday?{day:weekday,isClosed:true,opensAt:null,closesAt:null}:d)});assert.equal(r.status(),200)
  assert.equal((await get(owner,'/api/appointments/availability'+query)).startsAt.length,0);assert.equal((await get(owner,'/api/public-booking/availability'+query)).startsAt.length,0);checks.push('Closed staff day empties owner/public availability')
  schedule=await get(owner,prefix+'/hours');r=await post(owner,prefix+'/hours',{version:schedule.version,days});assert.equal(r.status(),200)
  assert.deepEqual((await get(owner,'/api/appointments/availability'+query)).startsAt,before.startsAt);checks.push('Restore same staff schedule restores exact slots; backend rules unchanged')
  await fs.writeFile(path.join(output,'availability-report.json'),JSON.stringify({pass:true,realLocalAPI:true,productionAccess:false,checks},null,2));return {pass:true,availabilityChecks:checks.length}
 }finally{if(created){const m=await get(owner,prefix);assert.equal((await post(owner,prefix+'/delete',{version:m.version})).status(),204)}}
}
async function isolation(state){
 const {execFileSync}=require('node:child_process'),local=execFileSync('docker',['context','inspect','--format','{{.Endpoints.docker.Host}}'],{encoding:'utf8'}).trim();assert.ok(local.startsWith('npipe:'))
 const app=JSON.parse(execFileSync('docker',['inspect','firma-randevu-local-app-1'],{encoding:'utf8'}))[0];assert.equal(app.Config.Labels['com.docker.compose.project'],'firma-randevu-local');assert.ok(app.Config.Env.some(v=>v.startsWith('ConnectionStrings__AppDatabase=Host=db;')&&v.includes('Database=firma_randevu;')));assert.ok(app.HostConfig.PortBindings['8080/tcp'].some(p=>p.HostIp==='127.0.0.1'&&p.HostPort==='8080'))
 const results=[];for(const endpoint of ['/api/staff-members/','/api/staff-members/'+state.fixture.memberId,'/api/staff-members/'+state.fixture.memberId+'/services','/api/staff-members/'+state.fixture.memberId+'/hours']){const r=await state.owner.request.get('http://127.0.0.1:8080'+endpoint);assert.equal(r.status(),401);results.push({endpoint,status:401})}
 await fs.writeFile(path.join(output,'instance-isolation-report.json'),JSON.stringify({pass:true,localDockerGuard:true,mainWrites:0,productionAccess:false,results},null,2));return {pass:true,crossInstance401:4}
}
if(require.main===module){const {chromium}=require('playwright');(async()=>{const browser=await chromium.launch({channel:'chrome',headless:true});try{const state={...await require('./personnel-v2-fixture.cjs')(browser),browser};for(const op of ['visuals','regression','availability'])console.log(JSON.stringify(await run(state,op)));console.log(JSON.stringify(await require('./personnel-v2-edges.cjs').run()))}finally{await browser.close()}})().catch(e=>{console.error(e);process.exitCode=1})}
async function foreignId(state){
 const {execFileSync}=require('node:child_process');assert.ok(execFileSync('docker',['context','inspect','--format','{{.Endpoints.docker.Host}}'],{encoding:'utf8'}).trim().startsWith('npipe:'))
 const app=JSON.parse(execFileSync('docker',['inspect','firma-randevu-business-v2-test-app-1'],{encoding:'utf8'}))[0]
 assert.equal(app.Config.Labels['com.docker.compose.project'],'firma-randevu-business-v2-test');assert.ok(app.Config.Env.some(v=>v.startsWith('ConnectionStrings__AppDatabase=Host=db;')&&v.includes('Database=auth_design;')));assert.ok(app.HostConfig.PortBindings['8080/tcp'].some(p=>p.HostIp==='127.0.0.1'&&p.HostPort==='8100'))
 const other='http://127.0.0.1:8100',catalog=await state.owner.request.get(other+'/api/public-booking/catalog');assert.equal(catalog.status(),200);const service=(await catalog.json()).items[0];assert.ok(service)
 const staff=await state.owner.request.get(other+'/api/public-booking/staff?serviceId='+service.id);assert.equal(staff.status(),200);const member=(await staff.json()).items[0];assert.ok(member)
 const checks=[];for(const suffix of ['','/services','/hours']){const r=await state.owner.request.get(state.origin+'/api/staff-members/'+member.id+suffix);assert.equal(r.status(),404);checks.push({read:'F5 Owner → existing foreign-instance personnel'+suffix,status:404})}
 assert.equal((await state.owner.request.get(other+'/api/staff-members/'+member.id)).status(),401);checks.push({read:'F5 cookie → foreign protected personnel',status:401})
 await fs.writeFile(path.join(output,'foreign-instance-report.json'),JSON.stringify({pass:true,instances:['Local F4 API8100','Local F5 API8101'],productionAccess:false,dataWrites:0,checks},null,2));return {pass:true,foreignInstanceChecks:4}
}
async function supplemental(state){
 const page=await state.owner.newPage(),frames=[];await fs.mkdir(path.join(output,'supplemental'),{recursive:true})
 try{for(const width of [320,1280]){await page.setViewportSize({width,height:1000});for(const screen of screens(state.fixture.memberId)){await visit(page,state.origin,screen);frames.push({screen:screen[0],...await check(page)});await page.screenshot({path:path.join(output,'supplemental',screen[0]+'-'+width+'.png'),fullPage:true})}}await fs.writeFile(path.join(output,'supplemental-report.json'),JSON.stringify({pass:true,reason:'Repository320/1280 acceptance in addition to requested six widths',frames},null,2));return {pass:true,additionalFrames:frames.length}}finally{await page.close()}
}
async function finalAcceptance(state){
 const {owner,post,get,origin,fixture}=state,results=[],page=await owner.newPage();let temporary=null,service=null
 const record=s=>{results.push(s);console.log(JSON.stringify({finalAcceptance:s}))}
 console.log(JSON.stringify({rateWindow:'Final extra API checks respect existing30/min'}));await page.waitForTimeout(61000)
 try {
  for(const width of [1440,390]){
   await page.setViewportSize({width,height:1000});await visit(page,origin,screens(fixture.memberId)[0]);const pager=page.getByRole('navigation',{name:'Personel sayfaları'})
   const sizeResponse=page.waitForResponse(r=>r.request().method()==='GET'&&new URL(r.url()).pathname==='/api/staff-members/'&&new URL(r.url()).searchParams.get('pageSize')==='10'&&new URL(r.url()).searchParams.get('page')==='1');await pager.getByRole('combobox',{name:'Sayfadaki kayıt sayısı'}).selectOption('10');assert.equal((await sizeResponse).status(),200);await page.waitForFunction(()=>document.querySelectorAll('[aria-label="Personel listesi"]>li').length===10);await page.waitForURL(/boyut=10/);await settle(page)
   assert.equal(await page.locator('[aria-label="Personel listesi"]>li').count(),10);assert.equal(await pager.getByRole('button',{name:'Sayfa 1',exact:true}).getAttribute('aria-current'),'page')
   await pager.getByRole('button',{name:'Sonraki sayfa'}).click();await page.waitForURL(/sayfa=2/);await page.waitForFunction(()=>document.querySelectorAll('[aria-label="Personel listesi"]>li').length===2);await settle(page)
   assert.equal(await page.locator('[aria-label="Personel listesi"]>li').count(),2);assert.equal(await pager.getByRole('button',{name:'Sayfa 2',exact:true}).getAttribute('aria-current'),'page');assert.match(await pager.innerText(),/11–12/)
   await check(page);await pager.getByRole('combobox',{name:'Sayfadaki kayıt sayısı'}).selectOption('20');await page.waitForFunction(()=>document.querySelectorAll('[aria-label="Personel listesi"]>li').length===12);await settle(page)
   assert.equal(new URL(page.url()).searchParams.get('sayfa'),null);assert.equal(await page.locator('[aria-label="Personel listesi"]>li').count(),12)
   record('Real list Pagination V2 size/next/active/range/reset at'+width)
  }
  console.log(JSON.stringify({rateWindow:'Separate personnel pagination and draft checks'}));await page.waitForTimeout(61000)
  await visit(page,origin,screens(fixture.memberId)[2]);const previous=await page.locator('#member-name').inputValue();await page.locator('#member-name').fill('Kaydedilmeyecek sentetik taslak')
  const tab=page.getByRole('navigation',{name:'Personel görevleri'}).getByRole('link',{name:'Hizmetler',exact:true}),beforeURL=page.url()
  page.once('dialog',dialog=>dialog.dismiss());await tab.click();assert.equal(page.url(),beforeURL);assert.equal(await page.locator('#member-name').inputValue(),'Kaydedilmeyecek sentetik taslak')
  page.once('dialog',dialog=>dialog.accept());await tab.click();await page.locator('#assignment-info').waitFor();await settle(page);assert.equal((await get(owner,'/api/staff-members/'+fixture.memberId)).name,previous)
  const passive=fixture.services.find(s=>!s.isActive);assert.ok(passive);const linked=page.getByRole('checkbox',{name:passive.name+' hizmetini seç',exact:true})
  assert.equal(await linked.isChecked(),true);assert.equal(await linked.isDisabled(),false);await linked.focus();await page.keyboard.press('Space');assert.equal(await linked.isChecked(),false);await page.keyboard.press('Space');assert.equal(await linked.isChecked(),true);await check(page)
  record('Mobile dirty profile tab: reject retains draft; accept discards without save; existing passive service removable; keyboard Space works')
  let r=await post(owner,'/api/staff-members/',{id:crypto.randomUUID(),name:'Sentetik Pasif Hizmet Kabulü'});assert.equal(r.status(),201);temporary=await r.json()
  r=await post(owner,'/api/services/',{id:crypto.randomUUID(),name:'Sentetik Pasif Eşleşme Hizmeti',durationMinutes:30,price:'75.00'});assert.equal(r.status(),201);service=await r.json()
  const prefix='/api/staff-members/'+temporary.id
  r=await post(owner,prefix+'/services',{version:temporary.version,services:[{id:service.id,version:service.version}]});assert.equal(r.status(),200)
  r=await post(owner,'/api/services/'+service.id+'/status',{version:service.version,isActive:false});assert.equal(r.status(),200);service=await r.json()
  let selection=await get(owner,prefix+'/services');assert.equal(selection.selected.length,1);assert.equal(selection.items.find(s=>s.id===service.id)?.isActive,false)
  r=await post(owner,prefix+'/services',{version:selection.member.version,services:selection.selected});assert.equal(r.status(),200)
  r=await post(owner,prefix+'/services',{version:selection.member.version,services:[]});assert.equal(r.status(),200);selection=await get(owner,prefix+'/services');assert.equal(selection.selected.length,0)
  r=await post(owner,prefix+'/services',{version:selection.member.version,services:[{id:service.id,version:service.version}]});assert.equal(r.status(),409)
  await page.goto(origin+'/yonetim/personel/'+temporary.id+'/hizmetler?hizmetBoyut=50');await page.locator('#assignment-info').waitFor();await settle(page)
  assert.equal(await page.getByRole('checkbox',{name:service.name+' hizmetini seç',exact:true}).isDisabled(),true);await check(page)
  record('Real passive service: retain existing relation200; remove200; new assignment409; unselected checkbox disabled')
  await page.getByRole('navigation',{name:'Personel görevleri'}).getByRole('link',{name:'Bilgiler',exact:true}).click();await page.locator('#member-name').waitFor();await page.locator('#member-name').fill('Sentetik Son Başarı Bildirimi')
  const save=page.waitForResponse(r=>r.request().method()==='POST'&&new URL(r.url()).pathname===prefix);await page.getByRole('button',{name:'Adı kaydet',exact:true}).click();assert.equal((await save).status(),200);await page.getByRole('status').filter({hasText:'Personel kaydedildi.'}).waitFor();await settle(page)
  for(const width of widths){await page.setViewportSize({width,height:1000});await check(page)}
  await page.setViewportSize({width:390,height:1000});await page.screenshot({path:path.join(output,'states','actual-profile-success-390.png'),fullPage:true});await page.setViewportSize({width:1440,height:1000});await page.screenshot({path:path.join(output,'states','actual-profile-success-1440.png'),fullPage:true})
  record('Actual success notice and disabled unchanged save button fit all six widths')
 } catch(error) {await page.screenshot({path:path.resolve('.local/personnel-v2-final/failing-acceptance.png'),fullPage:true});console.error(JSON.stringify({failedURL:page.url(),visibleMain:(await page.locator('main').innerText()).slice(0,2000)}));throw error} finally {
  await page.close()
  if(temporary){const current=await get(owner,'/api/staff-members/'+temporary.id);assert.equal((await post(owner,'/api/staff-members/'+temporary.id+'/delete',{version:current.version})).status(),204)}
  if(service){const current=await get(owner,'/api/services/'+service.id);assert.equal((await post(owner,'/api/services/'+service.id+'/delete',{version:current.version})).status(),204)}
 }
 const report={pass:true,origin,onlySyntheticData:true,productionAccess:false,mainWrites:0,results};await fs.writeFile(path.join(output,'final-api-report.json'),JSON.stringify(report,null,2));return {pass:true,additionalRealApiGroups:results.length}
}
