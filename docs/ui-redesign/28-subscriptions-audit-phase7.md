# Faz 7 — Abonelik ve değişiklik kayıtları

Durum: genel görsel kompozisyon kullanıcı tarafından onaylandı; son kabul ve scoped commit/push/main hedefli PR teslimi yetkili. **Merge/main/8080 güncellemesi ve Faz8 yetkisi yok.** Dal `codex/v2-subscriptions-audit-redesign`. İlk main633c1eca temiz doğrulandı. Aynı klasörde ayrı favicon işi görülünce onun dosyaları korundu; kullanıcı “önce favicon” dedi. Favicon PR247/main93f4bbb9/8080 teslimi tamamlanana kadar yalnız analiz/prototip/izole fixture çalışıldı. Ardından Faz7 dalı temiz main `93f4bbb9c381de0de707815b5fd5c36c88b85dcf` üzerine fast-forward edildi. Favicon kaynakları bu fazın diff'inde yoktur. İlk yerel teslimde commit/push/PR/merge/deployment yapılmadı; son kabul sonrası yalnız scoped commit/push/PR yetkilidir. Faz7 main/8080/deployment işlemi yapmaz.

## Brief ve görsel otorite

Mod: Operate. İşletme sahibi aboneliğinin gerçek dönem/ödeme/erişim bilgisini anlar ve değişiklik kayıtlarını tarar. Bilgi sırası abonelikte dönem/durum → dört mevcut finans/tarih alanı → erişim açıklaması → açılabilir dönem geçmişi; audit'te başlık/açıklama → tek mevcut kategori ve yenileme → tarih/işlem/hesap/hedef → cursor pager. Mobilde finans alanları etiket–değer satırlarına, audit tarih/işlem üstte ve hesap/hedef altta kompakt satırlara dönüşür. Loading/empty/error/retry/stale/forbidden ayrı kalır. Form/ödeme işlemi veya audit düzenleme/silme aksiyonu yoktur.

Önceki M25/M26 genel wireframe'leri `11-page-wireframes.md` ve `previews/index.html` içinde vardır; önceki dokuz son onaylı prototipin parçası olduklarına dair onay bulunmadı. Üç bağımsız hedef HTML bu fazda V2 kimliğiyle üretildi; **ilk üretimde önceden onaylı değildi**. Bu görevde kullanıcı genel kompozisyonu görseller üzerinden onayladı; tarihsel onay geriye doğru uydurulmaz. Global bordo kabuk, Bricolage Grotesque/Onest ve token değerleri korunur.

## Gerçek ekran / API / davranış matrisi

| Ekran ve kaynak | Mevcut sözleşme | Korunan davranış |
|---|---|---|
| `/yonetim/abonelik` — `src/Web/src/features/subscriptions/Subscription.tsx` | GET `/api/subscription?page&pageSize=12`; `subscriptionApi.ts` DTO allowlist | Yalnız Owner+MFA; güncel dönem veya kayıt/dönem yok; ödeme Paid/Partial/Unpaid ve Overdue; bağımsız restrictionsApplied; 12'lik server sayfa/clamp, URL sayfa/back, geçmiş başlangıçta kapalı ve sonraki sayfada açık, 401 callback,403 aksiyonsuz,429 bekleme, loading/error'da eski tutar yok. |
| `/yonetim/degisiklik-kayitlari` — `src/Web/src/features/audit/AuditLog.tsx` | GET `/api/audit-log/?category&cursor&pageSize`; `auditLogApi.ts` | Yalnız Owner+MFA; all/definitions/security, varsayılan20 ve mevcut PaginationV2 boyut seçenekleri, cursor geçmişi/bilinen sayfalar, kategori/boyutta ilk sayfa, server snapshot/sıra, sayfa sonrası h2 odağı; yenilemede önceki sonuç gösteriliyorsa açık stale bildirimi, hata halinde filtre/pager kilidi ve429 bekleme. |
| Kabuk — `src/Web/src/app/ManagementLayout.tsx` | Mevcut owner && !staffAccess politikası / auth ve route'lar | Yalnız iki yüzey PageHeader/ref bağlantısı; yinelenen genel h1 ve audit dış panel sarmalayıcısı kaldırıldı. Sidebar/topbar, route, rol, oturum/CSRF ve diğer ekranlar değişmedi. |

Backend otoritesi değişmeyen `src/Server/Features/Subscriptions/SubscriptionEndpoints.cs`, `SubscriptionAccess.cs`, `src/Server/Features/Audit/AuditLogEndpoints.cs` ve `AuditLogQuery.cs` dosyalarıdır. Tarih/para mevcut ortak yardımcılarla biçimlenir. EndsOn hariç bitişten önceki gün gösterilir; backend tarihi/sırası/tutarı hesaplanıp değiştirilmez.

**Bulunmayan özellikler:** Paket adı/ürün planı, kullanım-kota, otomatik yenileme, satın alma/yükseltme/iptal/fatura veya ödeme kaydetme API'si bu işletme ekranında yoktur. Aktif/askıda/sona ermiş gibi yeni abonelik enum'u üretilmedi; bugün dönem yoksa mevcut doğru metin korunur. Audit'te tarih/hesap/modül/arama filtresi veya ayrı detay endpoint'i yoktur. DTO yalnız id/occurredAt/module/action/actor/target döndürür. Var olan dört bilgi tabloda ve mobil satırda okunur; sahte detay butonu/modal eklenmez. Ayrı abonelik operatör uygulaması bu fazın dışındadır.

## Kompozisyon ve ortak bileşenler

Abonelik özetinde beyaz dönem yüzeyi ve dar yardımcı bilgi alanı, ardından gerçek dönem kayıtlarının altı hizalı sütunu bulunur. Fiyatlar tek satır ve masaüstünde sağ hizalıdır. Geçmişin native details davranışı korunur; tablo mobilde etiketli finans satırlarına dönüşür. Ödendi yeşil, normal ödeme bekleme/kısmi nötr, gecikme uyarı token'ıdır. Ödeme durumu erişim kararı yerine kullanılmaz; kısıtlama açıklaması doğrudan restrictionsApplied'dan gelir.

Audit gerçek dört sütunlu okuma yüzeyidir. Kontroller tek toolbar içinde; masaüstünde tarih/işlem/hesap/hedef hizalı, mobilde tarih ve işlem ilk satırdadır. Uzun metinler kaçışlı metin olarak kırılır; hedef veya hesap gizlenmez. Bütün kayıtlar kırmızı yapılmadı; yalnız mevcut silme/pasifleştirme/iptal işlem metinleri semantik uyarıyla ayrılır.

PageHeader, Button, Select, ErrorMessage, PaginationV2, formatTryPrice ve formatBusinessDateTime yeniden kullanıldı. Bu depoda generic ortak Badge bulunmuyor; mevcut semantik token'larla feature-local span kullanıldı. Yeni bağımlılık, global UI framework, token, backend/API/schema/migration veya işletim konfigürasyonu değişikliği yok. Her iki bileşenin fetch/state/retry/paging handler gövdeleri başlangıç kaynaklarıyla byte/hash eşit doğrulandı.

## Görsel kanıt ve farklar

[Tek HTML galeri](previews/subscriptions-audit-phase7/index.html) · [Masaüstü pano](previews/subscriptions-audit-phase7/desktop-board.png) · [Mobil pano](previews/subscriptions-audit-phase7/mobile-board.png).

Üç görünüm × altı genişlik × önce/hedef/gerçek =54 normal PNG. Önce görüntüleri değiştirilmemiş Faz6 React ve gerçek izole sentetik API'den alındı; yeni UI'dan “önce” üretilmedi. Hedefler bağımsız statik HTML/CSS, gerçek görüntüler güncel React5196→ASP.NET8103/PostgreSQL'dir. Tüm hesap/dönem/ödeme/audit örnekleri sentetiktir; production, müşteri hesabı veya gerçek ödeme doğrulaması değildir. Sonradan eklenen favicon işlevsel baseline'ı değiştirmez.

Statik hedef kabuğu/pager'ı sade örnektir. Gerçek uygulama mevcut sabit sidebar/mobil drawer ve doğru PaginationV2'yi korur. Gerçek tarih İstanbul saatinde; statik hedef audit zamanı ham ISO örneğidir ve eşleşme için API zamanı değiştirilmedi. Gerçek satırlar erişilebilir hesap/hedef etiketlerini içerir; bu yüzden mobil pano statik hedeften uzundur. Yenileme ikincil Button olarak tutuldu; ödeme aksiyonu gibi kırmızı ana CTA yapılmadı. Abonelik açıklama paneli içeriği kadar yüksektir, dekoratif eşit boy boş kutuya uzatılmaz. Önemli açık taşma/hizalama kusuru bulunmadı.

## Kabul sonuçları

| Kapı | Sonuç / kanıt |
|---|---|
| Typecheck / lint / build | Başarılı. Son CSS düzeltmesinden sonra build tekrarlandı. Mevcut PostCSS from ve >500kB bundle uyarıları sürer. |
| Frontend |6 ilgili dosyada96 test geçti: Subscription, AuditLog, ManagementLayout, URLNavigation, Pagination, Foundation. İki yeni başlık/ref ve erişilebilir veri etiketleri testi eklendi; mevcut fonksiyonel testler değiştirilmedi/gevşetilmedi. |
| Gerçek PostgreSQL |4 değişmeyen sınıfta16 test geçti: SubscriptionTests, SubscriptionAccessTests, AuditLogTests, OwnerMfaTests. Gerçek disposable PostgreSQL; mevcut backend/test binary'si source eşitliği kapsamında kullanıldı. Dönem/ödeme/toplam, özel alanlar, erişim/rol/MFA, cursor ve snapshot güvenliği korunur. |
| Gerçek yerel API |[5 grup](previews/subscriptions-audit-phase7/api-report.json):15 dönem12+3, gerçek tutar/durum/sıra/clamp/URL-back; desteklenmeyen sorgu400; audit20+6/disjoint/sıra, kategori ve boyut, cursor kategori bağı400, sayfa/filtre reset ve odak; anonim401/Staff403; ayrı yerel main'in F7 cookie'sini iki uçta401 reddetmesi. Main üzerinde okuma yetkisi kazanılmadı veya yazma yapılmadı. |
| Gerçek durum görüntüleri | Boş abonelik, kayıt olup bugün dönem yok ve kısıtlama durumları390/1440 üzerinde gerçek API ile çekildi; [states](previews/subscriptions-audit-phase7/index.html) içinde real-subscription-* adıyla ayrılır. [Filtre/sayfa2](previews/subscriptions-audit-phase7/filtered-report.json) altı ek gerçek kare. |
| Geometri |[18 normal kare](previews/subscriptions-audit-phase7/actual-report.json)360/390/768/1024/1440/1920; [ek6 kare](previews/subscriptions-audit-phase7/supplemental-report.json)320/1280. Yatay overflow, kontrol/başlık taşması, etiketler ve44px mobil hedefler geçti. |
| Uç durumlar |[72 kontrollü durum](previews/subscriptions-audit-phase7/edge-report.json):12 durum×6 genişlik. Boş/dönemsiz/kısıtlı/ödenmiş/503/loading, büyük tutar, audit empty/stale-error/loading/uzun metin/429. Gerçek API kabulüyle karıştırılmaz. Desteklenmeyen planName alanının gösterilmediği de doğrulandı; uzun paket adı gerçek sözleşmede olmadığından uygulanabilir bir alan değildir. |
| Erişilebilirlik |[Örneklenmiş kontrast/odak](previews/subscriptions-audit-phase7/accessibility-report.json):72 çerçevede926 etkin metin örneğinde en düşük6,11:1; disabled metinler AA metin iddiasına dahil değildir. Görünür kontrollerde Tab/focus-visible, native summary, label ve44px hedefler doğrulandı. Tam WCAG veya ekran okuyucu sertifikası değildir. |
| Araç/mimari |[Kalite raporu](previews/subscriptions-audit-phase7/quality-report.json): Impeccable layout/operate değerlendirmesi ve gerçek detect layout/genel taramaları0 bulgu. Ponytail skill ile manuel kapsam/çağırıcı/state/tekrar kullanım kontrolü; otomatik Ponytail executable iddiası yok. Kurulu Impeccable CLI yardımında doğrulanan detect seçenekleri kullanıldı; bu fazda context komutu çalıştırıldığı iddia edilmez, PRODUCT/DESIGN ve Operate/Craft kaynakları doğrudan okundu. |

Makine özeti [delivery-report.json](previews/subscriptions-audit-phase7/delivery-report.json); dosyalar [file-inventory.json](previews/subscriptions-audit-phase7/file-inventory.json).

### Başarısız ilk denemeler ve düzeltmeleri

Yeni tarayıcı kabul betiğinin ilk seçicileri sidebar'daki aynı aria-label'a ve ortak kabukta korunmuş gizli işletme başlığı/kontrolüne takıldı. Görünür gerçek ol/veri alanları ve mevcut Foundation'ın görünür kontrol çerçevesi/Tab kuralıyla düzeltildi; ürünün odak veya validasyon kuralları gevşetilmedi. İlk girişimlerin sonuçları başarılı sayılmadı;72 durum ve5 gerçek API grubu son başarılı tekrarın sonucudur.

Dolu sentetik ödeme fixture'ını DELETE ile temizleme girişimi, mevcut append-only trigger tarafından reddedildi ve transaction geri alındı. Trigger/iş kuralı değiştirilmedi veya kapatılmadı. Kullanıcının yerel test DB sıfırlama izni kapsamında yalnız guard ile doğrulanan yeni tmpfs auth_design test DB'sindeki iki ledger tablosu TRUNCATE ile fixture sıfırlamasına alındı; başlangıç sentetik dönem/ödeme kayıtları RAM snapshot'ından geri INSERT edildi. Bu uygulama özelliği veya gerçek ödeme API işlemi değildir. Normal görseller bu geri kurulan fixture'dan tekrar alındı.

## Hassas veri ve ortam güvenliği

AuditLogQuery yalnız belirtilen altı güvenli DTO alanını projekte eder; password/hash, token/grant, operator/request referansı, connection string veya eski/yeni özel değer sorgulanmaz. Subscription DTO ödeme Reference/Reason/RequestHash/RecordedBy alanlarını dışarı taşımaz; sentetik özel referansın response'ta olmadığı gerçek API ve sunucu testinde doğrulandı. React metin kaçışını korur; kontrollü script metni main'de script elemanına dönüşmedi. Yetki backend Owner+MFA ve ayrı kurulum cookie/key sınırıdır, CSS gizleme değildir. İncelenen projeksiyonlarda yeni hassas alan sızıntısı bulunmadı.

Geliştirme5196→8103, yeni firma-randevu-subscriptions-audit-v2-test; local npipe, Development, tmpfs auth_design, Local identity email, DB portu dışarı kapalı ve dış sağlayıcı kimlik bilgisi yokluğu her fixture SQL öncesi guard ile doğrulanır. Sırlar yalnız RAM'de; trace/storageState yok. Auth oturumu kabul sonunda kapatıldı. Ana8080 Faz6+favicon93f4bbb9 olarak kaldı. Snapshot anında mevcut main app/db container'ları,56 tablo, config/key hashleri önce/sonra eşitti; daha eski fazların geçici container'ları bu aşamada zaten bulunmadığından yeniden oluşturulmadı veya silinmedi. Hetzner, production DB, deployment/restore/migration, GHCR/release veya gerçek ödeme/mesaj işlemi yok.

## Açık işler ve durma noktası

Safari, gerçek iOS ve NVDA kabulü yapılmadı. PostCSS ve bundle boyutu uyarıları backlog'da. Yerel sentetik kabul production veya gerçek ödeme/faturalandırma kabulü değildir. Kullanıcı son kabul sonrası scoped commit/push/PR teslimini yetkilendirdi. Kesin head/CI kapanışı GitHub ve `.local/subscriptions-audit-v2-final/pr-delivery.json` kaydından doğrulanır; başarılı kayıt olmadan PR hazır sayılmaz. PR merge edilmez, main/8080 güncellenmez; sonraki faza geçilmez.

## Son kabul ve PR hazırlığı — 09.11.2026

Onaylanan kompozisyon korundu; önemli kullanım sorunu bulunmadığından ek ürün CSS/TSX rötuşu yapılmadı. Son96 frontend/16 gerçek PostgreSQL testi, typecheck/lint/build,5 gerçek API grubu ve72 kontrollü durum bu kaynaklarla yeniden çalıştırıldı. Gerçek5196→8103 normal, ek320/1280 ve filtre/sayfa2 görselleri yenilendi; önce görüntüleri korunur.

Gerçek API kabulüne, sayfa değişiminde definitions kategorisi ve10 kayıt boyutunun korunması assertion'ları eklendi. Ham yanıtların yalnız güvenli alanları içerdiği; bilinen sentetik parola hash'i, MFA anahtarı, davet hash'i, özel ödeme referansı ve yerel test bağlantı/parola değerlerini taşımadığı RAM içinde karşılaştırıldı; bu değerler raporlanmadı. Mevcut Owner+MFA200/anonim401/Staff403 yanında, MFA'sız sentetik Owner403 ve desteklenmeyen POST/DELETE reddi de gerçek API üzerinde doğrulandı. Negatif yöntem denemesinden önce/sonra finansal kayıt hash'i eşittir.

Ek negatif yöntem testinin ilk denemesi405 bekledi; Program.cs içindeki mevcut `/api` fallback404 döndürür. Yalnız yeni testin beklentisi kaynak davranışına göre kesin404 yapıldı ve finansal snapshot eşitliği eklendi. Uygulama veya önceki testler değiştirilmedi/gevşetilmedi; ilk deneme başarılı sayılmadı.

Impeccable'ın gerçek detect layout/genel taramaları0 bulgu verdi; son masaüstü/mobil görseller ayrıca incelendi. Ponytail ile çağırıcı/state/token/yeniden kullanım incelemesi manuel skill kapsamındadır. Safari/gerçek iOS/NVDA yapılmadı; PostCSS ve bundle uyarıları devam eder. Ana8080 ve main93f4bbb9 korunur. Uzak CI yalnız PR'ın kesin head'i başarılı olduğunda teslim kapısı kapanır; hiçbir production/deployment/GHCR/release işlemi yapılmaz.
