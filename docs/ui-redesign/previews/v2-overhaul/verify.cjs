const {chromium}=require('../../../../tests/Web.E2E/node_modules/playwright');
const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const base='http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/';
const output=path.join(__dirname,'evidence');fs.mkdirSync(output,{recursive:true});
const widths=[360,390,768,1024,1440,1920],screens=['services','service-edit','service-new','day','week','appointment-new','login','mfa','booking'];
const cases=screens.flatMap(screen=>['normal','empty','loading','error'].map(state=>({screen,state,density:'normal'})));
for(const screen of ['services','day','week','service-edit','appointment-new','booking'])for(const density of ['0','1','20','long','many'])cases.push({screen,state:'normal',density});
const report={scope:'Isolated HTML/CSS prototype only; no React/API/auth acceptance',engine:'',widths,cases:[],failures:[],runtimeErrors:[],networkErrors:[],apiCalls:[],interactions:[],contrastSamples:0};
let browser;
const fail=(condition,message)=>{if(!condition)report.failures.push(message)};
async function settle(page){await page.evaluate(()=>document.fonts.ready);await page.evaluate(()=>new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve))))}
async function measure(page){return page.evaluate(()=>{
 const rect=el=>{const r=el.getBoundingClientRect();return{x:r.x,y:r.y,w:r.width,h:r.height,right:r.right,bottom:r.bottom}};
 const visible=el=>el.checkVisibility()&&el.getBoundingClientRect().width>1&&el.getBoundingClientRect().height>1;
 const bounded=[...document.querySelectorAll('#app .surface,#app .field,#app .service-row,#app .agenda-row,#app .choice,#app .button')].filter(visible);
 const escapes=bounded.filter(el=>{const r=el.getBoundingClientRect();return r.x<-1||r.right>innerWidth+1}).map(el=>el.className+':'+el.textContent.slice(0,40));
 const controls=[...document.querySelectorAll('#app input:not([type=radio]):not([type=checkbox]),#app select')].filter(visible).map(el=>({id:el.id,...rect(el),label:el.labels?.[0]?rect(el.labels[0]):null}));
 const money=[...document.querySelectorAll('.money,.duration')].filter(visible).map(el=>({text:el.textContent,rect:rect(el),scroll:el.scrollWidth,client:el.clientWidth}));
 const buttons=[...document.querySelectorAll('#app .button')].filter(visible).map(el=>({text:el.textContent,...rect(el),face:rect(el.querySelector('.button-face')),size:el.dataset.size}));
 const rgb=value=>{const n=value.match(/[\d.]+/g)?.map(Number)||[0,0,0];return[n[0],n[1],n[2],n[3]??1]};
 function background(el){let c=[0,0,0,0];for(let node=el;node;node=node.parentElement){const b=rgb(getComputedStyle(node).backgroundColor);const a=c[3]+b[3]*(1-c[3]);if(a)c=[...c.slice(0,3).map((v,i)=>(v*c[3]+b[i]*b[3]*(1-c[3]))/a),a];if(a>=.999)return c}return[245,245,247,1]}
 const lum=c=>c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4}).reduce((s,v,i)=>s+v*[.2126,.7152,.0722][i],0);
 const contrasts=[...document.querySelectorAll('#app h1,#app h2,#app h3,#app p,#app .button-face,#app .nav-link,#app .badge,#app .field>label,#app .field small,#app .duration,#app .money')].filter(visible).filter(el=>!el.querySelector('.button-face')).map(el=>{const css=getComputedStyle(el),a=lum(rgb(css.color)),b=lum(background(el));return{selector:el.className||el.tagName,text:el.textContent.trim().slice(0,50),ratio:(Math.max(a,b)+.05)/(Math.min(a,b)+.05),minimum:parseFloat(css.fontSize)>=24?3:4.5}});
 return{overflow:document.documentElement.scrollWidth-innerWidth,escapes,controls,money,buttons,links:[...document.querySelectorAll('#app a')].filter(visible).map(el=>({text:el.textContent,...rect(el)})),contrasts,fonts:[...document.fonts].filter(f=>f.status==='loaded').map(f=>f.family)};
})}
async function main(){
 assert.equal((await fetch('http://127.0.0.1:5184/deploy/.env')).status,403,'Server must not expose configuration');
 browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})});report.engine=browser.version();
 const page=await browser.newPage({reducedMotion:'reduce'});
 page.on('pageerror',error=>report.runtimeErrors.push(error.message));
 page.on('request',request=>{if(new URL(request.url()).pathname.startsWith('/api/'))report.apiCalls.push(request.url())});
 page.on('response',response=>{if(response.status()>=400&&!response.url().endsWith('/favicon.ico'))report.networkErrors.push(response.status()+' '+response.url())});
 for(const c of cases)for(const width of widths){
  const key=`${c.screen}/${c.state}/${c.density}/${width}`;
  await page.setViewportSize({width,height:1000});await page.goto(base+'index.html?'+new URLSearchParams(c));await settle(page);
  const m=await measure(page);
  fail(m.overflow<=1,key+' page overflow '+m.overflow);fail(m.escapes.length===0,key+' viewport containment '+m.escapes.join(';'));
  fail(m.fonts.some(x=>x.includes('Onest'))&&m.fonts.some(x=>x.includes('Bricolage')),key+' font load');
  for(const control of m.controls)fail(Math.abs(control.h-(width<=900?44:40))<1,key+' control height '+control.id+':'+control.h);
  if(width<=900)for(const a of m.links)fail(a.h>=43.5,key+' link touch height '+a.text);
  for(const b of m.buttons){fail(b.face.w<=b.w+1&&b.face.h<=b.h+1,key+' button face containment '+b.text);if(width<=900)fail(b.w>=43.5&&b.h>=43.5,key+' touch target '+b.text)}
  for(const money of m.money)fail(money.scroll<=money.client+1&&money.rect.x>=-1&&money.rect.right<=width+1,key+' number/unit overflow '+money.text);
  for(const t of m.contrasts)fail(t.ratio>=t.minimum,key+' contrast '+t.selector+' '+t.text+':'+t.ratio.toFixed(2));
  report.contrastSamples+=m.contrasts.length;
  report.cases.push({...c,width,overflow:m.overflow,controls:m.controls.map(({id,h})=>({id,height:h})),minimumContrast:Math.min(...m.contrasts.map(c=>c.ratio)),fontLoad:true});
  if(c.state==='normal'&&c.density==='normal'&&[390,768,1440].includes(width))await page.screenshot({path:path.join(output,`${c.screen}-${width}.png`),fullPage:true});
  if(c.screen==='services'&&c.density==='long'&&[390,1440].includes(width))await page.screenshot({path:path.join(output,`services-long-${width}.png`),fullPage:true});
 }
 for(const screen of ['services','service-edit','appointment-new','login','mfa','booking']){await page.setViewportSize({width:390,height:1000});await page.goto(base+'index.html?screen='+screen+'&state='+(screen==='services'?'empty':'error'));await settle(page);await page.screenshot({path:path.join(output,screen+'-state-390.png'),fullPage:true})}
 // Local preview interactions, never a substitute for product API acceptance.
 for(const width of widths){
  await page.setViewportSize({width,height:1000});await page.goto(base+'index.html?screen=services');await settle(page);
  if(width<=900){
   const opener=page.getByRole('button',{name:'Menüyü aç',exact:true});await opener.click();const drawer=page.locator('#navigation-dialog');const r=await drawer.boundingBox();fail(r.x>=0&&r.x+r.width<=width+1&&r.height<=1001,'drawer bounds '+width);
   for(let i=0;i<3;i++){await page.keyboard.press('Tab');fail(await drawer.evaluate(el=>el.contains(document.activeElement)||(document.activeElement===document.body&&!document.hasFocus())),'drawer focus '+width)}
   await page.screenshot({path:path.join(output,`navigation-${width}.png`),fullPage:true});await page.keyboard.press('Escape');fail(await opener.evaluate(el=>el===document.activeElement),'drawer focus restoration '+width);
  }
  const account=page.getByRole('button',{name:'Hesabı aç',exact:true});await account.click();const modal=page.locator('#detail-dialog');const box=await modal.boundingBox();fail(box.x>=0&&box.x+box.width<=width+1&&box.y>=0&&box.y+box.height<=1001,'modal bounds '+width);await page.keyboard.press('Escape');fail(await account.evaluate(el=>el===document.activeElement),'modal focus restoration '+width);
 }
 await page.goto(base+'index.html?screen=service-edit');await settle(page);
 await page.evaluate(()=>{document.querySelector('label[for=service-duration]').textContent='Bu hizmet için müşteriye gösterilen çok uzun Türkçe süre alanı etiketi'});
 const alignment=await page.evaluate(()=>{const a=document.querySelector('#service-duration').getBoundingClientRect(),b=document.querySelector('#service-price').getBoundingClientRect();return{a:a.y,b:b.y}});fail(Math.abs(alignment.a-alignment.b)<1,'long label/control baseline alignment');
 await page.getByRole('button',{name:'Hizmeti sil',exact:true}).click();await page.keyboard.press('Escape');fail(await page.getByRole('button',{name:'Hizmeti sil',exact:true}).evaluate(el=>el===document.activeElement),'destructive dialog focus restoration');
 await page.goto(base+'index.html?screen=login');await page.locator('#login-password').fill('SyntheticOnly!123');const h=(await page.locator('#login-password').boundingBox()).height;await page.getByRole('button',{name:'Parolayı göster',exact:true}).click();fail(await page.locator('#login-password').getAttribute('type')==='text','password visibility');fail((await page.locator('#login-password').boundingBox()).height===h,'password geometry');
 await page.locator('#login-email').focus();await page.keyboard.press('Tab');fail(await page.evaluate(()=>document.activeElement.id)==='login-password','login keyboard order');fail(await page.locator('#login-password').locator('..').evaluate(el=>getComputedStyle(el).outlineStyle!=='none'),'visible keyboard focus');
 await page.goto(base+'index.html?screen=booking');for(let step=2;step<=5;step++){if(step===5){await page.locator('#booking-name').fill('Örnek Müşteri');await page.locator('#booking-phone').fill('05000000001')}await page.locator(`[data-booking-step="${step}"]`).click();}fail(await page.locator('li[aria-current=step]').innerText()==='5. Doğrulama','five booking steps');fail(await page.getByRole('button',{name:'Randevuyu oluştur',exact:true}).isDisabled(),'no pretend OTP success');
 await page.goto(base+'index.html?screen=week&date=invalid&day=NaN&step=NaN');await settle(page);fail(await page.locator('.week-day[aria-pressed=true]').count()===1,'invalid query falls back to a selected weekday');
 report.interactions=['drawer/modal bounds, Escape and focus return','long label subgrid alignment','destructive confirmation preview','password visibility without height change','keyboard order and visible focus','five booking steps; OTP sending unavailable'];
 fail(report.runtimeErrors.length===0,'runtime errors '+report.runtimeErrors.join(';'));fail(report.networkErrors.length===0,'asset/network errors '+report.networkErrors.join(';'));fail(report.apiCalls.length===0,'prototype must not call API');
 report.passed=report.failures.length===0;fs.writeFileSync(path.join(output,'checks.json'),JSON.stringify(report,null,2));
 console.log(JSON.stringify({passed:report.passed,cases:report.cases.length,contrasts:report.contrastSamples,failures:report.failures.length,firstFailures:report.failures.slice(0,25)}));
 if(!report.passed)process.exitCode=1;
}
main().catch(error=>{report.failures.push(String(error.stack));report.passed=false;fs.writeFileSync(path.join(output,'checks.json'),JSON.stringify(report,null,2));console.error(error.message);process.exitCode=1}).finally(async()=>browser?.close());
