> ⚠️ DEGRADED: single-context (depo talimatı kullanıcı istemeden ek ajan başlatmayı yasaklıyor; resmî iki bağımsız değerlendirmeli critique koşusu yapılmadı).

# GÖREV 4 — Araç yetenekleri, görsel inceleme ve kalite kanıtı

**Sonraki kabul turu:** [20 — Son görsel kabul](20-final-visual-acceptance.md) ve [tam HTML galeri](previews/v2-overhaul/final-acceptance/index.html) bu ilk rapordan sonra yapılan düzeltmeleri ve 40 yeni çekimi içerir. Aşağıdaki ilk tur sayıları tarihseldir.

07.11.2026 · **Prototip kabulü; gerçek uygulamanın yeni entegrasyon/kimlik/API kabulü değildir.** [Görsel öneri](17-overhaul-design-proposal.md), [uygulama planı](18-overhaul-implementation-plan.md), [galeri](previews/v2-overhaul/README.md).

## Kurulu araçların gerçek durumu

### Impeccable

Yerel `.agents/skills/impeccable/SKILL.md` sürümü4.5.0, launcher'ın `--version` çıktısı4.0.0. Bunlar ayrı sürümlerdir; tek başına uyumsuzluk kanıtı sayılmadı. Dosyalar/skill talimatları okundu; kurulum veya güncelleme yapılmadı.

- `--help` ve `detect --help` çalıştı. `detect` yerel dosyada regex, HTML'de bağlı CSS dahil statik analiz destekliyor; `--json`, scope, viewport seçenekleri yardım çıktısında doğrulandı. URL/Puppeteer modu yardımda listeleniyor fakat bu mod bu çalışmada denenmedi.
- `help` ilk ağ kısıtlı denemede katalog alamadı; yalnız katalog okuması için izin bağlamında tekrar denendi ve25 workflow listelendi: adapt, animate, audit, bolder, clarify, colorize, craft, critique, delight, distill, document, extract, generate, harden, impeccable, init, layout, live, onboard, optimize, overdrive, polish, quieter, shape, typeset. Bunlar AI harness workflow'larıdır; her biri bağımsız otomatik tasarım motoru değildir.
- `concept-seed --scope surface --mode operate` komutu tanındı fakat `NO_PRODUCT_MD` ile durdu. Kökte PRODUCT.md bekliyor; gerçek proje otoritesi `docs/PRODUCT.md`. Yeni ikinci ürün belgesi oluşturulmadı. Kullanıcının kesin palet/font/referansı ve bu gerçek belgeyle yön manuel çözüldü; tohum seçimi tamamlandı denmedi.
- `shape`, `new-work`, `mode-operate`, `layout`, `audit` ve craft-floor referanslarının uygulanabilir tasarım/inceleme adımları kullanıldı. Tam `shape` koşusu brief'te durur; kullanıcı açıkça HTML/CSS prototip istediğinden önceden kararlaştırılmış kapsam tekrar soru turuna çevrilmedi.
- `critique` bağımsız iki alt ajan ve ayrı değerlendirme gerektiriyor. AGENTS.md §2.7 nedeniyle kullanıcı istemeden ajan başlatılmadı. Bu rapor manuel tek-bağlam değerlendirmesini ve ayrı mekanik kanıtı açıkça ayırır; tam resmî critique/audit puanı veya bağımsız uzman onayı uydurmaz.
- Mevcut ManagementLayout.tsx, Services.module.css ve Appointments.module.css üzerinde gerçek `detect --json` çalıştı: [çıktı](previews/v2-overhaul/evidence/incumbent-detect.json). Prototip HTML/CSS taraması da çalıştı: [çıktı](previews/v2-overhaul/evidence/prototype-detect.json). İkisinde0 birincil bulgu, estetik veya erişilebilirlik sertifikası değildir. Karşılaştırma sayfasında hook'un yakaladığı eksik ilk `img src` gerçek sorunu düzeltildi; ignore eklenmedi.

### Ponytail

Kurulu paket metadata'sı5.3.3; `ponytail` ve `ponytail-review` SKILL.md talimatları okundu. İncelenen package.json'da bir tasarım CLI `bin` girişi yok; paket farklı harness'lere talimat/plugin sağlar. Ayrı bir “Ponytail programı tasarımı analiz etti” denmez.

Uygulanan kontroller: dokunulan kaynak/çağıran kapsamı, mevcut component tekrar kullanımı, CSS/token sahipliği, gereksiz soyutlama ve state/permission sınırları. [Somut kaynak bulguları ve18 kavram eşleştirmesi](18-overhaul-implementation-plan.md#ponytail-ile-kaynak-mimarisi-değerlendirmesi) raporlandı. Ürün refaktörü yapılmadı. Prototip fixture/görünüm/controller ayrımında; production için ikinci React component ailesi oluşturulmadı.

## Gerçek tarayıcı kontrolleri

Mevcut Playwright1.63.0 ve kurulu Chrome kullanıldı; yeni dependency yok. [Makine yetenek kaydı](previews/v2-overhaul/tool-capabilities.json) ve gerçek engine sürümü [checks.json](previews/v2-overhaul/evidence/checks.json) içinde.

| Kontrol | Kanıt / sonuç |
| --- | --- |
| Envanter | Gerçek routes.ts modülünden27 somut ana uygulama yol örneği resolver ile eşleşti;50 mevcut kayıt/kaynak/rol/API eşleştirmesi manifestte. Public ve operatör route sahipleri ayrıca kaynakta okundu |
| Matris |9 görünüm ×normal/boş/loading/hata +6 yüzeyde0/1/20/uzun/çok kayıt;360/390/768/1024/1440/1920 px toplam396 kombinasyon başarılı |
| Geometri | Sayfada pozitif yatay taşma yok; yüzey/alan/satır/seçim/buton viewport sınırları;40px desktop ve44px mobil kontrol; kompakt buton yüzeyinin kendi hit kutusunda kalması; mobil44px hedefler; kırılmayan ücret/birim |
| Tipografi | Her kombinasyonda Onest ve Bricolage gerçek font-face yükleme durumu; screenshot font hazır olduktan ve iki animation frame sonra |
| Kontrast | Son genel matris turunda10.527 metin/zemin örneği; küçük metin≥4,5 ve büyük metin≥3 eşiği. Gerçek render'da hesaplanan renkler; tüm ürün/etkileşim/ekran okuyucu için WCAG sertifikası değil |
| Klavye/katman | Mobil drawer ve dialog viewport'u, Tab'ın arka uygulamaya kaçmaması, Escape ve odak geri dönüşü; form sıra/focus görünürlüğü; uzun label subgrid hizası; silme onayının ayrı düzeni |
| Etkileşim | Parola görünürlüğünde yükseklik sabit; yerel beş rezervasyon adımı; OTP gönderimi kapalıyken sahte oluşturma başarısı yok |
|16 ek kontrol | [extra-checks.json](previews/v2-overhaul/evidence/extra-checks.json):390/1440'da çok uzun hata/yardım metni action bar'a çarpmıyor; pasif hizmet yeni seçeneklerde yok;404 yerinde başka hizmet gösterilmiyor; rezervasyon seçimi/özet korunuyor; MFA/recovery geçişi iki yönde;10 önce/sonra resim çifti yükleniyor |
|108 son alan kontrolü | [control-checks.json](previews/v2-overhaul/evidence/control-checks.json): native temel selector `:where` düzeltmesinden sonra9 ekran ×2 durum ×6 genişlikte yükseklik, hata border/metin rengi ve e-posta/parola dış hizası. İç parola input border'ı0, dış kompozit tek border |
| Sunucu sınırı | Yalnız prototip, token ve iki font erişilebilir; environment/package yolları ve encode edilmiş traversal403. POST/API yok. Bu dar helper testi üretim güvenlik denetimi sayılmaz |
| İstekler | Prototipten API çağrısı0; yeni kimlik/MFA/OTP/ödeme/mesaj işlemi yok |

İlk matris396/10.941 örnekle geçti; görsel/semantik düzeltme grubundan sonra396/10.527 ile tekrar doğrulandı. Son kontrolde fark edilen composite parola çift border/hata özgüllüğü, mevcut üretim global yaklaşımına uygun düşük özgüllüklü `:where` ile düzeltildi ve108 dar alan senaryosuyla doğrulandı. Bunlar ölçüm örnekleridir;10.527 farklı UI bileşeni var anlamına gelmez. Daha önce geçen uygulama/DB testleri prototip için yeniden çalıştırılmadı.

## Görsel inceleme ve somut kararlar

Desktop ve mobil görüntüler birlikte iki sınırlı inceleme turunda değerlendirildi. İlk tur: Hizmetler1440, form1440, günlük390, giriş1440, rezervasyon390. Doğrulama turu: aynı genişlikte mevcut/yeni Hizmetler1280, mobil Hizmetler/günlük390, giriş1440. Native parola border düzeltmesi ayrıca dar DOM assertion'ıyla kontrol edildi; açık uçlu polish döngüsü yapılmadı.

- Kabuk, beyaz menünün rengini değiştirmekle kalmıyor: görev sırası, marka yeri, üst hesap alanı ve mobile menü girişi değişti.
- Hizmetlerde ad/durum/ücret ayrı taranıyor; küçük listeler anlamsız KPI/grafikle büyütülmedi.20 kayıt ve uzun değerler ölçüldü.
- Formda bilgi ve yayın/silme alanı ayrıldı. Hata geldiğinde action bar aşağı büyüyor; sabit yükseklik, negatif margin veya absolute hizalama kullanılmıyor.
- Mobil başlık yanında erişilebilir isimli kompakt ana işlem, iki sırada tarih/görünüm/çalışan ve dar zaman sütunu var; badge ile ayrıntı aynı sıraya sığıyor.
- Giriş fotoğraf/sol form kompozisyonunu tersine çeviren koyu marka/sağ form ailesi; mobile tek form. Parola ikonu alanın içinde ve email ile dış sınırları aynı.
- Koyu rezervasyonda renkli seçimler ve beş adım korunur. Pasif hizmet örneği rezervasyon seçiminden çıkarıldı; SMS kapalı durumu açık.

**Karar:** İlk görsel onay seti sunulabilir. Bu, bütün50 ekranın uygulanmasına veya erişilebilirlik/ürün entegrasyonuna onay değildir. Kullanıcı onayı sonrası yalnız Faz1 kabukla başlanmalı.

## Mevcut / önerilen görüntülerin kanıt sınırı

[Karşılaştırma](previews/v2-overhaul/comparison.html) aynı1280/1440 desktop ve390 mobile genişliklerini kullanır. Mevcut görüntüler önceki gerçek ASP.NET/PostgreSQL sentetik kabullerinden; yeni taslaklar bu görevde HTML/CSS ile render edildi. [Provenance](previews/v2-overhaul/before-provenance.json) kaynak dosya, SHA256, referans commit ve değişmeyen kaynak kapsamını taşır. Kullanıcı/işletme verisi toplanmadı; sentetik ad/tarih/adet farklılıkları veri doğruluğu veya performans kıyaslaması değildir.

## Yapılmayanlar / kalan risk

- `src/`, backend/API/DB/migration, environment, DESIGN.md ve çalışan uygulama ekranları değiştirilmedi. Uygulama imajı/deployment/restore/gerçek mesaj işlemi yapılmadı. Değişiklik yalnız `docs/` ve yerel kanıt araçlarıdır.
- Bu HTML bileşenleri gerçek React component ailesine bağlı değildir. Sonraki implementasyonda mevcut komponentler/hook/DTO'lar kullanılacak; fixture ve controller ürün paketine alınmayacak.
- Staff, operatör ve ilk set dışındaki sayfalar kaynak/plan kapsamında; görsel prototipleri henüz çizilmedi. Menü faz penceresi o ekranın tamamlandığı anlamına gelmez.
- Gerçek auth/CSRF/401/403/409/429, finansal hedef izolasyonu ve SMS/OTP kabulü bu prototiple kanıtlanmaz. Önceki kabulün kopya görüntüsü yeni kod entegrasyon kanıtı değildir.
- Chrome viewport/klavye/click ölçüldü. Firefox/WebKit/Safari, gerçek mobil cihaz/dokunma hareketi, ekran okuyucu, yüksek zoom ve üretim performans ölçümü yapılmadı.
- GitHub PR/merge/CI veya uygulama güncellemesi yapılmadı; kullanıcı bu aşamada yalnız prototip ve görsel onay istedi. Ön izleme sunucusu inceleme için localhost'ta açık; durdurma talimatı galeri README'sindedir.
