# Kalite Paketi 8 — WhatsApp hatırlatma ayarları

P2-06’nın WhatsApp ayarları bölümü. Ekran bağlantı durumunu, maskeli numarayı ve gerekli sonraki adımı ayrı bir kartta gösterir. Otomatik hatırlatma kartında sunucuda kayıtlı durum ve zamanlama ile kaydedilmemiş taslak birlikte görünür. Bağlantı kurulması hatırlatmayı kendiliğinden açmaz.

Müşteri izni koşulu ve etkinleştirme engelleri açık görünür. Mesaj başına üst tahmin, para birimi ve Meta hesabına ait ücret onayı Kaydet’in yanında. Şablon ve teknik hazırlık açıklamaları klavyeyle açılabilen yerleşik bir bölümde. Başarı ve hata mesajları ilgili işlemin yanında. Dar ekranda geçmiş kayıtlarının dört bilgisi iki sütunda okunur. Mevcut Button, Input, FormField ve ErrorMessage kullanılır.

## Görsel kanıt

[320 px](previews/v2-quality-package-8/320.png) · [390 px, tam içerik](previews/v2-quality-package-8/390.png) · [1440 px](previews/v2-quality-package-8/1440.png)

Her iki React üretim derlemesinde aynı sentetik bağlı ve etkin işletme kullanıldı. Başlangıç ölçüsü ana içerik üst kenarından “Otomatik hatırlatma” başlığına kadardır. Tam yükseklik ana içeriğin tamamıdır. Değerler CSS pikseli.

| Tarayıcı ve genişlik | Başlangıç önce → sonra | Tam yükseklik önce → sonra |
| --- | ---: | ---: |
| Chrome 320 | 549,84 → 420,47 | 2.936,13 → 2.285,02 |
| Chrome 390 | 524,25 → 363,88 | 2.663,20 → 2.049,88 |
| Chrome 768 | 412,92 → 303,73 | 2.216,59 → 1.734,63 |
| Chrome 1440 | 436,13 → 342,94 | 1.703,44 → 1.506,05 |
| Chrome gerçek %200 (712 CSS px) | 412,93 → 303,74 | 2.214,47 → 1.735,02 |
| Playwright WebKit 320 | 549,84 → 388,47 | 2.936,13 → 2.253,02 |
| Playwright WebKit 390 | 489,70 → 329,33 | 2.628,66 → 2.015,33 |

390 px’te başlık iki tarayıcıda **160,38 px** önce görünüyor. Taslak tahmini yaklaşık 170 px idi. Kapalı teknik bölümle aynı örnek sayfanın tam yüksekliği **613,33 px** azaldı. Ücret, onay ve kritik uyarılar görünür kaldı.

## Kontroller

- Typecheck, lint, üretim derlemesi ve WhatsApp ayarları, müşteri rezervasyonu ve yönetim navigasyonunda 85 hedefli frontend testi başarılı.
- İki derlemede 70 tarayıcı koşusu (50 Chrome, 20 WebKit). Bağlı/etkin, bağlı/kapalı, bağlı olmayan ve uygunluk engelli, gecikmeli yükleme ve API hatası ölçüldü. Yatay taşma saptanmadı. Chrome’da en yüksek CLS her iki derlemede **0,000315**. WebKit, LayoutShift ölçümü sağlamadı.
- Yedi ek tarayıcı akışında taslak, zorunlu ücret onayı, başarılı kayıt sonrası sunucudan okuma, 409 kaydetme hatası ve taslak koruması, bağlantıyı koruyarak kapatma, geçmiş sayfalaması ve klavyeyle açılan ayrıntıların görünür odağı doğrulandı. Uygulama istekleri tarayıcıdaki sentetik API ile karşılandı.
- Impeccable kaynak taraması bulgu üretmedi; ekran görüntülerinde kart ayrımı, boşluklar, başlık hiyerarşisi ve mobil yerleşim incelendi. Ponytail incelemesinde bileşenlerin yeniden kullanımı ve mevcut istek gövdesi doğrulandı.
- CI seçimi üç frontend regresyon dosyasını kapsar. Saat alanları ve Hizmetler/Pagination WebKit koşulları bu diff için atlanır; yukarıdaki WhatsApp WebKit kanıtı yerel tarayıcıdan gelir.

Yerel 8080 API smoke, fiziksel iPhone Safari ve ekran okuyucu kabulü açık. Gönderim, Meta bağlantı penceresi ve kota uygulamasına yönelik yeni uçtan uca çalışma yapılmadı. Backend, veritabanı, izin/kota kuralları ve rezervasyon bağımlılıkları bu diff’in dışındadır. Testte gerçek mesaj, ücret veya dış sağlayıcı işlemi oluşmadı. Mevcut PostCSS ve paket boyutu uyarıları sürüyor.
