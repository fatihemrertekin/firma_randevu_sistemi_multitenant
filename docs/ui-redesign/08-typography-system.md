# Firma Randevu V2 — Tipografi sistemi

Tarih: 06.11.2026. **Font aileleri kullanıcı kararıdır.** Bu belge hedef UI sistemini ve font kanıtını tarif eder; mevcut frontend'in fontları değiştirilmedi. Genel kararlar [07](07-final-design-decisions.md), sayısal tokenlar [09](09-design-tokens.md).

## 1. Aileler ve görevleri

**Bricolage Grotesque:** 600 bölüm, 700 sayfa, 800 yalnız gelecek landing/hero için. Kısa başlık/marka vurgusu; tablo, düğme, alan etiketi, OTP ve uzun açıklamada kullanılmaz. Optik ölçü otomatik, genişlik normal 100; daraltarak taşma saklanmaz.

**Onest:** 400 gövde/veri; 500 label/nav; 600 buton/kart başlığı/seçili nav; 700 gerçek metrik/özellikle önemli veri. Randevu saati, fiyat, tablo ve hata dahil yoğun UI bu ailede. İtalik/100–300/900 ağırlıkları mevcut ekranların ihtiyacı değildir.

## 2. Kaynak, lisans ve gerçek font doğrulaması

Birincil kaynaklar: [Bricolage metadata](https://github.com/google/fonts/blob/main/ofl/bricolagegrotesque/METADATA.pb), [Onest metadata](https://github.com/google/fonts/blob/main/ofl/onest/METADATA.pb); [Bricolage OFL](https://github.com/google/fonts/blob/main/ofl/bricolagegrotesque/OFL.txt), [Onest OFL](https://github.com/google/fonts/blob/main/ofl/onest/OFL.txt). İki aile SIL Open Font License 1.1 altındadır. Yazılımla birlikte dağıtım ve ticari üründe gömme izinlidir; font tek başına satılmaz, fontla birlikte telif/lisans korunur. Değiştirilmiş türev varsa saklı font adı hükümleri uygulanır; font lisansı ürün kodunun lisansını değiştirmez. Kaynak lisans metinleri taslak paketinde aynen korunmuştur. Bu paragraf font dağıtım koşullarının özetidir.

İndirilen gerçek TTF dosyalarının `cmap` tablolarında `ÇĞİÖŞÜçğıöşü₺` kontrol edildi: **iki ailede eksik karakter yok**. OpenType GSUB/GPOS feature kayıtlarında `tnum` iki ailede de bulundu. Yalnız “latin-ext” etiketine bakılarak Türkçe desteği varsayılmadı. Browser proof'ta ayrıca `İşletme Çalışanları`, `Iğdır Şubesi`, `₺1.234,50`, uzun Türkçe sözcükler, 09.00/11.11/18.30 satırları gösterilir.

| Dosya (yalnız taslak) | Boyut | SHA-256 |
| --- | --- | --- |
| [BricolageGrotesque-variable.ttf](previews/fonts/BricolageGrotesque-variable.ttf) | 408.496 bayt | `413e7357809ddd12fd80a96a8a396de0e401638d4acd3cb3e37532f0472ac682` |
| [Onest-variable.ttf](previews/fonts/Onest-variable.ttf) | 193.056 bayt | `966c5c29b4755da84b6854d5c21dd4eaa2420225d0e9874de602de176d4a9f31` |

Kaynak URL/tarih/hash/glif/tnum sonucu [font-provenance.json](previews/fonts/font-provenance.json) içindedir. Değişken fontların axis sınırları metadata'da Bricolage wght200–800/opsz12–96/wdth75–100, Onest wght100–900'dür. Bunlar kullanım ölçeği değildir; UI yukarıdaki dar ağırlık kümesini kullanır.

## 3. Responsive ölçek

Değerler 16px root'ta örneklendirilir; uygulamada rem ve kullanıcı metin ölçeği korunur. 320/390 → mobil, 768 → tablet, 1280 → desktop; grid dönüşümü ayrıca kullanılabilir container genişliğine bağlıdır.

| Token / kullanım | Font/ağırlık | Mobil | Tablet | Desktop | Line-height | Letter-spacing |
| --- | --- | --- | --- | --- | --- | --- |
| `--type-hero` (gelecek konsepti) | Bricolage800 | 2.25rem/36px | 3rem/48px | 4rem/64px | 1.06 | -.025em |
| `--type-page` | Bricolage700 | 1.75rem/28px | 1.875rem/30px | 2rem/32px | 1.15 | -.02em |
| `--type-section` | Bricolage600 | 1.25rem/20px | 1.375rem/22px | 1.5rem/24px | 1.25 | -.01em |
| `--type-card` | Onest600 | 1rem/16px | 1rem | 1.125rem/18px | 1.35 | 0 |
| `--type-body` | Onest400 | 1rem/16px | 1rem | 1rem | 1.5 | 0 |
| `--type-nav` | Onest500/600 | .875rem/14px | .875rem | .875rem | 1.45 | 0 |
| `--type-button` | Onest600 | .9375rem/15px | .875rem/14px | .875rem | 1.4 | 0 |
| `--type-label` | Onest500/600 | .875rem/14px | .875rem | .875rem | 1.45 | 0 |
| `--type-input` | Onest400 | 1rem/16px | 1rem | 1rem | 1.5 | 0 |
| `--type-table` | Onest400/500 | .875rem/14px | .875rem | .875rem | 1.5 | 0 |
| `--type-kpi` (yalnız gerçek veri) | Onest700 | 1.75rem/28px | 2rem/32px | 2.25rem/36px | 1.15 | -.01em |
| `--type-helper` | Onest400 | .875rem/14px | .8125rem/13px | .8125rem | 1.5 | 0 |
| `--type-wordmark` | Bricolage700 | 1.5rem | 1.625rem | 1.75rem | 1.15 | -.02em |

Yoğun tablodaki metin font küçülterek sığdırılmaz; mobil satır yeniden düzenlenir. Kritik hata/iptal son anı/OTP açıklaması en az 14px; 12px yalnız dekoratif/önemsiz meta etiketi olabilir, bu pakette zorunlu bilgi değildir. Başlık büyük harfe zorlanmaz; Türkçe `i/İ/ı/I` dönüşümü CSS uppercase ile marka kuralına dönüştürülmez.

## 4. Sayılar, kırılma ve akış

- Saat/fiyat/sayaç/tablo sayı hücresinde `font-variant-numeric: tabular-nums lining-nums`; sayı sütunları sağa, metin sola. Kaynak para değerinin string/decimal sözleşmesi korunur; tipografi para hesaplamaz.
- `min-width:0`, normal whitespace ve `overflow-wrap:anywhere` uzun özel ad/ID/e-postada; sır/teknik kod ayrı seçilebilir alan. Görev başlığı satıra kırılır; normal içerikte line-clamp/ellipsis ile kritik bilgi saklanmaz.
- Menüde uzun etiket iki satır olabilir, yükseklik en az44px; buton etiketi gerekiyorsa sarılır, ok/ikon metni daraltmaz. Hizmetin adı satıra kırılabilir; ücret/süre kendi etiketli satırında kalır.
- Başlık/label/body'nin satır yüksekliği otomatik içerik büyümesini taşır; sabit kart yüksekliğiyle Türkçe çeviri kesilmez. Sır kutusu yatay sayfa taşması yaratmaz.

## 5. Yerel servis ve performans planı

Bu taslak paketi iki özgün variable TTF'yi **yalnız docs altında** barındırır; toplam601.552 bayt. Bunlar production boyut hedefi değildir. Galeri çevrimdışı çalışır, font CDN isteği yapmaz; `font-display:swap`, Bricolage600–800 ve Onest400–700 CSS aralıkları kullanılır. Dosyalar özgün geniş axis aralıklarını hâlâ içerir; dar CSS aralığı dosyanın küçüldüğü iddiası değildir.

Yetkili uygulama işinde: iki aile için yerel WOFF2 seç/üret; Türkçe/Latin ve gerekli noktalama/₺ korunarak gerekli ağırlık aralıklarıyla paketle. Tek variable dosya başına aralık veya ölçüm daha küçükse gereken statik ağırlıklar; aynı aile için hem tam variable hem statik kopyalar yüklenmez. Onest400–700, Bricolage600–700 ilk mevcut ekranlar için yeterlidir; 800 hero aile dosyası gelecekte landing yokken sırf konsept nedeniyle yüklenmez.

`@font-face` hedef sözleşmesi (doküman örneği, ürün CSS'i değildir):

```css
@font-face {
  font-family: 'Onest';
  src: url('/fonts/onest-ui-tr.woff2') format('woff2');
  font-style: normal;
  font-weight: 400 700;
  font-display: swap;
}
@font-face {
  font-family: 'Bricolage Grotesque';
  src: url('/fonts/bricolage-heading-tr.woff2') format('woff2');
  font-style: normal;
  font-weight: 600 700;
  font-display: swap;
}
```

Fallback: Onest → system-ui → Segoe UI → sans-serif; Bricolage → Onest → system-ui → sans-serif. `font-synthesis:none`, `font-optical-sizing:auto`; gerçek dosya/ağırlık yüklenmeden sahte bold üretme. Vite asset hash/cache sözleşmesi ve mevcut CSP `font-src 'self'` korunur; yeni external font kaynağı gerekmez.

Önce kritik ilk ekranın font isteği/byte/CLS/LCP'si ölçülür. Preload başlangıçta yalnız gerçekten kullanılan Onest WOFF2; Bricolage başlık ilk görünümdeyse ve ölçüm gerektiriyorsa ikinci preload. CSP için font kaynağı gevşetilmez. Size-adjust/ascent/descent metrikleri gerçek WOFF2/fallback karşılaştırılmadan tahmini yazılmaz. Font engellenmiş/offline durumda formlar çalışır; input width, menü sarılması ve button boyu test edilir.

## 6. Tipografi kabulü

Gerçek font dosyalarında Türkçe glif ve tnum kanıtı mevcut; taslak tarayıcı render'ı ayrı kanıttır. Production font dosyası seçilince hash/glif/tnum kontrolü tekrarlanır. Dört genişlik + 200% zoom, fallback/no-font, uzun başlık/alan etiketi, 13/14px helper kontrastı; satır/alan clipping yok. Fontların doğru yüklendiği CSS family adıyla sınırlı doğrulanmaz: dosya isteği, FontFaceSet durumu ve görsel örnek incelenir.
