# Sidebar ürün logosu — 10.11.2026

Kullanıcı mevcut işler tamamlandıktan sonra gösterdiği sidebar marka alanına sağladığı beyaz FirmaRandevu sembolünü eklemeyi ve yalnız bu değişikliği doğrudan main'e göndermeyi açıkça onayladı. Faz8 PR249 ayrı ve merge edilmeden kalır; WhatsApp çalışması bu değişikliğe dahil değildir.

Amaç mevcut marka alanını tamamlamaktır; yeni ekran/özellik yoktur. Logo marka yazısının solunda, dar menüde tek başına, mobil drawer'da yine marka yazısıyla gösterilir. Menü daraltma/genişletme ve kapatma düğmeleri44px hedeflerini korur. Görünen marka yazısı16px ortak token ile32px logo alanına eşlik eder; mevcut240px/72px sidebar genişlikleri değişmez. Mobil üst topbar'ın açık zemindeki marka yazısı değiştirilmedi.

Kaynak `Firma-Randevu-Logo-Sembol-beyaz-küçük.png`, kullanıcı tarafından sağlanan1065×852 RGBA/36.963 bayt PNG'dir. `src/Web/src/assets/firma-randevu-brand-mark.png` dosyasına byte eşitliğiyle kopyalandı; yeniden çizme, kırpma, renk veya alfa dönüşümü yoktur. Bu ürünün markasıdır; işletmeler için logo yükleme/ayar özelliği eklenmez. `alt="FirmaRandevu"` marka adını erişilebilir tutar; yanındaki aynı görsel metin tekrar okunmasın diye aria-hidden'dır.

Değişiklikler yalnız `ManagementLayout.tsx`, ilgili CSS Module, `.management-theme` içindeki logo ölçü token'ı, yerel PNG ve mevcut ManagementLayout regresyonunun marka assertion'ıdır. Menü linkleri, rol filtrelemesi, route, auth/API/backend/veritabanı ve iş kuralları değişmedi.

Doğrulama: typecheck/lint/build ve ManagementLayout, URLNavigation, Foundation dosyalarında56 test başarılı. `node tests/Web.E2E/sidebar-brand.cjs` gerçek React ile yalnız kontrollü sentetik okuma yanıtlarını kullanır: Owner/Staff ×360/390/768/1024/1440/1920 =12 durum; taşma/isim-logo-düğme çakışması,44px kontrol, dar menüde logo, mobil modal/Escape ve odak dönüşü geçti. Gerçek API işlev testi veya production kabulü iddia edilmez. İlk browser fixture'ındaki eksik TRY alanı düzeltildi; ürün validation'ı gevşetilmedi. Impeccable kaynak taraması bulgusuz; masaüstü/mobil PNG ayrıca görsel incelendi. Ponytail yönergeleriyle mevcut marka/nav yapısı korundu, yeni component veya bağımlılık eklenmedi.

[Masaüstü](previews/sidebar-logo/sidebar-1440.png), [mobil drawer](previews/sidebar-logo/sidebar-390.png), [dar menü](previews/sidebar-logo/sidebar-collapsed.png), [ölçüm raporu](previews/sidebar-logo/report.json).

Doğrudan main push yalnız kullanıcı istisnasıyla normal fast-forward olarak yapılır; force push veya politika atlama yoktur. Son main SHA/CI kesin sonucu `.local/sidebar-logo/delivery.json` ile doğrulanır; yeşil main CI olmadan teslim tamamlandı sayılmaz. Localhost8080 ve production bu görevde güncellenmez. WhatsApp'ın bekletilen dosyaları seçili-path stash içinde korunur ve teslim sonrasında geri getirilir; içerik özetleri karşılaştırılır.

Safari/gerçek iOS/NVDA testleri yapılmadı. Mevcut PostCSS ve bundle uyarıları devam eder. Yeni migration, backend değişikliği, üretim bağlantısı, release veya GHCR yayını yoktur.
