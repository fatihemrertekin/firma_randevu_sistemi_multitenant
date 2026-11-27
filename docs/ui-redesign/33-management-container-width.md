# Yönetim içerik genişliği — dar düzeltme

10.11.2026 kullanıcı talebi: Randevular, Hizmetler ve Personel referans alınarak menüdeki yönetim sayfaları aynı dış container genişliğini kullansın, içerik yatayda ortalansın. Başka UI veya işlev değişikliği istenmedi.

Yalnız iki CSS satırı:

- `src/Web/src/styles/tokens.css`: `--business-content-max` eski68rem yerine mevcut `--management-content-max` alias'ı. Ortak container zaten80rem üst sınırı ve auto yatay margin kullanır; iç boşluklar nedeniyle1920px masaüstünde kullanılabilir içerik1216px.
- `src/Web/src/components/WeeklyHoursEditor.module.css`: `.business` compact saat yüzeyi eski52rem form sınırı yerine aynı business tokenını kullanır. Ortak bileşenin personel saati çağırıcısı da aynı sınırı alır; alanlar, saat ölçüleri ve iş kuralları korunur.

Header/sidebar, formlar, alanlar, iç kolon oranları, padding, butonlar, API, roller, backend ve migration değişmedi. Mevcut tokenı kullanan yeni WhatsApp yüzeyi de ortak sınıra uyar; bu PR WhatsApp kaynaklarını içermez.

Doğrulama:95 ilgili mevcut web testi başarılı (BusinessProfile/BusinessHours/BookingPolicy84 +StaffHoursEditor11); lint başarılı. İlk typecheck başarılıydı; sonraki build ortak p13 geliştirme ağacında PublicBooking.test.tsx93/99 Receipt.token tip hatalarında durdu. Bu hata gizlenmedi veya bu dar kapsamda düzeltilmedi. Bu PR güncel main tabanlıdır, p13 backend/rezervasyon değişikliklerini taşımaz; kesin typecheck/lint/build kabulü bu head'in CI sonucuyla verilir.

Gerçek Chrome/yerel frontend5200 ve izole ASP.NET/PostgreSQL8104 sentetik Owner hesabı:10 yönetim ekranı×360/390/768/1024/1440/1920px=60 kontrol. Main containerların genişlik ve x konumu her viewportta eşit, workspace içinde yatay ortalı, sayfa overflow yok. İşletme bilgileri/saatleri/rezervasyon ayarlarının görünür yüzeyleri main padding içindeki tam genişliğe oturur. Randevular/Hizmetler/Personel1920/1440 referans ölçüleri önceyle birebir aynı. İş verileri kaydedilmedi; mevcut yerel sentetik login/MFA kullanıldı, secret ve kodlar rapora yazılmadı.

Yerel önce/sonra ekranları ve ham ölçümler `.local/container-width/index.html`, `before.json`, `after.json`, `result.json` altındadır; bu ignored yerel kanıtlar GitHub'da dosya olarak yayımlanmış sayılmaz. Buradaki kabul tam işlev/API matrisi veya production kabulü değildir. Safari/iOS/NVDA ve mevcut PostCSS/bundle uyarıları açık kalır.

Değişiklikler başka sohbetin dalı/indexi bozulmadan main tabanlı ayrı commit/PR olarak hazırlanır. Kullanıcı son mesajıyla yeşil PR CI sonrası main merge'e de izin verdi; merge ve8080 kabulü tamamlanmadan bitmiş sayılmaz. Hetzner/production/release/GHCR işlemi yok.
