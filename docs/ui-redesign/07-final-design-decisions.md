# Firma Randevu V2 — Tasarım kararları

Tarih: 06.11.2026. GÖREV 2 teslimi: tasarım dokümantasyonu ve uygulamadan bağımsız görsel taslak. **Üretim UI'si uygulanmadı.** “Kesin” aşağıda kullanıcının belirlediği kararları ifade eder; ekran kompozisyonlarının uygulama onayı ayrıca gerekir.

## 1. Yetki ve karar sırası

Ürün gerçekleri [01](01-current-state-audit.md) ve [02](02-page-inventory.md); kullanıcı tarafından verilen GÖREV 2 yönü; tasarım sistemi [08](08-typography-system.md), [09](09-design-tokens.md), [10](10-component-specifications.md); ekran taslakları [11](11-page-wireframes.md). Yeni karar bu çalışma dizisinde önceki öneriyi günceller, mevcut çalışan işlevi değiştirmez. DESIGN.md ve ürün kaynakları bu görevde değiştirilmez.

| ID | Durum | Karar / sonucu |
| --- | --- | --- |
| K01 | Kullanıcı kararı | Ana palet bordo `#7A0C15`, ateş kırmızısı `#D72631`, turuncu `#F97316`, kömür `#1F1F23`, açık yüzey `#F5F5F7` |
| K02 | Kullanıcı kararı | Başlık/display **Bricolage Grotesque**, bütün yoğun UI/gövde **Onest**. Plus Jakarta Sans/Inter ve GÖREV 1 sistem sans önerisi V2 tercihi değildir. Mevcut Unna uygulamada durur, V2 taslaklarında kullanılmaz |
| K03 | Kullanıcı kararı | Yönetim açık yüzey + koyu bordo sidebar; rezervasyon koyu yüzey. Bu iki yüzey varyantıdır, kullanıcının açıp kapattığı global dark-mode özelliği değildir |
| K04 | Kullanıcı kararı | Mevcut 5 adım, OTP, yetkiler/MFA, API ve backend iş kuralları korunur; Staff'a takvim açılmaz |
| K05 | Kullanıcı kararı | Dashboard **gelecek konsepti** tasarlanır; mevcut özellik veya zorunlu yeniden tasarım bağımlılığı değildir. CRM yeni özellik olarak sınıflandırılır; geliştirmeye alınmaz |
| K06 | Kullanıcı kararı | Haftalık gündem ilk tasarımda mevcut veri kapsamıyla kalır. Ay, tam hafta saat grid'i ve drag-drop ayrı değerlendirme |
| K07 | Kullanıcı kararı | Ölçülü gradient ve yumuşak gölge kullanılabilir; glow/glass/3D veya her kartta gradient yok |
| K08 | Tasarım spesifikasyonu | Sidebar 240px, dar ray 72px; 900px ve altında mevcut davranışla kapalı menü. Tablet görünümünde açılır menü ve içerik genişliğine göre grid; yeni zorunlu drawer davranışı eklenmez |
| K09 | Tasarım spesifikasyonu | Kontrol 48px, minimum hedef 44px; 4px tabanlı boşluk, 8px kontrol / 12px panel köşesi. Büyük başlık 28–32px, gövde 16px |
| K10 | Tasarım spesifikasyonu | Form aksiyonunda tek kırmızı öncelik; iptal/silme ayrı koyu tehlike rengi ve açık metin/onay. Randevu durumları renk + metinle |
| K11 | Tasarım spesifikasyonu | Marka yazısı uygulamadaki “Randevu” olarak gösterilir. Proje/galeri adı Firma Randevu V2 olabilir; yeni logo, işletme logosu yüklemesi, kişisel avatar yok |
| K12 | Tasarım spesifikasyonu | Auth: açık form + koyu bordo tipografik marka alanı. Yeni salon fotoğrafı bu taslakta kullanılmaz; mevcut fotoğrafın uygulamada kaldırılması ancak bu kompozisyon onaylanırsa sonraki görevde yapılır |

## 2. Karakter ve kompozisyon

Premium karakter tek bir kalın Bricolage görev başlığı, sakin Onest veri ritmi, açık yüzeylerde net hizalar, bordo gezinme ve kırmızı eylemle kurulur. Yönetimde içerik bütün boşluğu verimli kullanır; her küçük bilgi ayrı KPI kutusuna bölünmez. Büyük salon resmi, işletme çalışma ekranında randevuların önüne geçmez.

Müşteri yüzeyinde koyu kömür/bordo katmanları, açık etiketler ve güçlü ama küçük kırmızı CTA vardır. Seçim kartının sınırı, radio'su ve işareti birlikte seçimi gösterir. Üst marka bandında tek koyu bordo gradient olabilir; metin alanının kontrastı düz zemine göre ölçülür. Alanlarda düz yüzey; glow yok.

Auth ve operatör kimliği farklı bağlamlardır. Operatörde “Abonelik yönetimi” ve seçilen firmanın adı/ID'si sürekli açık kalır. Owner'a ödeme kaydetme veya müşteri adına tahsilat işlemi sunulmaz.

## 3. Bilgi mimarisi

Mevcut yönetim bağlantıları korunur: Randevular; İşletme altında profil/saat/hizmet/rezervasyon ayarları; Ekip altında personel/çalışan erişimleri; Hesap altında güvenlik/abonelik; Değişiklik kayıtları. Breadcrumb yalnız mevcut adres hiyerarşisini gösterir; üst öğe gerçek yetkili route'a gider, son öğe metindir. Hiçbir gelecek modül bu menüye girmez.

Günlük randevu: başlık/Excel/yeni → abonelik uyarısı → günlük/haftalık → tarih/çalışan → çalışan grupları → sayfalama. Haftalık: hafta gezintisi → 7 gün ve gerçek sayaçlar → seçili günün kayıtları. Ayrıntı: müşteri + yazılı durum → snapshot bilgiler → izinli işlemler/hatırlatma. Tablo satırına belirsiz tüm-satır click eklenmez; ayrıntı linki görünürdür.

Public: marka/işletme → 5 adım → seçilen özet → mevcut adım → ileri/geri. Önce hizmet, sonra uygun çalışan, sonra zaman, iletişim, OTP/son kontrol. Koyu görünüm bu sıralamayı veya doğrulamayı değiştirmez.

## 4. Kapsama göre teslim

| Çıktı | Kanıt / sınır |
| --- | --- |
| 50 envanter kaydı | M00–M26, A01–A10, P01–P08, O01–O05: [11](11-page-wireframes.md); bunlar 50 bağımsız route değildir, embedded panel ve state'ler dahil |
| Görsel inceleme galerisi | [previews/index.html](previews/index.html), ekran seçiciyle gerçek fontlu bağımsız taslaklar; uygulamadan import/API bağlantısı yok |
| Gelecek dashboard | Galeride F01, “Gelecek konsepti — API yok”; gelir/memnuniyet placeholder'ları veri veya çalışan modül olarak gösterilmez |
| Yeni özellik gereksinimleri | [15](15-future-feature-api-requirements.md): dashboard/CRM/tam takvim için teknik gerekçe ve açık kararlar; backend işi başlatılmaz |
| İlerleme | [14](14-next-implementation-tasks.md): ilk küçük iş ve kesin uygulama kapıları; henüz implementasyon yetkisi yok |

## 5. Onaylanması gerekenler

Font ailelerini veya beş başlangıç rengini tekrar seçtirmek gerekmiyor. Gözden geçirilecek somut taslaklar: açık yönetim/bordo menüde yoğunluk, koyu rezervasyonda kart/özet sırası, fotoğrafsız auth kompozisyonu, mobil menü ve buton dizilimi. Hangi ekran grubunun uygulamaya alınacağı ayrıca belirtilmeli.

Belirsizler: marka metninin “FirmaRandevu”ya dönmesi; ileride dashboard'daki kesin metrik tanımları/karşılaştırma süreleri; CRM'nin yeniden ürün kapsamına alınıp alınmayacağı; gerçek takvim aralık/sayfalama tasarımı. Bunlar mevcut ekranları tasarlamayı engellemez. Gerçek gönderim, pilot, üretim verisi ve finansal entegrasyon bu görevin dışındadır.
