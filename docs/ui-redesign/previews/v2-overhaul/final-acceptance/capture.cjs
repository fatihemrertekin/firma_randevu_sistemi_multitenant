const {chromium}=require('../../../../../tests/Web.E2E/node_modules/playwright');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const root=path.resolve(__dirname,'../../../../..'),prototype='http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/',existing='http://127.0.0.1:8080';
const entries=[['shell','Admin shell / sidebar','services','/yonetim/hizmetler'],['services','Hizmet listesi','services','/yonetim/hizmetler'],['service-new','Hizmet oluşturma','service-new','/yonetim/hizmetler/yeni'],['service-edit','Hizmet düzenleme','service-edit','/yonetim/hizmetler/SERVICE/duzenle'],['day','Günlük randevular','day','/yonetim/randevular?tarih=2026-11-07'],['week','Haftalık randevular','week','/yonetim/randevular?tarih=2026-11-07&gorunum=hafta'],['appointment-new','Yeni randevu','appointment-new','/yonetim/randevular/yeni?tarih=2026-11-07'],['login','Giriş','login','/giris'],['mfa','MFA','mfa','/giris'],['booking','Müşteri rezervasyonu','booking','/randevu']];
const id=n=>`00000000-0000-0000-0000-${String(n).padStart(12,'0')}`;
async function main(){
 const f=await import(pathToFileURL(path.join(__dirname,'../fixtures.js')));
 const services=f.services().map((s,i)=>({id:id(10+i),version:id(100+i),name:s.name,durationMinutes:s.duration,price:s.price.toFixed(2),currency:'TRY',isActive:s.active}));
 const staff=f.staff().map((s,i)=>({id:id(200+i),version:id(220+i),name:s.name,isActive:true}));
 const policy={version:id(500),leadMinutes:60,horizonDays:30,slotMinutes:15,timeZone:'Europe/Istanbul',customerCancellationLeadMinutes:120,requiresBusinessApproval:true};
 const rows=f.appointments().map((a,i)=>({id:id(300+i),version:id(350+i),serviceId:services[i%services.length].id,staffMemberId:staff[a.member].id,staffName:staff[a.member].name,serviceName:a.service,customerName:a.name,startsAt:`2026-11-07T${a.start.replace('.',':')}:00+03:00`,endsAt:`2026-11-07T${a.end.replace('.',':')}:00+03:00`,status:a.status==='Onaylı'?'Confirmed':'Pending',pendingExpiresAt:a.status==='Onaylı'?null:'2026-11-07T20:00:00+03:00',customerPhone:'+905000000001',durationMinutes:25,price:350,currency:'TRY'}));
 const page=(items,size=20)=>({items,page:1,pageSize:size,totalCount:items.length,hasMore:false});
 const profile={name:'Örnek işletme',phone:null,email:'yonetici@ornek.test',address:null,version:id(600)};
 const report={scope:'Current React UI with browser-mocked synthetic API vs independent HTML prototype. Not real backend/auth acceptance.',viewportWidths:[1440,390],engine:'',captures:[],intercepted:[],unknown:[],errors:[],failures:[]};
 for(const dir of ['before','after'])fs.mkdirSync(path.join(__dirname,dir),{recursive:true});
 const browser=await chromium.launch({channel:'chrome',headless:true});report.engine=browser.version();
 try{
  for(const [key,title,screen,route] of entries)for(const width of report.viewportWidths){
   const context=await browser.newContext({viewport:{width,height:1000},reducedMotion:'reduce',serviceWorkers:'block'});const old=await context.newPage();
   old.on('pageerror',e=>report.errors.push({key,width,side:'before',error:e.message}));
   await context.route('**/api/**',async route=>{
    const req=route.request(),u=new URL(req.url()),p=u.pathname;let body,status=200;
    report.intercepted.push({screen:key,width,method:req.method(),path:p});
    if(p==='/api/auth/me'){if(['login','mfa'].includes(key)){status=401;body={}}else body={email:'yonetici@ornek.test',mfaEnabled:true,ownerAccess:true,staffAccess:false}}
    else if(p==='/api/auth/csrf')body={token:'visual-only-csrf'};
    else if(p==='/api/auth/login'){status=202;body={}}
    else if(p==='/api/subscription/access')body={restrictionsApplied:false};
    else if(p==='/api/business-profile/')body=profile;
    else if(p==='/api/auth/password-reset-options')body={available:false};
    else if(p==='/api/auth/recovery-email/')body={email:'yonetici@ornek.test',verifiedAt:null,deliveryAvailable:false};
    else if(p==='/api/auth/mfa/recovery-codes')body={remaining:8};
    else if(p==='/api/business-hours/')body={isConfigured:false,timeZone:'Europe/Istanbul',version:id(700),days:[]};
    else if(p==='/api/services/')body=page(services,Number(u.searchParams.get('pageSize'))||20);
    else if(p.startsWith('/api/services/'))body=services.find(s=>p.endsWith(s.id))||services[0];
    else if(p==='/api/staff-members/')body=page(staff,50);
    else if(p==='/api/appointments/availability')body={startsAt:['2026-11-07T06:00:00Z','2026-11-07T06:30:00Z','2026-11-07T07:00:00Z','2026-11-07T07:30:00Z','2026-11-07T08:00:00Z'],unavailableReasons:[],serviceVersion:services[0].version,timeZone:'Europe/Istanbul'};
    else if(p==='/api/appointments/'||p==='/api/appointments/week'){
      body={...page(rows,Number(u.searchParams.get('pageSize'))||20),date:'2026-11-07',timeZone:'Europe/Istanbul'};
      if(p.endsWith('/week'))body={...body,weekStart:'2026-11-02',weekEndExclusive:'2026-11-09',days:Array.from({length:7},(_,i)=>({date:`2026-11-${String(2+i).padStart(2,'0')}`,totalCount:6}))};
    }
    else if(p==='/api/public-booking/catalog')body={business:{name:profile.name,phone:null,address:null},policy,...page(services.filter(s=>s.isActive).map(({isActive,...s})=>s))};
    else if(p==='/api/public-booking/staff')body=page(staff.map(({id,name})=>({id,name})));
    else {status=501;body={};report.unknown.push({key,width,method:req.method(),path:p})}
    await route.fulfill({status,contentType:'application/json',body:JSON.stringify(body)});
   });
   try{
    await old.goto(existing+route.replace('SERVICE',services[0].id));
    if(key==='login'||key==='mfa')await old.locator('#email').waitFor();
    else if(key==='booking')await old.getByRole('radio').first().waitFor();
    else await old.getByRole('heading',{level:1}).first().waitFor();
    if(['shell','services'].includes(key))await old.getByText('Saç kesimi',{exact:true}).first().waitFor();
    if(key==='service-edit')await old.locator('#service-name').waitFor();
    if(['day','week'].includes(key))await old.getByText('Elif Demir',{exact:true}).first().waitFor();
    if(key==='mfa'){
     await old.locator('#email').fill('yonetici@ornek.test');await old.locator('#password').fill('VisualOnly!123');await old.getByRole('button',{name:'Giriş yap',exact:true}).click();await old.locator('#mfa-code').waitFor();
    }
    if(key==='appointment-new'){
     await old.locator('#appointment-serviceId').selectOption(services[0].id);await old.locator('#appointment-staffMemberId').selectOption(staff[0].id);await old.getByRole('radio',{name:'09.30',exact:true}).check();
    }
    if(key==='shell'&&width===390)await old.getByRole('button',{name:'Menü',exact:true}).click();
    await old.evaluate(()=>document.fonts.ready);await old.evaluate(()=>Promise.all(document.getAnimations().map(a=>a.finished.catch(()=>{}))));
    await old.screenshot({path:path.join(__dirname,'before',`${key}-${width}.png`),fullPage:true});
    const oldMeasure=await old.evaluate(()=>({width:innerWidth,overflow:Math.max(0,document.documentElement.scrollWidth-innerWidth),title:document.querySelector('h1')?.textContent}));
    report.captures.push({key,title,width,side:'before',source:'Current application React UI, synthetic API intercepted in browser',file:`before/${key}-${width}.png`,...oldMeasure});
   }catch(error){report.failures.push({key,width,side:'before',message:error.message});await old.screenshot({path:path.join(__dirname,'before',`${key}-${width}-failed.png`),fullPage:true})}
   await context.close();
   const newer=await browser.newPage({viewport:{width,height:1000},reducedMotion:'reduce'});newer.on('pageerror',e=>report.errors.push({key,width,side:'after',error:e.message}));
   await newer.goto(prototype+'index.html?screen='+screen);await newer.evaluate(()=>{document.querySelector('.review-bar').hidden=true});await newer.evaluate(()=>document.fonts.ready);
   if(key==='shell'&&width===390)await newer.getByRole('button',{name:'Menüyü aç',exact:true}).click();
   await newer.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r))));
   await newer.screenshot({path:path.join(__dirname,'after',`${key}-${width}.png`),fullPage:true});
   const m=await newer.evaluate(()=>({width:innerWidth,overflow:Math.max(0,document.documentElement.scrollWidth-innerWidth),title:document.querySelector('h1')?.textContent,controls:[...document.querySelectorAll('#app input:not([type=checkbox]):not([type=radio]),#app select')].filter(x=>x.checkVisibility()).map(x=>({id:x.id,height:x.getBoundingClientRect().height})),cards:[...document.querySelectorAll('#app .surface')].filter(x=>x.checkVisibility()).map(x=>({width:x.getBoundingClientRect().width,height:x.getBoundingClientRect().height})),nav:document.querySelector('.sidebar')?getComputedStyle(document.querySelector('.sidebar')).backgroundColor:null,content:getComputedStyle(document.body).backgroundColor}));
   assert.equal(m.overflow,0,key+' after overflow '+width);for(const c of m.controls)assert.ok(Math.abs(c.height-(width===390?44:40))<1,key+' control height '+c.id);
   report.captures.push({key,title,width,side:'after',source:'HTML/CSS prototype; evaluation toolbar excluded from product capture',file:`after/${key}-${width}.png`,...m});await newer.close();
  }
  report.passed=!report.failures.length&&!report.errors.length&&!report.unknown.length;fs.writeFileSync(path.join(__dirname,'capture-report.json'),JSON.stringify(report,null,2));
  console.log(JSON.stringify({passed:report.passed,captures:report.captures.length,failures:report.failures,unknown:report.unknown,errors:report.errors}));if(!report.passed)process.exitCode=1;
 }finally{await browser.close()}
}
main().catch(error=>{console.error(error);process.exitCode=1});
