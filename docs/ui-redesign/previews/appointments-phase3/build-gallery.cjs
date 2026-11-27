const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict')
const { chromium } = require('../../../../tests/Web.E2E/node_modules/playwright')
const root = __dirname, widths = [360, 390, 768, 1024, 1440, 1920]
const screens = {
  day: 'Günlük randevular', week: 'Haftalık gezinme ve seçili gün', 'new-ready': 'Yeni randevu · gerçek seçimler',
  detail: 'Randevu ayrıntısı', move: 'Randevuyu taşı', new: 'Yeni randevu · ilk açılış', empty: 'Boş gün', many: '25 kayıt ve Pagination V2',
  long: 'Uzun müşteri ve hizmet adı', 'large-price': 'Büyük fiyatlı randevu ayrıntısı', error: 'Okuma hatası', loading: 'Yükleme',
  validation: 'Sunucu validasyonu', confirmation: 'İptal onayı', 'status-pending': 'Onay isteği sürüyor',
}
const core = ['day', 'week', 'new-ready', 'detail', 'move']
const notes = {
  week: 'API yedi günün sayısını, yalnız seçili günün randevularını verir. Tam haftalık zaman çizelgesi yoktur.',
  'new-ready': 'Gerçek uygun saatler, 25 dk / 450,00 ₺ ve seçilen zaman özete yansır. Prototipte az sayıda örnek slot vardır; gerçek liste kısaltılmadı.',
  new: 'Gerçek ilk açılışta hizmet/çalışan/saat seçilmemiştir. Hedef formun örnek seçimleri gerçek veri olarak aktarılmadı.',
  detail: 'Hedefte kısa bir bilgi modalı vardır. Gerçek uygulamadaki ayrı detay route’u; telefon, fiyat, izinli işlemler ve SMS kontrolü korunarak aynı yüzey diline taşındı.',
  move: 'Ayrı onaylı taşıma prototipi yoktur. Solda onaylı yeni randevu form dili; sağda mevcut snapshot’ı koruyan gerçek taşıma formu yer alır.',
  day: 'Çalışan bölümleri gerçek API sayfasındaki kayıtları gösterir. İptal kayıtları geçmişi korur. Durum/arama filtresi API’de bulunmadığı için eklenmedi.',
  error: '503 okuma yanıtı tarayıcıda enjekte edildi; boş liste olarak sunulmaz.',
  loading: 'Gerçek GET yanıtı tarayıcıda bekletildi. Kayıt veya API sözleşmesi değiştirilmedi.',
  many: '25 gerçek sentetik kayıt. Çalışan grupları sayfa kapsamındadır; sunucu sayfalaması ve Pagination V2 korunur.',
  'status-pending': 'Gerçek onay POST’u sunucuda tamamlandıktan sonra yanıt bekletildi. Çift gönderim ve Escape kilidi doğrulandı.',
  validation: 'Gerçek API400 telefon doğrulaması; müşteri ve zaman taslağı korunur.',
}
function png(file, width) {
  const b = fs.readFileSync(path.join(root, file)); assert.equal(b.readUInt32BE(16), width, file)
  return 'data:image/png;base64,' + b.toString('base64')
}
;(async () => {
  const visual = JSON.parse(fs.readFileSync(path.join(root, 'visual-report.json')))
  const extended = JSON.parse(fs.readFileSync(path.join(root, 'extended-report.json')))
  const functional = JSON.parse(fs.readFileSync(path.join(root, 'regression-report.json')))
  assert.equal(visual.results.length, 36)
  assert.ok(functional.checks.length >= 27 && extended.checks.length >= 15)
  for (const row of [...visual.results, ...extended.results]) assert.ok(!row.overflow && row.failures.length === 0, JSON.stringify(row))
  const browser = await chromium.launch({ headless: true, channel: 'chrome' })
  const checks = { pass: false, widths: [], boards: [], functionalChecks: [...new Set([...functional.checks, ...extended.checks])].length }
  try {
    const reference = await browser.newPage({ reducedMotion: 'reduce' })
    for (const width of widths) {
      await reference.setViewportSize({ width, height: 1000 })
      await reference.goto('http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/index.html?screen=day')
      await reference.addStyleTag({ content: '.review-bar{display:none!important}' })
      await reference.locator('[data-detail]').first().click()
      await reference.evaluate(() => document.fonts.ready)
      await reference.screenshot({ path: path.join(root, 'target', `detail-${width}.png`) })
    }
    await reference.close()
    const entries = Object.entries(screens).map(([id, title]) => ({ id, title, note: notes[id] || '', shots: widths.flatMap(width => {
      const file = `actual/${id}-${width}.png`
      if (!fs.existsSync(path.join(root, file))) return []
      const target = ['day', 'week', 'detail'].includes(id) ? id : ['new', 'new-ready', 'move'].includes(id) ? 'appointment-new' : null
      return [{ width, actual: png(file, width), target: target && png(`target/${target}-${width}.png`, width), adapted: id === 'move' || id === 'detail' }]
    }) }))
    for (const id of [...core, 'new', 'empty', 'many', 'long', 'large-price', 'error', 'loading']) assert.equal(entries.find(x => x.id === id).shots.length, 6, id)
    const html = `<!doctype html><html lang="tr"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>FirmaRandevu · Faz 3 görsel kabul</title><style>
    *{box-sizing:border-box}body{margin:0;background:#f5f5f7;color:#1f1f23;font:16px/1.55 system-ui,sans-serif}header{background:#350a10;color:white;padding:24px}h1{margin:0;font-size:30px}h2{margin:0;font-size:22px}p{margin:8px 0}nav{display:flex;flex-wrap:wrap;gap:16px;align-items:center;background:white;padding:16px 24px}select,button{font:inherit;min-height:44px;border:1px solid #ded8dd;border-radius:6px;background:white;padding:8px}a{color:inherit;text-underline-offset:3px}main{display:grid;gap:24px;padding:24px}article{min-width:0;border:1px solid #ded8dd;border-radius:12px;background:white;overflow:auto}.description{padding:16px 20px}.description p{color:#5d545a}.pair{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:1px;background:#ded8dd;align-items:start}.solo{grid-template-columns:1fr;max-width:1440px;margin:auto}figure{margin:0;min-width:0;background:white}figcaption{padding:12px 16px;font-weight:600;background:#eeecef}.actual figcaption{background:#350a10;color:white}.shot{display:block;border:0;border-radius:0;padding:0;width:100%;cursor:zoom-in}.shot img{display:block;width:100%;height:auto}details{margin:24px}summary{cursor:pointer;min-height:44px}dialog{max-width:95vw;max-height:95dvh;padding:12px;border:0;border-radius:8px;overflow:auto}dialog::backdrop{background:#0009}dialog>div{display:flex;justify-content:space-between;gap:24px;align-items:center}dialog img{display:block;max-width:none}.board nav,.board>details{display:none}.board main{padding:16px;gap:16px}.board h1{font-size:40px}.board h2{font-size:28px}.board header,.board figcaption,.board .description{font-size:20px}.mobile h1{font-size:28px}.mobile h2{font-size:22px}.mobile header,.mobile figcaption,.mobile .description{font-size:16px}.board .pair{gap:12px}@media(max-width:700px){body:not(.board) main{padding:12px}body:not(.board) .pair:not(.solo){min-width:560px}body:not(.board) .description{max-width:calc(100vw - 26px)}}
    </style><header><h1>FirmaRandevu V2 · Faz 3</h1><p><strong>Solda onaylı hedef, sağda gerçek React / ASP.NET / PostgreSQL uygulaması.</strong></p><p>Yalnız ayrı sentetik API8099 ve güncel çalışma ağacındaki frontend5192 kullanıldı. Production ve mevcut Docker kurulumu güncellenmedi.</p><p>6 genişlik · 36 ana ekran görüntüsü · boş/çok kayıt/uzun ad/büyük fiyat/hata/yükleme · gerçek API ve rol kabulü.</p></header><nav><label>Genişlik <select id="width">${widths.map(w => `<option ${w === 1440 ? 'selected' : ''}>${w}</option>`).join('')}</select></label><label>Ekran <select id="screen"><option value="core">Beş ana ekran</option><option value="all">Tüm durumlar</option>${entries.map(e => `<option value="${e.id}">${e.title}</option>`).join('')}</select></label><a href="desktop-board.png">Masaüstü pano</a><a href="mobile-board.png">Mobil pano</a><span>Görüntüye basarak doğal boyutta büyütün.</span></nav><main></main><details><summary>Karşılaştırma ve kabul sınırları</summary><ul><li>Faz 1 kabuğu korundu. Prototipin topbar metni ve15px scrollbar payı farklıdır; bu fazda shell yeniden tasarlanmadı.</li><li>Günlük çalışan grupları; haftalıkta saat sıralı tek liste ve çalışan bilgisi korunur. Tam haftalık çizelge, arama, durum filtresi ve genel müşteri/hizmet edit’i eklenmedi.</li><li>Detay için hedef bilgi modalı, taşıma için hedef yeni randevu formu karşılaştırma kaynağıdır. Bunlar birebir onaylı tam sayfa prototip varmış gibi sunulmaz.</li><li>Fiyat ve zaman biçimi, sunucu sırası, bütün uygun saatler, validasyon, Excel ve SMS tercihi korundu. Kaydet/Vazgeç klavye sırası mevcut uygulama sırasıdır.</li><li>503/loading kontrollü tarayıcı durumudur. Başarı,400/401/403/409, durum işlemleri ve XLSX gerçek API’dir. Tamamlandı/Gelmedi için yalnız iki yeni sentetik kaydın zamanı izole test DB’sinde geçmişe taşındı; şema/migration değişmedi.</li><li>Mobil özet kapalı başlar, açılabilir. Mobil satırda süre ikincil ayrıntısı gizlenir; başlangıç/bitiş ve tam detay korunur.</li><li>Chrome viewport/klavye kabulüdür; gerçek iOS/Android, Safari, NVDA veya tam WCAG sertifikası değildir. Gerçek SMS/e-posta gönderilmedi.</li></ul></details><dialog id="zoom" aria-label="Ekran görüntüsünü büyüt"><div><strong id="caption"></strong><button id="close">Kapat</button></div><img id="large" alt=""></dialog><script>
    const entries=${JSON.stringify(entries)},core=${JSON.stringify(core)},mode=new URLSearchParams(location.search).get('board'),width=document.querySelector('#width'),screen=document.querySelector('#screen'),main=document.querySelector('main');if(mode){document.body.classList.add('board');if(mode==='mobile'){document.body.classList.add('mobile');width.value='390'}}
    function render(){main.replaceChildren();for(const e of entries){if(screen.value==='core'&&!core.includes(e.id)||!['core','all',e.id].includes(screen.value))continue;const s=e.shots.find(x=>x.width===Number(width.value));if(!s)continue;const a=document.createElement('article');a.innerHTML='<div class="description"><h2>'+e.title+'</h2>'+(e.note?'<p>'+e.note+'</p>':'')+'</div><div class="pair '+(s.target?'':'solo')+'">'+(s.target?'<figure><figcaption>'+(s.adapted?'Hedef görsel dil · uyarlama kaynağı':'Onaylı hedef prototip')+' · '+s.width+' px</figcaption><button class="shot" aria-label="Hedefi büyüt"><img alt="Hedef '+e.title+'" src="'+s.target+'"></button></figure>':'')+'<figure class="actual"><figcaption>Gerçek uygulama · '+s.width+' px</figcaption><button class="shot" aria-label="Uygulamayı büyüt"><img alt="Gerçek '+e.title+'" src="'+s.actual+'"></button></figure></div>';main.append(a)}window.ready=Promise.all([...main.querySelectorAll('img')].map(i=>i.decode()))}width.onchange=render;screen.onchange=()=>{const e=entries.find(x=>x.id===screen.value);if(e&&!e.shots.some(s=>s.width===Number(width.value)))width.value=String(e.shots[0].width);render()};render();const zoom=document.querySelector('#zoom');let opener;document.addEventListener('click',e=>{const b=e.target.closest('.shot');if(!b||mode)return;opener=b;const img=b.querySelector('img');document.querySelector('#caption').textContent=img.alt;const large=document.querySelector('#large');large.src=img.src;large.alt=img.alt;zoom.showModal()});document.querySelector('#close').onclick=()=>zoom.close();zoom.onclose=()=>opener?.focus();
    </script></html>`
    fs.writeFileSync(path.join(root, 'index.html'), html)
    const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } })
    const url = 'file:///' + path.join(root, 'index.html').replaceAll('\\', '/')
    await page.goto(url)
    for (const width of widths) {
      await page.locator('#width').selectOption(String(width)); await page.evaluate(() => window.ready)
      assert.equal(await page.locator('article').count(), 5)
      assert.equal(await page.locator('main img').evaluateAll(xs => xs.every(i => i.complete && i.naturalWidth === Number(document.querySelector('#width').value))), true)
      checks.widths.push(width)
    }
    await page.locator('#width').selectOption('390'); await page.locator('#screen').selectOption('all'); await page.evaluate(() => window.ready)
    assert.equal(await page.locator('article').count(), Object.keys(screens).length)
    await page.locator('.actual .shot').first().click(); await page.keyboard.press('Escape')
    assert.ok(await page.locator('.actual .shot').first().evaluate(el => el === document.activeElement))
    for (const [mode, width] of [['desktop', 3000], ['mobile', 840]]) {
      await page.setViewportSize({ width, height: 1000 }); await page.goto(url + '?board=' + mode); await page.evaluate(() => window.ready)
      const file = mode + '-board.png'; await page.screenshot({ path: path.join(root, file), fullPage: true })
      checks.boards.push({ file, width, height: await page.evaluate(() => document.documentElement.scrollHeight) })
    }
    checks.pass = true; console.log(JSON.stringify(checks))
  } finally { fs.writeFileSync(path.join(root, 'gallery-checks.json'), JSON.stringify(checks, null, 2)); await browser.close() }
})().catch(error => { console.error(error); process.exitCode = 1 })
