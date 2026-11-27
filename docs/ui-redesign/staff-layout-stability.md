# Çalışan Erişimleri ve randevu taşıma — CLS kabulü

**Taban** `4ceaae636d8347dd00221cc1ba5332b91b81b03a`. [Paket 6 main CI](https://github.com/fatihemrertekin/firma_randevu_sistemi/actions/runs/45029939049) başarılı. [Önceki bütünleşik kabul](staff-account-final-acceptance.md) gerçek API ile 390 ve 320 px erişim ekranında 0,205861 ve 0,143530, 320 ve 360 px taşıma ekranında 0,122779 ve 0,106265 bildirdi. Aşağıdaki eş koşullu ölçüm, sabit sayıda sentetik hesap, davet ve uygun saat kullandığı için o sayıları birebir yeniden üretmeyi amaçlamaz.

## Kök neden ve düzeltme

- **Çalışan Erişimleri.** Hesaplar yüklenirken kısa durum satırının altında sayfalama ve davet formu görünüyordu. 390 px’te hesap yanıtı geldiğinde Çalışan daveti başlığı yaklaşık 814→1.962 CSS px konumuna geçti. Layout Instability girdileri davet bölümü ile sayfalama altlığını gösterdi. Hesap paneli bir kontrol yüksekliği kadar token tabanlı yükleme iskeleti gösterir. Hesap ve davet okumaları paralel kalır. İlk sonuçlar geldikten sonra değişken boyutlu liste ile aşağıdaki bölümler kendi konumlarında görünür. Kısayollar, düzenleme ve taslak koruma devam eder.
- **Randevu taşıma.** Abonelik kontrolünün yer tutan geçici satırı kalkarken başlık yaklaşık 58 px yukarı geçti. Saate bağlı veriler sonuçlandığında kaynaklar kaydetme çubuğu ve özeti, çalışan seçimi yüklenirken de tarih ve saat grubunu gösterdi. Başlığın üstündeki abonelik yükleme duyurusu, mevcut ekran okuyucu desenini kullanır. Gerçek abonelik uyarıları görünür. Çalışan yüklemesi seçim kutusunun içinde, uygunluk hatası ile klavyeden erişilebilen yeniden deneme ise saat alanında gösterilir. İlk uygunluk sonucundan sonra kaydetme çubuğu ve özet birlikte görünür. Mobil özet başlangıçta kapalı kalır. API, Staff izinleri, veri okuma ve randevu kuralları aynı kaldı.

## Eş koşullu ölçüm

Üretim React derlemeleri ayrı loopback sunucusunda aynı sentetik yanıtlarla çalıştırıldı. Test, Performance API’nin Layout Instability girdilerini ve DOM koordinatlarını kaydeder. Son kullanıcı girdisine bağlı hareketler hariç tutulur. CLS için bir saniye aralıklı ve en çok beş saniyelik oturum penceresinin en yüksek toplamı alınır. Hedef 0,10’un altında. Ham kanıt ve PNG’ler GitHub CI’da `staff-layout-stability` artifact’ına yüklenir.

| Ekran | CSS px / senaryo | Önce | Sonra |
| --- | --- | ---: | ---: |
| Çalışan Erişimleri | 320 | 0,210586 | 0,000000 |
| Çalışan Erişimleri | 360 | 0,213229 | 0,000000 |
| Çalışan Erişimleri | 390 | 0,214856 | 0,000000 |
| Çalışan Erişimleri | 768 | 0,279052 | 0,000000 |
| Çalışan Erişimleri | 1440 | 0,121546 | 0,001272 |
| Çalışan Erişimleri | 712 · %200 | 0,000000 | 0,000000 |
| Staff yalnız tarih/saat | 320 | 0,074854 | 0,000000 |
| Staff yalnız tarih/saat | 360 | 0,081953 | 0,000000 |
| Staff yalnız tarih/saat | 390 | 0,076932 | 0,000000 |
| Staff yalnız tarih/saat | 768 | 0,047000 | 0,000000 |
| Staff yalnız tarih/saat | 1440 | 0,010182 | 0,000118 |
| Staff yalnız tarih/saat | 712 · %200 | 0,025695 | 0,000000 |
| Staff yalnız personel | 320 | 0,031947 | 0,000000 |
| Staff yalnız personel | 360 | 0,032482 | 0,000000 |
| Staff yalnız personel | 390 | 0,032135 | 0,000000 |
| Staff yalnız personel | 768 | 0,029021 | 0,000000 |
| Staff yalnız personel | 1440 | 0,007877 | 0,000000 |
| Staff yalnız personel | 712 · %200 | 0,034966 | 0,000000 |
| Staff iki izin | 320 | 0,075181 | 0,000000 |
| Staff iki izin | 360 | 0,076417 | 0,000000 |
| Staff iki izin | 390 | 0,079926 | 0,000000 |
| Staff iki izin | 768 | 0,061304 | 0,000000 |
| Staff iki izin | 1440 | 0,015083 | 0,000118 |
| Staff iki izin | 712 · %200 | 0,034966 | 0,000000 |
| Owner taşıma | 390 | 0,079926 | 0,000000 |
| Çalışan Erişimleri · boş yanıt | 390 | 0,010137 | 0,000000 |
| Çalışan Erişimleri · 503 yanıtı | 390 | 0,087379 | 0,000000 |
| Çalışan Erişimleri · sıcak statik kaynak ve hızlı API | 390 | 0,214856 | 0,000000 |
| Staff iki izin · boş yanıt | 390 | 0,037427 | 0,000000 |
| Staff iki izin · 503 yanıtı | 390 | 0,106001 | 0,000000 |
| Staff iki izin · sıcak statik kaynak ve hızlı API | 390 | 0,114509 | 0,000000 |

Son sürümde Chrome’da ölçülen en yüksek CLS **0,001272**. Gerçek Chrome %200 yakınlaştırma dört senaryoda DPR 2 ile doğrulandı. 35 tarayıcı senaryosunda yatay taşma ölçülmedi. Yerel Playwright WebKit dört 390 px senaryosunda geometri, klavye ve görünümü doğruladı. Bu ortamda WebKit Layout Instability sonucu yoktur. Fiziksel Safari, iPhone ve ekran okuyucu kabulü açıktır.

## Görseller

| Ekran | Önce | Sonra |
| --- | --- | --- |
| Çalışan Erişimleri · 390 px | [Önce](previews/staff-layout-stability/calisan-erisimleri-390-before.png) | [Sonra](previews/staff-layout-stability/calisan-erisimleri-390-after.png) |
| Staff taşıma · 320 px | [Önce](previews/staff-layout-stability/staff-tasima-320-before.png) | [Sonra](previews/staff-layout-stability/staff-tasima-320-after.png) |
| Staff taşıma · 1440 px | [Önce](previews/staff-layout-stability/staff-tasima-1440-before.png) | [Sonra](previews/staff-layout-stability/staff-tasima-1440-after.png) |

## Regresyonlar ve sınırlar

- Typecheck, lint ve üretim build başarılı. İlgili dört dosyada 110 frontend testi geçti. Ayrı gerçek PostgreSQL Testcontainers ortamında Owner/Staff izinleri, taşıma ve sırada bekleyen yetki iptali için beş sunucu testi geçti.
- Chromium regresyonu ilgili kaynağa bağlı CI adımıdır. Hesap ve davet boş/hata/yükleme durumları, Staff’ın üç taşıma izin birleşimi, Owner, klavye odağı ve taslak verisi kapsanır. Tarayıcı ölçümünde sentetik API yanıtları, sunucu testlerinde gerçek ASP.NET Core/PostgreSQL kullanılır.
- Impeccable mekanik taraması deterministik bulgu vermedi. Görsel karşılaştırmada hazır durum yerleşimi ve mevcut renkler korunuyor. Ponytail incelemesi sabit sayıda sahte kayıt yerine gerçek yükleme ve mevcut UI parçalarının kullanıldığını doğruladı.
- PostCSS `from` uyarısı ve 500 kB üstü JS uyarısı mevcut. Ana JS 609,33→610,21 kB, gzip 176,80→177,09 kB. Kapsamda bağımlılık ve sunucu kodu değişmedi.
- Ana 8080, operatör, kalıcı Docker volume’ları ve 58 paralel dosya korundu. Paralel PR #271 ayrı teslimde main’e birleşti. [Pilot yükseltme öncesi kontrol listesi](staff-pilot-upgrade-checklist.md) ayrı onay için hazırlanmıştır.

İlk uzak koşuda gecikmeye rağmen kısa yükleme anı gözlemlenmeden yanıt teslim edildi. Sentetik sunucu artık ilgili yanıtı yükleme durumu görülene kadar bekletiyor. CLS eşiği, gerçek geometri ve hata senaryoları korunuyor.
