# V2 kalite paketi 2 — Yükleme sırasındaki yerleşim kaymaları

Bu paket, [ilk paketin CLS analizindeki](v2-quality-package-1-cls.md) üç yüzeyin ilk yükleme düzenini ele alır. Karşılaştırma tabanı Paket 1'in `main` birleşimidir (`a93b00d3b6a939649ea37f2ca50dc4dbf100aed5`).

## Değişiklikler

| Yüzey | Yükleme sırasında | Yanıt geldikten sonra |
| --- | --- | --- |
| Personel hizmetleri | Başlık ve açıklama yerinde kalır. Kayıt sayısı bilinmiyorsa çizgi, ilk yüklemede nötr bir iskelet ve durum metni görünür. | Liste, sayfalama ve işlemler beraber görünür. Sonraki sayfa isteklerinde mevcut liste yerinde kalır. |
| Personel çalışma saatleri | Ortak saat düzenleyicisi gerçek gün adlarını ve aynı satır/alan ölçülerini kullanır. İskelet alanları etkileşimsizdir, yükleme ekran okuyucuya duyurulur. | Sunucudan gelen saatler aynı düzene yerleşir. Kapalı günler, taslak koruma ve kaydetme davranışları mevcut kuralları izler. |
| Haftalık ajanda | Tarih şeridi ve araç çubuğu hazır bulunur. Kısa yükleme durumu gün şeridinin altında gösterilir. Çalışan filtresi veri geldiğinde aynı genişlikte kalır. | Dolu, boş ve hata durumları aynı ajanda alanını kullanır. Gün seçimi ve filtre davranışları mevcut sözleşmeleri izler. |

## Ölçüm

Playwright, iki sürümün React üretim derlemesini yerel HTTP üzerinde aynı sentetik API yanıtlarıyla ölçtü. 320, 390, 768 ve 1440 CSS px genişliklerinde ve Chrome'un yerleşik %200 yakınlaştırmasında (1440 px pencere, ölçülen 712 CSS px) beş durum uygulandı. Soğuk yükleme, sıcak tekrar, 850 ms gecikmeli dolu yanıt, gecikmeli boş yanıt ve gecikmeli HTTP 503. Sıcak senaryoda JS kaynağının tarayıcı önbelleğinden karşılandığı ayrıca kontrol edildi. Her sürüm için 75 matris ölçümü ve bir ayrı yakınlaştırma deneyi üretildi. CLS, etkileşimsiz yerleşim kaymalarının en yüksek oturum penceresi toplamıdır.

| Yüzey | Önceki sürümde en yüksek | Bu pakette en yüksek |
| --- | ---: | ---: |
| Personel hizmetleri | 0,247212 | 0,006468 |
| Personel saatleri | 0,140333 | 0,006189 |
| Haftalık ajanda | 0,157975 | 0,001433 |

152 ölçümün her biri yatay taşma kontrolünü geçti. Yeni sürümün 76 ölçümünün tamamı 0,10 hedefinin altında kaldı. Görüntüler ve ham Layout Shift kayıtları yerel kanıt paketindedir.

### Chrome %200 — Haftalık araç çubuğu

Çalışan seçenekleri, abonelik erişimi ve ajanda yanıtı sırasıyla 350, 550 ve 850 ms geciktirildi. Önce gün şeridi 580,375 → 576,375 → 534,781 → 383,188 CSS px konumuna geçti. Son geçiş 151,594 px idi ve ajandanın üstündeki yükleme kartının kalkmasıyla çakıştı. Abonelik durum satırının kalkışı ayrıca 41,594 px hareket oluşturdu. Bu pakette şerit dört ölçümde de 383,188 px konumunda kaldı ve CLS 0,072146'dan 0,000000'a indi. İlk denetimdeki %200 CLS 0,157 değeri farklı yükleme koşullarına ait ayrı bir gözlemdir. Yukarıdaki 320 px matris sonucu ile karıştırılmamalıdır.

## Regresyon kapsamı

- Vitest, seçili yedi dosyada 122 test. Typecheck, lint ve build başarılı.
- Test planı personel hizmet atama, personel çalışma saati, günlük ve haftalık randevu sunucu testlerini seçer. Ortak bileşenleri kullanan işletme saatleri ve abonelik bildirimi frontend kapsamındadır.
- İskeletlerde sahte form kontrolü bulunmadığı ve haftalık şeridin yükleme ile hata sırasında DOM'da kaldığı regresyonlarla kontrol edilir.
- Yerel Docker motoruna ve 8080 uygulamasına ulaşılamadı. Tarayıcı ölçümleri sentetik API kullanır. Gerçek veri tabanına bağlı testlerin sonucu PR CI'da takip edilir.
- Chrome sonuçları Safari, gerçek mobil cihaz ve ekran okuyucu kabulünü kapsamaz. Derlemedeki mevcut PostCSS ve paket boyutu uyarıları sürüyor.
