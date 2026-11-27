const {chromium}=require('../../../../../tests/Web.E2E/node_modules/playwright');
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const base='http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/';
(async()=>{
 const browser=await chromium.launch({channel:'chrome',headless:true}),report={passed:false,boards:[],checks:[],metrics:[],errors:[],apiCalls:[]};
 try{
  const page=await browser.newPage({viewport:{width:1440,height:1000}});
  page.on('pageerror',e=>report.errors.push(e.message));page.on('request',r=>{if(r.url().includes('/api/'))report.apiCalls.push(r.url())});
  await page.goto('file:///'+path.join(__dirname,'index.html').replaceAll('\\','/'));await page.evaluate(()=>window.galleryReady);
  assert.equal(await page.locator('.entry').count(),10);
  assert.equal(await page.locator('.pair img').evaluateAll(xs=>xs.every(i=>i.complete&&i.naturalWidth===1440)),true);
  await page.locator('#device').selectOption('390');await page.evaluate(()=>window.galleryReady);
  assert.equal(await page.locator('.pair img').evaluateAll(xs=>xs.every(i=>i.complete&&i.naturalWidth===390)),true);
  await page.locator('#screen').selectOption('services');assert.equal(await page.locator('.entry').count(),1);
  await page.locator('.new .shot').click();assert.equal(await page.locator('#zoom').evaluate(x=>x.open),true);await page.keyboard.press('Escape');
  assert.equal(await page.locator('.new .shot').evaluate(x=>x===document.activeElement),true);
  report.checks.push('Standalone file HTML, all 10 entries, exact native widths, screen/device filters, image zoom, Escape and focus return');
  for(const [mode,width] of [['desktop',6000],['mobile',2540]]){
   await page.setViewportSize({width,height:1000});await page.goto(base+'final-acceptance/index.html?board='+mode);await page.evaluate(()=>window.galleryReady);await page.evaluate(()=>document.fonts.ready);
   const m=await page.evaluate(()=>({width:innerWidth,height:document.documentElement.scrollHeight,overflow:document.documentElement.scrollWidth-innerWidth,images:[...document.querySelectorAll('.pair img')].map(i=>({width:i.naturalWidth,loaded:i.complete&&i.naturalHeight>0}))}));
   assert.equal(m.overflow,0);assert.equal(m.images.length,20);assert.ok(m.images.every(i=>i.loaded&&i.width===(mode==='desktop'?1440:390)));
   const file=mode+'-comparison-board.png';await page.screenshot({path:path.join(__dirname,file),fullPage:true});report.boards.push({mode,file,...m});
  }
  for(const screen of ['services','week','login','mfa','appointment-new'])for(const width of [1440,390]){
   await page.setViewportSize({width,height:1000});await page.goto(base+'index.html?screen='+screen);await page.evaluate(()=>{document.querySelector('.review-bar').hidden=true});await page.evaluate(()=>document.fonts.ready);
   const metric=await page.evaluate(()=>{
    const rect=s=>{const el=document.querySelector(s);if(!el)return null;const r=el.getBoundingClientRect();return {width:r.width,height:r.height}};
    return {row:rect('.service-row,.agenda-row'),auth:rect('.auth-layout'),field:rect('.field input'),summary:rect('.form-layout>aside'),primary:rect('.button.primary .button-face'),sidebar:rect('.shell>.sidebar'),topbar:rect('.topbar')};
   });report.metrics.push({screen,width,...metric});
   if(width===390&&screen==='services')assert.equal(await page.getByRole('link',{name:'Yeni hizmet',exact:true}).count(),1);
   if(screen==='week'){assert.equal(await page.getByRole('button',{name:'Excel’e aktar',exact:true}).count(),1);if(width===1440)assert.ok(metric.row.height<100)}
   if(screen==='services'&&width===1440)assert.ok(metric.row.height<65);
   if(['login','mfa'].includes(screen)&&width===1440){assert.equal(metric.auth.width,1024);assert.ok(metric.auth.height<600)}
  }
  assert.equal(report.errors.length,0);assert.equal(report.apiCalls.length,0);report.passed=true;
  console.log(JSON.stringify({passed:true,boards:report.boards.map(({images,...b})=>b),metrics:report.metrics.length}));
 }finally{fs.writeFileSync(path.join(__dirname,'gallery-checks.json'),JSON.stringify(report,null,2));await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
