const {chromium}=require('../../../../tests/Web.E2E/node_modules/playwright');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const base='http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/';
(async()=>{
 const browser=await chromium.launch({headless:true,...(process.platform==='win32'?{channel:'chrome'}:{})}),checks=[];
 try{const page=await browser.newPage({reducedMotion:'reduce'});
  for(const width of [360,390,768,1024,1440,1920])for(const screen of ['services','service-edit','service-new','day','week','appointment-new','login','mfa','booking'])for(const state of ['normal','error']){
   await page.setViewportSize({width,height:1000});await page.goto(base+`index.html?screen=${screen}&state=${state}`);await page.evaluate(()=>document.fonts.ready);
   const controls=await page.evaluate(()=>[...document.querySelectorAll('#app input:not([type=checkbox]):not([type=radio]),#app select')].filter(el=>el.checkVisibility()).map(el=>({id:el.id,h:el.getBoundingClientRect().height,invalid:el.getAttribute('aria-invalid'),border:getComputedStyle(el).borderTopColor,error:el.getAttribute('aria-describedby')?getComputedStyle(document.getElementById(el.getAttribute('aria-describedby'))).color:null})));
   for(const c of controls){assert.ok(Math.abs(c.h-(width<=900?44:40))<1);if(c.invalid==='true')assert.equal(c.border,c.error,'Field error border matches error text')}
   if(screen==='login'){
    const p=await page.locator('.password-control').evaluate(el=>({width:el.getBoundingClientRect().width,innerBorder:getComputedStyle(el.querySelector('input')).borderTopWidth}));
    assert.equal(p.innerBorder,'0px','Single composite password border');assert.ok(Math.abs(p.width-(await page.locator('#login-email').boundingBox()).width)<1,'Email/password outer width alignment');
    if(state==='normal'&&[390,768,1440].includes(width))await page.screenshot({path:path.join(__dirname,'evidence',`login-${width}.png`),fullPage:true});
   }
   checks.push({width,screen,state,pass:true});
  }
  fs.writeFileSync(path.join(__dirname,'evidence/control-checks.json'),JSON.stringify({passed:true,scope:'Final native-control cascade correction; no application/API acceptance',checks},null,2));console.log(JSON.stringify({passed:true,checks:checks.length}));
 }finally{await browser.close()}
})().catch(error=>{console.error(error);process.exitCode=1});
