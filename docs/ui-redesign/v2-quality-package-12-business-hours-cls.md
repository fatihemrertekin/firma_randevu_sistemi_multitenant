# Kalite Paketi 12 — İşletme saatleri yükleme CLS

İşletme saatleri ilk yanıta kadar mevcut yedi günlük saat iskeletini kullanır. İskelet mevcut satır ve kontrol ölçülerini izler, etkileşimli alan içermez ve ekran okuyuculara yükleme durumu ayrı duyurulur. Kaydetme alanı ve uygunluk açıklaması, form sonucu gelmeden önce çizilmez.

Sayfa açıklamasından “Haftalık” kaldırıldı. Haftalık kapsam bölüm başlığı ve kaydetme açıklamasında görünür. 390 px’te sayfa açıklaması Onest öncesi ve sonrasında tek satır ve 25,59 px kaldı. Yerel Onest dosyası ile ortak font yükleme ayarları değişmedi.

## Görseller

[320 px](previews/v2-quality-package-12/320.png) · [390 px](previews/v2-quality-package-12/390.png) · [768 px](previews/v2-quality-package-12/768.png) · [1440 px](previews/v2-quality-package-12/1440.png)

Önce ve sonra panoları sentetik saat verisini kullanan React üretim derlemelerinden alındı. Her panoda ilk istek beklerken ve sonuç yüklendikten sonra aynı genişlik gösterilir.

## Eş koşullu CLS ölçümleri

Chrome 157, 900 px yükseklik, ayrı sayfa yüklemeleri. API gecikmesi 650 ms, Onest dosyası gecikmesi 320 ms. Her satırdaki önce ve sonra derlemeleri aynı gecikme ve sentetik yanıtla çalıştı. 390 px’te her ana senaryo üç kez iki sırada karşılaştırıldı.

| Genişlik | Yalnız form gecikmesi | Form ve Onest gecikmesi | Yalnız Onest gecikmesi |
| --- | --- | --- | --- |
| 320 px | 0,097014 → 0,000000 | 0,097714 → 0,000770 | 0,098294 → 0,001280 |
| 390 px | 0,080308 → 0,000000 | 0,101291 → 0,014341 | 0,120110 → 0,014341 |
| 768 px | 0,075263 → 0,000000 | 0,075772 → 0,000242 | 0,076172 → 0,000741 |
| 1440 px | 0,038698 → 0,001592 | 0,039507 → 0,002111 | 0,041885 → 0,002323 |
| Chrome %200 (712 CSS px) | 0,052351 → 0,000000 | 0,053603 → 0,000586 | 0,053176 → 0,000765 |

390 px’te kalan 0,014341, Onest gelince kartın içindeki saat dilimi açıklamasının sarılmasına ait. İlk yanıt geldiğinde mevcut açık günlerin başlangıcı ve yüksekliği iskeletle 1 CSS px içinde eşleşti. Alt eylemlerin veriyle yer değiştirmesi ortadan kalktı. Yeni derlemedeki bütün Chrome ölçümleri 0,05 altında. 390 px’te her gün açık, ilk kurulum ve 503 durumlarında maksimum 0,014341.

## Kabul

- Typecheck, lint, build ve 80 hedefli frontend testi başarılı. Yeni test, ilk istekte haftanın yedi satırının etkileşimsiz görünmesini ve başarıdan sonra gerçek formun açılmasını doğrular.
- 48 Chrome ve 30 yerel WebKit ölçüm koşusu yapıldı. Dört genişlikte ve gerçek Chrome %200 yakınlaştırmada yatay taşma görülmedi. 9 tarayıcı akışında klavye odağı, kapalı günün açılması, ters saat aralığının reddi, geçerli haftalık gönderim, kayıt geri bildirimi ve yardım alanı doğrulandı. Gönderimler sentetik yanıtlara yapıldı.
- WebKit geometri ve klavye kontrolleri geçti. Yerel Windows WebKit, native saat alanını metin olarak raporluyor ve LayoutShift verisi sunmuyor. Native saat alanı kapısı GitHub Actions Linux WebKit üzerinde ayrıca tetiklenir. Yerel Hizmetler ve Pagination WebKit paketi 10 senaryoda geçti.
- Impeccable yerleşim taraması bulgu üretmedi. Mobil ve masaüstü görüntüleri, açık gün satırları ve etkileşim sırası incelendi. Ponytail incelemesinde mevcut iskelet ve CSS tokenları yeniden kullanıldı. Ortak düzenleyicinin personel çağrıları kontrol edildi.
- Gerçek yerel API, fiziksel iPhone Safari ve ekran okuyucu kabulü açık. PostCSS ve bundle boyutu uyarıları sürüyor.
