# MT11-A — Tenant performans ölçümü ve sınırlı platform havuzu

STG05 referansı, VPS içi üç tenant sıcak katalog p95 98 ms ve aynı istemci yolu Windows SSH üzerinden 189 ms idi. Yeni HTTPS bağlantısıyla iki p95 146 ve 450 ms idi. STG05 işletim kararı mevcut 2 vCPU / 4 GB VPS ile devam etmektir. Buradaki ölçüm koşuları yalnız sentetik Linux Compose içindir. Canlı staging, üretim yükü ve 100 tenant kapasitesi ayrı kabul ister.

## Yapılandırma ve güvenlik

- Varsayılan platform ve tenant bağlantıları havuzsuz. `TenantRouting__PerformanceMetrics=true` yalnız uygulama içi .NET `FirmaRandevu.TenantRouting` histogramını açar. Ölçümlerde yalnız sabit `stage` etiketi vardır. OpenTelemetry kolektörü veya açık HTTP metrik ucu kurulmaz. Toplam HTTP, middleware ve uygulama dispose süresini kapsar. EF süreleri sağlayıcının bildirdiği komut süreleridir. Batch proof tek wire işlemi olduğundan marker ve history süreleri ayrı ölçülmez.
- `Staging__PerformanceExperiment` yalnız `Staging__UseTestHosts=true` Linux Staging altında `Batch`, `PlatformPool` veya `Combined` seçebilir. İlk proof ile tenant kilidi sonrası revision ve credential denetimi ayrı kalır. Batch, mevcut repeatable-read içinde yalnız platform marker/rol ve migration history SELECT'lerini birleştirir. Verified/Finalized route sorgusu ikisi de doğrulandıktan sonra çalışır. Tenant ve Operatör bağlantı ayarları değişmez.
- Deney platform pool'u tek `NpgsqlDataSource`, min 0 / max 2, idle 30 sn ve pruning 5 sn kullanır. Varsayılan reset etkin. DB, role, mevcut server endpoint ve kalıcı katalog doğrulamaları her logical edinimde uygulanır. `platform.marker_role` veya `platform.batch_proof` ilk komutla çalışan reset maliyetini de kapsar. Fixture ayrı `Npgsql` fiziksel açılış span'larını yalnız sabit platform/tenant ölçüm isimlerine sınıflandırır.
- Platform parola dosyası, CA veya sabit endpoint yapılandırması değiştiğinde havuz reddedilir ve emekliye ayrılır. Süreç içinde eski dosyayı geri koymak havuzu canlandırmaz. Parola ya da TLS değişiminde önce sentetik işi kapatıp drain edin ve süreci durdurun. Ardından DB/sertifika ve dosyaları değiştirip yeni süreç başlatın. PostgreSQL'de tek başına parola değiştirmek önceden doğrulanmış PostgreSQL backend'lerini iptal etmez. Bu nedenle aktif havuzla DB tarafında sessiz rotasyon desteklenmez.

## Tekrarlama

Onaylı checkout SHA'sından yerel ürün ve operatör test imajlarını mevcut Dockerfile'larla üretin. Yerel Docker Desktop Linux veya CI runner kullanılır. Live VPS Docker socket'i, kalıcı MT veritabanları ve gerçek secret'lar kapsam dışıdır.

```text
python -B tests/Deployment/verify_stg01_compose.py --revision <sha> --app <app-image> --operator <operator-image> --performance-tenants 10 --performance-security
```

Varsayılan karşılaştırma her aday için ayrı 15 sn ısınma ve 60 sn ölçüm içerir. 0,8 gerçek HTTPS GET/sn, sentetik tenantlar arasında eşit katalog yükü, 500 sentetik isim, 3.000 randevu, 5 personel ve 10 hizmet. Windows'tan yönetiliyor olsa da HTTPS istemcisi, proxy, Kestrel ve VerifyFull PostgreSQL yerel Linux konteynerlerinde çalışır. Aynı deneyin Windows internet + SSH karşılığı değildir. A havuzsuz, B batch, C yalnız platform havuzu ve D birleşik aday. Deney üç tenant ile başlar. Kullanıcı onaylı STG04 eşikleri değişmez. Linux operasyon kabulü `--operations --performance-security` seçeneğiyle ayrı koşudur ve mevcut backup/restore, maintenance ve benchmark cleanup senaryolarını çalıştırır.

## Yeniden dağıtım kapısı

Canlı staging önerisi varsayılan havuzsuz mod. Önce ayrı onayla mevcut Compose, proxy ve kota sınırlarıyla aynı image/checkout revision'ı kullanılarak yalnız opt-in metrik gözlemi yapılabilir. Ağ karşılaştırması için aynı endpoint ve hız VPS içi ve yetkili dış istemcide tekrarlanır. Tanıtım sitesi koruma kapıları aynen uygulanır. Ürün instance'ı, tenant DB ve Operatör Identity korunur. Her gerçek değişiklikten önce güncel backup/rollback ve exact-head CI kanıtı gerekir. Hedef VPS veya stage kotasında artış önerilmez. STG04 uçtan uca 20/50 başarılı RPS, mevcut IP ve global hız limitleriyle açık kalır.

### Özel staging için yalnız platform havuzu

`Staging__EnablePlatformPool=true` deney ayarından ayrı bir opt-in. Linux Staging, mevcut gerçek staging hostları, onaylı özel proxy ve `VerifyFull` profili gerekir. `UseTestHosts` ve `PerformanceExperiment` ayarlarıyla birlikte kullanılamaz. Coolify temel Compose varsayılanı kapalıdır. Önce yetkili istemciden TLS/200 ve dış istemciden 403, Traefik file provider allowlist'i, ayrı ingress/DB ağları, rollout ve backup uyumu doğrulanır. Uygulama proxy peer'ini doğrular. Dış allowlist'in işletim kontrolü Coolify ve Traefik katmanındadır.

Yetkili dağıtım işlemi salt okunur `/run/staging-config` bind'ına `platform-pool-permit` adlı özel dosyayı atomik koyar. Dosyada ayrı satırlarda çalışan uygulama revision'ı, güvenilir proxy IP'si ve onaylı PostgreSQL adresi bulunur. Dosya gerçek müşteri bilgisi veya sır taşımaz. Eksik ya da uyumsuz dosyada startup durur. Permit, parola, CA, proxy veya endpoint değişirse çalışan pool emekliye ayrılır. Aynı dosyayı geri koymak eski pool'u canlandırmaz. Yalnız havuz kapsamındaki platform bağlantıları etkilenir.

Karşılaştırma sonunda önce trafiği boşaltın, staging workload'u ve yedek çakışmasını denetleyin. Onaylı havuzsuz yapılandırmada imaj ve operasyon profilini tekrar doğrulayın. Havuz anahtarını ve permit'i ilgili staging kaynağından kaldırın. Kullanılan imaj, tenant verisi, roller ve rollback girdileri korunur. GitHub yeşil kabulü etkinleştirme veya canlı kapasite onayı vermez.

### Gerçek staging kabulü — 7 Aralık 2026

[PR #18](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/18) ile birleşen `1a4bfa5ed345967886f90a25f8542ff7069b31c8`, başarılı otomatik main CI ardından mevcut Coolify staging'e havuzsuz dağıtıldı. Coolify işi `svoueugbmvj5tduoomhnfpmx`. [Main CI](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/47709933154)

A havuzsuz, B yalnız platform havuzu. İki adayda aynı imaj, özel Traefik HTTPS, aynı sentetik veri ve iş yükü kullanıldı. Pencere başına 30 saniye ısınma ve 10 dakika ölçüm, 450 katalog GET + 450 rezervasyon sayfası GET. 3 tenant A-B-B-A, 10 tenant B-A-A-B. Sekiz pencerenin tamamında 1,5 başarılı istek/sn, 0 timeout, 0 HTTP hatası, 0 OOM. Yedi ek fixture koşu kimliğine bağlı ayrı DB'lerdir.

| Tenant | p95 pencere aralığı A / B | Platform fiziksel bağlantı toplamı A / B | Mantıksal platform edinimi A / B | Ortalama cgroup CPU A / B | Tepe RAM A / B |
| --- | --- | ---: | ---: | ---: | ---: |
| 3 | 206,04–209,47 / 178,71–183,85 ms | 3.679 / 42 | 3.679 / 3.680 | %16,01 / %10,10 | 525,9 / 533,1 MiB |
| 10 | 207,41–254,29 / 172,15–195,22 ms | 3.680 / 42 | 3.680 / 3.680 | %16,10 / %10,50 | 810,2 / 822,5 MiB |

Her pencerede 900 fiziksel tenant bağlantısı. Platform edinim p95'i A'da 15,17–17,61 ms, B'de 0,34–0,37 ms. B'nin ölçülen fiziksel platform bağlantı tepe değeri 2. Önceki yaklaşık 2 saniyelik gecikme tekrarlanmadı, en uzun istek 386,34 ms. İstek yüzdelikleri planlanan gönderimden yanıt sonuna kadar ölçüldü ve istemci kuyruk süresini de içerir. Mevcut edinim metriği saf havuz beklemesini ayrı saymaz. Ayrıntılı kabul, ham ölçümler ve yerel güvenlik kanıtı `.local/MT11-A-PLATFORM-HAVUZU-KABUL.md` içinde.

Havuzlu sonuç düşük yükte doğrulandı. 10 tenant havuzsuz A2 penceresinde 250 ms p95 hedefi aşıldı. Deney sonunda staging etkin revision'da havuzsuz moda döndü. Permit ve geçici overlay kaldırıldı. Yedi fixture `Maintenance → Archived → Completed` oldu. Üç korunan tenant, key ring, TLS ve planlı yedek hedefleri eşleşti. Yetkili dış ağ A/B, dengesiz tenant trafiği ve STG04 20/50 RPS kapasite kabulü açık. Platform opt-in sonraki onaylı staging testi için korunur. Tenant pooling, batch ve routing cache kapsam dışı.

### Yetkili dış HTTPS ve tenant adaleti — 7 Aralık 2026

Önceki sekiz ham A/B penceresinin SHA-256 değerleri doğrulandı. Yetkili Windows istemcisi mevcut SSH tüneli üzerinden gerçek Traefik TLS kullandı. Yeni ölçümlerde `1a4bfa5e` üzerinde yalnız platform havuzu min 0/max 2 ile etkinleştirildi. Her dış pencere aynı katalog ve rezervasyon sayfası karışımını kullandı. [PR #18 ve önceki dağıtım](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/18)

| Dış HTTPS | Başarı | p50 | p95 | p99 | Maksimum |
| --- | ---: | ---: | ---: | ---: | ---: |
| 3 tenant, yeniden kullanım | 900/900 | 156,72 ms | 204,52 ms | 222,58 ms | 1.286,86 ms |
| 3 tenant, yeni TLS | 180/180 | 301,00 ms | 327,45 ms | 352,77 ms | 399,37 ms |
| 10 tenant, yeniden kullanım | 900/900 | 141,26 ms | 186,22 ms | 231,21 ms | 600,79 ms |
| 10 tenant, yeni TLS | 180/180 | 285,65 ms | 335,13 ms | 362,48 ms | 396,54 ms |

Her pencere 1,5 başarılı istek/sn. Hata ve timeout sıfır. Yeni TLS p95'i 131,70–136,92 ms, istemci kuyruk p95'i 15,34–15,69 ms. Toplu uygulama p95'i 42,32–44,13 ms. Tünel ve proxy süresi istek bazında bağımsız ölçülemedi. En uzun yeniden kullanım isteğinde TTFB 1.276,66 ms, istemci kuyruğu 10,14 ms ve yeni TLS yok. Sonraki örnekte TLS 871,36 ms. Önceki yaklaşık 2 saniyelik ölçüm gecikmesinin nedeni açık.

| 10 tenant, VPS içi | Başarı | p95 | Sağlıklı tenant başına örnek | En yüksek sağlıklı p95 oranı |
| --- | ---: | ---: | ---: | ---: |
| Dengeli | 900/900 | 46,82 ms | 90 | Referans |
| Bir tenant %80 | 2.700/2.700 | 48,44 ms | 60 | 1,230× |
| Bir tenant %90 | 5.400/5.400 | 46,83 ms | 60 | 1,451× |

Sabit 1,5 istek/sn toplam yükte sağlıklı tenant p95 hedefi ≤2× sağlandı. Bu dağılımda sağlıklı tenant başına istek hızı azalır. Daha yüksek yük ve sağlıklı trafiği sabit tutan senaryo ayrı kabul ister. Admission ve DB süreleri bütün tenant'lar üzerinden toplanır. Platform edinim p95'i 0,35 ms, tenant açılışı 16,17–17,00 ms. Saf havuz kuyruk süresi mevcut ölçümden ayrılamaz. Npgsql 10.0.3 bekleyen istek, timeout, fiziksel açılış ve aktif/boş bağlantı sayaçları sağlar. [Npgsql metrik kaynağı](https://raw.githubusercontent.com/npgsql/npgsql/v10.0.3/src/Npgsql/MetricsReporter.cs)

VPS ortalama CPU %14,94–15,86, staging %10,66–12,05. Staging tepe RAM 1.010,18 MiB, en düşük boş disk 21,64 GiB. OOM ve swap sıfır. Salt okunur pencerelerde ölçülen WAL farkı yok. Router bağlantı toplamı en fazla 2. Tanıtım HTTPS ve yedek görevleri korundu. Gerçek staging worker'ı önceki referanstaki kapalı modda kaldı. Ayrıntılı tenant, kaynak, ham trafik ve güvenlik kanıtı yerel `.local/MT11-A-DIS-AG-VE-ADALET-KABUL.md` raporundadır.

600/dk global, 120/dk IP ve 60/dk rezervasyon API IP limitleri, 20/50 başarılı RPS'nin mevcut HTTP kabulünde doğrulanmasına izin vermez. Backend doygunluk kapasitesi ayrı ölçümdür. STG04 kapasite kabulü açık kalır.

Kısa eşzamanlılık tanısında 7 saniyede bir 10 istek birlikte gönderildi. Her dağılım 180/180 başarılı. Dengeli ilk grupta en uzun istek 2.491,42 ms ve toplu global slot p99'u 2.052,69 ms. Bu pencerede en uzun isteğin TLS süresi 109,67 ms, uygulama pipeline p95'i 2.107,94 ms. %90 yoğun pencerede tenant slot p95'i 91,41 ms. Global slottan sonra tenant slotunu bekleme sırası, bekleyen yoğun isteklerin global slot tutabilmesini açıklıyor. Düzenli yükte sağlıklı tenant hedefi sağlandı ve kısa tanı tenant bazında slot süresini ölçmüyor. İlk grup soğukluğu ve pencere sırası, iki dağılımın toplam p95 farkını doğrudan adalet etkisi olarak yorumlamayı sınırlıyor.

11.520 başarılı istek, dış HTTPS tablosundaki 2.160, düzenli VPS içi tablodaki 9.000 ve kısa eşzamanlılık tanısındaki 360 istekten oluşur. İki tablonun 11.160 ara toplamına kısa tanının 180 dengeli ve 180 yoğun isteği eklenir. Isınma, yarıda kesilen 218 istek ve önceki sekiz A/B penceresi bu toplama dahil edilmedi. Ham serilerdeki sayaçlar ve `.local/mt11a-fair-burst-result.json` bu ayrımı doğrular.

Kapanışta aynı revision havuzsuz. Permit ve geçici opt-in kaldırıldı. Yedi koşu fixture'ı `Maintenance → Archived → Completed` durumunda. Üç kalıcı tenant ve routing revision'ları, DB sınırı, TLS, volume, key ring, güvenlik allowlist'i ve dokuz korunan container doğrulandı. Üç staging adresi özel erişimde 200, dışarıdan 403. 7 Aralık'ta 06.30 TSİ yedeği üç kalıcı tenant için doğrulandı.

Önceki A/B, fiziksel platform bağlantı açılışlarını %98,9 azalttı ve bu koşuda iki bağlantı sınırı korundu. Kullanıcı yalnız platform havuzunun kalıcı özel staging kullanımını ve hedefli admission kabulünü onayladı.

### Özel staging platform havuzu işletimi

- Aynı iş yükünde min 0, max 2, idle 30 sn, pruning 5 sn. Tenant havuzu, batch, routing cache ve dış sağlayıcılar kapalı. Uygulama her edinimde DB marker, rol, revision ve endpoint sınırlarını doğrular. TLS `VerifyFull` ve Npgsql session reset etkin kalır.
- Özel staging opt-in'i uygulama container'ına ve sunucudaki izinli Compose overlay'ine aittir. Uygulama UID'sine ait `0600` permit tam checkout revision'ını, proxy ve DB adresini bağlar. Aynı container restart'ında opt-in ve bind mount korunur. Yeni revision dağıtımında önce havuzsuz readiness ve operasyon profili doğrulanır. Yeni revision için yeniden permit oluşturulup atomik yayımlanır ve opt-in yalnız staging uygulamasına uygulanır. Önceki permit tekrar kullanılmaz.
- Değişiklik ve rollback ortak operasyon kilidiyle ve 06.30 TSİ yedek penceresi dışında yapılır. Değişen uygulama kimliği `operations.json` içine atomik kaydedilir. Günlük backup planı aynı tenant, platform ve Operatör Identity hedeflerini doğrulamalıdır. Timer ve saklama politikası korunur.
- Ayrı onaylı credential rotasyonunda önce drain ve havuzsuz moda dönüş uygulanır. DB rolü ile güvenilir dosya birlikte uzlaştırılır, yeni süreçte rol, endpoint, TLS ve migration geçmişi doğrulanır. Havuzun yeniden etkinleşmesi güncel girdilere bağlı permit ve kontrollü readiness sonrasındadır. Başarısızlıkta opt-in ve permit kaldırılır, yalnız staging uygulaması son doğrulanmış havuzsuz yapılandırmayla yeniden oluşturulur.

Uygulama doğrulaması `1a4bfa5ed345967886f90a25f8542ff7069b31c8` revision'ı ve `42566bec3007075385dfe35ecbeac32fffe4ee1e` tree'sinde geçti. Yalnız uygulama container'ı mevcut Compose overlay'i ile yeniden oluşturuldu ve aynı kimlikle restart edildi. Üç özel readiness ve katalog isteği 200, bilinmeyen slug 404, üç yetkisiz dış HTTPS isteği 403, tanıtım HTTPS 200. PostgreSQL TLS ve üç runtime rolünün DB sınırları doğrulandı. Üç tenant ve Operatör Identity parmak izleri, routing, volume, key ring, ağ ve dokuz korunan container eşleşti. 1 vCPU / 1.536 MiB cgroup korundu, son kontrolde yaklaşık 809 MiB ve OOM 0. Yedek planı üç tenant için geçti, 7 Aralık 06.30 TSİ yedeği doğrulanmış, timer etkin ve sonraki çalışma 8 Aralık 06.30 TSİ. Coolify otomatik ve preview deploy kapalı. Önceki A/B ve dış HTTPS serileri tekrar çalıştırılmadı. Staging yalnız platform havuzu açık bırakıldı.

### Hedefli admission kabulü

Üç geçici tenant, Linux Compose, loopback Kestrel ve gerçek PostgreSQL VerifyFull kullanıldı. Sentetik probe gerçek `TenantResolver` ve doğrulanmış DB bağlamıyla işletme profilini okudu. Her yoğunluk seviyesi için 30 turda B ve C'nin istekleri aynı zamanlamayla gönderildi. A'nın ilk dört isteği DB okumasından sonra 140 ms'lik kontrollü pencere boyunca açık tutuldu. A'ya 0, 4, 6 ve 8 eşzamanlı istek verildi. Özel loopback yüzeyi Traefik ve gerçek ingress hız limitini içermiyor. Üretim benzeri iş yükü veya kapasite ölçülmedi.

| A istekleri | Tenant | Başarı | p50 / p95 / p99 / maks. ms | Global / tenant slot p95 ms |
| ---: | --- | ---: | --- | --- |
| 0 | B | 60/60 | 29,22 / 59,12 / 113,95 / 113,95 | 0,00 / 0,00 |
| 0 | C | 60/60 | 28,97 / 55,49 / 113,61 / 113,61 | 0,00 / 0,00 |
| 4 | A | 120/120 | 188,22 / 263,90 / 285,54 / 285,79 | 0,00 / 0,00 |
| 4 | B | 60/60 | 35,43 / 93,39 / 136,93 / 136,93 | 0,00 / 0,00 |
| 4 | C | 60/60 | 35,64 / 87,46 / 131,47 / 131,47 | 0,00 / 0,00 |
| 6 | A | 180/180 | 229,71 / 319,43 / 399,86 / 400,43 | 0,00 / 212,88 |
| 6 | B | 60/60 | 38,23 / 87,48 / 237,58 / 237,58 | 19,71 / 0,00 |
| 6 | C | 60/60 | 39,24 / 87,29 / 235,94 / 235,94 | 19,73 / 0,00 |
| 8 | A | 240/240 | 311,62 / 487,07 / 614,71 / 694,82 | 0,00 / 243,21 |
| 8 | B | 60/60 | 275,37 / 418,16 / 501,59 / 501,59 | 141,90 / 0,00 |
| 8 | C | 60/60 | 277,11 / 418,73 / 492,98 / 492,98 | 141,73 / 0,00 |

Yoğunluk turlarındaki 1.020 istekte 429, 503 ve istemci timeout'u sıfır. İlk soğuk B/C 2.710,28/2.705,43 ms ve hemen sonraki sıcak çift 143,91/142,86 ms sürdü. Bu tek soğuk/sıcak başlangıç çifti yüzdelik kabulü için yeterli örnek sağlamaz. İlk çiftte global slot beklemesi 0–0,07 ms, toplu platform edinimi 208,65–234,03 ms. Soğukluk maliyeti daha ayrıntılı katman ölçümü gerektirir.

Dört ve altı yoğun istekte sağlıklı p95 ≤2× hedefi sağlandı. Sekiz yoğun istekte sekiz global slotun dördünü doğrulanmış A hedefinin tenant semaforunda bekleyen istekler tuttu. Readiness 503 dönerken platform havuzundaki iki bağlantı boştaydı. B p95 7,07×, C p95 7,55× ile hedefi aştı. Serbest bırakma sonrasında platform ediniminde de ikinci kuyruk oluştu. B/C platform edinim p95'i referansta 1,31/1,30 ms, sekiz yoğun istekte 71,95/81,82 ms. Npgsql aynı anda en fazla iki kullanılan fiziksel platform bağlantısı, altı bekleyen edinim ve sıfır pool timeout kaydetti. Bekleyen sayaç kapanışta sıfırdı. `platform.acquire` saf havuz beklemesini ayrı ölçmez. [Npgsql metrik kaynağı](https://raw.githubusercontent.com/npgsql/npgsql/v10.0.3/src/Npgsql/MetricsReporter.cs)

Ayrı kontrol B isteğini global kuyrukta iptal etti. Doygunlukta ikinci B isteği yaklaşık 8.000 ms'lik sunucu bütçesi sonunda 503 aldı. İkisinde de ürün sorgusu başlamadı. Worker keşfi dolu global slotu bekledi. Ayrı sentetik doğrulamada slotlar açılınca üç tenant'ın üç süresi dolmuş randevusu iptal edildi ve üç `Expired` audit kaydı doğrulandı. Worker hata sayısı 0. Sekiz global slot geri geldi, readiness ve sonraki B isteği 200, süreçler durunca router oturumu 0. İki koşunun da Compose kaynakları temizlendi. Ham kayıtlar `.local/mt11a-admission/result.json` ve `.local/mt11a-admission/worker-result.json`.

Öneri, platform havuzunu özel staging'de korumak ve geniş STG04 kabulünden önce admission adaleti için dar bir tasarım doğrulamaktır. İlk seçenek, kapasitesi sınırlı platform çözümlemesi sonrası doğrulanmış TenantId için kısa ve sınırlı bir admission kuyruğu, sonra global yürütme slotu. Bekledikten sonra routing revision, credential fence ve bakım durumunu yeniden doğrulayın. Aktif DB bağlantısında aynı rol/endpoint, şema ve advisory-lock güvenceleri sürmelidir. Global bekleyen sayısını ayrı sınırlayın, readiness ve worker rezervini ölçün. Hızlı doygunluk reddi daha küçük bir alternatif sağlar, fakat tenant hata sözleşmesini ve yeniden deneme yükünü değiştirir. Semaphore sırasını tek başına değiştirmek platform sorgularını ve doğrulanmamış tenant girişini yeterince sınırlamaz. Her aday aynı sabit B/C yükünde ≤2×, iptal ve zaman aşımı temizliği, worker keşfi, bakım drain'i ve fail-closed testlerini geçmelidir. Admission algoritması bu teslimde değişmedi.
