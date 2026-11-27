# Firma Randevu V2 — Bileşen mimarisi

> GÖREV 2 eki: [10](10-component-specifications.md) 30 tasarım deseninin 14 boyutlu sözleşmesini, [08](08-typography-system.md) kesin fontları tarif eder. previews/ bağımsız doküman taslağıdır; production bileşen ağacına eklenmez ve uygulamadan import edilmez.

Tarih: 06.11.2026. **Plan; aşağıda önerilen yeni dosyalar henüz oluşturulmadı.** Ekran/API ayrıntısı [02](02-page-inventory.md), tokenlar [03](03-design-system-spec.md), teslim sırası [05](05-implementation-roadmap.md).

## 1. Korunacak yapı

```text
src/Web/src/main.tsx
  App.tsx → BrowserRouter / NavigationEvents
    /randevu/* → PublicBooking → BookingWizard | BookingResult
    * → Application → oturum / link kanıtı / route / rol kapısı
      AuthenticationScreens + AuthenticationLayout
      ManagementLayout → mevcut feature ekranları

src/Web/src/features/subscription-operator/main.tsx
  OperatorApplication → kendi auth/MFA → OperatorFirms → SubscriptionOperator

Her iki giriş → styles/global.css → styles/tokens.css
Feature → kendi *Api.ts → fetch / app/api.ts postWithCsrf → mevcut API
```

Rotaları ve feature state'ini yeniden yazmaya gerek yoktur. CSS Modules, native input/select/radio/fieldset, mevcut API doğrulayıcıları ve güvenli POST katmanı kullanılır. Yeni UI kütüphanesi, global state yönetimi, form motoru, takvim SDK'sı veya genel API repository katmanı önerilmiyor.

## 2. Ortak parçalar ve çağıranları

| Mevcut parça / kaynak | Mevcut tüketiciler | V2 kararı ve korunacak sözleşme |
| --- | --- | --- |
| [tokens.css](../../src/Web/src/styles/tokens.css), [global.css](../../src/Web/src/styles/global.css) | Normal ve operatör girişleri; bütün feature CSS'i | Semantik palet ve temel ölçek burada. İki build'in bütün ekranları dolaylı etkilenir |
| [DefinitionManagement.module.css](../../src/Web/src/components/DefinitionManagement.module.css) | Hizmet ve personel/erişim stillerinde compose/import; StaffServicesEditor | Görsel varyasyonları ortaklaştır, körlemesine silme; native submit/link rolleri farklı |
| [ErrorMessage](../../src/Web/src/components/ErrorMessage.tsx) | Kimlik, işletme/saat, personel/hizmet, audit/ayar, randevu/rezervasyon/abonelik | `role=alert`, mesaj değişiminde odak ve opsiyonel id korunur; toast ile değiştirilmez |
| [Pagination](../../src/Web/src/components/Pagination.tsx) | Hizmet/personel/hesap, personel hizmet seçimi, randevu, public katalog/çalışan, audit | Bilinen toplam ve cursor senaryoları farklı; disabled/URL/10-20-50/odak korunur |
| [WeeklyHoursEditor](../../src/Web/src/components/WeeklyHoursEditor.tsx) | BusinessHours, StaffHoursEditor | UI değişir; sürümlü hafta, field/day error ve busy/dirty callback'leri korunur |
| [ManualDeliveryCode](../../src/Web/src/components/ManualDeliveryCode.tsx) | StaffInvitations, StaffPasswordReset | Kopyalama/elle seçim/süre/temizleme; sırlar localStorage/URL/log/test görüntüsünde tutulmaz |
| [NavigationLink](../../src/Web/src/app/NavigationLink.tsx) | Normal uygulamanın menü/liste/geri dönüş/auth linkleri | Link semantiği, disabled ve router/guard sözleşmesi. Butona dönüştürülmez |
| [useNavigationGuard](../../src/Web/src/app/useNavigationGuard.ts), [useUnsavedChanges](../../src/Web/src/app/useUnsavedChanges.ts) | ManagementLayout, auth dışındaki formlar, public wizard/sonuç | busy, dirty ve profileDirty farklı; personel hizmet sayfasında taslak koruma özel durumu |
| [CompletedNavigation](../../src/Web/src/app/CompletedNavigation.tsx), [NavigationEvents](../../src/Web/src/app/NavigationEvents.tsx) | App, Application altındaki ekranlar ve form sonrası dönüşler | Başarılı kayıt sonrası guard kontrollü gezinme ve taslağın gerektiğinde korunması |
| [api.ts](../../src/Web/src/app/api.ts) | İki uygulamanın state değiştiren istekleri | CSRF alma/POST, timeout ve subscription-access-changed; ortak UI yenilemesi bu katmana dokunmayı gerektirmez |
| [format.ts](../../src/Web/src/app/format.ts), [money.ts](../../src/Web/src/app/money.ts), [pageMetadata.ts](../../src/Web/src/app/pageMetadata.ts), [weeklyHoursApi.ts](../../src/Web/src/app/weeklyHoursApi.ts), [manualDeliveryCode.ts](../../src/Web/src/app/manualDeliveryCode.ts) | Normal ve operatör feature'ları | Para/tarih/sayfa/saat/kod doğrulama yeniden yazılmaz; DTO'ların sayı/string para ayrımı korunur |

## 3. Tüm mevcut TSX modülleri

Aşağıdaki 53 dosya test dışı TSX envanteridir. Bazıları görsel bileşen yerine context/entry modülüdür; bağımsız sayfa sayısına eklenmez. İç yardımcılar: ManagementLayout içindeki `NavigationIcon`, Pagination ve Appointments içindeki `Arrow`, Subscription içindeki `Facts`; ayrı modül değildir.

| Grup | Dosyalar / görev |
| --- | --- |
| Giriş ve route/context (7) | [main](../../src/Web/src/main.tsx), [App](../../src/Web/src/App.tsx), [Application](../../src/Web/src/app/Application.tsx), [ManagementLayout](../../src/Web/src/app/ManagementLayout.tsx), [NavigationLink](../../src/Web/src/app/NavigationLink.tsx), [NavigationEvents](../../src/Web/src/app/NavigationEvents.tsx), [CompletedNavigation](../../src/Web/src/app/CompletedNavigation.tsx) |
| Ortak görsel bileşenler (4) | [ErrorMessage](../../src/Web/src/components/ErrorMessage.tsx), [ManualDeliveryCode](../../src/Web/src/components/ManualDeliveryCode.tsx), [Pagination](../../src/Web/src/components/Pagination.tsx), [WeeklyHoursEditor](../../src/Web/src/components/WeeklyHoursEditor.tsx) |
| Kimlik (10) | [AuthenticationLayout](../../src/Web/src/features/auth/AuthenticationLayout.tsx), [AuthenticationScreens](../../src/Web/src/features/auth/AuthenticationScreens.tsx), [PasswordChangeForm](../../src/Web/src/features/auth/PasswordChangeForm.tsx), [PasswordResetForm](../../src/Web/src/features/auth/PasswordResetForm.tsx), [LinkPasswordReset](../../src/Web/src/features/auth/LinkPasswordReset.tsx), [OwnerPasswordResetRequest](../../src/Web/src/features/auth/OwnerPasswordResetRequest.tsx), [OwnerEmailConfirmation](../../src/Web/src/features/auth/OwnerEmailConfirmation.tsx), [OwnerRecoveryEmail](../../src/Web/src/features/auth/OwnerRecoveryEmail.tsx), [MfaRecoveryCodes](../../src/Web/src/features/auth/MfaRecoveryCodes.tsx), [StaffInvitationAcceptForm](../../src/Web/src/features/auth/StaffInvitationAcceptForm.tsx) |
| İşletme ve politika (3) | [BusinessProfile](../../src/Web/src/features/business/BusinessProfile.tsx), [BusinessHours](../../src/Web/src/features/business/BusinessHours.tsx), [BookingPolicy](../../src/Web/src/features/booking-policy/BookingPolicy.tsx) |
| Personel/erişim (8) | [StaffMembers](../../src/Web/src/features/staff/StaffMembers.tsx), [StaffMemberDetail](../../src/Web/src/features/staff/StaffMemberDetail.tsx), [StaffMemberEditor](../../src/Web/src/features/staff/StaffMemberEditor.tsx), [StaffServicesEditor](../../src/Web/src/features/staff/StaffServicesEditor.tsx), [StaffHoursEditor](../../src/Web/src/features/staff/StaffHoursEditor.tsx), [StaffAccounts](../../src/Web/src/features/staff/StaffAccounts.tsx), [StaffInvitations](../../src/Web/src/features/staff/StaffInvitations.tsx), [StaffPasswordReset](../../src/Web/src/features/staff/StaffPasswordReset.tsx) |
| Hizmet (4) | [Services](../../src/Web/src/features/services/Services.tsx), [ServiceRouteEditor](../../src/Web/src/features/services/ServiceRouteEditor.tsx), [ServiceEditor](../../src/Web/src/features/services/ServiceEditor.tsx), [ServiceActions](../../src/Web/src/features/services/ServiceActions.tsx) |
| Randevu (7) | [Appointments](../../src/Web/src/features/appointments/Appointments.tsx), [WeeklyAppointments](../../src/Web/src/features/appointments/WeeklyAppointments.tsx), [AppointmentChoices](../../src/Web/src/features/appointments/AppointmentChoices.tsx), [AppointmentEditor](../../src/Web/src/features/appointments/AppointmentEditor.tsx), [AppointmentRecord](../../src/Web/src/features/appointments/AppointmentRecord.tsx), [AppointmentReminder](../../src/Web/src/features/appointments/AppointmentReminder.tsx), [AppointmentExport](../../src/Web/src/features/appointments/AppointmentExport.tsx) |
| Public booking (3) | [PublicBooking](../../src/Web/src/features/public-booking/PublicBooking.tsx), [BookingWizard](../../src/Web/src/features/public-booking/BookingWizard.tsx), [BookingResult](../../src/Web/src/features/public-booking/BookingResult.tsx); `usePublicRead.ts` görsel bileşen değildir |
| Abonelik/audit (3) | [Subscription](../../src/Web/src/features/subscriptions/Subscription.tsx), [SubscriptionNotice](../../src/Web/src/features/subscriptions/SubscriptionNotice.tsx), [AuditLog](../../src/Web/src/features/audit/AuditLog.tsx) |
| Operatör (4) | [main](../../src/Web/src/features/subscription-operator/main.tsx), [OperatorApplication](../../src/Web/src/features/subscription-operator/OperatorApplication.tsx), [OperatorFirms](../../src/Web/src/features/subscription-operator/OperatorFirms.tsx), [SubscriptionOperator](../../src/Web/src/features/subscription-operator/SubscriptionOperator.tsx) |

Görsel olmayan API/hook dosyaları da değişiklik etki alanındadır: `useAuthentication.ts`, `usePublicRead.ts`, `*Api.ts`, routes/format/money yardımcıları. Bu plan bunları toplu refactor etmez; yalnız gerekli çağıran/test kontrollerine dahil eder.

## 4. En küçük hedef ortaklaştırma

Önce token/global ve mevcut ortak bileşenler güncellenir. Yeni bileşen ancak iki gerçek tüketicide aynı sunum sözleşmesi oluştuğunda çıkarılır:

| Aday (önerilen yeni dosya) | Somut tekrar / ilk tüketiciler | Sorumluluğu / taşımayacağı işler |
| --- | --- | --- |
| `components/PageHeader.tsx` + `.module.css` | Services ve Appointments başlık/açıklama/eylem sırası | Semantik h1 + eylem slotu + heading ref; route, veri isteği ve yetki içermez |
| `components/StatusBadge.tsx` + `.module.css` | Günlük, WeeklyAppointments ve AppointmentRecord aynı durum sözlüğü | Mevcut statusLabels'ı kullanan küçük sunum; durum geçişini veya backend enum'unu yönetmez |
| `components/FormField.tsx` + `.module.css` (gerekiyorsa) | ServiceEditor ve StaffMemberEditor/BookingPolicy etiket-yardım-hata tekrarları | `id`, label, hint/error ve çocuk native control; kontrollü input state'i, doğrulayıcı veya HTTP içermez |
| Ortak action/empty stilleri | DefinitionManagement ve feature CSS'lerindeki tekrar | Önce CSS paylaşımı. Sırf class adı taşımak için ActionGroup/EmptyState React wrapper'ı açılmaz |

Genel DataTable, schema-driven form, modal yöneticisi, render-prop CRUD, takvim adapter katmanı, yüzlerce token çeşidi yok. Butonlarda önce mevcut native HTML/global stil sözleşmesi kullanılır; yeni Button wrapper'ı zorunlu değildir. Mevcut `NavigationLink` yerine genel Button `as` API'si eklenmez.

## 5. Layout sınırları

ManagementLayout'ın rol/oturum/navigation guard tarafı yerinde kalır. Sunum okunurluğu gerekiyorsa yalnız menü ve üstbar JSX'i ayrılabilir; bu bir ön koşul değildir. Bir state'i ikinci kez tutan yeni AppShell oluşturulmaz. Owner BusinessProfile mount kalma davranışı ve onConfirmedNameChange başlık bağı korunur. Staff yalnız güvenlik bölümünü görür. Hata/bulunamadı UI'si çalışan route çözümlemesine bağlı kalır.

PublicBooking ve AuthenticationLayout yönetim sidebar'ını almaz; yalnız aynı temel token/alan/buton/geri bildirim dilini paylaşır. Operatör kendi girişini, MFA DTO'larını, seçili hedefi ve belirsiz ödeme kilidini korur; ortak CSS değişikliklerinin ayrı build'e ulaştığı kontrol edilir.

## 6. Token geçişi ve dosya bağımlılıkları

1. `tokens.css` içinde semantik temel roller tanımlanır; mevcut `--button-*`, `--auth-*`, `--management-*`, `--booking-*` adları uyumluluk alias'ı olarak korunur. Yeni palet **auth-theme içinde yeniden eski değere override edilmemeli**.
2. `global.css` temel kontrol/focus/error/reduced-motion; DefinitionManagement ve feature CSS'leri gerçek varyasyonlar. `select` ortak sözleşmesi inputlarla ölçü/odak uyumuna alınır; native seçimin klavye davranışı korunur.
3. Bordo nav için `--nav-*` ayrı uygulanır; global `--surface`'ü karartarak bütün formlar koyulaştırılmaz.
4. Bir yüzey onaylı taslağıyla taşınırken yalnız o yüzeyin eski alias kullanımı sadeleşir. Son tüketici kalkmadan alias silinmez. Kullanılmayan token silinmeden önce bütün normal/operatör CSS ve bileşen çağıranları `rg` ile aranır.
5. İşlem state'i/ref ve API adaptörleri aynı kalır. Renk değişikliğine `postWithCsrf`, query parametreleri veya business rules refactor'u eklenmez.

Ortak token değişikliği bütün ekranların görsel etki alanını kapsar: [06](06-regression-test-plan.md) ortak grup kapısı bu nedenle geniştir. Buna karşılık tek ekran CSS değişikliğinde ilişkili dar grup yeterlidir.

## 7. Varlıklar ve testlerle bağ

Mevcut [AuthenticationLayout](../../src/Web/src/features/auth/AuthenticationLayout.tsx) `assets/plates` altındaki 640/1254 WebP'yi, [AuthenticationScreens.module.css](../../src/Web/src/features/auth/AuthenticationScreens.module.css) yerel Unna fontunu tüketir. GÖREV 1 yeni görsel/font üretmedi; GÖREV 2 gerçek fontları yalnız previews/fonts altına ekler. Ürün varlıkları değişmedi. Sonraki taslakta fotoğraf kaldırılacaksa kullanım ve lisans/varlık bağlantıları kontrol edilir; başka çalışmanın varlıkları silinmez.

CSS selector'ü yakalamaya dayanan testlerin güncellenmesi yalnız yeni semantik düzenin gerektirdiği kadar olur; assertion kaldırarak test yeşile çevrilmez. Route/API/callback alanları korunur. Ortak bileşen çıkarılırsa tüketiciler ve mevcut testleri aynı dar işte taşınır; boş “gelecekte kullanılacak” bileşenler açılmaz.
