# V2 kalite paketi 3 — Mobil kullanılabilirlik

Karşılaştırma ve PR tabanı, Paket 2'nin `main` birleşim commit'i `8bbcefbe27245848d6c5a500d5f8e67313a5f184`. [Paket 2 CLS analizi](v2-quality-package-2-cls.md) regresyon referansıdır.

## Mobil düzen

| Yüzey | Düzeltme | Chrome geometri kabulü |
| --- | --- | --- |
| Haftalık ajanda (P2-01) | Hafta aralığı iki yön oku ile tek adlandırılmış grupta. Bu hafta aynı gruplamanın yanında. Görünüm, çalışan filtresi, yenileme ve dışa aktarma görünür. | Oklar arasındaki düşey fark 320 px'te 81 → 0 px, 390 px'te 52 → 0 px. Mobil kontrol hedefleri en az 44 px. |
| Müşteri rezervasyonu | Hizmet adı geniş alanda doğal sarılır. Süre ve fiyat ayrı bilgi satırında. Uzun çalışan adları tek sütunda sarılır. Seçim ve odak mevcut radio ve V2 durumlarıyla gösterilir. | 83 karakterlik hizmet adı ve uzun Türkçe çalışan adı, 999.999 TL ve sonraki adım kontrol edildi. |
| Personel saatleri (P2-08) | Etiket, saat ve hata için ortak grid satırları kullanılır. Aynı yapı personel iskeletinde de geçerli. | 320 px'te başlangıç/bitiş arasındaki 22,39 px düşey fark 0 px. Geçersiz aralık mesajı açıldığında iki alan aynı hizada. |

## İşletme ve personel saatleri

Her iki ekran `WeeklyHoursEditor` içindeki aynı yerel `input[type="time"]` kontrolünü kullanır. Önceki saat stili `display: block` yazarak WebKit'in yerel yatay flex kutusunu değiştiriyordu. Ortak kontrol çerçevesi zaten yüksekliği V2 token'ından alıyor ve iç kontrolün blok dolgusu yok. Dikey ortalamayı yerel flex düzeninde geri yükledik. Yatay ortalama yalnızca dar saat formuna uygulanır. Saat seçicisi, etiket, validasyon ve odak çerçevesi mevcut kontrol üzerinden çalışır. Randevu ve rezervasyondaki zaman dilimi düğmeleri bu yerel saat inputunu kullanmaz. [WebKit hata kaydı](https://bugs.webkit.org/show_bug.cgi?id=139848) · [WebKit varsayılan stilleri](https://github.com/WebKit/WebKit/blob/main/Source/WebCore/css/html.css)

Kapsamlı Chrome ve Linux WebKit doğrulaması fiziksel iPhone kabulünden ayrıdır. Windows Playwright WebKit 26.6 bu alanları DOM'da `type=text` olarak açtığı için Windows ölçümü yerel saat kontrolünü kapsamaz. CI'daki WebKit testi 320, 375 ve 390 px genişliklerde gerçek `type=time`, değerin düzenlenmesi, 44 px boyut, açılış/kapanış hizası ve yakın plan görseli için ayrı kanıt üretir.

## Regresyon ölçümleri

Playwright, aynı sentetik API yanıtlarıyla çalışan iki React üretim derlemesini ölçtü. Chrome 320, 360, 375, 390, 768, 1024 ve 1440 CSS px genişlikleri ve tarayıcı ayarından gerçek %200 yakınlaştırmayı kapsadı. 242 CLS koşusunun 121'i Paket 3'e ait. Soğuk, sıcak, gecikmeli dolu/boş ve HTTP 503 durumları dahil. Yatay sayfa taşması görülmedi.

| Yüzey | Paket 2 tekrarında en yüksek CLS | Paket 3 en yüksek CLS |
| --- | ---: | ---: |
| Personel hizmet eşleştirmeleri | 0,006468 | 0,006468 |
| Personel saatleri | 0,006189 | 0,006189 |
| Haftalık ajanda | 0,002644 | 0,002644 |

64 Chrome geometri/akış senaryosu geçti. 320 px'te haftalık yön düğmeleri arasında Tab/Shift+Tab, görünür odak, önceki ve sonraki hafta, çalışan seçimi ve günlük görünüme dönüş kontrol edildi. Rezervasyonda seçili radio üzerinden tarih/saat adımına geçildi. Saatlerde geçersiz aralık akışı, dokunma hedefleri ve alan hizası kontrol edildi.

Seçili yedi frontend dosyasında 160 Vitest testi, typecheck, lint ve build geçti. Sunucu seçimi haftalık/günlük liste, işletme/personel saatleri, hizmet ilişkileri ve kamu rezervasyon API'sini içerir. Yerel Docker motoruna ve 8080'e erişilemediği için yerel gerçek API smoke bekliyor. Tarayıcı görüntüleri yerel üretim derlemeleri ve sentetik API verisi kullanır.
