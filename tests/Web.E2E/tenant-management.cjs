const { readFileSync } = require('node:fs')
const { join, resolve } = require('node:path')
const { randomBytes, randomUUID, createHmac } = require('node:crypto')
const { request } = require('node:http')
const { spawn, spawnSync } = require('node:child_process')
const { inflateRawSync } = require('node:zlib')
const { performance } = require('node:perf_hooks')
const { chromium } = require('playwright')
const assert = require('node:assert/strict')

const fixture = JSON.parse(readFileSync(0, 'utf8'))
const repo = resolve(__dirname, '../..')
const idPattern = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/
assert(Number.isInteger(fixture.Port) && fixture.Port > 1024 && fixture.Port <= 65535 && ![8080,9080,9092,56432].includes(fixture.Port))
assert(['Products','Maintenance','Accounts','Browser','Session','SessionAuthority','Booking','BookingMaintenance','BookingLedger','StaffLeave','Integrated','Migration','MigrationCli'].includes(fixture.Scenario))
assert.match(fixture.Run,/^[a-f0-9]{32}$/)
assert.match(fixture.Container,/^[a-f0-9]{64}$/)
assert.match(fixture.User,idPattern)
assert.equal(resolve(fixture.Work),join(repo,'.local','mt05a-'+fixture.Run))
if (fixture.Screens) assert.equal(resolve(fixture.Screens),join(repo,'.local','mt05a-screens-'+fixture.Run))
assert.equal(fixture.Email, 'owner-mt05a@example.test')
assert.deepEqual(fixture.Tenants.map(t => t.Slug), ['mt05a-a', 'mt05a-b'])
for (const tenant of fixture.Tenants) {
  assert.match(tenant.Tenant,idPattern)
  assert.match(tenant.Operation,idPattern)
  assert.equal(tenant.Database,'firma_randevu_mt_tenant_'+tenant.Tenant.replaceAll('-',''))
  assert(/^Z!9[a-f0-9]{64}$/.test(tenant.Password),'Fixture Owner password format')
}
assert.equal(new Set(fixture.Tenants.map(t=>t.Tenant)).size,2)
const origin = 'http://panel.firma.test:' + fixture.Port
let stage = 'başlatma'

function totp(key) {
  let bits = 0, value = 0
  const bytes = []
  for (const ch of key) {
    value = (value << 5) | 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(ch)
    bits += 5
    if (bits >= 8) { bits -= 8; bytes.push((value >> bits) & 255) }
  }
  const counter = Buffer.alloc(8)
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000)))
  const digest = createHmac('sha1', Buffer.from(bytes)).update(counter).digest(), offset = digest[19] & 15
  return String((digest.readUInt32BE(offset) & 0x7fffffff) % 1e6).padStart(6, '0')
}
function tenantPath(t) { return '/isletme/' + t.Slug }
async function api(page, t, path, { data, status = 200, headers, csrfHeaderOverride } = {}) {
  const expected = Array.isArray(status) ? status : [status]
  const result = await page.evaluate(async ({ base, path, data, headers, csrfHeaderOverride }) => {
    async function retry(url, options) {
      for (let attempt = 0; attempt < 2; attempt++) {
        const response = await fetch(url, { cache: 'no-store', ...options })
        if (response.status !== 429 || attempt === 1) return response
        const seconds = Math.min(60, Math.max(1, Number(response.headers.get('Retry-After')) || 1))
        await new Promise(resolve => setTimeout(resolve, seconds * 1000))
      }
    }
    const options = { headers: { ...headers } }
    if (data !== undefined) {
      const csrf = await retry(base + '/auth/csrf')
      if (!csrf.ok) return { status: csrf.status, csrfFailed: true }
      const { token } = await csrf.json()
      options.method = 'POST'
      options.body = JSON.stringify(data)
      options.headers['Content-Type'] = 'application/json'
      options.headers['X-CSRF-TOKEN'] = csrfHeaderOverride ?? token
    }
    const response = await retry(base + path, options)
    const type = response.headers.get('Content-Type') ?? ''
    return { status: response.status, cache: response.headers.get('Cache-Control'),
      location: response.headers.get('Location'), type,
      body: type.includes('json') ? await response.json() : null }
  }, { base: tenantPath(t) + '/api', path, data, headers, csrfHeaderOverride })
  assert(expected.includes(result.status), path + ' status ' + result.status + (result.csrfFailed ? ' on CSRF' : ''))
  assert.equal(result.cache, 'no-store', path)
  return result
}
const get = async (p,t,url) => (await api(p,t,url)).body
const post = async (p,t,url,data,status=200) => api(p,t,url,{data,status})
const days = Array.from({length:7}, (_,day)=>({day,isClosed:false,opensAt:'09:00',closesAt:'19:00'}))
const serviceId=randomUUID(), memberIds=[randomUUID(),randomUUID()], sharedKey=randomUUID()
const date=new Date(Date.now()+2*86400000+3*3600000).toISOString().slice(0,10)
const at = time => date + 'T' + time + ':00+03:00'
const delay = ms => new Promise(resolve => setTimeout(resolve, ms))

function raw(t,path,cookie,data,csrf,surface='panel.firma.test') {
  return new Promise((resolve,reject) => {
    const headers={ Host:surface+':'+fixture.Port }
    if(cookie) headers.Cookie=cookie
    if(csrf) headers['X-CSRF-TOKEN']=csrf
    const payload=data===undefined?null:JSON.stringify(data)
    if(payload!==null) { headers['Content-Type']='application/json'; headers['Content-Length']=Buffer.byteLength(payload) }
    const req=request({hostname:'127.0.0.1',port:fixture.Port,path:(t?tenantPath(t):'')+'/api'+path,
      method:payload===null?'GET':'POST', headers, timeout:22000}, res => {
      const pieces=[]
      res.on('data',chunk=>pieces.push(chunk))
      res.on('end',()=>resolve({status:res.statusCode,body:Buffer.concat(pieces).toString()}))
      res.on('error',reject)
    })
    req.on('timeout',()=>req.destroy(new Error('Loopback product timed out')))
    req.on('error',reject)
    req.end(payload)
  })
}
async function cookie(page) {
  return (await page.context().cookies(origin)).map(c=>c.name+'='+c.value).join('; ')
}
function sqlArgs(db) {
  assert([ 'postgres','firma_randevu_mt_platform', ...fixture.Tenants.map(t=>t.Database) ].includes(db))
  return ['--context','desktop-linux','exec','-i',fixture.Container,'psql','-X','-qAt','-U','postgres','-d',db,'-v','ON_ERROR_STOP=1','-v','VERBOSITY=sqlstate']
}
function sql(db, statement) {
  const result=spawnSync('docker',sqlArgs(db),{input:statement,encoding:'utf8',timeout:3000,windowsHide:true})
  assert.equal(result.status,0,'Disposable psql session failed')
  return result.stdout.trim()
}
function operate(t,op,action,state) {
  const runner=join(repo,'tests','Deployment','mt05a_acceptance_fixture.py')
  const result=spawnSync('python',['-I','-B',runner,action,fixture.Container,fixture.Run,t.Tenant,op],
    {input:state?JSON.stringify(state):undefined,encoding:'utf8',timeout:30000,windowsHide:true})
  assert.equal(result.status,0,'Disposable platform '+action+' failed')
  return result.stdout.trim()
}
function verifyDisposableFixture() {
  assert(!['DOCKER_HOST','DOCKER_CONTEXT','DOCKER_CONFIG'].some(key=>process.env[key]),'Unexpected Docker override')
  const result=spawnSync('docker',['--context','desktop-linux','inspect','--format',
    '{{.Name}}|{{index .Config.Labels "tr.firmarandevu.mt05a-run"}}|{{.HostConfig.AutoRemove}}|{{.Config.Image}}',
    fixture.Container],{encoding:'utf8',timeout:4000,windowsHide:true})
  assert.equal(result.status,0,'Disposable container inspection failed')
  assert.equal(result.stdout.trim(),'/fr-mt05a-db-'+fixture.Run+'|'+fixture.Run+'|true|firma-randevu-mt-postgres:18.6-trixie')
  const platform=sql('firma_randevu_mt_platform',"SELECT current_setting('app.platform_instance', true);")
  assert.equal(platform,'firma-randevu-mt-platform')
  for (const tenant of fixture.Tenants) {
    const markers=sql(tenant.Database,"SELECT current_setting('app.tenant_id', true),current_setting('app.mt07_operation_id', true);")
    assert.equal(markers,tenant.Tenant+'|'+tenant.Operation)
  }
}
async function poll(read,predicate,label,checks=22) {
  for(let i=0;i<checks;i++) {
    const value=read()
    if(predicate(value)) return value
    await delay(80)
  }
  throw new Error(label)
}
async function maintenance(pa,pb,a,b) {
  assert.match(fixture.Container,/^[a-f0-9]{64}$/)
  assert.match(fixture.Run,/^[a-f0-9]{32}$/)
  const operation=randomUUID(), state=JSON.parse(operate(a,operation,'state'))
  assert.equal(state.id,a.Tenant)
  const csA=await cookie(pa), csB=await cookie(pb), csrf=(await get(pa,a,'/auth/csrf')).token
  const original=await get(pa,a,'/business-profile/'), side=await get(pb,b,'/business-profile/')
  const target='firma_randevu_mt_platform', db=a.Database
  const affected='SELECT "Name"||\'|\'||"Version" FROM "BusinessProfiles" WHERE "Id"=1;'
  const before=sql(db,affected)
  assert.equal((await raw(b,'/business-profile/',csA)).status,401)
  const clearProof='SET ROLE operator_control_owner; UPDATE control."OperationAuditLogs" SET "ProofRevision"=null WHERE "InstallationId"=\''+
    a.Tenant+'\' AND "Operation"=\'MT07Provision\' AND "Outcome"=\'Verified\';'
  const resetProof=clearProof.replace('=null','='+state.revision)
  sql(target,clearProof)
  assert.equal((await raw(a,'/business-profile/',csA)).status,503)
  assert.equal((await raw(a,'/auth/csrf',csA)).status,200)
  sql(target,resetProof)
  sql('postgres',"ALTER DATABASE "+db+" SET app.mt07_operation_id='"+randomUUID()+"';")
  assert.equal((await raw(a,'/business-profile/',csA)).status,503)
  sql('postgres',"ALTER DATABASE "+db+" SET app.mt07_operation_id='"+a.Operation+"';")
  assert.equal(sql(db,affected),before)
  console.log('HTTP ürün kapısı eksik Verified, yanlış DB işlem marker’ı ve yanlış tenant cookie senaryolarını reddetti.')

  const locker=spawn('docker',sqlArgs(db),{windowsHide:true})
  locker.stderr.resume()
  const held=new Promise((resolve,reject)=>{
    const timeout=setTimeout(()=>reject(new Error('Fixture lock timeout')),4000)
    locker.once('error',reject)
    locker.stdout.on('data',data=>{ if(data.toString().includes('held')) { clearTimeout(timeout);resolve() } })
  })
  locker.stdin.write("BEGIN;\nSELECT count(*) FROM (SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\"='"+fixture.User+
    "' FOR UPDATE) locked;\nSELECT 'held';\n")
  const writers=[]
  let queued
  try {
    await held
    for(let i=0;i<4;i++) writers.push(raw(a,'/business-profile/',csA,{...original,name:'MT05A bakım yazısı '+i},csrf))
    const waiting="SELECT count(*) FROM pg_stat_activity WHERE datname='"+db+
      "' AND wait_event_type='Lock' AND usename LIKE 'mt07_runtime_%';"
    await poll(()=>Number(sql('postgres',waiting)),n=>n===4,'Dört gerçek ürün transaction lock beklemedi')
    const sessions="SELECT sessions FROM pg_stat_database WHERE datname='"+target+"';"
    const sessionsBefore=Number(sql('postgres',sessions))
    queued=raw(a,'/business-profile/',csA,{...original,name:'Yazılmaması gereken kuyruk'},csrf)
    await poll(()=>Number(sql('postgres',sessions)),n=>n===sessionsBefore+1,'Bekleyen ürün isteği ilk platform okumasına ulaşmadı')
    assert.equal(Number(sql('postgres',waiting)),4)
    operate(a,operation,'maintenance',state)
    assert.equal((await raw(a,'/business-profile/',csA)).status,404)
    assert.equal((await raw(b,'/business-profile/',csB)).status,200)
  } finally { locker.stdin.end('COMMIT;\n') }
  const results=await Promise.all(writers)
  assert.deepEqual(results.map(r=>r.status).sort(),[200,409,409,409])
  assert.equal((await queued).status,503)
  operate(a,operation,'drain')
  const written=sql(db,affected)
  assert.match(written,/^MT05A bakım yazısı [0-3]\|/)
  assert.notEqual(written,before)
  assert.equal((await raw(a,'/business-profile/',csA)).status,404)
  assert.equal(sql(db,affected),written)
  operate(a,operation,'schema')
  operate(a,operation,'activate')
  assert.equal((await raw(a,'/business-profile/',csA)).status,503)
  assert.equal((await raw(a,'/auth/csrf',csA)).status,200)
  operate(a,operation,'final')
  assert.equal((await raw(a,'/business-profile/',csA)).status,200)
  assert.deepEqual(await get(pb,b,'/business-profile/'),side)
  console.log('Gerçek profil yazımı, dört transaction lock, beşinci isteğin eski rota reddi, drain, Finalized ve B oturumu geçti.')
}

async function configureMfa(page,t,email=fixture.Email) {
  await post(page,t,'/auth/login',{email,password:t.Password},204)
  await api(page,t,'/business-profile/',{status:403})
  const setup = await post(page,t,'/auth/mfa/setup',{password:t.Password})
  const key=setup.body.key
  await post(page,t,'/auth/mfa/enable',{password:t.Password,code:totp(key)})
  return key
}
async function loginUi(page,t,key,common,{email=fixture.Email,destination='/yonetim/isletme',title='İşletme bilgileri'}={}) {
  const trace = ['Integrated','SessionAuthority','Migration'].includes(fixture.Scenario) && common
  const authResponses = []
  const loginPath = tenantPath(t)+'/giris'
  const record = response => {
    const path = new URL(response.url()).pathname
    if (path.startsWith(tenantPath(t)+'/api/auth/') || response.request().resourceType()==='document')
      authResponses.push([path,response.status(),response.headers()['retry-after']??null])
  }
  if (trace) page.on('response',record)
  try {
    await page.goto(origin + (common ? '/giris' : loginPath+'?donus=https%3A%2F%2Foutside.example.test'))
    if (common) await page.getByLabel('İşletme kodu',{exact:true}).fill(t.Slug)
    await page.getByLabel('E-posta',{exact:true}).fill(email)
    await page.getByLabel('Parola',{exact:true}).fill(t.Password)
    const posted = trace ? page.waitForResponse(response => response.request().method()==='POST' &&
      new URL(response.url()).pathname===tenantPath(t)+'/api/auth/login') : null
    const documentResponse = trace ? page.waitForResponse(response => response.request().isNavigationRequest() &&
      response.url()===origin+loginPath) : null
    await page.getByRole('button',{name:'Giriş yap',exact:true}).click()
    if (posted) {
      const response = await posted
      assert.equal(response.status(),202)
      const names = (await response.headerValues('set-cookie')).map(value=>value.split('=',1)[0])
      assert(names.includes('FirmaRandevu.MT04B.Active'))
      assert(names.includes('FirmaRandevu.MT04B.Mfa.'+t.Tenant.replaceAll('-','')))
      const document = await documentResponse
      if (document.status()===429) {
        const seconds=Number(document.headers()['retry-after'])
        assert(Number.isInteger(seconds) && seconds>=1 && seconds<=60)
        assert.equal(document.headers()['cache-control'],'no-store')
        await page.getByRole('heading',{name:'Giriş için kısa bir ara',exact:true}).waitFor()
        const retried=await page.waitForResponse(candidate=>candidate.request().isNavigationRequest() &&
          candidate.url()===origin+loginPath+'?giris-tekrar=1',{timeout:(seconds+5)*1000})
        assert.equal(retried.status(),200)
      } else {
        assert.equal(document.status(),200)
      }
    }
    await page.getByLabel('Doğrulayıcı uygulama kodu',{exact:true}).fill(totp(key))
    await page.getByRole('button',{name:'Doğrula',exact:true}).click()
    await page.waitForURL(origin+tenantPath(t)+destination)
    await page.getByRole('heading',{name:title,exact:true,level:1}).waitFor()
    if (trace) {
      assert(authResponses.some(([path,status])=>path===tenantPath(t)+'/api/auth/me'&&status===401))
      assert(authResponses.some(([path,status])=>path===tenantPath(t)+'/api/auth/mfa/status'&&status===200))
      assert(authResponses.some(([path,status])=>path===tenantPath(t)+'/api/auth/mfa/login'&&status===204))
    }
  } finally {
    if (trace) {
      page.off('response',record)
      console.log('MT06 ortak giriş '+t.Slug+' '+new URL(page.url()).pathname+' '+JSON.stringify(authResponses))
    }
  }
}
async function accounts(browser,pa,pb,a,b) {
  const operation=randomUUID()
  assert.equal(JSON.parse(operate(a,operation,'state')).id,a.Tenant)
  stage='Staff davet ve dar yetki'
  const email='staff-mt05a@example.test', staff={...a, Password:'M9!x'+randomUUID()+randomUUID()}
  const invite=(await post(pa,a,'/staff-invitations/',{email,verifiedRecipient:true,permissions:['AppointmentRead']})).body
  const context=await browser.newContext({viewport:{width:1280,height:900}, serviceWorkers:'block'})
  await context.route('**/*', r=>new URL(r.request().url()).origin===origin?r.continue():r.abort())
  const staffPage=await context.newPage()
  await staffPage.goto(origin+'/giris')
  await post(staffPage,a,'/staff-invitations/accept',{email,token:invite.token,password:staff.Password,confirmPassword:staff.Password},204)
  const staffKey=await configureMfa(staffPage,staff,email)
  const signInStaff=async()=>{
    await post(staffPage,a,'/auth/login',{email,password:staff.Password},202)
    await post(staffPage,a,'/auth/mfa/login',{code:totp(staffKey)},204)
  }
  await signInStaff()
  const signedIn=await get(staffPage,a,'/auth/me')
  assert.deepEqual(signedIn.staffPermissions,['AppointmentRead'])
  assert.equal(signedIn.ownerAccess,false)
  await api(staffPage,a,'/services/',{status:403})
  await api(staffPage,a,'/appointments/export?from='+date+'&to='+date,{status:403})
  await api(staffPage,a,'/audit-log/?page=1',{status:403})
  const list=(await get(pa,a,'/staff-accounts/')).items
  const account=list.find(row=>row.email===email)
  assert.ok(account)
  const stampId=account.id ?? account.userId
  assert.match(stampId,/^[0-9a-f-]{36}$/)
  const staffCookies=await cookie(staffPage)
  sql(a.Database,'UPDATE "AspNetUsers" SET "SecurityStamp"=gen_random_uuid()::text WHERE "Id"=\''+stampId+'\';')
  assert.equal((await raw(a,'/auth/me',staffCookies)).status,401)
  await signInStaff()
  const current=(await get(pa,a,'/staff-accounts/')).items.find(row=>row.email===email)
  await post(pa,a,'/staff-accounts/'+stampId+'/deactivate',{version:current.version},204)
  await api(staffPage,a,'/auth/me',{status:401})
  await context.close()
  console.log('Staff daveti, MFA, dar izin, Excel/audit reddi, eski SecurityStamp ve pasif hesap geçti.')

  stage='Borçlu abonelik'
  const before=sql(a.Database,'SELECT count(*) FROM "Appointments";')
  sql(a.Database,'INSERT INTO "SubscriptionPeriods" ("Id","StartsOn","EndsOn","DueOn","AmountTry","RecordedBy","RecordedAt","Version") VALUES '+
    "(gen_random_uuid(),date_trunc('month',current_date)::date-interval '1 month',date_trunc('month',current_date)::date,"+
    "date_trunc('month',current_date)::date-interval '1 month',1000,'"+fixture.User+"',now(),gen_random_uuid());")
  assert.equal((await get(pa,a,'/subscription/access')).restrictionsApplied,true)
  assert.equal((await get(pb,b,'/subscription/access')).restrictionsApplied,false)
  const denied=await post(pa,a,'/appointments/',{requestKey:randomUUID(),serviceId,serviceVersion:randomUUID(),
    staffMemberId:memberIds[0],startsAt:at('10:00'),customerName:'Sentetik',customerPhone:'05000000001'},403)
  assert.equal(denied.body.code,'subscription_read_only')
  assert.equal(sql(a.Database,'SELECT count(*) FROM "Appointments";'),before)
  console.log('Borçlu A’nın randevu yazımı 403 ile reddedildi. B abonelik durumu ve A randevu sayısı aynı.')

}
async function sessionSwitch(pa,a,b,bkey) {
  stage='Aynı tarayıcıda A taslağı'
  await pa.goto(origin+tenantPath(a)+'/yonetim/isletme')
  await pa.locator('#business-name').fill('Kaydedilmemiş A taslağı')
  stage='Aynı tarayıcıda B oturumu'
  const btab=await pa.context().newPage()
  pa.on('dialog',dialog=>dialog.accept())
  await loginUi(btab,b,bkey,false)
  await pa.waitForURL(url=>url.pathname===tenantPath(a)+'/giris')
  assert.equal(await pa.locator('#business-name').count(),0)
  const remaining=await cookie(btab), oldCsrf=(await get(pa,a,'/auth/csrf')).token
  assert.equal((await raw(a,'/auth/logout',remaining,{},oldCsrf)).status,401)
  assert.equal((await raw(b,'/auth/me',remaining)).status,200)
  console.log('Tenant geçişinde A taslağı temizlendi. Eski A logout çağrısı B oturumunu kapatmadı.')
}

async function sessionLifecycle(browser,page,tenant,key) {
  stage='kalıcı tenant oturumu ve bağımsız cihaz'
  const secondDevice=await browser.newContext({serviceWorkers:'block'})
  await secondDevice.route('**/*',route=>new URL(route.request().url()).origin===origin?route.continue():route.abort())
  const activeRows=()=>sql(tenant.Database,`SELECT "FamilyId","SessionId","Version" FROM "TenantSessions"
    WHERE NOT "IsChallenge" AND "RevokedAt" IS NULL ORDER BY "FamilyId";`).split('\n').filter(Boolean)
  async function signIn(targetPage) {
    await post(targetPage,tenant,'/auth/login',{email:fixture.Email,password:tenant.Password},202)
    await post(targetPage,tenant,'/auth/mfa/login',{code:totp(key)},204)
  }
  const [first]=activeRows()
  assert(first)
  try {
    const independent=await secondDevice.newPage()
    await independent.goto(origin+'/giris')
    await signIn(independent)
    const [other]=activeRows().filter(row=>row!==first)
    assert(other)
    assert.equal(activeRows().length,2)

    const family=first.split('|')[0]
    await post(page,tenant,'/auth/login',{email:fixture.Email,password:tenant.Password},202)
    assert(activeRows().includes(first),'Password alone changed the active family session')
    await post(page,tenant,'/auth/mfa/login',{code:totp(key)},204)
    const [replacement]=activeRows().filter(row=>row.startsWith(family+'|'))
    assert(replacement && replacement!==first)
    assert(activeRows().includes(other))
    assert.equal(Number(replacement.split('|')[2]),Number(first.split('|')[2])+1)
    assert.equal(sql(tenant.Database,`SELECT count(*) FROM "TenantSessions" WHERE "FamilyId"='${family}'
      AND "IsChallenge" AND "RevokedAt" IS NOT NULL;`),'1')

    stage='kritik yazım commit sırası ve logout'
    const original=await get(page,tenant,'/business-profile/')
    const blocker=spawn('docker',sqlArgs(tenant.Database),{windowsHide:true})
    blocker.stdout.resume()
    blocker.stderr.resume()
    const done=new Promise((resolve,reject)=>{
      blocker.once('error',reject)
      blocker.once('close',code=>code===0?resolve():reject(new Error('Fixture satır kilidi başarısız')))
    })
    blocker.stdin.write(`BEGIN;\nSET application_name='mt06c_profile_lock';\nSELECT "Id" FROM "BusinessProfiles" WHERE "Id"=1 FOR UPDATE;\n`)
    let writer, logout
    try {
      await poll(()=>sql(tenant.Database,`SELECT count(*) FROM pg_stat_activity WHERE datname=current_database()
        AND application_name='mt06c_profile_lock' AND state='idle in transaction';`),value=>value==='1','Profil satır kilidi kurulmadı')
      writer=post(page,tenant,'/business-profile/',{...original,name:'MT06C önce tamamlanan yazım'})
      await poll(()=>sql(tenant.Database,`SELECT count(*) FROM pg_locks WHERE database IS NOT NULL
        AND locktype='advisory' AND classid=70809 AND granted AND mode='ShareLock'
        AND database=(SELECT oid FROM pg_database WHERE datname=current_database());`),value=>value==='1','Yazım aile kilidi almadı',45)
      logout=post(page,tenant,'/auth/logout',{},204)
      await poll(()=>sql(tenant.Database,`SELECT count(*) FROM pg_locks WHERE database IS NOT NULL
        AND locktype='advisory' AND classid=70809 AND NOT granted AND mode='ExclusiveLock'
        AND database=(SELECT oid FROM pg_database WHERE datname=current_database());`),value=>value==='1','Logout iş yazımını beklemedi',45)
    } finally { blocker.stdin.end('COMMIT;\n'); await done }
    assert.equal((await writer).body.name,'MT06C önce tamamlanan yazım')
    await logout
    await api(page,tenant,'/auth/me',{status:401})
    await post(page,tenant,'/business-profile/',{...original,name:'MT06C yazılmamalı'},401)
    assert.equal(sql(tenant.Database,'SELECT "Name" FROM "BusinessProfiles" WHERE "Id"=1;'),'MT06C önce tamamlanan yazım')
    assert.deepEqual(activeRows(),[other])
    assert.equal((await get(independent,tenant,'/auth/me')).ownerAccess,true)
    const independentFamily=other.split('|')[0]
    assert.match(independentFamily,idPattern)
    assert.equal(sql(tenant.Database,`UPDATE "TenantSessions" SET "IssuedAt"=now()-interval '2 minutes',
      "ExpiresAt"=now()-interval '1 minute' WHERE "FamilyId"='${independentFamily}' AND NOT "IsChallenge" RETURNING 1;`),'1')
    await api(independent,tenant,'/auth/me',{status:401})
    await signIn(page)
    assert.equal(sql(tenant.Database,`SELECT count(*) FROM "TenantSessions" WHERE "FamilyId"='${independentFamily}'
      AND NOT "IsChallenge";`),'0')
    console.log('Kalıcı aile sürümü, MFA tüketimi, çıkış iptali, bağımsız cihaz ve süre sonu temizliği geçti.')
  } finally { await secondDevice.close() }
}

async function migrationLifecycle(browser,owner,a,b) {
  stage='43 → 44 geçişi ve izole oturum restore provası'
  const cli=fixture.Scenario==='MigrationCli'
  if (cli) {
    const setup=await browser.newContext({serviceWorkers:'block'})
    try {
      await setup.route('**/*',route=>new URL(route.request().url()).origin===origin?route.continue():route.abort())
      const page=await setup.newPage()
      await page.goto(origin+'/giris')
      await get(page,b,'/auth/csrf')
    } finally { await setup.close() }
  }
  const runner=cli ? 'mt06c_cli_fixture.py' : 'mt06c_migration_fixture.py'
  const proof=spawnSync('python',['-I','-B',join(repo,'tests/Deployment',runner)],{
    input:JSON.stringify({Run:fixture.Run,Container:fixture.Container,PgPort:fixture.PgPort,AppPort:fixture.Port,
      CapacityVerified:fixture.CapacityVerified,
      Tenants:fixture.Tenants.map(({Slug,Tenant,Operation})=>({Slug,Tenant,Operation}))}),
    encoding:'utf8',timeout:cli?720000:185000,windowsHide:true,
  })
  assert.equal(proof.status,0,proof.stderr?.trim()||'Geçici migration provası başarısız')
  const result=JSON.parse(proof.stdout)
  assert.equal(result.history,44)
  assert(result.matchingData && result.matchRestoreProof && result.restoredSessionsInvalidated>=1)
  if (cli) {
    assert.deepEqual(result.interruptions,['rollback','reconciled'])
    assert.deepEqual(result.backupDatabases,['operator','platform','tenant'])
    assert(result.finalizedGate && result.normalApply && result.rejectedWrongOperation && result.rejectedWrongKey)
  }
  assert.deepEqual(result.events,['Maintenance','SchemaVerified','Activated','Finalized'])
  assert.equal((await get(owner,a,'/auth/me')).ownerAccess,true)
  const context=await browser.newContext({serviceWorkers:'block'})
  await context.route('**/*',route=>new URL(route.request().url()).origin===origin?route.continue():route.abort())
  try {
    const page=await context.newPage()
    await page.goto(origin+'/giris')
    await loginUi(page,b,await configureMfa(page,b),true)
    assert.equal(sql(b.Database,'SELECT count(*) FROM "Appointments";'),'5')
    assert.equal(sql(b.Database,'SELECT count(*) FROM "SubscriptionPeriods";'),'1')
  } finally { await context.close() }
  console.log('MT06C migration '+JSON.stringify(result))
}
async function outagesAndHistory(pa,pb,a,b) {
  assert.equal(JSON.parse(operate(a,randomUUID(),'state')).id,a.Tenant)
  const csA=await cookie(pa), csB=await cookie(pb)
  const address='/business-profile/'
  assert.equal((await raw(null,'/services/',csA)).status,404)
  assert.equal((await raw(a,'/services/',csA,undefined,undefined,'randevu.firma.test')).status,404)
  assert.equal((await raw(a,'/not-classified/',csA)).status,404)
  const [migration, version]=sql(a.Database,'SELECT "MigrationId","ProductVersion" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;').split('|')
  assert.match(migration,/^[0-9]{14}_[a-zA-Z0-9_]+$/)
  assert.match(version,/^[0-9.]+$/)
  sql(a.Database,'DELETE FROM "__EFMigrationsHistory" WHERE "MigrationId"=\''+migration+'\';')
  try {
    assert.equal((await raw(a,address,csA)).status,503)
    assert.equal((await raw(b,address,csB)).status,200)
  } finally { sql(a.Database,'INSERT INTO "__EFMigrationsHistory" VALUES (\''+migration+"','"+version+"');") }
  for (const db of [a.Database,'firma_randevu_mt_platform']) {
    sql('postgres','ALTER DATABASE '+db+' ALLOW_CONNECTIONS false;')
    try {
      assert.equal((await raw(a,address,csA)).status,503)
      assert.equal((await raw(b,address,csB)).status,db===a.Database?200:503)
    } finally { sql('postgres','ALTER DATABASE '+db+' ALLOW_CONNECTIONS true;') }
  }
  assert.equal((await raw(a,address,csA)).status,200)
  assert.equal((await raw(b,address,csB)).status,200)
  console.log('Gerçek PostgreSQL’de eksik şema geçmişi, A DB kesintisi, platform DB kesintisi ve güvenli tekrar erişim geçti.')
}
async function provisionProducts(page,t) {
  const suffix=t.Slug.endsWith('-a')?'A':'B'
  const profile=await get(page,t,'/business-profile/')
  const name='MT05A Kabul '+suffix
  await post(page,t,'/business-profile/',{...profile,name})
  const hours=await get(page,t,'/business-hours/')
  await post(page,t,'/business-hours/',{version:hours.version,days})
  const created=await post(page,t,'/services/',{id:serviceId,name:'Başlangıç '+suffix,durationMinutes:25,price:'450.00'},201)
  assert.equal(created.location,tenantPath(t)+'/api/services/'+serviceId)
  const service=(await post(page,t,'/services/'+serviceId,{...created.body,name:'Kesim '+suffix,durationMinutes:30,price:suffix==='A'?'500.00':'600.00'})).body
  const members=[]
  for(const [index,id] of memberIds.entries()) {
    const member=(await post(page,t,'/staff-members/',{id,name:'Personel '+suffix+index},201)).body
    const renamed=(await post(page,t,'/staff-members/'+id,{name:'Çalışan '+suffix+index,version:member.version})).body
    await post(page,t,'/staff-members/'+id+'/services',{version:renamed.version,services:[{id:serviceId,version:service.version}]})
    const current=await get(page,t,'/staff-members/'+id)
    await post(page,t,'/staff-members/'+id+'/hours',{version:current.version,days})
    members.push(await get(page,t,'/staff-members/'+id))
  }
  const appointmentRequest={requestKey:sharedKey,serviceId,serviceVersion:service.version,staffMemberId:members[0].id,
    startsAt:at('10:00'),customerName:'Sentetik Müşteri '+suffix,customerPhone:'05000000001'}
  const initial=await post(page,t,'/appointments/',appointmentRequest,201)
  assert.equal(initial.location,tenantPath(t)+'/api/appointments/'+initial.body.id)
  assert.equal((await post(page,t,'/appointments/',appointmentRequest)).body.id,initial.body.id)
  await post(page,t,'/appointments/',{...appointmentRequest,requestKey:randomUUID()},409)
  const moved=(await post(page,t,'/appointments/'+initial.body.id+'/move',{
    requestKey:randomUUID(),version:initial.body.version,staffMemberId:members[1].id,startsAt:at('11:00')
  })).body
  assert.equal(moved.staffMemberId,members[1].id)
  await post(page,t,'/staff-members/'+members[0].id+'/leave',{
    id:randomUUID(),version:members[0].version,startsAt:at('16:00'),endsAt:at('17:00')
  })
  const leave=await get(page,t,'/staff-members/'+members[0].id+'/leave?'+new URLSearchParams({from:at('09:00'),to:at('19:00')}))
  assert.equal(leave.items.length,1)
  await get(page,t,'/appointments/?date='+date+'&staffMemberId='+members[1].id+'&page=1&pageSize=10')
  const exportUrl='/appointments/export?from='+date+'&to='+date
  const exportFile=await api(page,t,exportUrl)
  assert.match(exportFile.type,/spreadsheetml/)
  return {name, service, members, moved, suffix, exportUrl}
}

function cloneAppointment(t, source, shared, suffix) {
  assert.match(source,/^[0-9a-f-]{36}$/)
  sql(t.Database,"BEGIN;\n"+
    'INSERT INTO "Appointments" ("Id","ActorId","RequestKey","RequestHash","CustomerName","CustomerPhone","CreatedAt","Version") '+
    "SELECT '"+shared+"',\"ActorId\",gen_random_uuid(),\"RequestHash\",'Çakışan Randevu "+suffix+"',\"CustomerPhone\",now(),gen_random_uuid() "+
    'FROM "Appointments" WHERE "Id"=\''+source+"';\n"+
    'INSERT INTO "AppointmentTimeBlocks" ("AppointmentId","StaffMemberId","ServiceDefinitionId","StaffName","ServiceName","DurationMinutes",'+
    '"BufferBeforeMinutes","BufferAfterMinutes","Price","Currency","StartsAt","EndsAt","OccupiedStartsAt","OccupiedEndsAt","Status") '+
    "SELECT '"+shared+"',\"StaffMemberId\",\"ServiceDefinitionId\",\"StaffName\",\"ServiceName\",\"DurationMinutes\",\"BufferBeforeMinutes\","+
    "\"BufferAfterMinutes\",\"Price\",\"Currency\",\"StartsAt\"+interval '3 hours',\"EndsAt\"+interval '3 hours',"+
    "\"OccupiedStartsAt\"+interval '3 hours',\"OccupiedEndsAt\"+interval '3 hours','Confirmed' "+
    'FROM "AppointmentTimeBlocks" WHERE "AppointmentId"=\''+source+"';\n"+
    'INSERT INTO "AppointmentAudits" ("Id","AppointmentId","ActorId","AppointmentVersion","OccurredAt","Kind") '+
    'SELECT gen_random_uuid(),"Id","ActorId","Version",now(),\'Created\' FROM "Appointments" WHERE "Id"=\''+shared+"';\nCOMMIT;")
}
async function workbookText(page,t,url) {
  const bytes=Buffer.from(await page.evaluate(async address=>Array.from(new Uint8Array(await (await fetch(address)).arrayBuffer())),
    tenantPath(t)+'/api'+url))
  const end=bytes.lastIndexOf(Buffer.from([0x50,0x4b,0x05,0x06]))
  assert(end>=0)
  const count=bytes.readUInt16LE(end+10)
  let offset=bytes.readUInt32LE(end+16), text=''
  for(let i=0;i<count;i++) {
    assert.equal(bytes.readUInt32LE(offset),0x02014b50)
    const len=bytes.readUInt16LE(offset+28), extra=bytes.readUInt16LE(offset+30), comment=bytes.readUInt16LE(offset+32)
    const path=bytes.toString('utf8',offset+46,offset+46+len), size=bytes.readUInt32LE(offset+20)
    if(path.startsWith('xl/')&&path.endsWith('.xml')) {
      const header=bytes.readUInt32LE(offset+42)
      const start=header+30+bytes.readUInt16LE(header+26)+bytes.readUInt16LE(header+28)
      const body=bytes.subarray(start,start+size)
      text+=(bytes.readUInt16LE(offset+10)===8?inflateRawSync(body):body).toString('utf8')
    }
    offset+=46+len+extra+comment
  }
  return text
}
async function additionalProof(pa,pb,a,b,ma,mb,browser,keyA) {
  assert.equal(JSON.parse(operate(a,randomUUID(),'state')).id,a.Tenant)
  const shared=randomUUID()
  cloneAppointment(a,ma.moved.id,shared,'A')
  cloneAppointment(b,mb.moved.id,shared,'B')
  const apA=await get(pa,a,'/appointments/'+shared), apB=await get(pb,b,'/appointments/'+shared)
  assert.equal(apA.customerName,'Çakışan Randevu A')
  assert.equal(apB.customerName,'Çakışan Randevu B')
  await post(pa,a,'/appointments/'+shared+'/cancel',{requestKey:randomUUID(),version:apB.version},409)
  await post(pa,a,'/appointments/'+shared+'/cancel',{requestKey:randomUUID(),version:apA.version})
  assert.deepEqual(await get(pb,b,'/appointments/'+shared),apB)
  for(const [page,t,local,other] of [[pa,a,ma,mb],[pb,b,mb,ma]]) {
    const text=await workbookText(page,t,local.exportUrl)
    assert(text.includes('Sentetik Müşteri '+local.suffix))
    assert(text.includes('Çakışan Randevu '+local.suffix))
    assert(!text.includes('Sentetik Müşteri '+other.suffix))
    assert(!text.includes('Çakışan Randevu '+other.suffix))
    const audit=await get(page,t,'/audit-log/?pageSize=50')
    const entries=audit.items.filter(row=>row.module==='Randevular')
    assert(entries.some(row=>row.target.includes(local.moved.id) && row.actor===fixture.Email))
    assert(!entries.some(row=>row.target.includes(other.moved.id)))
  }
  console.log('Aynı randevu kimliği, çapraz sürüm reddi, B kayıt eşitliği, Excel ve audit izolasyonu geçti.')

  const cs=await cookie(pa)
  const role='mt07_runtime_'+a.Tenant.replaceAll('-','')
  const secret=JSON.parse(readFileSync(join(fixture.Work,'.local','mt','mt07','credentials',a.Tenant.replaceAll('-','')+'.json'),'utf8')).Password
  assert(/^[0-9a-f]{64}$/.test(secret),'Disposable runtime credential format')
  const change=password=>"SET log_min_error_statement='panic'; ALTER ROLE "+role+" PASSWORD '"+password+"';"
  sql('postgres',change(randomUUID().replaceAll('-','')+randomUUID().replaceAll('-','')))
  try { assert.equal((await raw(a,'/business-profile/',cs)).status,503) }
  finally { sql('postgres',change(secret)) }
  assert.equal((await raw(a,'/business-profile/',cs)).status,200)
  assert.equal((await raw(null,'/services/',cs)).status,404)
  assert.equal((await raw(a,'/services/',cs,undefined,undefined,'randevu.firma.test')).status,404)
  assert.equal((await raw(a,'/not-classified/',cs)).status,404)
  sql('postgres','ALTER DATABASE '+a.Database+' ALLOW_CONNECTIONS false;')
  try {
    assert.equal((await raw(a,'/business-profile/',cs)).status,503)
    assert.equal((await raw(b,'/business-profile/',await cookie(pb))).status,200)
  } finally { sql('postgres','ALTER DATABASE '+a.Database+' ALLOW_CONNECTIONS true;') }
  const platform='firma_randevu_mt_platform'
  sql('postgres','ALTER DATABASE '+platform+' ALLOW_CONNECTIONS false;')
  try {
    assert.equal((await raw(a,'/business-profile/',cs)).status,503)
    assert.equal((await raw(b,'/business-profile/',await cookie(pb))).status,503)
  } finally { sql('postgres','ALTER DATABASE '+platform+' ALLOW_CONNECTIONS true;') }
  assert.equal((await raw(a,'/business-profile/',cs)).status,200)
  const spare=await browser.newContext({serviceWorkers:'block'})
  await spare.route('**/*', r=>new URL(r.request().url()).origin===origin?r.continue():r.abort())
  const challengePage=await spare.newPage()
  await challengePage.goto(origin+'/giris')
  await post(challengePage,a,'/auth/login',{email:fixture.Email,password:a.Password},202)
  await post(challengePage,b,'/auth/mfa/login',{code:totp(keyA)},401)
  await spare.close()
  console.log('Yanlış runtime credential, tenant MFA challenge ve sınıflandırılmamış rota reddi ile DB kesinti izolasyonu geçti.')
}

async function delayedTabSwitch(pa,a,b,keyB) {
  await pa.goto(origin+tenantPath(a)+'/yonetim/hizmetler')
  await pa.getByText('Kesim A',{exact:true}).waitFor()
  const list=await raw(a,'/services/',await cookie(pa))
  assert.equal(list.status,200)
  let unblock, arrived
  const inFlight=new Promise(resolve=>{arrived=resolve})
  const barrier=new Promise(resolve=>{unblock=resolve})
  await pa.route(url=>url.pathname===tenantPath(a)+'/api/services/',async route=>{
    arrived()
    await barrier
    await route.fulfill({status:200,contentType:'application/json',body:list.body}).catch(()=>{})
  },{times:1})
  await pa.getByRole('button',{name:'Listeyi yenile',exact:true}).click()
  await Promise.race([inFlight,delay(8000).then(()=>{throw new Error('Bekletilecek liste isteği yok')})])
  const btab=await pa.context().newPage()
  pa.on('dialog',dialog=>dialog.accept())
  const faults=[]
  const record=response=>{
    if(response.status()>=400 && response.status()!==401)
      faults.push(response.status()+' '+new URL(response.url()).pathname)
  }
  pa.on('response',record)
  btab.on('response',record)
  try {
    stage='gecikmiş A isteği: B giriş'
    await loginUi(btab,b,keyB,false)
    stage='gecikmiş A isteği: eski A sekmesi'
    await pa.waitForURL(url=>url.pathname===tenantPath(a)+'/giris')
    stage='gecikmiş A isteği: B hizmet listesi'
    await btab.goto(origin+tenantPath(b)+'/yonetim/hizmetler')
    await btab.getByText('Kesim B',{exact:true}).waitFor()
  } catch(error) {
    console.error('A/B yol ve HTTP durumları',new URL(pa.url()).pathname,new URL(btab.url()).pathname, faults.slice(-8).join(', '))
    throw error
  } finally { unblock() }
  assert.equal(await btab.getByText('Kesim A',{exact:true}).count(),0)
  assert.equal(await pa.getByText('Kesim A',{exact:true}).count(),0)
  console.log('Bekletilen A hizmet yanıtı oturum değişiminden sonra B ekranına taşınmadı.')
}

async function addTenantDuringUse(browser, pa, pb, a, b) {
  stage='MT07 ile üçüncü tenant ve açık A/B oturumları'
  const c={Slug:'mt05a-c', Operation:randomUUID(), Password:'Z!9'+randomBytes(32).toString('hex')}
  assert.equal((await raw(c,'/auth/csrf')).status,404)
  const before=await Promise.all([get(pa,a,'/business-profile/'),get(pb,b,'/business-profile/')])
  const sessions=await Promise.all([cookie(pa),cookie(pb)])
  const result=spawnSync('pwsh',['-NoProfile','-NonInteractive','-File',join(fixture.Work,'deploy','provision-c.ps1')],
    {input:JSON.stringify({Operation:c.Operation,Port:fixture.Port,Password:c.Password}),encoding:'utf8',timeout:90000,windowsHide:true})
  const diagnostic=result.stderr?.split(/\r?\n/).find(line=>/^MT07 (?:kurulumu durdu \([a-zA-ZğüşöçıİĞÜŞÖÇ /-]+\)\.|child error: [a-zA-Z]+ at [a-zA-Z0-9.-]*:\d+)$/.test(line))
  assert.equal(result.status,0,diagnostic??'Disposable MT07 C setup failed')
  const proof=JSON.parse(result.stdout)
  assert.equal(proof.Status,'Active')
  assert.equal(proof.MigrationCount,44)
  assert.equal(proof.OperationId,c.Operation)
  assert.match(proof.TenantId,idPattern)
  c.Tenant=proof.TenantId
  assert(!fixture.Tenants.some(t=>t.Tenant===c.Tenant))
  c.Database='firma_randevu_mt_tenant_'+c.Tenant.replaceAll('-','')
  fixture.Tenants.push(c)
  verifyDisposableFixture()
  assert.equal(sql('firma_randevu_mt_platform','SELECT count(*) FROM control."__EFMigrationsHistory";'),'4')
  assert.equal(sql(c.Database,'SELECT count(*) FROM public."__EFMigrationsHistory";'),'44')
  assert.deepEqual(await Promise.all([get(pa,a,'/business-profile/'),get(pb,b,'/business-profile/')]),before)
  const continuedSessions=await Promise.all([cookie(pa),cookie(pb)])
  assert(continuedSessions.every((value,index)=>value===sessions[index]),'A/B browser sessions changed during provisioning')

  const context=await browser.newContext({viewport:{width:768,height:900},serviceWorkers:'block'})
  const bookingOrigin='http://randevu.firma.test:'+fixture.Port
  try {
    await context.route('**/*',route=>[origin,bookingOrigin].includes(new URL(route.request().url()).origin)?route.continue():route.abort())
    const page=await context.newPage()
    await page.goto(origin+'/giris')
    const key=await configureMfa(page,c)
    stage='sonradan eklenen C işletmesinin Owner MFA girişi'
    await loginUi(page,c,key,true)
    const profile=await get(page,c,'/business-profile/')
    assert.equal(profile.name,'Sentetik MT06 C')
    const service=(await post(page,c,'/services/',{id:serviceId,name:'Sentetik C hizmeti',durationMinutes:30,price:'300.00'},201)).body
    const hours=await get(page,c,'/business-hours/')
    await post(page,c,'/business-hours/',{version:hours.version,days})
    const member=(await post(page,c,'/staff-members/',{id:memberIds[0],name:'Çalışan C'},201)).body
    const memberPath='/staff-members/'+member.id
    await post(page,c,memberPath+'/services',{version:member.version,services:[{id:service.id,version:service.version}]})
    const memberAfterLink=await get(page,c,memberPath)
    await post(page,c,memberPath+'/hours',{version:memberAfterLink.version,days})
    const policy=await get(page,c,'/booking-policy/')
    await post(page,c,'/booking-policy/',{...policy,requiresBusinessApproval:true})
    await Promise.all([api(pa,a,'/services/'+serviceId,{status:404}),api(pb,b,'/services/'+serviceId,{status:404})])
    async function book(time,phone) {
      await page.goto(bookingOrigin+'/'+c.Slug)
      await page.getByText('Sentetik C hizmeti',{exact:true}).waitFor()
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false)
      const {chooseBooking}=require('./p13-booking.cjs')
      await chooseBooking(page,date,time)
      await page.getByLabel('Adınız ve soyadınız').fill('Sentetik MT06 Müşteri C')
      await page.getByLabel('Cep telefonu').fill(phone)
      await page.getByRole('button',{name:'Devam et',exact:true}).click()
      const posted=page.waitForResponse(response=>response.url()===bookingOrigin+'/'+c.Slug+'/api/public-booking/appointments'&&response.request().method()==='POST')
      await page.getByRole('button',{name:'Randevu talebi gönder',exact:true}).click()
      const created=await posted
      assert.equal(created.status(),201)
      const appointment=await created.json()
      assert.match(appointment.id,idPattern)
      assert.equal(appointment.status,'Pending')
      await page.waitForURL(bookingOrigin+'/'+c.Slug+'/sonuc/'+appointment.id)
      return appointment
    }
    const appointment=await book('10:00','05000000003')
    await page.goto(origin+tenantPath(c)+'/yonetim/randevular?tarih='+date)
    await page.getByText('Sentetik MT06 Müşteri C',{exact:true}).first().waitFor()
    const pending=await get(page,c,'/appointments/'+appointment.id)
    assert.equal(pending.id,appointment.id)
    assert.equal((await post(page,c,'/appointments/'+appointment.id+'/confirm',{
      version:pending.version,requestKey:randomUUID(),
    })).body.status,'Confirmed')
    await Promise.all([api(pa,a,'/appointments/'+appointment.id,{status:404}),api(pb,b,'/appointments/'+appointment.id,{status:404})])
    console.log('Çalışan Kestrel sürecinde MT07 ile C eklendi. A/B oturumları korundu, C rezervasyonu yalnız C panelinde göründü.')
    if (!fixture.CompareTraffic) {
      stage='C Pending worker ve bakım'
      const expires=await book('11:00','05000000004')
      await page.goto(origin+tenantPath(c)+'/yonetim/isletme')
      const due=sql(c.Database,`UPDATE "AppointmentTimeBlocks" SET "PendingExpiresAt"=now()-interval '1 second'
        WHERE "AppointmentId"='${expires.id}' AND "Status"='Pending' RETURNING "AppointmentId";`)
      assert.equal(due,expires.id)
      await poll(()=>sql(c.Database,`SELECT count(*) FROM "AppointmentAudits" WHERE "AppointmentId"='${expires.id}' AND "Kind"='Expired';`),
        value=>value==='1','C worker must create one expiry audit',95)
      assert.equal((await get(page,c,'/appointments/'+expires.id)).status,'Cancelled')

      async function requestOwnerMail(tenant, ownerPage) {
        assert.equal(sql(tenant.Database,`INSERT INTO "OwnerRecoveryEmails"
          ("OwnerId","EmailHash","StampHash","RequestedAt","ExpiresAt","VerifiedAt")
          SELECT "Id",upper(encode(sha256(convert_to("NormalizedEmail",'UTF8')),'hex')),
            upper(encode(sha256(convert_to("SecurityStamp",'UTF8')),'hex')),
            now()-interval '2 minutes',now()+interval '28 minutes',now()-interval '1 minute'
          FROM "AspNetUsers" WHERE "TwoFactorEnabled" RETURNING 1;`),'1')
        await post(ownerPage,tenant,'/auth/password-reset-request',{email:fixture.Email},202)
      }
      async function expectOwnerMail(tenant) {
        await poll(()=>sql(tenant.Database,`SELECT "Status" || '|' || "Attempts" FROM "OwnerSelfServiceResets";`),
          value=>value==='Delivered|1','One synthetic Owner reset delivery expected',95)
        assert.equal(sql(tenant.Database,'SELECT sum("Attempts") FROM "IdentityEmailQuotas";'),'1')
      }
      await requestOwnerMail(c,page)
      await expectOwnerMail(c)

      const operation=randomUUID(), state=JSON.parse(operate(c,operation,'state'))
      operate(c,operation,'maintenance',state)
      assert.equal((await raw(c,'/business-profile/',await cookie(page))).status,404)
      for (const [index,tenant] of [a,b].entries()) assert.equal((await raw(tenant,'/business-profile/',sessions[index])).status,200)
      operate(c,operation,'drain')
      await requestOwnerMail(a,pa)
      await requestOwnerMail(b,pb)
      await Promise.all([expectOwnerMail(a),expectOwnerMail(b)])
      assert.equal((await raw(c,'/business-profile/',await cookie(page))).status,404)
      operate(c,operation,'schema')
      operate(c,operation,'activate')
      operate(c,operation,'final')
      const reopened=JSON.parse(operate(c,operation,'state'))
      assert(reopened.revision>state.revision)
      assert.equal((await get(page,c,'/appointments/'+appointment.id)).status,'Confirmed')

      stage='C mali kayıt ve abonelik yazma kısıtı'
      const period=randomUUID(), operator=randomUUID()
      sql(c.Database,`INSERT INTO "SubscriptionPeriods"
        ("Id","StartsOn","EndsOn","DueOn","AmountTry","RecordedBy","RecordedAt","Version")
        VALUES ('${period}',date_trunc('month',current_date-interval '1 month')::date,
          date_trunc('month',current_date)::date,current_date-1,700,'${operator}',now(),gen_random_uuid());`)
      const subscription=await get(page,c,'/subscription')
      assert.equal(subscription.restrictionsApplied,true)
      assert.equal(subscription.periods[0].id,period)
      const profileBefore=await get(page,c,'/business-profile/')
      const blocked=await post(page,c,'/business-profile/',{...profileBefore,name:'Yazılmaması gereken sentetik ad'},403)
      assert.equal(blocked.body.code,'subscription_read_only')
      assert.deepEqual(await get(page,c,'/business-profile/'),profileBefore)
      for (const tenant of [a,b]) assert.equal(sql(tenant.Database,'SELECT count(*) FROM "SubscriptionPeriods";'),'0')
      console.log('C Owner onayı, Pending sona erme, sentetik Owner e-postası, abonelik yazma kısıtı, bakım ve yeni revision geçti. C bakımında A/B HTTP ve Owner reset worker işlemleri sürdü.')
    }
    const activeSessions=[...sessions,await cookie(page)]
    if (fixture.CompareTraffic) await compareTraffic(fixture.Tenants,activeSessions)
    else await sampleSharedIp(fixture.Tenants,activeSessions)
  } finally { await context.close() }
}

async function compareTraffic(tenants, sessions) {
  stage='taze kota penceresinde normal ve yoğun tenant trafiği'
  assert(Number.isInteger(fixture.AppProcess) && fixture.AppProcess>0)
  // Provisioning and browser setup consumed the same IP quota. Measure only in a fresh window.
  await delay(61000)
  function appResources() {
    const command=`$p=Get-Process -Id ${fixture.AppProcess}; if ($p.ProcessName -cne 'dotnet') {exit 1}; `+
      '[pscustomobject]@{cpu=$p.TotalProcessorTime.TotalMilliseconds;ram=$p.WorkingSet64}|ConvertTo-Json -Compress'
    const result=spawnSync('pwsh',['-NoProfile','-NonInteractive','-Command',command],{encoding:'utf8',timeout:6000,windowsHide:true})
    assert.equal(result.status,0,'Disposable Kestrel resource snapshot failed')
    return JSON.parse(result.stdout)
  }
  const above=appResources()
  const responseSamples=[]
  const observer=spawn('docker',sqlArgs('postgres'),{windowsHide:true})
  let observed=''
  observer.stdout.on('data',data=>{ observed+=data })
  observer.stderr.resume()
  const observation=new Promise((resolve,reject)=>{
    observer.once('error',reject)
    observer.once('close',code=>{ if(code===0) resolve(); else reject(new Error('PostgreSQL resource observer failed')) })
  })
  const sample=`SELECT count(*),count(*) FILTER (WHERE usename='operator_control_router'),
       count(*) FILTER (WHERE usename LIKE 'mt07_runtime_%') FROM pg_stat_activity
WHERE backend_type='client backend' AND pid<>pg_backend_pid();\nSELECT pg_sleep(0.2);\n`
  observer.stdin.end(sample.repeat(85))
  async function exercise(phase, indexes, round) {
    await Promise.all(indexes.map(async index=>{
      const path=round%2?'/auth/me':'/business-profile/'
      const from=performance.now()
      const response=await raw(tenants[index],path,sessions[index])
      responseSamples.push({phase,index,status:response.status,ms:performance.now()-from})
    }))
  }
  const from=performance.now()
  for(let i=0;i<9;i++) { await exercise('normal',[0,1,2],i); await delay(900) }
  for(let i=0;i<6;i++) { await exercise('noisy',[0,0,0,0,0,0,0,0,1,2],i); await delay(650) }
  const durationMs=Math.round(performance.now()-from)
  const below=appResources()
  await observation
  const rows=observed.trim().split(/\s+/).map(row=>row.split('|').map(Number))
  assert.equal(rows.length,85)
  const peak=column=>Math.max(...rows.map(row=>row[column]))
  const summary=(phase,index)=>{
    const requests=responseSamples.filter(item=>item.phase===phase&&item.index===index)
    const status=Object.fromEntries([...new Set(requests.map(item=>item.status))]
      .map(code=>[code,requests.filter(item=>item.status===code).length]))
    const ok=requests.filter(item=>item.status===200).map(item=>item.ms).sort((a,b)=>a-b)
    const quantile=p=>ok.length?Number(ok[Math.ceil(p*ok.length)-1].toFixed(1)):null
    return {tenant:tenants[index].Slug,status,p50Ms:quantile(.5),p95Ms:quantile(.95),p99Ms:quantile(.99)}
  }
  console.log('MT06B trafik '+JSON.stringify({workers:fixture.HostedWorkers,durationMs,
    normal:[0,1,2].map(index=>summary('normal',index)),noisy:[0,1,2].map(index=>summary('noisy',index)),
    physicalPostgres:{total:peak(0),routing:peak(1),runtime:peak(2)},kestrelCpuMs:Math.round(below.cpu-above.cpu),
    workingSetMiB:[above.ram,below.ram].map(bytes=>Math.round(bytes/2**20))}))
  assert(responseSamples.filter(item=>item.phase==='normal').every(item=>item.status===200))
}

async function sampleSharedIp(tenants, sessions) {
  stage='ortak IP altında sınırlı panel yükü'
  const counts={}, perTenant=tenants.map(()=>({ok:0,limited:0})), durations=[]
  const observer=spawn('docker',sqlArgs('postgres'),{windowsHide:true})
  let observed=''
  observer.stdout.on('data',data=>{ observed+=data })
  observer.stderr.resume()
  const observation=new Promise((resolve,reject)=>{
    observer.once('error',reject)
    observer.once('close',code=>{ if(code===0) resolve(); else reject(new Error('PostgreSQL capacity observer failed')) })
  })
  const sample=`SELECT count(*),count(*) FILTER (WHERE usename='operator_control_router'),
       count(*) FILTER (WHERE usename LIKE 'mt07_runtime_%') FROM pg_stat_activity
WHERE backend_type='client backend' AND pid<>pg_backend_pid();\nSELECT pg_sleep(0.1);\n`
  observer.stdin.end(sample.repeat(40))
  const started=performance.now()
  for(let offset=0;offset<132;offset+=8) {
    await Promise.all(Array.from({length:Math.min(8,132-offset)},async (_,i)=>{
      const index=(offset+i)%tenants.length
      const from=performance.now()
      const response=await raw(tenants[index],'/auth/me',sessions[index])
      durations.push(performance.now()-from)
      counts[response.status]=(counts[response.status]??0)+1
      if(response.status===200) perTenant[index].ok++
      if(response.status===429) perTenant[index].limited++
    }))
  }
  durations.sort((a,b)=>a-b)
  const percentile=p=>Number(durations[Math.ceil(p*durations.length)-1].toFixed(1))
  const durationMs=Math.round(performance.now()-started)
  await observation
  const rows=observed.trim().split(/\s+/).map(row=>row.split('|').map(Number))
  assert.equal(rows.length,40)
  const sampledPeak=column=>Math.max(...rows.map(row=>row[column]))
  console.log('MT06 panel yükü '+JSON.stringify({samples:durations.length,countByStatus:counts,perTenant,
    durationMs,p50Ms:percentile(.5),p95Ms:percentile(.95),p99Ms:percentile(.99),
    sampledPostgresPeak:{total:sampledPeak(0),routing:sampledPeak(1),runtime:sampledPeak(2)}}))
  assert.equal((counts[200]??0)+(counts[429]??0),durations.length)
  assert(perTenant.every(t=>t.ok>0),'All tenants must complete requests in the shared IP burst')
}

async function main() {
  verifyDisposableFixture()
  const leave = fixture.Scenario === 'StaffLeave'
  const booking = fixture.Scenario.startsWith('Booking') || leave
  const integrated = fixture.Scenario==='Integrated'
  const hosts = booking || integrated ? 'MAP panel.firma.test 127.0.0.1, MAP randevu.firma.test 127.0.0.1' : 'MAP panel.firma.test 127.0.0.1'
  const browser=await chromium.launch({channel:'chrome', headless:!fixture.VisibleBrowser, args:['--host-resolver-rules='+hosts,'--no-proxy-server','--disable-background-networking']})
  try {
    const pages=[], keys=[], leaveTraffic=[]
    for(const [index,t] of fixture.Tenants.entries()) {
      if (fixture.Scenario.startsWith('Migration') && index===1) break
      const context=await browser.newContext({viewport:{width:index?390:1280,height:900},serviceWorkers:'block',acceptDownloads:true})
      if (leave) context.on('request', request=>{
        const url=new URL(request.url())
        if (url.origin===origin) leaveTraffic.push({time:Date.now(), staff:url.pathname.includes('/api/staff-members')})
      })
      await context.route('**/*', r=>new URL(r.request().url()).origin===origin?r.continue():r.abort())
      const page=await context.newPage()
      page.setDefaultTimeout(20000)
      pages.push(page)
      stage='Owner MFA '+t.Slug
      const health=await page.goto(origin+'/giris')
      assert.equal(health.status(),200)
      const key=await configureMfa(page,t)
      keys.push(key)
      await loginUi(page,t,key,integrated||index===0)
    }
    stage='ürün işlemleri'
    const [a,b]=fixture.Tenants
    const [pa,pb]=pages
    if (leave) {
      const { runStaffLeave } = require('./tenant-staff-leave.cjs')
      await runStaffLeave({ fixture, browser, pa, pb, a, b, origin, api, get, post, raw, sql,
        date, serviceId, memberId:memberIds[0], configureMfa, totp, traffic:leaveTraffic,setStage:name=>{stage=name} })
      return
    }
    if (integrated) {
      await addTenantDuringUse(browser,pa,pb,a,b)
      return
    }
    if (fixture.Scenario.startsWith('Migration')) {
      await migrationLifecycle(browser,pa,a,b)
      return
    }
    if (booking) {
      const { runBooking } = require('./tenant-booking.cjs')
      const staffCheck=async()=>{
        const email='staff-mt05b@example.test', staff={...a,Password:'M9!x'+randomUUID()+randomUUID()}
        const invite=(await post(pa,a,'/staff-invitations/',{email,verifiedRecipient:true,permissions:['AppointmentRead']})).body
        const context=await browser.newContext({serviceWorkers:'block'})
        try {
          await context.route('**/*',r=>new URL(r.request().url()).origin===origin?r.continue():r.abort())
          const staffPage=await context.newPage()
          await staffPage.goto(origin+'/giris')
          await post(staffPage,a,'/staff-invitations/accept',{email,token:invite.token,password:staff.Password,confirmPassword:staff.Password},204)
          await post(staffPage,a,'/auth/login',{email,password:staff.Password},204)
          await api(staffPage,a,'/subscription',{status:403})
        } finally { await context.close() }
      }
      await runBooking({fixture,browser,pa,pb,a,b,origin,getPanel:get,postPanel:post,staffCheck,
        sql,sqlArgs,operate,poll,date,serviceId,memberId:memberIds[0],setStage:name=>{stage=name}})
      return
    }
    if (fixture.Scenario==='Maintenance') {
      stage='gerçek ürün bakımı'
      await maintenance(pa,pb,a,b)
      return
    }
    if (fixture.Scenario==='Accounts') {
      await accounts(browser,pa,pb,a,b)
      return
    }
    if (fixture.Scenario==='Session') {
      await sessionSwitch(pa,a,b,keys[1])
      return
    }
    if (fixture.Scenario==='SessionAuthority') {
      await sessionLifecycle(browser,pa,a,keys[0])
      return
    }
    if (fixture.Scenario==='Browser') {
      stage='DB kesintileri ve şema doğrulaması'
      await outagesAndHistory(pa,pb,a,b)
      stage='panel gezinme, sayfa boyutu ve geri/ileri'
      await post(pa,a,'/services/',{id:serviceId,name:'Kesim A',durationMinutes:30,price:'500.00'},201)
      await post(pb,b,'/services/',{id:serviceId,name:'Kesim B',durationMinutes:30,price:'600.00'},201)
      await pa.getByRole('link',{name:'Hizmetler',exact:true}).click()
      await pa.waitForURL(origin+tenantPath(a)+'/yonetim/hizmetler')
      await pa.getByText('Kesim A',{exact:true}).waitFor()
      await pa.goBack()
      await pa.waitForURL(origin+tenantPath(a)+'/yonetim/isletme')
      await pa.goForward()
      await pa.waitForURL(origin+tenantPath(a)+'/yonetim/hizmetler')
      await pa.getByText('Kesim A',{exact:true}).waitFor()
      await pa.getByRole('combobox',{name:'Sayfadaki kayıt sayısı'}).selectOption('10')
      await pa.waitForURL(origin+tenantPath(a)+'/yonetim/hizmetler?boyut=10')
      await pa.getByText('Kesim A',{exact:true}).waitFor()
      console.log('Tenant prefix ile sayfa boyutu, geri ve ileri çalıştı.')
      // Prior acceptance recorded actual 429s during the cross-tab login burst on this loopback IP.
      // Keep the real app limiter and put the next independent scenario in a fresh fixed window.
      await delay(61000)
      stage='gecikmiş A yanıtı ve tenant sekmesi'
      await delayedTabSwitch(pa,a,b,keys[1])
      return
    }
    const [ma,mb]=await Promise.all([provisionProducts(pa,a),provisionProducts(pb,b)])
    assert.equal((await get(pa,a,'/services/'+serviceId)).name,'Kesim A')
    assert.equal((await get(pb,b,'/services/'+serviceId)).name,'Kesim B')
    await api(pa,a,'/appointments/'+mb.moved.id,{status:404})
    await api(pb,b,'/appointments/'+ma.moved.id,{status:404})
    const cancel=await post(pa,a,'/appointments/'+ma.moved.id+'/cancel',{requestKey:randomUUID(),version:ma.moved.version})
    assert.equal(cancel.body.status,'Cancelled')
    assert.equal((await get(pb,b,'/appointments/'+mb.moved.id)).status,'Confirmed')
    const tokenA=(await get(pa,a,'/auth/csrf')).token
    const beforeB=await get(pb,b,'/business-profile/')
    await api(pb,b,'/business-profile/',{data:{...beforeB,name:'Yazılmamalı'},csrfHeaderOverride:tokenA,status:400})
    assert.deepEqual(await get(pb,b,'/business-profile/'),beforeB)
    stage='çakışan randevu ve Excel kanıtı'
    await additionalProof(pa,pb,a,b,ma,mb,browser,keys[0])
    // The fixture intentionally shares an IP with both browser profiles and keeps the normal rate limits.
    await delay(61000)
    stage='masaüstü ve mobil menü'
    await pa.goto(origin+tenantPath(a)+'/yonetim/hizmetler')
    await pa.getByText('Kesim A',{exact:true}).waitFor()
    if (fixture.Screens) await pa.screenshot({path:join(fixture.Screens,'mt05a-desktop-hizmetler.png')})
    await pb.goto(origin+tenantPath(b)+'/yonetim/isletme')
    await pb.locator('#business-name').waitFor()
    assert.equal(await pb.locator('#business-name').inputValue(),mb.name)
    for (const width of [320,768,390]) {
      await pb.setViewportSize({width,height:900})
      await pb.getByRole('button',{name:'Menü',exact:true}).click()
      await pb.getByRole('dialog',{name:'Yönetim menüsü'}).getByRole('link',{name:'Personel',exact:true}).click()
      await pb.waitForURL(origin+tenantPath(b)+'/yonetim/personel')
      await pb.getByText('Çalışan B0',{exact:true}).waitFor()
      assert.equal(await pb.getByRole('button',{name:'Menü',exact:true}).getAttribute('aria-expanded'),'false')
      if (fixture.Screens) await pb.screenshot({path:join(fixture.Screens,'mt05a-mobil-personel-'+width+'.png')})
      if (width!==390) await pb.goBack()
    }
    await pb.goto(origin+tenantPath(b)+'/yonetim/personel/'+mb.members[0].id)
    await pb.locator('#member-name').waitFor()
    await pb.reload()
    assert.equal(await pb.locator('#member-name').inputValue(),'Çalışan B0')
    await pb.goBack()
    await pb.waitForURL(origin+tenantPath(b)+'/yonetim/personel')
    await pb.goForward()
    await pb.waitForURL(origin+tenantPath(b)+'/yonetim/personel/'+mb.members[0].id)
    assert.equal(await pb.evaluate(()=>localStorage.length+sessionStorage.length),0)
    console.log('Ürün ve veri izolasyonu ile 1280 px masaüstü ve 320/768/390 px Personel menüsü geçti.')
  } finally { await browser.close() }
}
main().catch(error=>{
  const location=error.stack?.split('\n').find(line=>/tenant-(booking|management|staff-leave)\.cjs:\d+/.test(line))
  const numeric=typeof error.actual==='number' && typeof error.expected==='number' ? ' ('+error.actual+' / '+error.expected+')' : ''
  console.error(stage+': '+(error.message ?? error.name).split('\n')[0]+numeric+(location?'\n'+location.trim():''))
  process.exitCode=1
})
