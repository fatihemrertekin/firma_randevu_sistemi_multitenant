# MT11-B — Tenant admission adaleti

Özel staging'de kabul edilen platform havuzu ve çalışan revision korunur. Bu değişikliğin kabulü izole sentetik Kestrel ve PostgreSQL ortamındadır. [MT11-A ölçümü ve staging sözleşmesi](MT11-A.md)

## Admission sırası

1. Süreçte en çok 32 istek platform çözümlemesi, tenant kuyruğu veya global yürütme bekleyebilir. Güvenilir platform rotası, beklenen tenant, endpoint ve credential doğrulanmadan tenant kaynak kaydı açılmaz. 128 benzersiz TenantId sınırı geçerlidir.
2. Her doğrulanmış TenantId için .NET `ConcurrencyLimiter` dört izin ve ilk gelen önce olacak şekilde dört bekleme yeri sağlar. Global yürütme sırası tenant izninden sonra gelir. Bu aşamada platform bağlantısı ve tenant advisory lock açık tutulmaz.
3. Global yürütme izni en çok sekizdir. Bekleme kaydı bu izin alındığında serbest bırakılır. Tenant veya global yürütme sırasına giren istek, tenant DB açılmadan önce yeni platform sorgusuyla rota, yaşam döngüsü, revision ve credential'ı ilk çözümlemeyle karşılaştırır. İki izin de hemen alınırsa ilk platform kanıtı kullanılır. Tenant DB açılışındaki marker, rol, endpoint, şema ve advisory lock sonrası platform kontrolü her istekte uygulanır.
4. İlk çözümleme, yürütme doğrulamaları, worker keşfi ve readiness iki eşzamanlı platform bağlantısı bütçesini paylaşır. Uygulama süreci en çok sekiz tenant ve iki platform bağlantısı kullanır. Platform havuzunun min 0 / max 2 ayarı korunur. Readiness ortak bekleme sınırına, gerçek platform kanıtına ve beş saniye süre sınırına bağlıdır.
5. Kuyruk dolduğunda ek istek mevcut `503` sözleşmesiyle ürün sorgusundan önce reddedilir. HTTP deadline sekiz saniyedir ve istemci iptali ile uygulama kapanışına bağlıdır. Worker keşif ve işlem deadline'ları korunur. İzinler DB bağlantısı ve kilidi kapandıktan sonra serbest kalır.

Yalnız hızlı reddetme, kısa bir yoğunluk dalgasında dört güvenli bekleme yerini de kaldırır. Sınırlı FIFO, önceki dört aktif/dört bekleyen iş yükünü kabul eder. Basit semaphore sıra değişimi platform sorgularına ve süreçte bekleyen işlere üst sınır sağlamaz. Ortak yürütme kapasitesi gerçekten doluyken diğer tenant'lar yine aktif işlerin bitmesini bekler.

## Yerel PostgreSQL ve Kestrel kanıtı

Önceki MT11-A ham dosyası karşılaştırma için kullanıldı. Aynı 140 ms kontrollü tutma süresi, aynı B/C programı, aynı sentetik profil ve platform havuzlu VerifyFull bağlantısı kullanıldı. Her burst seviyesinde B ve C için 60'ar örnek. Her sütundaki oran kendi koşusunun B/C referansına bölünür. Son koşudaki 1.020 burst ve 1.080 sürekli trafik örneğinin tamamı 200. Dış HTTPS ve önceki düşük yük A/B koşuları tekrar edilmedi.

| Senaryo | MT11-A B/C p95 ms | MT11-B B/C p95 ms | MT11-A B/C oranı | MT11-B B/C oranı |
| --- | ---: | ---: | ---: | ---: |
| B/C referansı, A yok | 59,12 / 55,49 | 51,53 / 52,77 | 1 / 1 | 1 / 1 |
| A eşzamanlı 4 | 93,39 / 87,46 | 78,36 / 78,19 | 1,58 / 1,58 | 1,52 / 1,48 |
| A eşzamanlı 6 | 87,48 / 87,29 | 80,05 / 80,01 | 1,48 / 1,57 | 1,55 / 1,52 |
| A eşzamanlı 8 | 418,16 / 418,73 | 111,09 / 110,95 | 7,07 / 7,55 | **2,16 / 2,10** |
| Sürekli trafik, A/D yok | — | 45,08 / 42,24 | — | 1 / 1 |
| Sürekli trafik, A yoğun | — | 106,69 / 103,98 | — | **2,37 / 2,46** |
| Sürekli trafik, A ve D yoğun | — | 91,59 / 89,59 | — | **2,03 / 2,12** |

Sürekli koşuda B ve C'ye 400 ms'de bir aynı istek çifti gönderildi. Yoğun gruplar A'da altı veya A ve D'de dört artı iki istek ekledi. İki kısa kontrol ayrı tutuldu. İlk 140 ms aralıklı denemede referans da hata verdi, sürekli yoğun gruplarda reddedilen istekler vardı. Bu koşunun ham çıktısı korunuyor. Son 400 ms aralık, yüksek hızda kapasite kabulü sağlamaz.

Sekiz A isteğinde dört açık tenant bağlantısı, dört advisory lock, dört kullanılan global izin ve dört tenant bekleyeni vardı. Readiness 200 kaldı. B/C global bekleme p95'i önceki 141,90/141,73 ms'den ölçüm hassasiyetinde 0 ms'ye düştü. Bu noktada B/C p99 158,35/200,89 ms. Sürekli A yükünde B/C tenant bağlantısı açma p95'i 58,16/57,20 ms, B/C referansında 17,30/16,31 ms. Platform kapısında C p95 31,71 ms, Npgsql edinim p95'i 0,86 ms. Npgsql'de iki fiziksel bağlantı ve sıfır pool timeout görüldü. Saf havuz kuyruğunun süre ölçümü yok. Kalan fark platform ve tenant sorgu/açılış aşamalarına yayılıyor. Tek bir CPU veya veritabanı darboğazı belirlenmedi. Tek soğuk B/C çifti yaklaşık 2,24 sn, hemen sonraki sıcak çift 96–99 ms.

Tenant kuyruğunda dokuzuncu istek 4,41 ms, süreçte 32 bekleyen varken ek istek 0,67 ms içinde 503 aldı. İkisi ürün sorgusuna ulaşmadı. İptal bekleme kaydını temizledi. 8.004 ms deadline, bakım, revision ve credential değişikliği sonrası eski istekler tenant DB açmadan veya ürün sorgusu çalıştırmadan reddedildi. Platform kesintisinde readiness ve istek 503, geri gelince ikisi de 200. Worker keşfi tenant kuyruğundan bağımsız ilerledi ve slot açılınca dört sentetik randevunun `Expired` audit kaydı doğrulandı. Kapanışta 8 global, 32 bekleme ve 2 platform izni geri geldi. Router ve tenant oturumu sıfırlandı, geçici Compose kaynakları temizlendi.

Ham sonuçlar `.local/mt11b-admission/confirmation-result.json` ve `.local/mt11b-admission/first-result.json` içinde. Yerel sürücü `.local/mt11b-admission/run.py`, daha önce kullanılan staging imajını yalnız fixture'ı hazırlamak için kullanır. Yeni resolver bu imaj içinde ayrı loopback Kestrel probe'unda çalışan yerel derlemedir.

Release build ve format doğrulaması geçti. Geçici PostgreSQL sürücüsünde Routing 17/17 ve WorkerSafety 1/1 geçti. Routing'deki 20 scope ve çapraz tenant doğrulaması, yeni tenant kuyruğunun fiziksel sınırını aşmayan iki dalgada çalıştı. WorkerSafety, A beklerken B'nin son global izni almasını, readiness 200 ve gerçek bakım/drain zincirini doğruladı. HTTP bakım testinde dört bekleyenin global izni tutmadığı ve fazla isteğin 503 aldığı kontrol ediliyor. Eski kalıcı fixture sürücüsü kapalı olduğu için o xUnit senaryosu yerelde ayrı çalıştırılmadı. Eşdeğer kuyruk, bakım ve iptal doğrulamaları yukarıdaki izole Kestrel koşusunda çalıştı.

**Sonuç**. Ölçülen slot işgali giderildi. Önceki MT11-A referansıyla karşılaştırınca en yoğun burst p95 yaklaşık %73 düştü. Aynı koşunun yüksüz referansına göre 2× adalet eşiği burst 8 ve iki sürekli senaryoda aşıldı. Bu nedenle MT11-B gecikme kabulü açık. Sonraki ölçümde aynı 10 tenant öncesi koşu, platform doğrulama ve tenant bağlantısı açılışı izlenerek kaynak sayaçlarıyla eşlenmeli. Staging dağıtımı ve STG04 ayrı onay bekler.
