const assert = require('node:assert/strict')
const { randomUUID } = require('node:crypto')
const { request } = require('node:http')
const { spawn } = require('node:child_process')
const { readFileSync } = require('node:fs')
const { join } = require('node:path')
const { chooseBooking } = require('./p13-booking.cjs')
const rateWindow = () => new Promise(resolve=>setTimeout(resolve,61000))

async function runBooking({ fixture, browser, pa, pb, a, b, origin, getPanel, postPanel,
  staffCheck, sql, sqlArgs, operate, poll, date, serviceId, memberId, setStage }) {
  const bookingOrigin = 'http://randevu.firma.test:' + fixture.Port
  const platform = 'firma_randevu_mt_platform'
  const base = tenant => '/' + tenant.Slug
  const api = tenant => base(tenant) + '/api/public-booking'
  const at = time => date + 'T' + time + ':00+03:00'
  const phones = ['05000000001','05000000002','05000000003','05000000004','05000000005']
  const footprint = db => sql(db, [
    'Appointments', 'AppointmentAudits', 'PublicAppointmentAccesses', 'PublicBookingQuotaEvents',
    'SubscriptionPeriods', 'SubscriptionPayments', 'WhatsAppJobs', 'WhatsAppConsents',
  ].map(table => 'SELECT count(*) || \':\' || md5(COALESCE(string_agg(to_jsonb(t)::text, \'|\' ORDER BY to_jsonb(t)::text), \'\')) FROM "'+table+'" t;').join('\n'))

  function http(path, { host = new URL(bookingOrigin).host, headers = {}, data } = {}) {
    return new Promise((resolve, reject) => {
      const payload = data === undefined ? undefined : typeof data === 'string' ? data : JSON.stringify(data)
      const req = request({
        hostname: '127.0.0.1', port: fixture.Port, path, method: payload === undefined ? 'GET' : 'POST',
        timeout: 16000, headers: { Host: host, ...(payload === undefined ? {} : {
          'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(payload),
        }), ...headers },
      }, response => {
        const parts = []
        response.on('data', value => parts.push(value))
        response.on('error', reject)
        response.on('end', () => {
          const text = Buffer.concat(parts).toString()
          try { resolve({ status: response.statusCode, headers: response.headers,
            value: response.headers['content-type']?.includes('json') ? JSON.parse(text) : null }) }
          catch { reject(new Error('Fixture JSON response could not be read')) }
        })
      })
      req.on('error', reject)
      req.on('timeout', () => req.destroy(new Error('Fixture HTTP timeout')))
      req.end(payload)
    })
  }

  async function inspect(path, status, options) {
    const result = await http(path, options)
    assert.equal(result.status, status, path)
    assert.equal(result.headers['cache-control'], 'no-store', path)
    assert.equal(result.headers['referrer-policy'], 'no-referrer', path)
    return result
  }

  async function proof(tenant, intent = false) {
    const response = await inspect(api(tenant) + '/csrf' + (intent ? '?intent=true' : ''), 200)
    const cookie = response.headers['set-cookie']?.[0]
    assert.match(cookie, /; path=\//i)
    assert.match(cookie, /; httponly/i)
    assert.match(cookie, /; samesite=strict/i)
    assert.doesNotMatch(cookie, /; domain=/i)
    const { token, ...creation } = response.value
    return { creation, headers: { Cookie: cookie.split(';',1)[0], Origin: bookingOrigin, 'X-CSRF-TOKEN': token } }
  }
  const mutate = (tenant,path,sealed,data,token) => http(api(tenant)+path,{
    headers:{...sealed.headers,...(token?{Authorization:'Bearer '+token}:{})},data,
  })
  const read = (tenant,id,token,status) => inspect(api(tenant)+'/appointments/'+id,status,{
    headers:token?{Authorization:'Bearer '+token}:{},
  })
  async function prepare(page,t,letter) {
    const schedule = Array.from({ length: 7 }, (_,day)=>({
      day,isClosed:false,opensAt:letter==='A'?'09:00':'10:00',closesAt:'19:00',
    }))
    const hours = await getPanel(page,t,'/business-hours/')
    await postPanel(page,t,'/business-hours/',{version:hours.version,days:schedule})
    const service = (await postPanel(page,t,'/services/',{
      id:serviceId,name:'Kesim '+letter,durationMinutes:30,price:letter==='A'?'500.00':'600.00',
    },201)).body
    const member = (await postPanel(page,t,'/staff-members/',{id:memberId,name:'Çalışan '+letter},201)).body
    await postPanel(page,t,'/staff-members/'+memberId+'/services',{version:member.version,services:[{id:serviceId,version:service.version}]})
    const saved = await getPanel(page,t,'/staff-members/'+memberId)
    await postPanel(page,t,'/staff-members/'+memberId+'/hours',{version:saved.version,days:schedule})
    const current = await getPanel(page,t,'/booking-policy/')
    const policy = (await postPanel(page,t,'/booking-policy/',{
      version:current.version,leadMinutes:letter==='A'?10:20,horizonDays:30,slotMinutes:30,
      customerCancellationLeadMinutes:30,requiresBusinessApproval:letter==='A',
    })).body
    return {service,policy}
  }
  const appointmentPath = id=>'/appointments/'+id

  async function command(t, prepared, time, phone = phones[0]) {
    const seal = await proof(t,true)
    return {seal,data:{...seal.creation,serviceId,staffMemberId:memberId,serviceVersion:prepared.service.version,
      policyVersion:prepared.policy.version,startsAt:at(time),customerName:'Sentetik '+(t===a?'A':'B'),customerPhone:phone}}
  }

  async function withLock(db, statement, exercise, release = 'COMMIT;') {
    const child=spawn('docker',sqlArgs(db),{windowsHide:true})
    child.stderr.resume()
    const done=new Promise(resolve=>child.once('close',resolve))
    try {
      await new Promise((resolve,reject)=>{
        const timeout=setTimeout(()=>reject(new Error('Fixture lock timeout')),5000)
        child.once('error',reject)
        child.stdout.on('data',chunk=>{if(chunk.toString().includes('held')) { clearTimeout(timeout);resolve() }})
        child.stdin.write('BEGIN;\n'+statement+"\nSELECT 'held';\n")
      })
      return await exercise()
    } finally {
      child.stdin.end(release+'\n')
      if (await done !== 0) throw new Error('Fixture lock session failed')
    }
  }

  async function maintenance(ma,mb) {
    setStage('gerçek public rezervasyon yazımı ve MT08B drain')
    const op=randomUUID(), state=JSON.parse(operate(a,op,'state'))
    const candidates=[]
    for(const phone of phones) candidates.push(await command(a,ma,'10:00',phone))
    const other=await command(b,mb,'10:00')
    const before=footprint(a.Database)
    const waiting="SELECT count(*) FROM pg_stat_activity WHERE datname='"+a.Database+"' AND wait_event_type='Lock' AND usename LIKE 'mt07_runtime_%';"
    const open=x=>mutate(a,'/appointments',x.seal,x.data)
    const writers=[]
    let queued
    await withLock(a.Database,'SELECT "Id" FROM "StaffMembers" WHERE "Id"=\''+memberId+'\' FOR UPDATE;',async()=>{
      for(const candidate of candidates.slice(0,4)) writers.push(open(candidate))
      await poll(()=>Number(sql('postgres',waiting)),n=>n===4,'Dört public transaction satır kilidini beklemedi')
      const sessionSql="SELECT sessions FROM pg_stat_database WHERE datname='"+platform+"';"
      const sessions=Number(sql('postgres',sessionSql))
      queued=open(candidates[4])
      await poll(()=>Number(sql('postgres',sessionSql)),n=>n===sessions+1,'Kuyruk isteği rota okumasına ulaşmadı')
      operate(a,op,'maintenance',state)
      assert.equal((await open(candidates[4])).status,404)
      const [book,profile]=await Promise.all([mutate(b,'/appointments',other.seal,other.data),getPanel(pb,b,'/business-profile/')])
      assert.equal(book.status,201)
      assert.match(profile.name,/B$/)
    })
    assert.deepEqual((await Promise.all(writers)).map(result=>result.status).sort(),[201,409,409,409])
    assert.equal((await queued).status,503)
    operate(a,op,'drain')
    const after=footprint(a.Database)
    assert.notEqual(after,before)
    assert.equal(after.split('\n').slice(0,4).map(line=>line.split(':')[0]).join(','),'1,1,1,1')
    assert.equal((await open(candidates[4])).status,404)
    assert.equal(footprint(a.Database),after)
    assert.equal(sql('postgres',"SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid=l.database WHERE d.datname='"+a.Database+
      "' AND l.locktype='advisory' AND l.classid=70808 AND l.objid=1;"),'0')
    operate(a,op,'schema')
    operate(a,op,'activate')
    await inspect(api(a)+'/catalog',503)
    assert.equal((await open(candidates[4])).status,503)
    assert.equal(footprint(a.Database),after)
    operate(a,op,'final')
    await inspect(api(a)+'/catalog',200)
    assert.equal(footprint(a.Database),after)
    console.log('Dört public transaction, bir yazım, eski rota 503, yeni rota 404, drain kilit temizliği ve A/B erişimi geçti.')
  }

  async function browsers(ma,mb) {
    setStage('Chrome rezervasyon ve sonuç bağlantısı')
    const context=await browser.newContext({viewport:{width:1280,height:900},serviceWorkers:'block'})
    const external=[], unexpected=[], errors=[]
    let expected=a
    try {
      await context.route('**/*',route=>{
        const target=new URL(route.request().url())
        if(target.origin!==bookingOrigin) { external.push(target.hostname);return route.abort() }
        if (target.pathname.includes('/api/') && !target.pathname.startsWith(api(expected)+'/'))
          unexpected.push(target.pathname)
        return route.continue()
      })
      const page=await context.newPage()
      page.on('pageerror',error=>errors.push(error.message))
      const network=[]
      page.on('response',response=>network.push(new URL(response.url()).pathname+':'+response.status()))
      const pageResponse=await page.goto(bookingOrigin+base(a))
      assert.equal(pageResponse.status(),200,'Booking document HTTP')
      assert.equal(pageResponse.headers()['cache-control'],'no-store')
      const preload=page.locator('link[rel="modulepreload"][href^="/assets/mt-static-AppRouter-"]')
      assert.equal(await preload.count(),1,'Booking document must preload its route')
      const sharedAsset=await http(await preload.getAttribute('href'))
      assert.equal(sharedAsset.status,200)
      assert.equal(sharedAsset.headers['cache-control'],'public, max-age=31536000, immutable')
      assert.equal(sharedAsset.headers['set-cookie'],undefined)
      try { await page.getByText('Kesim A',{exact:true}).waitFor({timeout:8000}) }
      catch {
        const summary=(await page.locator('body').innerText()).replace(/\s+/g,' ').slice(0,200)
        throw new Error('Katalog görünmedi: '+JSON.stringify({network,errors,summary}))
      }
      await page.locator('header').getByText('Sentetik MT05A A',{exact:true}).waitFor()
      await chooseBooking(page,date,'10:00')
      await page.getByLabel('Adınız ve soyadınız').fill('Tarayıcı Sentetik A')
      await page.getByLabel('Cep telefonu').fill(phones[0])
      await page.getByRole('button',{name:'Devam et',exact:true}).click()
      await page.getByRole('heading',{name:'Son kontrol',exact:true}).waitFor()
      for(const width of [1280,768,320,390]) {
        await page.setViewportSize({width,height:900})
        await page.evaluate(()=>document.fonts.ready)
        assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false)
        if(fixture.Screens) await page.screenshot({path:join(fixture.Screens,'mt05b-rezervasyon-'+width+'.png'),fullPage:true})
      }
      let sent
      page.on('request',req=>{if(req.method()==='POST'&&new URL(req.url()).pathname===api(a)+'/appointments') sent=req.postDataJSON()})
      const created=page.waitForResponse(r=>r.url()===bookingOrigin+api(a)+'/appointments'&&r.request().method()==='POST')
      await page.getByRole('button',{name:'Randevu talebi gönder',exact:true}).click()
      const response=await created
      assert.equal(response.status(),201)
      const appointment=await response.json()
      const repeat=await command(a,ma,'12:00')
      const limited=await mutate(a,'/appointments',repeat.seal,repeat.data)
      assert.equal(limited.status,429,'A telefon cooldown')
      assert.ok(Number(limited.headers['retry-after'])>0)
      await page.waitForURL(bookingOrigin+base(a)+'/sonuc/'+appointment.id)
      await page.getByRole('heading',{name:'İşletme onayı bekleniyor',exact:true}).waitFor()
      assert.equal(await page.locator('[autocomplete=one-time-code]').count(),0)
      if(fixture.Screens) await page.screenshot({path:join(fixture.Screens,'mt05b-sonuc-390.png'),fullPage:true})
      assert.ok(sent && sent.serviceVersion===ma.service.version)
      await page.reload()
      await page.getByText(/Yalnız randevu numarası erişim sağlamaz/).waitFor()
      await page.goto(bookingOrigin+base(a)+'/sonuc/'+appointment.id+'?gecersiz=1#erisim='+sent.accessSecret)
      await page.getByRole('heading',{name:'İşletme onayı bekleniyor',exact:true}).waitFor()
      assert.equal(page.url(),bookingOrigin+base(a)+'/sonuc/'+appointment.id)
      assert.equal(await page.evaluate(()=>localStorage.length+sessionStorage.length),0)
      assert.equal(await page.evaluate(token=>JSON.stringify(history.state).includes(token),sent.accessSecret),false)
      await pa.goto(origin+'/isletme/'+a.Slug+'/yonetim/randevular?tarih='+date)
      await pa.getByText('Tarayıcı Sentetik A',{exact:true}).first().waitFor()
      if(fixture.Screens) await pa.screenshot({path:join(fixture.Screens,'mt05b-panel-1280.png'),fullPage:true})
      assert.equal((await getPanel(pa,a,appointmentPath(appointment.id))).id,appointment.id)
      const bCookies=(await pb.context().cookies(origin)).map(c=>c.name+'='+c.value).join('; ')
      assert.equal((await http('/isletme/'+b.Slug+'/api'+appointmentPath(appointment.id),{
        host:new URL(origin).host,headers:{Cookie:bCookies},
      })).status,404)

      // Playwright routing disables the browser cache. Start the navigation scenario
      // in a fresh rate window while keeping the real server limit and origin checks.
      setStage('Chrome gecikmiş tenant yanıtı ve geri/ileri gezinme')
      await rateWindow()
      const bBefore=footprint(b.Database)
      const delayed=page.waitForRequest(req=>req.url().includes(api(a)+'/catalog'))
      const catalog=await inspect(api(a)+'/catalog',200)
      let release
      const wait=new Promise(resolve=>{release=resolve})
      await page.route('**'+api(a)+'/catalog?*',async route=>{
        await wait
        await route.fulfill({status:200,json:catalog.value}).catch(()=>{})
      },{times:1})
      try {
        await page.goto(bookingOrigin+base(a))
        await delayed
        expected=b
        await page.goto(bookingOrigin+base(b))
        await page.getByText('Kesim B',{exact:true}).waitFor()
        assert.equal(await page.getByText('Kesim A',{exact:true}).count(),0)
        release()
        expected=a
        await page.goBack()
        try { await page.getByText('Kesim A',{exact:true}).waitFor() }
        catch {
          const location=new URL(page.url())
          throw new Error('A işletmesine geri dönüş: '+JSON.stringify({path:location.pathname,network:network.slice(-22)}))
        }
        expected=b
        await page.goForward()
        await page.getByText('Kesim B',{exact:true}).waitFor()
      } finally { release() }
      assert.equal(footprint(b.Database),bBefore)
      assert.deepEqual(external,[])
      assert.deepEqual(unexpected,[])
      assert.deepEqual(errors,[])
      const other=await command(b,mb,'10:00',phones[0])
      const otherResult=await mutate(b,'/appointments',other.seal,other.data)
      assert.equal(otherResult.status,201)
      assert.equal(otherResult.value.price,'600.00')
      assert.equal(Date.parse(otherResult.value.startsAt),Date.parse(appointment.startsAt))
      await page.goto(bookingOrigin+base(b)+'/sonuc/'+otherResult.value.id+'#erisim='+other.data.accessSecret)
      await page.getByRole('heading',{name:'Randevunuz onaylandı',exact:true}).waitFor()
      await page.getByRole('button',{name:'Randevuyu iptal et',exact:true}).click()
      await page.getByRole('button',{name:'Evet, randevuyu iptal et',exact:true}).click()
      await page.getByRole('heading',{name:'Randevu iptal edildi',exact:true}).waitFor()
      console.log('Chrome 1280/768/320/390, sonuç bağlantısı, iptal, geri/ileri, gecikmiş yanıt ve A/B rezervasyonu geçti.')
      return {appointment,sent,other:otherResult.value}
    } finally { await context.close() }
  }

  async function routingAndSecurity(ma, created) {
    setStage('routing, CSRF ve rezervasyon erişim kanıtı')
    const {appointment,sent,other}=created
    const beforeB=footprint(b.Database)
    for(const path of ['/', '/missing/api/public-booking/catalog','/admin/api/public-booking/catalog',
      '/api/public-booking/catalog','/%6dt05a-a/api/public-booking/catalog',
      base(a)+'/api/subscription',base(a)+'/api/auth/csrf',base(a)+'/api/targets',
      base(a)+'/api/public-booking/missing','/isletme/'+a.Slug+'/api/business-profile/']) {
      const r=await http(path)
      assert.equal(r.status,404,path)
      assert.doesNotMatch(r.headers['content-type']??'',/text\/html/)
    }
    assert.notEqual((await http(api(a)+'/catalog',{host:'invalid.test'})).status,200)
    assert.equal((await http(api(a)+'/catalog',{host:new URL(origin).host})).status,404)
    const seal=await proof(a), sealB=await proof(b)
    await read(a,appointment.id,sent.accessSecret,200)
    await read(a,appointment.id,null,403)
    await read(a,appointment.id,'x'.repeat(43),403)
    await read(b,other.id,sent.accessSecret,403)
    const issue = {requestKey:sent.requestKey,accessSecret:sent.accessSecret,replaceExisting:true}
    assert.equal((await mutate(b,appointmentPath(other.id)+'/access',sealB,issue)).status,403)
    const derived=await command(b,{service:{version:sent.serviceVersion},policy:{version:sent.policyVersion}},'11:00')
    assert.equal((await mutate(b,'/appointments',sealB,{...derived.data,requestKey:sent.requestKey,
      accessSecret:sent.accessSecret,accessGrant:sent.accessGrant})).status,403)
    assert.equal((await mutate(b,'/appointments',seal,sent)).status,400)
    const panelCookies=(await pa.context().cookies(origin)).map(c=>c.name+'='+c.value).join('; ')
    const panelCsrf=(await getPanel(pa,a,'/auth/csrf')).token
    const toBooking=await http(api(a)+'/appointments',{data:sent,headers:{Cookie:panelCookies,
      Origin:bookingOrigin,'X-CSRF-TOKEN':panelCsrf}})
    assert.equal(toBooking.status,400)
    assert.equal((await http('/isletme/'+a.Slug+'/api/business-profile/',{host:new URL(origin).host,data:{},headers:{
      ...seal.headers,Cookie:panelCookies,Origin:origin,
    }})).status,400)
    assert.equal((await http(api(a)+'/appointments',{data:sent,headers:{...seal.headers,Origin:'https://outside.example.test'}})).status,400)
    const withoutOrigin={...seal.headers}
    delete withoutOrigin.Origin
    assert.equal((await http(api(a)+'/appointments',{data:sent,headers:withoutOrigin})).status,400)
    assert.equal((await http(api(a)+'/appointments',{data:sent,headers:{...seal.headers,'Sec-Fetch-Site':'cross-site'}})).status,400)
    assert.equal((await http(api(a)+'/appointments',{data:'{',headers:seal.headers})).status,400)
    assert.equal((await http(api(a)+'/appointments',{data:'x'.repeat(4097),headers:seal.headers})).status,413)
    assert.equal((await http(api(a)+'/appointments',{data:'x',headers:{...seal.headers,'Content-Type':'text/plain'}})).status,415)

    // Keep the real 20/minute booking verification limit between separate scenario groups.
    await rateWindow()
    const same=await mutate(a,'/appointments',seal,sent)
    assert.equal(same.status,200)
    assert.equal(same.value.id,appointment.id)
    assert.equal((await mutate(a,'/appointments',seal,{...sent,customerName:'Başka Komut'})).status,409)
    const wrongVersion=await command(a,ma,'12:00',phones[2])
    assert.equal((await mutate(a,'/appointments',wrongVersion.seal,{...wrongVersion.data,policyVersion:randomUUID()})).status,409)
    assert.equal((await mutate(a,'/appointments',wrongVersion.seal,{...wrongVersion.data,staffMemberId:randomUUID()})).status,404)
    const race=await Promise.all(phones.slice(1,3).map(async phone=>{
      const x=await command(a,ma,'12:00',phone)
      return {response:await mutate(a,'/appointments',x.seal,x.data),token:x.data.accessSecret}
    }))
    assert.deepEqual(race.map(r=>r.response.status).sort(),[201,409])
    assert.equal(footprint(b.Database),beforeB)

    const rotated=await mutate(a,appointmentPath(appointment.id)+'/access',seal,issue)
    assert.equal(rotated.status,200)
    assert.notEqual(rotated.value.token,sent.accessSecret)
    await read(a,appointment.id,sent.accessSecret,403)
    await read(a,appointment.id,rotated.value.token,200)
    const winner=race.find(r=>r.response.status===201)
    const expired=winner.response.value.id
    sql(a.Database,'UPDATE "PublicAppointmentAccesses" SET "FirstIssuedAt"=now()-interval \'1 day\', '+
      '"ExpiresAt"=now()-interval \'1 second\' WHERE "AppointmentId"=\''+expired+'\';')
    await read(a,expired,winner.token,403)
    assert.equal((await mutate(a,'/appointments',seal,sent)).status,409)
    console.log('Host, CSRF, origin, değişen/süresi geçmiş token, replay, kota ve gerçek çakışma kontrolleri geçti.')
  }

  async function subscriptions(ma,created,access) {
    setStage('abonelik rol sınırı, borç, iptal ve mali transaction')
    const prior=await getPanel(pa,a,'/subscription')
    assert.equal(prior.recorded,false)
    assert.equal(prior.restrictionsApplied,false)
    const period=randomUUID(), operator=randomUUID()
    const month="date_trunc('month',current_date - interval '1 month')::date"
    function periods(db,amount,due) {
      sql(db,'INSERT INTO "SubscriptionPeriods" ("Id","StartsOn","EndsOn","DueOn","AmountTry","RecordedBy","RecordedAt","Version") VALUES ('+
        "'"+period+"',"+month+',('+month+"+interval '1 month')::date,"+due+','+amount+",'"+operator+"',now(),gen_random_uuid());")
    }
    periods(a.Database,700,'current_date-1')
    periods(b.Database,900,'current_date+10')
    const readA=await getPanel(pa,a,'/subscription?page=1&pageSize=1')
    const readB=await getPanel(pb,b,'/subscription?page=1&pageSize=1')
    assert.equal(readA.restrictionsApplied,true)
    assert.equal(readA.periods[0].amountTry,'700.00')
    assert.equal(readB.periods[0].amountTry,'900.00')
    assert.equal(readB.restrictionsApplied,false)
    assert.equal(readA.periods[0].id,readB.periods[0].id)
    await pa.goto(origin+'/isletme/'+a.Slug+'/yonetim/abonelik')
    await pa.getByRole('heading',{name:'Aboneliğiniz',exact:true}).waitFor()
    await pa.locator('summary').filter({hasText:'Dönem kayıtları'}).click()
    await pa.getByText(/700,00/).first().waitFor()
    assert.equal(await pa.getByText(/900,00/).count(),0)
    if(fixture.Screens) await pa.screenshot({path:join(fixture.Screens,'mt05b-abonelik-1280.png'),fullPage:true})
    await staffCheck()

    const role='mt07_runtime_'+a.Tenant.replaceAll('-','')
    sql(a.Database,"SET ROLE "+role+'; DO $$ BEGIN '+
      'BEGIN INSERT INTO "SubscriptionPeriods" DEFAULT VALUES; RAISE EXCEPTION \'runtime wrote a period\'; '+
      'EXCEPTION WHEN insufficient_privilege THEN NULL; END; '+
      'BEGIN INSERT INTO "SubscriptionPayments" DEFAULT VALUES; RAISE EXCEPTION \'runtime wrote a payment\'; '+
      'EXCEPTION WHEN insufficient_privilege THEN NULL; END; END $$;')
    const denied=await command(a,ma,'14:00',phones[4])
    const before=footprint(a.Database), beforeB=footprint(b.Database)
    const result=await mutate(a,'/appointments',denied.seal,denied.data)
    assert.equal(result.status,403)
    assert.equal(result.value.code,'subscription_read_only')
    assert.match(result.value.title,/İşletme şu anda yeni çevrim içi randevu alamıyor/)
    assert.equal(footprint(a.Database),before)
    const appointment=created.appointment, cancelPath=appointmentPath(appointment.id)+'/cancel'
    const cancel={version:appointment.version,requestKey:randomUUID()}
    assert.equal((await mutate(a,cancelPath,access.seal,{...cancel,version:randomUUID()},access.token)).status,409)
    const first=await mutate(a,cancelPath,access.seal,cancel,access.token)
    assert.equal(first.status,200)
    assert.equal(first.value.status,'Cancelled')
    assert.equal((await mutate(a,cancelPath,access.seal,cancel,access.token)).value.version,first.value.version)
    assert.equal((await mutate(a,cancelPath,access.seal,{...cancel,requestKey:randomUUID()},access.token)).status,409)
    assert.equal(footprint(b.Database),beforeB)

    const financial='mt05b_finance_'+fixture.Run
    sql(a.Database,'CREATE ROLE '+financial+' NOLOGIN NOINHERIT; GRANT USAGE ON SCHEMA public TO '+financial+
      '; GRANT SELECT, INSERT ON "SubscriptionPayments" TO '+financial+
      '; GRANT SELECT ON "SubscriptionPeriods" TO '+financial+'; GRANT UPDATE ("Version") ON "SubscriptionPeriods" TO '+financial+';')
    const lock='SELECT pg_advisory_xact_lock(70703); SET LOCAL ROLE '+financial+'; '
    let waiting
    await withLock(a.Database,lock+[
      'INSERT INTO "SubscriptionPayments" ("Id","PeriodId","AmountTry","PaidOn","Reference","RequestKey","RequestHash","RecordedBy","RecordedAt")',
      "VALUES (gen_random_uuid(),'"+period+"',700,current_date,'MT05B-fixture',gen_random_uuid(),repeat('A',64),'"+operator+"',now());",
    ].join(' '),async()=>{
      waiting=mutate(a,'/appointments',denied.seal,denied.data)
      await poll(()=>Number(sql('postgres',"SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid=l.database "+
        "WHERE d.datname='"+a.Database+"' AND l.locktype='advisory' AND l.objid=70703 AND NOT l.granted;")),
        n=>n===1,'Yeni rezervasyon mali kilidi beklemedi')
    })
    assert.equal((await waiting).status,201)
    assert.equal((await getPanel(pa,a,'/subscription')).restrictionsApplied,false)
    const unavailable=await command(a,ma,'16:00',phones[3])
    const after=footprint(a.Database)
    let failed
    await withLock(a.Database,lock,async()=>{
      failed=await mutate(a,'/appointments',unavailable.seal,unavailable.data)
    },'ROLLBACK;')
    assert.equal(failed.status,503)
    assert.equal(failed.value.code,'subscription_unavailable')
    assert.equal(footprint(a.Database),after)
    assert.equal(footprint(b.Database),beforeB)
    console.log('Owner ve Staff abonelik ayrımı, borç, idempotent iptal, dar mali rol ve 70703 kabulü geçti.')
  }

  setStage('A/B sentetik hizmet, politika ve çalışma saatleri')
  const [ma,mb]=await Promise.all([prepare(pa,a,'A'),prepare(pb,b,'B')])
  // Provisioning and Owner setup share the loopback IP with the public scenarios.
  await rateWindow()
  if(fixture.Scenario==='BookingMaintenance') { await maintenance(ma,mb);return }
  if(fixture.Scenario==='BookingLedger') {
    const initial=await command(a,ma,'10:00')
    const created=await mutate(a,'/appointments',initial.seal,initial.data)
    assert.equal(created.status,201)
    await subscriptions(ma,{appointment:created.value},{seal:initial.seal,token:initial.data.accessSecret})
    return
  }
  for(const [tenant,letter] of [[a,'A'],[b,'B']]) {
    const catalog=(await inspect(api(tenant)+'/catalog',200)).value
    assert.equal(catalog.business.name,'Sentetik MT05A '+letter)
    assert.equal(catalog.items[0].id,serviceId)
    assert.equal(catalog.items[0].price,letter==='A'?'500.00':'600.00')
    const staff=(await inspect(api(tenant)+'/staff?serviceId='+serviceId,200)).value
    assert.deepEqual(staff.items,[{id:memberId,name:'Çalışan '+letter}])
    const available=(await inspect(api(tenant)+'/availability?serviceId='+serviceId+'&staffMemberId='+memberId+'&date='+date,200)).value
    assert.equal(available.startsAt.some(time=>Date.parse(time)===Date.parse(at('09:00'))),letter==='A')
    assert.ok(available.startsAt.some(time=>Date.parse(time)===Date.parse(at('10:00'))))
  }
  const before=footprint(b.Database)
  const state=JSON.parse(operate(a,randomUUID(),'state'))
  const clear="SET ROLE operator_control_owner; UPDATE control.\"OperationAuditLogs\" SET \"ProofRevision\"=null WHERE \"InstallationId\"='"+
    a.Tenant+"' AND \"Operation\"='MT07Provision' AND \"Outcome\"='Verified';"
  sql(platform,clear)
  await inspect(api(a)+'/catalog',503)
  await inspect(api(a)+'/csrf',503)
  sql(platform,clear.replace('=null','='+state.revision))
  sql('postgres',"ALTER DATABASE "+a.Database+" SET app.mt07_operation_id='"+randomUUID()+"';")
  try { await inspect(api(a)+'/catalog',503) }
  finally { sql('postgres',"ALTER DATABASE "+a.Database+" SET app.mt07_operation_id='"+a.Operation+"';") }
  const credentialId=a.Tenant.replaceAll('-','')
  const secret=JSON.parse(readFileSync(join(fixture.Work,'.local','mt','mt07','credentials',credentialId+'.json'),'utf8')).Password
  assert(/^[a-f0-9]{64}$/.test(secret),'Disposable runtime credential format')
  const change=password=>"SET log_min_error_statement='panic'; ALTER ROLE mt07_runtime_"+credentialId+" PASSWORD '"+password+"';"
  sql('postgres',change(randomUUID().replaceAll('-','')+randomUUID().replaceAll('-','')))
  try { await inspect(api(a)+'/catalog',503) }
  finally { sql('postgres',change(secret)) }
  for (const db of [a.Database,platform]) {
    sql('postgres','ALTER DATABASE '+db+' ALLOW_CONNECTIONS false;')
    try {
      await inspect(api(a)+'/catalog',503)
      await inspect(api(b)+'/catalog',db===a.Database?200:503)
    } finally { sql('postgres','ALTER DATABASE '+db+' ALLOW_CONNECTIONS true;') }
  }
  assert.equal(footprint(b.Database),before)
  console.log('Eksik Verified, yanlış marker/credential, tek tenant ve platform DB kesintileri güvenli biçimde kapandı.')
  const created=await browsers(ma,mb)
  await rateWindow()
  await routingAndSecurity(ma,created)
  console.log('Rezervasyon, ekranlar, erişim kanıtları, kayıt ve kota parmak izleri geçti.')
}

module.exports={runBooking}
