const assert = require('node:assert/strict')
const { randomUUID } = require('node:crypto')
const { get: httpGet } = require('node:http')
const { join } = require('node:path')

const istanbul = new Intl.DateTimeFormat('sv-SE', { timeZone:'Europe/Istanbul', dateStyle:'short' })
function shift(day, days) {
  const value = new Date(day + 'T12:00:00Z')
  value.setUTCDate(value.getUTCDate() + days)
  return value.toISOString().slice(0,10)
}

async function runStaffLeave({ fixture, browser, pa, pb, a, b, origin, api, get, post, raw, sql,
  date, serviceId, memberId, configureMfa, totp, traffic, setStage }) {
  const memberPath = '/staff-members/' + memberId
  const leave = memberPath + '/leave'
  const panelPath = tenant => origin + '/isletme/' + tenant.Slug + '/yonetim/personel/' + memberId + '/izinler'
  const at = (day, time) => day + 'T' + time + ':00+03:00'
  const today = istanbul.format(new Date())
  const monthStart = today.slice(0,7) + '-01'
  const next = new Date(monthStart + 'T12:00:00Z')
  next.setUTCMonth(next.getUTCMonth() + 1)
  const nextMonth = next.toISOString().slice(0,10)
  const range = (from, to, pageSize = 50) => leave + '?' + new URLSearchParams({ from:at(from,'00:00'), to:at(to,'00:00'), pageSize:String(pageSize) })
  const pace = async () => {
    const now=Date.now()
    const active=traffic.filter(item=>now-item.time<61_000)
    const staff=active.filter(item=>item.staff)
    const recent=active.length>=85 ? active : staff.length>=20 ? staff : null
    if (!recent) return
    console.log('Mevcut istek kotasının yenilenmesi bekleniyor.')
    await new Promise(resolve=>setTimeout(resolve,61_000-(now-recent.at(-1).time)))
  }
  const availability = async tenant => {
    const path = '/' + tenant.Slug + '/api/public-booking/availability?' + new URLSearchParams({ serviceId, staffMemberId:memberId, date })
    return new Promise((resolve,reject)=>{
      const request = httpGet({hostname:'127.0.0.1',port:fixture.Port,path,headers:{Host:'randevu.firma.test:'+fixture.Port},timeout:15000},response=>{
        const parts=[]
        response.on('data',chunk=>parts.push(chunk))
        response.on('error',reject)
        response.on('end',()=>{
          try {
            assert.equal(response.statusCode,200,'Müşteri uygunluğu')
            resolve(JSON.parse(Buffer.concat(parts).toString()).startsAt)
          } catch (error) { reject(error) }
        })
      })
      request.on('timeout',()=>request.destroy(new Error('Müsaitlik isteği zaman aşımına uğradı.')))
      request.on('error',reject)
    })
  }
  const setup = async (p,t) => {
    const days = Array.from({length:7},(_,day)=>({day,isClosed:false,opensAt:'09:00',closesAt:'19:00'}))
    const business = await get(p,t,'/business-hours/')
    await post(p,t,'/business-hours/',{version:business.version,days})
    const service = (await post(p,t,'/services/',{id:serviceId,name:'Sentetik kesim',durationMinutes:30,price:'500.00'},201)).body
    const buffers = (await post(p,t,'/services/'+serviceId+'/buffers',{version:service.version,bufferBeforeMinutes:10,bufferAfterMinutes:10})).body
    const member = (await post(p,t,'/staff-members/',{id:memberId,name:t===a?'Zeynep Demircioğlu':'Deniz Kaya'},201)).body
    await post(p,t,memberPath+'/services',{version:member.version,services:[{id:serviceId,version:buffers.version}]})
    const current = await get(p,t,memberPath)
    await post(p,t,memberPath+'/hours',{version:current.version,days})
    return buffers
  }
  const visit = async (p,t) => {
    await pace()
    const response=await p.goto(panelPath(t))
    assert.equal(response.status(),200,'İzin belgesi')
    try { await p.getByRole('heading',{name:'İzinler',exact:true}).waitFor() }
    catch (error) {
      console.log('İzin belgesi:',new URL(p.url()).pathname,await p.title(),await p.locator('h1,h2,[role=alert]').allTextContents(),
        await p.locator('script[src]').evaluateAll(tags=>tags.map(tag=>tag.getAttribute('src'))))
      throw error
    }
    await p.getByText('İzinler yükleniyor…',{exact:true}).waitFor({state:'hidden'})
  }
  const open = async p => { await pace(); await p.getByRole('button',{name:'İzin ekle',exact:true}).click() }
  const startField = p => p.getByLabel('Başlangıç tarihi',{exact:true})
  const formRange = async (p,start,end,first,last) => {
    if (first) await p.getByRole('radio',{name:'Saat aralığı'}).check()
    await startField(p).fill(start)
    await p.getByLabel(first?'Bitiş tarihi':'Son izin günü',{exact:true}).fill(end)
    if (first) {
      await p.getByLabel('Başlangıç saati',{exact:true}).fill(first)
      await p.getByLabel('Bitiş saati',{exact:true}).fill(last)
    }
  }
  const save = async p => { await pace(); await p.getByRole('button',{name:'İzni kaydet',exact:true}).click() }
  const saved = p => p.getByText('İzin kaydedildi.',{exact:true}).waitFor()
  const destroy = async p => {
    await pace()
    await p.getByRole('dialog').getByRole('button',{name:'İzni kaldır',exact:true}).click()
    await p.getByText('İzin kaldırıldı.',{exact:true}).waitFor()
  }
  const screen = async (p,name,width) => {
    await p.setViewportSize({width,height:950})
    await p.evaluate(() => document.fonts.ready)
    assert(await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Yatay taşma '+name)
    if (fixture.Screens) await p.screenshot({path:join(fixture.Screens,name+'-'+width+'.png'),fullPage:true})
  }
  if (fixture.LeaveLayoutOnly) {
    setStage('Owner izin sekmesi dar ekran kabulü')
    const member = (await post(pa,a,'/staff-members/',{id:memberId,name:'Zeynep Demircioğlu'},201)).body
    await post(pa,a,leave,{id:randomUUID(),version:member.version,startsAt:at(today,'13:00'),endsAt:at(today,'15:00')})
    await new Promise(resolve=>setTimeout(resolve,61_000))
    await visit(pa,a)
    const nav = pa.getByRole('navigation',{name:'Personel görevleri'})
    for (const width of [320,390,768,1280]) {
      await screen(pa,'izin-liste',width)
      assert(await nav.evaluate(el=>el.scrollWidth <= el.clientWidth), 'Yeni sekme kesiliyor '+width)
    }
    await open(pa)
    await screen(pa,'izin-tam-gun',320)
    await screen(pa,'izin-tam-gun',390)
    console.log('Gerçek Chrome: dört genişlikte tüm Owner sekmeleri görünür, dar ekranda form kullanılabilir.')
    return
  }
  const serviceA = await setup(pa,a)
  await setup(pb,b)
  const appointment = (await post(pa,a,'/appointments/',{requestKey:randomUUID(),serviceId,serviceVersion:serviceA.version,
    staffMemberId:memberId,startsAt:at(date,'11:00'),customerName:'Sentetik müşteri',customerPhone:'05000000001'},201)).body
  const booked = '/appointments/' + appointment.id
  const beforeAppointment = await get(pa,a,booked)
  const firstSlots = await availability(a), otherSlots = await availability(b)
  assert(firstSlots.some(slot=>Date.parse(slot)===Date.parse(at(date,'14:00'))))

  // Provisioning also uses this loopback IP before the browser traffic is counted.
  console.log('Kurulumdan sonra ortak istek kotasının yenilenmesi bekleniyor.')
  await new Promise(resolve=>setTimeout(resolve,61_000))
  setStage('izin ekranı açılışı')
  pa.on('response',response=>{
    const url=new URL(response.url())
    if (response.status() >= 400 && (url.pathname.includes('/staff-members/') || url.pathname.endsWith('/subscription/access')))
      console.log('İzin API durum kodu: '+response.status())
  })
  await visit(pa,a)
  await screen(pa,'izin-ilk-liste',1280)
  setStage('boş izin listesi')
  await pa.getByText('Bu ay için kayıtlı izin yok.',{exact:true}).waitFor()
  setStage('geçersiz 366 gün sınırı')
  await open(pa)
  await formRange(pa,today,shift(today,367))
  await save(pa)
  await pa.getByText('İzin en fazla 366 gün sürebilir.',{exact:true}).waitFor()
  setStage('tam gün izin')
  const fullDay = today.endsWith('-01') ? shift(today,1) : today
  await formRange(pa,fullDay,fullDay)
  await screen(pa,'izin-tam-gun',390)
  await save(pa); await saved(pa)
  const full = (await get(pa,a,range(fullDay,shift(fullDay,1)))).items[0]
  assert.equal(Date.parse(full.startsAt),Date.parse(at(fullDay,'00:00')))
  assert.equal(Date.parse(full.endsAt),Date.parse(at(shift(fullDay,1),'00:00')))
  setStage('mevcut randevu ve tampon reddi')
  await open(pa)
  for (const start of ['10:50','11:00']) {
    await formRange(pa,date,date,start,start === '10:50' ? '11:00' : '11:10')
    await save(pa)
    await pa.getByRole('alert').filter({hasText:'Randevu değişmedi'}).waitFor()
    assert.equal(await pa.getByLabel('Başlangıç saati',{exact:true}).inputValue(),start)
  }
  await screen(pa,'izin-randevu-cakismasi',390)
  assert.deepEqual(await get(pa,a,booked),beforeAppointment)

  setStage('saatlik izin, müsaitlik ve tenant sınırı')
  await formRange(pa,date,date,'14:00','15:00')
  await save(pa); await saved(pa)
  const timed = (await get(pa,a,range(date,shift(date,1)))).items.find(item=>Date.parse(item.startsAt)===Date.parse(at(date,'14:00')))
  assert(timed,'Saatli izin kaydedildi')
  assert(!(await availability(a)).some(slot=>Date.parse(slot)===Date.parse(at(date,'14:00'))))
  assert.deepEqual(await availability(b),otherSlots)
  assert.equal((await get(pb,b,range(date,shift(date,1)))).items.length,0)
  if (!date.startsWith(monthStart.slice(0,7))) await pa.getByRole('button',{name:'Sonraki ay'}).click()
  await pa.getByRole('button',{name:/14\.00–15\.00 iznini düzenle/}).click()
  await formRange(pa,date,date,'14:00','15:30')
  await screen(pa,'izin-duzenle',768)
  await pa.getByRole('button',{name:'Değişiklikleri kaydet'}).click(); await saved(pa)
  await open(pa)
  await formRange(pa,date,date,'14:30','16:00'); await save(pa)
  await pa.getByRole('alert').filter({hasText:'başka bir izinle kesişiyor'}).waitFor()
  await pa.getByRole('button',{name:'Vazgeç',exact:true}).click()
  await pa.getByRole('button',{name:/14\.00–15\.30 iznini kaldır/}).click()
  await screen(pa,'izin-kaldir',390); await destroy(pa)
  assert.deepEqual(await availability(a),firstSlots)
  assert.deepEqual(await get(pa,a,booked),beforeAppointment)

  setStage('mükerrer istek ve eski sürüm')
  await open(pa)
  await formRange(pa,date,date,'16:00','16:30')
  const requests = []
  let forwardedStatus = 0
  const observe = req => { if (req.method()==='POST' && new URL(req.url()).pathname.endsWith(leave)) requests.push(req.postDataJSON()) }
  pa.on('request',observe)
  await pa.route(url=>url.origin===origin && url.pathname==='/isletme/'+a.Slug+'/api'+leave,async route=>{
    try {
      const request=route.request()
      if (request.method()==='POST') {
        // Node does not inherit Chrome's resolver rules. Forward only to the verified fixture loopback.
        const headers=await request.allHeaders()
        forwardedStatus=(await raw(a,leave,headers.cookie,request.postDataJSON(),headers['x-csrf-token'])).status
      }
    } catch { forwardedStatus = -1 }
    finally { await route.abort('failed') }
  },{times:1})
  await save(pa)
  await pa.getByRole('button',{name:'Aynı isteği yeniden dene'}).click()
  await saved(pa); pa.off('request',observe)
  assert.equal(forwardedStatus,200,'Kesinti öncesi izin yazımı')
  assert.equal(requests.length,2); assert.deepEqual(requests[0],requests[1])
  const duplicates=(await get(pa,a,range(date,shift(date,1)))).items.filter(item=>item.id===requests[0].id)
  assert.equal(duplicates.length,1)
  await open(pa); await formRange(pa,date,date,'17:00','17:30')
  const current = await get(pa,a,memberPath)
  await post(pa,a,leave,{id:randomUUID(),version:current.version,startsAt:at(date,'18:00'),endsAt:at(date,'18:15')})
  await save(pa)
  await pa.getByRole('button',{name:'Güncel izinleri yükle'}).click()
  assert.equal(await pa.getByLabel('Başlangıç saati',{exact:true}).inputValue(),'17:00')
  await save(pa); await saved(pa)

  setStage('çok gün, ay sınırı ve sayfalama')
  await visit(pa,a)
  const previousEnd = shift(monthStart,-1)
  await open(pa); await formRange(pa,previousEnd,monthStart); await save(pa); await saved(pa)
  const prevId = (await get(pa,a,range(previousEnd,monthStart))).items.find(item=>Date.parse(item.startsAt)===Date.parse(at(previousEnd,'00:00')))?.id
  assert(prevId)
  assert((await get(pa,a,range(monthStart,nextMonth))).items.some(item=>item.id===prevId))
  await pa.getByRole('button',{name:'Önceki ay'}).click()
  await pa.getByRole('list',{name:'Personel izinleri'}).getByText('Tam gün',{exact:true}).waitFor()
  // Historical seed stays inside the guarded fixture and leaves the real API to prove pagination.
  const seed = shift(previousEnd,-50)
  sql(a.Database,`INSERT INTO "StaffLeaves" ("Id","StaffMemberId","StartsAt","EndsAt","RequestHash","IsRemoved")
    SELECT gen_random_uuid(),'${memberId}', TIMESTAMPTZ '${at(seed,'08:00')}' + n*interval '45 minutes',
    TIMESTAMPTZ '${at(seed,'08:15')}' + n*interval '45 minutes',repeat('A',64),false FROM generate_series(0,20) n;`)
  await pa.getByRole('button',{name:'Önceki ay'}).click()
  await pa.getByRole('button',{name:'Sonraki sayfa'}).click()
  await pa.getByText(/21–21 kayıt · Sayfa 2/).waitFor()
  await visit(pa,a)
  for (const width of [320,390,768,1280]) await screen(pa,'izin-liste',width)

  setStage('Staff, pasif personel ve abonelik')
  await pace()
  const email='staff-leave@example.test', staff={...a,Password:'M9!x'+randomUUID()+randomUUID()}
  const invitation = (await post(pa,a,'/staff-invitations/',{email,verifiedRecipient:true,permissions:['PersonnelRead']})).body
  const context = await browser.newContext({serviceWorkers:'block'})
  try {
    await context.route('**/*',route=>new URL(route.request().url()).origin===origin?route.continue():route.abort())
    const p = await context.newPage(); await p.goto(origin+'/giris')
    await post(p,a,'/staff-invitations/accept',{email,token:invitation.token,password:staff.Password,confirmPassword:staff.Password},204)
    const key=await configureMfa(p,staff,email)
    await post(p,a,'/auth/login',{email,password:staff.Password},202)
    await post(p,a,'/auth/mfa/login',{code:totp(key)},204)
    await api(p,a,range(monthStart,nextMonth),{status:403})
    await api(p,a,leave,{status:403,data:{}})
    await p.goto(panelPath(a))
    await p.getByRole('heading',{name:'Erişim izni yok',exact:true}).waitFor()
    assert.equal(await p.getByRole('link',{name:'İzinler',exact:true}).count(),0)
    assert.equal(await p.getByRole('button',{name:'İzin ekle',exact:true}).count(),0)
  } finally { await context.close() }
  const active = await get(pa,a,memberPath)
  await post(pa,a,memberPath+'/status',{version:active.version,isActive:false})
  await visit(pa,a)
  await pa.getByText(/Personel pasif. Mevcut izinleri/).waitFor()
  assert.equal(await pa.getByRole('button',{name:'İzin ekle',exact:true}).count(),0)
  const inactive = await get(pa,a,memberPath)
  await post(pa,a,leave,{id:randomUUID(),version:inactive.version,startsAt:at(date,'08:00'),endsAt:at(date,'08:15')},409)
  await post(pa,a,memberPath+'/status',{version:inactive.version,isActive:true})
  const priorMonth = "date_trunc('month',current_date - interval '1 month')::date"
  sql(a.Database,`INSERT INTO "SubscriptionPeriods" ("Id","StartsOn","EndsOn","DueOn","AmountTry","RecordedBy","RecordedAt","Version")
    VALUES(gen_random_uuid(),${priorMonth},(${priorMonth}+interval '1 month')::date,current_date-1,700,gen_random_uuid(),now(),gen_random_uuid());`)
  await visit(pa,a)
  await pa.getByText(/Abonelik yazma kısıtı nedeniyle/).waitFor()
  assert(await pa.getByRole('list',{name:'Personel izinleri'}).isVisible())
  assert.equal(await pa.getByRole('button',{name:'İzin ekle',exact:true}).count(),0)
  const restricted=await post(pa,a,leave,{id:randomUUID(),version:(await get(pa,a,memberPath)).version,startsAt:at(date,'08:00'),endsAt:at(date,'08:15')},403)
  assert.equal(restricted.body.code,'subscription_read_only')
  assert.deepEqual(await availability(b),otherSlots)
  console.log('Faz 2 gerçek API/Chrome: tam gün, saatli, çok gün, düzenleme, kaldırma, tampon ve randevu, uygunluk, izolasyon, Staff, pasif/abonelik, sürüm/tekrar ve sayfalama geçti.')
}

module.exports = { runStaffLeave }
