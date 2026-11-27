# Firma Randevu V2 — Mevcut arayüz incelemesi

> Bu belge GÖREV 1 kaynak/kontrol kaydıdır; altı belge sınırı o teslimi anlatır. GÖREV 2 güncel kararları [07](07-final-design-decisions.md), taslakları [11](11-page-wireframes.md), sonraki işi [14](14-next-implementation-tasks.md) içindedir. Mevcut ürün tespitleri değiştirilmedi.

Tarih: 06.11.2026. Durum: **analiz tamamlandı; yeniden tasarım ve uygulama onayı bekliyor**.
İncelenen başlangıç: `main`, `8a842b81e9c755e56bdc7151401cb0d9cd64ac9d`; başlangıç çalışma ağacı temizdi.

## 1. Kapsam ve kanıt sınırı

Bu çalışma yalnız `docs/ui-redesign/` içindeki altı belgedir. Ürün kodu, test kodu, paketler, DESIGN.md, mevcut yüzey brief'leri, STATUS, CI, environment, backend, migration ve veri değiştirilmez. Deploy, servis başlatma, gerçek hesapla giriş, mesaj/ödeme veya veri yazma yapılmaz. “V2” burada arayüz yenilemesinin adıdır; yeni backend sürümü veya veri modeli değildir.

İnceleme yöntemi: route çözümleyicileri → layout/ekranlar → bileşenler/hook'lar → API istemcileri → sunucudaki ilgili endpoint/yetki/DTO → mevcut test ve CSS kaynakları. `src/Web/src` altında 53 test dışı TSX dosyası ve 30 `*.test.tsx` dosyası bulundu; tam modül listesi [bileşen mimarisindedir](04-component-architecture.md). Kaynakta bulunan davranış, bu oturumda çalıştırılmış kabul sonucu olarak sunulmaz.

Görsel yetki: kullanıcının eklediği `FirmaRandevu Modern Randevu Paneli.png` kompozisyon ve görsel dil referansıdır. Downloads konumundaki dosya taşınmaz/kopyalanmaz; depo tesliminin taşınabilir görsel eki değildir. Görseldeki metinler, sayılar, logo ve özellikler ürün gereksinimi sayılmaz.

Mevcut görsel sistem [DESIGN.md](../../DESIGN.md), [tokenlar](../../src/Web/src/styles/tokens.css), [global stiller](../../src/Web/src/styles/global.css) ve [.impeccable/surfaces](../../.impeccable/surfaces) kayıtlarından okundu. Yerel tarihsel `saved-1280.png` ve `service-create-320.png` görüntüleri `.local/minimal-navigation/browser/` altında incelendi. Renk ve form dili kaynakla örtüşse de eski görüntüde açılır menü grupları var; güncel `ManagementLayout.tsx` doğrudan bağlantılar kullanıyor. Bu yüzden bu görüntüler **güncel ekran kabulü değildir**, önce/sonra piksel tabanı yapılmamalıdır.

Impeccable `context` bir kez çalıştı; kökte PRODUCT.md aradığı için `NO_PRODUCT_MD` bildirdi. Gerçek ürün kaynağı [docs/PRODUCT.md](../PRODUCT.md) ve DESIGN.md doğrudan okundu; kullanıcı yalnız altı belgeye izin verdiğinden kurulum/bağlam dosyası oluşturulmadı. `detect --target src/Web/src --json` sonucu `[]`: dedektör bulgusu yoktur; erişilebilirlik, performans veya çalışan ekran sertifikası değildir. Canlı tarayıcı, Lighthouse, ekran okuyucu ve dokunma testi yapılmadı; 0–4 sağlık puanları bu kanıt düzeyiyle verilmedi.

## 2. Teknoloji ve mimari

Sürümler 06.11.2026 tarihinde **depoda sabitlenmiş değerlerdir**; en yeni sürüm veya yükseltme önerisi değildir.

| Alan | Gerçek kaynak ve tespit |
| --- | --- |
| Çalışma zamanı | [package.json](../../src/Web/package.json): React/React DOM `19.3.0`, `react-router` `8.4.0`; Node `>=24.15.0 <25` |
| Derleme | Aynı dosya: Vite `8.3.3`, TypeScript `6.0.3`, React Vite eklentisi `6.1.1` |
| Kalite | ESLint `10.11.0`, typescript-eslint `8.71.0`, hooks eklentisi `7.1.1`, Vitest `5.0.3`, jsdom `30.1.1`; [tsconfig](../../src/Web/tsconfig.json) strict/noUnused/noEmit |
| E2E | [tests/Web.E2E/package.json](../../tests/Web.E2E/package.json): Playwright `1.63.0`; `npm test` yalnız `navigation.cjs` çağırır, bütün E2E'ler değildir |
| Stil | CSS Modules, `tokens.css`, `global.css`; sınıf paylaşımında `composes`; UI kit/Tailwind/CSS-in-JS yok |
| Takvim/grafik | Frontend çalışma zamanı bağımlılıklarında FullCalendar, grafik kütüphanesi, ikon veya form kiti yok; haftalık görünüm yerel React/CSS |
| Navigasyon | [App.tsx](../../src/Web/src/App.tsx): public `/randevu/*` ve genel `*`; [routes.ts](../../src/Web/src/app/routes.ts) içinde elle çözümlenen yönetim/auth yolları |
| Veri | Feature bazlı `*Api.ts`, `fetch`, yerel React state/ref/effect; Redux/React Query yok; yanıt doğrulayıcıları mevcut |
| İki frontend girişi | [main.tsx](../../src/Web/src/main.tsx) → App; [operator main](../../src/Web/src/features/subscription-operator/main.tsx) → OperatorApplication. Operatör normal yönetim menüsünün sayfası değildir |
| Paketleme | [vite.config.ts](../../src/Web/vite.config.ts): normal çıktı `src/Server/wwwroot`, `--mode operator` çıktısı `src/Operator/wwwroot`; kök asset base `/`; sunucular statik çıktı sunar |
| Backend sınırı | [Server.csproj](../../src/Server/Server.csproj), [Operator.csproj](../../src/Operator/Operator.csproj), [AppDbContext](../../src/Server/Infrastructure/AppDbContext.cs). ASP.NET Core/PostgreSQL/Identity mevcut; yenileme bunlara dokunmayı gerektirmez |

## 3. Roller ve erişim

| Aktör | Mevcut erişim | Korunacak sınır / kaynak |
| --- | --- | --- |
| Owner + MFA | İşletme, saatler, personel, hizmetler, rezervasyon ayarları, randevular, çalışan erişimleri, hesap, abonelik okuma, audit | [ManagementLayout](../../src/Web/src/app/ManagementLayout.tsx); [IdentityStartupExtensions](../../src/Server/Features/Identity/IdentityStartupExtensions.cs): `Owner` rolü + `amr=mfa` |
| Owner, MFA kurulmamış | MFA kurma ve kurtarma kodlarını saklama | [AuthenticationScreens](../../src/Web/src/features/auth/AuthenticationScreens.tsx); kurulum tamamlanmadan yönetim açılmaz |
| Staff | Hesap/parola değiştirme; giriş/davet/sıfırlama akışları | Layout yalnız `security` bölümünü açar; başka yönetim URL'si erişim izni yok durumu verir. Staff için takvim/personel yönetimi yok |
| Misafir müşteri | Rezervasyon; tek randevu erişim kanıtıyla sonuç/iptal | [PublicBooking](../../src/Web/src/features/public-booking/PublicBooking.tsx), [PublicAppointmentAccessEndpoints](../../src/Server/Features/Scheduling/PublicAppointmentAccessEndpoints.cs). Telefon veya ID tek başına erişim sağlamaz |
| SubscriptionOperator + MFA | Ayrı uygulamada firma seçimi ve abonelik mali kayıtları | [OperatorIdentity](../../src/Operator/OperatorIdentity.cs), [SubscriptionLedger](../../src/Operator/SubscriptionLedger.cs). Owner ile aynı rol/oturum değildir |

Rolü yalnız sidebar görünürlüğü belirlemez; backend yetkisi devam eder. `/` veya `/yonetim` Owner'ı işletme bilgilerine, Staff'ı hesaba, yetkisizi girişe yönlendirir; dashboard'a yönlendirme yoktur ([Application](../../src/Web/src/app/Application.tsx)).

## 4. Müşteri rezervasyon akışı

Gerçek akış [BookingWizard.tsx](../../src/Web/src/features/public-booking/BookingWizard.tsx) ve [publicBookingApi.ts](../../src/Web/src/features/public-booking/publicBookingApi.ts) içinde **beş adım**dır:

1. Sayfalı hizmet kataloğu: ad, süre, fiyat; boş katalog işletmeyle iletişim önerir.
2. Seçili hizmete uygun sayfalı çalışan listesi; çalışan seçimi zorunludur. “Herhangi biri” veya şube seçimi mevcut UI değildir.
3. İşletme rezervasyon ufku içinde tarih ve gerçek uygun saatler; İstanbul saati. Hizmet/çalışan değişimi önceki slotu geçersizleştirir.
4. Asgari ad/soyad ve Türkiye cep telefonu; doğrulama isteği. Üyelik, e-posta veya ödeme alınmaz.
5. OTP doğrulama ve son kontrol; kodun süresi/tekrar isteme zamanı/429 bekleme; doğrulama saati tutmaz. Son kayıtta sunucu uygunluğu yeniden belirler.

`requestKey`, hizmet/politika sürümü, challenge kimliği/sırrı ve `verifiedUntil` görsel yeniden düzenlemeyle kaybolmamalı. Kayıt sonucu belirsizse yeni talep oluşturulmaz; içerik ve aynı anahtar korunarak tekrar denenir. Pending ve Confirmed ayrı başarı metinleridir.

[BookingResult](../../src/Web/src/features/public-booking/BookingResult.tsx) ilk sonuçtan sonra erişim bağlantısı hazırlar; kopyalama başarısızsa elle kopyalanacak alan açar. Bağlantı hazırlanamadığında randevu zaten kaydedilmiş olabilir. `#erisim` kanıtı router geçmişe kopyalamadan URL'den çıkarılır, bellekte tutulur. İptal, onay ve POST gerektirir; süre/durum/sürüm kontrolüne bağlıdır. Belirsiz iptal aynı komutla çözülür. Takvime ekleme, müşteri geçmişi, tekrar rezervasyon veya telefonla sorgu UI'si yoktur.

Gerçek SMS'in etkin olduğu bu çalışmada doğrulanmadı; [PRODUCT](../PRODUCT.md) ve [STATUS](../STATUS.md) gerçek gönderim kabulünün ertelendiğini belirtir. SMS/e-posta adaptörlerinin bulunması teslim edildi bildirimi üretmeye yetmez. Gönderim kapalı/sınırlı/başarısız durumları korunur.

## 5. Responsive ve erişilebilirlik: kaynak bulguları

| Yüzey | Uygulanan davranış | V2 etkisi |
| --- | --- | --- |
| Yönetim | [ManagementLayout.module.css](../../src/Web/src/app/ManagementLayout.module.css): 900px ve altında menü kapalı başlar, üstte Menü; hesap mobil menüde. Masaüstü token ile 15rem / 4.5rem ray. Escape ve odak dönüşü TSX'te | Bordo menü yalnız arka plan değişimi değildir; bağlantı/hover/odak metinlerinin ayrı tokenları gerekir |
| Yönetim panelleri | Aynı dosyada `management-content` container, 54rem üstünde güvenlik/erişim panelleri iki sütun | Sidebar açık/kapalıyken kullanılabilir içerik genişliği esas alınır |
| Kimlik | [AuthenticationScreens.module.css](../../src/Web/src/features/auth/AuthenticationScreens.module.css): 900px altında fotoğraf üst alan; 901–1300 arası başlık ölçeği. Yerel WebP `srcSet` | Fotoğrafın mobil formu geciktirmemesi; mevcut bütün MFA durumlarının sığması |
| Public booking | [PublicBooking.module.css](../../src/Web/src/features/public-booking/PublicBooking.module.css): 54rem altında tek sütun, kısa adım metni, seçim özeti, tam genişlik işlemler; masaüstü 21rem özet | Beş adım ve değiştir bağlantıları korunarak mobil hiyerarşi sadeleştirilir |
| Haftalık görünüm | [WeeklyAppointments.module.css](../../src/Web/src/features/appointments/WeeklyAppointments.module.css): 7 günlük şerit; container 30rem altında 4, 16rem altında 2 sütun; ayrıntı satırları küçüldükçe alt alta | 320px'te taşmayan gün seçici; olmayan haftalık saat ızgarası varmış gibi gösterilmez |
| Randevu form/liste | [Appointments.module.css](../../src/Web/src/features/appointments/Appointments.module.css): 54/30/14rem container uyarlamaları | Uzun ad, çok çalışan, hata ve saat seçiminde tekrar ölçülmeli |
| Saatler/personel/hizmetler | [WeeklyHoursEditor.module.css](../../src/Web/src/components/WeeklyHoursEditor.module.css) 42rem, [StaffMembers.module.css](../../src/Web/src/features/staff/StaffMembers.module.css) 42rem, [Services.module.css](../../src/Web/src/features/services/Services.module.css) 40rem | Sütunlar etiketli mobil satırlara dönüşür; bütününü düz masaüstü tabloya çevirmemek gerekir |
| Audit/ayar/abonelik | [AuditLog.module.css](../../src/Web/src/features/audit/AuditLog.module.css) 56rem; ilk denetimde `BookingPolicy.module.css` 40rem (Faz4'te [BusinessSettings.module.css](../../src/Web/src/features/business/BusinessSettings.module.css) ile değiştirildi); [Subscription.module.css](../../src/Web/src/features/subscriptions/Subscription.module.css) 32rem | Bilgi sırası ve durum açıklaması korunmalı |
| Operatör | [SubscriptionOperator.module.css](../../src/Web/src/features/subscription-operator/SubscriptionOperator.module.css): 48rem altında firma tablosu mobil düzen, 32rem altında alanlar tek sütun | Başka firma verisiyle karışmayan hedef kimliği bütün genişliklerde görünür |

Olumlu kaynak kanıtı: global 44px hedef/48px alan, görünür odak, `prefers-reduced-motion`; yönetimde skip link, route başlık odağı, `aria-current`; formlarda etiketler; radio/fieldset ile seçim; hata için odaklanan [ErrorMessage](../../src/Web/src/components/ErrorMessage.tsx); ortak sayfalama. Bunlar runtime'da WCAG 2.2 AA geçti iddiası değildir.

## 6. Öncelikli bulgular ve tasarım borcu

P0/P1 çalışma zamanı arızası bu kaynak incelemesinde doğrulanmadı. Aşağıdaki önemler **yenilemenin planlama önceliğidir**; kanıt olmadan erişilebilirlik ihlali veya güvenlik açığı ilan edilmez.

| ID / öncelik | Kanıt ve kullanıcı etkisi | Önerilen işlem |
| --- | --- | --- |
| A01 / P1 kapsam | Route/layout ve paketlerde dashboard, müşteri listesi, raporlar, sosyal giriş yok. Referansın kopyalanması çalışmayan kontroller üretir | Dashboard adımı bir karar kapısıdır; yeni özellik otomatik eklenmez. Envanterdeki sınırları uygula |
| A02 / P1 veri kapsamı | [AppointmentListEndpoints](../../src/Server/Features/Scheduling/AppointmentListEndpoints.cs) `week`: yedi günün sayısı + **yalnız seçilen günün** sayfalı kayıtları. Satırlarda gelir yok | Tüm hafta blokları/ay ızgarası/gelir grafiği bu DTO'dan çıkarılmaz. Mevcut haftalık gündem yeniden tasarlanır |
| A03 / P1 semantik renk | Mevcut tokenlar mavi/lacivert; `--primary`, `--focus`, hata ve nav yüzey rolleri bağlı. Kırmızı marka ile tehlike karışabilir | [03](03-design-system-spec.md) semantik token ayrımı ve açık işlem metinleri |
| A04 / P2 token bağı | `tokens.css` içinde yönetim/publiğin de kullandığı `--auth-*`, eski `--auth-orange` adı maviye alias; CSS'te breakpoint ve bazı tipografi değerleri literal | Uyumluluk alias'larıyla kademeli isim/ölçü normalleştirme; toplu arama-değiştirme yok |
| A05 / P2 tekrar | Global submit stilleri ve feature CSS'lerinde `primary`, `danger`, select/işlem grupları tekrarları; DefinitionManagement üzerinden kısmi paylaşım var | Mevcut paylaşımı genişlet; her HTML elemanı için wrapper/kapsayıcı framework kurma |
| A06 / P1 davranış kaybı riski | Layout'taki `BusinessProfile` hidden iken mount kalır: taslak ve onaylı işletme başlığı korunur. Nav guard, belirsiz işlem ref'leri ve sayfalama yerel state taşır | Layout'u outlet modeline taşırken koşulsuz unmount etme; önce ilgili regresyonu belirle |
| A07 / P2 kanıt açığı | İncelenen eski görsellerde menü güncel TSX'ten farklı; bu oturumda yeni capture yok | Uygulama öncesi sentetik güncel baseline; dört genişlik + gerçek API kabulü |
| A08 / P2 operatör erişilebilirliği | Operatör formu `popover="manual" role="dialog"`; Escape/ilk odak/geri dönüş var; kaynakta modal odak döngüsü/inert yönetimi yok | Form modal gibi tasarlanacaksa arka plan/Tab davranışı ayrıca doğrulanmalı; export'un auto popover'ıyla tek tipe zorlanmamalı |
| A09 / P2 performans ölçümü | Application/ManagementLayout feature'ları statik import eder; kimlik fotoğrafı öncelikli yüklenir; ölçülmüş bundle/LCP yok | Önce iki build'in boyutunu ve mobil form zamanını ölç. Kanıtsız memo/lazy veya yeni paket önerme |

Mevcut ana işlem mavisi üzerinde beyaz sRGB kontrastı yaklaşık 4.86:1 hesaplandı. Bu, paletin tamamının veya opacity/hover durumlarının geçtiği anlamına gelmez. Yeni paletin ölçüleri [03](03-design-system-spec.md) içindedir.

## 7. Yeniden kullanım ve kapsam dışı özellikler

Korunacak: feature/API ayrımı, CSS Modules, token kaynağı, form state ve sürüm kontrolleri, ErrorMessage, Pagination, WeeklyHoursEditor, NavigationLink, format/money yardımcıları; uygunluk/çakışma/ödeme yetkisi backend'de kalır. Görsel olarak değişecek: token paleti ve tipografi, açık içerik/bordo menü, satır ve form ritmi, randevu seçim/kart düzeni, mobil rezervasyon hiyerarşisi, auth ve operatör yüzeyleri.

Referanstaki logo işareti, avatarlar, gelir/memnuniyet/yüzde trendi, global arama/bildirim merkezi, müşteri CRM listesi, raporlar, Pro plan sayacı, Google/Microsoft girişi, ücretsiz kayıt, pazarlama landing/fiyatlandırma, şube seçimi ve takvime ekleme mevcut UI sözleşmesine eklenmez. Personel izin/mola/istisna backend endpoint'leri bulunur ([StaffLeaveEndpoints](../../src/Server/Features/Staff/StaffLeaveEndpoints.cs), [WeeklyBreakEndpoints](../../src/Server/Features/Business/WeeklyBreakEndpoints.cs), [DateExceptionEndpoints](../../src/Server/Features/Business/DateExceptionEndpoints.cs)); frontend route/ekranları yoktur. Var olmayan bu ekranlar yenileme içinde açılmaz; mevcut uygunluk kurallarına etkileri testte korunur.

## 8. Teslim ve sonraki iş

Sayfa/API kanıtı [02](02-page-inventory.md), önerilen görsel sistem [03](03-design-system-spec.md), modül sınırları [04](04-component-architecture.md), aşamalar/onaylar [05](05-implementation-roadmap.md), kabul/test haritası [06](06-regression-test-plan.md) içindedir. Tek sonraki iş: **onaylanacak kararları netleştirip tokens + ortak kontroller + mevcut yönetim kabuğu/randevu yüzeyi için görsel taslak hazırlamak**. Taslak onayı uygulama yetkisi yerine geçmez. Bu görevde PR/merge/yerel imaj güncellemesi yapılmaz; yalnız analiz teslim edilir.
