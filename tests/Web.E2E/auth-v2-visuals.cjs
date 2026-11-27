const fs=require('node:fs/promises'),path=require('node:path'),assert=require('node:assert/strict'),{chromium}=require('playwright'),{check}=require('./personnel-v2.cjs'),{contrastInPage}=require('./personnel-v2-edges.cjs');
const origin='http://127.0.0.1:5197',out=path.resolve('docs/ui-redesign/previews/auth-phase8'),widths=[360,390,768,1024,1440,1920];
const screens=['login','forgot','owner-code','staff-code','invitation','mfa','recovery','setup','enable','codes','link-reset','email-confirm','invalid-link'];
async function open(page,name,mode='normal',options={}){
 const baseOrigin=options.origin??origin;
 let setup=['setup','enable','codes'].includes(name),mfa=['mfa','recovery'].includes(name);
 if(!options.externalApi)await page.route(baseOrigin+'/api/**',async route=>{const p=new URL(route.request().url()).pathname,method=route.request().method();
 if(p==='/api/auth/me')return route.fulfill(setup?{json:{email:'owner@example.test',mfaEnabled:false,ownerAccess:false,staffAccess:false}}:{status:401,json:{}});
 if(p==='/api/auth/csrf')return route.fulfill({json:{token:'synthetic-browser-only'}});
 if(p==='/api/auth/password-reset-options')return route.fulfill({json:{available:mode!=='unavailable'}});
 if(p==='/api/auth/login')return route.fulfill(mode==='error'&&!mfa?{status:401,json:{}}:mode==='rate'?{status:429,json:{}}:{status:202,json:{requiresTwoFactor:true}});
 if(p==='/api/auth/mfa/setup')return route.fulfill({json:{key:'INVALID-SYNTHETIC-KEY',uri:'otpauth://invalid'}});
 if(p==='/api/auth/mfa/enable')return route.fulfill({json:{recoveryCodes:Array.from({length:8},(_,i)=>'INVALID-CODE-'+i)}});
 if(p==='/api/auth/password-reset-request')return route.fulfill(mode==='error'?{status:503,json:{}}:{status:202,json:{}});
 if(method==='POST'){if(mode==='busy')await new Promise(r=>setTimeout(r,15000));return route.fulfill(mode==='success'?{status:204,body:''}:mode==='rate'?{status:429,json:{}}:{status:400,json:{title:'Bağlantı veya kod geçersiz, süresi dolmuş ya da kullanılmış. İşletme sahibinden yeni kod isteyin.'}})}
 throw new Error('Unexpected controlled endpoint '+p);
 });
 const url={login:'/giris',forgot:'/parola-yenile','owner-code':'/parola-yenile/kod','staff-code':'/calisan/parola-yenile',invitation:'/calisan/davet-kabul',mfa:'/giris',recovery:'/giris',setup:'/giris',enable:'/giris',codes:'/giris','link-reset':'/#reset-owner-password=invalid-synthetic-proof','email-confirm':'/#verify-owner-email=invalid-synthetic-proof','invalid-link':'/eposta-dogrula'}[name];await page.goto(baseOrigin+url);await page.locator('#page-title').waitFor();
 if(mfa||name==='login'&&mode!=='normal'){await page.locator('#email').fill('owner@example.test');await page.locator('#password').fill('Synthetic!Browser123');await page.locator('button[type=submit]').click();if(mfa){await page.locator('#mfa-code').waitFor();if(name==='recovery')await page.getByRole('button',{name:'Kurtarma kodu kullan',exact:true}).click()}}
 if(['enable','codes'].includes(name)){await page.locator('#setup-password').fill('Synthetic!Browser123');await page.getByRole('button',{name:'Kurulumu başlat',exact:true}).click();await page.locator('#enable-code').waitFor();if(name==='codes'){await page.locator('#enable-password').fill('Synthetic!Browser123');await page.locator('#enable-code').fill('123456');await page.getByRole('button',{name:'İki aşamalı girişi aç',exact:true}).click();await page.getByRole('heading',{name:'Kurtarma kodlarını saklayın',exact:true}).waitFor()}}
 await page.evaluate(()=>document.fonts.ready);return {setup,mfa};
}
async function imagesReady(page){await page.locator('img').evaluateAll(nodes=>Promise.all(nodes.map(n=>n.decode().catch(()=>{}))))}
async function shot(page,file){
 await page.locator('input[type=password],input[type=email],#mfa-code,#enable-code').evaluateAll(nodes=>nodes.forEach(n=>{if(n.value)n.setAttribute('data-capture-secret','')}));
 try{await page.screenshot({path:file,fullPage:true,maskColor:'#DCD4D8',mask:[page.locator('[data-capture-secret],p code,li code')]})}
 finally{await page.locator('[data-capture-secret]').evaluateAll(nodes=>nodes.forEach(n=>n.removeAttribute('data-capture-secret')))}
}
async function run(phase){await fs.mkdir(path.join(out,phase),{recursive:true});const browser=await chromium.launch({channel:'chrome',headless:true}),frames=[];try{for(const name of screens){const ctx=await browser.newContext({reducedMotion:'reduce'}),p=await ctx.newPage();await open(p,name);for(const width of widths){await p.setViewportSize({width,height:1000});await imagesReady(p);let g;if(phase!=='before'){g=await check(p);const c=await p.evaluate(contrastInPage);assert.deepEqual(c.failures,[],JSON.stringify({name,width,contrast:c}));g={...g,contrast:c}}await shot(p,path.join(out,phase,name+'-'+width+'.png'));frames.push({screen:name,width,...g})}await ctx.close()}await fs.writeFile(path.join(out,phase+'-report.json'),JSON.stringify({pass:true,mode:'Actual React source with controlled synthetic API responses; security acceptance separate',frames},null,2));console.log(JSON.stringify({pass:true,phase,frames:frames.length}))}finally{await browser.close()}}
module.exports={origin,out,widths,screens,open,shot,run};if(require.main===module)run(process.argv[2]||'actual').catch(e=>{console.error(e.stack);process.exitCode=1});
