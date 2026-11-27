# Firma Randevu V2 — Responsive ve erişilebilir yerleşim

Tarih: 06.11.2026. Hedef tasarım; uygulamanın bugünkü responsive davranışı [01](01-current-state-audit.md), ekran bazında düzen [11](11-page-wireframes.md). Bu belge yeni breakpoint framework'ü veya UI bağımlılığı gerektirmez.

## 1. Viewport ile içerik genişliğini ayır

| Genişlik / bağlam | Yönetim / operatör | Müşteri / auth |
| --- | --- | --- |
| 320px | 16px sayfa inset; başlık/eylem/filtre tek sütun; kapalı Menü; semantik etiketli kayıt satırları | Kısa marka,28px görev başlığı; tek kolon; OTP/input16px; slot2kolon; fotoğraf zorunlu değil |
| 390px | Aynı hiyerarşi; kısa eylemler sığarsa yan yana; 44px hedef korunur | 5 adım kısa sayaç; seçili özet kompakt; seçenekler görünür; CTA tam satır |
| 768px tablet | **Mevcut900px menü eşiğinin altında**, kapalı menü + açılabilir mevcut gezinme; içerik sığarsa iki kolon; yatay sürüklemeye ihtiyaç yok | Tek ana kolon; seçim özeti formdan önce; auth kısa koyu marka bandı + açık form |
| 901–1100px | Geniş ray240px; gerekirse72px daraltma; kalan içerik dar olduğu için formlar/listeler container query ile uyarlanır | Public seçim+özet ancak iki alan rahat sığıyorsa; auth başlığı28–32px/marka dengesi |
| 1280px | 240px ray,72px üstbar minimum,32px içerik inset; max1280px içerik; form/özet8+4 oranı gerektiğinde | Public max1216px,seçim+336px özet;auth form28rem,max2kolon |
| 1440px ve üstü | İçerik max80rem; formlar44rem üstüne gereksiz uzamaz; tablo genişliği ilgili veri yoğunluğuna göre | Okuma satırı65–75ch üstüne büyümez; hero ölçüsü yalnız gelecekte landing varsa |

900px eşiği güncel `ManagementLayout.module.css` davranışını korur. Tablet için yeni otomatik dar ray state'i icat edilmez; kullanıcı masaüstünde rayı daraltabilir, tablet/mobilde Menü ile açar. Taslak galerisi geniş/daraltma etkileşiminin tamamını çalışan ürün olarak simüle etmez; hedef genişlik ve mevcut state sözleşmesi bu belgede belirtilir.

Container kuralları: liste satırı/gün şeridi en fazla30rem'de mobil; saat/personel42rem civarında dikey; ayrıntı/form/özet48–54rem altında tek kolon. Bunlar ilgili mevcut CSS container'ına göre değerlendirilir; viewport ile aynı eşikmiş gibi hesaplanmaz. CSS değişkenleri media query koşulunda kullanılamaz; eşikler açıklamalı sabit, bütün renk/ölçü/boşluk tokenlıdır.

## 2. Her yüzeyin bilgi sırası

### Yönetim

Desktop: sidebar → üst hesap alanı → breadcrumb → h1/açıklama+eylem → mevcut uyarı/filtre → liste veya form → footer/sayfalama. Mobil: marka/Menu → açılırsa mevcut menü → breadcrumb → h1/açıklama → ana eylem → uyarı/filtre → veri → sayfalama. Mobilde hesap/çıkış menü içinde erişilebilir kalır; ürün implementasyonunda gizlenen desktop hesabın tek kopyası kaybolmaz.

Breadcrumb uzun adları kırar; son öğe link değildir. H1'in gereksiz focus çerçevesi yok, etkileşimli kontrollerde görünür halka vardır. Kullanıcı route'a gidince başlık odağı mevcut davranışla korunur; otomatik form input focus'u eklenmez. Sayfa içi skip link korunur.

### Veri listeleri

Hizmet: ad → süre/fiyat → yazılı durum → Düzenle. Personel: ad → durum → Ayrıntılar. Randevu: saat başlangıç/bitiş → müşteri/hizmet → çalışan → durum → Ayrıntılar. Audit: tarih → işlem → yapan hesap → ilgili kayıt. Firma: ad/ID → dönem → gecikmiş borç → erişim → Aç. Mobilde başlık kayboluyorsa hücre etiketi her satırda görünür, ilişkiler semantik olarak korunur.

Mevcut bu listeler tek boyutlu görevlerdir; genel sayfa yatay scroll'u kabul edilmez. Güncel haftalık gündem7gün şeridi4+3 veya çok dar içerikte2kolon olabilir. Bir takvim grid'i varmış gibi yatay scroll istisnası verilmez. Gelecekte onaylanan gerçek2D grid varsa yalnız o bölgenin etiketli scroll alanı ayrıca tasarlanır.

### Formlar

Mobilde alan tam genişlik, label daima görünür; ikili süre/fiyat ve tarih/saat uygun genişlikte iki kolona çıkabilir. Alanın ölçüsü yanında açıklama için daraltılmaz. Kaydet/Vazgeç kısa ise yan yana, uzunsa alt alta;32px gibi küçülmüş dokunma hedefi yok. Alan hatası hemen altta; genel error üstte/ilgili görevde. Enter yanlışlıkla başka panelin formunu submit etmez.

Uzun textarea/temel hata paneli yüksekliği serbest; sabit panel yüksekliğiyle hata/yardım/sonuç kesilmez. Sayfa sonunda eylemler bulunur; bu tasarımda sabit altbar zorunlu değildir. İleride sticky CTA seçilirse klavye,safe-area,son alan/odak ve tarayıcı toolbars ile örtüşmeme ayrıca kanıtlanır.

### Müşteri rezervasyonu

Koyu temada sıra: marka/işletme → adım sayacı → görev h1 → kompakt seçilenler → alan/seçimler → geri/ileri → politika/iptal notu. Desktop'ta adım şeridi5bölüm ve sağ özet; mobilde “Adım n/5” ve mevcut görev adı. Tamamlanmış seçim Değiştir üzerinden mevcut invalidation davranışıyla değişir. Gelecek adıma tap ile atlama yok.

OTP tek inputtur;6 ayrı kutu gerektirmez. Numeric inputMode,one-time-code,tek parça paste/autofill; gerçek doğrulama handler'ı. Saniye geri sayımı her saniye live region olarak okunmaz; kritik süresi doldu/yeniden iste durumu bir kez açıklanır. Doğrulamadan sonra son “Randevu talebi gönder” eylemi ayrı; doğrulandı metni randevu onayı değildir.

Sonuçta Pending/Confirmed farkı ve erişim bağlantısını saklama uyarısı ilk bilgi katmanındadır. Telefonla geçmiş bulma veya yeni CRM linki yok. Copy başarısız olursa read-only bağlantı alanı kırılabilir/seçilebilir kalır; gerçek bearer/sırlar screenshot manifestine girmez.

### Kimlik / operatör

Auth tablet/mobilde koyu marka alanı kısa; form ilk kullanılabilir ekrana yakın. Çok uzun MFA/yardım/secret içerik aşağı doğru akar. Recovery codes2kolon genişte/tek kolon dar alanda. Operatör her genişlikte seçilmiş firmanın adı/ID'sini form başında korur; pending/unknown ödeme hedef değiştirilerek kaybedilemez.

## 3. Klavye ve yardımcı teknolojiler

- Bütün etkileşimler native button/link/input/select/radio/checkbox. Görsel tab olan URL görevlerine tablist keyboard'u zorlanmaz; link/aria-current korunur.
- Menü açma `aria-expanded/controls`, Escape ve Menü'ye odak dönüşü. In-flow mobil menü modal değilse focus trap eklenmez. Gerçek modal olursa inert ve trap tamamlanmadan aria-modal yeterli sayılmaz.
- Minimum hedef44×44px; küçük checkbox/radio etiketinin tamamı hedef. Mobil menü/current/tooltip metni hover olmadan anlaşılır. İkonun erişilebilir adı vardır.
- `role=alert` hata; `role=status` doğrulanmış sonuç/yükleme; başlık/alan hatası focus'u çakışmaz. Toast kritik veya süreli hatanın tek kaydı değildir.
- Renk yanında metin/işaret; focus halkası3px +3px offset; overlay içeriği clipping yapmaz. Reduced-motion'da dekoratif hareket kalkar, sonuç/odak değişimi korunur.

## 4. Metin büyütme ve uç durumlar

200% zoom ve metin boyutu; uzun “Rezervasyon ayarları”, “Çalışan parola sıfırlama kodu”, uzun işletme/personel/hizmet adları;0ve5haneli tutarlar; gecikmiş borç metni;00.00/23.45 saatleri; çok uzun email/ID; font engellendiğinde fallback. RTL bu Türkçe ürün kapsamında test edilmiş sayılmaz; mevcut hedef Türkçe/LTR'dir.

Mobil klavye açılınca input16px kalır; viewport yüksekliği `dvh/svh` ve normal scroll ile ele alınır; onay/iptal düğmeleri kesilmez. Taslak gallery resize emülasyonudur; fiziksel dokunma, iOS Safari keyboard veya gerçek cihaz kabulü değildir.

## 5. Kanıt ve kabul

Galerinin dört genişlikte ölçümü [preview-checks.json](previews/preview-checks.json), fontlar [08](08-typography-system.md), gerçek ürün kapıları [06](06-regression-test-plan.md). Taslak overflow/target kontrolü ve screenshot'ları yalnız statik tasarım render'ına aittir. Production uygulama bağlandığında dört genişlik API başarı/yetkisizlik/hata + gerçek keyboard/focus davranışı tekrar doğrulanır; eski kontrol yeni kodun kanıtı sayılmaz.
