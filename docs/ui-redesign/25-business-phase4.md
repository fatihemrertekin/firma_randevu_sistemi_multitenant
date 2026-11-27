# V2 Faz 4 — İşletme yönetimi

08.11.2026 · `codex/v2-business-settings-redesign` · Başlangıç: temiz `main`, `6a61e618516c97d888a7cdc270893bb356b8d630`. Başlangıçta uzak main SHA'sı ile eşitliği doğrulandı. Faz 3 birleşmiş ve ana8080 imajına taşınmış durumdaydı. Bu fazın genel görsel kompozisyonu kullanıcı tarafından onaylandı. Son nötr seçim rötuşu ve yerel kabul kontrolleriyle commit/push/main hedefli PR teslimi yetkili; **merge onayı beklenir**. Main güncellemesi ve production işlemi yapılmaz. Kesin commit/PR/CI sonucu `.local/business-v2-final/pr-delivery.json` kaydı ve GitHub son head kontrollerinden doğrulanır; kayıt oluşmadan uzak teslim başarılı sayılmaz.

[Tek HTML karşılaştırma galerisi](previews/business-phase4/index.html) · [Masaüstü PNG](previews/business-phase4/desktop-board.png) · [Mobil PNG](previews/business-phase4/mobile-board.png)

## Kaynaklar, kapsam ve ekran brief'leri

Görsel kimlik kaynağı [DESIGN](../../DESIGN.md), önceki [tasarım sistemi](03-design-system-spec.md), [wireframe M01–M03](11-page-wireframes.md), [Faz 1](21-global-app-shell-phase1.md), [Faz 2](23-services-final-pagination-v2.md) ve [Faz 3](24-appointments-phase3.md) belgeleridir. [İlk wireframe galerisi](previews/index.html?screen=M01) M01/M02/M03 taslakları içerir. Bunlar yeni Faz 4 hedefleri için daha önce verilmiş piksel/kompozisyon onayı sayılmadı. Yeni bağımsız HTML hedeflerinin genel kompozisyonu bu son kabul isteğinde kullanıcı tarafından onaylandı; son seçim yüzeyi rötuşu aynı hedefe de işlendi.

| Ekran / kaynak | Amaç, ana işlem ve bilgi sırası | Mobil / durumlar / bağlantı |
| --- | --- | --- |
| `/yonetim/isletme` · [BusinessProfile.tsx](../../src/Web/src/features/business/BusinessProfile.tsx) | İşletme kimliği → iletişim → konum → kaydet; sağda20rem taslak/onaylı profil özeti. İletişim alanları uygun genişlikte iki kolon. Ad dışında bütün alanlar isteğe bağlı. | Form → aksiyon → özet. Yükleme iskeleti, doldurulmamış profil, alan hatası, kayıt başarısı,409 ve belirsiz sonuç ayrı. `GET/POST /api/business-profile/`. |
| `/yonetim/isletme/saatler` · [BusinessHours.tsx](../../src/Web/src/features/business/BusinessHours.tsx) → [WeeklyHoursEditor.tsx](../../src/Web/src/components/WeeklyHoursEditor.tsx) | Haftalık plan başlığı → zaman bölgesi → yedi gün/durum/açılış/kapanış → haftayı kaydet. Yaklaşık128px eşit saat kontrolleri. Açıklama açılabilir alanda. | Gün/durum başlığı altında etiketli iki saat. Kapalı günün saat girdileri kaldırılır; yeniden açarken boş saatler açıkça doldurulur. İlk kurulum, alan/gün hataları,409 ve tekrar bekleme korunur. `GET/POST /api/business-hours/`. |
| `/yonetim/rezervasyon-ayarlari` · [BookingPolicy.tsx](../../src/Web/src/features/booking-policy/BookingPolicy.tsx) | Rezervasyon zamanı: ön süre, ufuk, başlangıç adımı. İptal ve onay: müşteri iptal süresi, iki mevcut onay tercihi. Sonunda kaydet ve taslak bilgisi. | Açıklama →96px sayı girdisi + tek satır birim → örnek/hata. Onay tercihlerinde tüm etiket alanı dokunulabilir. Yükleme, hata, alan doğrulama ve belirsiz kayıt korunur. `GET/POST /api/booking-policy/`. |

Yeni alan, API, takvim, dashboard, personel veya müşteri rezervasyon ekranı eklenmedi. Bu ekranlarda liste/sayfalama ihtiyacı yoktur; Pagination V2 eklenmedi.

## Korunan sözleşmeler

- [ManagementLayout.tsx](../../src/Web/src/app/ManagementLayout.tsx): Owner görünümü `mfaEnabled && ownerAccess && !staffAccess`; Staff'ın bu ekranları açması engellenir. Route'lar ve kabuk değiştirilmedi. Profil gizlenerek mount kalır; taslak ve yalnız sunucunun doğruladığı topbar işletme adı korunur.
- [BusinessProfileEndpoints.cs](../../src/Server/Features/Business/BusinessProfileEndpoints.cs): Owner + MFA, CSRF, sürüm, sunucu normalizasyonu, isteğe bağlı alanlar, mevcut telefon/e-posta/adres doğrulaması. UI'da onaylı/taslak/doğrulanmamış özet ayrımı, çift gönderim kilidi ve açık taslak silme onayı değişmedi.
- [BusinessHoursEndpoints.cs](../../src/Server/Features/Business/BusinessHoursEndpoints.cs) ve [weeklyHoursApi.ts](../../src/Web/src/app/weeklyHoursApi.ts): sürümlü yedi gün, gün başına tek aralık, aynı gün açılış < kapanış. Kapalı günün saatleri `null`. Gece yarısı aşımı desteklenmiyor. Mevcut randevu/mola dışarıda kalıyorsa409; bu özel hata taslağı düzeltmeye izin verir. Genel409/belirsiz sonuçta yeniden yükleme kilidi korunur.
- [BookingPolicyEndpoints.cs](../../src/Server/Features/Scheduling/BookingPolicyEndpoints.cs) ve [bookingPolicyApi.ts](../../src/Web/src/features/booking-policy/bookingPolicyApi.ts): ön süre0–43200dk, ufuk1–365gün, adım1–60dk, müşteri iptali0–43200dk; ön süre < ufuk. İstanbul bölgesi, sürüm, Retry-After, CSRF ve onay davranışları aynı. Manuel onayın30dk sona erme açıklaması mevcut gerçek kuraldan gelir.
- [StaffHoursEditor.tsx](../../src/Web/src/features/staff/StaffHoursEditor.tsx) aynı ortak saat editörünü kullanır. Yeni `businessLayout` yalnız BusinessHours çağırıcısında etkindir. Personel yerleşimi ve onSaved/onCancel/readSnapshot/embedded davranışları korunur.
- Subscription yazma kısıtları, OTP, SMS/e-posta ve uygunluk sunucuda kalır. Backend dosyası/API/şema/migration değiştirilmedi. Gerçek mesaj gönderilmedi.

## Görsel ve mimari kararlar

Form/özet68rem toplam sınır, özet20rem; saat kontrolleri8rem, sayısal kontroller6rem ve durum kolonu8rem token'larıyla ölçülür. Eski50/50 form/özet yerleşimi, kesintisiz profil alan dizisi ve sınırsız saat/süre girdileri kaldırıldı. Gruplanmış beyaz form yüzeyi, hizalı hafta satırları ve semantik ayar bölümleri getirildi. Mobilde DOM sırası korunarak tek kolon/blok düzenine geçilir.

`Button`, `Input`, `Textarea` ve mevcut form/geri bildirim mantığı kullanılır. Kurulu ortak Checkbox/Switch bileşeni yoktur; yeni kütüphane veya yapay bir switch oluşturulmadı. Etiketli native checkbox/radio mevcut davranışını korur. Profil ve politika aynı [BusinessSettings.module.css](../../src/Web/src/features/business/BusinessSettings.module.css) sunumunu paylaşır; kullanılmayan iki eski CSS dosyası kaldırıldı. Ortak saat editörünün durum makinesi çoğaltılmadı. Mevcut font dosyaları kullanılır; bağımlılık eklenmedi.

Impeccable4.5.0'ın `operate`, `layout`, `adapt` ve `craft-floor` yönergeleriyle tek bağlamda inceleme yapıldı; ek agent çalıştırılmadı. `context` önceki oturumda kökte PRODUCT.md aradığı için `NO_PRODUCT_MD` verdi; gerçek `docs/PRODUCT.md` ve DESIGN elle kaynak alındı. Context/init tekrar çalıştırılmadı. `detect --json --scope layout` ve son genel detector taraması ilgili kaynaklarda `[]` döndürdü. Bu sonuç tam erişilebilirlik veya estetik kabul kanıtı olarak sunulmaz.

Ponytail full ve kurulu review yönergeleriyle çağırıcılar, POST gövdeleri, sürüm/çift gönderim kilitleri, CSS/token kullanımı ve ortaklaştırma incelendi. Yük varsayımı: küçük işletmenin tek haftalık yedi satırı ve dört sayısal ayarı; yeni veri sorgusu veya yükle büyüyen liste yoktur. Yeni paket, genel ayar motoru veya paralel state machine kurulmadı. İnceleme bağımsız harici servis çalıştırması değildir. Kapatılmamış kritik bulgu bulunmadı.

İlk tarayıcı incelemesinde kaydet butonunun iç span'ına sızan metin rengi, onay tercihlerindeki gereksiz kalın yardımcı metin ve saat listesinin çift alt çizgisi düzeltildi. 1024px saat ekranındaki gereksiz blok düzeni, yalnız işletme editörüne ait38rem container geçişiyle giderildi;768/1024 ve daha geniş ekranlarda hizalı satırlar için otomatik kontrol eklendi. Hedef HTML'de masaüstü saat metnini görünmez yapan font özgüllüğü de giderildi; en az14px yazı kontrolü eklendi. Bu son düzeltme prototipteydi, uygulama saatleri zaten görünürdü.

## Karşılaştırmalar ve bilinçli farklar

360/390/768/1024/1440/1920 genişliklerinin her birinde üç eski, üç hedef ve üç gerçek ekran vardır. Galerinin genişlik seçimi ve iki karşılaştırma modu kullanılabilir. PNG panolar soldan sağa **önce / hedef / gerçek** sırasındadır. Görseller tam boy açılabilir.

- **Önce:** değişiklik öncesi gerçek React route'ları; sentetik GET yanıtları yalnız tarayıcıda verildi. Gerçek eski DB veya API kabulü olarak sayılmadı.
- **Hedef:** bağımsız statik HTML/CSS, API yok; yeni Faz4 taslağı. Faz1 navigasyonundaki ikonlar, drawer, hesap/çıkış ve rol ayrıntıları hedefte sadeleştirilmiştir. Bunları eşleştirmek için uygulama kabuğu değiştirilmedi.
- **Yeni:** geliştirme dalının gerçek React route'ları ve yeni yerel8100 API'si, sentetik kayıtlar, gerçek Owner+MFA oturumu. Vite5193 kaynak sunar; ana8080 Faz3 imajı bu görsellerin kaynağı değildir.
- Kaydedilmemiş değişiklik yokken saat/politika butonları uygulamada disabled; hedef statik düğmeleri aktiftir. Bu işlevsel fark korunmuştur. Uygulama kompakt36px düğme yüzeyini44px mobil hedef içinde sunar; hedef native düğmelerinde kaplama ölçüsü farklıdır.
- Politika ekranında mevcut onay başlığı, telefon doğrulaması açıklaması ve taslak bilgisi hedeftekinden daha ayrıntılıdır; güvenlik/iş kuralı açıklaması görsel eşleşme için kaldırılmadı. Bu nedenle alt bölüm yüksekliği tam piksel eşleşmez. Aynı kolon, süre/birim, başlık ve form hiyerarşisi korunur.
- Profil özetinin satır kırılmaları ve yerel saat girdisinin görünümü tarayıcının native kontrolüne bağlıdır. Son panolarda önemli kompozisyon veya yatay taşma sorunu görülmedi. Genel kompozisyon kullanıcı tarafından onaylandı; PR sonrasında merge için ayrıca onay gereklidir.

## Testler ve kanıt

| Kontrol | Sonuç / kapsam |
| --- | --- |
| Web | **149/149**,7 ilgili dosya: BusinessProfile, BusinessHours, BookingPolicy, StaffHoursEditor, ManagementLayout, URLNavigation, Foundation. İlk120'lik turda Input kapsayıcısı nedeniyle testin DOM kardeş seçicisi güncellendi; hata alanı ilişkisi doğrulanmaya devam eder. |
| Sunucu | **47/47**, BusinessProfileTests, BusinessHoursTests, BookingPolicyTests, AppointmentAvailabilityTests, CustomerBookingPolicyTests. Testcontainers PostgreSQL ve mevcut migration'larla yalnız yeni geçici yerel DB'ler. İlk yanlış `--filter` çağrısı0 test seçti/exit5; projenin MTP/xUnit `-class` komutuyla düzeltildi,47 test gerçekten çalıştı. |
| Gerçek API / rol | [12 kontrol grubu](previews/business-phase4/api-report.json): profil kaydı/normalizasyonu/GET/özet; gerçek400 ve alan odak;409 ve taslak sil/koru; açık/kapalı saat kaydı; ters/gece saat400; randevu dışarıda409; politika validation/kayıt/GET/onay; sayısal ve çapraz alan400; uygunluk slotlarının korunması; üç uçta anonim GET/POST401 ve Staff403 + editorün render edilmemesi. |
| Normal geometri | [18 gerçek ekran](previews/business-phase4/visual-report.json), altı genişlikte0 yatay sayfa taşması,0 kontrol taşması,0 kesilen görünür başlık. Saat alanları eşit ve kontrollü, sayı/birimler aynı satır, mobil44px hedefler. Gerçek font yüklemesi doğrulandı. |
| Uç durumlar | [54 kontrollü tarayıcı durumu](previews/business-phase4/edge-report.json): üç ekranda yükleme/503; profil ve saatlerde yapılandırılmamış veri;150 karaktere yakın işletme adı,500 karakter adres ve uzun iletişim. Gerçek API hata kanıtıyla karıştırılmaz.390/1440 görüntüleri galeride. Gerçek API validasyon, başarılı kayıt bildirimi ve profil onay panelinin altı genişlikte görüntüleri ayrıca `states/actual-*` altında. |
| Erişilebilirlik | [18 ekran](previews/business-phase4/accessibility-report.json), altı genişlik: klavyeden focus-visible, görünen kontrollerin erişilebilir etiketleri, örneklenen etkin metinlerde WCAG AA kontrastı. Tam WCAG sertifikasyonu değildir. |
| Derleme | Typecheck, lint ve build başarılı. Mevcut PostCSS `from` ve557.12kB JS chunk uyarıları sürüyor. Eşik yükseltilmedi veya uyarı gizlenmedi. |

Komutlar depo kökünden `npm.cmd --prefix src/Web test -- <yukarıdaki ilgili dosyalar>`, `npm.cmd --prefix src/Web run typecheck`, `run lint`, `run build`. Sunucu: `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.BusinessProfileTests -class Server.Tests.BusinessHoursTests -class Server.Tests.BookingPolicyTests -class Server.Tests.AppointmentAvailabilityTests -class Server.Tests.CustomerBookingPolicyTests`.

[Tekrarlanabilir tarayıcı kabulü](../../tests/Web.E2E/README.md) · [kabul betiği](../../tests/Web.E2E/business-v2.cjs) · [galeri/pano üreticisi](../../tests/Web.E2E/business-v2-gallery.cjs). Gerçek API fixture'ı yeni sentetik kurulum ister; mevcut MFA hesabının şifresini/anahtarını değiştirmez. Fixture'ın5192 varsayılanı Faz3 için korunur;5193 desteği ortak test verisini çoğaltmamak içindir.

## Ortam güvenliği ve teslim sınırı

Yeni test projesi `firma-randevu-business-v2-test`, API `127.0.0.1:8100`, Vite `127.0.0.1:5193`. İşlem öncesi Compose proje etiketi, container ve `auth_design` DB hedefi doğrulandı. Kullanıcı yalnız yeni izole DB'de mevcut şemanın kurulmasına açık istisna verdi; sonra bütün yerel geliştirme/test DB'leri için sıfırlama ve mevcut migration yetkisini genişletti. Gerekmediği için eski8080/8099 yeniden kurulmadı. Gerçek/production verisi kopyalanmadı. Yeni migration oluşturulmadı.

Test backend'i mevcut Faz3 imajının sabit `sha256:a477cb5fae42b7c539e012243c126b4879b5b5e7eb7886807bd9ff563ffe1608` kimliğini kullanır; backend değişmediği için yeni uygulama imajı gerekmedi. Test DB'si tmpfs'tir; Docker kapanırsa sentetik veri kaybolabilir. Bu ortam canlı müşteri kurulumuna yönelik değildir.

Ana56 tablonun veri özetleri, migration geçmişi, mevcut dört container kimlik/imaj/mount/environment özetleri, ana anahtarlar, mevcut environment dosyaları ve şifreli yedekler öncesi/sonrası karşılaştırıldı. **Katı veri eşitliği kontrolü başarısız:**53 tablo eşit, `Appointments`, `AppointmentTimeBlocks`, `AppointmentAudits` farklı. Ana yerel DB'de başlangıçtan sonra08.11.2026 14:42:35.501952 UTC zamanında bir `Created` audit kaydı (ActorId dolu) gözlendi; otomatik Expired kaydı değildir. Kişi/ad/telefon okunmadı. Bu Faz4 test betikleri ana8080'e POST göndermez;8100'de çalışır. İşlemi kimin yaptığına ilişkin çıkarım yapılmadı ve yeni yerel kayıt silinmedi. Kullanıcının genişletilmiş yerel veri izni doğrultusunda bu veri farkı açıkça kaydedilir;56 tablonun byte-byte aynı kaldığı iddia edilmez. Container/config/anahtar/yedek karşılaştırmaları eşittir; migration geçmişi tablosu da eşittir. Yalnız hashler yerel özel kanıt dosyalarında tutulur. [Sırlardan arındırılmış teslim kaydı](previews/business-phase4/delivery-report.json) son koruma/sağlık sonucunu taşır; oluşmadan koruma tamamlandı varsayılmaz. Hetzner bağlantısı, production sorgusu/secret, deployment veya restore yapılmadı. Mevcut source backend/API/deploy diff'i boş kalır.

**Açık sınırlar:** Safari ve gerçek iOS cihazı, NVDA/gerçek ekran okuyucu kabulü, PostCSS uyarısı, bundle boyutu uyarısı. Production/SMS/e-posta teslimi test edilmedi; sentetik yerel kabul bunların kanıtı değildir. Son kabul talebi commit/push/PR ve uzak CI doğrulamasını yetkilendirir. Kesin head CI sonucu PR ve `.local/business-v2-final/pr-delivery.json` üzerinden izlenir; yeşil sonuç oluşmadan PR hazır sayılmaz. Sonraki tek iş yeşil CI sonrasında kullanıcının merge onayıdır; Faz5 başlamaz.

## Değişen dosyalar

Uygulama: `BusinessProfile.tsx`, `BusinessHours.tsx`, `BookingPolicy.tsx`, `WeeklyHoursEditor.tsx`, `WeeklyHoursEditor.module.css`, `tokens.css`; yeni ortak `BusinessSettings.module.css`. Artık kullanılmayan `BusinessProfile.module.css` ve `BookingPolicy.module.css` silindi.

Kontrol/belge: tarihsel denetimde silinen CSS bağlantısı güncellenen `01-current-state-audit.md`, `BusinessProfile.test.tsx`, `tests/Web.E2E/appointments-v2-fixture.cjs`, yeni `business-v2.cjs` / `business-v2-gallery.cjs`, E2E README, `.github/test-plan.json`, DESIGN, STATUS ve bu rapor. `previews/business-phase4/` bağımsız hedef HTML/CSS, önce/hedef/gerçek/işlem durumu PNG'leri, iki pano, HTML galeri ve hassas veri içermeyen JSON sonuçlarını içerir. Üretilen tam dosya envanteri `.github/test-plan.json` içindedir; silinen kaynak yolları da dahil edilir.


## Son kabul ve PR hazırlığı — 08.11.2026

- Onaylanan üç ekran kompozisyonu korunur. Seçili rezervasyon onay kartı artık mevcut `--ui-surface-subtle` nötr yüzeyini kullanır; ince bordo seçim kenarlığı ve native bordo radio görünür. Hata/uyarı token'ları ve alan doğrulama stilleri değiştirilmedi. Aynı küçük rötuş hedef HTML'e de uygulandı.
- Son istenen149 web ve47 sunucu testi yeniden geçti. Typecheck/lint/build başarılı; uyarılar yukarıda korunur. Altı genişlikte18 normal ekran,54 kontrollü durum ve18 klavye/kontrast ekranı tekrar doğrulandı. Gerçek validasyon/onay ve başarılı kayıt bildirimlerinin geometri/görüntü kapsamı da altı genişliğe çıkarıldı. Ortak foundation kabulü6 genişlik/60 kontrast durumu, klavye/modal/drawer dahil geçti.
- [Yerel kurulum sınırı](previews/business-phase4/instance-isolation-report.json): yeni test hesabının cookie'si, hedefin Docker Desktop npipe ve `firma-randevu-local`/yerel DB olduğu doğrulandıktan sonra ana yerel8080'in üç işletme GET ucunda401 aldı. Ana veriye yazılmadı. Bu sonuç production veya bütün olası firma kurulumları için genel izolasyon sertifikası değildir.
- [Önceki üç tablo farkının kanıtı ve belirsizliği](previews/business-phase4/main-difference-evidence.json):14:42:35.501952 UTC'de ActorId dolu bir Created audit kaydı görülür. Mevcut test kodu/proxy5193→8100 bağımsız hedefini gösterir; ancak14:18–14:50 aralığında tam HTTP istemci/istek izi bulunmadı. Kaydı hangi istemcinin oluşturduğu kesin belirlenemez; **eldeki kanıtlarla Faz4 kaynaklı olmadığı kesin olarak ispatlanamaz**. Önceki yorum kesin dışlama olarak okunmamalıdır. Kaydı düzeltmek için veri silinmedi veya geri yüklenmedi.
- Bu son kabul turunun başlangıç/bitiş karşılaştırmasında56 yerel ana tablo, mevcut container/image/mount/environment, anahtar, config ve şifreli yedek özetleri eşittir. İlk implementasyondaki tarihsel53/56 sonucu bununla karıştırılmaz. Hetzner'e bağlantı, production verisi/secret kullanımı,8080 güncellemesi, yeni migration veya backend değişikliği yoktur.
- Impeccable'ın desteklenen kaynak taraması `[]`; gerçek masaüstü/mobil nötr seçim yüzeyi ayrıca incelendi. Ponytail incelemesi küçük CSS değişikliği, mevcut bileşen/token kullanımı ve aynı state machine'in korunmasını doğrular. Yeni paket/ayar altyapısı eklenmez.
- PR açıklaması gerçek sentetik yerel API kabulünü kontrollü tarayıcı yanıtlarından ayırır. Son commit SHA ve uzak CI sonucu source içinde kendine referans veren yeni bir commit üretmek yerine kesin PR head ve yerel teslim kaydında tutulur. Merge/main/deployment yetkisi yoktur.
