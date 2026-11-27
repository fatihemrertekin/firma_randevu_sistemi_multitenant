# Faz 1 — Global App Shell

07.11.2026 · Kullanıcı genel görsel yönü onayladı; prototip rötuşlarından sonra yalnız uygulama kabuğuna uygulama yetkisi verdi. **Faz 2 için ayrıca onay gerekir.**

[Gerçek uygulama eski/yeni galerisi](previews/global-shell/index.html) · [masaüstü panosu](previews/global-shell/desktop-board.png) · [mobil panosu](previews/global-shell/mobile-board.png) · [güncellenen prototipler](previews/v2-overhaul/final-acceptance/index.html).

## Onay ve kapsam

Amaç, mevcut yetkili yönetim ekranlarının ortak çerçevesini onaylı bordo/açık görsel dile taşımaktır. Ana işlem mevcut ekranlar arasında güvenli gezinmedir. Bilgi sırası marka/navigasyon, hesap barı, mevcut sayfa içeriğidir. Mobilde 900 px altında yerleşik modal drawer ve tek içerik kolonu kullanılır. Yeni API yoktur; hesap, onaylanmış işletme adı, çıkış ve içeriklerin mevcut API bağlantıları korunur. Loading/hata/boş durumlar sayfa bileşenlerinde kalır; kabuk gerçek yükleme kilidini, kirli form ve yetkisizlik davranışını korur.

**Uygulanan:** koyu bordo sidebar, kompakt topbar, sınırlı ve ortalanmış içerik container'ı, görev grupları, aktif menü, desktop daraltma, responsive navigasyon, mobil drawer ve hesap/çıkış alanları.

**Uygulama kapsamı dışında:** hizmet/randevu sayfalarının tam redesign'ı, giriş/MFA kompozisyonu, müşteri rezervasyonu redesign'ı, dashboard, CRM, yeni takvim modu, yeni kullanıcı akışı. Giriş/MFA ve rezervasyonun onaylı yeni dili yalnız prototipte bulunur. Backend, DTO/route, rol/yetki kuralı, MFA mantığı, migration, veri modeli, gerçek environment/secret ve production değişmedi.

## Önce tamamlanan prototip rötuşları

- Hizmet listesi: ücret sağa hizalı, süre/ücret/durum/işlem kolonları daha belirgin; düzenleme SM ikincil buton. Masaüstü satır yaklaşık 57 px; mobilde dış işlem hedefi 44 px korunur.
- Hizmet formu: ana alan üst sınırı 42rem, yan alan 22rem; dar ekranda tek kolon. Bu ölçüler yalnız prototip token'larıdır.
- Günlük görünüm: kısa çalışan başlıkları, daha az satır padding'i; masaüstünde durum/işlem metnin yanında, mobilde okunur tek kolon düzeni.
- Mobil randevu ve rezervasyon: ikincil seçim özeti native `details/summary` ile isteğe bağlı açılır. Masaüstü varsayılanı açıktır. Tab/Enter ve görünür odak ayrıca doğrulandı. Randevu tarihi ve gerekli form alanları gizlenmedi.
- Yeni kontrol yükseklikleri icat edilmedi: input/select40/44 px, buton yüzeyleri mevcut XS/SM/MD/LG token'ları, mobil dış hedef44 px, kart köşeleri/boşluklar ortak değişkenlerden gelir. Prototip katmanı üretim sayfalarına kopyalanmadı.

Prototip doğrulaması396 görünüm/durum,108 native kontrol ve20 ek kontrolden geçti; kontrast matrisinde10.560 metin örneği ölçüldü. [Ana rapor](previews/v2-overhaul/evidence/checks.json), [kontroller](previews/v2-overhaul/evidence/control-checks.json), [ek etkileşimler](previews/v2-overhaul/evidence/extra-checks.json). Güncel galeri40 karşılaştırma görüntüsünü içerir; bunlar gerçek API entegrasyonu kanıtı değildir.

## Dosya ve mimari sınırı

| Dosya | Değişiklik |
| --- | --- |
| [ManagementLayout.tsx](../../src/Web/src/app/ManagementLayout.tsx) | Mevcut bileşende yeni kabuk, tek navigasyon JSX'i, role göre aynı ekranlar, native modal wrapper ve responsive geçiş. |
| [ManagementLayout.module.css](../../src/Web/src/app/ManagementLayout.module.css) | Bordo ray, 64 px topbar, içerik container'ı, drawer, aktif/hover/focus ve dar menü. Sayfa içi form/listelerin CSS'i değiştirilmedi. |
| [tokens.css](../../src/Web/src/styles/tokens.css) | Yalnız management kapsamındaki ölçü/alias değerleri:15rem/4,5rem ray,4rem topbar,80rem içerik sınırı, mevcut nav renkleri. |
| [ManagementLayout.test.tsx](../../src/Web/src/app/ManagementLayout.test.tsx), [URLNavigation.test.tsx](../../src/Web/src/app/URLNavigation.test.tsx) | Onaylı menü grupları ve native drawer kapanış/kaydırma beklentileri; mevcut güvenlik, taslak ve oturum testleri korunur. |
| [global-shell.cjs](../../tests/Web.E2E/global-shell.cjs), [global-shell-quality.cjs](../../tests/Web.E2E/global-shell-quality.cjs) | Yalnız ayrı sentetik8097 ortamında gerçek API/navigasyon/yetki ve geometri/kontrast/görsel kabulü. Ana Owner veya production'a bağlanmaz. |
| [DESIGN.md](../../DESIGN.md) ve [.github/test-plan.json](../../.github/test-plan.json) | Uygulanan kabuk kararı ve diff'e göre seçilmiş ilgili testler. |

Ponytail incelemesi: yeni framework, bağımlılık, genel UI katmanı veya kopya layout yok. Navigasyon aynı JSX'ten desktop aside veya mobile dialog içinde üretilir; gizli ikinci link ağacı yoktur. Native dialog arka planı inert yapar, Escape ve modal odak davranışını tarayıcı yönetir; ayrı focus-trap kütüphanesi eklenmedi. Chrome'un araç çubuğuna Tab geçişi, arka plan sayfa kontrollerine odak kaçması olarak raporlanmadı; programatik arka plan odak denemesi ayrıca engellendi. Breakpoint değişince dialog ve body kaydırma kilidi temizlenir.

Owner/Staff karar ifadesi ve mevcut endpoint çağrıları değişmedi. Kirli formda gezinme/çıkış onayı, pending istekte bağlantı kilidi, oturum bitişi, parola alanlarının temizlenmesi ve CSRF korunur. Gizlenen menü sunucu yetkisi yerine geçmez; gerçek Staff403 ve guest401 ayrıca test edildi.

## Gerçek uygulama kabulü

Eski ve yeni uygulama aynı mevcut backend/şema ile ayrı, boş ve sentetik PostgreSQL kurulumunda çalıştırıldı. Her taraf kendi test Owner/MFA/Staff ve dört hizmet kaydını oluşturdu; API yanıtları taklit edilmedi. Mevcut şema SQL'i boş test DB'sine uygulandı; yeni migration üretilmedi. IdentityEmail Local modunda gerçek SMS/e-posta gönderimi yoktu.

| Kontrol | Sonuç / kanıt |
| --- | --- |
| Frontend typecheck/lint/build | Geçti; normal kullanıcı1654 ile yerel inceleme imajı üretildi. |
|8 ilgili web test dosyası |119 test geçti: ManagementLayout, URLNavigation, App, AuthReadiness, SubscriptionNotice, BusinessProfile, Services, Foundation. |
| Ortak React foundation |6 genişlik ve60 buton kontrast durumu; geometri/klavye/modal/drawer geçti. |
| Eski/yeni gerçek API kabulü | Her tarafta4 ekran ×6 genişlik =24 durum, ayrıca3 mobile drawer çekimi; toplam54 PNG. [Eski rapor](previews/global-shell/before/report.json), [yeni rapor](previews/global-shell/after/report.json). |
| Genişlikler |360,390,768,1024,1440,1920 px; yatay taşma ve ana içerikten kaçan input/select/button/form yok. |
| Navigasyon/yetki |10 Owner yolu ve tek aktif menü, Staff yalnız hesap ekranı, üç doğrudan yasak adres, gerçek403/401, MFA challenge/verify, logout oturum iptali, F5/query korunması, dar menü/Escape geçti. |
| Mobil drawer |3 genişlik; gerçek `:modal`, body scroll lock, klavye, inert arka plan, Escape/odak dönüşü; aynı aktif sayfaya tıklama ve mobile→desktop temizliği geçti. |
| Kabuk kalite kontrolü |6 genişlikte ikonlar tek sol kenarda, mobil hesap bağlantısı yalnız mobilde;102 metin kontrast çifti, en düşük7,28:1. [quality.json](previews/global-shell/quality.json). |
| Görsel galeri |6 genişlik filtresi,54 gömülü görüntü, doğal boyut/büyütme/Escape odak dönüşü ve iki PNG pano doğrulandı. |

Impeccable'ın kurulu layout/adapt/polish/audit rehberleri ve gerçek dosyalarda `detect --json --scope layout` kullanıldı; son deterministik tarama bulgu vermedi. İlk gerçek görsel turda genel `a[data-navigation]` kuralının sidebar hizasını ve mobil hesap bağlantısının desktop görünürlüğünü etkilediği görüldü; düzeltmeler kabuk CSS'inde yapılıp gerçek görüntü/kabul tekrarlandı. Son görsel turda bu kusurlar kapandı. **DEGRADED: single-context:** kullanıcı istemeden ek ajan açmama kuralı nedeniyle iki bağımsız ajanlı critique yapılmadı; otomatik estetik/mimari puan iddia edilmez. Kontrast örnekleri tam WCAG sertifikası veya Safari/gerçek cihaz kabulü değildir.

## GitHub ve yerel teslim kapısı

PR'ın son head CI'ı ve birleşme main CI'ı başarılı olmadan yerel ana imaj güncellenmez. Nihai PR/head/main/CI, sabit kaynak eşitliği, yerel yedek/veri/anahtar/ayar koruması ve8080 sağlık/tarayıcı kapanışı `.local/global-app-shell/delivery.json` içindedir. **Bu dosya başarılı kapanış kaydı taşımadan GitHub/main8080 teslimi tamamlanmış sayılmaz.** Gerçek uygulamanın54 sentetik çekimi main'deki gerçek kullanıcı verisine erişim kanıtı değildir; main tarayıcı kontrolü anonimdir.

Production deployment yoktur. Backend/DB/kimlik mantığı değişmediği için tüm sunucu suite'i çalıştırılmadı; ilgili frontend, gerçek sentetik erişim ve mevcut CI kapıları korundu. Sonraki tek ürün işi **Faz 2 kapsamı için kullanıcı onayıdır**; bu teslim Faz 2'yi başlatmaz.
