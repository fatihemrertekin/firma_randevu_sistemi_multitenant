# Paket 7 — Değişiklik kayıtlarının mobil okunabilirliği

Dar kartlarda modül ve işlem rozeti birlikte sarılıyor. Tarih ve saat ayrı satırda. Aktör ve hedef mevcut “Yapan hesap” ve “İlgili kayıt” etiketleriyle iki sütunda okunuyor. Bir satıra sığmayan metinler kırpılmadan sarılıyor. Değişiklik mevcut CSS container query ile sınırlı.

## Aynı 20 sentetik kayıtla ölçüm

| Genişlik | Önce | Sonra |
| --- | ---: | ---: |
| 320 px | 3.762,875 px | 3.059,063 px |
| 390 px | 3.011,25 px | 2.611,25 px |
| 768 px | 3.939,063 px | 3.939,063 px |
| 1440 px | 1.875,625 px | 1.875,625 px |

390 px’te liste 400 px (%13,3) kısaldı. Masaüstünde sütun başlıkları ve ilk dört kayıt piksel düzeyinde eşleşti. Mobil yardımcı metin ile kart yüzeyi 7,29:1, nötr rozet 6,11:1 ve amber rozet 6,20:1.

[320 px önce/sonra](previews/v2-quality-package-7/320.png) · [390 px önce/sonra](previews/v2-quality-package-7/390.png) · [1440 px önce/sonra](previews/v2-quality-package-7/1440.png)

## Kabul ve açık maddeler

- Chrome 157’de 50 ve Playwright WebKit 26.6’da 20 önce/sonra koşusu geçti. Chrome 320, 390, 768, 1440 px ve gerçek %200 yakınlaştırma. WebKit 320/390 px. Dolu, uzun, gecikmeli, boş ve 503 koşulları. Sentetik GET yanıtları kullanıldı.
- Kronolojik sıra, uzun alanların tam metni, erişilebilirlik ağacındaki aktör/hedef etiketleri, filtreleme, boş sonraki sayfadan geri dönüş, sayfalama sonrası başlık odağı, klavye ile gezinme, görünür odak ve taşma kontrol edildi. Mobil kontrollerde 44 px hedef doğrulandı.
- Chrome’un en yüksek CLS değeri iki derlemede 0,05944. 390 px’te dolu liste 0,05477. %200 yakınlaştırmada dolu liste 0, en yüksek 0,00077. Eş koşullarda artış ölçülmedi. Kullanılan WebKit sürümü LayoutShift ölçümü sunmadı.
- Typecheck, lint, üretim build’i ve 57 frontend testi geçti. Paket 7 yalnız AuditLog CSS’ini değiştiriyor. Mevcut Pagination, API, kronoloji ve yetki mantığı aynı çağrılardan çalışıyor. Impeccable statik taraması bulgu üretmedi. Ponytail incelemesinde yeni bileşen ve bağımlılık gerekmediği doğrulandı.
- Docker ve 8080 erişilemedi. Gerçek yerel API, fiziksel iPhone Safari ve ekran okuyucu kabulü açık. Mevcut PostCSS ve paket boyutu uyarıları sürüyor.
