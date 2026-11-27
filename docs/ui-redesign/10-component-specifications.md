# Firma Randevu V2 — Bileşen spesifikasyonları

Tarih: 06.11.2026. **Tasarım kataloğu; uygulamaya yeni UI kütüphanesi veya bileşen kodu eklenmedi.** Her bileşenin istenen 14 boyutu aşağıdadır. Renk/ölçü değerleri [09](09-design-tokens.md), fontlar [08](08-typography-system.md) kaynağına bağlıdır. Boyutlar 16px root örnekleridir; rem karşılıkları kullanılır.

## Katalog ile mevcut ürünün ayrımı

Mevcut ürün: native kontroller, sayfalama, ErrorMessage, saat düzenleyici, feature satır/kartları ve popover/onaylar. KPI/grafik, Switch/Drawer/Tooltip/Toast gibi katalog desenleri kendi başına eklenmesi gereken özellikler değildir; gerçek kullanım ihtiyacı/onaylı ekran varsa uygulanır. Mevcut inline geri bildirim yeterliyse toast yöneticisi yazılmaz. Modal, drawer ve dropdown sözleşmeleri yeni global altyapı kurma izni değildir.

Ortak durumlar: default/hover/focus/active/disabled/loading/error birbirinden ayrıdır. İşlem semantiği native HTML ve mevcut handler’larda kalır; sunum API yetkisi üretmez. Uygulanmayan durum aşağıda açıkça uygulanmaz diye yazılır.

## C01 — Button

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Metin; gerekiyorsa bir baş/son ikon. Primary/secondary/tertiary/danger ayrı. |
| Boyutlar | Yükseklik48px, hedef≥44×44px; metin genişliği. |
| Renkler | action-*; danger ayrı açık etiket/onay. |
| Tipografi | Onest600,14px desktop/15px mobile. |
| Spacing | Yatay16px, ikon arası8px; grup16px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Pressed token veya görünür checked/selected işareti; route state ile karıştırılmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | İlgili işlem busy; boyut sabit, metin bekleme durumunu açıklar; çift gönderim engeli korunur. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | Mobil kısa butonlar sığarsa yan yana, uzun işlem grubu tam genişlik alt alta; odak sticky alan altında kalmaz. |
| Klavye ve erişilebilirlik | Native button, type açık; Enter/Space; işleme göre submit; link gerekiyorsa NavigationLink. aria-busy/disabled korunur. |

## C02 — IconButton

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Tek anlamı olan ikon; görünür veya sr-only erişilebilir ad; yardımcı tooltip. |
| Boyutlar | 44×44px hedef,20px ikon. |
| Renkler | secondary/tertiary; tehlikede danger. |
| Tipografi | Etiket varsa Onest500/14px. |
| Spacing | İkon çevresi12px; komşu hedef arası8px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Pressed token veya görünür checked/selected işareti; route state ile karıştırılmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | İşlemse ikon yerine sabit ölçülü bekleme işareti ve sr-only metin; kalıcı label korunur. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | button+aria-label; Enter/Space; dekoratif SVG aria-hidden; yalnız title erişilebilir ad değildir. |

## C03 — Input

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Görünür label → input → hint/error. |
| Boyutlar | 48px; width100%; varsayılan maks44rem form. |
| Renkler | control-bg/border; text-primary; placeholder muted. |
| Tipografi | Onest400/16px; label500/14px. |
| Spacing | Label8px, hint8px, alan grupları24px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Yazma değeri kontrollü state ile; pressed rengi yok. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Yükleme ile kullanıcı yazısı silinmez; mevcut busy kuralına göre kilit; yükleme açıklaması alan dışında. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Doğru type/autocomplete/inputMode; label htmlFor/id; aria-invalid+describedby; native edit/selection. |

## C04 — Textarea

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Label, çok satırlı metin, gerekirse limit açıklaması, alan hatası. |
| Boyutlar | Min120px; dikey resize; sabit max-height yok. |
| Renkler | Input ile aynı. |
| Tipografi | Onest400/16px,1.5. |
| Spacing | Input ile aynı; iç12/16px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Yazma/seçim native; pressed yok. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | İlgili işlem busy; boyut sabit, metin bekleme durumunu açıklar; çift gönderim engeli korunur. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Native textarea; Enter yeni satır; otomatik submit yok; label/description/error ilişkisi. |

## C05 — Select

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Görünür label + native select + açıklama. |
| Boyutlar | 48px; uzun seçenekte alan genişliği korunur. |
| Renkler | control-bg/border ve text-primary. |
| Tipografi | Onest400/16px; label14px. |
| Spacing | 16px iç,8px label. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Açılan seçenek görünümü browser/OS tarafından belirlenir; seçili değer metinde. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | İlgili işlem busy; boyut sabit, metin bekleme durumunu açıklar; çift gönderim engeli korunur. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | Mobilde native picker; genişlik100%, dikey form; yatay scroll yok. |
| Klavye ve erişilebilirlik | Native select klavyesi; alt+ok/harf arama tarayıcıya bırakılır; seçenek listesi CSS ile sahte çizilmez. |

## C06 — Search

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Search label/input ve açık Ara butonu; clear yalnız gerçekten desteklenen formda. |
| Boyutlar | Input48px; action48px. |
| Renkler | Input/secondary tokenları. |
| Tipografi | Onest400/16px. |
| Spacing | Alan/eylem12px; mobile16px satır arası. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Arama yalnız mevcut submit/filtre sözleşmesinde; her tuşta istek varsayılmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Sonuç bölgesi busy; query kullanıcının yazdığı halde kalır; bekleyen sonuç yeni query ile karışmaz. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | type=search, label, Enter formu gönderir; gerçek operatör firma araması mevcut. Hizmet/randevuda olmayan arama eklenmez. |

## C07 — Checkbox

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Native kutu + satıra sarılan görünür label; yardım/hata altta. |
| Boyutlar | Kutu18–20px; label hedef≥44px. |
| Renkler | control-border; checked selection-border/primary; yazıtext-primary. |
| Tipografi | Onest400/14–16px. |
| Spacing | Kutu/label12px; satırlar8px. |
| Border-radius | Kontrol4px; label8px olabilir. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Check işareti+checked; yalnız dolgu değil. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Grubun busy kuralı uygulanır; checked değer sıfırlanmaz. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Space değiştirir; label tıklanabilir; native checked/disabled; form grubu fieldset/legend. |

## C08 — Radio

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Native radio + seçenek etiketi; kart seçimi bu semantiği içerir. |
| Boyutlar | 20px radio; satır/kart≥48px. |
| Renkler | selection-*; seçili kart ayrıca sınır/işaret. |
| Tipografi | Onest500/16px başlık;14px meta. |
| Spacing | Radio/etiket12px; seçenekler12px. |
| Border-radius | Radio daire, kart12px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Checked tek seçenek; selection sınırı+radio; primary action ile karışmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Yeni seçenek yüklenirken eski service/staff/slot geçerliymiş gibi gösterilmez. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Aynı name, fieldset/legend; Tab gruba, oklar seçim; seçim tek seçenek; aria-current step değil. |

## C09 — Switch

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Anlamı açık aç/kapat etiketi + küçük toggle; otomatik kaydetme varsayılmaz. |
| Boyutlar | Görsel44×24px; hedef≥44×44px. |
| Renkler | Off control-border/subtle; on primary, beyaz thumb. |
| Tipografi | Onest500/14px; durum metinli. |
| Spacing | Etiket/toggle12px. |
| Border-radius | Görsel pill; satır8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Pressed token veya görünür checked/selected işareti; route state ile karıştırılmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Değişiklik ayrı Kaydet ileyse toggle anında backend başarısı sayılmaz; server write varsa busy kilidi ve hata sonrası gerçek durum. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | input checkbox veya button role=switch aria-checked; Space; native label. Mevcut checkbox yerine seçilirse aynı form/save mantığı. |

## C10 — Card

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Başlık + içerik; ancak veri/grup ayrımı gerekli olduğunda panel. |
| Boyutlar | Esnek; sabit yükseklik yok; min-width0. |
| Renkler | surface, border; açıkta çok hafif shadow-panel opsiyonel. |
| Tipografi | Onest card600/16–18px; body16px. |
| Spacing | 24px padding/gap; mobil16px. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Aynı içerik hiyerarşisinde skeleton; panel gerçek sıfır metrikle doldurulmaz. |
| Error | Veri alınamadı mesajı ve gerçek retry yolu; boş içerikle karıştırılmaz. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | section/heading ilişkisi; dış kart tıklanabilir değil. İç aksiyon gerçek button/link. |

## C11 — KPI Card

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Metrik adı → gerçek değer/birim → veri tarihi/kapsamı. Gelecek dashboard bileşeni. |
| Boyutlar | Asgari12rem; değer28–36px; mobil tek/iki sütun ölçüye göre. |
| Renkler | surface/text-primary; küçük brand vurgu; status yüzdesi veri gerektirir. |
| Tipografi | Onest700 sayı,500/14px etiket; tabular-nums. |
| Spacing | 20–24px; label/value8px. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Değer yerine çizgi/iskelet; veri kaynağı yoksa “Veri kaynağı tanımlanmadı”; sahte trend yok. |
| Error | Veri alınamadı; önceki değer gösteriliyorsa zamanı ve stale açıklaması. Backend yokken çalışan KPI değildir. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Metrik adı/birim/kapsamı okunur; dekoratif ok yok. Bağımsız stat öğesi. |

## C12 — Data Table

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Görünür/caption başlık; semantik sütunlar; satır başına açık işlem. |
| Boyutlar | Header≥44px; veri satırı≥64px; eylem44px. |
| Renkler | surface, border divider; selected ayrı; kolonlar rastgele renkli değil. |
| Tipografi | Onest400/14px,th600; para/saat tabular sağa. |
| Spacing | Hücre12px dikey/16px yatay. |
| Border-radius | Dış panel12px, satır0. |
| Hover | Satırda gerekiyorsa çok hafif subtle; bütün satır clickable gibi imleç yok. |
| Focus | Tab yalnız gerçek link/eyleme; satırlar sırf stil için tabindex almaz. |
| Active | İşlem linkinde pressed; satır seçimi yoksa selected state yok. |
| Disabled | Tüm tablo opacity ile kapanmaz; ilgili eylem/sayfa kontrolleri kilitlenir. |
| Loading | aria-busy sonuç bölgesi, tek yükleme anonsu; mevcut query ile ilişkilendirilir. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | Mevcut listeler 320px’te etiketli satır/karta dönüşür; kolon başlığı anlamı korunur; sayfa düzeyinde yatay taşma yok. |
| Klavye ve erişilebilirlik | table/caption/th scope; grid rolü sadece gerçek hücre gezinmesi varsa. Sıralama yoksa sahte sortable başlık yok. |

## C13 — Modal

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Başlık/açıklama → görev formu → eylemler; kritik işlem için gerektiğinde. |
| Boyutlar | Max36rem; max-height calc(100dvh - 32px), içerik scroll. |
| Renkler | surface-raised/control-border; ölçülü overlay. |
| Tipografi | Onest body; kısa başlık Bricolage600/20px. |
| Spacing | 24px; mobil16px. |
| Border-radius | 16px. |
| Hover | İç kontroller kendi hover’ı; backdrop hover eylem değil. |
| Focus | İlk mantıklı alan veya uzun açıklama başlığı; focus trap/inert gerçek modalın parçası. |
| Active | İşlem butonu kendi pressed state; backdrop yanlışlıkla commit/cancel yapmaz. |
| Disabled | Dialog değil içerideki mutation/ayrılma eylemleri gerçek busy/uncertain politikasına göre kilit. |
| Loading | Formu unmount etme; başlık ve açıklama kalır, submit kilidi/busy metni. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | Mobil genişlik viewport-32px; kısa ekranda tüm panel dikey scroll; sticky action içerik/odak örtmez. |
| Klavye ve erişilebilirlik | Gerçek modalda dialog/showModal veya eşdeğer inert+focus yönetimi; aria-labelledby/describedby; Tab içeride, Escape yalnız güvenle kapanabiliyorsa; açana focus dönüşü. |

## C14 — Confirmation Dialog

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Somut kayıt adı/tarih + işlemin etkisi + açık fiilli onay/Vazgeç. |
| Boyutlar | Max30rem; en az44px buton. |
| Renkler | danger yalnız tehlikeli onay; diğerleri primary/secondary. |
| Tipografi | Onest16px açıklama, başlık20px. |
| Spacing | 24px içerik;16px actions. |
| Border-radius | 16px modal, mevcut inline onay12px. |
| Hover | Onay/Vazgeç kendi tokenı. |
| Focus | Tehlikeli işlemde ilk odak başlık veya Vazgeç; onay otomatik çalışmaz. |
| Active | Ayrı onay POST’u; GET/navigation değişiklik yaratmaz. |
| Disabled | Busy/unknown politikasında yeni işlem/çıkış kilitli; read-only mutation kapalı. |
| Loading | “İşleniyor…”; bir istek, aynı requestKey; açıklama kaybolmaz. |
| Error | 409 güncel kayıt; timeout unknown: aynı komutla çözme; aynı onayla yeni anahtar üretme. |
| Responsive | Mobilde uzun onay metni ve eylemler alt alta; hedef44px. |
| Klavye ve erişilebilirlik | Mevcut inline onay modal olmak zorunda değil; modal ise Modal sözleşmesi. Vazgeç/Escape güvenli durumda açana focus; unknown sonucu kapatarak silme yok. |

## C15 — Drawer

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Kenardan açılan görev/gezinme yüzeyi; mevcut mobil menü başlangıçta in-flow kalır. |
| Boyutlar | Gelecek modal drawer max20rem/viewport-32px; tüm yükseklik scroll. |
| Renkler | nav drawer nav-*; form drawer surface-raised. |
| Tipografi | Onest14–16px. |
| Spacing | 16px padding;44px satır. |
| Border-radius | Kenara göre dış köşeler12px. |
| Hover | Yalnız iç öğeler. |
| Focus | Açılma bağlamına göre başlık/ilk link; kapanınca Menü düğmesi. |
| Active | Geçerli link aria-current; açık durum basılı action değildir. |
| Disabled | Busy guard gezinmeyi engeller; drawer kapanıp taslak kaybedilmez. |
| Loading | Menüde veri skeleton gerekmiyor; görev formu yükleniyorsa ilgili state. |
| Error | Menü hata yeri değildir; hedef ekranın hata paneli. Yeni route eklenmez. |
| Responsive | 900px altında mevcut menü kapalı başlar; bu katalog drawer’ı otomatik implement etmez. |
| Klavye ve erişilebilirlik | Modal ise focus trap/inert/Escape/geri dönüş; nonmodal in-flow nav ise aria-expanded/controls ve doğal Tab. Kullanım ekran taslağı onayı gerektirir. |

## C16 — Dropdown

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Tetikleyici + açılan gerçek seçenek listesi; sırf estetik için native select yerine geçmez. |
| Boyutlar | Tetik44/48px; öğe44px; max-height görünür alanı aşmaz. |
| Renkler | surface-raised/border; selected metin+işaret. |
| Tipografi | Onest14–16px. |
| Spacing | 8px panel,12px item. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | Tetik ve seçili/ilk öğe; kapalı öğeler Tab sırasına girmez. |
| Active | Seçili seçenek/aria-checked gerekiyorsa; kapatmadan önce busy state kaybolmaz. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Seçenek isteği varsa yükleniyor; sahte seçenek veya varsayılan başarı yok. |
| Error | feedback-error metin/border + düzeltme yolu; salt kırmızı sınırla hata bildirilmez. |
| Responsive | Kenarlara çarpma önlenir; mobilde native seçim tercih. |
| Klavye ve erişilebilirlik | Aksiyon menüsüyse menu keyboard/oklar/Home/End/Escape ve focus return; form seçimi ise native select. Hover’a bağımlı açılmaz. |

## C17 — Tabs

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Mevcut görevler veya görünüm linkleri; alt çizgi/dolgu+metin. |
| Boyutlar | Her hedef≥44px; yükseklik48px, satıra sığmazsa wrap. |
| Renkler | text-secondary; seçili selection-text/bg/çizgi. |
| Tipografi | Onest500/14px,selected600. |
| Spacing | Sekme arası8px, içerik24px. |
| Border-radius | 8px/alt çizgi. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | Her link görünür focus; yeni route başlığına mevcut focus transfer. |
| Active | Bilgiler/Hizmetler/Saatler ve Günlük/Haftalık seçili URL; dirty guard korunur. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Bekleyen write’da gezinme kilidi; read’de mevcut handler davranışı. |
| Error | Tab gövdesindeki hata; sekme seçili görünürken yanlış içerik kalmaz. |
| Responsive | Uzun etiket wrap; yatay minik scroll şeridi zorunlu değil. |
| Klavye ve erişilebilirlik | URL değiştiren mevcut görevler link+aria-current; sırf görsel tab için tablist rolü eklenmez. Aynı sayfa gerçek tabs olursa tab/tabpanel/oklar standardı. |

## C18 — Badge

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Kısa yazılı durum/etiket, opsiyonel küçük işaret. |
| Boyutlar | Min24px görsel; etkileşimli değil. |
| Renkler | feedback rolü text/bg/border. |
| Tipografi | Onest600/13–14px. |
| Spacing | Yatay8px,dikey4px,ikon6px. |
| Border-radius | Pill veya8px, aynı role aynı şekil. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Durum bilinmiyorsa “Bilinmiyor”; Confirmed uydurulmaz. |
| Error | Bağlantı hatası iş durumuna çevrilmez; ayrı error paneli. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | span; yalnız gerektiğinde değişim parent status ile anons edilir. Renk tek bilgi değil. |

## C19 — Status Indicator

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Metin +8px nokta/ikon; mikro durum, örn. Salt okunur. |
| Boyutlar | Nokta8px; satır line1.5. |
| Renkler | feedback rolü; dekoratif nokta metni tamamlar. |
| Tipografi | Onest500/14px. |
| Spacing | 8px gap. |
| Border-radius | Nokta daire. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Durum okunana kadar “Kontrol ediliyor”; bilinmeyeni normal/açık sayma. |
| Error | Veri alınamadı mesajı ve gerçek retry yolu; boş içerikle karıştırılmaz. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Metin okunur; nokta aria-hidden; sürekli live region yok. |

## C20 — Toast

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Kısa ikincil başarı/bilgi; kritik hata/form sonucu için tek yer değil. |
| Boyutlar | Max24rem, mobil viewport-32px. |
| Renkler | feedback-success/info, shadow-overlay. |
| Tipografi | Onest400/14px. |
| Spacing | 16px padding;12px ikon/metin. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Bekleyen mutation toast başarısı üretmez. |
| Error | Kritik hata toast ile kaybolmaz; kalıcı Alert/ErrorState kullanılır. |
| Responsive | Mobil bottom alanı keyboard/CTA örtmez; süreli mesajın metin karşılığı sayfada kalır. |
| Klavye ve erişilebilirlik | role=status/polite; odak çalmaz; kapat butonu44px. Yeni toast altyapısı şart değil, mevcut inline success yeterli. |

## C21 — Alert

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Başlık (gerekiyorsa), açık açıklama ve gerçek recovery eylemi. |
| Boyutlar | Tam içerik genişliği; yükseklik otomatik. |
| Renkler | feedback rolü text/bg/border; yalnız renk değil. |
| Tipografi | Onest400/14–16px,başlık600. |
| Spacing | 16px padding,8px metin arası. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Yeni kritik hata mevcut mantıkla odaklanabilir; her render’da odak çalmaz. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Yükleniyor mesajı başarı alert’i değildir; tek status metni. |
| Error | Hatanın kendisidir; ne oldu/ne yapmalı, teknik secret/stack yok. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | Hata role=alert; bilgilendirme status/polite. Mevcut ErrorMessage focus davranışı korunur. |

## C22 — Skeleton Loading

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Gerçek satır/form hiyerarşisinin sade gri blokları; dekoratif grafik değil. |
| Boyutlar | Son içerikle benzer ölçü; sabit sayıda gösterim. |
| Renkler | skeleton-base/highlight. |
| Tipografi | Bloklar text değildir; bir yükleme açıklaması Onest14px. |
| Spacing | Gerçek layout aralıkları. |
| Border-radius | Kontrol8px/panel12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Yalnız gerçek read sürerken; gecikirse açıklama/tekrar dene politikasına geç. |
| Error | Read başarısızsa skeleton sonsuz kalmaz, Error State gösterilir. |
| Responsive | Mobilde masaüstü kolon blokları değil gerçek mobil satır şekli; reduced-motion’da shimmer yok. |
| Klavye ve erişilebilirlik | Skeleton aria-hidden; sonuç aria-busy; bir role=status; canlı anons döngüsü yok. |

## C23 — Empty State

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Boşluğun nedeni → kısa sonraki adım → varsa mevcut yetkili eylem. |
| Boyutlar | İçerik panelinde otomatik; dev illüstrasyon/ekran kilidi yok. |
| Renkler | surface,text-secondary; muted ikon opsiyonel. |
| Tipografi | Onest400/16px,başlık600/18px. |
| Spacing | 24px,eylem16px sonra. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Loading bitmeden empty gösterilmez. |
| Error | 403/503 boş liste değildir; Error State/Alert. |
| Responsive | 320px’te tek sütun; uzun açıklama normal sarılır. |
| Klavye ve erişilebilirlik | Başlık ve gerçek link/button; hata/yetkisizle karışmaz; otomatik focus çalma yok. |

## C24 — Error State

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Neden/kapsam → taslağın durumu → gerçek toparlama eylemi. |
| Boyutlar | İçerik genişliği, minimum zorla büyük kutu yok. |
| Renkler | feedback-error veya warning; erişim reddi ayrı başlık. |
| Tipografi | Onest16px; başlık Bricolage600/20px. |
| Spacing | 24px,8px açıklama16px eylem. |
| Border-radius | 12px. |
| Hover | Yok; veri yüzeyi tıklanabilir gibi gösterilmez. |
| Focus | Kapsayıcı odak almaz; içindeki gerçek link/buton kendi focus-ring/3px offset kullanır. |
| Active | Etkileşim yok; active uygulanmaz. |
| Disabled | Pasif içerikte disabled semantiği yok; eksik bilgi yazıyla belirtilir. |
| Loading | Retry sırasında çift istek yok; önceki taslak ve idempotency korunur. |
| Error | 400/401/403/404/409/429/503/timeout ayrı sözleşme; unknown “başarısız” diye kapatılamaz. |
| Responsive | 320px temel; metin normal sarılır, min-width:0; içerik kesilmez. |
| Klavye ve erişilebilirlik | role=alert veya ErrorMessage; retry button gerçek handler’a bağlanır; field error ayrıca alanı tarif eder. |

## C25 — Date Picker

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | İlk tercih mevcut native date input; görünür tarih etiketi ve İstanbul notu. |
| Boyutlar | 48px; tam alan; format browser’a göre native. |
| Renkler | Input ile aynı. |
| Tipografi | Onest16px. |
| Spacing | Label8px,fieldset gap16px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Seçilen gün mevcut API uygunluğunu yeniden okur; client tarih son karar değil. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Uygunluk güncellenirken eski slot iptal; seçili gün korunur. |
| Error | Geçersiz/sınır dışı gün alan hatası; boş slot ayrı durum. |
| Responsive | Mobil OS date picker; hafta gün şeridi ayrıca Calendar/Gündem taslağında. |
| Klavye ve erişilebilirlik | input type=date; min/max gerçek rezervasyon policy; native keyboard/picker; özel takvim paketi eklenmez. |

## C26 — Time Slot Picker

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Fieldset/legend altında radio saat seçenekleri, İstanbul saati açıklaması. |
| Boyutlar | Her slot≥48px, min genişlik5rem; sığdığı kadar kolon. |
| Renkler | control/selection tokenları; selected işaretli. |
| Tipografi | Onest500/16px tabular. |
| Spacing | 12px grid,slot12px. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | 3px focus-ring + 3px offset; focus-visible; açık/koyu scope uyumlu. |
| Active | Seçilen slot radio+border; seçim rezervasyon değildir. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Saatler yüklenirken eski service/staff/date slotları kaldırılır; yeni liste gelmeden ileri kapalı. |
| Error | Boş saat,409 değişen uygunluk,503 erişim ayrı; server snapshot/version korunur. |
| Responsive | 320px iki/üç okunabilir kolon; sıkışırsa daha az; yatay slot carousel yok. |
| Klavye ve erişilebilirlik | Radio group/oklar/Space; label tüm slot; disabled neden ayrı; sürükleme yok. |

## C27 — Calendar Event

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Mevcut gündem randevu satırı: saat → müşteri/hizmet → çalışan/durum → ayrıntı. |
| Boyutlar | Min72px satır; ayrıntı44px; gün hedefleri≥44px. |
| Renkler | surface/border; status badge; rastgele çalışan rengi yok. |
| Tipografi | Onest500/16px müşteri;14px meta/saat; tabular. |
| Spacing | 16px satır;12px bilgi/eylem. |
| Border-radius | 12px grup, satır düz. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | Ayrıntı linki/gün seçici odaklı; satır sahte button değildir. |
| Active | Seçili gün aria-pressed; event status server sözlüğü. |
| Disabled | Salt okunurda ayrıntı okuma açık; mutation butonları kilitli. |
| Loading | Yedi gün sayılarını sahte0 doldurma; loading anonsu. |
| Error | Hafta API tüm haftanın detayını döndürmez; olmayan bloklar çizilmez. |
| Responsive | Desktop satır,tablet kompakt,mobil saat+kimlik ve altta durum/detay; uzun ad sarılır. |
| Klavye ve erişilebilirlik | ol/li/time ve gerçek detay linki; ekran okuyucu ad-saat-hizmet ilişkisi; drag-drop yok. |

## C28 — Pagination

07.11.2026 Pagination V2 uygulandı: mevcut ortak Button,32px desktop yüzeyi/44px mobil hedef,16px ikon; aktif bordo/beyaz, gruplu yüzey, statik ellipsis ve ayrı loading/disabled. Aşağıdaki tarihsel öneride çelişki varsa [gerçek uygulama/kabul kaydı](23-services-final-pagination-v2.md) önceliklidir.


| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Kayıt aralığı,boyut,yakın sayfalar/oklar; cursor modu bilinen sayfalar. |
| Boyutlar | Hedef44px; mobil iki satır. |
| Renkler | secondary/tertiary, seçili selection. |
| Tipografi | Onest500/14px;current700. |
| Spacing | 8px hedef gap,16px blok. |
| Border-radius | 8px. |
| Hover | İlgili semantik hover yüzeyi; 120ms renk geçişi, içerik/hacim değişmez. |
| Focus | Gerçek buton/linkler; sayfa değişiminde heading odak sözleşmesi. |
| Active | Gerçek current sayfa; unavailable arrow disabled. |
| Disabled | disabled-bg/text/border; neden yardımcı metinde; native disabled veya doğru aria-disabled sözleşmesi; işlem yapılmaz. |
| Loading | Bekleyen query’de sayfa eylemleri mevcut kuralla kilit; yanlış aralık yok. |
| Error | Hata sırasında stale toplam geçerliyse etiketlenir; yeni toplam uydurulmaz. |
| Responsive | Boyut/aralık üstte,sayfalar altta; uzaktaki sayfa numaraları azaltılır; operatör12/20 boyutu değiştirilmez. |
| Klavye ve erişilebilirlik | nav aria-label; aria-current=page; bilinen toplam yoksa son sayfa yok. Mevcut Pagination callbacks/URL koruma. |

## C29 — Tooltip

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | Yalnız kısa, yardımcı açıklama; iş için zorunlu bilgi tooltip’e saklanmaz. |
| Boyutlar | Max16rem; metin sarılır; tetik44px ise etkileşimli. |
| Renkler | nav/surface-raised ve yüksek kontrast metin. |
| Tipografi | Onest400/13–14px. |
| Spacing | 8px/12px içerik;tetikten8px. |
| Border-radius | 8px. |
| Hover | Tetik ve tooltip arasında mouse geçişinde kaybolmaz. |
| Focus | Tooltip kendisi focus almaz; interaktif içerik gerekirse popover olur. |
| Active | Tıklama ile business işlemini engellemez; pressed hali yok. |
| Disabled | Native disabled öğeye tek bilgi kaynağı bağlanmaz; görünür açıklama. |
| Loading | Uzak veri yükleyen tooltip yok. |
| Error | Kritik hata tooltip değildir. |
| Responsive | Viewport dışına taşmaz; dar menü etiketi klavyede de açılır. |
| Klavye ve erişilebilirlik | Hover ve keyboard focus ile; Escape kapatır; touch için temel etiket görünür; aria-describedby; hoverable/dismissible/persistent koşulları. |

## C30 — Stepper

| Boyut | Sözleşme |
| --- | --- |
| Görsel yapı | 5 adımın numarası ve adı; geçerli adım, tamamlanan/gelecek açık. |
| Boyutlar | Desktop5 sütun; mobile Adım n/5 + mevcut başlık. |
| Renkler | dark text-secondary,current primary/selection; yalnız renk değil. |
| Tipografi | Onest500/14px; current600. |
| Spacing | 12px öğeler,24px alt alan. |
| Border-radius | Numara daire; kontroller8px. |
| Hover | Yalnız gerçekten değiştirilebilen önceki seçim kontrolü; statik step etiketleri pointer değil. |
| Focus | Adım değişince mevcut heading odağı; invalid alana hata odağı. |
| Active | Hizmet/Çalışan/Zaman/İletişim/Kontrol tam5; OTP kontrol içinde. |
| Disabled | busy/uncertain’da geri/seçim değişimi kilit; doğrulama aşaması atlanmaz. |
| Loading | Adım içindeki okuma/gönderim; step başarı gibi ilerlemez. |
| Error | Hata mevcut adımda, doğru toparlama; servis/çalışan değişimi bağımlı slot/challenge bilgisini geçersizleştirir. |
| Responsive | Mobil kısa sayaç; hizmet/çalışan/time özeti okunur ve Değiştir kontrolü44px. |
| Klavye ve erişilebilirlik | ol/li aria-current=step; adımlar mevcut ileri/geri/change kurallarını kullanır; geleceğe izinsiz atlama yok. |

## Ortak kabul

Her onaylı tüketici için loading/empty/error/success ve anlamlı dirty/stale/unknown/read-only/forbidden varyantları; gerçek API sözleşmesi [02](02-page-inventory.md), regresyon [06](06-regression-test-plan.md). Klavye, kontrast ve mobil ölçüm yalnız dokümantasyon tablosuyla geçmiş sayılmaz. İki gerçek tüketici aynı yapıya ihtiyaç duymadan generic wrapper açılmaz.
