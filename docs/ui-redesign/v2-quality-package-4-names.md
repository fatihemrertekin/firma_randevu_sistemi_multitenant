# V2 kalite paketi 4 — Yönetim randevularında uzun adlar

P2-02 kapsamı haftalık yönetim ajandası ve yeni randevu formudur. Karşılaştırma tabanı Paket 3'ün `4c8f4186be709bee8684463c70e25949b2c90ef7` birleşimidir.

- Haftalık kartın hizmet ve çalışan adları ayrı, sarılabilen metin alanlarında. Mobilde saat, müşteri ve durum üstte. Hizmet ve çalışan adı alt satırda geniş bir alan kullanıyor. Ayrıntılar bağlantısı aynı kartta.
- Yeni randevu formunda seçilen hizmetin adı mevcut native seçim kutusunun altında görünür. Seçim değişince ad güncellenir, seçim temizlenince kalkar. Mobil özet kapalıyken de ad okunur.
- Yeni randevu formunun geçici abonelik durumu, haftalık ajandadaki mevcut ekran okuyucu stiliyle duyurulur. Bu geçici mesaj artık formu kaydırmaz. Salt okunur durum ve hata mesajları görünür.

[390 px mobil önce/sonra](previews/v2-quality-package-4/mobile.png) · [1440 px masaüstü önce/sonra](previews/v2-quality-package-4/desktop.png)

## Kabul

Aynı sentetik API verisiyle çalışan iki React üretim derlemesi, Chrome'da 320, 390, 768 ve 1440 CSS px ile tarayıcı ayarından gerçek %200 yakınlaştırmada karşılaştırıldı. 83 karakterlik hizmet adı, 45 karakterlik çalışan adı, kesintisiz uzun Türkçe kelime ve kısa kayıtlar kullanıldı. 32 tarayıcı koşusunda yatay taşma gözlenmedi. Yeni sürümde adların tamamı görünür, iki haftalık kart alanı ayrı, klavye odağı görünür ve hizmet değiştirme/temizleme doğru. İki yeni frontend regresyonuyla metin yapısı ve seçim güncellemesi doğrulandı.

202 CLS ölçümü soğuk, sıcak, gecikmeli, boş ve 503 durumlarını içerir. En yüksek değerler aşağıdadır.

| Yüzey | Önce | Sonra |
| --- | ---: | ---: |
| Yeni randevu | 0,138202 | 0,076401 |
| Haftalık ajanda | 0,001433 | 0,001448 |
| Personel hizmetleri | 0,006468 | 0,006468 |
| Personel saatleri | 0,006189 | 0,006189 |

Yerelde typecheck, lint, build ve 58 Vitest testi geçti. CI kapsamı haftalık ve günlük yönetim listeleri, uygunluk ve randevu oluşturma PostgreSQL regresyonlarını içerir. Yerel Docker ve 8080 erişilemedi. Gerçek yerel API smoke açık. Bu pakette tarayıcı kabulü Chrome üzerinde yapıldı. Fiziksel cihaz ve ekran okuyucu kabulü açık. PostCSS kaynak konumu ve paket boyutu uyarıları sürüyor.
