# Faz6 — Çalışan hesapları, davetler ve erişim yönetimi

Durum: genel görsel kompozisyon kullanıcı tarafından onaylandı; son kabul ve scoped commit/push/main hedefli PR teslimi yetkili. Merge, main/8080 güncellemesi ve sonraki faz yetkisi yok. Başlangıç main `f3502b16f329e92381c38ec9928eebcd5372f9b6`, temiz ağaç; dal `codex/v2-access-management-redesign`. Uzak main aynı SHA olarak doğrulandı. Ana8080 Faz5 korunur; geliştirme5195→8102, yeni `firma-randevu-access-v2-test`, yalnız yerel Docker npipe/tmpfs `auth_design` ve Local identity email. Mevcut şema uygulanır; yeni migration yok. Production bağlantısı ve dış SMS/e-posta gönderimi yok.

## Brief ve görsel otorite

Amaç giriş hesaplarını personel kayıtlarından ayırarak erişim ve güvenli kod teslimini yönetmek. Ana işlem hesap listesinde durum değişikliği, davet formunda kod üretimidir. Okuma sırası hesap kimliği/durum/Staff erişimi/aksiyon → davet formu ve bekleyenler → mevcut sıfırlama kodu ve yetki açıklaması. Mobilde sütunlar satır gruplarına ve görevler tek kolona geçer;44px hedefler korunur. Her yüzey ayrı loading/empty/error/validation/success gösterir. API yolları aşağıdadır.

Mekânsal karar: Faz2/Faz5 beyaz tablo yüzeyi ve kontrollü formlar, Faz1 değişmeyen bordo kabuk. Tek mevcut yönetim route'u korunur; hayali hesap detay route'u/sekmesi yok. Başlık davet alanına odaklayan mevcut görev kısayolu; tüm formlar bağlı kalır, kodların route değişiminde temizlenmesi korunur. Mevcut inline hesap onayı korunur, gereksiz modal icat edilmez.

Önceki `11-page-wireframes.md` M19–M21 ve `previews/index.html?screen=M19/M20/M21` genel taslakları bulundu; son onaylı dokuz prototip setine dahil değildir (`17-overhaul-design-proposal.md:62`). Bu faz için bağımsız dört hedef HTML oluşturuldu; yeni hedefler ilk üretildiğinde onaysızdı. Entegrasyon sonrası genel kompozisyon bu son kabul görevinde kullanıcı tarafından onaylandı.

## Gerçek ekran, veri ve API matrisi

| Yüzey / gerçek dosya | Mevcut API / sınır | Korunacak davranış |
|---|---|---|
| `/yonetim/calisan-erisimleri`, `src/Web/src/app/ManagementLayout.tsx` |Owner+MFA ve frontend `ownerAccess && !staffAccess` |Staff yönetim arayüzünü kullanamaz; mevcut çift rol UI ayrımı değişmez.|
| `src/Web/src/features/staff/StaffAccounts.tsx` |GET `/api/staff-accounts/?page&pageSize`; POST `/:id/activate`, `/:id/deactivate` |Yalnız Staff olup Owner olmayan hesaplar. DTO id/email/isActive/version; isim/bağlı personel yok. Email/Id sıralama, server clamp, mevcut Pagination V2. Durum onayı, odak dönüşü, sürüm/CSRF/çift gönderim, pencereye dönüşte kontrollü refresh.|
| `StaffInvitations.tsx` |GET/POST `/api/staff-invitations/`; POST `/:id/revoke` |Sadece geçerli bekleyen en çok20 davet, ExpiresAt sıralı; server pagination yok. E-posta + verifiedRecipient.24 saatlik elle teslim kodu; masked göster/temizle. Mükerrer aktif davet409; iptal/sona ermeden sonra normal oluşturma ile yeni kod, eski token geçersiz. Ayrı resend/history endpoint yok.|
| `StaffPasswordReset.tsx` |POST `/api/staff-password-resets/` |Mevcut aktif ve doğrulanmış yalnız Staff için30 dakikalık elle teslim kodu. Kimlik/alıcı beyanı, tek görünüm/temizleme, otomatik retry yok. Bağımsız `/calisan/parola-yenile` redesign edilmez.|
| Mevcut kabul `/calisan/davet-kabul` |POST `/api/staff-invitations/accept` |Anonim; doğru e-posta/tek kullanımlık kod/parola; süresi dolmuş/iptal/kullanılmış400; açık oturum409. UI değiştirilmez, regresyon çalışır.|

Backend kaynakları `src/Server/Features/Identity/StaffAccountEndpoints.cs`, `StaffInvitationEndpoints.cs`, `StaffPasswordResetEndpoints.cs`, `IdentityStartupExtensions.cs`. Tam endpoint/DTO güvenlik otoritesi bunlardır; backend değiştirilmez. Personel = ayrı StaffMembers modeli; hesap = Identity AppUser. Bu faz eşleştirme/rol editörü/ad alanı icat etmez.

| İşlem | Owner+MFA | Owner MFA yok | Staff | Anonim |
|---|---|---|---|---|
| Liste/davet okuma |İzinli|403|403|401|
| Davet üret/iptal |İzinli + CSRF/alıcı/rate sınırı|403|403|401|
| Hesap aktif/pasif |Yalnız Staff hedef/sürüm + CSRF|403|403|401|
| Sıfırlama kodu üret |Aktif emailConfirmed Staff; Owner/çift rol reddedilir|403|403|401|
| Davet kabul/reset complete |Açık oturum reddi mevcut sözleşmeye göre|Mevcut sözleşme|Mevcut sözleşme|Geçerli token/parola ile|

Owner kendi hesabını/başka Owner'ı Staff işlemleriyle kapatamaz; StaffOnly sorgusu Owner/çift rolü dışlar. Hesap pasifleştirme security stamp'i değiştirir; açık oturumlar ve eski reset kodları geçersizleşir. Aktifleştirme mevcut parola ile yeni girişe izin verir; personel kaydı değişmez. Yeni RBAC/rol/permission yok. Buton gizleme yetki kanıtı değildir.

## Kanıt ve sınırlar

Başlangıç24 görüntü main React kodundan yalnız browser GET sentetik yanıtlarıyla alındı; API kabulü değildir. Son gerçek API görüntüleri ayrı raporlanır. Kod/token/parola/MFA/cookie ekran görüntüsü, console, HTML veya JSON raporuna yazılmaz. Yeni test verileri sadece sentetik; ilk Staff gerçek kabul API'siyle, yoğun liste11 ek sentetik Identity kaydı yerel fixture SQL'iyle kurulur ve bu ayrım raporlanır. Testlerde mail/SMS sağlayıcı kimlik bilgisi olmadığı ve Local mode doğrulanır. Rate limitler değiştirilmez.

## Teslim edilen kompozisyon ve görseller

[Tek HTML galerisi](previews/access-phase6/index.html) · [Masaüstü PNG](previews/access-phase6/desktop-board.png) · [Mobil PNG](previews/access-phase6/mobile-board.png). Dört görev görünümü, aynı mevcut `/yonetim/calisan-erisimleri` sayfasını gösterir; davet, rol ve reset için yeni route veya tamamlanmış ayrı hesap detay ürünü uydurulmadı. Önce/hedef/gerçek24'er normal görüntü, toplam72 karşılaştırma PNG'si vardır. Kullanıcı genel kompozisyonu onayladı. Bağımsız hedefler Faz6 içinde oluşturuldu; son kabulde yalnız kompakt bölüm kısayolları eklendi.

Liste modern beyaz yüzeyde email/durum/Çalışan-Staff/mevcut etkinlik aksiyonu sütunlarıyla düzenlendi. Mobilde kimlik ilk, durum/erişim ikinci grupta; aksiyon karşısında. Tüm satırlara destructive görünüm verilmedi; gerçek kritik onay eylemi semantik destructive Button ile ayrılır. Personel bağlantısı/ad alanı/rol editörü yok.

Davet formu ile geçerli bekleyenler ayrı yüzeylerde; kontrollü genişlik, alıcı beyanı ve kompakt footer. Mobilde form→bekleyenler sırası korunur.20'lik liste server tarafından sınırlıdır; sahte pager eklenmedi. Mevcut yönetici reset kodu formu, bağımsız Authentication reset ekranına dokunmadan aynı dilde yenilendi. Rol açıklaması gerçekten mevcut yetkileri özetler. Üstteki Yeni davet kısayolu POST yapmadan gerçek email alanına odaklar; route değiştirip diğer formları/kodları beklenmedik unmount etmez.

Mevcut kod üretiminde ManualDeliveryCode aynen kullanılır; varsayılan password alanı, göster/gizle ve teslim ettim/temizle davranışı korunur. Görsellerde kod alanları ayrıca maskelenir. Sayfadan çıkınca mevcut unmount temizliği sürer. Kodların listeye, localStorage'a, rapora veya URL parametresine yazıldığı yeni yapı yoktur.

### Hedef / gerçek farkları

Bağımsız hedef sade sidebar/topbar, statik pager, örnek davet son kullanım saati ve form açıklamaları içerir. Gerçek uygulama Faz1 kabuğunu ve mevcut API tarih/saat biçimini korur; bekleyenlerin süresi server'ın gerçek ExpiresAt değeridir. Role göre gizlenen editörler, otomatik kontrollü refresh, disabled kontroller ve sürüm/oturum hataları statik hedeften daha kapsamlıdır. Gerçek PagerV2 tek sayfada gereksiz okları göstermez; hedef örneği birebir kopyalanmaz. Aynı sentetik12 hesap/2 bekleyen davet verisi ve viewport kullanılır; statik saati eşlemek için API verisi değiştirilmedi. Tokenlar piksel eşleşmesi için açılmaz. Önemli açık hizalama/taşma/kompozisyon kusuru bulunmadı.

## Otomatik / gerçek API kabulü

| Kontrol | Sonuç ve kanıt |
|---|---|
| Web |7 dosyada109 test geçti. StaffAccounts, StaffInvitations, StaffPasswordReset, ManagementLayout, URLNavigation, Pagination, Foundation. Mevcut güvenlik/oturum/draft testleri korunur; iki native invalid/clear alan testi, PageHeader/CTA ve bölüm kısayollarının taslağı koruyan odağı için dört regresyon eklendi.|
| PostgreSQL |7 sınıfta60 test geçti; gerçek disposable PostgreSQL/Testcontainers. StaffAccountTests, StaffActivationTests, StaffInvitationTests, StaffPasswordResetTests, OwnerMfaTests, OwnerMfaRecoveryTests, BookingVerificationTests. Mükerrer/eşzamanlı davet ve kabul, instance/time/identity token sınırı, rate limit, MFA/OTP regresyonları ilgili mevcut testlerde doğrulandı.|
| Typecheck/lint/build |Üçü başarılı. Mevcut PostCSS `from` ve500kB bundle uyarıları gizlenmedi.|
| Gerçek API |[8 grup](previews/access-phase6/api-report.json): gerçek liste20/10/pager/aralık/sayfa-reset/server-clamp; email native+inline/backend400; çift submit tekPOST; normalize mükerrer409; yanlış email/expired/revoked/old/replayed token400; iptal204/kodu temizle; normal yeniden oluşturma yeni token; bağımsız davet kabul UI204 ve accepted-revoke409; durum onay/cancel focus; pasifleştirme cookie/login401; stale sürüm409; etkinleştirme204 ve mevcut parola; yönetici reset+bağımsız complete204/tek kullanımlık400; sayfadan ayrılınca kod temizliği.|
| Yetki/izolasyon |Aynı gerçekAPI raporunda anonim401/Staff403, yönetim UI yokluğu, Owner-self target404/reset400, CSRF400; gerçek ayrı yerel Faz5 Staff UUID'siyle F6 mutasyon404 ve F6 cookie'siyle Faz5 korumalı listede401. Başka ortamın hesabı değiştirilmedi. Owner MFA yok403 ve davet instance bağı ilgili60 sunucu testinde kapsandı.|
| Responsive |[24 gerçek normal görüntü](previews/access-phase6/visual-report.json):4 görev×360/390/768/1024/1440/1920. Yatay taşma, aksiyon çakışması, heading ve44px mobil hedef assertionları geçti. [Ek320/1280](previews/access-phase6/supplemental-report.json) iki gerçek API çerçevesi de geçti.|
| Uç durumlar |[84 kontrollü durum](previews/access-phase6/edge-report.json):20 hesap/davet, uzun email, empty/loading/503, native+inline validation, onay, busy/disabled, reset error ve masked-code; gerçek API kabulü olarak sunulmaz.|
| Erişilebilirlik |[84 çerçevede](previews/access-phase6/accessibility-report.json) etiketler, klavyeden görünür odak ve6164 etkin metin örneğinde en düşük4,99:1 kontrast. Disabled öğeler normal metin kontrast iddiasına katılmaz. Inline confirmation ilk eylemi odaklar; Vazgeç asıl satır butonuna döner. Yeni modal yok; mevcut mobil drawer'ın ortak testleri korunur. Tam WCAG/NVDA kabulü değildir.|
| Başarı bildirimi |[6 gerçek API çerçevesi](previews/access-phase6/success-report.json):sentetik hesabın durum değişimi sonrası uzun başarı mesajı taşmadan gösterilir; test sonunda aynı sentetik hesap yeniden aktifleştirilir.|
| Kaynak/araç |[5195 kaynak kanıtı](previews/access-phase6/source-runtime-report.json); bu daldaki dört modülün yeni içeriği gerçekten sunuluyor. [Kalite raporu](previews/access-phase6/quality-report.json):Impeccable layout/operate görsel değerlendirme ve layout/genel detector0 bulgu. Ponytail skill ile çağırıcı/state/tekrar kullanım incelemesi elle yapıldı; otomatik Ponytail executable iddiası yok. Üç bileşenin request/state gövdeleri başlangıç main ile byte/hash eşit; sadece native invalid olayının erişilebilir alan geri bildirimi eklenmiştir.|

Makine özeti: [delivery-report.json](previews/access-phase6/delivery-report.json). Tam dosya envanteri: [file-inventory.json](previews/access-phase6/file-inventory.json).

## Değişen kaynaklar

| Dosya | Değişiklik |
|---|---|
| `src/Web/src/features/staff/AccessManagement.tsx` |Mevcut tek yönetim route'unun sunum/yerleşimi; PageHeader, form kısayolu ve gerçek yetki açıklaması. Yeni veri/state katmanı değil.|
| `src/Web/src/features/staff/StaffAccounts.tsx`, `StaffAccounts.module.css` |Liste sütunları/mobil gruplar, kısa semantik rozet, mevcut onay, ortakButton ve pager footer; hesap kontrol akışı aynı.|
| `src/Web/src/features/staff/StaffInvitations.tsx` |Davet formu/bekleyenler ayrımı; ortakInput/Button, native alan validation, maskeli teslim alanı; issue/revoke/refresh değişmez.|
| `src/Web/src/features/staff/StaffPasswordReset.tsx` |Mevcut yönetici kod üretim formu için kontrollü kompozisyon/ortakkontroller; bağımsızAuthentication formu aynı.|
| `src/Web/src/app/ManagementLayout.tsx`, `.module.css` |Owner+MFA guards aynı; mevcut access çocukları tek sunum bileşenine taşındı. Yalnız artık kullanılmayan accessPanels/deliveryNote CSS seçicileri kaldırıldı; shell tasarımı değişmez.|
| `StaffInvitations.test.tsx`, `StaffPasswordReset.test.tsx`, `ManagementLayout.test.tsx` |Native alan hatası/temizleme ve tek başlık/POST yapmayanCTA odak regresyonları.|
| `tests/Web.E2E/access-v2-fixture.cjs`, `access-v2.cjs`, `access-v2-edges.cjs`, `access-v2-gallery.cjs` |Guard'lısentetik kurulum, gerçek API/görsel/geometri, kontrollü durumlar ve galeri.|
| `tests/Web.E2E/README.md`, `.github/test-plan.json`, `docs/STATUS.md`, bu rapor ve `previews/access-phase6/` |Sınırlar, ilgili test seçimi, kanıt/karşılaştırma envanteri.|

Ortak Button/Input/PageHeader/PaginationV2/ManualDeliveryCode tekrar kullanıldı; yeni bağımlılık, genel tablo framework'ü, sahte Badge/Modal paketi veya kopya auth katmanı yok. Tüm yeni ölçü/renkler var olan merkezi tokenlardan gelir. Önceki Personel/Hizmet/İşletme ve bağımsız auth ekranlarının kaynakları değiştirilmedi. Backend/API/deploy/şema/migration dosyası diff'i yok.

## Deneme hataları ve ortam koruması

İlk guard tmpfs seçeneğinin boş string değerini yanlışlıkla yok saydı; herhangi bir DB/MFA işlemi başlamadan durdu. Doğrulama mount key varlığına düzeltildi. İlk gerçek regresyon mobilde kapalı navigasyon linkine tıklamakta durdu; test kullanıcı gibi Menüyü açarak düzeltildi. Bu denemenin yalnız oluşturduğu belirli sentetik hesap/kod/audit kayıtları F6 yerel tmpfsDB'de temizlendi; mevcut10 istek/5 dakika penceresi beklendi, güvenlik limiti veya kontrol gevşetilmedi. Düzeltilmiş tam regresyon baştan geçti; ilk başarısız koşu başarılı sayılmadı. Son regresyonun yeni hesabı da sonrasında yerel test fixture'ından kaldırılarak karşılaştırmanın12 hesap/2 davet kümesi geri getirildi.

YerelDocker npipe, Development instance, DB adı, tmpfs/içport ve Local identity teslimi her veri işlemi öncesinde guard ile doğrulandı. SMTP/Netgsm sağlayıcı kimlik bilgisi test ortamına taşınmadı; mevcut davet/reset uçları zaten manuel kod teslimidir. Ana8080 `f3502b16` imajında kalır; ana56 tablo, migration şeması,8 eski container/imaj/mount/env, config/keys ve önceki yedek hashleri başlangıçla eşit. YeniF6 projesi haricinde container yeniden oluşturulmadı. Hetzner/production bağlantısı, deployment/release/GHCR, production environment/secret değişikliği yok.

## Açık işler ve durma noktası

Safari/gerçek iOS ve NVDA yapılmadı. PostCSS `from` ve bundle uyarıları kalite backlog'unda. Yerel sentetik kabul canlı mail/SMS teslimatı veya production müşteri kabulü değildir. Tam ekran okuyucu/WCAG sertifikası iddia edilmez. Önceki Faz4 tarihsel veri farkı hakkında yeni atıf yapılmadı.

Çalışma `codex/v2-access-management-redesign` dalında; kullanıcı son kabulden sonra scoped commit/push/main hedefli PR teslimini yetkilendirdi. Son head/CI kapanışı GitHub ve `.local/access-v2-final/pr-delivery.json` kaydından doğrulanır; başarılı kayıt olmadan PR hazır sayılmaz. Merge/main/8080 güncellemesi yapılmaz; sonraki faza geçilmedi.


## Faz6 son kabul ve PR hazırlığı — 09.11.2026

Kullanıcı genel kompozisyonu onayladı. Hesap listesi, davet/bekleyenler ve reset alanlarının düzeni korunarak üstte dört kompakt bölüm kısayolu eklendi. Hesaplar/Davet oluştur/Bekleyen davetler/Sıfırlama kodu butonları mevcut başlıklara odak ve kaydırma yapar; route değiştirmez, formu kapatmaz veya kodu yeniden üretmez. Formlar bağlı kalır; e-posta taslağının ve mevcut maskeli kodun bölüm geçişinde korunması test edildi. Kısayollar44px hedef ve wrap ile dar ekrana uyar. Böylece uzun mobil sayfada ilk erişim için tüm listeyi kaydırmak gerekmez; alanlar gizlenmedi. Başlık CTA'sı mevcut Yeni davet görevini korur.

[Son güvenlik kabulü](previews/access-phase6/final-security-report.json): reset kodu varsayılan maskeli; göster/gizle ve alana odakla tümünü seçerek mevcut manuel kopyalama korunur. Bölüm geçişi kodu korur; sayfa reload'ı kodu tekrar elde edemez. localStorage/sessionStorage ve console içinde geçerli kod bulunmadığı; hesap/davet okuma API'lerinin kod döndürmediği doğrulandı. Yalnız yeni sentetik reset grant'inin süresi geçici yerel audit zamanı ile sona erdirilerek400; doğru geçerlilikte204 ve tekrar400 kontrolü yapıldı. Yeni token sistemi veya backend değişikliği yok. Ekran görüntülerinde issued alanlar ayrıca maskelenir; HTML/JSON/log/trace/storageState içine ham kod/parola/cookie/MFA yazılmaz.

Mevcut hesap onayı inline kalır; iptal odağı satıra döndürür. Mevcut mobil drawer için Tab/Shift+Tab arka plan kontrollerine kaçamaz; Escape kapatır ve Menü butonuna döner. İlk yeni test, native Chrome'un adres çubuğuna geçişini anında döngü varsayımıyla yanlış değerlendirdi: `document.activeElement=BODY` ve `document.hasFocus=false`, sonrakiTab menüye dönüyordu. Projedeki Foundation testinin mevcut native dialog kuralı uygulanarak hem menü içi odak hem yalnız tarayıcıya geçiş kabul edilir, arka plan kontrolüne odak kesin olarak reddedilir. Uygulama/native dialog davranışı değiştirilmedi. Tekrarlanan reset denemesinde mevcut10 istek/5 dakika limiti429 döndü; limit veya doğrulama değiştirilmedi, tam pencere beklenerek son kontrol yeniden çalıştırıldı. İlk denemeler başarılı kabul gibi sayılmadı.

109 frontend ve60 gerçek PostgreSQL testi, typecheck/lint/build son kaynaklarla tekrar doğrulanır. Impeccable layout/operate incelemesi ve detector; Ponytail skill ile kapsam/çağırıcı/tekrar kullanım incelemesi ayrı kayıtlıdır. Yeni bağımlılık veya gereksiz bileşen eklenmedi. Önce/hedef/gerçek ayrımı ve statik hedefin daha sade menü/pager/örnek zaman farkları korunur. Küçük son fark dört yeni bölüm kısayoludur; mevcut kompozisyonu değiştirmez.

Safari/gerçek iOS/NVDA yapılmadı; PostCSS/bundle uyarıları devam eder. Ana8080 Faz5/mainf3502b16 korunur. Production/Hetzner bağlantısı, migration/restore/deployment/GHCR/release yok. PR açıldığında merge edilmez; Faz7 başlamaz.
