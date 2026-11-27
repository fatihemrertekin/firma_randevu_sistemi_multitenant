# Çalışan Hesapları Paket 6 — Bütünleşik kabul

İncelenen ürün tabanı `761018a6d0b9956bbf6fdee52174b5f631c94df8`. Bir kurulum bir işletmeye ait. Çalışan hesabı `AppUser` üzerinde yaşayan bir oturum ve izin kaydıdır. Hizmet veren `StaffMember` ile zorunlu bağlantısı bulunmaz. Randevu yetkisi verilen hesap işletmedeki uygun personellerin randevularını işletebilir.

## Nihai Owner/Staff matrisi

| İzin | Owner | Staff için ek koşul | Arayüz ve veri kapsamı |
| --- | --- | --- | --- |
| `AppointmentRead` | MFA | MFA | Günlük ve haftalık ajanda, tüm personel filtresi, randevu ayrıntısı. |
| `AppointmentCreate` | MFA | MFA ve `AppointmentRead` | Yeni randevu düğmesi ve formu. Aktif hizmet seçimi, uygun personel, müsaitlik ve müşteri bilgisi girişi. |
| `AppointmentConfirm` | MFA | MFA ve `AppointmentRead` | Süresi dolmamış bekleyen randevuyu onaylama. |
| `AppointmentCancel` | MFA | MFA ve `AppointmentRead` | Bekleyen talebi reddetme veya başlamamış onaylı randevuyu iptal etme. |
| `AppointmentComplete` | MFA | MFA ve `AppointmentRead` | Başlamış onaylı randevuyu tamamlandı olarak işaretleme. |
| `AppointmentNoShow` | MFA | MFA ve `AppointmentRead` | Başlamış onaylı randevuyu gelmedi olarak işaretleme. |
| `AppointmentReschedule` | MFA | MFA ve `AppointmentRead` | Tarih ve saat değişebilir. Personel değişikliği ayrıca `AppointmentReassign` gerektirir. |
| `AppointmentReassign` | MFA | MFA ve `AppointmentRead` | Aynı gün ve saatte uygun personele atama. Zaman değişikliği ayrıca `AppointmentReschedule` gerektirir. |
| `CustomerPhoneRead` | MFA | MFA ve `AppointmentRead` | Ayrıntı ve ilgili yazma yanıtında tam numara. Günlük ve haftalık liste DTO’ları telefon içermez. |
| `PersonnelRead` | MFA | MFA | Personel listesi, profil, atanmış hizmetler ve çalışma saatleri salt okunur. |
| `ServiceRead` | MFA | MFA | Hizmet listesi, detay, fiyat ve süre salt okunur. |

Owner için hesap durumunun etkin olması ve ilgili sürüm, randevu, mesai, çakışma, abonelik ve CSRF kuralları geçerlidir. Staff için listedeki iznin de Owner tarafından verilmesi gerekir. Hiçbir operasyon izni diğer operasyon iznini açmaz. Randevu işlemi seçildiğinde panel `AppointmentRead` bağımlılığını ekranda gösterir ve API eksik bağımlılığı reddeder. Bu mantık 11 bilinen iznin 2.048 kombinasyonundan 1.028’ini geçerli kılar. Ajanda izni yokken yalnız `PersonnelRead` ve `ServiceRead` kombinasyonları kalır. MFA tamamlanana kadar operasyon izinleri kullanılmaz.

İşletme profili ve logosu, genel çalışma saatleri, rezervasyon ayarları, ticari tanım yazmaları, kullanıcı daveti ve yetkilendirmesi, WhatsApp ayarları, abonelik ve ödeme özeti, değişiklik kayıtları, Excel dışa aktarımı ve randevu başına hatırlatma yönetimi Owner sınırındadır. Staff kendi kimlik ve parola ekranına erişebilir. `/api/subscription/access` yazma kısıtı için tek bir boolean döndürür. Abonelik dönemleri ve tutarlar `/api/subscription` üzerinden Owner’a sunulur.

## Frontend rota ve API eşlemesi

| Rota veya işlem | API | Backend ve veri sınırı |
| --- | --- | --- |
| `/yonetim/randevular`, `?gorunum=hafta`, `/:id` | `GET /api/appointments/`, `/week`, `/{id}`, `/staff-filter` | Read izni, ayrı kurulum DB’si, telefonu ayrıntıda koşullu döndürme. |
| `/yonetim/randevular/yeni` | `POST /api/appointments/`, `GET /availability`, `/creation-services`, `/creation-services/{id}`, `/creation-staff` | Oluşturma ve görüntüleme izinleri birlikte. Dar seçim verileri katalog yönetimi açmaz. Bekleyen kayıt oluşturma ucu `POST /pending` Owner’a özel. |
| Randevu ayrıntısı durum düğmeleri | `POST /api/appointments/{id}/confirm`, `/cancel`, `/complete`, `/no-show` | İşlem izni ve `AppointmentRead`, aktör/izin kilidi, CSRF, kayıt sürümü ve durum kuralları. |
| `/yonetim/randevular/:id/tasi` | `GET /api/appointments/{id}/move-availability`, `/move-staff`, `POST /move` | Gerekli yetki kilitli güncel kayıt ile talep karşılaştırılarak belirlenir. Tekrarda ilk işlemin taşıma snapshot’ı ve güncel izinler kullanılır. Personel seçim ucu yalnız atama izniyle açılır. |
| `/yonetim/personel`, `/:id`, `/:id/hizmetler`, `/:id/saatler` | `GET /api/staff-members/`, `/{id}`, `/{id}/assigned-services`, `/{id}/hours` | `PersonnelRead`, salt okuma. Tam atama düzenleyicisi ve yazma uçları Owner’a özel. |
| `/yonetim/hizmetler`, `/:id` | `GET /api/services/`, `/{id}` | `ServiceRead`, salt okuma. `/yeni`, `/:id/duzenle` ve API yazmaları Owner’a özel. |
| `/yonetim/calisan-erisimleri` | `/api/staff-accounts`, `/api/staff-invitations`, `/api/staff-password-resets` | Listeleme ve yönetim MFA’lı Owner’a özel. Davet kabulü ve parola sıfırlama tamamlaması süreli, hesaba bağlı kimlik akışları. |
| `/yonetim/hesap`, `/giris`, `/calisan/davet-kabul`, `/calisan/parola-yenile` | `/api/auth/*`, kabul ve sıfırlama uçları | Kendi hesabı. MFA kurulumunun açılması operasyon izni sağlamaz. Kurtarma kodu işlemleri MFA ister. |

Kaynak kontrolleri `StaffPermissions.cs`, `StaffPermissionNames.cs`, `IdentityStartupExtensions.cs`, `StaffReadAuthorization.cs`, `OwnerMutationAuthorization.cs`, randevu endpoint sınıfları, `routes.ts` ve ilgili ekranlara dayanmaktadır. Ayrı operatör uygulamasının abonelik mutasyonları Staff panelinin rota alanına dahil değildir.

## Güvenlik ve veri gizliliği

| Denetim | Kabul koşulu | Kanıt türü |
| --- | --- | --- |
| Staff kendi veya başka hesabın yetkisini yönetemez | Hesap listeleme, davet, sıfırlama kodu ve izin değişikliği MFA’lı Owner politikasıyla korunur | Kayıtlı rota metadatası ve kimlik regresyonları |
| Menü gizleme ve doğrudan erişim | Menü, rota ve API kapıları bağımsız çalışır. Salt okuma izinleri tanım yazmalarını açmaz | React, gerçek API ve rota envanteri |
| MFA tamamlanmadan operasyon | Ajanda ve işlemler reddedilir. Kendi kimlik akışının izinleri operasyon kapsamını açmaz | MFA öncesi ve sonrası gerçek oturum |
| Eski oturum, izin iptali ve pasifleştirme | Açık veya bekleyen Staff oturumunun sonraki yazması reddedilir. Yetkili yeni oturum yalnız güncel izinleri alır | Aynı kullanıcı kilidi, oturum iptal testi ve gerçek PostgreSQL yarışı |
| CSRF, sürüm ve tekrar | Eksik doğrulama veya eski sürüm reddedilir. Aynı komut sonuç çoğaltmaz ve aynı anahtar farklı içerikle kullanılamaz | İlgili gerçek PostgreSQL regresyonları |
| Eşzamanlı randevu ve taşıma | Çakışma ve sürüm denetimi transaction içinde. Taşımanın gerekli izinleri istemcinin eski değerlerine bağlı değildir | PostgreSQL kilidi, exclusion constraint ve taşıma regresyonları |
| İşletme izolasyonu | Ayrı DB’lerde aynı API rotaları yalnız yerel kaydı görür. Çerez başka kurulumda oturum açmaz | İki uygulama, ayrı PostgreSQL, ayrı anahtar volume’ları ve değişiklik öncesi/sonrası tablo özetleri |
| Telefon gizliliği | Liste ve seçim DTO’larında telefon alanı yok. Ayrıntı, oluşturma, durum, taşıma ve tekrar yanıtında güncel telefon izni uygulanır | DTO projeksiyonu, gerçek yanıtlar ve regresyonlar |
| Seçim verisinin sınırı | Yardımcı personel uçları kimlik, ad ve aktiflik verir. Hizmet seçimi işlem için gereken süre ve fiyatı verir. Yetki ayrı katalog ekranını açmaz | Rota politikaları ve gerçek JSON sözleşmesi |
| Geçmiş ve aktör | Kullanıcı hesabı, zaman, randevu ve işlem türü kaydedilir. Müşteri telefonu denetime kopyalanmaz | Audit SQL’i, Owner zaman çizelgesi ve izole veritabanı |

## Migration ve canlıya geçiş için geri dönüş önerisi

Paket 1–5 şema sırası `StaffAccountPermissions`, `StaffAppointmentCreationAudit`, `StaffAppointmentStatusAudit` ve `StaffAppointmentMoveAudit`. Paket 2 aktif okuma kapılarını ekledi. Paket 2 şema değişikliği içermedi. Taşıma migration’ı eski hareket komutlarına nullable geçmiş alanları ekler ve yeni denetim tipini tanımlar.

Canlı geçiş ayrı onay gerektirir. Yazmaları durdurduktan sonra veritabanı ve Data Protection anahtar yedeğinin geri yüklenebilirliğini sentetik bir kopyada ölçün. Uyumlu imajı ve migration betiğini sabitleyin. İleri migration, sağlık ve sentetik Owner/Staff duman testleri sonrasında yazmaları açın. İzin veya taşıma geçmişi oluştuğunda aşağı migration korumaları bu geçmişin silinmesini engeller. İleri düzeltme tercih edilir. Önceki anlık yedeğe dönülmesi gerekiyorsa geçiş sonrası yazıların etkisi ayrıca onaylanmalıdır.

İki izole PostgreSQL kurulumunda temiz 43 migration ve 39→43 geçişi çalıştı. Yükseltmeden önceki 55 tablonun içerik özeti korundu. Sentetik tarihsel randevu, personel, hizmet ve denetim kaydı geçişten sonra bulundu. 39→43 betiğinin ikinci çalıştırılması aynı veri özetini verdi. Temiz ve yükseltilmiş kurulumun şema ve uygulama yetkileri eşleşti. Uygulama rolünün audit INSERT izni korunurken UPDATE ve DELETE kapalı kaldı.

## Kesinleşen temel kontroller

- Paket 5 onaylı kaynakla squash merge edildi. Birleşen `main` ile PR başındaki kaynak ağacı eşleşiyor. [PR #275](https://github.com/fatihemrertekin/firma_randevu_sistemi/pull/275) · [Main CI](https://github.com/fatihemrertekin/firma_randevu_sistemi/actions/runs/44958766451)
- TypeScript, lint ve üretim derlemesi geçti. 34 dosyadaki **586 frontend testi** geçti. .NET derleme, biçim kontrolü ve EF model uyumu başarılı.
- ASP.NET Core endpoint metadatası **112 kayıt** verdi. İzin değişimi ve hesap pasifleştirme sırasında sırada bekleyen taşıma senaryoları dahil **3/3 ek kabul** başarılı. Her iki yarışta randevu sürümü, zamanı ve audit sayısı değişmedi. [Tam rota listesi](staff-account-api-inventory.md)
- İki gerçek yerel uygulamanın randevu, zaman bloğu, işlem komutu, grant ve audit özetleri karşılaştırıldı. Diğer kurulumun oturumu ile kimliği kabul edilmedi. Her iki kurulumun veri özeti değişmedi.
- Impeccable tipografi ve yerleşim taraması deterministik bulgu vermedi. Ponytail incelemesi ortak izin politikalarını, hesap kilidini, idempotency ve DTO projeksiyonunu izledi. Görsel incelemede taşıma ile yeniden atamayı sonraki sürüme bırakan ortak davet ve izin düzenleme açıklaması düzeltildi. İzin kuralları ve API kodu korunuyor. Regresyon testi iki iznin bağımsız seçildiğini ve ajanda bağımlılığını doğruluyor. Son üretim derlemesinde iki ilgili frontend dosyasındaki 29 test geçti. Gerçek API ile çalışan tarayıcıda davet ve mevcut hesap izinleri 320, 390 ve 1440 px’te doğrulandı. Gerçek Chrome %200 görünümünde belge ve görünüm genişliği 712 CSS px olarak eşleşti.

Üretim derlemesindeki PostCSS `from` uyarısı ve 609,33 kB JavaScript paketi uyarısı devam ediyor. Kurulum komutu mevcut bağımlılık ağında 9 orta düzey npm uyarısı bildirdi. Üretim bağımlılıklarını kapsayan `npm audit --omit=dev` çalışması sıfır bildirim verdi.

| Yerel sunucu grubu | İlk koşu | Tekrar |
| --- | ---: | --- |
| Randevu ve Staff ana iş akışı | 175/175 | — |
| Kimlik, sağlık ve katalog | 62/63 | 1/1 |
| Ajanda, uygunluk, veri ve hatırlatma | 74/74 | — |
| API metadatası ve yeni bekleyen işlem yarışları | 3/3 | — |
| Toplam | **314/315** | İlk koşuda kalan tek test geçti |

İlk koşudaki tek hata `HealthEndpointsTests.RootServesBuiltWebPage` idi. Test, üretim web çıktısı hazırlanmadan başladığı için `wwwroot` bulunamadı ve 404 döndü. Derleme tamamlandıktan sonra aynı test geçti. Test beklentisi, uygulama kodu ve dağıtım ayarı değiştirilmedi.

## Bütünleşik gerçek API ve veri sonuçları

- İzole kurulumlar `127.0.0.1:8150` ve `:8151` üzerinde aynı `main` üretim derlemesini kullandı. PostgreSQL ve Data Protection volume’ları, hesaplar, personeller ve randevular ayrıldı. API konteynerlerinin dış ağa erişimi kapalıydı.
- Owner daveti, MFA öncesi reddetme, MFA’lı giriş, günlük/haftalık okuma, oluşturma, bekleyen randevuyu onaylama, iptal ve üç taşıma izin birleşimi gerçek Compose API’sinde geçti. Tamamlandı ve Gelmedi geçişleri gerçek PostgreSQL kullanan kontrollü saatli sunucu regresyonunda çalıştırıldı.
- İlk kurulumda dört randevu, bir çalışan oluşturma kaydı, bir onay, bir iptal ve üç taşıma kaydı doğrulandı. Beş izin geçmişi satırı ve bir kapatma kaydı oluştu. İkinci kurulumda tarihsel audit kaydı ve iki bağımsız randevu korundu.
- Başka kurulumun çerezi 401, yabancı randevu kimliği 404 döndürdü. Her iki kurulumun randevu, zaman bloğu, işlem komutu, audit ve izin tabloları özeti değişmedi.
- İşlem sonrası telefon alanı güncel izne göre döndü. Salt görüntüleyen hesapta ayrıntı ve listelerde telefon alanı görülmedi. Eskimiş oturumla istek reddedildi ve yeniden girişte yalnız güncel izin görüldü.
- Bir test veritabanı durduğunda ilgili gerçek readiness ucu 503, liveness 200 verdi. Diğer kurulumun readiness ucu 200 kaldı. Veritabanı yeniden başladıktan sonra readiness 200 oldu. Yönetim arayüzünün 503 mesajı ayrıca kontrollü tarayıcı yanıtıyla sınandı.
- Yeni taşıma geçmişi oluşturulduktan sonra 43→42 geri alma komutu reddedildi. Reddin öncesi ve sonrası şema geçmişi ile veri özeti aynı kaldı.
- WhatsApp durum ve zamanlama senaryoları sahte sağlayıcıyla çalıştı. İki Compose kurulumunda WhatsApp işi, gönderim denemesi ve teslim olayı sayısı sıfır kaldı.

## Görsel ve erişilebilirlik kabulü

| Kontrol | Sonuç |
| --- | --- |
| Chrome | 320, 360, 390, 768, 1024, 1440, 1920 px ve kimlik ekranları dahil 100 ölçüm. |
| Yerel WebKit | Altı Owner/Staff ekranı, 320 ve 390 px’te 12 ölçüm. |
| Gerçek Chrome %200 | Tarayıcı ayarı ve cihaz piksel oranı ile doğrulanan altı ölçüm. |
| Yatay taşma | 118 ölçümde belirlenen 1 CSS px toleransı aşılmadı. |
| Dokunma ve kontrast | 724 mobil kontrol örneği en az 44×44 CSS px. 2.756 metin örneğinde minimum kontrast 4,99:1. |
| Klavye | İptal diyaloğu Vazgeç’e odaklandı. Tab, Shift+Tab, Escape ve başlatan düğmeye görünür odak dönüşü geçti. |
| Boş, yükleniyor, hata | Gerçek API ile boş ve gecikmeli ajanda. Kontrollü tarayıcı yanıtıyla 503 uyarısı. |

- Owner erişim ve izin düzenleme [mobil](previews/staff-access-package-6/owner-calisan-390.png), [masaüstü](previews/staff-access-package-6/owner-izin-editoru-1440.png)
- Staff ajandası [masaüstü](previews/staff-access-package-6/staff-ajanda-1440.png), [haftalık mobil](previews/staff-access-package-6/staff-hafta-390.png), [gerçek Chrome %200](previews/staff-access-package-6/staff-hafta-chrome-zoom200.png)
- Staff taşıma [masaüstü](previews/staff-access-package-6/staff-tasi-1440.png), [sabit saatle yeniden atama WebKit](previews/staff-access-package-6/staff-sabit-saat-webkit-390.png)
- [Klavye ile iptal onayı](previews/staff-access-package-6/staff-iptal-klavye-390.png), [MFA istemi](previews/staff-access-package-6/staff-mfa-390.png), [503 gösterimi](previews/staff-access-package-6/staff-hata-390.png)

## Açık bulgular ve hazır olma

Kapsanan kaynak, gerçek API ve regresyon kontrollerinde P0/P1 yetki yükseltmesi, işletmeler arası sızıntı veya telefon sızıntısı gözlenmedi. İki görsel performans bulgusu açık kalıyor:

| Öncelik | Bulgular | Sonraki kabul |
| --- | --- | --- |
| P2 | Owner Çalışan Erişimleri ilk yüklemesinde Chrome 390 px’te CLS 0,205861. 320 px’te 0,143530. | Hesaplar ve davetlerin yüklenme aşamalarında kayma kaynağını ayırın ve sabit geometriyi aynı veriyle test edin. |
| P2 | Staff taşıma formunda Chrome 320 px’te CLS 0,122779. 360 px’te 0,106265. | Randevu ayrıntısı ve uygun saatlerin yükleme sırasını ölçüp yeri önceden ayrılmış formu doğrulayın. |

Ölçülen CLS değerleri mevcut ürün tabanına aittir. WebKit’te Layout Instability ölçümü doğrulanmadı. Fiziksel iPhone Safari, NVDA ve VoiceOver kabulü açık. Test kanıtları teknik pilot hazırlığını destekliyor. Canlıya geçiş için ayrı onay, gerçek ortamla uyumlu yedek/geri dönüş provası ve fiziksel kabul gerekiyor. Ana 8080 konteyneri, imajı ve volume bağlantıları ile 58 paralel dosyanın durumu korundu.
