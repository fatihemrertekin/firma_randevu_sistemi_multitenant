# Firma Randevu V2 — Semantik tasarım tokenları

Tarih: 06.11.2026. **GÖREV 3: marka/semantik roller ve yeni ölçüler tokens.css içinde uygulandı.** Aşağıdaki GÖREV 2 ölçü önerilerinde çelişki varsa [güncel uygulama sözleşmesi](16-foundation-quality-report.md#boyut-ve-layout-sözleşmesi) önceliklidir. Başlangıç renkleri kullanıcı kararı; türetilmiş semantik eşleştirmeler incelemeye hazır tasarım kararlarıdır. Tipografi [08](08-typography-system.md), bileşenler [10](10-component-specifications.md).

## 1. Kapsam ve adlandırma

Foundation değerleri → semantik açık/koyu roller → bileşen tokenları. Tek çalışan kaynak `src/Web/src/styles/tokens.css`; semantik roller uygulamada `--ui-*` adıyla bulunur. Önceki bağımsız galeri tarihsel taslak kaydıdır. `light` yönetim/auth/operatör içerik, `dark` müşteri rezervasyonu/sonuç ve koyu marka alanıdır. Menü her iki durumda kendi `nav` rollerini kullanır. Otomatik sistem tema algısı veya tema değiştirme ayarı eklenmez.

### Brand

| Token | Değer | Rol |
| --- | --- | --- |
| `--brand-burgundy` | `#7A0C15` | Ana bordo kimlik |
| `--brand-fire` | `#D72631` | Primary eylem |
| `--brand-fire-hover` | `#B91C2B` | Hover |
| `--brand-fire-active` | `#9E1524` | Pressed |
| `--brand-orange` | `#F97316` | Yardımcı görsel vurgu; beyaz zeminde küçük metin değil |
| `--brand-charcoal` | `#1F1F23` | Koyu nötr |
| `--brand-light` | `#F5F5F7` | Açık canvas |

### Temel yüzey ve kontroller

| Semantik token | Light | Dark | Sözleşme |
| --- | --- | --- | --- |
| `--canvas` | `#F5F5F7` | `#150E11` | Sayfa |
| `--surface` | `#FFFFFF` | `#21161B` | Form/liste |
| `--surface-raised` | `#FFFFFF` | `#2C1D23` | Açılan panel/menü |
| `--surface-subtle` | `#EEECEF` | `#35252C` | Pasif alan/ikincil seçki |
| `--text-primary` | `#1F1F23` | `#FAF7F8` | Ana içerik |
| `--text-secondary` | `#5D545A` | `#D2C4C8` | Normal ikincil bilgi |
| `--text-muted` | `#6B6268` | `#BAA8AF` | Yardımcı açıklama; opaklığı azaltılmaz |
| `--text-link` | `#7A0C15` | `#FFADB5` | Link; underline/odak korunur |
| `--border` | `#DED8DD` | `#47343C` | Yalnız dekoratif divider |
| `--control-border` | `#887879` | `#9D858E` | Algılanması gereken alan sınırı |
| `--control-bg` | `#FFFFFF` | `#21161B` | Native input/select |
| `--selection-bg` | `#FCE8EB` | `#49141F` | Radio/card/row seçimi |
| `--selection-border` | `#7A0C15` | `#FF8790` | Tek başına renk olmayan seçim işareti |
| `--selection-text` | `#7A0C15` | `#FAF7F8` | Seçili metin |
| `--focus-ring` | `#7A0C15` | `#FDBA74` | 3px dış halka, 3px offset |
| `--disabled-bg` | `#E5E0E3` | `#32262C` | Disabled yüzey |
| `--disabled-text` | `#63585D` | `#BAA8AF` | Disabled açıklaması okunur; neden ayrıca yazılır |
| `--disabled-border` | `#BCADB5` | `#65505B` | Disabled dekoratif sınır |
| `--skeleton-base` | `#E5E0E3` | `#35252C` | Sabit loading blok |
| `--skeleton-highlight` | `#EEECEF` | `#47343C` | Hareket yokken bile hiyerarşi; shimmer zorunlu değil |

### Aksiyonlar ve nav

| Token | Light | Dark |
| --- | --- | --- |
| `--action-primary-bg` / text | `#D72631` / `#FFFFFF` | Aynı |
| `--action-primary-hover` / active | `#B91C2B` / `#9E1524` | Aynı |
| `--action-secondary-bg` / text | `#FFFFFF` / `#1F1F23` | `#35252C` / `#FAF7F8` |
| `--action-secondary-hover` / active | `#EEECEF` / `#E5E0E3` | `#47343C` / `#54101B` |
| `--action-secondary-border` | `#887879` | `#9D858E` |
| `--action-tertiary-bg` / text | transparent / `#7A0C15` | transparent / `#FFADB5` |
| `--action-tertiary-hover` / active | `#FCE8EB` / `#F3D5DB` | `#49141F` / `#651C2C` |
| `--action-danger-bg` / text | `#9F1838` / `#FFFFFF` | Aynı; dark panelde dış sınır `#FF8790` |
| `--action-danger-hover` / active | `#86132F` / `#6F0D27` | Aynı; dış sınır korunur |
| `--nav-bg` / text | `#350A10` / `#F5F5F7` | Aynı |
| `--nav-muted` | `#D6B7BE` | Aynı |
| `--nav-hover` / selected | `#54101B` / `#7A0C15` | Aynı |
| `--nav-selected-marker` | `#FFADB5` | Aynı; aria-current + ağırlık da var |
| `--nav-focus` | `#FDBA74` | Aynı |

Busy, yeni renk çeşidi değildir; mevcut eylem yüzeyi, bekleme metni/aria-busy ve tekrar kilidi kullanır. Disabled için tüm bileşeni opacity ile soluklaştırmak yerine gerçek token çiftleri kullanılır. Focus, hover ve selected durumundan bağımsız dış halkadır; pressed `:active` route seçimini ifade etmez.

### Geri bildirim ve randevu durumları

| Rol | Light text / bg | Dark text / bg | Ek işaret |
| --- | --- | --- | --- |
| `success` | `#146C43` / `#E8F5ED` | `#6EE7B7` / `#12352B` | Onay işareti + açık metin |
| `warning` | `#8A4B08` / `#FFF3E2` | `#FCD39D` / `#3D2A17` | Saat/uyarı + süre/borç açıklaması |
| `error` | `#9F1838` / `#FCECEF` | `#FFB5BD` / `#3D1721` | Hata başlığı ve düzeltme yolu |
| `info` | `#315B86` / `#EAF1FA` | `#BBD9FF` / `#1A2C44` | Bilgi başlığı |
| `neutral` | `#5D5360` / `#EEE9F0` | `#D2C4C8` / `#35252C` | Yazılı açıklama |

Her rol `--feedback-{role}-text/bg/border` adını alır; `border=text` varsayılanı küçük badge/alan kenarında kontrast sağlar. Pending → warning “Onay bekliyor”; Confirmed → success “Onaylı”; Cancelled → error “İptal edildi”; Completed → info “Tamamlandı”; NoShow → neutral “Gelmedi”. Public Pending “İşletme onayı bekleniyor”, Confirmed “Randevunuz onaylandı” metinleri kendi mevcut sözlüğünü korur. Bu eşleştirme durum geçiş API'sini veya iş kuralını değiştirmez.

## 2. Grafik renkleri — yalnız gelecekte gerçek veriyle

| Seri token | Light | Dark | İkincil ayrım |
| --- | --- | --- | --- |
| `--chart-1` | `#7A0C15` | `#FF8790` | Düz çizgi / daire |
| `--chart-2` | `#235789` | `#91C4F2` | Kesikli / kare |
| `--chart-3` | `#3C6E47` | `#8FDBAD` | Noktalı / üçgen |
| `--chart-4` | `#8A4B08` | `#F6C677` | Uzun kesik / elmas |
| `--chart-5` | `#6B4C9A` | `#C3A5ED` | Karma kesik / çarpı |
| `--chart-6` | `#9B2242` | `#FFB0CF` | Kalın ince / artı |

Seri rengi badge durum rengi değildir. Veri grafiği mevcut ürüne eklenmez. İleride bir grafikte doğrudan etiket, legend, erişilebilir veri tablosu ve klavye/focus karşılığı gerekir; renk tek ayrım olmaz. Seri/arka plan ≥3:1 ve label metni ≥4.5:1 hedeflenir. Komşu seri ayırt edilebilirliği ayrı kontrol edilir; altı rengin birbirleriyle 3:1 sağladığı iddia edilmez.

## 3. Kontrast ve erişilebilir varyant kararı

Sabit sRGB çiftleri doğrusal parlaklık hesabıyla ölçülür; bütün kullanılan foreground/bg eşleşmeleri [contrast-checks.json](previews/contrast-checks.json) içine kaydedilir. Beyaz/Fire Red yaklaşık4.99:1; ana CTA'da beyaz yazı korunabilir. Warm Orange/beyaz yaklaşık2.80:1: küçük metin, ikonun tek işlev göstergesi veya alan sınırı olarak kullanılamaz. Açık yüzeyde warning için `#8A4B08`, turuncu dolgu gerekiyorsa kömür yazı kullanılır. Koyu yüzeyde Fire Red küçük link metni için yetersiz kalabileceğinden link `#FFADB5` olur. Koyu zemin üzerinde tehlike butonunun sınırı gerektiğinde açık tehlike tonuyla çizilir.

Normal metin≥4.5:1, büyük metin≥3:1, gerekli kontrol/durum/focus sınırı≥3:1 kabul hedefi. Dekoratif divider ve gerçekten disabled kontrol sınırı ayrı sınıflandırılır; bunların düşük oranı normal metnin kabulünü düşürmek için kullanılmaz. Hata border'ı yanında yazı/ikon vardır. Gradient arkasında yazı varsa en düşük kontrast bölgesi ölçülür; ortalama renk alınmaz.

## 4. Ölçü, tipografi, radius, hareket

| Token kümesi | Değerler |
| --- | --- |
| `--space-1..9` | .25, .5, .75, 1, 1.5, 2, 3, 4, 6rem |
| `--target-min` / `--control-size` / compact | 2.75rem / 2.5rem / 2.25rem; mobil hedef44 px |
| `--control-inline` / `--control-gap` | 1rem / .5rem |
| `--field-gap` / `--form-gap` / `--action-gap` | .5rem / 1.5rem / 1rem |
| `--radius-control` / `--radius-panel` / `--radius-dialog` | .5rem / .75rem / 1rem |
| `--radius-pill` | 999px yalnız küçük status/numara; input/kart pill olmaz |
| `--border-width` / `--focus-width` / `--focus-offset` | 1px / 3px / 3px |
| `--sidebar-wide` / `--sidebar-narrow` | 15rem / 4.5rem |
| `--header-min` / `--page-inset-desktop` / mobile | 4.5rem / 2rem / 1rem |
| `--content-max` / `--form-max` / `--auth-form-max` | 80rem / 44rem / 28rem |
| `--booking-max` / `--booking-summary` | 76rem / 21rem |
| `--grid-gap` / `--panel-padding` | 1.5rem / 1.5rem; mobil1rem |
| `--icon-size` / `--status-dot` | 1.25rem / .5rem; dokunma hedefi değildir |
| `--duration-fast` / `--duration-base` / easing | 120ms / 180ms / ease-out |
| `--shadow-panel` | `0 2px 8px rgb(31 31 35 / .04)` yalnız gerekli açık kart |
| `--shadow-overlay` | `0 8px 28px rgb(31 31 35 / .12)` yalnız açılan panel |
| `--brand-gradient` | `linear-gradient(135deg,#350A10,#7A0C15)` yalnız koyu marka bandı |
| `--layer-base/menu/overlay` | 0 / 5 / 10; native top-layer davranışını değiştirmez |
| `--font-display` | `'Bricolage Grotesque', 'Onest', system-ui, sans-serif` |
| `--font-ui` | `'Onest', system-ui, 'Segoe UI', sans-serif` |

Tipografi size/weight/line/tracking tam tablosu [08](08-typography-system.md) içindedir; aynı değerlerin ikinci farklı kaynağı oluşturulmaz. Reduced motion'da shimmer/transform yok; status ve focus görünür kalır. Media query koşulu CSS var kabul etmez; 900px mevcut menü eşiği ve container eşikleri belgeli sabittir, [12](12-responsive-design.md).

## 5. Mevcut tokenlara geçiş haritası

| Mevcut ad | Hedef rol | Geçiş sınırı |
| --- | --- | --- |
| `--background`, `--surface`, `--text`, `--muted` | canvas/surface/text-primary/text-secondary | Açık/koyu scope ayrı; root'u dark yapıp bütün yönetimi karartma |
| `--primary`, `--primary-soft`, `--focus` | action-primary-bg/selection-bg/focus-ring | Focus ve marka aynı rengi kullanmak zorunda değil |
| `--button-primary-*`, `--button-secondary-*`, `--button-danger-*` | action rollerinin uyumluluk alias'ları | Son tüketici kalkmadan silme |
| `--auth-*` | Semantik surface/font/spacing | `--auth-orange` adının eski mavi değeri geri gelmemeli; kademeli alias |
| `--management-rail*` | sidebar-wide/narrow/nav-bg | Menü metni ayrı nav-text; içerik text tokenını miras almaz |
| `--booking-*` | booking boyutları + dark scope | API/step state aynı, sadece sunum |

İlk küçük implementation işi [14](14-next-implementation-tasks.md) içindedir. Onaydan önce tokens.css veya font assets üretim dizinine taşınmaz. Galerinin token/kontrast kayıtları tasarım varlığıdır; production kodundan import edilmez.
