# Kalite Paketi 9 — Yönetim başlıkları ve randevu araç çubuğu

## A · PageHeader tutarlılığı

İşletme bilgileri, İşletme saatleri, Rezervasyon ayarları ve WhatsApp hatırlatmaları mevcut PageHeader bileşenini kullanır. Dört başlık dar alanda 28 px ve 1440 px’te 32 px. Bricolage Grotesque başlık, Onest açıklama ve 8 px başlık–açıklama aralığı ortak V2’den gelir. Uzun Türkçe başlık ve açıklama dar alanda sarılır. Kabuğun mevcut tek h1, rota odağı ve menüden ana içeriğe geçişi korunur.

## B · Günlük ve haftalık randevu araç çubuğu

Geniş ekran ve hassas işaretçiyle ok, Bugün/Bu hafta, görünüm bağlantıları, tarih ve çalışan alanı 40 px. Kontrol kenarları aynı satıra hizalanır. Dar görünüm ve %200 yakınlaştırma 44 px hedefleri ve mevcut satır düzenini korur. 320 px’te “Yeni hizmet” açıklamanın altında, 390 px’te başlık yanında. Filtre, gün/hafta okları, görünüm değişimi ve görünür klavye odağı test edildi.

## Görsel ve teknik kabul

[320 px](previews/v2-quality-package-9/320.png) · [390 px](previews/v2-quality-package-9/390.png) · [1440 px](previews/v2-quality-package-9/1440.png)

Önce ve sonra aynı sentetik API yanıtlarıyla iki React üretim derlemesinden. Chrome 320, 390, 768, 1440 px ve tarayıcı ayarından gerçek %200. Playwright WebKit 26.6 mobil 320 ve 390 px. 154 önce/sonra tarayıcı koşusu (126 Chrome ve 28 WebKit) ve 7 etkileşim akışı tamamlandı. Yükleme ve HTTP 503, görünür odak, etkin görünüm ve çalışan filtresinin korunması doğrulandı. Gözlenen yatay taşma yok. Hizmetler ekranının yükleme sonrası 320/390/1440 px görselleri piksel düzeyinde aynı.

1440 px’te iki araç çubuğunun 13 kontrolü 40 px ve aynı üst çizgide. Önce üst kenarlar arasındaki fark 4 px, sonra 0. Dar ve %200 görünümde araç kontrollerinin önce/sonra konumu ve boyutu 1 CSS px içinde eşleşti. Ölçülen başlık aralığı 8 px. Dört ekranın açıklamaları geniş ekranda ortak 16 px gövde ölçeğine geçti.

### CLS

Tek koşulu mutlak 0,10 ve önceki değere göre +0,012 tanı eşiği üç örneği işaretledi. Geometri ve etkileşim kontrolleri geçti.

| Senaryo | Chrome CLS önce → sonra | İnceleme |
| --- | ---: | --- |
| 768 px günlük ajanda | 0,244385 → 0,244583 | Mevcut yükleme geçişi iki derlemede aynı 0,242372 CLS katkısına sahip. Dar araç çubuğunun geometrisi korundu. |
| 390 px İşletme saatleri, gecikmeli | 0,100006 → 0,101904 | Saat formunun yüklenmesi iki derlemede de 0,080308. Yazı tipi sonrası açıklamanın sarılması ve alt içerik kaymaları toplamı etkiliyor. |
| 320 px Hizmetler | 0,001094 → 0,028762 | Tek koşudaki fark yazı tipi ve liste araç satırının değişken ilk çiziminden. Ayrı tekrar koşularında aynı 0,028762 iki derlemede de görüldü. |
| Haftalık ajanda, en yüksek | 0,001963 → 0,001482 | Ölçülen koşul setinin en yüksek değeri. |

İşletme saatleri ve günlük ajandanın yükleme CLS’si açık takip maddesi. WebKit LayoutShift verisi sağlamadı.

Typecheck, lint, üretim derlemesi ve **210 frontend testi** başarılı. Docker Desktop üzerindeki Testcontainers PostgreSQL ile **76 sunucu testi** başarılı. Sunucu sınıfları günlük/haftalık randevu, işletme bilgileri/saatleri, rezervasyon ayarları ve WhatsApp hatırlatmalarını kapsar. WhatsApp sağlayıcısı sentetiktir. Impeccable kaynak ve görüntü incelemesi, Ponytail ile iki dosyalık uygulama kapsamı ve çağıran incelemesi yapıldı.

Uygulamanın yerel 8080 uçtan uca çalışması, fiziksel iPhone Safari ve ekran okuyucu kabulü açık. Yerel PostCSS ve paket boyutu uyarıları devam ediyor.
