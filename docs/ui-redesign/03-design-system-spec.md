# Firma Randevu V2 — Tasarım sistemi yönü

Güncelleme: 06.11.2026, GÖREV 2. Bu belge GÖREV 1'in öneri paleti/font varsayımının yerini alır; **uygulama kodu değişmedi**. Kullanıcının kesin kararları [07](07-final-design-decisions.md), ayrıntılı tekil kaynaklar [08 tipografi](08-typography-system.md), [09 tokenlar](09-design-tokens.md), [10 bileşenler](10-component-specifications.md). Mevcut ürün gerçekleri [01](01-current-state-audit.md) ve [02](02-page-inventory.md) korunur.

## 1. Kesin görsel yön

Yönetim: açık `#F5F5F7` canvas, beyaz içerik, koyu bordo/siyaha yakın sidebar. Rezervasyon: koyu kömür/bordo yüzeyler ve erişilebilir açık metinler. Bordo `#7A0C15`, ateş kırmızısı `#D72631`, turuncu `#F97316`, kömür `#1F1F23` başlangıç paletidir. Turuncu küçük beyaz zeminli metinde kullanılmaz; erişilebilir varyantlar ve ölçümler [09](09-design-tokens.md) içindedir.

Başlıklar **Bricolage Grotesque**, gövde ve yoğun UI **Onest**. Önceki sistem sans/Unna devamı önerisi V2 tasarım tercihi değildir; bugün çalışan uygulamanın Unna dosyaları yine yerindedir. Plus Jakarta Sans/Inter V2 ailesi değildir. Türkçe glif, ₺, tabular numeral ve lisans kanıtı [08](08-typography-system.md) içindedir.

Premium karakter kısa güçlü başlık, hassas hizalama, kontrollü boşluk, az sayıda gerçek eylem ve tutarlı durum diliyle kurulur. Yumuşak gölge yalnız gerekli panel/açılır yüzeyde; sınırlı koyu marka bandı gradient'i olabilir. Her kartta gradient, glow, glass, 3D süsleme veya ikon kalabalığı yok.

## 2. Kompozisyon

Mod Operate: günlük işin taranması ve tamamlanması. Desktop'ta 240px bordo ray, açık üstbar, breadcrumb, görev başlığı/gerçek aksiyon, filtre/uyarı ve liste/form. Tablet/mobilde mevcut 900px menü eşiği korunur; açılabilir menü ve içerik genişliğine göre grid. Mobilde 16px inset, 44px hedef, 48px kontrol. Boyut/köşe/spacing tek kaynak [09](09-design-tokens.md); ekran bazında [11](11-page-wireframes.md).

Randevularda günlük çalışan grupları ve haftanın 7 sayacı + seçili günün sayfalı kayıtları korunur. Haftalık DTO'dan tüm hafta saat blokları veya gelir üretilmez. Hizmet/personel bilgi formu ve tehlikeli durum/silme işlemi ayrıdır. Audit cursor toplamı, operatör 12/20 sayfa boyutları ve bütün URL/dirty/busy davranışı korunur.

Müşteri: 5 adım → hizmet/çalışan/zaman/iletişim/OTP ve son kontrol. Koyu tasarım adım sayısını azaltmaz; OTP saati tutmaz, doğrulandı randevu onaylandı değildir. Auth açık form + sınırlı bordo tipografik marka alanı; fotoğrafsız kompozisyon incelemeye sunulur, mevcut uygulama fotoğrafı bu görevde silinmez. Operatör ayrı kimlik/origin ve açık firma hedefiyle kendi bağlamında kalır.

## 3. Sistem katmanları

Foundation → semantik açık/koyu roller → bileşen sözleşmeleri. Gelecekte production kaynak yine `tokens.css`; geçişte eski `--auth-*`, `--button-*`, `--management-*` alias'ları son tüketici kalkmadan silinmez. Public dark yüzey için root global karartılmaz. Input/select/date/radio native semantiği, CSS Modules, mevcut ortak bileşenler ve API adaptörleri yeniden kullanılır; yeni UI kütüphanesi gerekmez.

Katalogdaki 30 bileşen her biri 14 boyutta tanımlanır. Bu katalog KPI/grafik, Switch/Drawer/Tooltip/Toast gibi desenleri otomatik ürün özelliği yapmaz. Gerçek tekrar olmadan soyutlama açılmaz. Ürün kodu veya yeni örnek React bileşeni bu belgede oluşturulmaz.

## 4. Mevcut ve gelecek kapsam

Envanterdeki bütün 50 kayıt desktop/tablet/mobile sözleşmesi ve gerçek fontlu bağımsız galeriyle [11](11-page-wireframes.md) içinde yer alır. Bu sayı bağımsız route sayısı değildir. Dashboard artık kullanıcı isteğiyle **F01 gelecek konsepti** olarak tasarlanır; uygulamaya alınmaz, normal menüye eklenmez. Veri kaynağı olmayan gelir/memnuniyet değerleri çizgi olarak kalır. CRM yeni özellik; tam takvim/drag-drop ayrı gereksinimdir. Teknik gerekçeler [15](15-future-feature-api-requirements.md) içindedir; mevcut UI yenilemesine backend/migration bağımlılığı oluşturmaz.

## 5. Kabul ve kararlar

Normal metin ≥4.5:1, büyük metin ve gerekli UI/focus sınırı ≥3:1; bütün kontrol durumları, uzun Türkçe metin, 320/390/768/1280px ve 200% zoom hedeflenir. Font/sabit renk/galeri ölçümü gerçek uygulama WCAG/API kabulü yerine geçmez. Regresyon [06](06-regression-test-plan.md), responsive [12](12-responsive-design.md), kalite [13](13-visual-consistency-checklist.md).

Kullanıcının palet/font/yüzey seçimi kesin; ekranların kompozisyon/yoğunluk ve fotoğrafsız auth kararı incelemeye hazırdır. Uygulama yetkisi henüz verilmedi. İlk küçük önerilen kod işi [14](14-next-implementation-tasks.md) V2-01a font/token temelidir. Onay sonrası ortak sistem DESIGN.md ve ilgili yüzey brief'lerine yetkili uygulama görevinde işlenir; bu görevde bu ürün kaynakları değiştirilmez.
