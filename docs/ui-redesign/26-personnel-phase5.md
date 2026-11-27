# Faz 5 — Personel Yönetimi

Durum: genel görsel yön ve mevcut kompozisyonlar kullanıcı tarafından onaylandı. Son kabul ve commit/push/main hedefli PR teslimi yetkili; merge/main8080/production güncellemesi yetkili değil. Geliştirme dalı `codex/v2-personnel-redesign`; doğrulanmış başlangıç main `0e21ae65aea34aa208c678b2d24625fc87eee722`.

## Kapsam, gerçek model ve tasarım kararı

Amaç: personeli tarama, tek ad alanıyla oluşturma/düzenleme, mevcut hizmet ilişkilerini ve çalışma planını yönetme. Ana işlem listede yeni kayıt, profilde ad kaydetme; hizmet/saat görevlerinde kendi kaydetme eylemidir. Bilgi sırası kimlik/durum → mevcut route sekmeleri → görev formu → yardımcı durum/uygunluk bilgisi. Mobilde tablo kompakt listeye, form/yan bilgi tek sütuna; saatler gün bazlı bloklara dönüşür. API yanıtları yüklenene kadar loading, ayrı error/empty ve alan validation durumları korunur.

Mekânsal tez: Faz2'nin beyaz liste yüzeyi ve kontrollü form genişliği, Faz4'ün hizalı haftalık planı, Faz1'in değişmeyen bordo kabuğu. Yeni kimlik/dekorasyon veya hayali profil verisi yok. Hedefler bu fazda oluşturuldu; geçmişte kullanıcı tarafından onaylanmış personel prototipi bulunmadı. Entegrasyon ve mevcut kompozisyon için kullanıcı onayı mevcut; bu kayıtta ilk taslak ile son kabul birbirinden ayrılır.

| Yüzey | Gerçek kaynak/bağlantı | Korunan davranış |
|---|---|---|
| Liste `/yonetim/personel` | `src/Web/src/features/staff/StaffMembers.tsx`; `StaffMemberEndpoints.cs` GET `/api/staff-members/` | Ad/aktif/sürüm; server Name/Id sıralaması, sayfa clamp, Pagination V2. Arama/iletişim/hizmet sayısı API'de yok, eklenmez. |
| Yeni/profil `/yonetim/personel/yeni`, `/:id` | `StaffMemberEditor.tsx`, `StaffMemberDetail.tsx`; POST root/id/status/delete | Tek ad alanı;1–100 karakter; idempotent create UUID; version çatışması; dirty/çift gönderim koruması; odaklı inline onay. Silme backend'de soft delete. |
| Hizmet `/:id/hizmetler` | `StaffServicesEditor.tsx`; `StaffServiceEndpoints.cs` GET/POST `/:id/services` | Tüm sayfalardan seçili Map; id+version;500 sınırı; pasif yeni ilişki engeli; mevcut pasif ilişki kaldırılabilir; hizmetSayfa/hizmetBoyut query korunur. |
| Saat `/:id/saatler` | `StaffHoursEditor.tsx`, `WeeklyHoursEditor.tsx`; `StaffHoursEndpoints.cs` GET/POST `/:id/hours` |7 gün/tek aralık; pasif readOnly; server saat doğrulaması, sürüm/409 ve mevcut randevuları koruma. Faz4 kompakt sunumu ortak editörde tekrar kullanılır. |

Yukarıdaki backend yolları `src/Server/Features/Staff/` altındadır; yalnız okunur. Personel kaydı Identity çalışan giriş hesabından ayrıdır. `ManagementLayout.tsx` Owner/MFA erişimini, backend grup Owner yetkisini korur; Staff bu yönetim görevlerini kullanamaz. Leave/break/date exception backend uçları için çalışan mevcut personel UI bulunmadığından yeni sekme eklenmez.

Saatleri kaydetme API'sinde işletme mesaisi içine zorunlu sığma kuralı yoktur; uygunluk hesabı işletme ve personel saatlerini birlikte değerlendirir. Frontend yeni kural icat etmez.

## Ortam ve kanıt sınırı

Ana8080 değişmeyen Faz4 imajıdır. Yerel Docker Desktop npipe üzerinde yeni `firma-randevu-personnel-v2-test` projesi, tmpfs `auth_design` DB ve yalnız mevcut migration şeması kullanılır. Frontend5194 gerçek dal kaynağını, API8101 main'in değişmeyen backend imajını çalıştırır. Kimlik bilgileri/MFA yalnız sentetik test hesabı; anahtar/cookie rapora yazılmaz. Hetzner bağlantısı yok.

`previews/personnel-phase5/before` başlangıç React kodundan 30 görüntüdür; browser GET fixture kullanır ve API kabulü değildir. Bağımsız `target-*.html` hedefleri ve son gerçek API görüntüleri ayrı etiketlenir. Aynı sentetik ad/veri kümesi; eski fixture sırası ile gerçek SQL Name/Id sırası farklıdır ve gerçek sıralama görsel uğruna değiştirilmez.

## Kabul kaydı

[Tek HTML karşılaştırma galerisi](previews/personnel-phase5/index.html) · [Masaüstü PNG panosu](previews/personnel-phase5/desktop-board.png) · [Mobil PNG panosu](previews/personnel-phase5/mobile-board.png). Her temel ekranın önce/hedef/gerçek görüntüleri360/390/768/1024/1440/1920 px'te bulunur; toplam90 normal görüntü. Galeride genişlik ve karşılaştırma modu seçilebilir. Kullanıcı bu hedeflerle karşılaştırılan gerçek ekranların genel kompozisyonlarını onayladı; son kabulde yeniden tasarım yapılmaz. Depo kabulü için ek320/1280 px üzerinde10 gerçek API ekranı da geçti: [ek kontrol raporu](previews/personnel-phase5/supplemental-report.json). Görüntüler aynı dizinin `supplemental/` altındadır.

| Kontrol | Sonuç / kanıt |
|---|---|
| Frontend |8 ilgili dosyada128 test geçti: StaffMembers, StaffServicesEditor, StaffHoursEditor, BusinessHours, ManagementLayout, URLNavigation, Foundation, Pagination. |
| Sunucu |6 sınıfta54 test geçti; disposable gerçek PostgreSQL/Testcontainers. StaffMemberTests, StaffServiceAssignmentTests, StaffHoursTests, AppointmentAvailabilityTests, AppointmentMoveTests, CustomerBookingPolicyTests. Backend kaynak değişikliği yok. |
| Typecheck / lint / build |Üçü başarılı. Mevcut PostCSS `from` ve500 kB bundle uyarıları devam ediyor; gizlenmedi. |
| Gerçek API |[9 kabul grubu](previews/personnel-phase5/api-report.json): UI create/name/GET,400 validation,409 stale version, iki SQL sayfasında seçim ve taslak koruma, ekleme/kaldırma, saat/geçersiz aralık/kapalı gün, yeniden yükleme, durum/onay/soft-delete,401/403. |
| Uygunluk |[3 grup](previews/personnel-phase5/availability-report.json): yeni sentetik personelin08–20 mesaisi işletme09–19 ile kesişir; kapalı gün hem Owner hem public availability listesini boşaltır; aynı plan geri yüklendiğinde slotlar birebir geri gelir. Mevcut randevuları dışarıda bırakacak saat değişimi409 olarak reddedildi. |
| Kurulum sınırı |[F4→F5 yabancı kayıt](previews/personnel-phase5/foreign-instance-report.json): F5 Owner ile başka yerel kurulumda gerçekten mevcut personel UUID'si için bilgi/hizmet/saat404; F5 cookie'si diğer korumalı kurulumda401. [Ana8080](previews/personnel-phase5/instance-isolation-report.json) dört salt okunur personel GET isteğinde401; ana hesaba giriş yapılmadı. |
| Responsive |[30 normal gerçek API ekranı](previews/personnel-phase5/visual-report.json) + [84 kontrollü uç durum](previews/personnel-phase5/edge-report.json) geçti. Taşma,44 px mobil hedefler, başlık kesilmesi, eşit kompakt saat genişlikleri; ek assertionlar fiyat nowrap/sağ hiza, çakışan aksiyon ve genel form boşluğu sızıntısını kontrol eder. |
| Erişilebilirlik |[84 durumda](previews/personnel-phase5/accessibility-report.json) görünür klavye odağı ve etiketler;1710 etkin metin/yüzey örneğinde en düşük4,99:1. Disabled öğeler normal metin kontrast oranına dahil edilmez. Inline silme/durum onayında ilk eylem odağı ve vazgeçme akışı korunur; yeni modal icat edilmedi. Tam WCAG sertifikası değildir. Son validation renk düzeltmesi ayrıca18 odak/kontrast/geometri durumunda doğrulandı: [validation raporu](previews/personnel-phase5/validation-report.json), [ilgili kontrast](previews/personnel-phase5/validation-accessibility-report.json). |
| Kod/araç |[Kalite kaydı](previews/personnel-phase5/quality-report.json): Impeccable4.5.0 layout ve genel detector0 bulgu. Görsel kompozisyon masaüstü/mobil birlikte incelendi; son toplu düzeltme sonrası doğrulandı. Ponytail incelemesi skill yönergeleriyle elle yapıldı; ayrı otomatik Ponytail tarayıcısı çalıştırılmış gibi sunulmaz. Beş mevcut state/request/validation gövdesinin hash/byte eşitliği doğrulandı. Yeni bağımlılık0. |
| Kaynak/çalışan sürüm |[5194 modül kanıtı](previews/personnel-phase5/source-runtime-report.json): bu daldaki dört React modülünün yeni içerikleri yerel Vite üzerinden sunuldu. API8101 değişmeyen backend imajıdır;8101 kök sayfası Faz5 görsel kaynağı değildir. |
| Ortam koruma |Yerel npipe ve Compose hedefleri doğrulandı. Ana56 tablo içerik özeti,6 eski konteyner ID/imaj/mount/env hash'i, eski ayar/yedek/anahtar hashleri başlangıçla eşit. Ana8080 imajıFaz4 `a47291e4…`, main0e21 değişmedi. F5 yalnız yeni izole tmpfs DB ve sentetik kayıtları değiştirdi. Hetzner/production bağlantısı, deployment, release, yeni migration yok. |

Sonuçların makine özeti: [delivery-report.json](previews/personnel-phase5/delivery-report.json).

## Görsel değerlendirme ve hedef farkları

- Liste artık beyaz, sütunları hizalı yüzey; ad ana bilgi, durum kısa semantik rozet, ayrıntı aksiyonu sağda. Mobilde ad/durum aynı grupta, aksiyon karşısında. Arama ve iletişim bilgileri yoktur; mevcut API desteklemediğinden eklenmedi. Listede hizmet sayısı için satır başına fazladan API çağrısı üretilmedi.
- Oluşturma/profilde kontrollü ana form ile yardımcı bilgi/durum paneli ayrılır. Tek gerçek ad alanı gereksiz ek alanla doldurulmadı. Mobilde başlık ve aktif durum aynı sırada, açıklama altta; ana form sonra durum alanı. Profil route sekmeleri, kirli taslak onayı ve geri odak korunur.
- Hizmetler tek seçim listesi; süre ve ücret net sütunlarda, ücret tek satır/sağda. Seçili satır nötr yüzey ve bordo kenar ile ayrılır. Mobilde kimlik/durum ilk, süre/ücret ikinci satır; on satırlık katalog gereksiz büyük kartlara bölünmez. Pasif mevcut eşleşme kaldırılabilir; yeni pasif eşleşme eklenmez.50 seçili hizmet,100 karakter ad ve999.999,99 TL uç durumları kontrollü yanıtlarla sınandı.
- Saat ekranı aynı WeeklyHoursEditor durum makinesinin Faz4 kompakt sunumunu tekrar kullanır. Personel etiketleri Başlangıç/Bitiş/Çalışmıyor; pasif personelde readOnly. Mobil gün blokları, eşit saat alanları ve açılabilir uygunluk açıklaması var. İşletme saatleri ekranının görünür metni ve bileşimi korunur; ortak sunum seçeneğinin adı `compactLayout` oldu.
- Bağımsız hedef statik olarak daha sade sidebar/hesap, sayfalama ve örnek aksiyon içerir. Gerçek Faz1 kabuğu, Pagination V2 ve disabled/version/error davranışları korunur. Hedefteki solda bazı form aksiyonları gerçek masaüstünde Faz2 ile tutarlı footer'da sağdadır; mobilde soldan başlar. Native time/input/radio çizimi tarayıcıya bağlıdır. Bunlar işlev veya veri değişikliğiyle maskelenmedi.
- Gerçek sunucu Name/Id sıralaması, eski fixture/hedefin oluşturma sırasından farklıdır. Seçili üç hizmetin hangi sayfada göründüğü de bu nedenle farklıdır. TRY ortak biçim yardımcısının sembol konumu korunur. Galeri aynı veri kümesini karşılaştırır, sahte sıralama veya sayı üretmez.
- Toplu son rötuş: mobil profil başlığı/durum aynı satır; hizmet satırları iki bilgi sırası; Personel formlarında genel `form gap` sızıntısı sıfırlandı; açıklama stilinin validation/hata metni rengini bastırması scoped semantik hata kuralıyla giderildi. Hedef ve uygulama tekrar görüntülendi. Önemli açık görsel taşma/çakışma bulunmadı. Genel tasarım onaylandı; son kabulde uygulama kompozisyonu ve CSS korunuyor.

## Değişen kaynaklar ve bakım değerlendirmesi

| Dosya | Amaç |
|---|---|
| `src/Web/src/features/staff/StaffMembers.tsx` ve `StaffMembers.module.css` |Sayfa başlığı, liste, kontrollü form/profil yüzeyleri, mobil hiyerarşi; mevcut okuma/pager korunur. |
| `src/Web/src/features/staff/StaffMemberEditor.tsx` |Ortak Input/Button; alan grubu ve footer; validation/dirty/idempotency/sürüm akışları değişmez. |
| `src/Web/src/features/staff/StaffMemberDetail.tsx` |PageHeader, durum, mevcut route görev sekmeleri, yan durum paneli; mevcut inline onaylar. |
| `src/Web/src/features/staff/StaffServicesEditor.tsx` ve `.module.css` |Hizmet kimliği, süre, fiyat, durum sütunları; mevcut Map/sürüm/pageSize/cancel kuralları. |
| `src/Web/src/features/staff/StaffHoursEditor.tsx` |Ortak kompakt saat sunumuna geçiş. |
| `src/Web/src/components/WeeklyHoursEditor.tsx`, `src/Web/src/features/business/BusinessHours.tsx` |Faz4 sunumunun isimlendirilmiş tekrar kullanımı; ortak saat state makinesi ve F4 metni aynı. Yeni bağımsız saat editörü yok. |
| `src/Web/src/app/ManagementLayout.tsx` |Personel ekranına kendi PageHeader/headingRef desteği; sidebar/topbar tasarımı ve yetki kuralları değişmez. |
| `src/Web/src/features/staff/StaffMembers.test.tsx` |Profil kimlik başlığı assertionı yeni gerçek h1'i doğrular; eski davranış assertionları korunur. |
| `tests/Web.E2E/personnel-v2-fixture.cjs`, `personnel-v2.cjs`, `personnel-v2-edges.cjs`, `personnel-v2-gallery.cjs` |Sentetik veri, gerçek API/geometri, kontrollü durumlar ve galeri. |
| `tests/Web.E2E/appointments-v2-fixture.cjs`, `tests/Web.E2E/README.md` |Mevcut ortak fixture'a yalnız açık5194 yerel origin ve çalıştırma sınırları.5192/5193 korunur. |
| `.github/test-plan.json`, `docs/STATUS.md`, bu rapor ve `previews/personnel-phase5/` |Yalnız ilgili kapsam, kanıtlar ve onay noktası. |

Tam değişiklik yolu envanteri [file-inventory.json](previews/personnel-phase5/file-inventory.json) içindedir. Status/layout/link/token kalıpları mevcut sistemden kullanıldı; yeni Badge veya Modal bileşeni varmış gibi davranılmadı. Ortak haftalık editörün kopyası, yeni tablo framework'ü veya spekülatif profil altyapısı eklenmedi.

## Deneme hataları ve açık sınırlar

İlk E2E denemelerinde `Hizmetler` seçicisi global menü ile profil sekmesini karıştırdı; seçici görev navigasyonuna daraltıldı. Yeni personelin saatleri başlangıçta kapalıdır; test açık saat alanını var saymak yerine kapalı günü açacak şekilde düzeltildi. Yoğun çekim staff-management30/dakika limitine ulaştı; backend limiti değiştirilmedi, görsel seri başına61 saniye ve genişlikler arasında20 saniye bekleme konuldu. Son raporlar yalnız tamamlanan başarılı son koşulardır; başarısız koşular ürün başarısı olarak sayılmadı.

Safari/gerçek iOS ve NVDA yapılmadı. Chromium geometri/odak/kontrast taraması tam ekran okuyucu veya tüm WCAG kabulü değildir. PostCSS `from` ve büyük JS bundle uyarıları kalite backlog'unda. Canlı SMS/e-posta/OTP dış sağlayıcı gönderimi yapılmadı; ilgili backend kaynakları ve sözleşmeleri değişmedi, bu durum canlı teslimat kabulü olarak sunulmaz. Önceki Faz4 üç tablo farkının tarihsel istemci atfı belirsiz kalır; bu fazda geçmişe yönelik açıklama veya veri düzeltmesi yapılmadı.

Kullanıcı son kabulden sonra scoped commit/push ve main hedefli PR oluşturulmasını yetkilendirdi. PR henüz merge edilmez, main ve ana8080 güncellenmez. Son head SHA/PR/uzak CI teslim kapısı GitHub ve `.local/personnel-v2-final/pr-delivery.json` kaydından doğrulanır; başarılı kayıt olmadan uzak teslim hazır sayılmaz. Faz6 başlamadı; sıradaki onay PR merge içindir.


## Faz5 son kabul ve PR hazırlığı — 08.11.2026

Kullanıcı mevcut kompozisyonları onayladı. Son kabulde uygulama `.tsx`/CSS kaynakları yeniden tasarlanmadı ve değiştirilmedi. Son görsel taramada mobil10 satırlık hizmet sayfaları, seçili satırlar, kaydetme/pager sırası, sekmeler, kapalı gün alanları, uzun adlar ve onay aksiyonlarında önemli yeni kusur bulunmadı. Impeccable layout/operate yönergeleriyle masaüstü/mobil birlikte incelendi; layout ve genel kaynak detector sonucu0. Ponytail skill ile çağırıcılar/tekrar kullanım/5 değişmeyen state-request gövdesi elle ve hash kontrolleriyle incelendi; ayrı otomatik Ponytail motoru iddia edilmez.

Bu teslim için128 web ve54 gerçek PostgreSQL testi, typecheck/lint/build tekrar geçti.30 normal gerçek API görüntüsü ve84 kontrollü durum yeniden üretildi. Önceki hedef/başlangıç kayıtları korunur;90 karşılaştırma PNG'sinin fiziksel genişlikleri eşit viewport şartına karşı doğrulanır. Son başarı bildirimleri gerçek yerel API yanıtından çekildi; production veya müşteri kabulü değildir.

[Ek gerçek API son kabul raporu](previews/personnel-phase5/final-api-report.json) masaüstü1440 ve mobil390 üzerinde10/20 kayıt seçimi, aktif sayfa,11–12 aralığı, pageSize değişince sayfa1; mobil kirli profil sekmesinde reddetme/kabul etme ve backend'de adın değişmemesi; klavyeyle pasif mevcut hizmet seçimini kaldırıp geri seçebilme; yeni sentetik kayıtta aktif hizmeti atayıp pasifleştirme, mevcut ilişkiyi koruma200/kaldırma200/yeni pasif eşleşme409; yeni eşleşmenin UI'da disabled olması; gerçek başarı bildirimi ve disabled kaydetmenin altı genişlikte geometri kabulünü içerir. Oluşturulan ek personel/hizmet kayıtları test sonunda yalnız kendi ID'leriyle soft-delete edilir.

Ek sayfalama testinin ilk denemesinde URL değişimi sonrası DOM verisi hazır varsayıldığı için0 satır görüldü. Uygulama davranışı zayıflatılmadı: test gerçek GET200 yanıtı ve beklenen10/2/12 DOM satırı oluşmasını bekleyecek şekilde düzeltildi; aynı sert sayım assertionları iki genişlikte geçti. Başarısız ilk deneme başarılı kabul gibi sayılmadı.

Mevcut PostCSS/bundle uyarıları ve Safari/gerçek iOS/NVDA sınırlamaları devam eder. Backend/API/migration/env/secret/deploy değişikliği yok. Ana8080 Faz4, main0e21 korunur. Bu görev yalnız scoped commit/push/main hedefli PR ve son head CI doğrulamasına yetkilidir; merge, main/8080 güncellemesi ve Faz6 kapsam dışıdır. Kesin commit/PR/CI kapanışı GitHub ve `.local/personnel-v2-final/pr-delivery.json` kaydından doğrulanır.
