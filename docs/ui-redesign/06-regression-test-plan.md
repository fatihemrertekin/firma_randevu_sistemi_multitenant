# Firma Randevu V2 — Regresyon ve kabul planı

> GÖREV 2 eki: [galeri kontrolü](previews/preview-checks.json) yalnız bağımsız taslak HTML render kanıtıdır; production UI/gerçek API testlerinin yerine geçmez. GÖREV 1 belge kontrol sonuçları tarihsel kayıttır; güncel taslak kalite kaydı [13](13-visual-consistency-checklist.md) içindedir.

Tarih: 06.11.2026. **Gelecek uygulama için plan; aşağıdaki uygulama/DB/tarayıcı testleri bu analiz oturumunda çalıştırılmadı.** Mevcut test dosyalarının bulunması veya tarihsel yeşil sonuç, V2'nin test edildiği anlamına gelmez. Bu görevin salt belge kontrolleri en sondadır.

## 1. Test seçimi ilkesi

Gerçek diff + çağıranlar + korunacak sözleşme test kapsamını belirler. Küçük ekran CSS'inde ilgili web grubu; ortak token/global/layout değişikliğinde bütün gerçek web tüketicilerinin açık birleşimi. Otomatik tam backend/DB/yük testi yoktur. Güvenlik/transaction/uygunluk/ödeme gibi kritik akışlarda mevcut gerçek PostgreSQL/sentetik API kabulü korunur; jsdom veya mock yanıt bunların yerine geçmez.

Ürün diff'inde [test-plan.json](../../.github/test-plan.json) açık `web` dosyaları, `server` sınıfları, ilgili çağıranlar ve gerekçeyle güncellenir; wildcard veya “tüm ilgili testler” ifadesi yeterli değildir. [ci_scope.py](../../.github/scripts/ci_scope.py), [test_ci_scope.py](../../.github/scripts/test_ci_scope.py) ve [CI](../../.github/workflows/ci.yml) mevcut kapıları belirler. Normal branch push CI beklenmez; PR güncel head ve birleşme main sonucu ayrı doğrulanır.

Ortak DB/kimlik/startup kodunu değiştirmek gerekirse mevcut yetki bu görsel kapsamı aşar: önce geniş testin nedeni, açık kapsamı ve tahmini süresi sunulur, kullanıcı onayı beklenir. Örnek öneri (ölçülmemiş süre aralığı): kimlik/oturum etkisinde W01/W06/W08 + S01/S05/S06 ve gerçek Owner/Staff/operator kabulü için yaklaşık 30–60 dakika, ortam hazırlığına göre güncellenir. Burada izin talebi veya test çalıştırma yoktur.

## 2. Mevcut web test dosyaları: kesin seçim grupları

Tablolardaki adlar `src/Web/src/` altındadır. Grup kodları yalnız bu belgedeki kısaltmadır; CI JSON'a grup adı yazılmaz, **aşağıdaki gerçek dosya yolları** tek tek yazılır. Toplam 30 mevcut Vitest dosyasıdır.

| Grup | Mevcut test dosyaları | Kapsadığı bağlı yüzey |
| --- | --- | --- |
| W01 ortak oturum/gezinme (4) | `App.test.tsx`; `app/api.test.tsx`; `app/ManagementLayout.test.tsx`; `app/URLNavigation.test.tsx` | Normal giriş kapısı/menü/URL/CSRF/guard; shared değişiklikte ilk kapı |
| W02 işletme/personel (5) | `features/business/BusinessProfile.test.tsx`; `features/business/BusinessHours.test.tsx`; `features/staff/StaffMembers.test.tsx`; `features/staff/StaffHoursEditor.test.tsx`; `features/staff/StaffServicesEditor.test.tsx` | Profil, hafta, personel bilgi/durum ve hizmet seçimi |
| W03 hizmet/politika/audit/para (4) | `features/services/Services.test.tsx`; `features/booking-policy/BookingPolicy.test.tsx`; `features/audit/AuditLog.test.tsx`; `app/money.test.tsx` | Form, fiyat, sürüm, audit cursor |
| W04 randevu (5) | `features/appointments/Appointments.test.tsx`; `features/appointments/AppointmentChoices.test.tsx`; `features/appointments/appointmentsApi.test.tsx`; `features/appointments/AppointmentReminder.test.tsx`; `features/appointments/AppointmentExport.test.tsx` | Liste/hafta/form/taşıma/durum ve seçim/reminder/XLSX istemcisi |
| W05 public (1) | `features/public-booking/PublicBooking.test.tsx` | Wizard/OTP/sonuç/iptal/erişim kanıtı |
| W06 kimlik ve çalışan erişimi (7) | `features/auth/PasswordChange.test.tsx`; `features/auth/PasswordReset.test.tsx`; `features/auth/OwnerSelfServiceReset.test.tsx`; `features/auth/OwnerRecoveryEmail.test.tsx`; `features/staff/StaffAccounts.test.tsx`; `features/staff/StaffInvitations.test.tsx`; `features/staff/StaffPasswordReset.test.tsx` | Parola/kanal/davet/kod/hesap eylemleri |
| W07 abonelik/readiness (3) | `features/subscriptions/Subscription.test.tsx`; `features/subscriptions/SubscriptionNotice.test.tsx`; `features/auth/AuthReadiness.test.tsx` | Salt okunur erişim/abonelik/oturum hazır olma |
| W08 operatör (1) | `features/subscription-operator/SubscriptionOperator.test.tsx` | Ayrı giriş/MFA, firma seçimi ve mali state regresyonu |

MFA/kurulum/kurtarma ekranlarının web kapsamı ayrıca App/AuthReadiness/URLNavigation içindeki mevcut senaryolar üzerinden seçilir; dosya adı var diye her güvenlik dalının test edildiği varsayılmaz. Yeni görsel durumun anlamlı testi eksikse aynı feature testine eklenir. Piksel ölçülerini kopyalayan onlarca birim test yazılmaz.

## 3. Sunucu test sahipleri ve kullanım koşulları

Dosyalar `tests/Server.Tests/` altındadır. Bunlar ihtiyaç halinde gerçek sınıf adları doğrulanıp `.github/test-plan.json` içine açık listelenir. Bir gruptaki bütün sınıfları her UI değişikliğinde çalıştırmak gerekmez; ilgili kritik davranışı koruyan en küçük birleşim seçilir.

| Grup | Mevcut test dosyaları | Ne zaman gerekli |
| --- | --- | --- |
| S01 normal kimlik | `AuthReadinessTests.cs`, `OwnerSessionTests.cs`, `RememberMeTests.cs`, `OwnerMfaTests.cs`, `OwnerMfaRecoveryTests.cs`, `OwnerPasswordTests.cs`, `OwnerPasswordResetTests.cs`, `OwnerSelfServiceResetTests.cs`, `OwnerRecoveryEmailTests.cs`, `IdentitySmtpTests.cs` | Auth/MFA/password/recovery/rememberMe form veya sözleşme akışı; gerçek oturum ve kanal reddi |
| S02 liste/hafta/export | `AppointmentListTests.cs`, `AppointmentWeekTests.cs`, `AppointmentExportTests.cs` | Tarih/filtre/pagination/hafta/XLSX çağrıları |
| S03 randevu mutasyon/kurallar | `AppointmentTests.cs`, `AppointmentAvailabilityTests.cs`, `AppointmentStorageTests.cs`, `AppointmentBufferTests.cs`, `AppointmentMoveTests.cs`, `AppointmentPendingTests.cs`, `AppointmentStatusTests.cs`, `AppointmentReminderTests.cs` | Oluştur/taşı/onay/iptal/tamamla/gelmedi/reminder akışını yeniden düzenlerken ilgili sınıf; yarış/constraint kanıtı gerçek DB |
| S04 işletme/tanımlar | `BusinessProfileTests.cs`, `BusinessHoursTests.cs`, `StaffMemberTests.cs`, `StaffHoursTests.cs`, `StaffServiceAssignmentTests.cs`, `ServiceDefinitionTests.cs`, `DefinitionDeletionTests.cs`, `StaffActivationTests.cs`, `BookingPolicyTests.cs`, `AuditLogTests.cs` | İlgili yönetim formu, pasifleştirme/silme, sürüm ve audit |
| S05 çalışan erişimi | `StaffAccountTests.cs`, `StaffInvitationTests.cs`, `StaffPasswordTests.cs`, `StaffPasswordResetTests.cs` | Hesap/davet/aktivasyon/reset UI mutasyonları ve Staff yetki sınırı |
| S06 abonelik/operatör | `SubscriptionTests.cs`, `SubscriptionAccessTests.cs`, `SubscriptionLedgerTests.cs`, `SubscriptionOperatorTests.cs`, `SubscriptionTargetsTests.cs`, `SubscriptionTargetLedgerTests.cs`, `SubscriptionTargetSummariesTests.cs` | Read-only/ödeme kayıt/hedef seçimi/yanıt kaybı ve hedef izolasyonu |
| S07 public/OTP/erişim | `PublicBookingTests.cs`, `PublicBookingPageTests.cs`, `BookingVerificationTests.cs`, `PublicAppointmentTests.cs`, `PublicAppointmentAccessTests.cs`, `CustomerBookingPolicyTests.cs`, `BookingSmsBudgetTests.cs`, `BookingHmacBindingTests.cs` | Müşteri akışını yeniden düzenlerken seçim, verification, kayıt, tek-randevu erişimi/iptal, limit/kapalı gönderim |
| S08 uygunluk sınırı | `WeeklyBreakTests.cs`, `DateCalendarTests.cs` | Mola/istisna/izin veya gün sınırı gösterimini etkileyen değişiklik/şüphe varsa; mevcut olmayan yönetim ekranı eklemek için değil |

Netgsm adaptörlerine dokunulmadığı sürece `NetgsmBookingSmsDeliveryTests.cs` ve `NetgsmAppointmentReminderDeliveryTests.cs` UI palet değişikliğinin zorunlu testi değildir. Gerçek taşıyıcı gönderimi bu planın hiçbir kapısında yoktur. SMTP de sahte/yerel transport ile doğrulanır.

## 4. Çalıştırma biçimi ve ön koşullar

Bu komutlar gelecek uygulama içindir; **şimdi çalıştırılmış sonuç değildir**. Mevcut bağımlılıklar değişmediyse gereksiz yeniden kurulum yapılmaz. Kaynak: [package.json](../../src/Web/package.json), [CI](../../.github/workflows/ci.yml), [E2E README](../../tests/Web.E2E/README.md).

Örnek dar web kapısı, depo kökünden PowerShell (yalnız örnek seçime ait testler):

```powershell
Push-Location src/Web
npm.cmd ci --ignore-scripts
npm.cmd run typecheck
npm.cmd run lint
npm.cmd test -- src/features/services/Services.test.tsx src/app/URLNavigation.test.tsx
npm.cmd run build
Pop-Location
```

Ortak tokenlarda örnekteki iki test yerine W01–W08'deki 30 yol açık yazılır. İki statik giriş ortak stili tükettiği için operatör paketlemesi ayrıca `src/Web` içinde `npm.cmd run build -- --mode operator` ile doğrulanır. Build'ler `wwwroot` çıktısını değiştirir; bu analiz görevinde bu nedenle de çalıştırılmaz.

Sunucu kapısı gerektiğinde CI'nın mevcut xUnit sınıf seçimini kullanır; örnek:

```powershell
dotnet restore FirmaRandevu.slnx --locked-mode
dotnet build FirmaRandevu.slnx --no-restore
dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.AppointmentWeekTests -class Server.Tests.AppointmentListTests
dotnet format FirmaRandevu.slnx --verify-no-changes --no-restore
```

Sınıf namespace'i/runner komutu uygulama görevinde gerçek test kaynağı ve güncel CI'dan kontrol edilir; kör `dotnet test` ile bütün DB testlerine genişlenmez. Testcontainers/PostgreSQL için gerekli Docker hazır olmalı; bu plan Docker'ı başlatmaz.

### Gerçek tarayıcı kabulü

| Mevcut araç | Ön koşul / komut | Sınır |
| --- | --- | --- |
| [navigation.cjs](../../tests/Web.E2E/navigation.cjs) | Ayrı boş sentetik `127.0.0.1:8092`, local e-posta ve test Owner; E2E bağımlılıkları hazır; `node tests/Web.E2E/navigation.cjs` | Gerçek API/MFA/CSRF; tekrar çalıştırma fikstür hazırlığı ister; ana 8080'e yazmaz |
| [minimal-navigation.cjs](../../tests/Web.E2E/minimal-navigation.cjs) | Navigation betiğinin MINIMAL_TEST kipi üzerinden; ilgili bağlam/hesap/veri setup'ını dış betik sağlar | Tek başına genel `node minimal-navigation.cjs` komutu değildir; 21 hizmet/hesap gibi test verisi hazırlar |
| Navigation mevcut ek kipleri | `$env:T04_TEST='true'`; `$env:MENU_TEST='true'`; gerekiyorsa `$env:MINIMAL_TEST='true'`; sonra navigation.cjs | Yalnız izole sentetik oturumda; ardından bu sürece ait değişkenler temizlenir. Eski tasarım selector/beklenti uyumu uygulamada incelenir |
| [appointments.cjs](../../tests/Web.E2E/appointments.cjs) | Ayrı boş sentetik `127.0.0.1:8097`; `node tests/Web.E2E/appointments.cjs` | Gerçek create/move/status; bazı hata gösterimleri kontrollü response enjeksiyonudur; gerçek 403/409 server kanıtı ayrıca gerekir |
| [public-booking.cjs](../../tests/Web.E2E/public-booking.cjs) | Ayrı sentetik app `8111`, fake SMS kontrolü `8112`; `node tests/Web.E2E/public-booking.cjs` | Loopback ve 8080 reddi; gerçek backend/PostgreSQL + sahte SMS; kapalı gerçek gönderim korunur |
| Operatör kabulü | Mevcut Vitest W08 + gerçek A/B sentetik hedef ve ayrı operatör origin/Identity hazırlığı; P07 kayıtlarına göre dar kabul | Bu depodaki `tests/Web.E2E` içinde operatöre özel genel CLI runner yoktur. Yeni runner varmış gibi komut yazılmaz; uygulamada harness somutlaştırılır |

E2E kurulumu yetkili uygulama işinde hazırlanır; gerçek firma hesabı/DB'si, üretim parolası veya ana port 8080 fixture değildir. Geçmiş `.local` kanıtları setup için referans olabilir, yeni commit kabulü yerine geçmez.

## 5. Regresyon kabul matrisi

Her satır için sonuç kaydı: commit/route/rol/viewport/durum, gerçek API veya enjeksiyon ayrımı, gözlenen sonuç, kanıt dosyası. **Bütün durumları her sayfada körlemesine çalıştırmak yerine [02](02-page-inventory.md) ID'sinin gerçek handler sözleşmesi seçilir.**

| ID | Senaryo / yüzey | Kabul | Ana kapsam |
| --- | --- | --- | --- |
| R01 | URL/menü, M00–M26/A10 | Doğrudan URL, F5, geri/ileri, yeni sekme, geçerli güvenli donus; yanlış ID/bilinmeyen URL; Staff başka yönetim bölümüne geçemez | W01 + navigation |
| R02 | Her veri yüzeyi | Loading boş veri değildir; gerçek boş/filtre boş/yetkisiz/hata ayrı; success yalnız server onayında; eski veri gösteriliyorsa etiketi var | İlgili W + gerçek GET |
| R03 | Formların dirty/busy hali | Kaydetmeden ayrılma/yenileme/çıkış; busy'de navigasyon ve çift gönderim kilidi; profil yönetim içinde korunur; hizmet seçimi sayfaları taslağı silmez | W01/W02/W03/W04 + navigation |
| R04 | 400/401/403/404/409/429/503/timeout | Alan hatası+odak; oturum yönlendirme; yetki/abonelik ayrımı; güncel sürüm; Retry-After; otomatik belirsiz mutation tekrarına geçilmez | İlgili W/S + kontrollü enjeksiyon ve gerçek API ayrı |
| R05 | Liste/sayfa, M04/M07/M09/M12/M13/M19/M26/P01/P02 | 10/20/50, ilk/önceki/sonraki/son, boş/son/geçersiz sayfa, URL bağlamı; cursor'da yalnız bilinen sayfalar ve devam; toplam doğru | W01/W02/W03/W04/W05/W06 |
| R06 | Hafta, M13 | Pazartesi/Pazar/ay-yıl sınırı; yedi gün sayıları, yalnız seçili gün rows; gün ve çalışan değişiminde stale response görünmez; küçük ekran ve heading/selected odak | W04/S02 |
| R07 | Yeni/taşıma, M14/M16 | Bir slot için eşzamanlı create'te tek başarı/diğerinde 409; aynı requestKey tekrarında tek kayıt; snapshot/çakışma/izin/mola kuralları korunur | W04/S03/S08 + appointments |
| R08 | Durum ve hatırlatma, M15/M18 | Pending/Confirmed/Cancelled/Completed/NoShow ayrımı; geçiş ve onay son anları; iptal slotu açar, tarihsel durumlar korur; reminder kapalı/suppressed/started farkı | W04/S03 |
| R09 | Belirsiz mutasyon yanıtı | Commit sonrası ağ yanıtını kes; aynı gövde+anahtarla tekrar; ek randevu/taşıma/iptal/ödeme yaratma; belirsizken hedef veya seçim sıfırlama yok | W04/W05/W08 + gerçek API |
| R10 | Export M17 | Tarih/çalışan filtresi, 31 gün/5.000 kayıt, doğru xlsx MIME/uzantı, PII uyarısı, iptal/kapat/focus; salt okunurda indirme açık | W04/S02 |
| R11 | Tanımlar M01–M11 | Profil/saat/hizmet/personel sürüm çatışması; pasif salt okunur; silme ayrı onay; referanslı tarih korunur; TRY iki ondalık/sıfır fiyat | W02/W03/S04 |
| R12 | Çalışan erişimleri M19–M21/A07–A08 | Alıcı doğrulama beyanı zorunlu; tek gösterim kodu; davet iptali hesabı kapatmaz; hesap kapatma ayrı; kodlar bölümden ayrılınca temiz | W06/S05 |
| R13 | Owner/Staff kimlik A01–A10/M22–M24 | Gerçek login/MFA/setup/recovery/reset/verify/rememberMe; MFA kapısı atlanmaz; parola/MFA kod yenilemesinin oturum etkisi; kapalı e-posta kanalı doğru durum | W01/W06/W07/S01/S05 |
| R14 | Public P01–P05 | Hizmet→uygun çalışan→slot→iletişim→OTP/kontrol; seçim değişiminde invalidation; boş slot; resend eski kodu geçersiz yapar; doğrulama slot tutmaz; gerçek gönderim yok | W05/S07 + public-booking |
| R15 | Sonuç/iptal P06–P08 | Pending/Confirmed doğru; ID/telefon tek başına yetki değil; yanlış/süresi dolmuş token 403; fragment router öncesi temiz; GET değişiklik yapmaz; onaylı POST iptal; link kopyalama fallback | W05/S07 |
| R16 | Abonelik/read-only M12–M18/M25 | Vade/İstanbul sınırı, gecikmiş borç/kısmi ödeme salt okunur; okuma/export devam, yeni kayıt/mutation ret; belirsiz access açık kabul edilmez | W07/S06 |
| R17 | Operatör O01–O05 | Gerçek MFA, A/B hedef, arama/12'lik erişim filtresi, unavailable Bilinmiyor; doğru hedefe dönem/ödeme/düzeltme; eski hareket silinmez; belirsiz ödemede hedef/çıkış kilidi; tekrar giriş taslağı korunur | W08/S06 + gerçek çok hedef kabulü |
| R18 | Sır/PII sınırı | Testler yalnız sentetik veri; parola/OTP/MFA/receipt/bearer log/storage/URL history'de yok; public slot ve yönetim listesi başkasının telefonunu açmaz; görüntülerde sır maskeli | W01/W05/W06/W08 + gerçek istek/response kontrolü |
| R19 | Mobil/a11y | Her mevcut ekran 320/390/768/1280px; 44px hedef, overflow yok; focus/labels/status/keyboard, 200% zoom ve reduced motion; breakpoint çevresi | İlgili gerçek API capture + manuel kontrol |
| R20 | Paketleme/performans | Normal ve operator asset'leri doğru origin'den; deep-link fallback, fotoğraf/font yüklenmesi; console/pageerror yok; ölçülmüş baseline'a göre bundle/ilk görev zamanı kontrolü | İki build + tarayıcı; threshold ölçümden sonra |

## 6. Görsel ve erişilebilirlik inceleme protokolü

1. Uygulamadan önce güncel kaynakla hazırlanmış **sentetik** dört genişlik baseline'ı; tarihsel `.local` görüntüsü kopyalanmaz. Sonra onaylı taslak ve aynı veri/durumla yeni capture alınır.
2. Her ekran için normal + kendi anlamlı kritik durumu (örn. hizmet409, randevu unknown, booking503, MFA recovery, operatör unavailable). Hepsini yalnız başarılı ekran görüntüsüyle kabul etme.
3. Ajan görüntüleri bilgi sırası, tutarlılık, ref paleti, okunurluk, kırmızı/danger ayrımı, uzun veri ve mobil taşma yönünden eleştirir. Ölçülen kusurlar tek düzeltme grubunda ele alınır; yeni kusur yokken aynı kapılar tekrarlanmaz.
4. Klavye ve ekran okuyucuyla gerçek odak/başlık/alan hata ilişkisi; popover modal/nonmodal niyeti kontrol edilir. `aria-modal` etiketi eklemek tek başına odak döngüsü sağlamaz.
5. Render edilmiş bütün metin/zemin ve focus/control çiftlerinin kontrastı; breakpoint çevresi, 200% zoom, yazılım klavyesi ve reduced motion. Otomasyon WCAG sertifikası olarak sunulmaz; fiziksel dokunma yapılmadıysa açık yazılır.

Kanıt manifesti alanları: commit, build türü, origin'in sentetik olduğu, rol, route, viewport, durum, API kanıt türü, görüntü yolu, ölçüm/sonuç, açık bulgu, kontrol eden. Sır/PII içeriği manifestte tutulmaz. Bu görevin sınırı nedeniyle manifest/capture dosyası şu anda oluşturulmaz; uygulama görevinde mevcut yerel kanıt dizini yöntemi seçilir.

## 7. Bu analiz görevinin kontrolleri

Yalnız altı Markdown belgesinin dosya/API/test kaynaklarıyla tutarlılığı, yerel bağlantı hedefleri ve whitespace kontrolü; mevcut CI helper regresyonu. Yeni dosyalar henüz Git'e eklenmemişse Validate-Documentation.ps1 yalnız tracked Markdown'ı tarar; bu nedenle altı yeni belgenin bağlantıları ayrıca dosya sistemi üzerinden kontrol edilmelidir. Mevcut scriptin başarılı sonucu tek başına yeni belgeleri kapsıyor diye sunulmaz.

Bu görevde web build/test, sunucu/DB testi, tarayıcı kabulü, deploy veya CI koşusu tetiklenmez. Belge kontrolünün başarılı olması ürünün V2 görünümünü doğrulamaz. Sonraki tek iş [05](05-implementation-roadmap.md) sonundaki GÖREV 2 görsel taslak/onay çalışmasıdır.

06.11.2026 bu görevde alınan belge kontrol sonuçları:

- `python -m unittest discover -s .github/scripts -p 'test_*.py'`: **8 test başarılı**; CI kapsam helper regresyonlarıdır, ürün testleri değildir.
- `Validate-Documentation.ps1`: mevcut **95 tracked Markdown / 717 yerel dosya-başlık bağlantısı** başarılı; Git dışı 8 tasarım referansı hariç. Altı yeni belge bu tracked sayıya dahil değildir.
- Yeni altı belge için ayrı dosya sistemi bağlantı taraması: **247 yerel bağlantı, eksik hedef yok**; 53 test dışı TSX modülünün 53'üne de belge bağlantısı var.
- Whitespace kontrolü yeni dosyaları da kapsayacak şekilde ayrıca yapılır; `git diff --check` tek başına untracked belgeleri kapsamaz. Ürün/CI/deploy/DESIGN/STATUS/PRODUCT kaynaklarında diff yoktur; yalnız `docs/ui-redesign/` yeni dosyaları teslim edilir.
