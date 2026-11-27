// Real shared React component in a development-only quality page; no API writes.
const {chromium}=require('./node_modules/playwright'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path')
const origin='http://127.0.0.1:6190',output=path.resolve(__dirname,'../../docs/ui-redesign/previews/services-phase2/final');fs.mkdirSync(output,{recursive:true})
;(async()=>{const browser=await chromium.launch({channel:'chrome',headless:true}),report={pass:false,widths:[],cases:[],contrast:[],errors:[]};try{
const page=await browser.newPage({reducedMotion:'reduce'});page.on('pageerror',e=>report.errors.push(e.message));await page.goto(origin+'/pagination.html');await page.locator('[data-case="middle"]').first().waitFor();await page.evaluate(()=>document.fonts.ready)
for(const width of [360,390,768,1024,1440,1920]){
 await page.setViewportSize({width,height:1000});await page.mouse.move(0,0)
 const cases=await page.locator('[data-case]').evaluateAll(cards=>cards.map(card=>{
   const visible=x=>x.checkVisibility()&&x.getBoundingClientRect().width>0,nav=card.querySelector('nav'),box=card.getBoundingClientRect(),r=x=>{const b=x.getBoundingClientRect();return {x:b.x,y:b.y,width:b.width,height:b.height,right:b.right,bottom:b.bottom}}
   const controls=[...nav.querySelectorAll('button,select')].filter(visible).map(x=>({name:x.getAttribute('aria-label'),disabled:x.disabled,box:r(x),surface:x.tagName==='BUTTON'?r(x.firstElementChild):null}))
   const escaping=controls.filter(x=>x.box.x<box.x||x.box.right>box.right),icons=[...nav.querySelectorAll('svg')].filter(visible).map(r)
   const rgb=s=>s.match(/[\d.]+/g).map(Number),lum=c=>c.slice(0,3).map(v=>{v/=255;return v<=.04045?v/12.92:((v+.055)/1.055)**2.4}).reduce((s,v,i)=>s+v*[.2126,.7152,.0722][i],0)
   const contrast=[...nav.querySelectorAll('span,label,select')].filter(x=>visible(x)&&x.textContent.trim()&&!x.querySelector('span,button')).map(x=>{let n=x,bg='rgb(245,245,247)';while(n){const c=getComputedStyle(n).backgroundColor;if(rgb(c)[3]!==0){bg=c;break}n=n.parentElement}const a=lum(rgb(getComputedStyle(x).color)),b=lum(rgb(bg));return {text:x.textContent.slice(0,50),ratio:(Math.max(a,b)+.05)/(Math.min(a,b)+.05)}})
   return {id:card.dataset.case,dark:card.dataset.dark,controls,escaping,icons,contrast,nav:r(nav),font:getComputedStyle(nav).fontFamily,current:nav.querySelector('[aria-current="page"]')?.textContent}
 }))
 assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth-innerWidth),0,'document overflow '+width)
 for(const c of cases){assert.deepEqual(c.escaping,[],c.id+' overflow '+width);assert.ok(c.font.includes('Onest'))
  if(['disabled','loading'].includes(c.id))assert.ok(c.controls.every(x=>x.disabled),c.id+' disabled controls');
  for(const x of c.controls){assert.ok(x.box.height>=(width<=900?44:32)-.1,x.name+' height '+width);assert.ok(x.box.width>=(width<=900?44:32)-.1,x.name+' width '+width);if(x.surface)assert.ok(x.surface.height>=32&&x.surface.height<=36,x.name+' visual height')}
  for(const i of c.icons){assert.equal(i.width,16);assert.equal(i.height,16)}
  for(const x of c.contrast){assert.ok(x.ratio>=4.5,c.id+' contrast '+x.text+' '+x.ratio);report.contrast.push(x)}
 }
 report.cases.push(...cases.map(c=>({...c,width,contrast:undefined})));report.widths.push(width)
 await page.screenshot({path:path.join(output,'pagination-'+width+'.png'),fullPage:true})
}
await page.setViewportSize({width:390,height:1000});const two=page.locator('[data-case="two"][data-dark="false"]');const next=two.getByRole('button',{name:'Sonraki sayfa',exact:true});await next.focus();assert.equal(await next.evaluate(x=>x.matches(':focus-visible')),true);assert.equal(await next.evaluate(x=>getComputedStyle(x).outlineStyle),'solid');await page.keyboard.press('Enter');assert.equal(await two.locator('[aria-current="page"]').textContent(),'2');assert.equal(await next.isDisabled(),true);await two.getByRole('button',{name:'Sayfa 1',exact:true}).click();assert.equal(await two.locator('[aria-current="page"]').textContent(),'1')
const middle=page.locator('[data-case="middle"][data-dark="false"]');await middle.getByRole('button',{name:'Filtreyi daralt',exact:true}).click();await page.waitForFunction(()=>document.querySelector('[data-case="middle"][data-dark="false"]').textContent.includes('1 kayıttan 1–1'));assert.equal(await middle.getByRole('button',{name:'Sayfa 6',exact:true}).count(),0)
const first=page.locator('[data-case="first"][data-dark="false"]');await first.getByLabel('Sayfadaki kayıt sayısı',{exact:true}).selectOption('50');assert.equal(await first.locator('[aria-current="page"]').textContent(),'1');assert.equal(await first.getByRole('button',{name:'Sayfa 5',exact:true}).count(),1)
assert.deepEqual(report.errors,[]);report.pass=true;console.log(JSON.stringify({pass:true,widths:report.widths,caseChecks:report.cases.length,contrastSamples:report.contrast.length,minContrast:Math.min(...report.contrast.map(x=>x.ratio))}))
}finally{fs.writeFileSync(path.join(output,'pagination-report.json'),JSON.stringify(report,null,2));await browser.close()}})().catch(e=>{console.error(e);process.exitCode=1})
