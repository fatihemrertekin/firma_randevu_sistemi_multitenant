# V2 kalite paketi 5 — Mobil hizmet ekleme ve boş sayfalama

Paket 5, P2-03 ve P2-07'yi aynı PR'da ayrı kabul ölçütleriyle ele alır. Ortak sayfalama için tek isteğe bağlı yanıt bilgisi yeterli oldu. Çağıranlar mevcut API yanıt durumunu kullanıyor.

## P2-03 · Mobil Yeni hizmet

Hizmetler başlığındaki mevcut, ortak buton stillerini kullanan oluşturma bağlantısı mobilde artı simgesini ve “Yeni hizmet” etiketini birlikte gösterir. 390 px'te başlığın yanında, 320 px'te açıklamanın altındadır. Dokunma hedefi 44 px, masaüstü düzeni ve klavye/rota davranışı mevcut ölçülerini korur. Dar başlık kuralı oluşturma eylemine uygulanır. Hizmet formunun geri bağlantısı ve liste yenileme bağlantısı mevcut görünümlerini korur.

## P2-07 · Boş Pagination

- Doğrulanmış ilk boş sayfa “Kayıt yok” gösterir. Sonraki boş sayfada “Bu sayfada kayıt yok” görünür ve mevcut önceki sayfa işlemi erişilebilir kalır.
- Yükleme veya doğrulanmış sonuç bulunmayan hata sırasında özet, ekran okuyucu ağacında yer almayan nötr bir çizgi kullanır. Sayfanın mevcut durum mesajı ve hata uyarısı erişilebilir kalır.
- Dolu aralık, toplam, aktif sayfa, sayfa boyutu, sunucunun sayfa düzeltmesi ve cursor dolaşımı değişmez. Hata sırasında ekranda kalan eski dolu sonuç, mevcut aralığını göstermeye devam eder.
- Değişiklik Kayıtları, çalışan hesapları, personel listesi ve personel hizmet eşleştirmesi boş sayı ile yanıt yokluğunu ayırt eder. Mevcut Hizmetler, randevular, abonelik ve müşteri rezervasyonu çağıranları ilgili regresyon grubuna dahildir.
- Ortak testler boş ilk sayfa, dolu aralık, boş sonraki sayfadan geri dönüş ve yükleme/hata ayrımını kapsar. Audit filtre regresyonu ile son hizmetin silinmesinden sonraki boş özet ayrıca doğrulanır.

## Tarayıcı ve test kanıtı

320, 390, 768, 1440 CSS px ve Chrome'un tarayıcı ayarından gerçek %200 yakınlaştırması kullanıldı. İki React üretim derlemesi aynı sentetik API yanıtlarıyla karşılaştırıldı. 35 koşuda başlık ve etiket geometrisi, görünür klavye odağı, tıklama ve Enter ile oluşturma rotası, dolu aralık, boş cursor sayfasından dönüş, filtre ve HTTP 503 ayrımı doğrulandı. Yatay taşma görülmedi. Ekran okuyucu uyumu için erişilebilirlik ağacındaki metin ve gizlenen nötr özet kontrol edildi.

[320 px önce/sonra](previews/v2-quality-package-5/320.png) · [390 px önce/sonra](previews/v2-quality-package-5/390.png) · [1440 px önce/sonra](previews/v2-quality-package-5/1440.png)

Yerelde typecheck, lint, build ve 199 Vitest testi geçti. PostgreSQL regresyonları uzak CI kapsamındadır. Yerel Docker ve 8080 erişilemediği için gerçek yerel API smoke açık. Fiziksel cihaz ve gerçek ekran okuyucu kabulü yapılmadı. Mevcut PostCSS ve büyük paket uyarıları sürüyor.

302 CLS ölçümünde soğuk, sıcak, gecikmeli, boş ve hatalı yanıtlar kapsandı.

| Ekran | Önce en yüksek | Sonra en yüksek |
| --- | ---: | ---: |
| Hizmet listesi | 0,023295 | 0,004902 |
| Değişiklik kayıtları | 0,053596 | 0,053497 |
| Haftalık ajanda | 0,001433 | 0,001448 |
| Personel saatleri | 0,006189 | 0,006189 |
| Personel hizmet eşleştirme | 0,006468 | 0,006468 |
| Yeni randevu | 0,076401 | 0,076401 |
