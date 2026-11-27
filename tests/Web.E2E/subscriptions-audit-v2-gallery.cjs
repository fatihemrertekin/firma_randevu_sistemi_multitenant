const fs = require('node:fs/promises'), path = require('node:path'), { pathToFileURL } = require('node:url'), assert = require('node:assert/strict'), { chromium } = require('playwright');
const out = path.resolve('docs/ui-redesign/previews/subscriptions-audit-phase7'), widths = [360, 390, 768, 1024, 1440, 1920], screens = [['subscription', 'Abonelik özeti'], ['history', 'Dönem geçmişi'], ['audit', 'Değişiklik kayıtları']];
(async () => {
    const browser = await chromium.launch({ channel: 'chrome', headless: true });
    try {
        if (process.argv.includes('--capture-targets')) {
            await fs.mkdir(path.join(out, 'target'), { recursive: true });
            const p = await browser.newPage();
            for (const [id] of screens) {
                await p.goto(pathToFileURL(path.join(out, 'target-' + id + '.html')).href);
                await p.evaluate(() => document.fonts.ready);
                for (const width of widths) {
                    await p.setViewportSize({ width, height: 1000 });
                    await p.screenshot({ path: path.join(out, 'target', id + '-' + width + '.png'), fullPage: true });
                }
            }
        }
        let images = 0;
        for (const g of ['before', 'target', 'actual'])
            for (const [id] of screens)
                for (const width of widths) {
                    const b = await fs.readFile(path.join(out, g, id + '-' + width + '.png'));
                    assert.equal(b.readUInt32BE(16), width);
                    images++;
                }
        const states = (await fs.readdir(path.join(out, 'states'))).filter(f => f.endsWith('.png')).sort();
        const html = `<!doctype html><html lang="tr"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>FirmaRandevu Faz7 karşılaştırma</title><link rel="stylesheet" href="../../../../src/Web/src/styles/tokens.css"><style>@font-face{font-family:Onest;src:url('../../../../src/Web/src/assets/fonts/onest-ui-tr.woff2')}@font-face{font-family:'Bricolage Grotesque';src:url('../../../../src/Web/src/assets/fonts/bricolage-heading-tr.woff2')}h1,h2{font-family:var(--font-display)}body{margin:0;padding:var(--space-6);background:var(--ui-canvas);color:var(--ui-text-primary);font-family:var(--font-body);line-height:var(--prose-line)}h1{font-size:var(--page-title-size)}h2{font-size:var(--section-title-size)}.tools{display:flex;flex-wrap:wrap;gap:var(--space-4);align-items:center}select{font:inherit;padding:var(--space-2);min-height:var(--target-min)}a{color:var(--brand-burgundy)}section{margin-top:var(--space-6);padding:var(--space-4);background:var(--ui-surface);border:var(--button-rule) solid var(--ui-border);border-radius:var(--radius-card)}.pair{display:grid;grid-template-columns:repeat(var(--cols,2),minmax(0,1fr));gap:var(--space-4);align-items:start}figure{margin:0;min-width:0}figcaption{padding:var(--space-3);font-size:var(--helper-font-size);font-weight:600}img{display:block;width:100%;height:auto;border:var(--button-rule) solid var(--ui-border)}.board .notes,.board .tools,.board .states{display:none}.board .pair{grid-template-columns:repeat(3,minmax(0,1fr))}.links{display:flex;flex-wrap:wrap;gap:var(--space-4)}:focus-visible{outline:var(--focus-width) solid var(--ui-focus-ring);outline-offset:var(--focus-offset)}@media(max-width:600px){body{padding:var(--space-4)}.pair{grid-template-columns:minmax(0,1fr)}}</style><body class="management-theme"><h1>FirmaRandevu V2 · Abonelik ve değişiklik kayıtları</h1><p class="notes">Önce: Faz6 gerçek React/izole sentetik API. Hedef: bu fazda bağımsız oluşturulmuş HTML/CSS taslakları; ilk üretimde onaysızdı. Son kabulde gerçek ekranların genel kompozisyonu kullanıcı tarafından onaylandı. Yeni: bu geliştirme dalının gerçek React kodu ve izole ASP.NET API8103/PostgreSQL. Production veya gerçek müşteri/ödeme kanıtı değildir.</p><p class="notes">Mevcut API'de paket adı, kullanım kotası, ödeme/satın alma işlemi, audit tarih/hesap/arama filtresi veya ayrı kayıt detayı bulunmuyor. Sahte özellik eklenmedi. Ödeme durumu abonelik erişim kararıyla karıştırılmıyor. Statik hedefin sade kabuğu/pager'ı ve örnek tarih yazımı gerçek Faz1/PaginationV2/API biçiminden farklıdır.</p><div class="tools"><label>Genişlik <select id="width">${widths.map(w => '<option value="' + w + '" ' + (w === 1440 ? 'selected' : '') + '>' + w + 'px</option>').join('')}</select></label><label>Karşılaştırma <select id="mode"><option value="target">Hedef / Gerçek</option><option value="before">Önce / Gerçek</option><option value="all">Önce / Hedef / Gerçek</option></select></label><a href="desktop-board.png">Masaüstü PNG</a><a href="mobile-board.png">Mobil PNG</a><a href="../../28-subscriptions-audit-phase7.md">Teslim raporu</a></div><div id="screens"></div><section class="states"><h2>Durumlar ve kanıt</h2><p>real-subscription-* görüntüleri gerçek izole API durumlarıdır. sub-*/audit-* dosyaları kontrollü browser yanıtlarıyla loading/error/empty/retry/uzun metin/büyük tutar kabulüdür; gerçek API kanıtıyla aynı gösterilmez.</p><div class="links">${states.map(f => '<a href="states/' + f + '">' + f + '</a>').join('')}</div><p><a href="api-report.json">Gerçek API</a> · <a href="actual-report.json">Geometri</a> · <a href="edge-report.json">Kontrollü durumlar</a> · <a href="accessibility-report.json">Odak/kontrast</a> · <a href="supplemental-report.json">320/1280</a></p></section><script>const screens=${JSON.stringify(screens)},w=document.querySelector('#width'),m=document.querySelector('#mode'),board=new URLSearchParams(location.search).get('board');if(board){document.body.classList.add('board');w.value=board==='mobile'?'390':'1440'}function draw(){const groups=board||m.value==='all'?['before','target','actual']:[m.value,'actual'],labels={before:'Önce · gerçek React / sentetik API',target:'Hedef · Faz7 içinde oluşturulan taslak',actual:'Yeni · gerçek React / sentetik API'};document.querySelector('#screens').innerHTML=screens.map(([id,title])=>'<section><h2>'+title+' · '+w.value+'px</h2><div class="pair" style="--cols:'+groups.length+'">'+groups.map(g=>'<figure><figcaption>'+labels[g]+'</figcaption><a href="'+g+'/'+id+'-'+w.value+'.png"><img alt="'+title+' '+labels[g]+'" src="'+g+'/'+id+'-'+w.value+'.png"></a></figure>').join('')+'</div></section>').join('')}w.onchange=m.onchange=draw;draw()</script></body></html>`;
        await fs.writeFile(path.join(out, 'index.html'), html);
        const p = await browser.newPage();
        for (const board of ['desktop', 'mobile']) {
            await p.setViewportSize({ width: board === 'desktop' ? 2280 : 1320, height: 1000 });
            await p.goto(pathToFileURL(path.join(out, 'index.html')).href + '?board=' + board);
            await p.waitForFunction(() => [...document.images].every(i => i.complete && i.naturalWidth));
            await p.screenshot({ path: path.join(out, board + '-board.png'), fullPage: true });
        }
        console.log(JSON.stringify({ pass: true, images, boards: 2, gallery: 'index.html' }));
    }
    finally {
        await browser.close();
    }
})().catch(e => { console.error(e.stack); process.exitCode = 1; });
