# Firma Randevu V2 — Sonraki küçük uygulama işleri

Tarih: 06.11.2026. **Plan; implementasyona başlanmadı.** Kesin aileler/palet [07](07-final-design-decisions.md); ekran taslakları kullanıcı incelemesine hazır. Görsel taslağın bulunması veya bu planın okunması kod yetkisi yerine geçmez.

## 1. İlk önerilen iş: V2-01a — Font ve token temelini hazırlama

Amaç: Onest/Bricolage ve semantik açık/koyu renkleri mevcut UI mimarisine,mevcut iş akışlarını değiştirmeden taşımak. Kapsam tek dar altyapı dilimi;aynı PR'da bütün layout/ekranlar yeniden yazılmaz.

**Başlamadan gereken somut onay:** [C01 font/kontrol taslağı](previews/index.html?screen=C01), [M13 açık yönetim](previews/index.html?screen=M13), [P01 koyu public](previews/index.html?screen=P01) üzerindeki ortak sistem ve V2-01a kod kapsamı. Font aileleri yeniden sorulmaz;fotoğrafsız auth veya sonraki ekran layout'u bu ilk işin kod kapsamına alınmaz.

| Alan | Kesin kapsam |
| --- | --- |
| Dosyalar | `src/Web/src/styles/tokens.css`,`global.css`;gerekirse mevcut font@face tanımlarının gerçekten bulunduğu `features/auth/AuthenticationScreens.module.css`,`features/subscription-operator/SubscriptionOperator.module.css`;onaylı WOFF2+OFL için `src/Web/src/assets/fonts/` |
| Kontrol edilecek çağıranlar | `main.tsx`,operatör main,AuthenticationLayout,ManagementLayout,PublicBooking,feature CSS Modules ve `--auth-*`/`--button-*` alias tüketicileri |
| Ürün kodu sınırı | API/router/oturum/CSRF/challenge/requestKey/para/uygunluk/rol state'i aynı;package ekleme,şema/migration yok |
| Font işi | Yerel gerekli WOFF2/TR/₺/tnum+hash;Onest400–700 ve Bricolage600–700;taslak TTF'leri doğrudan production'a kopyalama zorunluluğu yok |
| Renk işi |09tablosu ve uyumluluk alias'ları;scope'ları bozmadan semantik temel;Dark public uygulaması kendi ekran taslağı kod onayıyla,global root karartılarak değil |
| Belgeler | Onaylı ortak karar DESIGN.md/ilgili mevcut brief'e;STATUS yalnız gerçek teslim/kontrol/sonraki iş;bu görevde henüz güncellenmedi |
| Risk | Ortak stiller normal+operatör bütün ekranları etkiler;auth local@font-face Unna override'ı;nav ve darktext mirası;fallback font kayması |
| Test |06W01–W08: açık 30 dosya ortak tüketicileri;typecheck/lint/iki build;statik dosya/fallback/font/kontrast ve ana yüzeylerin dört genişlik dumanı;JSON açık yollarla |
| DB sınırı | Bu dilimde backend/DB değişmez;otomatik tam backend testi yok. İnceleme beklenmedik kimlik/data etkisi gösterirse durup geniş test gerekçesi/kapsamı/süre önerisi sun |
| Kabul | Aileler/scope doğru,tek token kaynağı,alias tüketicileri sağlam;fonksiyonel iş kaybı yok;normal ve operatör build'leri;gerçek UI font/kontrast/taşma kontrolü;son head/main CI |
| Geri dönüş | Uyumluluk alias ve önceki statik bundle/kod commit'i;DB restore'u gerektiren değişiklik yok |

Bu kod dilimi sırasında yeni 40 bileşen veya tasarım sistemi framework'ü üretilmez. Gerçek tekrar oluştuğunda mevcut parçadan ortak bileşen çıkarılır.

## 2. Bağımlı işler

Her satır kendi ekran/durum taslağı için ayrı onay ve gerçek diff'e göre test seçimi alır. Aşağıdaki kısa seçimler CI dosyasına wildcard/grup adı olarak yazılmaz;[06](06-regression-test-plan.md) gerçek yollar kullanılır.

| İş | Kapsam/dosyalar | Bağımlılık | Risk / kabul / test |
| --- | --- | --- | --- |
| V2-01b Temel kontroller | Global/DefinitionManagement,ErrorMessage,Pagination,WeeklyHoursEditor,ManualDeliveryCode;onaylı tekrar varsa küçük PageHeader/StatusBadge |01a+C01onayı | Label/focus/disabled/unknown ve cursor farkı korunur;ilgili bütün tüketicilerin webtestleri,dört genişlik |
| V2-02 Yönetim kabuğu |ManagementLayout.tsx/.module.css;yalnız gerekli sunum ayırımı |01a/b+L01/M13onayı |Bütün route/rol/guard/profile mount;W01+navigation gerçekAPI;bordo ray/mobil Menü |
| V2-03 Haftalık/günlük gündem |Appointments,WeeklyAppointments ve CSS |Kabuğun kabulü+M12/M13 |7sayaç+seçili gün kaydı;W04/W01/S02;ay/grid/drag yok |
| V2-04 Randevu form/ayrıntı |AppointmentChoices/Editor/Record/Export/Reminder |Gündem+M14–M18onayı |Snapshot/aynı requestKey/409/read-only/XLSX;W04/W07+ilgili S02/S03/S06,gerçek sentetik API |
| V2-05 Tanımlar ve ayarlar |BusinessProfile/Hours,BookingPolicy,Services+edit/actions,StaffMembers/detail/edit/services/hours |Ortak kontroller+M01–M11 |Silme/status ayrı,sürüm/kirli/sayfalı seçim;W02/W03/W01+S04dar seçim |
| V2-06 Erişim/audit/abonelik |StaffAccounts/Invitations/PasswordReset,AuditLog,Subscription |Kabuğun kabulü+M19–M26 |Kod tek gösterim,cursor,total ve read-only;W06/W03/W07+S05/S06 |
| V2-07 Koyu rezervasyon |PublicBooking/BookingWizard/BookingResult+CSS |01a/b+P01–P08onayı |5adım+OTP/unknown/linkkanıtı;W05/W01+S07+public-booking sentetik kabul |
| V2-08 Normal kimlik |AuthenticationLayout/Screens,Password/Reset/Recovery/Verify/Invitation/MFAforms+CSS |01a/b+A01–A10/M22–M24onayı |MFA/role/CSRF/reset contracts;W01/W06/W07+S01/S05 |
| V2-09 Operatör |OperatorApplication/OperatorFirms/SubscriptionOperator+CSS |01a/b+O01–O05onayı |Ayrı origin/hedef,unknown/re-login;W08/S06+gerçekA/Bsentetik kabul |
| V2-10 Birleşik kabul |Sadece saptanan kusurun sahibi,ilgili testler/kanıtlar |Önceki her dilimin kendi kapısı başarılı |[13](13-visual-consistency-checklist.md);yeni değişiklik yoksa geçen kapıları gerekçesiz tekrarlama |

Dashboard/CRM/tam takvim bu zincirin bağımlılığı değildir;[15](15-future-feature-api-requirements.md) değerlendirme kaydıdır. Normal açılış Owner profil,Staff hesap olarak kalır. Tasarım katalog KPI/grafik renkleri implementasyon talebi değildir.

## 3. Git, yerel kabul ve üretim sınırı

Gelecek yetkili geliştirmede ana proje klasöründe `codex/` dalı,küçük amaçlı commit,kesin test-plan,PRsonheadCI ve yetkili main birleşmesi/CI gerekir. Gerekli veri koruma/geri dönüş sonrasında ana yerel uygulama güncelleme ve gerçek tarayıcı kabulü kapsam içinde tamamlanır;bu planın şimdi source/DB/imaj değiştirdiği anlamına gelmez. Üretim,uzak pilot,gerçek SMS/e-posta/tahsilat,environment/secret ve geri dönüşü belirsiz migration için bu görevde yetki yoktur.

## 4. Açık kararlar

Kesin:iki font,beş temel renk,açık yönetim/koyu public,mevcut işlev/rol/API sınırları. İnceleme bekleyen:taslakların kompozisyon/yoğunluk/fotoğrafsız auth seçimi,ilk kod dilimine açık izin. Gelecek ürün kararları:dashboard metrik sözlüğü,CRM tekrar kapsamı,gerçek takvim veri aralığı. Bu belirsizlikler için mevcut UI'ye sahte buton/istatistik eklenmez.
