# MT04A-P — Performans ve kapasite PoC

## Sonuç

İlk disk ön kontrolü **Kaldı**. Depo ve etkin Docker/WSL veri diski aynı C: birimindeydi ve %18,87 boş alan %20 tabanının altındaydı. Kullanıcı yer açtıktan sonra C: %23,13, D: %63,75 boş ölçüldü. 5 GB payı da içeren disk ön kontrolü **Geçti** ve iki tenant referansı başlatıldı.

VPS kapasite kararı için seçilen kaynak profiline eşdeğer, ayrıca onaylanmış izole staging ölçümü gerekir. Yerel ölçümler aşağıdaki sentetik süreç ve açık kaynak limitleriyle değerlendirilir.

Onaylı taban commit `24e127df585dc483bc2bafdbf0080c9a2979250d`, tree `f07838694b37e29bf4ef5ef664d72ba27edc7080`. Kaynak repo main `89ecbd660f7b54dd165b3bae4af55d21525435fc`. GitHub Actions kapalı, çalışma sayısı 0.

## Ölçülen başlangıç durumu

Disk birimleri GB = 10⁹ bayt ve GiB = 2³⁰ bayt olarak verildi.

| Kaynak | Salt okunur ölçüm | Değerlendirme |
|---|---|---|
| Windows C: | 96,41 GB boş / 510,96 GB toplam, **%18,87** | %20 tabanı için yaklaşık 5,79 GB eksik. 5 GB test payıyla birlikte yaklaşık **10,79 GB** eksik. |
| Windows D: | 75,03 GB boş / 500,11 GB toplam, **%15,00** | Windows verileri için ikinci gözlem. Benchmark deposu ile Docker VHDX bu birimde değil. |
| Docker VHDX | 38,69 GB dosya boyutu, Windows C: üzerinde | PostgreSQL dosya sisteminin sanal boş alanı Windows'taki fiziksel bütçeden ayrı. |
| MT PostgreSQL Linux dosya sistemi | 992,86 GB kullanılabilir / 1.081,10 GB toplam, **%91,84** | C: eşiğini karşılamaz. Silinen DB sonrasında VHDX'in otomatik küçüleceği varsayılmamalı. |
| Windows 11 host | 8 fiziksel çekirdek / 16 mantıksal işlemci. 15,91 GiB görünür RAM, 3,12 GiB boş RAM | Anlık görüntü. Yaklaşık %80,4 kullanım yalnız bu örneği temsil ediyor. |
| Docker Desktop / WSL2 | 16 mantıksal işlemci, 7,709 GiB Docker bellek bütçesi, Engine 29.9.3 | Sürekli kullanım ölçülmedi. |
| MT container örneği | PostgreSQL 76,3 MiB ve %19,39 CPU, işletme uygulaması 119,6 MiB ve %12,32, operatör 113 MiB ve %0,31, operatör Identity DB 31,31 MiB ve %1,05 | Tek `docker stats` örneği. CPU yüzdesinde %100 bir mantıksal çekirdeğe karşılık gelir. Toplam Docker CPU payı için bu makinede 16'ya bölünür. Bellek satırında görünen 7,709 GiB ortak VM bütçesidir. |
| Sürümler | .NET SDK 10.0.401, .NET/ASP.NET Core runtime 10.0.12, kilitli EF Core 10.0.12, Npgsql ve EF sağlayıcısı 10.0.3, PostgreSQL 18.6 | Yerel runtime, paket kilidi ve MT DB sorgusuyla doğrulandı. |
| Kalıcı MT Docker | 4 container, 2 ağ, 4 volume. PostgreSQL imajı `18.6-trixie`, uygulama `:local`, operatör `:local` ve önceki rollback etiketleri mevcut | Kullanılan kaynaklar yerel MT Compose projelerine ait. |
| PostgreSQL | `max_connections=100`, `superuser_reserved_connections=3`, `reserved_connections=0`. Bir aktif sorgu (gözlem bağlantısı), bir idle istemci, sekiz arka plan kaydı | PoC için örnek işletim bütçesi 12 bağlantı ayrımı ve en fazla 88 benchmark bağlantısı. 12'nin 3'ü süper kullanıcı acil rezervi. Kalan 9, işletim ve ölçüm payı olarak planlanmıştır. PostgreSQL ayarları değiştirilmedi. |
| Veri ve WAL | İşletme DB 11,46 MB, platform 8,21 MB, A ve B ayrı ayrı 11,08 MB. WAL dizini 33,55 MB, `max_wal_size=1.024 MB`, autovacuum açık | Disk kalibrasyonu için başlangıç. 100 adet benzer asgari DB yaklaşık 1,11 GB mantıksal veri eder. Randevu, indeks, WAL, DB kopyası, dump ve VHDX büyümesi bu tahmine dahil değildir. |
| Readiness | `127.0.0.1:9080` ve `:9092` HTTP 200 | `9080` mevcut single-tenant modunda korunuyor. Operatör Identity ayrı container ve DB'de. |

MT04A kaynak incelemesi `TenantResolver`, `TenantRequest`, `TenantDatabaseVerification`, `TenantRoutingSettings`, `TenantRoutingHost`, `TenantRoute`, güvenlik testleri, yerel tenant kurulumu ve grant paketini kapsadı. Mevcut resolver önce genel slotu (8), sonra tenant slotunu (4) alıyor. Her tenant isteği platforma bağlanıyor, kalıcı marker/rol ve migration geçmişini doğruluyor ve routing görünümünü okuyor. Tenant bağlantısında aynı tür doğrulamalar gerçek iş sorgusundan önce yeniden yapılıyor. Request sonunda scope ve bağlantı kapanıyor. Pool ve routing cache kapalı. Bir yoğun tenant'ın slot bekleyen istekleri bu sırayla genel slotu elinde tutabilir. Bu mekanizma kaynak kodundan doğrulandı, gecikme etkisi ölçülmedi.

## Ölçümden önce sabitlenen plan

| Kabul ölçütü | Eşik | Durum |
|---|---|---|
| Normal trafik, warm-up hariç | 100 kayıtlı tenant, 20 istek/sn, en az 10 dk | Ölçülemedi |
| Normal gecikme ve beklenmeyen hata | p95 ≤250 ms, p99 ≤500 ms, hata ≤%0,1 | Ölçülemedi |
| Yoğun trafik, warm-up hariç | 50 istek/sn, en az 2 dk | Ölçülemedi |
| Yoğun gecikme ve beklenmeyen hata | p95 ≤750 ms, hata ≤%1 | Ölçülemedi |
| Noisy-neighbor | Sağlıklı tenant p95 ≤ kendi normal referansının 2 katı | Ölçülemedi |
| Sürekli kaynak kullanımı | RAM ≤%75, CPU ≤%70 | Ölçülemedi |
| Depolama | Disk doluluk ≤%80, ek tüketim ≤5.000.000.000 bayt | Başlangıç **Kaldı** (%81,13 dolu). Kullanıcı temizliği sonrası ön kontrol **Geçti** (%76,87 dolu). |
| Tek tenant provisioning | ≤60 sn, toplu geçmiş veri üretimi hariç | Ölçülemedi |
| 100 DB'de küçük migration | ≤15 dk | Ölçülemedi |
| Güvenlik ve temiz kapanış | Çapraz veri erişimi, yanlış hedefte iş sorgusu/yazma, doğrulanmamış bağlantı, `AppDatabase` fallback'i ve bağlantı sızıntısı: her biri 0 | Ölçülemedi. PR #3 yerel güvenlik kanıtı önceki aşamaya ait. |

**Koşu sırası.** 2 tenant ile onaylı MT04A referansı → 10 tenant ile aday elemesi → 50 tenant ile ölçek → 100 tenant ile ana kabul. 200 yalnız 100 kabulünden sonra ve kalan bütçe yeterliyse. Her aşamada kayıtlı, en az bir istek alan ve eşzamanlı işlenen tenant sayılarını ayrı say. İlk 30 saniyeyi warm-up say. Soğuk bağlantıyı ayrı örnekle. Boşta kalma testinde 90 saniye izleyerek fiziksel bağlantıların düşüşünü ölç.

**Veri ve trafik.** A/B referans fixture'ı üzerinde yazmasız ilk referans al. Gerçekçi veri ve yazma ölçümünü yalnız koşuya özel DB'lerde yap. Tenant başına hedef 5 personel, 10 hizmet, 500 sentetik kişi ve 3.000 geçmiş/gelecek randevudur. Mevcut modelde randevu müşteri adı ve telefonunu snapshot olarak tutar. Kişiler için ek tablo oluşturma. Randevu, personel ve servis eşleştirmesi, çalışma saatleri, rezervasyon politikası ve audit satırları mevcut constraint ve trigger'lardan geçmeli. Kişi ve iletişim verilerini sentetik üret. Dış teslim yolları kapalı kalmalı. 10 tenant aşamasında fiziksel disk, DB ve WAL farkını ölçüp 50/100 artışından önce bütçeyi yeniden hesapla.

**İş yükü.** Yönlendirme + profil %20, hizmet %15, personel %15, günlük randevu %20, haftalık randevu %10, uygunluk %15, kontrollü yazma %5. A/B kaydı salt okunur kaldığı için referansta yazma dilimi profil okuması ile değiştirilir ve bu fark raporlanır. Seed `20261127`. Önce eşit dağılım, ardından tekrarlanabilir rastgele dağılım, küçük aktif küme ve hızlı değişen aktif küme. Noisy-neighbor koşusunda sağlıklı tenant'ların normal trafik oranı korunarak tek tenant'a ek 30 istek/sn uygulanır. Planlanan varıştan ölçülen gecikme, gönderim öncesi kuyruk ve hata sürelerini içerir. Hedeflenen, gönderilen, tamamlanan, düşürülen ve timeout olan istekler ayrı sayılır.

**Toplama.** TestServer ilk referans için mevcut sentetik host sınırını kullanır ve gerçek ağ/Kestrel maliyetini içermez. Geçici Kestrel ölçümünde yalnız loopback ve sentetik endpoint kullan. Her 5 saniyede Windows, WSL/Docker VM ve MT PostgreSQL ölçülerini ayrı kaydet. Sürekli CPU/RAM için warm-up sonrasındaki 60 saniyelik hareketli ortalamaların en yükseğini, tepe için örnek maksimumunu raporla. Windows CPU tüm mantıksal çekirdeklere, Docker CPU VM çekirdeklerine ve container RAM açık limit varsa o limite göre ifade edilmeli. Platform bağlantı, marker/rol, geçmiş ve routing sorgusu ile tenant bağlantı, kimlik/rol, geçmiş ve gerçek iş sorgusu ayrı zamanlanır. Kuyruk ve yalnız havuzdan bağlantı bekleme sürelerini ayır. `pg_stat_activity`, `pg_stat_database`, `pg_stat_user_tables`, `pg_stat_wal` ve dosya sistemi örneklerindeki başlangıç/son farklarını kullan. NpgsqlBatch yalnız doğrulama gidiş-gelişleri ölçümde anlamlı maliyetse denenir. Güvenlik değişmeden kalır.

**Pool adayları.** Referans kapalı. A, min 0 / max 2 / idle 30 sn. B, min 0 / max 4 / idle 60 sn. İki adayda pruning 10 sn, varsayılan session reset etkin. Platform havuzu tenant havuzlarından bağımsız ölçülür. Bir tenant'ta teorik sınır A için 2, B için 4. 100 tenant'ta her pool dolu kalabilse teorik üst sınır platform hariç 200/400 olur. Bu değerler PostgreSQL'deki toplam 100 bağlantının üstünde ve ölçülmüş kullanım sayıları değildir. Sekiz aktif slot boşta bekleyen bağlantıları sınırlandırmaz. Küme kapısı ve bağlantı bütçesini ihlal eden aday 50/100 tenant'a taşınmaz. Mantıksal her açılışta güvenlik kanıtı, pool dönüşünde session reset, revision/credential değişiminde eski pool'un devreden çıkması ve iptalden sonra fiziksel bağlantı temizliği doğrulanır. [Npgsql pooling parametreleri](https://www.npgsql.org/doc/connection-string-parameters.html#pooling) · [PostgreSQL bağlantı rezervleri](https://www.postgresql.org/docs/18/runtime-config-connection.html#RUNTIME-CONFIG-CONNECTION-SETTINGS)

**Operasyon.** Koşu kimliği ve kalıcı DB marker'ı eşleşen geçici DB/rol/routing kaydı kullan. Yeni DB, `PUBLIC` erişimi kapatılmadan bağlantı kabul etmemeli. 43 mevcut migration, marker, özel izinler, başlangıç verisi ve routing aktivasyonunu provisioning süresine dahil et. Toplu veri üretimini ayrı zamanla. Geçici DB'lerde ayrı adlandırılmış küçük eklemeli DDL'yi 10/50/100 hedefte sıralı ve en fazla 4 paralel çalıştır. Lock timeout, yarım kalan hedef ve güvenli tekrar kayıtlarını tut. Önce doğrulanmış minimum yedek ve restore provası uygula. `pg_dump -Fc` ve `pg_restore --exit-on-error` yalnız geçici DB çiftinde çalışır. Hedef routing dışında kalır. Satır/şema sayısı, kalıcı marker ve ACL'leri doğrula. Rol tanımları, erişim sırları ve Data Protection anahtarları DB dump dışında planlanır. [PostgreSQL pg_dump](https://www.postgresql.org/docs/18/app-pgdump.html)

## Referans ve tek tenant operasyonu

Temel karşılaştırma MT04A'nın iki geçerli fixture'ını salt okunur olarak kullandı. Bu fixture'lar gerçekçi 3.000 randevuluk test verisiyle doldurulmadı. Araç ASP.NET Core TestServer ve gerçek yerel PostgreSQL ile çalıştı.

| Pencere | Kayıtlı / erişilen / aynı anda aktif | Hedef / gönderilen / HTTP yanıtı | p50 / p95 / p99 | Beklenmeyen sonuç |
|---|---|---|---|---|
| Soğuk, 2 örnek | 2 / 2 / 2 | 2 / 2 / 2 | 2.796,6 / 3.296,8 / 3.296,8 ms | 0 |
| Normal, 10 dk | 2 / 2 / 2 | 12.000 / 12.000 / 12.000 | 40,91 / 60,90 / 74,99 ms | 1 HTTP 503 (%0,0083), 0 timeout, 0 düşürme |
| Yoğun, 2 dk | 2 / 2 / 2 | 6.000 / 6.000 / 6.000 | 49,27 / 113,53 / 201,81 ms | 0 hata, timeout ve düşürme |

İki tenant için referans gecikme/hata hedefleri **Geçti**. Normal koşudaki tek 503 nedeni ayrıca sınıflandırılamadı. Soğuk pencere iki örnekle ilk açılış maliyetini gösterir ve warm-up hariç gecikme eşikleriyle değerlendirilmez.

| Kaynak | Normal | Yoğun |
|---|---:|---:|
| Windows CPU, en yüksek yaklaşık 60 sn ortalaması / tek örnek tepe | %26 / %57 | %61,2 / %95 |
| Windows RAM, en yüksek yaklaşık 60 sn ortalaması / tek örnek tepe | **%87,4 / %89,3** | **%82,8 / %86,8** |
| Docker/WSL VM CPU, gözlem penceresi ortalaması | %6,6 | %17,4 |
| Docker/WSL VM RAM, ortalama / tepe | %19,4 / %20,5 | %18,4 / %18,6 |
| PostgreSQL container CPU, bir mantıksal çekirdek %100 | %43,2 ortalama / %77,9 tepe | %153,9 ortalama / %280,5 tepe |
| TestServer ve yük üreticisi ortak süreç RAM'i, tepe | 142 MiB | 143 MiB |
| Örneklenmiş fiziksel PG bağlantısı, açık / aktif / idle maksimum | 1 / 1 / 1 | 5 / 3 / 2 |

Windows sürekli CPU **Geçti**, Windows sürekli RAM **Kaldı**. Docker VM RAM'i kendi 7,709 GiB bütçesinde %75'in altında kaldı. PostgreSQL'in yoğun pencerede ortalama %153,9 değeri 16 mantıksal VM işlemcisinin yaklaşık %9,6'sıdır. Yaklaşık beş saniyelik bağlantı örneklemesi anlık tepeyi kaçırabilir. Örneklenen normal pencerede 11.627 platform ve 11.625 tenant fiziksel oturumu açıldı. Bu sayaç farkları pencerenin tamamındaki istek sayısından düşük. Normal/yoğun pencerede yaklaşık 32,0/14,2 milyon PostgreSQL shared-buffer hit ve 0 blok okuma gözlendi. WAL sayaç farkı normalde +50 bayt ve yoğunda 0'dı. Salt okunur referans, yazmalı üretim WAL'ını temsil etmez.

Tek geçici tenant 5 personel, 10 hizmet, 50 personel-hizmet eşleştirmesi, 35 personel çalışma günü, 500 sentetik kişi, 3.000 randevu, 3.000 zaman bloğu ve 3.000 audit satırıyla **14.620.351 bayt** ölçüldü. 43 migration ve yönlendirme doğrulamasıyla provisioning **2,976 sn** (DB/roller 0,924, EF/grant 0,993, aktivasyon ve kanıt 1,059). Veri üretimi ayrıca **2,046 sn**. Tek tenant ≤60 sn koşulu **Geçti**, ilk örnek yaklaşımın dağılımını temsil etmez.

`pg_dump -Fc` **0,497 sn**, sıkıştırılmış arşiv **741.732 bayt**, hedefe restore **0,776 sn**. Satır sayıları ve üç randevu/audit veri özeti eşleşti. Restore hedefinde ayrı kalıcı marker doğrulandı. Runtime ve platform router rolleri restore hedefine bağlanamadı. Restore hedefi routing'e açılmadı. Bir DB'de küçük eklemeli DDL **0,293 sn**, idempotent tekrar **0,286 sn**. Bu iki süre 100 DB migration kabulü yerine geçmez. DB'ler, üç rol, geçici platform kaydı ve yedek temizlendi.

### Ön kontrolü tekrar çalıştırma

Mevcut Windows PowerShell 7.4+, Docker Desktop Linux ve kurulu MT Compose ortamında:

```powershell
pwsh -NoProfile -File ./deploy/Test-Mt04aPerformanceBudget.ps1
$LASTEXITCODE
pwsh -NoProfile -File ./deploy/Test-Mt04aPerformanceBudget.ps1 -ExpectedGrowthBytes 0
$LASTEXITCODE
```

Çıktı bayt cinsinden sürücü ve MT Linux dosya sistemi bütçesini verir. `0` geçer, `2` disk bütçesi yetersizdir. İlk komut tüm 5 GB payı, ikinci komut yalnız mevcut %20 tabanını denetler. Ölçüm kaynak tüketen her kademeden önce tekrar yapılır.

```powershell
dotnet build tests/Server.Tests/Server.Tests.csproj --no-restore -c Release
pwsh -NoProfile -File ./deploy/Invoke-Mt04aPerformanceBaseline.ps1
pwsh -NoProfile -File ./deploy/Invoke-Mt04aPerformanceBaseline.ps1 -NoisyNeighbor
pwsh -NoProfile -File ./deploy/Invoke-Mt04aPerformanceOperations.ps1
pwsh -NoProfile -File ./deploy/Invoke-Mt04aPerformanceScale.ps1 -TenantCount 10
```

Koşular tek tek başlatılır. Ölçek runner'ında `50` ve `100` yalnız önceki kademenin güvenlik, disk ve kaynak sonucu incelendikten sonra kullanılır. Normal A/B fixture'ları salt okunur. Operasyon ve ölçek komutları yalnız benzersiz koşu kimliği taşıyan geçici hedefe yazabilir. Her yük adımında xUnit seçimi ve benzersiz çıktı dosyaları kullanılır. Tarayıcı, Kestrel ve gerçek ingress yükü ölçülmez. Ölçek kalibrasyonu 10'da 60 sn normal ve 45 sn yoğun, 50'de 120 sn normal ve 120 sn yoğundur. 100'de ana 10 dk + 2 dk eşiği uygulanır. Pool'lu koşular sondaki 90 sn boşta pencereyi de ölçer.

Ham örnekler ve geçici manifest Git dışındaki `.local/mt/mt04a-p` içinde. Standart temizlik `finally` üzerinden çalışır. Yarıda kesilirse konsoldaki manifest kimliğiyle `Invoke-Mt04aPerformanceScale.ps1 -RecoverManifest <kimlik>`, tek operasyon için `Invoke-Mt04aPerformanceOperations.ps1 -RunId <kimlik> -CleanOnly` kullanılır. Temizlik doğrulanmış DB sahipliği, koşu damgası ve DB marker'ı ile sınırlıdır.

Kullanıcının Windows RAM'ini daha geniş kullanma onayından sonra ölçek koşuları `-UseAvailableHostRam` ile çalıştırılabilir. %75 rapor kabul eşiği olarak kalır. Bu seçenek eşiğin aşılmasını başarı olarak sınıflandırmaz. Disk, PostgreSQL bağlantı ve sürekli CPU durdurma kontrolleri çalışmaya devam eder. Olağan runner işlemleri dışında bellek boşaltma veya başka süreçleri kapatma yapılmaz.

## Karar sınırları

Yerel 16 mantıksal işlemcili ölçüm, gerçek VPS kapasitesine çevrilemez. 4 GiB senaryosunda %75 bütçe 3 GiB, 8 GiB senaryosunda 6 GiB'dir. Her iki bütçe ASP.NET Core, PostgreSQL, operatör, tanıtım sitesi, Coolify, proxy, işletim sistemi, yedekleme ve bakımı birlikte karşılamalıdır. Bunlar ölçüm için kaynak profilleridir. Yerel ölçekte 100 kabulünden ve işletim payı kontrolünden sonra 200 ileri stres koşusu değerlendirilebilir.

Kaynak limitine takılmak Database-per-Tenant başarısızlığına ilişkin kanıt sağlamaz. Şu anda onaylı MT04A varsayılanı `Pooling=false` olarak korunur. Shared DB + RLS karşılaştırması ancak güvenli Database-per-Tenant adayının uygulanabilir kapasite veya operasyon hedeflerini karşılayamaması durumunda ayrı PoC olarak değerlendirilmeli. MT04B, mimari karar kapısı ve açık kullanıcı onayından sonra başlar.
