# V2 Design Foundation — uygulama ve kalite raporu

Tarih: 06.11.2026. Dal: `feature/ui-ux-v2`. GÖREV 3 kapsamı: ortak tasarım temeli; bütün ekranların dönüşümü değil. GÖREV 1/2 belgeleri planlama kanıtıdır; bu rapordaki uygulama ölçüleri önceki önerilerin yerini alır.

## Uygulanan sistem

| Alan | Gerçek dosya / değişiklik |
| --- | --- |
| Tokenlar | [tokens.css](../../src/Web/src/styles/tokens.css): beş marka rengi, açık/koyu roller, eski CSS için alias,9 spacing,4 radius, buton/kontrol/focus/hareket ve layout tokenları |
| Tipografi ve native temel | [global.css](../../src/Web/src/styles/global.css): tek yerel font sahibi; düşük özgüllüklü native temel; select focus/disabled; reduced-motion |
| Font varlıkları | [manifest](../../src/Web/src/assets/fonts/v2-fonts.json): Onest400–700 60.956 byte; Bricolage600–700 99.792 byte. Toplam160.748 byte WOFF2. Kaynak hash/lisans ve Türkçe/₺/tnum doğrulaması; tam glif kümesi korunur. public/font-licenses altındaki OFL metinleri her iki production statik paketine de kopyalanır |
| Button / IconButton | [Button.tsx](../../src/Web/src/components/ui/Button.tsx):5 varyant,4 boyut, native type/disabled, loading+aria-busy, ikon için zorunlu erişilebilir ad |
| Input / Select / Textarea | [Controls.tsx](../../src/Web/src/components/ui/Controls.tsx): native props/ref, compact, ikon ve trailingAction; textarea çok satırlı |
| FormField | [FormField.tsx](../../src/Web/src/components/ui/FormField.tsx): etiket/id, mevcut aria-describedby ile birleşen yardım/hata, aria-invalid |
| Layout | [Layout.tsx](../../src/Web/src/components/ui/Layout.tsx): PageContainer, PageHeader, ContentSection, ResponsiveGrid, FormGrid, Card, ButtonGroup |
| Ortak stiller | [Foundation.module.css](../../src/Web/src/components/ui/Foundation.module.css): container query, subgrid, Flex; renk/ölçü merkezi token kullanır |
| Gerçek tüketici | [ServiceEditor.tsx](../../src/Web/src/features/services/ServiceEditor.tsx) ve [Services.module.css](../../src/Web/src/features/services/Services.module.css):3 alan, hata/yardım, Kaydet/Vazgeç/Yükle. Save/reload/cancel, DTO, idempotency, sürüm/409, taslak koruma ve sunucu hata davranışı değiştirilmedi |
| Mevcut yüzey adaptasyonu | [ManagementLayout CSS](../../src/Web/src/app/ManagementLayout.module.css): font ve çakışan input padding temizliği; [auth CSS](../../src/Web/src/features/auth/AuthenticationScreens.module.css): Unna kaldırıldı, ortak font/işlem ölçüsü; [operator CSS](../../src/Web/src/features/subscription-operator/SubscriptionOperator.module.css): font, native kontrol ve disabled kontrastı |
| Gerçek galeri | [foundation.html](../../src/Web/foundation.html), [main.tsx](../../src/Web/src/foundation/main.tsx), [quality CSS](../../src/Web/src/foundation/quality.module.css). Normal/operator build girdisine eklenmedi; gerçek API çağırmaz |
| Kanıt / CI | [Vitest](../../src/Web/src/components/ui/Foundation.test.tsx), [Playwright](../../tests/Web.E2E/foundation.cjs), [CI](../../.github/workflows/ci.yml), [kesin test kapsamı](../../.github/test-plan.json) |

Yeni UI/framework/icon paketi eklenmedi. React/TypeScript/CSS Modules korunur. Eski bağımsız Button/Input sistemi bulunmadığından temel native kurallar tek ortak bileşen ailesine alındı; Pagination, ErrorMessage, WeeklyHoursEditor gibi mevcut bileşenler kopyalanmadı.

## Boyut ve layout sözleşmesi

- Spacing4/8/12/16/20/24/32/40/48; radius6/8/12/card14 px.
- Görsel buton XS28/SM32/MD36/LG42; varsayılanMD. Metin uzunsa kırılır, kutu içerikle büyür. Native yardımcı işlem açık zemin/koyu metin.
- Input/select/date/search40; compact36. Mobil900 px ve altında veya coarse pointer'da kontrol ve hedef44 px olur. Bu erişilebilirlik istisnası bilinçlidir; kompakt görsel buton yüzeyi korunurken dış hedef44 px'tir.
- FormGrid yakın container608 px → iki,960 px → üç sütun. Etiket/hata sabit yüksekliğe kesilmez. Kompakt alan normal40 px alanla aynı satırda36 px kalır; etiket tabanı hizalanır.
- Sayfa80rem sınırı, desktop32/mobile16 px iç boşluk; ButtonGroup16 ve grid24 px aralık. Card14 px köşe,24 px iç boşluk.
- AuthLayout için mevcut AuthenticationLayout; sidebar için mevcut ManagementLayout kullanılır. Auth28rem form sınırı/900 px fotoğraf geçişi; yönetim15rem/4,5rem navigasyon, mevcut rol/oturum/odak/menü davranışları korunur. Yeni Auth/Sidebar wrapper kopyası üretilmedi. Bordo sidebar kompozisyonu henüz uygulanmadı.

## Çalışan kontroller ve kanıt sınırı

| Kontrol | Sonuç |
| --- | --- |
| `npm.cmd --prefix src/Web run typecheck` | Başarılı |
| `npm.cmd --prefix src/Web run lint` | Başarılı |
| `npm.cmd --prefix src/Web test` |31 dosya,512 test başarılı; ortak CSS iki uygulama ve bütün native kontrolleri etkilediğinden mevcut web grubu seçildi. Backend grubu çalıştırılmadı |
| Normal / `--mode operator` build | İkisi de başarılı. Normal build mevcut PostCSS `from` ve500 kB chunk uyarısı verdi; uyarılar bastırılmadı |
| `node tests/Web.E2E/foundation.cjs` |360/390/768/1024/1440/1920 px başarılı. Gerçek React, yüklü fontlar, kararlı render sonrası ekran görüntüsü |
| Geometri | Yatay overflow0; kontrol/etiket sınırları ve aynı satır taban hizası;40/36/44 yükseklik; buton görsel boyutu,44 px hedef ve metin taşması; kartların eşit satır yüksekliği;1/2/3 kolon kırılımları |
| Durum/klavye | Hata aç/kapa, aria ilişkisi; parola görünürlüğünde yükseklik sabit; native dialog/drawer viewport sınırı, Escape ve odak dönüşü; Tab sırası ve görünür focus. Native dialog tarayıcı araç çubuğuna odağı verebilir, arka sayfa kontrolüne veremez |
| Kontrast | Açık/koyu ×5 varyant ×normal/hover/active/focus/disabled/loading =60 hesaplanmış metin/zemin oranı ≥4,5. Disabled için de aynı eşik uygulandı. Bu tüm ürün için WCAG uygunluk belgesi değildir |

Gerçek API kabulü: ayrı `firma-randevu-ui-v2-test` kurulumu, geçici PostgreSQL, mevcut35 migrationdan şema ve sentetik Owner ile `node tests/Web.E2E/navigation.cjs` çalıştı. **28 durum ×320/390/768/1280 px başarılı**: derin bağlantı, history/refresh, rol, kirli/bekleyen form koruması, hizmet kaydı ve409 taslak koruma,400/401/403/404/409/429. MFA yalnız test hesabında mevcut akışla kullanıldı; ürün kodu değiştirilmedi. Kanıt `.local/ui-foundation/api/report.json`;112 gerçek ekran görüntüsü `.local/url-navigation/browser/` içinde. Eski testin sabit44 px masaüstü beklentisi onaylı36 px varsayılana uyarlandı; mobil44 korundu. Gerçek bileşenin boyanan span yüzeyinden renk ölçülür; font ve geçiş animasyonları tamamlandıktan sonra assertion yapılır.

Yerel ölçüm JSON'u ve6 PNG `.local/ui-foundation/browser/` altında; yeniden üretilebilir runner depoda. Galeri erişimi ve komutlar [kalite girişinde](previews/component-quality.html). İlk sandbox denemesi localhost erişiminde başarısız oldu; başarılı kabul sunucu ve tarayıcı aynı izin bağlamında başlatılarak elde edildi. Başarısız denemeler başarı sayılmadı.

## Görsel inceleme

1440 ve390 px tam sayfa görüntüleri birlikte incelendi. Başlık/açıklama/işlem hiyerarşisi açık; kompakt butonlar satıra kırılıyor, açık/koyu yardımcı işlem metni okunuyor, uzun Türkçe etiketler kesilmiyor. Desktop form iki sütun; mobile tek sütun; kartlar aynı satırda hizalı. Otomasyonun bulduğu kompakt kontrolün Grid tarafından40 px'e esnetilmesi `align-self:start` ile kökten düzeltildi. İkonlu alanda44 px hedefin border nedeniyle46 px'e büyümesi iç çizgi kullanılarak önlendi. Absolute hizalama, negatif margin veya overflow gizleme kullanılmadı.

## Doğrulanmayan alanlar ve riskler

Docker motoru başlangıçta kapalıydı; sonradan açıldı ve yukarıdaki ayrı sentetik kurulumda gerçek API kabulü tamamlandı. Vitest ayrıca API yanıtlarını simüle eder. Müşterinin gerçek SMS/OTP rezervasyonu, bağımsız operatörün gerçek mali API akışı ve ürünün bütün ekranları bu kabulün kapsamında değildir. Kimlik/MFA/CSRF/salt okunur ürün kodu değişmedi; tüm ürün yayın hazır veya bütünüyle regresyonsuz ilan edilmez.

Mevcut50 ekran V2'ye taşınmadı. Ortak CSS bütün native kontrolleri etkiler; takvim/tablo/eskiden özel stilli ekranlar ekran bazında gerçek API ve görsel kabul gerektirir. Chrome headless kontrolü yapıldı; Safari/Firefox, ekran okuyucu, mobil işletim sistemi tarih seçicisi ve yüksek zoom bu çalışmada doğrulanmadı. Production, backend, API, veri modeli, migration, environment, secret, SMS/e-posta/MFA akışları değiştirilmedi.

## Sıradaki ekran

İlk aday **Hizmetler liste/ekleme/düzenleme**: ortak formun gerçek tüketicisi hazır, API/yetki/sürüm/çakışma sözleşmesi ve mevcut regresyon testleri biliniyor. Önce liste+form desktop/mobile taslağı ve boş/yükleme/hata/readonly durumları için ayrı ekran onayı; sonra yalnız bu yüzeyin dönüşümü ve gerçek API kabulü. Dashboard/CRM eklenmez. Ortak sidebar kompozisyonu daha sonra ayrı onayla ele alınır.

## Son durum regresyonu

Kapanış incelemesinde Textarea'nın kendi CSS özgüllüğü global aria-invalid kuralını bastırıyordu; disabled kenarlığı da normal kalıyordu. Ortak modülde iki açık durum kuralı düzeltildi. Gerçek galeri aynı hata anahtarıyla Textarea hata örneğini gösterir; Playwright, aria-invalid, hata metniyle eşit kenarlık rengini ve disabled yüzey/kenarlığın hataya üstün gelmesini altı genişlikte doğrular. Bu dar düzeltme için Foundation ve Services testleri seçilir; önceki31 dosya/512 test temel kabulü korunur. API/backend/global CSS veya operatör davranışı değişmez.

## GitHub ve yerel teslim

[PR238](https://github.com/fatihemrertekin/firma_randevu_sistemi/pull/238) izole dalda geliştirildi ve birleşti. Son ürün head `4870762`, [head CI42287891176](https://github.com/fatihemrertekin/firma_randevu_sistemi/actions/runs/42287891176) başarılı. Birleşen ürün commit `a1a297f`, [main CI42288679111](https://github.com/fatihemrertekin/firma_randevu_sistemi/actions/runs/42288679111). Kapanış belgeleri eşdeğer izole `feature/ui-ux-v2-delivery` dalında tutulur.

Ana yerel uygulama için mevcut DPAPI yedek/anahtar/56 tablo ve ayar koruma/rollback doğrulayıcısı yeniden kullanılır; yeni migration çalıştırılmaz. Gerçek API testindeki JS/CSS/font varlıklarının son kabul imajıyla eşitliği ayrıca doğrulandı. Son head/main CI ve ana yerel uygulama güncelleme kanıtı `.local/ui-foundation/delivery.json` içinde tutulur; dosya oluşmadan bu son adımlar tamamlanmış sayılmaz. Kayıt, yedek arşivinin şifreli tam geri okunması ile gerçek restore denemesini ayrı belirtir. Ana8080 tarayıcı kabulü anonim giriş ve sağlık/yetki okumalarıdır; gerçek Owner giriş POST'u veya iş kaydı yapılmaz. Production deployment yapılmaz.

[PR239](https://github.com/fatihemrertekin/firma_randevu_sistemi/pull/239) kapanış kanıtı ve Textarea durum regresyonunu içerir. Son teslim commitleri ve her iki PR/main CI sonucu makine kaydında ayrı tutulur.
