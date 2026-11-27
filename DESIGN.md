---
name: Firma Randevu V2 — ortak arayüz temeli
description: Açık nötr yüzeyler, bordo kimlik ve kırmızı ana işlemler; görev odaklı kompakt kontroller.
colors:
  burgundy: "#7A0C15"
  fire: "#D72631"
  orange: "#F97316"
  charcoal: "#1F1F23"
  canvas: "#F5F5F7"
  surface: "#FFFFFF"
typography:
  display:
    fontFamily: "Bricolage Grotesque, Onest, system-ui, sans-serif"
    fontSize: "clamp(1.75rem, 2.5vw, 2rem)"
    fontWeight: 700
    lineHeight: 1.2
  body:
    fontFamily: "Onest, system-ui, sans-serif"
    fontSize: "1rem"
    fontWeight: 400
    lineHeight: 1.6
  label:
    fontFamily: "Onest, system-ui, sans-serif"
    fontSize: ".875rem"
    fontWeight: 600
    lineHeight: 1.5
rounded:
  sm: "6px"
  md: "8px"
  lg: "12px"
  card: "14px"
spacing:
  1: "4px"
  2: "8px"
  3: "12px"
  4: "16px"
  5: "20px"
  6: "24px"
  7: "32px"
  8: "40px"
  9: "48px"
components:
  button-primary:
    backgroundColor: "{colors.fire}"
    textColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "4px 12px"
    height: "36px"
  button-secondary:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.charcoal}"
    rounded: "{rounded.md}"
    height: "36px"
  input:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.charcoal}"
    rounded: "{rounded.md}"
    height: "40px"
---

## Overview

06.11.2026 GÖREV 3 kararıyla uygulanan ortak temel. Görsel yön: premium, sade ve günlük işi kolaylaştıran işletme arayüzü. Bu belge artık önceki mavi/Unna sisteminin yerine geçer. Ayrıntılı ekran kompozisyonları henüz V2'ye taşınmadı; tarihsel brief'lerdeki işlev/izin/API sözleşmeleri korunur. [Kapsam ve gerçek kanıt](docs/ui-redesign/16-foundation-quality-report.md).

## Colors

Tek çalışan kaynak [tokens.css](src/Web/src/styles/tokens.css). `--brand-*` sabit kimlik; `--ui-*` açık/koyu semantik roller; eski adlar geçiş alias'larıdır. Fire küçük beyaz ana işlem metninde kullanılır. Orange küçük beyaz metin zemini yapılmaz. `.ui-dark` açıkça opt-in yüzeydir; tema anahtarı veya tamamlanmış koyu ürün yoktur. Bordo sidebar, açık çalışma alanı ve kompakt beyaz topbar onaylı Faz 1 kabuğunda kullanılır.

## Typography

Başlık Bricolage Grotesque 600–700; gövde/UI Onest 400–700. Yerel WOFF2, `font-display: swap`, sistem fallback, optik boyutlandırma ve Türkçe/₺ karakterleri. Dosya/lisans/hash [manifestte](src/Web/src/assets/fonts/v2-fonts.json). Tek `@font-face` sahibi global.css. Başlıklar 28–32 px, bölüm başlığı20, gövde16, etiket/yardım/buton14 px. Okuma metni en çok70ch; tablosal sayılar gereken yerde `tabular-nums`.

## Layout

`PageContainer` en çok80rem, masaüstü iç boşluk32 ve mobil16 px. `PageHeader` başlık/açıklama/işlemleri sarılabilir Flex ile ayırır. `ResponsiveGrid` yakın container608 px olduğunda iki,960 px olduğunda üç sütuna geçer; FormGrid subgrid ile aynı satırın etiket ve kontrol başlangıçlarını eşler. Hata ve yardım kontrolün altında akışta büyür. `ButtonGroup`16 px aralıkla sarılır. Negatif margin veya sabit alan yüksekliğiyle hizalama gizlenmez.

Mevcut `AuthenticationLayout` ve `ManagementLayout` yeniden kopyalanmaz. Faz8 geliştirme dalında auth form sınırı28rem; solda yüzde52 marka yüzeyi, sağda kontrollü açık form vardır. Kullanıcının10.11.2026 düzeltmesiyle salon fotoğrafının yerine dış görsel isteği olmayan, aria-hidden düz takvim/saat geometrisi gelir; üst marka satırında mevcut beyaz ürün sembolü yazının solundadır. Metin ve form korunur.900 px altında yalnız logo/yazı ve tek sütun form bulunur; büyük grafik gizlidir. Form kapsayıcısı alanı doldurup içerik yine ortalanır; marka satır yüksekliği token ile sabittir, ilk yüklemede font/oturum kayması azaltılır. Onaylı sidebar15rem/kapalı4,5rem; topbar4rem, içerik üst sınırı80rem. Mobil900 px altında yerleşik modal drawer kullanır; rol filtreleme, Menü/Escape, odak dönüşü, arka plan kilidi ve kaydedilmemiş değişiklik koruması korunur. Diğer sayfa kompozisyonları ayrı faz onayı ister. Form/eylem ortak bileşenlerine geçiş ekran bazında yapılır.

## Elevation & Depth

Düz yüzeyler, ince sınırlar ve boşluk. Kartlarda dekoratif gölge, glow veya glass yok. Kontrolün1 px iç çizgisi inset shadow ile boyanır; bu derinlik efekti değildir ve44 px ikon hedefini sınırla46 px'e büyütmez. Auth marka paneli düz bordo yüzey ve token renkli inline geometri kullanır; fotoğraf, gradient, glow ve3D efekt yoktur. Tarihsel fotoğraf dosyaları eski teslim kanıtları için kalır, çalışan auth girişinden import edilmez.

## Shapes

Small6, medium8, large12, kart14 px. Form tek satır40, compact36; mobil/coarse pointer44 px. Buton görsel yüzeyi XS28/SM32/MD36/LG42; varsayılanMD. Mobilde görsel yüzey aynı kalır, dış tıklama kutusu en az44×44 olur ve akışta yer kaplar; hedefler örtüşmez. Çok satırlı metinde ölçü içerikle büyür.

## Components

Kaynak [components/ui](src/Web/src/components/ui/Button.tsx): Button/IconButton, Input/Select/Textarea, FormField ve Layout. Native type/name/ref/disabled/form semantiği korunur. `FormField` label-id, aria-describedby ve aria-invalid bağını kurar. Primary/secondary/outline/ghost/destructive; hover/active/focus/disabled/loading ortak sistemdedir. Loading native disabled ve aria-busy kullanır; istek sonucunu bileşen uydurmaz. Odak3 px/3 px; hareket azaltma desteklenir.

Gerçek tüketici ServiceEditor'dür: alanlar, yardım/hata ve Kaydet/Vazgeç/Yükle işlemleri taşındı. Diğer ekranların mevcut semantik native kontrolleri global temeli alır; tüm yüzeylerin aynı V2 kompozisyonuna geçtiği iddia edilmez. Üretimden ayrı [gerçek kalite galerisi](src/Web/foundation.html); tarihsel statik galeri entegrasyon kanıtı değildir.

## Do's and Don'ts

- Görünür her işlem mevcut API/yetki/hata sözleşmesini korur; sunucu onayından önce başarı gösterilmez.
- Renk/ölçü/hareket merkezi tokenlardan gelir; yeni ekran CSS'ine keyfî değer eklenmez.
- Etiket, loading, boş, hata ve başarı durumlarını ayrı tasarla; renk tek durum göstergesi olmasın.
- Eksik modül, sahte grafik, gelir veya yeni iş akışı ekleme. Sürükleme varsa form/klavye alternatifi koru.
- Ekran dönüşümünü ayrı onaylı taslak ve gerçek API kabulüyle yap; galeriye bakıp ürün tamamlandı deme.

## Hizmetler — Faz 2

Onaylı liste/oluşturma/düzenleme kompozisyonu gerçek Hizmetler bileşenlerinde uygulanır. Liste tek beyaz14px köşeli yüzey, üstte kayıt sayısı/boyut seçimi, ortada ad/süre/sağa hizalı ücret/durum/düzenleme, altta mevcut sayfalama/yenilemedir. Mobil satır ad/durum ve süre/ücret/işlem olarak iki sıraya döner. Input/select40px, mobil44px; ortak Button ve semantik durum tokenları kullanılır.

Form ana kolon42rem, yardımcı22rem, aralık24px; services container60rem altında tek kolon ve52rem sınırdır. Ölçü kaynağı tokens.css içindeki hizmet değişkenleridir. Yayın durumu ve silme yardımcı kartta ayrı bölümlerdir; onay native dialog içinde, bekleyen istekte kapanış kilitlidir. [Gerçek kabul ve prototiple bilinçli farklar](docs/ui-redesign/22-services-phase2.md). Diğer ekranların kompozisyonları bu kararın kapsamında değildir.

## Pagination V2

Ortak `Pagination` mevcut Button bileşenini kullanır:32px görsel yüzey, mobil44px hedef,16px ikon. Tek gruplu nötr yüzey içinde aktif sayfa bordo/beyazdır; elips etkileşimsizdir. İlk/son numaralar doğrudan geçiş sağlar; ayrı çift ok eklenmez. Mobil ilk/geçerli/son numara ve önceki/sonraki kalır. DOM sırası kayıt bilgisi, boyut seçimi ve navigasyondur; dar görünüm de aynı sırayı izler. Loading ve disabled ayrıdır. Cursor toplamı bilinmiyorsa toplam/son sayfa yoktur. [Entegrasyonlar ve gerçek kabul](docs/ui-redesign/23-services-final-pagination-v2.md).

## Randevular — Faz 3

Günlük ajanda beyaz çalışan grupları, haftalık seçili gün ajandası tek saat sıralı beyaz liste kullanır; satır/durum görsel sistemi aynıdır. Saat, müşteri/hizmet ve durum ayrışır. Ad ve ikincil metin iki satır önizlenir; tam metin erişilebilir DOM'da ve mevcut detay route'unda korunur. Mobil satırda başlangıç/bitiş, durum ve Ayrıntılar öndedir; süre ikincil satırdan çıkar. Renk yanında durum metni her zaman vardır. Tarih, görünüm ve çalışan aynı araç grubundadır.

Form ana alanı52rem, özet20rem token'larıyla sınırlıdır; içerik60rem altında tek kolon. Hizmet/çalışan, tarih/saat ve müşteri ayrı bölümlerdir. Özet gerçek seçimi gösterir; taşıma sırasında eski snapshot ayrıca korunur. Mobilde özet altta açılabilir. Ortak Button/Input/Select ve Pagination V2 kullanılır. Durum onayı native dialog; odak, Escape ve gönderim kilidi korunur. Fiyat/uygunluk/sürüm backend otoritesidir. [Görsel baseline, mevcut API sınırları ve gerçek kabul](docs/ui-redesign/24-appointments-phase3.md).

## V2 Faz 4 — İşletme ayarları

08.11.2026 genel kompozisyon kullanıcı tarafından onaylandı; son kabul/PR hazırlığı. Profil kimlik/iletişim/konum bölümlerine ayrılır;68rem sınır içinde ana form ve20rem gerçek taslak/onaylı özet bulunur. Dar container'da form, aksiyon, özet sırası korunur. Çalışma haftası masaüstünde gün/durum/eşit8rem saat kolonları, mobilde gün başlığı altında iki etiketli saat olarak sunulur. Kapalı günün saatleri mevcut kurala göre kaldırılır; yeniden açılış boş saatlerle başlar. Uygunluk açıklaması açılabilirdir. Rezervasyon zamanı ve iptal/onay ayrı bölümlerdir;6rem sayısal alan ile birim tek satırda kalır. Native checkbox/radio etiketleri44px hedef sağlar. Seçili onay tercihi nötr `--ui-surface-subtle` yüzey, ince bordo kenarlık ve bordo radio kullanır; hata/uyarı yüzeyleri ayrı kalır. Ortak Button/Input/Textarea ve aynı ayar yüzeyi stilleri kullanılır; personel saatleri yeni işletme sunumuna geçirilmez. [Kaynaklar, hedef/gerçek karşılaştırma ve kabul](docs/ui-redesign/25-business-phase4.md).
