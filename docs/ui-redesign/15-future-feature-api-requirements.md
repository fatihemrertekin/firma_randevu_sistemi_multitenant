# Firma Randevu V2 — Gelecek özellikler ve olası API gereksinimleri

Tarih: 06.11.2026. **Ayrı konsept/teknik değerlendirme; uygulama,backend veya migration planı başlatmaz.** Kullanıcının GÖREV 2 talebindeki dashboard konsepti ve eksik veri kaynaklarını mevcut UI yenilemesinden ayırır. Gelecek endpoint adları burada kesinleştirilmez;mevcut API sözleşmesine ek varmış gibi yazılmaz.

## 1. Dashboard konsepti — F01

[Konsept taslağı](previews/index.html?screen=F01) mevcut ürünün menü/route'u değildir. Varsayılan açılış davranışı aynı kalır. “Gelir” ve “memnuniyet” kartlarının değerleri çizgidir;grafik alanı veri kaynağı yok açıklamasıdır. Konsept üzerinden gerçek performans/gelir/müşteri sonucu iddia edilmez.

| Alan | Mevcut kaynak ve sınır | Neden ayrı iş / olası gereksinim | Önce karar |
| --- | --- | --- | --- |
| Günlük/haftalık randevu adedi | `GET /api/appointments/week` yedi adet ve seçili günün sayfalı satırları;günlük totalCount var | Adet kavramsal olarak mevcut veriden türeyebilir,ancak tüm durumları mı içerdiği açık etiketlenmeli. Yeni summary API zorunlu değil;tek istek maliyeti ölçülür | İptal/NoShow/Completed dahil mi;“randevu” ile “onaylı randevu” farklı |
| Gelir/tahsilat | Normal AppointmentRow DTO fiyat taşımaz;ayrıntı snapshot bedeli tahsilat değildir. Operatör abonelik defteri bizim firmaya satışımızdır,salon geliri değildir | Salonun müşteri tahsilat modeli/düzeltme/para birimi/vergi kapsamı yoksa doğru gelir grafiği üretilemez;gerekirse ileride ayrı mali domain/okuma projeksiyonu | “Gelir” neyi ölçer;gerçek tahsilat mı,tamamlanan hizmet değeri mi;hangi dönem/para birimi |
| Müşteri memnuniyeti | Rating/anket alanı ve UI API'si tespit edilmedi | Yeni veri toplama amacı,izin/saklama,kötüye kullanım ve örneklem/payıda doğruluğu gerektirir | Anket var mı;nereden toplanır;puanlama ve minimum örneklem |
| Önceki döneme yüzde değişim | Mevcut dashboard karşılaştırma endpoint'i yok | Karşılaştırma penceresi,zaman bölgesi,iptaller,eksik veri ve sıfır payda kuralları gerekir | Aynı gün/hafta/işgünü mü;karşılaştırma ne zaman geçerli |
| Doluluk | Çalışma saatleri,izin/mola/tampon ve uygunluk ayrı kurallardır;calendar kayıt sayısı kapasite değildir | Kullanılabilir dakika ve dolu dakika aynı aralık/personel/kural tanımıyla hesaplanmalı;frontend slotlardan tahmini kapasite yapmaz | Aktif çalışan,kapanış,gün sınırı,tampon ve geçmiş istisna kapsamı |
| Gündem özeti | Mevcut gün listesi/pagination | Önizleme eklenecekse tüm günlük liste gibi sunulmamalı;Yetkili “Tümünü gör” mevcut route'a gider | Kaç kayıt,hangi sıralama ve hangi durumlar |

Olası yeni read API gerekirse:Owner+MFA,sonlu tarih aralığı,sayısal metriklerin açık pay/payda/kapsamı,İstanbul sınırı,asOf,boş/bilinmiyor ayrımı,PII-minimum yanıt,sorgu maliyeti ve performans sınırı tasarlanır. Ortak DB/finans etkisi için kullanıcıya gerekçe/kapsam/tahmini süreli geniş test önerisi sunulmadan yazıma geçilmez. Sırf grafik için tablo/migration eklenmez.

## 2. Tam takvim / drag-and-drop

Mevcut [AppointmentListEndpoints](../../src/Server/Features/Scheduling/AppointmentListEndpoints.cs) `week` yanıtı bütün haftanın olay ayrıntılarını döndürmez. Her günün bütün sayfalarını frontend'de sınırsız paralel toplayıp “tam hafta” çizmek;eksik/sayfa dışı olayları gizleme,snapshot uyumsuzluğu ve istek yükü riski taşır.

Varsayılan V2 çözümü mevcut gün/hafta gündemidir;backend değişikliği gerekmez. Tam saat grid'i ayrıca istenirse:sonlu aralık/personel/olay limiti,taşma/pagination gösterimi,snapshot tutarlılığı ve query maliyeti belirlenir. Mevcut `POST .../:id/move` atomik sürüm/idempotency/çakışma kurallarını koruyabilir;drag gesture yeni route/yetki vermez. Formdan taşıma kalır;klavye/touch/pointercancel/lostcapture ve optimistic rollback belirsizliği ayrı kabul ister. FullCalendar Premium/ücretli kaynak görünümü ücretsiz varsayılmaz;yeni kütüphane bu görevde seçilmez/kurulmaz.

## 3. Müşteri CRM

Bağımsız CRM mevcut route değildir. [PRODUCT](../PRODUCT.md) müşterikartı/geçmiş ve aylık görünümün önceki kararda kapsamdan çıkarıldığını kaydeder;GÖREV 2 yalnız “yeni özellik olarak sınıflandır” talebidir,bu kararı otomatik tersine çeviren geliştirme izni değildir.

Yeniden istenirse önce kişi kimliği ve yanlış birleştirme riskleri,telefon bilmenin geçmiş yetkisi vermemesi,Owner/Staff erişimi,arama/pagination,kayıt silme/saklama/KVKK,export ve audit kapsamı açıklanır. Telefon/isim benzerliğinden otomatik birleştirme yapılmaz. Mevcut public OTP bir kişiye bütün geçmişini açan kimlik değildir;tek randevu tokenı tek randevuyla sınırlı kalır. Böyle bir ürün kararı olmadan yeni müşteri endpoint'i/veri modeli önerisi kesinleştirilmez.

## 4. Diğer referans öğeleri

Sosyal giriş/açık kayıt,şube seçimi,global arama/bildirim merkezi,Pro plan sayacı,avatar/işletme logosu,takvime ekle,landing/fiyatlandırma bu mevcut UI yenilemesinin parçası değildir. Bileşen katalog Search gerçek operatör araması için vardır;diğer sayfalara çalışmayan arama alanı eklemez. Font ölçeğinde Hero/KPI ve grafik tokenlarının tanımlanması bu ürün modüllerinin geliştirmeye alındığı anlamına gelmez.

## 5. Karar ve test kapısı

Her yeni özellik önce amaç/rol/veri kaynağı/gerçek API eksiği/en küçük alternatif/mahremiyet ve maliyet/geri dönüş belgesini alır. Yeni ekran taslağı onaylanır,sonra ayrı kod yetkisi alınır. DB/kimlik/finans veya geniş başlangıç etkisi varsa test önerisi ve açık onay gerekir. Gelecek konseptin belirsizlikleri mevcut50kaydın tasarım/uygulamasını bloke etmez.
