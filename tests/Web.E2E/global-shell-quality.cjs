const {chromium}=require('./node_modules/playwright')
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict'),crypto=require('node:crypto'),{execFileSync}=require('node:child_process')
const root=path.resolve(__dirname,'../..'),folder=path.join(root,'docs/ui-redesign/previews/global-shell'),origin='http://127.0.0.1:8097',compose='.local/global-app-shell/compose.yaml'
assert.match(fs.readFileSync(path.join(root,compose),'utf8'),/^name: firma-randevu-shell-test\r?$/m)
// Read only this disposable fixture's synthetic MFA key; never persist it or inspect main/production Identity.
const key=execFileSync('docker',['compose','-f',compose,'exec','-T','db','psql','-U','postgres','-d','auth_design','-At','-v','ON_ERROR_STOP=1','-c',`SELECT t."Value" FROM "AspNetUserTokens" t JOIN "AspNetUsers" u ON u."Id"=t."UserId" WHERE u."Email"='owner@example.test' AND t."Name"='AuthenticatorKey';`],{cwd:root,encoding:'utf8'}).trim()
assert.match(key,/^[A-Z2-7]+$/)
function totp(){let bits=0,value=0;const bytes=[];for(const ch of key){value=(value<<5)|'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(ch);bits+=5;if(bits>=8){bits-=8;bytes.push((value>>bits)&255)}}const c=Buffer.alloc(8);c.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));const h=crypto.createHmac('sha1',Buffer.from(bytes)).update(c).digest(),o=h[19]&15;return String((h.readUInt32BE(o)&0x7fffffff)%1000000).padStart(6,'0')}
(async()=>{
 const browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})}),report={pass:false,realAPI:true,geometry:[],contrasts:[],gallery:[],boards:[]}
 try{
  const context=await browser.newContext(),page=await context.newPage()
  async function post(url,data){const c=await context.request.get(origin+'/api/auth/csrf');return context.request.post(origin+url,{data,headers:{'X-CSRF-TOKEN':(await c.json()).token}})}
  assert.equal((await post('/api/auth/login',{email:'owner@example.test',password:'Synthetic!Owner123'})).status(),202)
  assert.equal((await post('/api/auth/mfa/login',{code:totp()})).status(),204)
  for(const width of [360,390,768,1024,1440,1920]){
   await page.setViewportSize({width,height:1000});await page.goto(origin+'/yonetim/hizmetler');await page.getByRole('heading',{name:'Hizmetler',exact:true,level:1}).waitFor();await page.evaluate(()=>document.fonts.ready);await page.waitForLoadState('networkidle')
   if(width<=900)await page.getByRole('button',{name:'Menü',exact:true}).click()
   const m=await page.evaluate(()=>{
    const links=[...document.querySelectorAll('#management-navigation a[data-navigation]')],xs=links.map(a=>a.querySelector('svg').getBoundingClientRect().left)
    const text=[...document.querySelectorAll('#management-navigation a,#management-navigation h2,#management-navigation strong,#management-navigation p,[data-app-topbar] p,[data-app-topbar] span')].filter(e=>e.checkVisibility()&&e.getBoundingClientRect().width)
    const rgb=s=>s.match(/[\d.]+/g).map(Number),lum=c=>c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4}).reduce((sum,v,i)=>sum+v*[.2126,.7152,.0722][i],0)
    const contrasts=text.map(e=>{const color=getComputedStyle(e).color;let n=e,bg='rgba(0, 0, 0, 0)';while(n){const b=getComputedStyle(n).backgroundColor;if(rgb(b)[3]!==0){bg=b;break}n=n.parentElement}const a=lum(rgb(color)),b=lum(rgb(bg));return {text:e.textContent.slice(0,50),color,bg,ratio:(Math.max(a,b)+.05)/(Math.min(a,b)+.05)}})
    return {alignment:Math.max(...xs)-Math.min(...xs),mobileAccountVisible:document.querySelector('[data-app-topbar] a').checkVisibility(),contrasts}
   })
   assert.ok(m.alignment<1,'sidebar icons share one left edge '+width);assert.equal(m.mobileAccountVisible,width<=900)
   for(const c of m.contrasts)assert.ok(c.ratio>=4.5,'text contrast '+width+' '+c.text+' '+c.ratio)
   report.geometry.push({width,alignment:m.alignment,mobileAccountVisible:m.mobileAccountVisible});report.contrasts.push(...m.contrasts.map(c=>({width,...c})))
  }
  await page.goto('file:///'+path.join(folder,'index.html').replaceAll('\\','/'));await page.evaluate(()=>window.ready)
  for(const width of [360,390,768,1024,1440,1920]){await page.locator('#width').selectOption(String(width));await page.evaluate(()=>window.ready);assert.equal(await page.locator('.pair img').evaluateAll(xs=>xs.every(i=>i.complete&&i.naturalWidth===Number(document.querySelector('#width').value))),true);report.gallery.push({width,pairs:await page.locator('article').count()})}
  await page.locator('#screen').selectOption('services');await page.locator('.new .shot').click();await page.keyboard.press('Escape');assert.equal(await page.locator('.new .shot').evaluate(x=>x===document.activeElement),true)
  for(const [mode,width] of [['desktop',6000],['mobile',1680]]){await page.setViewportSize({width,height:1000});await page.goto('file:///'+path.join(folder,'index.html').replaceAll('\\','/')+'?board='+mode);await page.evaluate(()=>window.ready);const file=mode+'-board.png';await page.screenshot({path:path.join(folder,file),fullPage:true});report.boards.push({file,width,height:await page.evaluate(()=>document.documentElement.scrollHeight)})}
  report.pass=true;console.log(JSON.stringify({pass:true,geometry:report.geometry.length,contrasts:report.contrasts.length,minContrast:Math.min(...report.contrasts.map(c=>c.ratio)),boards:report.boards}))
 }finally{fs.writeFileSync(path.join(folder,'quality.json'),JSON.stringify(report,null,2));await browser.close()}
})().catch(e=>{console.error(e.stack);process.exitCode=1})
