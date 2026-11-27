# V2 overhaul — mimari, kapsam ve aşamalı uygulama

07.11.2026 · **planned; uygulama yetkisi bekleniyor.** [Görsel öneri](17-overhaul-design-proposal.md) ve [kalite kanıtı](19-overhaul-validation-report.md). Bu belge kod refaktörü yapmaz. Mevcut React/strict TypeScript/Vite/CSS Modules, ASP.NET/PostgreSQL/API/kimlik korunur. Yeni paket, backend katmanı veya migration gereksinimi tespit edilmedi.

## On sekiz kavramın mevcut yapıya eşlenmesi

| İstenen kavram | Mevcut sahip / en küçük yaklaşım |
| --- | --- |
| AdminShell | [ManagementLayout](../../src/Web/src/app/ManagementLayout.tsx) dönüştürülür; ikinci çalışan shell oluşturulmaz. Route/yetki/taslak/busy korumaları burada kalır |
| AdminSidebar | Aynı dosyanın navigation verisi/NavigationIcon'u; yalnız navigasyon sunumu gerektiğinde ayrı modüle alınır. Desktop/drawer aynı veri kaynağı |
| AdminTopbar | Mevcut header; onaylı businessName/account email/rol kullanılır. Yeni profil alanı/arama/bildirim yok |
| PageHeader | Mevcut [Layout.tsx](../../src/Web/src/components/ui/Layout.tsx) PageHeader; başlık ref/odak ve action slot korunur |
| PageContent | Aynı dosyanın PageContainer'ı; sayfa türüne göre çalışma/form genişlik tokenı |
| SectionHeader | İlk aşamada semantik header + ortak CSS. Somut tekrar kanıtlanırsa küçük bileşen |
| ContentGrid | Mevcut ResponsiveGrid; sayfa işine göre kolon sayısı/alanları |
| FormLayout | Mevcut FormGrid, Card ve dar form/yan panel düzeni; yeni form state motoru yok |
| FormSection | ContentSection veya fieldset/legend; iç içe gereksiz kartlar yok |
| DetailLayout | Mevcut AppointmentRecord/StaffMemberDetail başlık-durum-görev alanı; model başına generic CRUD motoru yok |
| SettingsLayout | Mevcut BusinessProfile/BookingPolicy/hesap bileşenleri; aynı bölüm/action aralıkları, farklı içerik hiyerarşileri |
| ListToolbar | Mevcut sayfalama/alan kontrolleri; yalnız gerçek query parametrelerine bağlı kontroller |
| DataTableLayout | Gerçek tablo gereken audit/operatörde semantik tablo; Hizmetler mevcut liste/grid yapısıyla kalabilir. Generic tablo framework'ü eklenmez |
| EmptyStateLayout | Kısa ortak sunum sınıfı; ekranın gerçek mesajı/CTA'sı kendi sahibinde. Hata ile boş veri birleştirilmez |
| AuthenticationLayout | Mevcut [AuthenticationLayout](../../src/Web/src/features/auth/AuthenticationLayout.tsx) yeni kompozisyona geçirilir; useAuthentication ve alt formlar yeniden yazılmaz |
| BookingLayout | Mevcut PublicBooking/BookingWizard kabuğu; adım ve receipt/token mantığı değişmez |
| MobileNavigation | AdminSidebar ile aynı öğeler. Mevcut Menü/Escape/odak dönüşü/dirty-busy kilidi korunur; yeni role-based yetki sistemi yazılmaz |
| ActionBar | Mevcut ButtonGroup ve form footer sunumu; submit/cancel/reload semantiği aynı kalır |

Yeni stil kaynakları üretim tokens.css + mevcut Foundation.module.css olmalı. Prototip [tokens.css](previews/v2-overhaul/tokens.css) içindeki `--overhaul-*` yalnız öneridir; onaylı ölçüler sonraki işte gerçek tokenlara alınır. HTML fixture/renderer/controller'ı production'a kopyalamak yasaktır; gerçek component/DTO/hook'lara bağlanır.

## Ponytail ile kaynak mimarisi değerlendirmesi

Bu değerlendirme talimat tabanlı kaynak incelemesidir; otomatik bir Ponytail analiz programı veya performans benchmark'ı çalıştırılmış değildir.

1. **Aynı kontrollerin birden fazla CSS sahibi var.** [global.css](../../src/Web/src/styles/global.css) ve [SubscriptionOperator.module.css](../../src/Web/src/features/subscription-operator/SubscriptionOperator.module.css) native input/select/textarea ölçülerini tekrar tanımlıyor. [Appointments.module.css](../../src/Web/src/features/appointments/Appointments.module.css) kendi select/field sunumunu tutuyor. Ekran taşınırken mevcut Input/Select/FormField kullanılıp yalnız gerekli yüzey varyasyonu bırakılmalı; bağımsız operatör grafiği ayrıca doğrulanmalı. Şimdi bu dosyalar değiştirilmedi.
2. **Kabuk bileşeni birden fazla hassas akışı bağlıyor.** ManagementLayout; navigasyon, route render, account/MFA panelleri, pending counters ve kirli form guard'larını birlikte koordine ediyor. Sunum parçaları ayrılabilir; yetki/busy/oturum orkestrasyonu UI bileşenlerine dağıtılmamalı. Dosya uzun diye iş kurallarını taşıyan genel bir shell framework'ü eklemek sorunu büyütür.
3. **Eski token adları yeni renkleri temsil ediyor.** tokens.css içindeki `--color-blue` ve `--auth-orange` alias'ları yeni Fire rolüne bağlanıyor. Alias'ı aniden silmek çağıranları bozar; ekranlar semantik `--ui-*` rollerine taşındıktan sonra son kalite fazında kullanılmayan alias temizlenir. Son seçili saat hatası, unrelated secondary/surface rollerini seçimde kullanmamanın somut örneğidir; mevcut düzeltme korunur.
4. **Gerçek ortak yapı zaten var.** Button/Input/FormField/FormGrid/Card/PageHeader ailesi ve [WeeklyHoursEditor](../../src/Web/src/components/WeeklyHoursEditor.tsx) yeniden yazılmamalı. Benzer görünen personel/hizmet/randevu iş kuralları ortak CRUD bileşeni altında birleştirilmez.
5. **Prototipin ayrı tutulması geçicidir.** fixtures.js yalnız sentetik veri; views.js yalnız görünüm; app.js yalnız yerel ön izleme etkileşimidir. Yeni React bileşen sistemi değildir. Ürüne aktarımda bu dosyalar import edilmez; böylece prototip verisi, sahte başarı ve ikinci component ailesi üretime sızmaz.

## Fazlar ve kabul kapıları

Her faz ayrı küçük diff/PR olmalı. Önce ilgili ekran taslağı onaylanır; sonra mevcut işlevleri koruyan kod, ilgili testler, gerçek API, görsel karşılaştırma ve güncel head/main CI tamamlanır. Ürün diff'ine uygun `.github/test-plan.json` her PR'da kesin dosya/test listesi taşır. Başarılı testler yeni değişiklik veya belirsizlik olmadan tekrarlanmaz. Ortak DB/kimlik/başlangıç davranışında geniş test gerekecekse gerekçe/kapsam/süre önce sunulur ve kullanıcı onayı beklenir; bu tasarım böyle bir değişiklik gerektirmiyor.

| Faz | Değişecek gerçek dosyalar | Bağımlılık / risk | İlgili test ve kabul |
| --- | --- | --- | --- |
|1 Kabuk | app/ManagementLayout.tsx ve .module.css; app/routes.ts yalnız gerekirse sunum metadata bağlantısı; components/ui/Layout.tsx ve Foundation.module.css; styles/tokens.css | Görsel onay; Owner/Staff, dirty/busy/çıkış/drawer odak riski. Route/yetki mantığı değişmez | ManagementLayout.test.tsx, URLNavigation.test.tsx, Foundation.test.tsx; tests/Web.E2E/navigation.cjs. Desktop yeni gruplar; mobile44px drawer;320 ek alt sınır dahil6 zorunlu genişlikte taşma0. Staff'a Owner bağlantısı açılmaz |
|2 Hizmetler | features/services/Services.tsx, ServiceEditor.tsx, ServiceRouteEditor.tsx, ServiceActions.tsx, Services.module.css | Faz1 ve mevcut DTO.409/undefined kayıt/dirty form/silme-onay riski | Services.test.tsx + Foundation.test.tsx; gerçek create/edit/status/delete/404/409. Ücret/süre kırılmaz; form ve durum paneli ayrı; bilinen kayıt yerine uydurma veri yok |
|3 Randevular | features/appointments/Appointments.tsx, WeeklyAppointments.tsx, AppointmentEditor.tsx, AppointmentRecord.tsx ve modülleri; Reminder/Export sunumu gerekli ölçüde | Faz1/2 kontrolleri. Slot seçim, query, race/idempotency, sürüm ve belirsiz sonuç riski | Appointments.test.tsx, AppointmentChoices.test.tsx, appointmentsApi.test.tsx, AppointmentReminder.test.tsx, AppointmentExport.test.tsx; appointments.cjs. Gün/hafta, filtre/history, aynı key, seçili saat kontrastı ve taşıma snapshot'ı korunur. Ay/drag eklenmez |
|4 İşletme | features/business/BusinessProfile.tsx, BusinessHours.tsx ve modülleri; components/WeeklyHoursEditor.tsx; features/booking-policy/BookingPolicy.tsx ve modülü | Faz1/2. Kaydedilmemiş profil ile onaylı topbar adını karıştırma; saat/birim daralması | BusinessProfile.test.tsx, BusinessHours.test.tsx, BookingPolicy.test.tsx; gerçek profile/hours/policy API'leri. Kompakt saatler; kapalı gün metni; dakika tek parça; pending/409 eski taslak korunur |
|5 Personel | StaffMembers.tsx, StaffMemberDetail.tsx, StaffMemberEditor.tsx, StaffServicesEditor.tsx, StaffHoursEditor.tsx ve ilgili CSS Modules | Faz4 WeeklyHoursEditor. Kişi/hizmet seçimi, çok sayfa ve pasif kayıt geçmişi | StaffMembers.test.tsx, StaffServicesEditor.test.tsx, StaffHoursEditor.test.tsx. Liste→bilgiler/hizmetler/saatler dönüşü ve sayfa query'si korunur; yeni avatar/özgeçmiş alanı yok |
|6 Hesap/erişim | ManagementLayout hesap sunumu; auth/PasswordChangeForm.tsx, OwnerRecoveryEmail.tsx, MfaRecoveryCodes.tsx; staff/StaffAccounts.tsx, StaffInvitations.tsx, StaffPasswordReset.tsx ve CSS | Faz1/2; tek gösterim secret, expiry, belirsiz istek ve reauth taslağı. Görsel ortaklaşma iki kimliği birleştirmez | PasswordChange.test.tsx, OwnerRecoveryEmail.test.tsx, StaffAccounts.test.tsx, StaffInvitations.test.tsx, StaffPasswordReset.test.tsx, AuthReadiness.test.tsx. Kod temizliği, iki kere gönderim engeli, ayrı kritik onay; gerçek gönderim yok |
|7 Diğer yönetim | subscriptions/Subscription.tsx, audit/AuditLog.tsx ve modülleri; ayrı origin'de subscription-operator/OperatorFirms.tsx, SubscriptionOperator.tsx ve CSS | Faz1/2. Abonelik okuma/ödemeyi kaydetme ayrımı, cursor ve hedef izolasyonu | Subscription.test.tsx, SubscriptionNotice.test.tsx, AuditLog.test.tsx, SubscriptionOperator.test.tsx. Owner abonelikte tahsilat/paket değiştirme yok. Operatör mali formu ayrı hedef+kimlik içinde; uzun e-posta taşmaz; bağlantı hatası boş bakiye sayılmaz |
|8 Auth ailesi | auth/AuthenticationLayout.tsx, AuthenticationScreens.tsx/.module.css, OwnerPasswordResetRequest.tsx, PasswordResetForm.tsx, LinkPasswordReset.tsx, StaffInvitationAcceptForm.tsx, OwnerEmailConfirmation.tsx | Faz1 token/alanları; onaylı giriş/MFA prototipi. Dönüş adresi/oturum/MFA/secret riskleri | PasswordReset.test.tsx, OwnerSelfServiceReset.test.tsx, AuthReadiness.test.tsx, URLNavigation.test.tsx + mevcut gerçek kimlik E2E. Sosyal giriş/QR/açık kayıt varsayılmaz; mevcut state makinesi korunur |
|9 Müşteri | public-booking/PublicBooking.tsx, BookingWizard.tsx, BookingResult.tsx, PublicBooking.module.css; publicBookingApi.ts yalnız mevcut kullanım korunarak | Faz1/2 kontrol dili ve ayrıca tüm beş adım/sonuç taslak onayı. Quota/OTP/idempotency/receipt/cancel token riskleri | PublicBooking.test.tsx + tests/Web.E2E/public-booking.cjs; gönderim kapalı ve test sağlayıcılı yollar ayrı. Beş adım aynı sırada, yeni üye olma şartı yok; kod doğrulama rezervasyon başarısı sayılmaz; gerçek SMS aktivasyonu ayrı kapsam |
|10 Tutarlılık | styles/tokens.css, global.css, Foundation.module.css ve gerçek tekrar/bug olan yüzeyler; tests/Web.E2E ilgili dosyalar; onaylanan DESIGN.md/brief'ler | Önceki fazlar. Alias temizliğinde kaçan çağıran, cross-browser ve uzun veri riski | Etkilenen web/API grupları;6 genişlik,320 alt sınır, uzun veri/0/1/20, klavye/focus, reduced-motion,44 hedef, kontrast ve gerçek hata kodları. Firefox/WebKit kurulumları ayrıca doğrulanır; Safari gerçek cihaz kabulü ayrı. Yeni mantık olmadan tüm backend suite otomatik seçilmez |

Tablodaki frontend dosyaları `src/Web/src/` altındadır. Test adları mevcut Vitest dosyalarıdır; çağıranlar değişirse kapsam tekrar hesaplanır. Yeni bir kullanıcı akışı eklenmez. Operatör bir normal yönetim sekmesine dönüştürülmez; ayrı kabul işi olarak Faz7 içinde küçük alt faza ayrılır.

## Her ekran için zorunlu durum sözleşmesi

- Yükleniyor, gerçek boş veri, hata ve sunucu sonrası başarı ayrıdır. Fallback örnek müşteri/hizmet/fiyat yok.
-400 alan yanı hata ve ilk hataya odak;401 oturum yenileme;403 yetki ve abonelik read-only ayrımı;404 kayıt/route yok;409 mevcut sürümü yükleme ve kaydedilmemiş taslağı silmeden karar;429 sunucu bekleme süresi.503/timeout ve belirsiz yazı sonucunda mevcut aynı-key çözümü korunur.
- Sayfa/filtre/back/refresh URL davranışı korunur. Yeni düzen, gönderilmemiş formu veya receipt/OTP/MFA kanıtını localStorage/URL/log'a taşımaz.
- Randevu süresi, fiyat, uygunluk, durum geçişi ve yetki sunucunun kararıdır; UI başarıyı gerçek yanıt sonrası gösterir. Drag/form alternatifi gerekmediği halde yeni drag eklenmez.
- Form labels ve hata ilişkisi, native input/ref/name/type, fieldset disabled ve çift gönderim koruması korunur. Fiyat/birim nowrap; uzun ad/e-posta doğal kırılır. Zorunlu iki boyutlu içerik dışındaki sayfa overflow'u0 olmalı.

## Veri/API, güvenlik, migration ve geri dönüş

Varsayılan bütün fazlarda veri/API değişikliği **yok**. Eksik contract gerçekten saptanırsa dosya/DTO/teknik gerekçe ve alternatif hazırlanır; kullanıcı onayı olmadan backend/migration önerisi uygulamaya dönüşmez. Ücretli servis, SMS/e-posta/MFA/OTP sağlayıcısı, üretim ve environment değişmez.

Her onaylı implementasyon PR'ında kaynak ve görsel kabul aynı commit'e bağlanır. Yerel imaj güncellemesinden önce mevcut yedek/anahtar/ayar/fingerprint/rollback kapıları korunur; UI rollback'i uygun eski statik imaja dönüşle yapılır, DB restore gerektirmez. Bu prototip aşamasında uygulama imajı, ana DB, anahtar veya ortam dosyası değiştirilmedi; deploy/migration/restore testi yapılmadı.
