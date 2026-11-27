# Faz 2 — Hizmetler uygulama kabulü

> Bu belge ilk yerel Faz2 kabulünün tarihsel kaydıdır. Güncel Pagination V2 finalizasyonu, son testler ve teslim sınırı [23 numaralı raporda](23-services-final-pagination-v2.md) tutulur.

07.11.2026 · Kullanıcı Hizmetler hedef prototipini onayladı ve yalnız bu ekran ailesinin gerçek uygulamaya taşınmasını istedi. Durum: yerel implementasyon ve kabul tamam; değişiklikler `codex/v2-services-redesign` çalışma ağacında. GitHub CI, merge ve ana8080 güncellemesi bu teslimde yapılmadı. **Faz 3 başlamadı; ayrıca kullanıcı onayı gerekir.**

[Tek HTML karşılaştırma galerisi](previews/services-phase2/index.html) · [Masaüstü pano](previews/services-phase2/desktop-board.png) · [Mobil pano](previews/services-phase2/mobile-board.png) · [Ölçüm ve API raporu](previews/services-phase2/report.json) · [Galeri kabulü](previews/services-phase2/gallery-checks.json).

## Amaç ve bağlantılar

Amaç, hizmetleri hızlı taramak ve mevcut hizmet oluşturma/düzenleme işini güvenli tamamlamaktır. Ana işlem liste üzerinde Yeni hizmet/Düzenle, formda Kaydet; durum değişikliği ve silme ayrı onaylı işlemlerdir. Bilgi sırası ad, süre, ücret, durum, düzenleme; mobilde ad/durum üstte ve süre/ücret/düzenleme alttadır. Oluşturma/düzenleme kontrollü ana form ve yardımcı alan kullanır; dar içerikte tek kolona geçer. Loading, boş, hata ve alan doğrulaması ayrı görünümlerdir; hata sırasında bilinmeyen toplam sıfırmış gibi gösterilmez.

Mevcut `/yonetim/hizmetler`, `/yeni`, `/:id/duzenle` yolları ve `sayfa`/`boyut` query sözleşmesi korunur. Mevcut GET `/api/services/`, GET/POST `/api/services/{id}`, POST `/api/services/`, POST `/api/services/{id}/status`, POST `/api/services/{id}/delete` kullanılır. Fiyat ayrıştırma, gönderilen DTO, sürüm kontrolü, kirli form, çift gönderim kilidi, CSRF ve Owner yetkisi değiştirilmedi. Sunucu başarı cevabı olmadan başarı gösterilmez;409 sonrası taslak korunur ve güncel kayıt yüklenmeden kayıt/durum/silme açılamaz.

## Uygulanan kompozisyon

- Beyaz sınırlandırılmış liste yüzeyi: üstte güvenilir kayıt sayısı ve tek sayfa boyutu seçimi; hizalı beş kolon; altta mevcut kayıt aralığı, gerekli sayfalama ve yenileme.
- Ücret tek satırda, sağa hizalı ve tablosal sayılarla gösterilir. Aktif/pasif metni semantik rozet renkleriyle birlikte kullanılır. Uzun ad satır içinde kırılır; ücret ve düzenleme aksiyonu ezilmez.
- Oluşturma/düzenleme: ana form en çok42rem, yardımcı alan22rem, aralık24px; içerik60rem altına indiğinde tek kolon ve52rem form sınırı. Kart14px, input/select40px desktop ve44px mobil; butonlar mevcut ortak ölçülerdir.
- Bricolage Grotesque başlıklar, Onest arayüz metni ve mevcut V2 semantik tokenları kullanılır. Yeni font, kütüphane, genel stil katmanı veya tema eklenmedi.
- Yayın durumu ve silme yardım alanında ayrılır. Yerleşik `dialog`, onay odağı, Escape/odak dönüşü ve arka plan kaydırma kilidi sağlar. Bekleyen istekte Escape/Vazgeç ve aynı anda çift tıklama kilitlidir.

## Dosya envanteri

| Dosya | Değişiklik ve sınır |
| --- | --- |
| [Services.tsx](../../src/Web/src/features/services/Services.tsx) | Liste başlığı, kolonlar, mobil satır, toolbar ve loading/error/empty yerleşimi. Mevcut okuma/rota akışı korunur. |
| [ServiceEditor.tsx](../../src/Web/src/features/services/ServiceEditor.tsx) | Ortak FormGrid/FormField kontrolleriyle beyaz form yüzeyi ve işlem altlığı; mevcut kayıt/doğrulama mantığı korunur. |
| [ServiceRouteEditor.tsx](../../src/Web/src/features/services/ServiceRouteEditor.tsx) | Sabit ekran başlığı, gerçek hizmet adı alt başlık, geri bağlantısı ve ana/yardımcı alan kompozisyonu. |
| [ServiceActions.tsx](../../src/Web/src/features/services/ServiceActions.tsx) | Yayın/silme alanları, mevcut ortak Button, native modal onay ve aynı olay döngüsünde gönderim/kapatma kilidi. |
| [Services.module.css](../../src/Web/src/features/services/Services.module.css) | Yalnız Hizmetler kapsamında responsive grid, kart, hizalama, kontrollü form ve modal stilleri. |
| [tokens.css](../../src/Web/src/styles/tokens.css) | Yalnız hizmet formu/onay genişlikleri ve hizmet kolon ölçüleri; kabuk/diğer sayfa tokenları değiştirilmedi. |
| [Pagination.tsx](../../src/Web/src/components/Pagination.tsx) | Yalnız opsiyonel `hidePageSize=false`; Hizmetler üstteki seçimle çift kontrol üretmez. Diğer tüketicilerin varsayılanı aynıdır. |
| [Services.test.tsx](../../src/Web/src/features/services/Services.test.tsx) | Mevcut işlev beklentileri korunur; tek boyut seçimi/query reset, hatada yanlış toplam göstermeme ve aynı olay döngüsünde onay/kapatma regresyonları eklenir. |
| [navigation.cjs](../../tests/Web.E2E/navigation.cjs) | Yeni sabit düzenleme başlığıyla birlikte gerçek hizmet adını input değerinden doğrular. Bu eski tam senaryo bu teslimde yeniden çalıştırılmadı. |
| [services-redesign.cjs](../../tests/Web.E2E/services-redesign.cjs) | Ayrı sentetik gerçek API fixture, altı genişlikte görüntü/geometri/kontrast, CRUD/yetki/hata kabulü. |
| [Galeri üreticisi](previews/services-phase2/build-gallery.cjs) |102 PNG'yi tek offline HTML'de sunar; panoları üretir, genişlik/doğal boyut/zoom/Escape kabulünü doğrular. |
| [DESIGN.md](../../DESIGN.md), [E2E README](../../tests/Web.E2E/README.md), [.github/test-plan.json](../../.github/test-plan.json) | Uygulanan yüzey kararı, çalıştırma sınırları ve tüm ürün diff'ini kapsayan ilgili test seçimi. |

`src/Server`, `deploy`, ManagementLayout TSX/CSS, route ve API yardımcı dosyalarında diff yoktur. Backend, veri modeli, migration, API/rol, MFA ve iş kuralları değişmez. Production, gerçek secret/environment değerleri ve ana uygulamanın gerçek hesabı/verileri kullanılmadı.

## Kabul kanıtı

| Kontrol | Sonuç |
| --- | --- |
| Typecheck/lint ve Docker frontend build | Geçti; son2satırlık onay kilidi düzeltmesi son aday imajına dahildir. |
| İlgili web testleri |7 dosyada124 test: Services21, ManagementLayout, URLNavigation, Foundation, StaffMembers, StaffServicesEditor ve money. |
| Ortak React foundation |6 genişlik,60 kontrol kontrast durumu, geometri/klavye/modal/drawer geçti. |
| Gerçek uygulama |360/390/768/1024/1440/1920px;14 durum ×6 =84 görüntü. Yatay taşma veya içerikten kaçan kontrol yok. |
| Hedef karşılaştırması |Liste/oluşturma/düzenleme ×6 =18 aynı genişlikte karşılaştırma. Başlık font ölçüsü, beyaz zemin, kart köşesi, açıklama sonrası kart aralığı, kontrol ve satır yüksekliği otomatik doğrulanır. |
| Kontrast |1188 örnek, en düşük4,9869:1. Bu örneklem tam erişilebilirlik sertifikası değildir. |
| Gerçek veri sınırları |Uzun ad,1440dakika,999999,99TL; boş liste,26 kayıt, sayfalama/F5 ve boyut değişince sayfa1'e dönüş geçti. |
| Gerçek kayıt akışı |Ondalık validasyon/odak, oluşturma201, düzenleme200, pasifleştirme/aktifleştirme200,409 taslak koruma/güncel yükleme, silme204 ve sonrası404, geçersiz istek400 geçti. |
| Gönderim/onay |Native modal/Escape/odak dönüşü; bekletilip sonra gerçek API'ye iletilen silmede çift tıklama tek istektir ve pending modal kapanmaz. |
| Erişim |Gerçek MFA kurulum/ikinci giriş, Staff403 ve yasak ekran, guest401, bulunamayan kayıtta404 ve sahte form olmaması geçti. |
| Hata/loading |Liste500 ve geciktirilmiş okuma tarayıcıda kontrollü enjekte edildi; gerçek sunucu arızası kanıtı değildir. Form hata/sürüm durumları mevcut testler ve gerçek409 ile doğrulandı. |
| Galeri |Offline tek HTML,6 genişlik,14 durum, zoom/Escape/odak dönüşü;3000×3968 masaüstü ve840×3885 mobil pano geçti. |

Komutlar ve fixture önkoşulları [E2E README'de](../../tests/Web.E2E/README.md). Ayrıntılı yerel loglar `.local/services-redesign/` altındadır; test sırları/kurulum dosyaları Git'e eklenmez. Son gerçek kabul ayrı sentetik `firma-randevu-services-ui-test` projesinde `http://127.0.0.1:8098` üzerinde çalıştırıldı; ana8080 güncellenmedi.

## Prototiple bilinçli farklar

Mevcut API ada göre sıralar; prototipin örnek sırasını taklit etmek için veri sıralaması değiştirilmedi. Mevcut TRY yardımcıları para işaretini sonda ve iki ondalıkla gösterir. Zorunlu alan etiketleri, fiyat açıklaması, silme/pasifliğin mevcut randevulara etkisi, yenileme ve ilk/son sayfa işlevleri korunur. Değişmemiş düzenleme formunda Kaydet pasiftir; prototipteki sürekli kırmızı buton işlev kaynağı değildir. Bu metinler kartları içerik kadar uzatır.

Prototip sağda15px sabit scrollbar payı ayırır; mevcut Faz1 kabuğu bu nedenle değiştirilmedi. Kart genişliği farkı16px altında doğrulanır; açıklama satır sayısı bu farkla değişebilir. Açıklama sonrası kart boşluğu ayrıca ölçülür. Modal onaylar viewport, normal sayfalar full-page çekilir. Ana topbar ve navigasyon, onaylı mevcut Faz1 uygulamasıdır; prototipteki hesap ve menü detaylarına yeniden uyarlanmadı.

## Impeccable ve Ponytail incelemesi

Impeccable4.5.0'ın kurulu Operate/layout/adapt/audit/polish rehberleri ve kaynak üzerinde `detect --json --scope layout` kullanıldı. Context başlatıcısının önceki NO_PRODUCT_MD sonucu ürün yokmuş gibi kabul edilmedi; gerçek PRODUCT/DESIGN doğrudan okundu. Tek bağlamlı görsel inceleme yapıldı; **DEGRADED: single-context**, bağımsız çok ajanlı critique veya otomatik estetik puanı iddia edilmez.

Görsel turda giderilenler: mobil başlığın32px eski auth alias'ı yerine ortak28–32px başlık tokenı; Foundation grid kuralının ezdiği form aralıkları; global label/li satır yüksekliğinin doğurduğu1,39px yoğunluk farkı; hata görünümünde uydurma0 toplam; çift sayfa boyutu kontrolü. Son masaüstü/mobil panolarda kapanış doğrulandı.

Ponytail full/review kapsamında çağıranlar, mevcut API ve testler incelendi. Yeni bağımlılık, kopya ortak layout/buton veya genel servis katmanı eklenmedi; mevcut CSS Modules ve native dialog kullanıldı. Onay açıldıktan hemen sonra aynı olay döngüsünde kaydetme+Escape/Vazgeç yarışının kapatma kilidini aşması `sending.current` ile giderildi ve regresyonu eklendi. Son incelemede bilinen kritik/yüksek işlev kusuru kalmadı. Bu inceleme formal güvenlik taraması veya yük testi değildir.

## Teslim sınırı ve sonraki iş

CI durumu: bu çalışma ağacı için uzak CI çalışması yok; önceki commit'in yeşili bu değişikliğin kanıtı sayılmadı. Test planı yerelde mevcut kapsam seçicisiyle doğrulanır. PR/merge/ana8080 güncellemesi yapılmadı; kaldırılan AGENTS.md otomasyonuna dayanarak bu işlemler sürdürülmedi. Önceki Docker kimlik kayıt girişimi otomatik onay incelemesi kullanım kotası nedeniyle çalıştırılmadı; güvenlik reddi veya ürün testi hatası değildir. Galeri ve testler bu girişimden bağımsız tamamlandı.

Son ek Python localhost sağlık yenilemesi sandbox WinError10013 nedeniyle yapılamadı; tamamlanmış gerçek API tarayıcı kabulünden ayrı bir ortam kısıtıdır. Yerel kapanış ve kaynak hashleri `.local/services-redesign/delivery-local.json` içindedir.

Safari/iOS gerçek cihaz kabulü, tam backend suite'i, eski bütün gezinme E2E'si ve üretim yük testi çalıştırılmadı. Backend/DB/diğer sayfa redesign'ı, dashboard/CRM/yeni takvim veya production deployment yoktur. **Sonraki ürün aşaması Faz3'tür; başlamadan kullanıcı onayı beklenir.**
