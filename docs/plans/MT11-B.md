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

## Hedefli gecikme tanısı

Tanı, PR #20'nin `4eed4f964bd9bf3f5b34159aa26fe5dcea845e0c` ürün kodunda çalıştı. Aynı izole Kestrel, dört sentetik tenant veritabanı, TLS VerifyFull, platform min 0/max 2 ve 140 ms kontrollü işlem süresi korundu. Sürekli senaryolar önceki 400 ms gönderim programıyla iki kez ve ters pencere sıralarıyla ölçüldü. Her tablolu senaryoda tenant başına 60 × 2 sağlıklı örnek var. Eski 140 ms gönderim aralığı ayrıca yalnız sağlıklı referansta sınandı. Bu aralık, tüm koşularda sabit olan 140 ms işlem tutma süresinden ayrıdır.

| Senaryo | Önceki B / C p95, ms | Tanı B / C p95, ms | Tanı oranı B / C, aynı koşu referansı |
| --- | ---: | ---: | ---: |
| Burst referansı | 51,53 / 52,77 | 47,78 / 47,62 | 1 / 1 |
| Sekiz eşzamanlı A | 111,09 / 110,95 | 95,35 / 86,18 | 1,996 / 1,810 |
| Sürekli referans | 45,08 / 42,24 | 49,39 / 47,77 | 1 / 1 |
| Sürekli, A yoğun | 106,69 / 103,98 | 183,58 / 163,68 | **3,72 / 3,43** |
| Sürekli, A ve D yoğun | 91,59 / 89,59 | 176,95 / 180,35 | **3,58 / 3,78** |

Burst iki eşlenmiş tekrarda da 2× içinde kaldı. Sürekli senaryoların her iki tekrarı da 2× eşiğini aştı. Ana matrisin 1.200/1.200 sağlıklı isteği 200 döndü. Yoğun A grubunda 720 isteğin yedisi tenant bekleme sınırında 503 aldı. Gecikme hesapları gönderilen tüm istekleri içerir. İlk tarihsel hızlı referanstaki dört 503'ün tamamı `admission.rejected.tenant` olarak sınıflandı. Güncel 140 ms aralıklı referansta 120/120 başarı vardı. Tarihsel 503'lerin hemen öncesindeki kaynak kullanımı o koşuda eşzamanlı kaydedilmemişti.

### Aynı isteğe ait zaman kayıtları

İstek kimliğiyle istemci gönderimi, middleware girişi, ölçüm span'ları ve fiziksel PostgreSQL backend PID'si eşlendi. PostgreSQL 18 bağlantı kurulum günlüklerinden toplam kurulum, fork ve kimlik doğrulama süreleri PID ile bağlandı. .NET TLS ve HTTP kuyruk olayları aynı istek bağlamında toplandı. Cgroup CPU ve PostgreSQL durum örnekleri 250 ms aralıkla ortak zaman çizelgesine yerleştirildi. TLS, PostgreSQL kurulumu ve fiziksel açılış süreleri örtüşebildiğinden yüzdelikler birbirinden çıkarılmadı. [PostgreSQL bağlantı günlüğü](https://www.postgresql.org/docs/18/runtime-config-logging.html) · [.NET runtime sayaçları](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/built-in-metrics-runtime)

- Sürekli A yükünde B/C global yürütme bekleme p95'i ölçüm hassasiyetinde 0 ms, platform kapısı 30,93/43,25 ms ve Npgsql platform edinimi 1,20/1,09 ms. Havuzda en çok iki fiziksel bağlantı, sıfır bekleyen edinim ve sıfır pool timeout görüldü. Burst'te kuyruktan çıkan 240 A isteğinin ek DB öncesi platform doğrulama p95'i 44,73 ms. Bu doğrulamaya giren B/C isteği yoktu.
- Sürekli referansta fiziksel B/C tenant açılışı p95 21,16/20,84 ms ve PostgreSQL kurulum p95 19,07/18,39 ms. Tek yoğun tenant ile açılış 75,47/72,89 ms, PostgreSQL kurulumu 71,29/67,19 ms, TLS 25,48/13,86 ms ve PostgreSQL auth 13,82/13,27 ms oldu. Fork p95'i bu koşuda yaklaşık 1 ms. İstemci gönderim sapması p95'i bütün ana pencerelerde en fazla 4,51 ms. Ölçülen HTTP istemci kuyruğu p95'i 0 ms.
- Örneğin C isteği 1478'in 208,62 ms toplamında 94,16 ms fiziksel açılış, aynı PID için 91,80 ms PostgreSQL kurulumu ve 76,78 ms TLS görüldü. C isteği 2814'te 214,01 ms toplam, 83,49 ms fiziksel açılış, 66,34 ms PostgreSQL auth, 8,99 ms TLS ve 69,89 ms platform kapısı beklemesi vardı. İkinci isteğin fiziksel açılışı PostgreSQL kotasının 4/4 periyotta kesildiği örnek aralığına denk geldi.
- Gecikme tenant marker/rol, migration, advisory lock ve platform sorgularına da yayıldı. Sürekli A yükünde sağlıklı tenant advisory lock aşaması p95'i yaklaşık 42–44 ms iken PostgreSQL örneklerinde bekleyen kilit görülmedi. Bu sayaç 250 ms altındaki beklemeleri dışlamaz. Sağlıklı ürün EF sorgusu p95'i ana pencerelerde en fazla 2,88 ms, tenant bağlantı kapatma p95'i en fazla 0,54 ms idi.

### Kaynak baskısı ve karar

Docker Desktop 16 mantıksal CPU ve 7,71 GiB bellek bildirdi. İzole uygulama cgroup'u 1 CPU/512 MiB, PostgreSQL 1 CPU/768 MiB ile kaldı. İstemci ve Kestrel probe uygulama cgroup'unu paylaşır. Örneklenen en yüksek uygulama belleği yaklaşık 198 MiB. Sağlıklı sürekli referansta PostgreSQL throttle 0/216 ve 1/214 periyot iken tek yoğun tenant'ta 79/240 ve 77/237, iki yoğun tenant'ta 111/237 ve 97/235 periyot oldu. Uygulamada da yoğun pencerelerde throttle görüldü. ThreadPool bekleyen iş sayısının örneklenen tepesi 4, pencere başına GC duraklaması en fazla 104,26 ms. Sıcak sürekli pencerelerde `pg_stat_io` istemci backend okuma/yazma baytları artmadı. `track_io_timing` kapalıydı. Kısa disk veya thread beklemeleri bu örneklerle kesin olarak ayrıştırılamaz. [PostgreSQL istatistik sınırları](https://www.postgresql.org/docs/18/monitoring-stats.html)

Kalan gecikmede en güçlü bulgu, CPU kota baskısıyla eşzamanlı uzayan fiziksel bağlantı kurulumu ve doğrulama sorgularıdır. En yavaş 24 sağlıklı istekte en büyük ölçülen parça senaryoya göre bağlantı açılışı, platform kanıtı veya tenant kanıtı arasında değişti. Markere, migration'a ya da havuz kapısına özgü tek neden saptanmadı. Gözlem açık son sağlıklı pencerede p95 47,24/47,67 ms, ek gözlem kapalı son kontrolde 43,56/44,15 ms idi. Ardışık pencere sırası ve çalışma ortamı gürültüsü kesin ölçüm maliyeti çıkarmaya izin vermez. Bu yerel fixture, Hetzner staging kapasitesi kanıtı değildir.

Bağımsız platform doğrulaması sürekli baskın çıkmadığından sentetik batch deneyi tekrarlanmadı. Tenant havuzu için ayrı bir tasarım, her checkout'ta session reset ve aynı bağlantıda marker/revision doğrulaması, advisory lock'un iade öncesi bırakılması, credential/permit değişiminde eski fiziksel oturumların kapanması, bakım drain'i ve tenant sayısıyla sınırlı toplam bağlantı bütçesini birlikte kanıtlamalıdır. Mevcut tanı bu değişikliği gerekçelendirecek kapasite kanıtı sağlamıyor.

**Kabul açık.** Global slot, kuyruk ve bağlantı sınırları doğrulandı. Readiness, bakım, credential, revision, platform kesintisi ve kurtarma, iptal, 8 sn deadline, uygulama kapanışı ve dört worker expiry kontrolü geçti. Kapanışta 8 global/32 bekleme/2 platform izni geri geldi, tenant ve platform router oturumları sıfırlandı ve fixture temizlendi. Sürekli trafik 2× sınırını aştığı için STG04 kapısı açık kalır. Bir küçük güvenli ürün değişikliği gerekçelendirilemedi.

Ham kanıtlar `.local/mt11b-diagnosis/diagnostic-result.json`, `diagnostic-summary.json`, `postgres-samples.ndjson` ve `postgres-setup-joined.ndjson` içinde. İlk dosyanın SHA-256 değeri `24cd7269c876c50d5c3cd5f637ae70b540492050351c2f3b1089e934fd221667`.

Kullanıcı global slot düzeltmesini ve hedefli tanıyı kısmen kabul etti. Sürekli trafikte 2× eşiği açık. PR #20 birleşme revision'ı `7075353e5ce1a2d1e13bd8223b1cc2fa9a1b2061`, tree `6ec8f704b783ea942b7074b62b145bdaf9c275f2`. `5e02ece` tanı kaydı PR kapsamına girdi. Exact PR ve main CI kontrolleri geçti. [PR #20](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/20) · [Main CI](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/47831805022)

Coolify işi `u1boalp02t0dpwbxsckplwdk` ile aynı revision özel staging'e dağıtıldı. Havuzsuz readiness ve operasyon profili, ardından yeni permit ile yalnız platform havuzu doğrulandı. Üç özel readiness 200, üç yetkisiz HTTPS 403 ve tanıtım HTTPS 200. TLS VerifyFull, tenant rolleri, üç yedek planı, DB/volume kimlikleri, key ring ve dokuz korunan container eşleşti. 1 vCPU / 1.536 MiB cgroup korundu, OOM yok. Önceki imajlar, checkout ve permit geri dönüş için saklandı. [10 tenant ölçümü](STG01.md#mt11-b-sonrası-ilk-10-tenant)

10 tenant dış HTTPS koşusunda 1,50 başarılı istek/sn seviyesinde sağlıklı tenant trafiği sabitken en yüksek p95 oranı 1,177× oldu. Ölçüm pencerelerinde 429, 503 veya timeout görülmedi. Düşük yükte global ve platform admission p95 değerleri 0,002 ms altında kaldı. Bu yük örneği yerel sürekli senaryolardaki 2× ihlalini kapatmaz. Daha yüksek yükte bağlantı kurulumunun ve PostgreSQL CPU kotasının etkisi açık. Ölçüm sonrası logout öncesinde istemci bağlantısı kesildi. Yedi geçici tenant temizlendi ve üç kalıcı tenant için doğrulanmış platform havuzu ile yedekleme görevi korundu. [Kaynaklar, sınırlar ve sonraki karar](STG01.md#mt11-b-sonrası-ilk-10-tenant)

Devam koşusunda sentetik logout ve eski cookie'nin 401 ile reddi doğrulandı. 50 tenant 1,00 RPS erişiminde 50/50 başarılıydı. 1,25 RPS dengeli pencere rezervasyon IP kotasında iki 429 ile durdu. 1,50 RPS ve 2× adalet bu ölçümde açık. [Logout ve 50 tenant kanıtı](STG01.md#50-tenant-düşük-yük-kabulü)
