# Firma Randevu V2 — Uygulama yol haritası

> GÖREV 2 güncellemesi: font/palet ve koyu public yönü kullanıcı tarafından belirlendi; taslaklar [11](11-page-wireframes.md), güncel ilk küçük iş [14](14-next-implementation-tasks.md) içindedir. Aşağıdaki GÖREV 1 uygulama aşamaları hâlâ planned. Dashboard yalnız gelecek konsepti olarak tasarım kapsamındadır.

Tarih: 06.11.2026. **Bu belgede hiçbir UI aşaması tamamlanmış veya uygulama için onaylanmış değildir.** GÖREV 1 yalnız analiz/plan teslimidir. Bütün aşağıdaki aşamalar `planned`; V2-04 ürün implementasyonuna yetkili değildir; GÖREV 2 yalnız gelecek konseptini kapsar. Başlangıç/durum kanıtı [01](01-current-state-audit.md), karar listesi [03](03-design-system-spec.md).

## 1. Teslim ve onay kapıları

Bu görevde yalnız altı belge yazılır; mevcut STATUS/PRODUCT/DESIGN/brief/CI dosyaları güncellenmez. Gelecek yetkili geliştirme işinde kök ve alt AGENTS okunur, gerçek git durumu yeniden incelenir; ana proje klasöründe `codex/` dalı açılır. Başka kullanıcının değişiklikleri korunur; worktree otomatik açılmaz. Bu plan mevcut P06 veya P07 işlerini tamamlandı saymaz/değiştirmez.

Her ekran grubu için önce aşağıdaki altı satırlık brief + masaüstü/mobil görsel taslak + kritik durum varyantları sunulur, **ekran kodundan önce ayrı onay beklenir**. Kullanıcının bu görevde istediği referans paleti taslak çalışmasına yön verir, uygulamaya otomatik izin vermez.

1. Amaç / rol: envanter ID'si ve yetki sınırı.
2. Ana işlem: var olan tek öncelikli kullanıcı eylemi.
3. Bilgi sırası: başlık → veri → mevcut ikincil işlemler.
4. Mobil: 320/390px yerleşim ve menü/klavye/uzun içerik.
5. API: [02](02-page-inventory.md) içindeki endpoint, DTO ve mutation/okuma bağlantıları.
6. Durumlar: loading/empty/error/success; gerekiyorsa dirty/stale/busy/unknown/read-only/forbidden.

Onaylanmış ortak sistem sonraki yetkili görevde [DESIGN.md](../../DESIGN.md), ekran kararları mevcut ilgili `.impeccable/surfaces` brief'leri içinde güncellenir. Tekrarlanan yeni ürün planları veya UI-UX.md oluşturulmaz. Bu belgedeki öneri, mevcut onay kayıtlarının yerine geçmiş sayılmaz.

Geliştirme teslim zinciri: küçük değişiklik → ilgili yerel testler → diff incelemesi → kesin `.github/test-plan.json` → PR son head CI → yetkili merge/main CI → gerekli yerel veri koruma/geri dönüş ve ana uygulama kabulü → durum kaydı. Bu zincir gelecek uygulama işine aittir; **bu analiz görevi için commit/PR/merge/deploy başlatılmaz**. Üretim ve gerçek gönderim/harcama daima ayrı yetki gerektirir.

## 2. Bağımlılık grafiği

```text
Kararlar D01–D06 + onaylı yüzey taslakları
  V2-01 Tokens → V2-02 Ortak bileşenler → V2-03 Layout/navigasyon
    → V2-04 Dashboard kapsam kapısı (varsayılan: ekleme yok)
    → V2-05 Mevcut haftalık takvim/gündem → V2-06 Randevu yönetimi
    → V2-07 Diğer yönetim + ayrı operatör ekranları
    → V2-08 Müşteri rezervasyon/sonuç/iptal
    → V2-09 Kimlik/MFA/kurtarma
    → V2-10 Birleşik responsive/erişilebilirlik/regresyon kabulü
```

Responsive/a11y/regresyon yalnız son aşamaya bırakılmaz: her aşamanın kabul kapısıdır; V2-10 bütünleşik kapanıştır. Dashboard kararı mevcut ekranların planlanmasını engellemez. Ortak stiller ilk değiştiğinde auth/public/operatör de etkilenir; bu yüzeylerin ayrıntılı kompozisyonunun daha sonra yapılması ilk duman kontrollerini ertelemez.

## 3. Aşamalar

### V2-01 — Design tokens (`planned`)

- **Kapsam/dosya:** `src/Web/src/styles/tokens.css`, `global.css`; sonra onaylı sözlüğün DESIGN.md karşılığı. Renk, tipografi, boşluk, durum/nav/focus rolleri. Mevcut alias'lar kalır; package/API/backend yok.
- **Bağımlılık:** D01/D02 ve temel kontrol taslağı. Tüm `--auth-*`, `--button-*`, `--management-*`, `--booking-*` çağıranları kaynak taraması.
- **Risk:** .auth-theme override'ı kırmızıyı geri maviye çevirebilir; bordo sidebar açık metin tokenı gerektirir; shared CSS operatörü de etkiler. Marka kırmızısı tehlike ile karışabilir.
- **Test:** [06](06-regression-test-plan.md) W01–W08'in açık dosya birleşimi (30 web dosyası), web typecheck/lint ve iki build. Bunlar ortak tokenın gerçek tüketicileridir, otomatik tüm backend testi değildir. Render edilmiş default/hover/focus/error/busy kontrastı ve ana yüzeylerin dört genişlik dumanı.
- **Kabul:** palette/ölçek tek kaynakta; kritik normal metin ≥4.5:1; kontrol/odak ≥3:1; native form/menü davranışı aynı; 44px hedef; ürün özelliği eklenmedi; kullanılmakta olan alias silinmedi.

### V2-02 — Ortak bileşenler (`planned`)

- **Kapsam/dosya:** `components/ErrorMessage.tsx`, `Pagination.tsx/.module.css`, `WeeklyHoursEditor.tsx/.module.css`, `ManualDeliveryCode.tsx`, `DefinitionManagement.module.css`, `app/NavigationLink.tsx`. Gerçek tekrar doğrulanırsa [04](04-component-architecture.md) içindeki PageHeader/StatusBadge/FormField adayları ve ilk tüketicileri aynı dilimde.
- **Bağımlılık:** V2-01; bileşen durum örnekleri onayı. Feature logic/API adaptörleri yerinde kalır.
- **Risk:** ortak pagination toplam/cursor ayrımı, focus ve alan id bağlarının bozulması; teslim kodu kaybı/sızıntısı; anchor'ı button yapıp yeni sekme/URL davranışını bozma.
- **Test:** pagination → W02/W03/W04/W05/W06/W07 ilgili tüketicileri; hours → W02 BusinessHours/StaffHours; error/nav → W01 ve gerçek tüketiciler; yeni bileşende yalnız anlamlı semantik/durum kontrolü. Ortak bütün set birlikte değişirse W01–W08.
- **Kabul:** mevcut id/ref/aria/busy/dirty callback'leri aynı; hata odağı çalışır; cursor'da son sayfa icat edilmez; kod kopyalama fallback'i ve temizleme korunur; yalnız tekrarı çözen bileşen oluşturulur.

### V2-03 — Layout ve navigasyon (`planned`)

- **Kapsam/dosya:** `app/ManagementLayout.tsx/.module.css`, gerekirse `app/Application.tsx`; route davranışı değişmez. `app/routes.ts`, `NavigationEvents.tsx`, `CompletedNavigation.tsx`, `useNavigationGuard.ts` etki incelemesine alınır; sırf yeniden tasarım için değişmez. İlgili mevcut `managementlayout-tsx.md` brief'i sonraki yetkili görevde güncellenir.
- **Bağımlılık:** V2-01/02, D03. Mevcut Owner/Staff menüleri ve açık içerik/bordo ray taslağı.
- **Risk:** hidden BusinessProfile unmount edilirse taslak/onaylı işletme adı kaybolur; dar menü etiketleri ve mobile Escape odağı; Staff yetkisiz link; pending işlemde route değişimi.
- **Test:** W01 App/ManagementLayout/URLNavigation; `navigation.cjs` ve ilgili `minimal-navigation.cjs` çağrısı; anonim/Staff gerçek API reddi, F5/geri/ileri/returnPath, 899/900/901px ve dört genişlik.
- **Kabul:** bütün mevcut route'lar doğrudan açılır; aktif bağlantı ve rol doğru; yeni modül menüye girmez; çıkış/dirty/busy kilidi ve heading/skip-link odağı korunur; orta genişlikte içerik kesilmez.

### V2-04 — Dashboard kapsam kararı (`planned`, ayrıca ürün kararı bekler)

- **Kapsam/dosya:** Mevcut dashboard dosyası/route'u yok. Bu planın **varsayılanında uygulama dosyası değişmez**, ayrı dashboard açılmaz; M00 yönlendirmesi korunur. GÖREV 2 F01 konsepti ve [ayrı API değerlendirmesi](15-future-feature-api-requirements.md) hazırdır; geliştirme yetkisi değildir.
- **Bağımlılık:** V2-03 ve D04. Öncelik sırasındaki bu nokta “eksik modülü ekle” yetkisi değildir.
- **Risk:** adetlerin sayfalı `items` üzerinden yanlış hesaplanması; hizmet bedelini gelir sayma; sahte trend/memnuniyet.
- **Test:** eklemeyi erteleme kararı için W01 yönlendirme senaryosu; ek kod yoksa yeni dashboard testi yok. Sonradan ayrıca istenirse önce DTO alanı → metrik tanımı → veri kapsamı haritası ve yeni ekran onayı.
- **Kabul:** “Dashboard yok; kapsam dışında” kararı görünür; gelir/memnuniyet/ay takvimi/arama ikonları eklenmez. Dashboard ayrıca onaylanırsa dosya/API/test kapsamı yeni küçük iş olarak somutlaştırılmadan başlanmaz.

### V2-05 — Takvim / mevcut haftalık gündem (`planned`)

- **Kapsam/dosya:** `features/appointments/WeeklyAppointments.tsx/.module.css`, `Appointments.tsx/.module.css` içindeki haftalık araçlar; `appointmentsApi.ts` ve `routes.ts` sözleşme kontrolü, değişiklik zorunlu değil. Mevcut `appointments-week.md` brief'i.
- **Bağımlılık:** V2-03/04 kapsam kararı, D04 takvim sınırı; haftalık yüzey ve boş/yükleme/hata taslağı.
- **Risk:** API'de olmayan hafta bloklarını çizme, sayfa toplamını tüm hafta sayma, bozuk tarih/sınır günleri, seçili gün/filtre URL'sinin kaybolması.
- **Test:** W04 Appointments/appointmentsApi ve W01 URLNavigation; S02 AppointmentWeekTests/AppointmentListTests gerçek PostgreSQL sözleşmesi; haftanın 7 sayacı + seçili gün sayfası, hızlı gün değişimi, 429/403, boş gün ve dar menü.
- **Kabul:** yedi günün sayısı gerçek DTO'dan; sayfalı gündem açıkça seçili güne ait; gün/hafta/çalışan/F5 dönüşü korunur; mobil kaydırmaya bağımlı küçük hedefler yok; FullCalendar/ay/grid/drag-drop eklenmez.

### V2-06 — Randevu yönetimi (`planned`)

- **Kapsam/dosya:** `features/appointments/` içindeki Appointments, AppointmentChoices, AppointmentEditor, AppointmentRecord, AppointmentReminder, AppointmentExport ve bunların mevcut CSS Modules dosyaları; `features/subscriptions/SubscriptionNotice.tsx`. [02](02-page-inventory.md) M12–M18 bütün durumları.
- **Bağımlılık:** V2-05, onaylı liste/form/ayrıntı/taşıma/export/hatırlatma taslakları. Aynı anda bütününü değiştirmek yerine liste → form/taşıma → ayrıntı/işlemler şeklinde küçük dilimler.
- **Risk:** çakışma/sürüm/idempotency'nin görsel state ile kaybolması; Pending'in onaylı sanılması; salt okunurda mutation; snapshot süre/fiyatının güncel hizmetle ezilmesi; export PII uyarısının kalkması.
- **Test:** W04'ün 5 dosyası + W07 SubscriptionNotice + W01 URLNavigation; S02/S03/S06 ilgili sınıflar. `appointments.cjs` gerçek sentetik API, commit sonrası yanıt kaybı/aynı anahtar; 400/401/403/404/409/429/503; XLSX ve odak testleri.
- **Kabul:** oluştur/taşı/durum/iptal mevcut backend kurallarıyla aynı; çift tıklama tek kayıt; response kaybında yeni komut yok; salt okunurda liste/export açık ve yeni kayıt kapalı; bütün beş durum Türkçe/renkten bağımsız; görünmeyen uygulama modülü eklenmez.

### V2-07 — Diğer yönetim ve ayrı operatör ekranları (`planned`)

- **Kapsam/dosya:** `features/business/BusinessProfile.tsx/.module.css`, `BusinessHours.tsx`; `features/booking-policy/BookingPolicy.tsx/.module.css`; `features/staff/` içindeki sekiz görsel dosya ve mevcut üç CSS Module; `features/services/` dört bileşen ve Services.module.css; `features/audit/AuditLog.tsx/.module.css`; `features/subscriptions/Subscription.tsx/.module.css`; `features/subscription-operator/OperatorApplication.tsx`, `OperatorFirms.tsx`, `SubscriptionOperator.tsx/.module.css`. Hesap güvenliği alt formlarının ayrıntılı görsel işi V2-09'da.
- **Bağımlılık:** V2-01–06 ortak kararları; her ekran grubuna ayrı taslak onayı. Önerilen dar sıra: işletme/saat/politika → hizmet → personel/atanan hizmet/saat → çalışan erişimleri → audit/abonelik → operatör. Bunlar tek PR olmak zorunda değildir.
- **Risk:** hizmet/personel silme-pasifleştirme ayrımını kaybetme, sayfalar arası hizmet seçimini silme, audit toplam uydurma, davet kodu ifşası, operatör/Owner karışması, belirsiz ödemede firma değişimi.
- **Test:** W02/W03/W06/W07/W08 ve W01 bağlı gezinme; S04/S05/S06; `navigation.cjs` ilgili kipleri; operatör için W08'e ek gerçek sentetik çok firma hedef/ödeme/sürüm/yanıt kaybı kabulü. Mevcut operatör Vitest'i tarayıcı/E2E kanıtı yerine geçmez.
- **Kabul:** M01–M11/M19–M21/M25–M26 ve O01–O05 kayıpsız; bütün formlar gerçek API'ye bağlı; doğrulanmış ödeme sadece kayıt, bankadan tahsil/iade yok; erişim filtresinin 12'lik sayfa sınırı açık; ayrı origin/rol sınırları korunur.

### V2-08 — Müşteri rezervasyon akışı (`planned`)

- **Kapsam/dosya:** `features/public-booking/PublicBooking.tsx`, `BookingWizard.tsx`, `BookingResult.tsx`, `PublicBooking.module.css`; `publicBookingApi.ts`, `usePublicRead.ts`, `App.tsx` proof yakalama sözleşmesi kontrol edilir, gerekmedikçe değişmez. Mevcut `public-booking.md` brief'i.
- **Bağımlılık:** ortak kontroller/işletme-hizmet-personel tanımları; D05, beş adım + bütün sonuç/iptal varyantları onayı.
- **Risk:** dört adımlı referansa uymak için çalışan/OTP atlama; saat tutuldu sanılması; challenge/requestKey kaybı; sonuç linkinin URL/log/storage'a sızması; Pending başarısının yanlış ilanı.
- **Test:** W05 + W01 App/api ilgili sözleşmeleri; S07; `public-booking.cjs` ayrı fake SMS alıcısıyla gerçek backend/PostgreSQL. Yanıt kaybı create/cancel, eski OTP/resend/süre/429, 409 slot, 503 gönderim kapalı, yanlış token/ID ve empty storage; mobil klavye/dört genişlik.
- **Kabul:** üyelik istemeyen 5 adım korunur; uygunluk backend'den; doğrulama saati ayırmaz; gerçek gönderim etkinleştirilmez; sonuç tokenı router öncesi temizlenir; yeniden açma/kopyalama fallback/iptal son anı/aynı komutla tekrar işler; şube/ödeme/takvime ekleme eklenmez.

### V2-09 — Kimlik doğrulama ve güvenlik ekranları (`planned`)

- **Kapsam/dosya:** `features/auth/AuthenticationLayout.tsx`, `AuthenticationScreens.tsx/.module.css`, PasswordChangeForm, PasswordResetForm, LinkPasswordReset, OwnerPasswordResetRequest, OwnerEmailConfirmation, OwnerRecoveryEmail.tsx/.module.css, MfaRecoveryCodes.tsx/.module.css, StaffInvitationAcceptForm. `useAuthentication.ts` ve `useLinkProof.ts` işlem sözleşmesi korunur. Operatör auth görünümü V2-07'deki ortak stille tekrar tutarlılık kontrolü alır.
- **Bağımlılık:** V2-01/02/03; D02/D05; login/MFA/setup/recovery/reset/verify/hesap formları için ayrı durum taslakları. Yeni sosyal giriş veya kayıt talebi yok.
- **Risk:** tek gösterim kodlarının kaybolması/sızıntısı, MFA atlama, rememberMe davranışının değişmesi, dönüş URL güvenliği, e-posta kapalıyken gönderildi metni, parola değişimi sonrası yanlış oturum.
- **Test:** W06 + W01 App/api/URLNavigation ve W08 operatör auth; S01/S05 ilgili sınıflar; gerçek sentetik Owner+MFA ve Staff akışı. Secret görüntüleri paylaşmadan önce maskelenir; sahte 401 yanıtı tek başına server yetki kanıtı değildir.
- **Kabul:** A01–A10 ve M22–M24 bütün dalları korunur; MFA gerekliyken yönetim açılamaz; geçersiz/süreli link ve kapalı kanal doğru mesaj; parola reset/change ve MFA recovery yenilemesi sonrası gereken yeniden giriş; sır kalıcı depoda yok.

### V2-10 — Responsive, erişilebilirlik ve birleşik regresyon (`planned`)

- **Kapsam/dosya:** Önceki dilimlerden kalan somut kusurun sahibi olan CSS/TSX; `tests/Web.E2E/navigation.cjs`, `minimal-navigation.cjs`, `appointments.cjs`, `public-booking.cjs` ve ilgili Vitest dosyaları. Gerekirse küçük operatör kabul betiği **ayrı onaylı uygulama görevi kapsamında** eklenir; bu görevde oluşturulmaz. `.github/test-plan.json` o son diff'e göre açık dosyalarla tutulur.
- **Bağımlılık:** Onaylı taslaklarla bütün mevcut ekranların taşınmış olması. Referans kolajı yerine ekran başına doğru durumun gerçek API capture'ı.
- **Risk:** yeni head'e eski CI/görüntü bağlama; mobil viewport'u fiziksel dokunma testi sayma; ekran görüntüsüne PII/sır girme; görünüm testi uğruna gerçek veriyi değiştirme.
- **Test:** [06](06-regression-test-plan.md) kabul matrisi; değişen ve bağlı dosyalara göre ilgili set, 320/390/768/1280px + breakpoint/zoom/klavye/ekran okuyucu. Başarılı kapılar yeni değişiklik veya açık kusur olmadan tekrar edilmez.
- **Kabul:** UI'de P0/P1 açık bulgu yok veya somut risk kararı var; bütün görünür işlemler gerçek API'de başarı/yetkisizlik/hata ile doğrulanmış; görseller ajanın eleştirisinden geçmiş; son head/main CI ve yetkili yerel uygulama kabulü kayıtlı. Bu koşullar oluşmadan “V2 tamamlandı” denmez.

## 4. Backend/API değişikliğini gerektirebilecek sınırlar

Mevcut ekranların bu görsel yenilemesi için **backend, migration veya veri modeli değişikliği gerekmiyor**. Aşağıdakiler olası ayrı ürün taleplerinin teknik gerekçeleridir, bu plana alınmış geliştirme değildir:

| İstek | Neden mevcut sözleşmeyle çizilmemeli | Karar yolu |
| --- | --- | --- |
| Tüm haftanın saat blokları / ay grid'i | Week DTO yalnız seçili günün kayıtlarını ve yedi sayacı döndürür; sınırsız gün/sayfa fan-out'u yanlış eksik görünüm ve istek yükü üretir | Mevcut gündemi koru. Yeni görünüm ayrıca istenirse aralık/pagination sınırı ve API tasarımı gerekçeli ayrı iş |
| Gelir, tahsilat, memnuniyet, yüzde artış | Randevu fiyat snapshot'ı gelir değildir; memnuniyet ve karşılaştırma veri kaynağı yok | Bu kartları koyma; metrik/ürün kabulü ayrı |
| Staff takvimi | Randevu endpoint grubu `Owner` ister; UI linki yetki vermez | Güvenlik kapsamını değiştiren ayrı gereksinim/test onayı |
| Müşteri CRM / çoklu şube | Mevcut UI route ve DTO akışında bunlar yok; rezervasyonda tek hizmet/personel ve tek şube | Yeni ekran gibi ekleme; gelecek ürün aşamasında değerlendir |

Bir sonraki iş bu sınırlardan birine takılırsa önce somut ihtiyacı, mevcut API eksiğini, en küçük alternatifi, maliyet/mahremiyet ve geri dönüş etkisini yazıp kapsam kararı alınır. Ortak DB/kimlik/başlangıç etkisi oluşursa kullanıcının test tercihi gereği geniş testin nedeni/kapsamı/süresi önceden sunulur ve açık onay beklenir; bu plan böyle bir değişikliği yetkilendirmez.

## 5. Geri dönüş ve veri koruma

UI dilimleri ayrı amaçlı commit'lerdir; varsayılan geri dönüş önceki uyumlu statik bundle/kod commit'idir, DB restore'u değildir. API/şema eşit kalır. Sonraki yetkili yerel imaj geçişinde mevcut yedek/veri/anahtar/konteyner koruma yöntemi uygulanır; sır içeriği rapora yazılmaz. Ana DB'yi test fikstürü yapmak veya genel volume silmek yoktur. Bu analizde imaj oluşturulmaz, restart/deployment/restore yapılmaz.

## 6. Sonraki görev önerisi

GÖREV 2 taslak/dokümantasyon teslimi [07](07-final-design-decisions.md) ile başlar. Güncel tek sonraki iş: taslakları inceleyip [14](14-next-implementation-tasks.md) V2-01a font/token dilimi için açık uygulama kararı vermek. Bu görevde implementasyona başlanmaz.
