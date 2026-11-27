# Faz 3 — Randevu yönetimi

Durum: done (yerel implementasyon ve kabul); kullanıcı görsel yönü onayladı, son kabul ve PR/CI teslimatını yetkilendirdi. Başlangıç main `e7224fdba10fd52513413e32105c4f1699929e1e`, çalışma ağacı temiz; dal `codex/v2-appointments-redesign`. Kullanıcı onaylı V2 günlük/haftalık/yeni randevu prototiplerinin gerçek uygulamaya entegrasyonuna izin verdi. Son kullanıcı talebi yalnız Faz3 commit/push/main hedefli PR ve uzak CI doğrulamasını yetkilendirir. Merge/main güncellemesi ve production deployment yetkisi yoktur.

## Kaynak ve gerçek davranış

Kaynaklar: `src/Web/src/features/appointments/` içindeki Appointments, WeeklyAppointments, AppointmentEditor, AppointmentRecord, AppointmentChoices, AppointmentReminder ve AppointmentExport. Route kaynağı `src/Web/src/app/routes.ts`; Owner gate `ManagementLayout.tsx`, backend `src/Server/Features/Scheduling/AppointmentEndpoints.cs` grubunda RequireAuthorization(Owner). Staff bu yönetim ekranlarına erişmez. İş kuralları, API yardımcıları ve rol ifadeleri değiştirilmeyecek.

Onaylı baseline: `docs/ui-redesign/previews/v2-overhaul/index.html?screen=day|week|appointment-new` ve final-acceptance/after çekimleri. Faz1 kabuğu ve Faz2 ortak kontroller/Pagination V2 korunur. Mevcut ortak Badge veya genel Modal bileşeni yoktur; status göstergesi aynı semantik tokenlar ve native dialog yaklaşımıyla yerel tekrar halinde merkezileştirilecektir. Desteklenmeyen bir araç/komponent varmış gibi kullanılmaz.

Gerçek haftalık API `/api/appointments/week?date&staffMemberId&page&pageSize` yalnız seçili günün kayıtları ve7 günün sayısını verir. Tam7gün zaman çizelgesi/drag-drop yoktur. Durum veya metin araması sorgu sözleşmesinde yoktur; filtre eklenmez. Düzenleme yalnız `/:id/tasi` üzerinden çalışan/zaman taşımadır; hizmet/müşteri genel edit'i eklenmez. Liste DTO'su müşteri telefonu/fiyat içermez; yalnız detay DTO'sunda gösterilir. Süre listede backend başlangıç/bitiş farkından okunur, uygunluk yeniden tanımlanmaz.

## Ekran briefleri

- Günlük: amacı çalışanların seçili gün işini taramak; ana işlem Yeni randevu/Ayrıntılar. Sıra başlık/araçlar, tarih–görünüm–çalışan, çalışan grupları, gerçek sayfalama. Mobilde tarih/filtre bölünür ve satırın ana bilgileri öne çıkar. GET appointments, staff ve subscription/access; loading/empty/error/429 korunur.
- Haftalık: amaç hafta içinden gün seçmek; ana işlem gün seçimi ve ayrıntı. Aynı araçlar, satır ve durum bileşeni kullanılır; onaylı prototipteki gibi saat sıralı tek listede çalışan bilgisi görünür.7 tarih gerçek günlük adetleriyle gösterilir. Mobilde7 gün44px hedeflerle bölünür. GET appointments/week; eksik/veri hatasında sıfır adet uydurulmaz.
- Yeni/taşıma: amaç backend'in uygun bulduğu saati seçerek kayıt/taşımayı tamamlamak. Hizmet→çalışan→tarih/slot→iletişim; kontrollü form ve gerçek seçim özeti. Mobil özet altta açılabilir. GET availability/move-availability ve mevcut POST create/move; pending/uncertain idempotency, dirty, sürüm ve alan hataları korunur.
- Detay/işlemler: amaç snapshot/iletişim ve yetkili durum işlemlerini görmek. Net başlık, bilgiler, uygun eylemler ve mevcut hatırlatma kontrolü. Mobil tek kolon, durum onayı viewport içinde native dialog. GET appointment/reminder, POST confirm/cancel/complete/no-show ve reminder tercihi; backend son otoritedir. Prototipte ayrı tam detay/taşıma sayfası yoktur; onaylı form/yüzey dili uyarlanır, aynı baseline varmış gibi raporlanmaz.

## Bağımlılık, kapsam ve kabul

Yalnız appointments feature TSX/CSS, ilgili token aliasları, anlamlı regresyonlar ve docs/test-plan değişir. Backend/API/şema/migration, mevcut roller, SMS/e-posta/OTP kodu, App Shell, Hizmetler ve public-booking tasarımı korunur. Excel export ve hatırlatma/salt okunur abonelik akışları görünür ve işlevsel kalır. Yeni framework veya bağımlılık yoktur.

Plan: mevcut ortam/hash kaydı → izole yeni sentetik fixture (mevcut DB resetlenmez) → eski gerçek görüntüler → ortak liste/form/detay kompozisyonları → ilgili unit/typecheck/lint/build → gerçek API ve6 genişlik geometri/görsel matris → tek toplu görsel düzeltme ve kapanış → HTML ve desktop/mobile panolar.360/390/768/1024/1440/1920px; uzun ad/hizmet/fiyat, çok kayıt/boş/429/400/401/403/404/409/500/uncertain, create/move/status ve idempotency/draft/rol akışları doğrulanır. Sağlayıcılar sentetik/kapalıdır; gerçek mesaj veya kişi verisi kullanılmaz.

Mevcut app8080 Phase1 imajında, API8098 aynı backend'in Phase2 öncesi UI imajında kalır. Yeni frontend güncel çalışma ağacından ayrı Vite origin'inde sunulacak; eski imajın ekranı Faz3 kanıtı sayılmaz. Mevcut container/imaj/volume/env/anahtarlar başlangıç/son hashleriyle karşılaştırılacak. Yeni test kurulumu başka isim/port ve boş tmpfs DB kullanır; mevcut veri sıfırlama, down/prune/volume silme veya migration oluşturma yoktur.

Impeccable4.5.0 context kök PRODUCT.md aradığı için NO_PRODUCT_MD verdi; gerçek `docs/PRODUCT.md` ve DESIGN doğrudan okundu. Operate/layout/adapt/polish/audit ve craft-floor kullanılacak; kullanıcı izni olmadan ek ajan yok, bağımsız critique DEGRADED single-context olarak raporlanır. Ponytail full/review gerçek çağıranları ve mevcut güvenlik/para/API yardımcılarını koruyan sade yaklaşımı denetler.

Kanıt olmadan tamamlandı sayılmaz. Sonuçlar ve bilinçli baseline farkları bu belgeye eklenecek.

## Yerel uygulama ve kabul sonucu — 07.11.2026

Faz3 yerel implementasyonu tamamlandı; aşağıdaki otomatik kabul kanıtları geliştirme dalına aittir. İlk yerel kabulde uzak işlem yapılmadı; kullanıcı bu görsel yönü sonrasında onayladı. Son teslim PR/head CI sonucuyla ayrılır; merge/main/deployment yapılmaz. Ana8080 hâlâ eski imajındadır; burada görülen yeni ekranlar ona deploy edilmiş gibi sunulmaz.

- [Tek HTML karşılaştırma galerisi](previews/appointments-phase3/index.html)
- [Masaüstü karşılaştırma panosu — 3000×6582](previews/appointments-phase3/desktop-board.png)
- [Mobil karşılaştırma panosu — 840×8846](previews/appointments-phase3/mobile-board.png)

Galeri offline açılır; görüntüler HTML'ye gömülüdür.360/390/768/1024/1440/1920 seçimi, ekran/durum seçimi ve doğal boyutta büyütme/Escape vardır. Beş ana ekran yan yana gösterilir: günlük, haftalık, yeni, detay, taşıma. İlk açılış ve stres/hata durumları ayrıca seçilebilir. Yalnız390px'te kaydedilen validasyon veya bekleyen onay seçilirse galeri ilgili genişliğe geçer.

80 gerçek uygulama görüntüsü,24 hedef görüntüsü ve iki PNG pano bulunur. Ana altı ekranın36 çekimi, ek altı durumun36 çekimi, altı onay diyaloğu ve390px validasyon/bekleyen onay görüntüleri birbirinden ayrıdır. Hedefte gerçek API yoktur; gerçek ekranlar ayrı sentetik ASP.NET/PostgreSQL API8099'a, güncel React kaynakları Vite5192 üzerinden bağlanır.

### Gerçekte değişen kompozisyonlar

- Günlük: ortak başlık, kompakt tarih/görünüm/çalışan araçları; iki çalışan kolonunda beyaz, sınırlarla ayrılmış satırlar. Dar alanda tek kolon; ana ad/hizmet, saat aralığı, semantik durum ve ayrıntı aksiyonu korunur. Liste satırındaki ad ve ikincil metin en çok iki satırlık önizlemedir; tam DOM metni, title, erişilebilir ayrıntı adı ve tam detay sayfası korunur.
- Haftalık: gerçek yedi günlük sayımlar ve belirgin seçili gün; altında saat sıralı tek liste. Günlükle aynı satır ve durum göstergeleri kullanılır. Tam haftalık zaman çizelgesi eklenmez.
- Oluşturma: hizmet/çalışan iki kolon; ayrı tarih/uygun saat alanı; ayrı müşteri bölümü ve sabit görsel dilde işlem şeridi. Ana form52rem, özet20rem token'larıyla sınırlıdır; içerik60rem altında tek kolona geçer. Mobilde gerçek seçim özeti altta kapalı açılır, klavyeyle açılabilir.
- Taşıma: form yeni çalışan/zamanı, özet yeni seçimi gösterir; mevcut randevu snapshot'ı ayrı bölümde kalır. Müşteri, hizmet, süre ve bedel genel düzenleme alanına dönüştürülmez.
- Detay: okunabilir iki kolon bilgi düzeni, semantik durum, mevcut telefon/bedel ve sağda yalnız mevcut yetkili işlemler/SMS tercihi. Mobil tek kolon. Durum onayı native modal; ilk odak, arka planın inert olması, Escape/vazgeçme/odak dönüşü ve gönderim kilidi korunur. Chrome'un kendi araç çubuğuna Tab ile geçebilmesi, arka plan uygulamasına odak kaçması olarak sayılmaz.
- Ortak Button/IconButton/Input/Select ve Pagination V2 yeniden kullanılır. Genel amaçlı yeni form/kart/modal kütüphanesi, bağımlılık veya farklı bir takvim eklenmez.

### Ekran / route / API / yetki matrisi

| Yüzey | Mevcut route ve bileşen | API ve korunmuş davranış |
| --- | --- | --- |
| Günlük | `/yonetim/randevular?tarih&calisan&sayfa&boyut`, `Appointments.tsx`, `AppointmentAgenda.tsx` | GET `/api/appointments/?date&staffMemberId&page&pageSize`; backend sırası/toplam/sayfa düzeltmesi; listede telefon/bedel yok |
| Haftalık | Aynı route, `gorunum=hafta`, `WeeklyAppointments.tsx` | GET `/api/appointments/week`;7 günlük adet, seçili gün kayıtları; gün/çalışan değişince sayfa1; URL/F5/geri bağlamı |
| Yeni | `/yonetim/randevular/yeni`, `AppointmentEditor.tsx` | GET services/staff/availability; POST appointments; serviceVersion, requestKey;400 alan hatası,409 güncel yükleme, belirsiz sonuçta aynı istek |
| Detay | `/yonetim/randevular/:id`, `AppointmentRecord.tsx` | GET appointment; server snapshot; yetki/zaman/durum ifadeleri; confirm/cancel/complete/no-show mevcut version/requestKey ile |
| Taşıma | `/yonetim/randevular/:id/tasi`, aynı Editor | GET move-availability; POST move; eski snapshot ve çatışma/sürüm/idempotency korunur |
| Seçimler | `AppointmentChoices.tsx`, liste ve form çağıranları | GET services/staff sayfa50; mevcut aktif/pasif/diğer kayıtları yükle davranışı |
| Excel | `AppointmentExport.tsx` | GET appointments/export; seçili çalışan,31 gün/5000 sınırı; iptal/timeout/focus ve dosya biçimi |
| SMS tercihi | `AppointmentReminder.tsx` | GET reminder, POST reminder/disable; yalnız bu randevuda kapatma; yeniden açma veya gerçek gönderim eklenmez |

Tüm yönetim randevu route'ları `ManagementLayout` Owner sınırındadır. Backend grubunun RequireAuthorization(Owner) koşulu değişmedi. Staff liste ve yazma403; anonim401 gerçek API ile doğrulandı. Abonelik salt okunur sınırı, CSRF ve gönderim sırasında navigasyon kilidi mevcut testlerde korunur.

### Hedefle bilinçli farklar

1. Kabuğun gerçek hesap/çıkış alanı ve scrollbar payı prototipten farklıdır; Faz1 kapsamına geri dönülmedi.
2. Gerçek API tüm uygun saatleri döndürür. Prototipteki birkaç örnek saate benzemek için slotlar kaldırılmadı; bu yüzden form daha uzun olabilir.
3. Gerçek süre/bedel25dk/450,00₺ ve mevcut TRY/tarih biçimi korunur. Hedefteki örnek30dk/350₺ veri değildir. Sayfalama V2 ve gerçek geçmiş/iptal kayıtları görünür.
4. Hedefte ayrı tam detay veya taşıma sayfası yoktur. Detay karşılaştırmasının solunda onaylı kısa bilgi modalı; taşımanın solunda onaylı yeni randevu form dili vardır. Galeri bunları “uyarlama kaynağı” olarak işaretler.
5. Durum filtresi, metin araması, genel müşteri/hizmet düzenleme ve tam haftalık zaman çizelgesi mevcut API tarafından sunulmaz. Bu özellikler eklenmedi. Haftalık liste çalışan bilgisini satır içinde korur.
6. Mevcut Kaydet/Vazgeç DOM/klavye sırası korunur. Telefon hataları, belirsiz sonuç açıklamaları, Excel ve SMS tercihi görsel eşleşme uğruna kaldırılmaz.

### Çalıştırılan kontroller

| Kontrol | Sonuç ve kanıt |
| --- | --- |
| Typecheck / lint / production build | Başarılı. Son satır önizleme düzeltmesi sonrası build tekrar geçti. PostCSS `from` ve500kB chunk uyarıları sürüyor; kod bölme bu faza eklenmedi. |
| İlgili frontend regresyonu |10 dosyada158 test; appointments, choices, export, reminder, API okuyucuları, URL gezinme, ManagementLayout, Foundation, Pagination, para biçimi. Başarılı. |
| Müşteri OTP arayüz regresyonu | `PublicBooking.test.tsx`:43 test başarılı; müşteri akışının kodu değişmedi. Toplam201 web testi. |
| İlgili sunucu regresyonu | AppointmentStatusTests, AppointmentPendingTests, AppointmentReminderTests, BookingVerificationTests, NetgsmAppointmentReminderDeliveryTests:151 başarılı,0 başarısız,0 atlanan;9dk42sn. Kendi geçici Testcontainers DB'leri, gerçek mesaj yok. |
| Gerçek tarayıcı/API | [27 temel](previews/appointments-phase3/regression-report.json) + [22 ek, tekilleştirilmiş](previews/appointments-phase3/extended-report.json) kontrol. Create201, move200, cancel/confirm/complete/no-show200;400/401/403/409, CSRF, URL/F5, filtre-sayfa sıfırlama, SMS kapatma, XLSX. |
| Görsel/geometri | [36 ana ekran](previews/appointments-phase3/visual-report.json) ve36 ek durum, altı genişlikte sayfa taşması/kontrol sınırları/alan örtüşmesi. Uzun ad düzeltmesi sonrası24 liste çekimi ve ölçümleri yenilendi. Kusur0. |
| Erişilebilirlik | [Ölçümler](previews/appointments-phase3/accessibility-report.json): gerçek label bağları; klavye/radyo ve açılır özet;3px focus; altı genişlik modal sınırı ve odak; mobil hedef≥44×44. Formda en düşük metin kontrastı4,99:1; ek listeler ve modallerde de eşik kontrolleri geçti. |
| Galeri | [Galeri kabulü](previews/appointments-phase3/gallery-checks.json):6 genişlik,5 ana ekran, doğru doğal görüntü genişlikleri, zoom/Escape/odak dönüşü ve iki pano. |
| Ortam koruma | [Özet](previews/appointments-phase3/environment-report.json): mevcut6 container kimliği/imajı/mount/env,3 anahtar dizini, deploy/.env ve P04 planı eşit. Mevcut DB sıfırlama, volume silme, imaj rebuild veya ayar değişikliği yok. |

İlk kısıtlı `dotnet test` denemesi test başlatmadan build1 ile kesildi. Depodaki .NET10/Microsoft.Testing.Platform proje ve `--filter-class` komutu izinli ortamda kullanıldığında151 test geçti; hiçbir test kapatılmadı veya doğrulama kaldırılmadı.

Gerçek tarayıcı başarısı ayrı yeni `firma-randevu-appointments-v2-test` fixture'ına aittir. Tamamlandı/Gelmedi kabulü için yalnız testin API ile oluşturduğu iki yeni kaydın zamanları bu izole DB'de geçmişe taşındı; aynı şema ve gerçek status API kullanıldı. Başka kayıtlar/kurulumlar güncellenmedi.503 okuma ve loading tarayıcıda kontrollü üretildi; bunlar doğal sunucu arızası kanıtı değildir. Bekletilen durum onayı sunucuda200 aldıktan sonra yanıtı geciktirir; çift gönderim/Escape kontrolü gerçekten işlendi.

Testin okuduğu MFA kurulum anahtarı ve kimlikli tarayıcı oturumu istemci tarafında yalnız RAM'de tutuldu; test dosyalarına/loglara yazılmadı. Identity'nin normal sunucu tarafı kaydı korunur. StorageState dosyası yazma girişimi otomatik güvenlik incelemesinde reddedilince bellek içi uzun ömürlü test sürecine geçildi; bu kısıt aşılmadı. Gerçek hesap veya ana8080 ile giriş yapılmadı.

### Impeccable ve Ponytail kapanışı

Impeccable4.5.0 referanslarıyla layout/adapt/polish/audit incelemesi yapıldı; doğrulanmış CLI `detect --json` feature dizini ve tokens.css üzerinde `[]` döndürdü. Deterministik bulgu olmaması görsel kalite kanıtı sayılmadı; gerçek desktop/mobile görüntüler hedefle karşılaştırıldı. İlk incelemede mobil araçların fazla satıra yayılması, tarih kontrolünün iç/dış genişlik farkı ve satırdaki ikincil bilgi yoğunluğu düzeltildi. Uzun ad stresinde son iki satır önizlemesi uygulandı ve etkilenen listeler yeniden çekildi. Gradient/glow/glass veya dekoratif kart eklenmedi.

Teknik audit: erişilebilirlik3/4 (Chrome/DOM ölçümü, gerçek ekran okuyucu yok), performans3/4 (yeni bağımlılık yok; mevcut büyük bundle uyarısı var), responsive3/4 (altı viewport; fiziksel cihaz yok), theming3/4 (ortak tokenlar; randevu alanında yeni koyu tema iddiası yok), implementation integrity4/4 (mevcut işlemler ve API sınırları görünür).16/20 sınırlı teknik değerlendirmedir, sertifika değildir. Bağımsız multi-agent critique kullanıcı sınırı nedeniyle yapılmadı: **DEGRADED single-context**.

Ponytail full/review üzerinden diff ve çağıranlar incelendi. İki somut tekrar için yalnız feature-local `AppointmentAgenda` ve `AppointmentStatusBadge` çıkarıldı; günlük/haftalık/detay durum stilleri birleştirildi. Liste/snapshot veri tipi dönüşümleri, yeni istek katmanı veya sahte takvim altyapısı eklenmedi. Mevcut para, hata, CSRF, sürüm ve idempotency yardımcıları korundu. Bildirilecek açık kritik/yüksek bulgu yok. Ponytail ayrı bir otomatik tarayıcı veya çalıştırılmamış CLI taraması olarak sunulmaz.

### Değişen dosyalar ve sorumluluk

- `src/Web/src/features/appointments/Appointments.tsx`, `Appointments.module.css`: başlık/araçlar/liste/form/detay düzenleri ve tokenlı responsive stiller.
- Aynı dizinde yeni `AppointmentAgenda.tsx`, `AppointmentStatusBadge.tsx`; `WeeklyAppointments.tsx`, `WeeklyAppointments.module.css`: ortak satır/durum ve mevcut haftalık davranış.
- `AppointmentEditor.tsx`, `AppointmentRecord.tsx`: kontrollü form/gerçek özet, detay ve native onay.
- `AppointmentChoices.tsx`, `AppointmentExport.tsx`, `AppointmentExport.module.css`, `AppointmentReminder.tsx`: mevcut davranışla ortak V2 kontrolleri.
- `Appointments.test.tsx`: onay diyaloğu/gönderim kilidi/odak ve yeni taşıma özeti regresyonları; bilinçli başlık aksiyon sırası.
- `src/Web/src/styles/tokens.css`: yalnız randevu form/özet/modal/saat kolon ölçüleri. `DESIGN.md`: bu uygulanmış yüzeyin ortak kararları.
- `tests/Web.E2E/appointments-v2-fixture.cjs`, `appointments-v2.cjs`, `README.md`: ayrı sentetik fixture, gerçek API/browser/geometri/kontrast ve tekrar çalıştırma sınırları.
- `.github/test-plan.json`: gerçek ürün diff'inin tüm non-Markdown kanıtları dahil envanteri ve ilgili11 web/5 server test sınıfı; compose false.
- Bu rapor, `docs/STATUS.md`, `previews/appointments-phase3/` altındaki galeri üreticisi/HTML/PNG/JSON kabul kanıtları. Tam dosya envanteri `.github/test-plan.json` içindedir.

Backend, API yardımcıları/sözleşmeleri, şema/migration, yetki/iş kuralları, Faz1 shell ve Faz2 Hizmetler kaynakları değiştirilmedi. Safari/gerçek cihaz/NVDA, tam WCAG, yük testi, gerçek SMS/e-posta ve uzak CI yapılmadı. Görsel onay sonrasında kullanıcı yalnız bu dalın commit/push/PR/CI teslimatına yetki verdi. Sonuçlar aşağıdaki son kabul kaydından ve `.local/appointments-v2/pr-delivery.json` kanıtından doğrulanır; merge ve sonraki faz otomatik başlamaz.

## Kullanıcı görsel onayı sonrası son kabul ve PR hazırlığı

Kullanıcı günlük/haftalık, yeni, detay ve taşıma kompozisyonlarını onayladı. Son incelemede yeniden tasarım veya kişisel tercihe dayalı rötuş yapılmadı; önemli kullanım sorunu bulunmadığından **uygulama kaynakları onaylanan hashlerle aynı kaldı**. Yalnız son E2E kabulü, dokümantasyon ve güncel görsel kanıt eklendi.

[Son kabul JSON](previews/appointments-phase3/final-acceptance.json): mevcut izole fixture sıfırlanmadan27 temel kontrol yeniden geçti; ek36 ayrı kontrol ve30 güncel ana ekran çekimi360/390/768/1024/1440/1920px'te başarılı.360/390/768 için RAM'deki cookie nesnesiyle dokunma emülasyonu kullanıldı; auth dosyası üretilmedi. Haftanın7 kartı eşit genişlik/44px alt sınırıyla, mobilde4+3 hizayla doğrulandı. Formda müşteri → kaydet/vazgeç → özet sırası, klavyeyle saat seçimi ve3px görünür odak; tüm genişliklerde modal sınırları/Escape ve detaydan geri dönüş doğrulandı. Günlük/haftalık/tarih/çalışan, oluşturma/taşıma/iptal/onay,400 geçersiz saat/telefon,401/403 ve409 çakışma/mesai dışı gerçek API ile kontrol edildi.

Taşıma ve iptal için yalnız bu son testte oluşturulan yeni sentetik randevu kullanıldı. POST sunucuda200 ile kaydettikten sonra yanıt kesildi: çift tıklama tek istekte kaldı, taşıma sırasında gezinme engellendi, iptal sırasında Escape diyaloğu kapatmadı. Tekrar gönderimi aynı version/requestKey/gövdeyle yapıldı; snapshot ve sunucunun son sürümü değişmedi. Yeni bir Pending onaylandı ve SMS tercihi yalnız o yeni randevuda kapatıldı; dispatchEnabled=false kaldı. Mevcut kullanıcı veya önceki fixture kayıtlarının alanları değiştirilmedi.

Typecheck/lint/build son kez başarılı. Önceden başarılı201 web/151 ilgili sunucu regresyonunun kapsamı korunur; kesin commit için aynı ilgili gruplar uzak CI'da seçilir. Impeccable `detect --json` tekrar `[]`; Ponytail diff/çağıran incelemesinde kapsam dışı veya kritik bulgu yok. Yeni `tests/Web.E2E/appointments-v2-final.cjs`, mevcut E2E geometri/seçim yardımcılarını tekrar kullanır; yeni test framework'ü yoktur.

Galeri ve iki pano30 güncel çekimle yeniden üretildi. Önceki boş/çok kayıt/uzun ad/büyük fiyat/hata/yükleme kanıtları aynı kaynak hashlerine aittir; son tarayıcı incelemesinde haftalık mobil, seçili saat/form sırası, uzun ad ve999.999,99₺ ayrıntısı ayrıca incelendi. Hata veya otomatik ölçüm başarılı diye görsel inceleme atlanmadı.

Son [ortam koruma özeti](previews/appointments-phase3/environment-report.json) mevcut6 container, imaj, mount, environment,3 anahtar dizini ve deploy/.env eşitliğini doğrular. Ana8080 imajı yeniden üretilmedi; veritabanı reset/volume veya image silme/secret-env değişikliği yapılmadı. Test edilen ürün dosyaları SHA256 ve Git'in satır sonu filtreli blob kimlikleriyle commit içeriğine bağlanır. Commit/PR/CI kapanışı `.local/appointments-v2/pr-delivery.json` içinde tutulur; bu dosya başarısız veya eksikse uzak teslim başarılı sayılmaz. Main/merge/deployment/Faz4 bu yetkinin dışındadır.
