const assert = require('node:assert/strict')
const fs = require('node:fs/promises')
const http = require('node:http')
const os = require('node:os')
const path = require('node:path')
const { chromium, webkit } = require('playwright')

const id = n => `00000001-0000-4000-8000-${String(n).padStart(12,'0')}`
const day = '2026-11-25'
const member = { id: id(1), version: id(8), name: 'Deniz Sentetik', isActive: true }
const other = { id: id(2), version: id(9), name: 'Selin Sentetik', isActive: true }
const item = { id: id(3), version: id(4), serviceId: id(5), staffMemberId: member.id,
  serviceName: 'Sentetik bakım ve saç şekillendirme hizmeti', staffName: member.name,
  customerName: 'Sentetik müşteri', startsAt: day+'T07:00:00Z', endsAt: day+'T07:30:00Z',
  status: 'Confirmed', durationMinutes: 30, price: 840, currency: 'TRY', pendingExpiresAt: null }
const account = n => ({ id: id(100+n), email: `sentetik-calisan-${n}@example.test`, isActive: n%2===0,
  version: id(200+n), permissions: ['AppointmentRead'] })
const invitation = n => ({ id: id(300+n), email: `sentetik-davet-${n}@example.test`,
  expiresAt: '2026-11-26T09:00:00Z', permissions: ['AppointmentRead'] })
const pageOf = (items, pageSize = 20) => ({items,page:1,pageSize,totalCount:items.length,hasMore:false})
const slots = Array.from({length:21}, (_,i) => new Date(Date.parse(day+'T07:00:00Z')+i*1800000).toISOString())
const access = '/yonetim/calisan-erisimleri'
const record = '/api/appointments/'+item.id
const move = '/yonetim/randevular/'+item.id+'/tasi'
const contentType={'.html':'text/html','.js':'text/javascript','.css':'text/css','.woff2':'font/woff2','.webp':'image/webp','.png':'image/png'}
const initialReads=new Set(['/api/staff-accounts/','/api/staff-invitations/',record])
const moveReads=new Set([record+'/move-availability',record+'/move-staff','/api/staff-members/'])

function gate() {
  let release=()=>{}
  const wait=new Promise(resolve=>{release=resolve})
  return {wait,release}
}

function fixture(route, options) {
  const owner = options.mode==='access' || options.mode==='owner'
  const time = options.mode!=='staff-reassign'
  const person = options.mode!=='staff-time'
  switch (route) {
    case '/api/auth/me': return [200,{email:owner?'owner@example.test':'staff@example.test',ownerAccess:owner,staffAccess:!owner,mfaEnabled:true,
      staffPermissions:owner?[]:['AppointmentRead',...(time?['AppointmentReschedule']:[]),...(person?['AppointmentReassign']:[])]},40]
    case '/api/business-profile/': return [200,{name:'Sentetik Operasyon Salonu',phone:null,email:null,address:null,version:id(7)},60]
    case '/api/subscription/access': return [200,{restrictionsApplied:false},75]
    case '/api/auth/csrf': return [200,{token:'synthetic'}]
    case '/api/staff-accounts/': return options.state==='error'?[503,{title:'Sentetik liste geçici olarak yüklenemedi.'},420]:[200,pageOf(Array.from({length:options.state==='empty'?0:8},(_,n)=>account(n))),420]
    case '/api/staff-invitations/': return options.state==='error'?[503,{title:'Sentetik davetler yüklenemedi.'},660]:[200,Array.from({length:options.state==='empty'?0:3},(_,n)=>invitation(n)),660]
    case record: return [200,owner?{...item,customerPhone:'+905000000001'}:item,260]
    case record+'/move-staff':
    case '/api/staff-members/': return [200,pageOf([member,other],50),720]
    case record+'/move-availability': return options.state==='error'?[503,{title:'Sentetik uygunluk geçici olarak alınamadı.'},460]:
      [200,{timeZone:'Europe/Istanbul',version:item.version,startsAt:options.state==='empty'?[]:time?slots:[item.startsAt],
        unavailableReasons:options.state==='empty'?[{code:'Leave',message:'Bu tarih için zaman bulunmuyor.'}]:[]},460]
    default: return [404,{title:'Beklenmeyen test isteği'}]
  }
}

const observe = () => {
  const shifts=[]
  let previous=-Infinity, first=-Infinity, windowTotal=0
  window.clsEvidence={supported:PerformanceObserver.supportedEntryTypes.includes('layout-shift'),cls:0,shifts}
  if (!window.clsEvidence.supported) return
  const rect = ({x,y,width,height}) => ({x,y,width,height})
  new PerformanceObserver(list=>{
    for (const entry of list.getEntries()) {
      if (entry.hadRecentInput) continue
      if(entry.startTime-previous>=1000 || entry.startTime-first>=5000) { first=entry.startTime; windowTotal=0 }
      previous=entry.startTime
      windowTotal+=entry.value
      window.clsEvidence.cls=Math.max(window.clsEvidence.cls,windowTotal)
      shifts.push({time:entry.startTime,value:entry.value,sources:entry.sources.map(({node,previousRect,currentRect})=>({
        node:(node?.nodeName??'')+(node?.id?'#'+node.id:'')+(typeof node?.className==='string'?'.'+node.className:''),
        text:node?.textContent?.trim()?.slice(0,80),from:rect(previousRect),to:rect(currentRect)}))})
    }
  }).observe({type:'layout-shift',buffered:true})
}

async function run() {
  const root=path.resolve(process.argv[2]??path.join(__dirname,'../../src/Server/wwwroot'))
  const output=path.resolve(process.argv[3]??path.join(__dirname,'../../.local/staff-cls-results'))
  await fs.mkdir(output,{recursive:true})
  const traffic=[]
  let activeProbe
  const server=http.createServer(async (req,res)=>{
    try {
      const url=new URL(req.url,'http://127.0.0.1'), route=url.pathname
      if(route.startsWith('/api/')) {
        const options=JSON.parse(decodeURIComponent((req.headers.cookie??'').match(/staffCls=([^;]+)/)?.[1]??'%7B%7D'))
        const [status,body,delay]=fixture(route,options)
        traffic.push({route,status,delay:options.fast?0:delay??0})
        if(!options.fast && delay) {
          const gate=initialReads.has(route)?activeProbe?.initial:moveReads.has(route)?activeProbe?.availability:undefined
          await Promise.all([new Promise(resolve=>setTimeout(resolve,delay)),gate?.wait])
        }
        res.writeHead(status,{'Content-Type':'application/json','Cache-Control':'no-store'}).end(JSON.stringify(body));return
      }
      const file=path.resolve(root,route.startsWith('/assets/')?'.'+route:'index.html')
      assert.ok(file.startsWith(root+path.sep))
      res.writeHead(200,{'Content-Type':contentType[path.extname(file)]??'application/octet-stream',
        'Cache-Control':route.startsWith('/assets/')?'public, max-age=3600':'no-store'}).end(await fs.readFile(file))
    } catch {res.writeHead(500).end()}
  })
  await new Promise((resolve,reject)=>server.once('error',reject).listen(0,'127.0.0.1',resolve))
  const url='http://127.0.0.1:'+server.address().port
  const browser=await chromium.launch(process.env.CLS_CHANNEL==='chrome'?{channel:'chrome'}:{})
  const results=[]
  async function probe(context, options, width, engine) {
    activeProbe={initial:gate(),availability:gate()}
    await context.addCookies([{name:'staffCls',value:encodeURIComponent(JSON.stringify(options)),url}])
    const page=await context.newPage()
    page.setDefaultTimeout(7500)
    const route=options.mode==='access'?access:move
    const heading=options.mode==='access'?'Çalışan erişimleri':'Randevuyu taşı'
    const start=traffic.length
    await page.clock.setFixedTime(new Date('2026-11-22T08:00:00Z'))
    await page.addInitScript(observe)
    await page.goto(url+route,{waitUntil:'domcontentloaded'})
    await page.getByRole('heading',{name:heading,exact:true}).waitFor()
    let loadingGeometry
    if(!options.fast) {
      const loading=options.mode==='access'?'Çalışan hesapları yükleniyor…':'Randevu bilgileri yükleniyor…'
      await page.getByText(loading,{exact:true}).waitFor()
      loadingGeometry=await page.evaluate(()=>{
        const invitation=document.querySelector('#staff-invitation-title')
        return {heading:document.querySelector('h1')?.getBoundingClientRect().y,
          laterHeading:invitation?.getClientRects().length?invitation.getBoundingClientRect().y:null}
      })
      activeProbe.initial.release()
      if(options.mode!=='access') {
        await page.getByText('Uygun saatler yükleniyor…',{exact:true}).waitFor()
        loadingGeometry.summaryVisible=await page.getByText('Taşıma özeti',{exact:true}).isVisible()
      }
    }
    activeProbe.availability.release()
    if(options.mode==='access') {
      if(options.state==='error') await page.getByRole('button',{name:'Davetleri yenile'}).waitFor()
      else if(options.state==='empty') await page.getByText('Geçerli bekleyen davet yok.').waitFor()
      else await page.getByRole('list',{name:'Bekleyen davetler',exact:true}).waitFor()
    } else {
      if(options.state==='error') await page.getByText('Uygun saatler alınamadı').waitFor()
      else if(options.state==='empty') await page.getByText('Bu seçimle uygun saat bulunamıyor').waitFor()
      else if(options.mode==='staff-reassign') await page.getByText('Seçili çalışan mevcut randevu saatinde uygun.').waitFor()
      else await page.getByRole('radio').first().waitFor()
      if(options.mode!=='staff-time' && options.state!=='error') await page.locator('#appointment-staffMemberId option[value="'+other.id+'"]').waitFor({state:'attached'})
    }
    await page.evaluate(async()=>{
      await document.fonts.ready
      await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))
    })
    // Let the observer receive the final painted frame before taking the sample.
    await page.waitForTimeout(120)
    const measure=await page.evaluate(()=>({ ...window.clsEvidence,innerWidth,devicePixelRatio,overflow:document.documentElement.scrollWidth-innerWidth,
      heading:document.querySelector('h1')?.getBoundingClientRect().y,laterHeading:document.querySelector('#staff-invitation-title')?.getBoundingClientRect().y }))
    if(engine!=='webkit') assert.ok(measure.supported,'Chromium Layout Instability API gerekli')
    if(!measure.supported) measure.cls=null
    const label=`${options.mode}-${width}-${options.state}-${options.fast?'warm':'delayed'}-${engine}`
    results.push({label,...measure,loadingGeometry,api:traffic.slice(start)})
    await fs.writeFile(path.join(output,'measurements.json'),JSON.stringify(results,null,2))
    if([320,390,1440].includes(width) && options.state==='filled' && !options.fast && engine==='chromium') await page.screenshot({path:path.join(output,label+'.png')})
    assert.ok(measure.overflow<=1,label+' taşma')
    if(engine==='chrome-zoom200') assert.equal(measure.devicePixelRatio,2,'Chrome doğal %200 yakınlaştırma')
    if (!process.env.CLS_BASELINE) {
      if(measure.supported) assert.ok(measure.cls<.10,`${label} CLS ${measure.cls}`)
      if(loadingGeometry) {
        assert.ok(Math.abs(measure.heading-loadingGeometry.heading)<=1,label+' başlık hareket etti')
        assert.equal(loadingGeometry.laterHeading,null,label+' davet bölümü liste tamamlanmadan açıldı')
        assert.ok(!loadingGeometry.summaryVisible,label+' özet saatler sonuçlanmadan açıldı')
      }
    }
    if(options.mode==='access' && options.state==='filled') {
      const shortcut=page.getByRole('button',{name:'Davet oluştur',exact:true}).first()
      await shortcut.press('Enter')
      assert.equal(await page.evaluate(()=>document.activeElement.id),'staff-invitation-title')
      await page.locator('#invite-email').fill('taslak@example.test')
      await page.getByRole('button',{name:'Bölüm kısayollarına dön',exact:true}).first().press('Enter')
      assert.equal(await page.evaluate(()=>document.activeElement.getAttribute('aria-label')),'Erişim bölümleri')
      assert.equal(await page.locator('#invite-email').inputValue(),'taslak@example.test')
    } else if(options.mode!=='access' && options.state==='filled') {
      assert.equal(await page.getByLabel('Tarih',{exact:true}).count(),options.mode==='staff-reassign'?0:1)
      assert.equal(await page.getByRole('combobox',{name:'Çalışan'}).count(),options.mode==='staff-time'?0:1)
      if(width<=600) assert.equal(await page.locator('details:has(summary:text-is("Taşıma özeti"))').getAttribute('open'),null)
      await page.getByRole('button',{name:'Vazgeç'}).focus()
      assert.equal(await page.evaluate(()=>document.activeElement.matches(':focus-visible')),true)
    } else if(options.mode!=='access' && options.state==='error') {
      const retry=page.getByRole('button',{name:'Güncel bilgileri ve saatleri yükle'})
      assert.ok(await retry.isEnabled(),label+' yeniden deneme devre dışı')
      const refreshed=page.waitForResponse(response=>new URL(response.url()).pathname===record)
      await retry.press('Enter')
      assert.equal((await refreshed).status(),200)
    }
    await page.close()
  }
  try {
    const probes=[]
    for(const mode of ['access','staff-time','staff-reassign','staff-both']) for(const width of [320,360,390,768,1440]) probes.push([{mode,state:'filled'},width])
    for(const mode of ['access','staff-both']) for(const state of ['empty','error','filled']) probes.push([{mode,state,fast:state==='filled'},390])
    probes.push([{mode:'owner',state:'filled'},390])
    for(const [options,width] of probes) {
      const context=await browser.newContext({viewport:{width,height:960},locale:'tr-TR',reducedMotion:'reduce'})
      try {
        if(options.fast) {
          const warm=await context.newPage()
          await warm.goto(url,{waitUntil:'load'})
          await warm.close()
        }
        await probe(context,options,width,'chromium')
      } finally { await context.close() }
    }
    if(process.env.CLS_WEBKIT) {
      const apple=await webkit.launch(process.env.CLS_WEBKIT==='1'?{}:{executablePath:process.env.CLS_WEBKIT})
      try {
        for(const mode of ['access','staff-time','staff-reassign','staff-both']) {
          const context=await apple.newContext({viewport:{width:390,height:960},locale:'tr-TR',reducedMotion:'reduce'})
          try { await probe(context,{mode,state:'filled'},390,'webkit') } finally { await context.close() }
        }
      } finally { await apple.close() }
    }
    if(process.env.CLS_NATIVE_ZOOM) {
      const temporary=await fs.realpath(os.tmpdir())
      const profile=await fs.realpath(await fs.mkdtemp(path.join(temporary,'staff-cls-chrome-')))
      assert.equal(path.dirname(profile),temporary)
      const native=await chromium.launchPersistentContext(profile,{channel:'chrome',viewport:null,args:['--window-size=1440,1000']})
      try {
        const settings=await native.newPage()
        await settings.goto('chrome://settings/appearance')
        await settings.locator('#zoomLevel').selectOption('2')
        await settings.close()
        for(const mode of ['access','staff-time','staff-reassign','staff-both']) await probe(native,{mode,state:'filled'},712,'chrome-zoom200')
      } finally {
        await native.close()
        await fs.rm(profile,{recursive:true,force:true})
      }
    }
  } finally {
    activeProbe?.initial.release()
    activeProbe?.availability.release()
    await fs.writeFile(path.join(output,'measurements.json'),JSON.stringify(results,null,2))
    console.log(JSON.stringify(results.map(({label,cls,overflow})=>({label,cls,overflow}))))
    await browser.close()
    await new Promise(resolve=>server.close(resolve))
  }
}
run().catch(error=>{console.error(error);process.exitCode=1})
