# V2 Faz 8 — Fotoğraflı auth görsel revizyonu

Durum: **fotoğraflı kompozisyon10.11.2026 kullanıcı tarafından onaylandı; son kabul/PR hazırlığı sürüyor**. Dal `codex/v2-auth-redesign`; başlangıç main `222cb806696213e9182fe6b2a75f7f0a5659a231` (PR248). Yalnız Faz8 commit/push/main hedefli PR yetkili; merge/main8080 güncellemesi ve Faz9 yapılmaz.

## Yüzey brief'i ve görsel yetki

Mod: Operate. Amaç mevcut yetkili hesabın güvenli giriş/kurtarma işlemini tamamlamasıdır. Ana işlem form gönderimi; bilgi sırası başlık → kısa açıklama → etiketli alanlar → birincil/geri dönüş → mevcut alternatiflerdir. Masaüstünde solda yüzde52 fotoğraf/marka, sağda kontrollü açık form yüzeyi vardır; sayfa viewport yüksekliğini doldurur. Mobilde kısa bordo başlık ve tek sütun form vardır; fotoğraf gizlenir ve indirilmez. API kaynakları aşağıdaki matristir. Loading, disabled, alan uyuşmazlığı, genel hata ve başarı geri bildirimi mevcut handler'larla korunur.

İlk sade bordo Faz8 kompozisyonu kullanıcı tarafından **onaylanmadı**. Güncel görsel yetki kullanıcının fotoğraflı revizyon talebi ve ardından paylaştığı salon görselini kullanma iznidir. Eski aydınlık giriş ve önceki V2 giriş/MFA prototipleri tarihsel referanstır; yeni fotoğraflı kompozisyon10.11.2026 son kabul görevinde kullanıcı tarafından onaylandı. İlk bağımsız sade hedef `previews/auth-phase8/target.html` tarihsel kayıttır; yeni hedef veya onaylı tasarım olarak sunulmaz.

Mevcut `AuthenticationLayout` geniş iki yüzeye dönüştürüldü. Sol tarafta bordo marka başlığı, fotoğraf ve ayrı koyu bordo mesaj alanı bulunur; metin fotoğraf üstüne bindirilmez. Sağ form28rem sınırında, kompakt ortak Button/Input ile çalışır; büyük boş zeminde yüzen küçük kart kaldırıldı. Bricolage Grotesque/Onest ve auth'a özgü merkezi token'lar kullanılır.900px altında yalnız kısa bordo başlık ve açık form vardır. Karmaşık MFA kurulum/kurtarma kodu ekranları aynı form alanında içerik kadar büyür. Handler/hook/router/API/backend/veri modeli değişmez; MFA tek input olarak kalır.

## Fotoğraf kaynağı, kullanım ve performans

- Gerçek eski kaynak `assets/plates/salon-background-neutral.png` ve640/1254 WebP türevleridir; `HEAD:src/Web/src/features/auth/AuthenticationLayout.tsx` bunları import eder. Aydınlık atmosfer ve fotoğraf/form dengesi incelendi. `salon-background-neutral.png.json`, `salon-background.png.json` önceki kullanıcı yetkisi/üretim/onay kaydını tutar. Bunlar dekoratif üretilmiş varlıklardır; gerçek müşteri işletmesi kanıtı değildir. Eski varlıklar değiştirilmedi.
- Sonrasında kullanıcı `codex-clipboard-5abbd2b3-074e-40ea-8058-fe097584f892.png` görselini verdi ve kullanımına açıkça izin verdi. Yeni revizyon **bu dosyadan** üretildi; rastgele stok veya yeni AI görseli kullanılmadı. Kaynak1672×941,1.988.008 bayt; hash/izin/encoder kaydı `src/Web/src/assets/auth-salon-webp.json` içindedir. Kullanıcının kullanım izni kaydedilir; bağımsız hukuki hak sertifikası verildiği iddia edilmez.
- Yalnız resize/WebP kodlama yapıldı:960×540 **67.480 bayt**,1672×941 **145.002 bayt**, kalite0,84. Yeniden renklendirme veya görsele obje/metin ekleme yoktur. Ekrandaki kadraj `object-fit:cover`, merkezi `--auth-photo-position` ile berber koltuğunu vurgular. Marka metni HTML'de ayrı yüzeydedir; gradient/örtü/glow yoktur.
- Taze Chrome DPR1'de1024/1440 için küçük,1920 için büyük türev seçildi;360/390/768'de gerçek fotoğraf isteği **0**. Native `picture` mobil için inline şeffaf kaynak seçer; CSS fotoğraf panelini gizler. Görünen masaüstü fotoğrafı `fetchPriority=high`, async decode ve sabit doğal boyutlara sahiptir; harici servis yoktur. `photo-report.json` gerçek kaynak ve byte eşitliğini doğrular.
- Paylaşılan PNG'ye göre aktarım azalması yaklaşık yüzde96,6 /92,7'dir. Eski fotoğraf zaten optimize olduğundan bu oran eski WebP'ye göre kazanç diye sunulmaz.1920'de yeni büyük türev eski129.732 baytlık WebP'den yaklaşık15KB büyüktür; yeni görselin daha yüksek çözünürlüğüdür. Yerel byte sonucu mobil ağ/LCP garantisi değildir.
- 1440/390 fotoğraf istekleri engellendiğinde formun x/genişlik ölçüleri değişmedi, klavye odağı ve geometri korundu. Masaüstü fallback yerel koyu yüzey/markadır; form fotoğrafa bağımlı değildir.

## Mevcut route / API / rol envanteri

| Yüzey | Kaynak ve gerçek davranış | API / sınır |
|---|---|---|
| `/giris` | `src/Web/src/features/auth/AuthenticationScreens.tsx`, `useAuthentication.ts` | `GET /api/auth/me`, `/csrf`; `POST /login`, `/logout`. Owner ilk kurulum veya MFA; Staff mevcut hesap ana sayfası. |
| MFA / kurtarma | Aynı route'un mevcut state'i; ayrı MFA route'u yok | `POST /api/auth/mfa/login`; pending oturum yönetim API'sine yetmez. Kurtarma kodu parola yerine geçmez. |
| İlk Owner MFA kurulumu | Aynı bileşen; parola yeniden doğrulama, anahtar, altı hane, sekiz tek kullanımlık kod | `POST /api/auth/mfa/setup`, `/enable`; mevcut ilk kurulum erişimi. Kodları kaydettikten sonra normal MFA girişi gerekir. |
| `/parola-yenile` | `OwnerPasswordResetRequest.tsx`; e-posta teslim seçeneği GET ile doğrulanır | `GET /api/auth/password-reset-options`; `POST /api/auth/password-reset-request`; bilinmeyen/bilinen hesap için aynı202. Kapalı kurulumda buton disabled ve manuel alternatif korunur. |
| `/parola-yenile/kod` | `PasswordResetForm.tsx`; manuel kod veya `LinkPasswordReset.tsx` aracılığıyla RAM'deki e-posta proof'u | `POST /api/auth/reset-password`; 30 dakika, tek kullanım, MFA korunur, eski oturum iptal olur. Parola uyuşmazlığında istek gönderilmez; alanlar temizlenir, hata odaklanır. |
| `/calisan/parola-yenile` | Aynı formun Staff modu | `POST /api/staff-password-resets/complete`; mevcut manuel kod ve30 dakika sınırı. |
| `/calisan/davet-kabul` | `StaffInvitationAcceptForm.tsx`; davet edilen e-posta + maskeli manuel kod + ilk parola/tekrar | `POST /api/staff-invitations/accept`;24 saat/kurulum/e-posta bağı, tek kullanım. Davet önizleme veya link lookup endpoint'i **yoktur**. Kabulden sonra açık giriş gerekir; personel kaydına otomatik eşleştirme icat edilmez. |
| `/eposta-dogrula` | `OwnerEmailConfirmation.tsx`; proof yoksa açıklama/dönüş; varsa açık onay | `POST /api/auth/recovery-email/confirm`; GET/link açma veri değiştirmez. |
| Yönetim hesabı, parola/MFA yenileme, recovery email yönetimi | `src/Web/src/app/Account.tsx`, `PasswordChangeForm.tsx`, `MfaRecoveryCodes.tsx`, `OwnerRecoveryEmail.tsx` | Bu ekranlar yeniden tasarlanmadı. İlgili mevcut regresyonlar güvenlik komşuluğu nedeniyle çalıştırıldı. |

Route/rol/dönüş politikası: `src/Web/src/app/routes.ts`, `Application.tsx`. Owner+MFA `/yonetim/isletme`, Staff `/yonetim/hesap`; geçerli izinli dönüş yolu varsa mevcut allowlist uygulanır. `useLinkProof.ts` proof'u hash'ten RAM'e alıp URL'yi temizler; local/sessionStorage'a yazmaz. Bu üç kaynak ve `useAuthentication.ts` değişmedi.

Backend analiz kaynakları: `src/Server/Features/Identity/{AuthEndpoints,MfaEndpoints,MfaRecoveryCodeEndpoints,PasswordResetEndpoints,OwnerSelfServiceResetFlow,OwnerResetDeliveryWorker,OwnerRecoveryEmailEndpoints,StaffInvitationEndpoints,StaffPasswordResetEndpoints,OwnerEmailVerificationDelivery,IdentityStartupExtensions}.cs`. Bunlar değişiklik değil mevcut sözleşmenin kanıtıdır. Bir kurulum bir firmadır; yeni tenant modeli oluşturulmadı.

## Test ortamı ve sır güvenliği

Gerçek React: `127.0.0.1:5197`; yalnız `/api` ve `/health` proxy'si `127.0.0.1:8104`. Compose `firma-randevu-auth-v2-test`, Development, tmpfs PostgreSQL `auth_design`; host DB portu yok. Npipe/Compose adı/DB/instance/port/tmpfs/Local mail/dış sağlayıcı bilgisi yokluğu guard ile doğrulanır. Backend imajı mevcut main imajıdır; backend değişmediği için yeni backend derlemesi gerekmez. **Yeni frontend doğrudan bu daldaki Vite kaynaklarından sunulur; ana8080 görüntüsü Faz8 kanıtı olarak kullanılmaz.**

Yerel testte mevcut migration'lar boş fixture'a uygulandı; yeni migration oluşturulmadı. `Initialize-AuthV2.ps1` boş olmayan DB'yi otomatik silmeyi reddeder. Yalnız bu fixture test geliştirilirken yeniden başlatıldı. Teslime eklenen initializer/fixture/API sürücüsü de ayrıca çalıştırıldı.

SMTP/SMS yoktur. Mevcut Linux Development Local teslimi kullanılır; yalnız `.test` alıcı, loopback origin, uygulama web kökü dışında0700 klasör ve0600 eml dosyası. `OwnerPasswordReset__LocalEnabled` yalnız bu yeni fixture'da açıktır. Geçerli proof'lar özel container tmpfs'inden RAM'e okunur; host'a mail/token/cookie/storageState/trace aktarılmaz. Görsellerde dolu parola/e-posta/MFA alanları, kurulum anahtarı ve kurtarma kodları maskelenir. Raporlar yalnız sonuç/grup/viewport içerir.

## Çalışan kontroller

| Kontrol | Sonuç / kanıt |
|---|---|
| Typecheck / ESLint / build | Başarılı. Üretim build'i kaynak kontrolüne alınmayan yerel `wwwroot` çıktısı üretir; çalışan8080 imajını değiştirmez. |
| Frontend |9 dosya,128 test başarılı: auth altındaki5 dosya + App, URLNavigation, ManagementLayout, Foundation. |
| Gerçek PostgreSQL / ASP.NET |11 mevcut sınıf,46 test başarılı: AuthReadiness, OwnerSession, OwnerMfa, OwnerMfaRecovery, OwnerRecoveryEmail, OwnerPasswordReset, OwnerPassword, StaffPassword, StaffPasswordReset, OwnerSelfServiceReset, StaffInvitation. |
| Gerçek tarayıcı + yerel API | `tests/Web.E2E/auth-v2.cjs`;5 akış grubu,32 maskeli masaüstü/mobil görüntü. `previews/auth-phase8/real/api-report.json`. |
| Normal responsive |13 durum ×6 genişlik =78 React görüntüsü; yatay overflow, mobil hedef, font ve kontrast kontrolleri başarılı. `actual-report.json`. Normal/uç durum toplam1200 metin örneğinde en düşük kontrast4,99:1. |
| Uç durum / klavye |10 durum ×6 genişlik =60 kontrol, ayrıca320/1280 kısa viewport; native e-posta validation, ilk klavye odağı ve görünür odak kontrolü. `edges-report.json`. |
| Karşılaştırma |78 eski fotoğraflı +78 onaylanmayan sade +78 güncel fotoğraflı React =234 görüntünün fiziksel PNG genişliği doğrulandı. HTML ve iki pano;74 görsel yolu,390px seçici ve JavaScript hatası yokluğu ayrıca doğrulandı. |
| Impeccable | Gerçek CLI `detect --json` revizyonda değişen layout/CSS,390 ve1440 giriş URL layout taraması: bulgu yok. İnsan gözüyle masaüstü/mobil kompozisyonlar ayrıca incelendi; otomatik tarama estetik onay değildir. |
| Ponytail | Kurulu skill yönergeleriyle manuel bağlı-kod incelemesi: mevcut layout/controls kullanılır; yeni provider/state katmanı/bağımlılık yok. Otomatik Ponytail analiz motoru çalıştırılmış gibi sunulmaz. |

Genişlikler360/390/768/1024/1440/1920. Kısa viewport kontrolü mobil klavye yüksekliğine ancak yaklaşıktır; gerçek cihaz kabulü değildir. Normal ve hata/busy durumlarında uzun açıklamalar, formlar, butonlar ve tekrar bağlantıları kontrol edilir; gizli kodlar tek input'ta yapıştırılabilir, numeric/text inputMode değişimi gerçek API akışında doğrulanır.

İlk sade sürümün frontend denemesinde iki test eski çıplak input'un DOM kardeşini bekliyordu. Ortak Input kapsayıcısı nedeniyle test kapsayıcıdan sonraki hatayı denetleyecek şekilde uyarlandı; aria-describedby, aria-invalid, hata odağı ve alan temizliği assertion'ları kaldırılmadı. Fixture geliştirmesindeki modül/yazı kodlaması/bekleme ve LocalEnabled eksikleri giderildi; bu başarısız denemeler başarı sayılmadı. Ek dördüncü yönlendirme denemesi10 istek/5 dakika sınırına çarptı; gerçek429 ayrıca kaydedildi. Fotoğraf testindeki ilk selector iki farklı “parolamı unuttum” bağlantısını eşleştirdi; exact erişilebilir adla düzeltildi, uygulama değişmedi. Son sürücü aynı güvenlik limitini değiştirmeden üç kötü dönüş adresini test eder; sahte IP veya limit gevşetme yoktur.

## Güvenlik regresyonları

- Gerçek UI/API: CSRF'siz login400; yanlış kullanıcı/parola401; ilk kurulum Owner yönetim erişimi403; pending MFA erişimi401; doğru kurulum/enable/recovery girişi; Owner ana sayfa dönüşü.
- Yerel mail capture: e-posta doğrulamada açık POST, hash temizliği; bilinmeyen/bilinen Owner reset isteğinde eş202; parola uyuşmazlığında temizleme; link reset204, replay400, eski Owner oturumu401 ve MFA'nın korunması.
- Gerçek UI/API: manuel davet204, tekrar400, açık Staff girişi, Staff ana sayfası ve Owner API403; Staff reset204/replay400/eski oturum401. Geçersiz proof400; üç kötü donus parametresi aynı origin'de güvenli Staff ana sayfasına gider; storage boş.
- Gerçek PostgreSQL sunucu testleri ayrıca expiry, başka instance/e-posta/rol bağı, iptal/reissue, hesap kilidi, kurtarma kodunun tek kullanımı, CSRF, session cookie HttpOnly/SameSite, paralel kabul/reset ve commit/audit rollback güvenliklerini sınar. **Bunlar her senaryonun ayrıca tarayıcıdan tekrarlandığı iddiası değildir.** Manuel Owner reset UI'sının form testleri ile gerçek backend reset/CLI testleri ayrı kanıtlardır.
- Authentication bypass veya yetki gevşetmesi tespit edilmedi; backend otoritesi ve mevcut limitler değişmedi. Gerçek SMTP/SMS/internet/production testi yapılmadı.

## Görsel teslimat ve farklar

[Tek HTML galeri](previews/auth-phase8/index.html), [masaüstü pano](previews/auth-phase8/desktop-board.png), [mobil pano](previews/auth-phase8/mobile-board.png). Her temel ekranda önce/hedef/gerçek; genişlik seçimi ve gerçek API/başarı/hata kanıtları bulunur.

Üçlü karşılaştırma **eski aydınlık fotoğraflı giriş / kullanıcı tarafından onaylanmayan sade bordo Faz8 / yeni fotoğraflı Faz8** sırasındadır. Giriş, MFA, şifremi unuttum, davet ilk sıradadır; toplam13 durumun tamamı aynı galeridedir.1440 masaüstü ve390 mobil panolar yenilendi. Altı genişlik seçilebilir. Tarihsel `target/` artık karşılaştırma sütunu değildir.

Üç sütun da gerçek React frontend'in kontrollü sentetik browser yanıtlarıdır; gerçek API kabulü yerine geçmez. Güncel `real/`32 görüntü yeniden gerçek yerel ASP.NET/PostgreSQL ve yalnız sentetik hesapla çekildi; production/müşteri kanıtı değildir. Özel değerler maskelidir.

Eski düzen formu solda, aydınlık fotoğraf/uzun marka mesajını sağda sunuyordu. Sade Faz8 ortada küçük beyaz/bordo blok kullanıyordu. Yeni düzen geniş fotoğraf/markayı solda, kontrollü formu sağda iki tam yüzey olarak kurar. Kullanıcının verdiği sıcak ışıklı koyu salon, beyaz form ve bordo metin zemini arasında kontrast oluşturur. Mobilde fotoğraf kaldırılması bilinçli hiyerarşi kararıdır; form başlığı96px'te başlar. Başlıkların dengeli satır sarımı, davet ekranında tek başına kalan son sözcüğü önler. Gerçek açıklamalar ve auth alternatifleri kesilmedi. Tarihsel referansla piksel eşitliği hedeflenmez; yeni kompozisyon10.11.2026 kullanıcı tarafından onaylandı.

## Dosya envanteri

- Ürün: `AuthenticationLayout.tsx`, `AuthenticationScreens.module.css`, `AuthenticationScreens.tsx`, `PasswordResetForm.tsx`, `StaffInvitationAcceptForm.tsx`, `OwnerPasswordResetRequest.tsx`, `OwnerEmailConfirmation.tsx` — hepsi `src/Web/src/features/auth/` altında. Revizyonda yalnız layout ve bu CSS yeniden değişti; formların davranışı önceki Faz8 ile eşittir. Ek olarak `src/Web/src/styles/tokens.css` içinde yalnız `.auth-theme` token bloğu; `src/Web/src/assets/auth-salon-{960,1672}.webp` ve `auth-salon-webp.json` eklendi.
- Bir test uyarlaması: aynı dizindeki `PasswordReset.test.tsx`.
- Tarayıcı kanıtı/fixture: `tests/Web.E2E/auth-v2{,-fixture,-visuals,-edges,-gallery}.cjs`, `auth-v2-photo.cjs`, `auth-v2-compose.yaml`, `auth-v2-vite.config.mjs`, `Initialize-AuthV2.ps1`; mevcut TOTP/geometri/kontrast yardımcıları yeniden kullanılır. Kullanım `tests/Web.E2E/README.md` içinde.
- Belgeler/plan: bu rapor, `docs/STATUS.md`, auth bölümünün güncel gerçeği için `DESIGN.md` ve `docs/PRODUCT.md`, `.github/test-plan.json`; `previews/auth-phase8/` hedef/HTML/pano/görüntü/JSON kanıtları. Ayrıntılı hash envanteri `source-integrity.json` içinde.

## Ortam koruma ve açık işler

Ana yerel56 tablo içerik özeti, mevcut container kimlik/imaj/environment/mount özetleri, config dosyaları, özel yedek dosyaları ve DataProtection anahtar özeti önce/sonra eşittir. Gerçek veriler rapora kopyalanmaz; yalnız eşitlik sonucu yayımlanır. Main ve ana8080 Faz7 olarak kalır; Hetzner/production bağlantısı, ödeme, release, GHCR veya deployment yoktur. Kaynak test imajı ile main'in backend'i aynıdır; yeni React5197 bu dalın kaynaklarıdır.

Safari, gerçek iOS ve NVDA kabulü yapılmadı. Mevcut Vite/PostCSS `from` backlog kaydı ve565,93kB ana bundle/500kB uyarısı korunur; bunlar gizlenmedi, bu fazda bağımlılık veya bundle mimarisi değiştirilmedi. Son build logunda bundle uyarısı vardır; PostCSS kaydı önceki Vite logundan gelir. Kullanıcı10.11.2026 commit/push/PR ve son head CI takibini yetkilendirdi. PR teslimi yalnız son head CI başarıyla doğrulandıktan sonra hazırdır; merge/main/8080 yetkisi yoktur.

## 10.11.2026 son kabul ve PR hazırlığı

Kompozisyon yeniden tasarlanmadı. Onaylanan fotoğraf/marka/form oranı,28rem form sınırı ve900px mobil başlık korunur. Başlık, MFA ve şifremi unuttum formunun masaüstündeki optik dengesi dört temel ekran × beş viewport/yükseklik koşulunda incelenir. Fotoğraf üzerinde marka yazısı yoktur; yazı ayrı bordo yüzeydedir. “Fotoğraf üstü metin kontrastı” diye yanlış bir kabul sunulmaz.

Parola görünürlük butonu mevcut auth ekranlarında yoktur; bütün parola/kod alanları mevcut semantiğiyle maskelidir. Olmayan bir özellik test edilmiş gibi sunulmadı ve bu dar son kabulde yeni bir göster/gizle özelliği eklenmedi. Gerçek Chrome200% zoom'u ayrı geçici profilde `chrome://settings/appearance`200% seçimiyle uygulanır; DPR2 ve yaklaşık yarıya düşen CSS viewport ölçülür. Bu CSS transform/pinch zoom taklidi değildir. Safari/iOS/NVDA sınırlaması devam eder.

Fotoğraf telif/provenance incelemesi: kullanıcı ekinin RGB piksel içeriği mevcut `src/Web/src/assets/salon-login.jpg` ile1672×941 boyutta birebir eşittir (kanal başına ortalama mutlak fark0). `docs/archive/2026-10-02/P02.md` P02-10 kaydı görselin yerleşik image_gen üretimi ve JPEG85 dönüşümünü belgeliyor. Kullanıcı bu ticari ürün için kullanımına açıkça izin verdi ve kompozisyonu onayladı. Stok lisansı satın alındığı veya bağımsız hukuki uygunluk sertifikası bulunduğu iddia edilmez; mevcut kaynak/izin kayıtlarında bilinen bir telif sorunu tespit edilmedi. Bu kayıt `auth-salon-webp.json` içine de işlendi; görselin kendisi değiştirilmedi.

Son kabulde128 frontend/46 gerçek PostgreSQL testi, typecheck/lint/build,5 gerçek API grubu/32 maskeli görüntü,78 normal/60 uç durum ve6 fotoğraf kaynak/fallback kontrolü tekrar geçti. İlk başlatmada test fixture'ı makine yeniden başlatması nedeniyle durmuştu; guard doğrulaması doğal olarak başarısız oldu. Yalnız yeni izole tmpfs fixture mevcut şemayla tekrar başlatıldı. Ana8080 veya başka veritabanı yeniden oluşturulmadı.

Yeni toplam CLS ölçümü ilk açılışta0,025–0,086 arasında; oturum kontrolü placeholder'ından forma geçiş ve font swap kaynakları gözlendi. “Toplam CLS0” sonucu iddia edilmez. Başlangıçta yalnız sıfır bekleyen yeni test başarısız oldu. Önceki128/46 testte böyle bir koşul yoktur. Kullanıcı bu ölçümü dürüstçe raporlayıp fotoğraf geometrisini ayrı zorunlu test yapmayı açıkça onayladı; sonraki talebiyle≤0,1 hedefi bütün ekranlarda zorunlu kabul oldu. Aşağıdaki CLS ayrıntısı bu son kararı ve düzeltmeyi belgeler. Diğer güvenlik/regresyon assertion'ları korunur.

Aynı çalışma ağacındaki WhatsApp plan/prototipi kullanıcı kararıyla bekler. `docs/ROADMAP.md`, `docs/plans/P12.md`, `docs/ui-redesign/30-whatsapp-reminders.md`, WhatsApp preview'ları ve PRODUCT/STATUS içindeki ilgili satırlar Faz8 commit'ine dahil edilmez. Ortak belge değişiklikleri index'e yalnız Faz8 bölümü seçilerek alınır; çalışma ağacındaki ilgisiz içerik korunur.

## CLS ayrıntılı son kabul — 10.11.2026

İlk52 senaryolu ölçümde en yüksek CLS **0.10059556** idi; davet ekranı0,1 sınırını az miktarda aştı. Aynı hedef korunarak CSS kök nedeni düzeltildi. `.card` içindeki kapsayıcı artık ayrılmış alanı doldurur; içerik flex ile yine ortalanır. Böylece oturum kontrolü78px bir kutudan500px forma dönüşürken kapsayıcının kendisi yukarı taşınmaz. Marka satırına mevcut token ile açık line-height verildi; fallback font→web font geçişinde başlık bandının75px→72px daralması önlendi. Font dosyaları, fotoğraf, sayfa oranları ve auth mantığı değişmedi.

**Son52 ölçümün en yükseği 0.01709519; hedef CLS≤0,1 bütün ekran/önbellek/genişlik durumlarında geçti.** Aşağıdaki değerler maksimum CLS session-window ölçümüdür; kullanıcı etkileşiminden sonraki kaymalar JSON'da ayrıca listelenir, Web CLS tanımı gereği puana dahil edilmez. MFA/kurulum gibi state ekranları mevcut giriş/etkinleştirme adımlarından sonra açılır; bağımsız MFA route'u varmış gibi ölçülmez.

| Ekran |1440 soğuk|1440 sıcak|390 soğuk|390 sıcak|
|---|---:|---:|---:|---:|
|Giriş|0.00011373|0.00011373|0.00000000|0.00000000|
|Şifremi unuttum|0.00285914|0.00285914|0.01709519|0.01709519|
|Owner kod|0.00016444|0.00011373|0.00000000|0.00000000|
|Staff kod|0.00011373|0.00011373|0.00000000|0.00000000|
|Davet|0.00010493|0.00011373|0.00000000|0.00000000|
|MFA|0.00011373|0.00011373|0.00000000|0.00000000|
|MFA kurtarma|0.00011373|0.00011373|0.00000000|0.00000000|
|MFA kurulum|0.00011373|0.00011373|0.00000000|0.00000000|
|MFA etkinleştirme|0.00009917|0.00011373|0.00000000|0.00000000|
|Kurtarma kodları|0.00011373|0.00011373|0.00000000|0.00000000|
|Link reset|0.00001187|0.00016444|0.00000000|0.00000000|
|E-posta doğrulama|0.00010981|0.00010981|0.00134631|0.00134631|
|Eksik bağlantı|0.00000000|0.00011373|0.00000000|0.00000000|

### Font ve oturum kontrolü tanıları

Normal soğuk/sıcak testlerde Playwright request interception kullanılmadı; HTTP tarayıcı önbelleği açık tutuldu. Yeni context soğuk, aynı context yeniden gezinme sıcak senaryodur. Her yanıtta font/fotoğraf transferSize, encodedBytes ve responseEnd kaydedilir; sıcak cache etkisi varsayılmaz. Ayrı5198→8105 loopback HTTP fixture yalnız sentetik auth yanıtları verir; ürünün gerçek React/CSS/font/asset kaynakları5197 ile aynıdır. Bu fixture güvenlik/API kanıtı değildir. Gerçek API kabulü5197→8104 raporundadır.

| Tanı |1440 CLS|390 CLS|
|---|---:|---:|
|Onest400ms gecikmeli|0.00011546|0.00000000|
|Bricolage400ms gecikmeli|0.00000281|0.00000000|
|Oturum kontrolü300ms gecikmeli|0.00009917|0.00000000|

Onest etkisi form etiketleri/bağlantı metinlerinin yatay ölçülerinde; Bricolage etkisi marka ve başlık yazısında gözlenir. LayoutShift kaynaklarının tag/id/region/fontFamily ve önce/sonra dikdörtgenleri rapordadır; node input değerleri veya sırlar okunmaz. Gecikmeli font probları yalnız nedensel tanı içindir ve interception nedeniyle sıcak cache kanıtı olarak kullanılmaz. Bu6 tanının tümü0,1 altındadır.

Fotoğraf alanı önceden ayrılmış grid satırı ve width/height verilmiş absolute img ile sabittir. Fotoğrafı bilerek geciktiren testte yerleşmiş formun x/y/genişlik/yüksekliği yükleme öncesi-sonrası birebir eşittir. İlk istek1; üç auth rotasından sonra yine1. Mobilde0 fotoğraf isteği; fallback ve düşük ekran yüksekliğinde aksiyon erişimi geçti. Onaylı dört ana ekranın yükleme sonrası başlık/form/fotoğraf dikdörtgenleri CSS düzeltmesinden önce-sonra birebir eşittir.

Kullanıcı10.11.2026 toplam CLS'nin gerçek ölçümüyle raporlanmasına ve fotoğraf geometrisinin ayrı zorunlu kabulüne açıkça izin verdi; ardından ayrıca≤0,1 hedefini belirledi. Yeni testin ilk “tam0” varsayımı başarısız olarak kaydedildi; otomatik incelemenin bu koşulu gevşetme reddi aşılmadı. Kullanıcı kararı sonrası fotoğraf gecikme assertion'ı eklendi ve52 senaryo için≤0,1 zorunlu kapısı uygulandı. Mevcut128 frontend/46 PostgreSQL güvenlik doğrulaması kaldırılmadı veya gevşetilmedi.

Bu yerel laboratuvar kabulüdür; gerçek kullanıcı saha CLS/LCP, Safari/gerçek iOS/NVDA veya mobil donanım klavyesi kabulü değildir.

## Logo için ayrıca verilen main yetkisi

Faz8 ilk head `70df4d97f630e8587aff5338fbba4e827ab6fcf0`, PR249 CI42710271285 ile başarılıydı. Kullanıcı sonrasında ürün logosunu ayrı olarak doğrudan main'e göndermeyi açıkça onayladı. Yalnız13 logo dosyasını içeren `b19ec2357d3ff9e776cad0d887e6bd4a8e0a4057` main'e normal fast-forward push edildi; Faz8 veya WhatsApp main'e alınmadı. Yerel main yalnız bu logo commit'ine fast-forward edildi;8080 ve production güncellenmedi. Faz8 dalına main'deki logo alındı; yalnız ortak test-plan/STATUS çakışmaları çözülerek iki kapsamın kayıtları korundu. Bu, PR249'un main'e merge edilmesi değildir. Logo zaten main tabanında bulunduğundan güncel PR diff'ine logo kaynakları girmez. Son PR head için CI yeniden doğrulanır; ilk head'in yeşil sonucu yeni head'in kanıtı sayılmaz.
