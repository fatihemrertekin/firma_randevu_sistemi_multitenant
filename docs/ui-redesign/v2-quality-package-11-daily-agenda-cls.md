# Kalite Paketi 11 — Günlük ajanda yükleme CLS

Günlük ajandanın çalışan filtresi ilk çizimden itibaren mevcut 224 px genişlik token’ını kullanır. Seçeneklerin uzunluğu araç çubuğunun satırını değiştirmez. 768 px’te filtre için ikinci satır baştan ayrılır. Dar ekrandaki mevcut yerleşim ve haftalık ajanda davranışı korunur.

Günlük ve haftalık listelerde bekleyen abonelik erişimi mevcut ekran okuyucu durumuyla duyurulur. Normal doğrulama sonucu araç çubuğunun konumunu değiştirmez. Gerçek kısıtlama ve hata bildirimleri görünür. Yazma erişimi doğrulanana kadar Yeni randevu kilitli, okuma ve Excel erişimi mevcut koşullarına bağlı.

## Görseller

[320 px](previews/v2-quality-package-11/320.png) · [390 px](previews/v2-quality-package-11/390.png) · [768 px](previews/v2-quality-package-11/768.png) · [1440 px](previews/v2-quality-package-11/1440.png)

İki React üretim derlemesinde aynı sentetik veri. Her panoda bekleyen istekler ve yüklü ekran ayrı gösterilir. Randevular yüklendiğinde dört genişliğin önce ve sonra görüntüleri piksel düzeyinde eşleşti.

## Ölçümler

| Chrome, 768 px | Önce | Sonra |
| --- | ---: | ---: |
| 220 ms ilk koşul | 0,244385 | 0,002012 |
| Çalışan ve abonelik önce, liste sonra | 0,221132 | 0,002012 |
| Liste abonelikten önce | 0,220837 | 0,002012 |
| Filtre genişliği, yükleme → yüklü | 140,48 → 224 px | 224 → 224 px |
| Araç çubuğu yüksekliği, yükleme → yüklü | 52 → 112 px | 112 → 112 px |
| Araç çubuğu üst konumu, yükleme → yüklü | 224,78 → 183,19 px | 183,19 → 183,19 px |

Altı yeni normal 768 px koşusunun her biri 0,002012. Tüm genişliklerde en yüksek normal günlük CLS **0,005593**. Gerçek Chrome %200 yakınlaştırmada (712 CSS px, DPR 2) günlük CLS **0,005468**. Haftalık en yüksek değer **0,001485 → 0,001592**. WebKit LayoutShift verisi sunmadı. WebKit’te aynı geometri kontrolleri geçti.

768 px testlerinde boş liste **0**, liste hatası **0,002012**, görünür salt okunur uyarısı **0,062919** ve görünür abonelik hatası **0,077486** CLS. Görünür uyarılar mevcut yerini korur. Ölçülen yeni Chrome koşularının tümü 0,10 altında.

## Kabul

- 34 Chrome, 30 WebKit tarayıcı koşusu ve 9 klavye/etkileşim akışı. Dört genişlik iki motorda ölçüldü. Chrome’un kendi ayarından %200 ayrıca çalıştırıldı. Yatay taşma görülmedi. Dar ekranda araç çubuğu hedefleri en az 44 px.
- Enter/Space ve görünür odak, önceki gün/hafta, çalışan seçimiyle görünüm geçişi, günlük görünüme dönüş ve Excel diyaloğu doğrulandı. Salt okunur ve HTTP 503 sonucunda Yeni randevu kilidi ve mevcut Excel erişimi doğrulandı.
- Typecheck, lint, build, 94 hedefli frontend testi başarılı. Yeni test, bekleyen abonelik duyurusunun erişilebilir kalmasını ve Yeni randevu kilidinin yalnız olumlu yanıttan sonra açılmasını doğrular.
- Impeccable yerleşim taraması bulgu üretmedi. Görsellerde yerleşim ve mobil hedefler kontrol edildi. Ponytail incelemesinde haftalık görünümdeki mevcut stil ve durum duyurusu kullanıldı. CSS seçicileri ve çağıranlar araç çubuğu kapsamıyla sınırlı.

Gerçek yerel API, fiziksel iPhone Safari ve ekran okuyucu kabulü açık. İşletme saatleri CLS ve operatör arayüzü ayrı iş. Mevcut PostCSS ve paket boyutu uyarıları sürüyor.
