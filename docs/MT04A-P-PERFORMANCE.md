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
| Noisy-neighbor | Sağlıklı tenant p95 ≤ kendi normal referansının 2 katı | **Geçti**, A/B 1,30 kat |
| Sürekli kaynak kullanımı | RAM ≤%75, CPU ≤%70 | Windows **Kaldı**. 50'de iki çalışmada CPU koruması tetiklendi. Docker VM RAM ayrı örneklendi. |
| Depolama | Disk doluluk ≤%80, ek tüketim ≤5.000.000.000 bayt | Başlangıç **Kaldı** (%81,13 dolu). Kullanıcı temizliği sonrası ön kontrol **Geçti** (%76,87 dolu). |
| Tek tenant provisioning | ≤60 sn, toplu geçmiş veri üretimi hariç | **Geçti**, tekil prova 2,98 sn ve 50'lik ilk dalgada maksimum 5,23 sn |
| 100 DB'de küçük migration | ≤15 dk | Ölçülemedi |
| Güvenlik ve temiz kapanış | Çapraz veri erişimi, yanlış hedefte iş sorgusu/yazma, doğrulanmamış bağlantı, `AppDatabase` fallback'i ve bağlantı sızıntısı: her biri 0 | Koşulan kontroller **Geçti**. Tam negatif matrisin her A/B havuzunda yeniden kabulü **Ölçülemedi**. |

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

## 10 tenant pool karşılaştırması

Her yapılandırma 10 geçici tenant'a erişti. Her DB'de 500 sentetik kişi ve 3.000 randevu vardı. Toplam veri boyutu 144,61 MB, DB başına yaklaşık 14,46 MB. İki eşzamanlı kurulum slotuyla 10 hazırlığın gözlenen süresi 128,22 sn. Tekil provisioning 2,94–3,54 sn ve 3,21 sn ortalama. Veri üretimi tekil 0,90–1,56 sn ve 1,13 sn ortalama. İlk 10 tenant girişimi yük başlamadan komut parametresi hatasıyla durdu ve kendi kaynaklarını sildi. Aşağıdaki ölçümler düzeltilen ikinci koşudan.

Her aday normal pencerede 1.200 ve yoğun pencerede 2.250 istek gönderip HTTP yanıtı aldı. Timeout, düşürülen istek ve tenant kimliği uyuşmazlığı sıfır.

| Pool | Normal p50 / p95 / p99 | Yoğun p50 / p95 / p99 | Normal / yoğun hata | Aynı anda aktif tenant en çok normal / yoğun | Ölçülen açık / aktif / idle PG tepe |
|---|---:|---:|---:|---:|---:|
| Kapalı | 42,66 / 60,06 / 71,35 ms | 46,96 / 65,40 / 85,22 ms | 0 / 1 HTTP 503 | 2 / 8 | 2 / 2 / 1 |
| A (platform ve tenant, 2/30 sn) | 19,89 / 30,02 / 48,39 ms | 21,60 / 32,96 / 42,40 ms | 0 / 0 | 2 / 3 | 12 / 1 / 12 |
| B (platform ve tenant, 4/60 sn) | 23,24 / 56,87 / 104,06 ms | 19,18 / 33,60 / 45,31 ms | 0 / 0 | 4 / 4 | 18 / 1 / 18 |
| Yalnız platform (2/30 sn) | 31,65 / 45,25 / 52,07 ms | 34,29 / 48,18 / 59,04 ms | 0 / 0 | 4 / 4 | 3 / 1 / 2 |

| Pool | Windows CPU 60 sn / tepe | Windows RAM 60 sn / tepe | Docker VM CPU ort. / RAM tepe | Runner CPU ort. / RAM tepe | WAL |
|---|---:|---:|---:|---:|---:|
| Kapalı | %33,4 / %84 | %82,8 / %83,6 | %11,4 / %20,5 | 0,40 çekirdek / 150 MiB | +360.832 B |
| A | %30,1 / %82 | %83,7 / %87,8 | %4,4 / %20,1 | 0,11 çekirdek / 150 MiB | +197.997 B |
| B | %41,4 / %99 | %82,7 / %84,4 | %4,7 / %19,4 | 0,11 çekirdek / 151 MiB | +222.200 B |
| Yalnız platform | %38,3 / %63 | %83,9 / %87,1 | %8,2 / %20,3 | 0,25 çekirdek / 153 MiB | +219.160 B |

Kısa gecikme ve hata eşikleri **Geçti**. Sürekli Windows CPU **Geçti**, Windows RAM **Kaldı**. A ve B, geçici DB'lerde aynı fiziksel backend üzerindeki session marker reset'ini ve gerçek katalog marker kontrolünün tekrar çalıştığını kanıtladı. Tüm adaylarda yanlış rol ve parola reddedildi. Eşzamanlı profil okuması ve hedef TenantId ile korunan sentetik yazma değerlendirmesinde yanlış tenant saptanmadı. 90 sn boşta izleme boyunca ilk sıfır fiziksel bağlantı örnekleri trafik bitiminden yaklaşık 18–23 sn sonra görüldü ve son örnekler de sıfırdı. Npgsql 10.0.3 budama sayısını havuzun örneklenen idle sayaçlarının medyanından çıkarır. Bu süreler her bağlantı için ayrı bir kapanış garantisi değildir. [Npgsql 10.0.3 havuz kaynağı](https://github.com/npgsql/npgsql/blob/v10.0.3/src/Npgsql/PoolingDataSource.cs#L350-L401)

Doğrulanmış yedek ve restore sonrasında 10 küçük eklemeli DDL sıralı **2,873 sn**, dört paralel **1,223 sn** sürdü. Hedef başına 259–370 ms sıralı ve 337–437 ms paralel ölçüldü. Her iki grupta 10/10 geçti. 2 sn lock ve 10 sn statement timeout ayarlandı. Yoğun kilit yarışının etkisi ayrı ölçülmedi.

10 tenant'a kadar A, yoğun p95 ve fiziksel bağlantı dengesiyle B'den uygun görünüyor. 50 ve 100 tenant'ta tenant başına statik A/B havuzlarının teorik toplamı ayrılan küme bütçesini aşar. Bu nedenle üst ölçek adayında tenant bağlantıları havuzsuz ve platform havuzu iki bağlantıyla sınırlı tutulur.

Deneysel havuzlar tek xUnit sürecinin yaşam döngüsüyle sınırlı. Npgsql aynı hedef ve kimlik bilgisiyle oluşan havuzu yeniden kullanır. Soğuk açılış ve boşta budama ölçüldü. Canlı credential rotasyonunda önceki havuzun kapatılması ve routing revision değişiminde eski hedefin devreden çıkarılması üretim kabulünde ayrıca doğrulanmalı. Deneysel profil normal uygulama yapılandırmasından etkinleştirilemez.

### Doğrulama maliyeti

10 tenant havuzsuz normal penceresinde Npgsql komut/konektör izlemesinin dağılımı:

| Aşama | p50 | p95 |
|---|---:|---:|
| Platform fiziksel bağlantı | 8,34 ms | 12,91 ms |
| Platform marker ve rol | 4,14 ms | 7,02 ms |
| Platform migration geçmişi | 1,24 ms | 2,14 ms |
| Platform `RoutingTargets` | 2,08 ms | 3,45 ms |
| Tenant fiziksel bağlantı | 8,02 ms | 12,26 ms |
| Tenant marker ve rol | 4,15 ms | 6,90 ms |
| Tenant migration geçmişi | 1,28 ms | 2,24 ms |
| İş SQL komutu, 1.576 örnek | 1,55 ms | 3,49 ms |

Pool A'da aynı normal pencere boyunca platform 3 ve tenant 19 yeni fiziksel bağlantı açtı. Her iki tarafta marker/rol ve migration geçmişi 1.200'er kez çalıştı. Bağlantı açılışı alanında yalnız fiziksel açılışlar izleniyor. Mantıksal pool bekleme süresi ayrı ölçülemedi. NpgsqlBatch geliştirilmedi. İlk optimizasyon kanıtı, doğrulamaları koruyarak bağlantı açma maliyetini azaltmayı destekliyor.

### Tek tenant yoğunluğu

Havuzsuz A/B referansında sağlıklı tenant B 10 istek/sn hızında kaldı. A'nın hızı 10'dan 40 istek/sn'ye çıkarıldı. B'nin p95'i **66,76 → 87,06 ms (1,30 kat)**, p99'u **79,98 → 242,38 ms** oldu. A'nın p95'i **67,28 → 87,18 ms**. B 1.200/1.200, A 4.800/4.800 başarılı yanıt aldı. Timeout, 503, düşürülen istek ve tenant kimliği uyuşmazlığı yok. Sağlıklı tenant p95 ≤2 kat koşulu **Geçti**. Genel slot öncesi adım p95'i 0,14 → 0,17 ms, routing sorgusundan tenant fiziksel açılışına kadar geçen adım p95'i 1,84 → 2,25 ms oldu. Bu aralıklar middleware ve DB bağlantı kapanış maliyetini de içerir. Sürekli slot doygunluğu ve uzun süreli açlık bu hızda kanıtlanmadı. Ürün çalışma modu ve semaphore sırası korundu.

## 50 tenant ölçek denemesi

İlk 50 tenant dalgası 50/50 hazırladı. Toplam DB boyutu 726,02 MB ve DB başına ortalama 14,52 MB. Tekil provisioning 2,44–5,23 sn (ortalama 3,21 sn), veri yükü 0,70–2,01 sn (ortalama 0,94 sn). 50 kurulumun bütün hazırlık duvar süresi 9 dk 39 sn. Bu süre ayrı migration script üretimi ve yerel kaynak ön kontrollerini de kapsıyor.

İlk koşuda 50 tenant'a erişen 600/600 ısınma isteği başarılıydı. Ölçülen CPU penceresinde Windows ortalaması %72 ve tepe %100 görüldüğü için koşu 72,8 saniyede kesildi. Windows RAM tepe yaklaşık %95,9. Örneklenen en yüksek açık benchmark bağlantısı 8. Normal pencere tamamlanmadı ve yoğun pencere başlamadı. **İlk kaynak koşusu Kaldı.** Bu girişimin ısınma gecikmeleri sıcak çalışma olarak kullanılmadı. Provisioning sonrasında Windows CPU'nun düşmesini bekleyen aynı seviye tekrar planlandı. Kabul eşikleri değişmedi.

Tekrarda provisioning sonrası üç düşük CPU örneği beklendi. İki yapılandırmanın ulaştığı pencere sonuçları:

| Pool | Pencere | Hedef / gönderilen / HTTP yanıtı | Aynı anda aktif / erişilen tenant | p50 / p95 / p99 | Hata |
|---|---|---|---|---|---|
| Kapalı | Normal, 120 sn | 2.400 / 2.400 / 2.400 | 2 / 50 | 44,04 / 62,91 / 77,59 ms | 0 |
| Kapalı | Yoğun, 120 sn | 6.000 / 6.000 / 6.000 | 7 / 50 | 51,48 / 77,49 / 94,49 ms | 0 |
| Yalnız platform | Normal, 120 sn | 2.400 / 2.400 / 2.400 | 4 / 50 | 33,52 / 64,19 / 91,45 ms | 3 HTTP 503 (%0,125) |
| Yalnız platform | Yoğun | Durdu | Ölçülemedi | Ölçülemedi | Windows CPU sınırı |

Tamamlanan pencerelerde timeout, düşürme ve yanlış tenant yoktu. Yalnız platform havuzu kullanıldığında medyan düştü. P95 iyileşmedi ve kısa normal pencerenin hata oranı %0,1 hedefini aştı. Üç 503'te tenant fiziksel açılışı gözlendi ve tenant marker/geçmiş aşaması tamamlanmadı. Kesin hata nedeni saptanmadı.

| Kaynak | Kapalı, tamamlanan ölçüm | Yalnız platform, kesilen ölçüm |
|---|---:|---:|
| Windows CPU yaklaşık 60 sn ortalama maksimum / tepe | %40,1 / %64 | **%71,8 / %100** |
| Windows RAM yaklaşık 60 sn ortalama maksimum / tepe | **%88,6 / %89,4** | **%93,3 / %95,5** |
| Docker VM CPU ortalama / RAM tepe | %12,9 / %20,3 | %9,8 / %19,9 |
| PostgreSQL CPU tepe, mantıksal çekirdek | 2,23 | 4,32 |
| Runner ortalama CPU / tepe RAM | 0,43 çekirdek / 164 MiB | 0,27 çekirdek / 164 MiB |
| Ölçülen açık / aktif / idle PG tepe | 3 / 2 / 2 | 6 / 3 / 3 |

50 tenant havuzsuz pencereleri gecikme ve hata için **Geçti**, Windows RAM **Kaldı**. Yalnız platform havuzu Windows CPU/RAM ve normal hata kriterlerinde **Kaldı**. CPU sınırı yeniden aşıldığı için 100 tenant koşusu başlatılmadı. 100'de normal ve yoğun trafik, alternatif dağılımlar, 100 DB migration ve 200 ileri stres sonucu **Ölçülemedi**. Bu sınır PostgreSQL bağlantı bütçesinin tükenmesinden önce görüldü. 50 tenant kesilen koşunun geçici kaynakları temizlendi.

Havuzsuz 50 tenant koşusundaki tek örnek tenant'ta canlı tuple tahmini 9.148, ölü tuple 1 → 8, autovacuum ve autoanalyze sayısı 3'er olarak sabit kaldı. Boyut 14.628.543 baytta kaldı. Koşu boyunca açık olan autovacuum'un, daha uzun süre veya farklı yazma profili altındaki bakım maliyeti için ayrıca ölçüm gerekir. Test sorgularının Npgsql komut süreleri ölçüldü. DB server içi transaction gecikmesi ve ayrı mantıksal pool bekleme süresi **Ölçülemedi**.

50 DB yalnız operasyon koşusunda ikinci bağımsız dump/restore provası geçti. Dump 1,004 sn, arşiv 742.019 bayt, doğrulanmış restore 1,266 sn. Temsili DDL çakışmasında PostgreSQL `55P03` ile durdu ve kilit kalkınca tekrar başarıyla uygulandı. DDL hata tespitinin ölçülen duvar süresi 0,982 sn.

Docker kesintisinden sonra doğrulanmış aynı manifest ve aynı 50 geçici DB ile ölçüm yeniden başlatıldı. Daha önce kısmen uygulanmış DDL'nin süreyi kısaltmasını önlemek için benzersiz yeni sütun kullanıldı.

| 50 DB'de küçük eklemeli DDL | Duvar süresi | Hedef başına ortalama / aralık | Sonuç |
|---|---:|---:|---|
| Sıralı | 15,259 sn | 296 / 269–389 ms | **50/50 geçti** |
| Dört paralel | 5,354 sn | 402 / 279–462 ms | **50/50 geçti** |

Süreler yerel komut, bağlantı, hedef kimliği denetimi ve DDL'yi kapsıyor. Dört paralel hat, tek hedef süresinde artışa rağmen toplam süreyi yaklaşık 2,85 kat kısalttı. 100 DB hedefi ve daha pahalı migration türleri **Ölçülemedi**.

## Kapanış ve yerel kabul

- Etkilenen MT04A güvenlik kontrollerinden 6/6 ve yerel Compose kontrollerinden 3/3 geçti. Release test runner derlemesi 0 hata ve 0 uyarı verdi. Yanlış tenant, rol, parola ve session state kanıtları koşu kapsamıyla sınırlı. Tüm negatif matris her havuz çeşidinde tekrar çalıştırılmadı.
- Son envanterde geçici DB, rol, routing kaydı ve benchmark backend bağlantısı sıfırdı. Geçici dump, EF SQL paketi, manifest ve erişim dosyaları temizlendi. Yalnız yerel ham ölçüm sonuçları inceleme için bırakıldı.
- Beş kalıcı MT DB korundu. Operatör Identity ayrı DB'de. A/B profil adları, kalıcı tenant marker'ları, 43'er migration ve routing revision 41/1 doğrulandı. Docker kesintisinden sonra durmuş MT Operatör ve Identity container'ları mevcut imaj ve volume'larla başlatıldı. `9080` single-tenant ve `9092` operatör readiness HTTP 200. Son envanter 4 container, 2 network ve 4 volume.
- En düşük örneklenen sıcak C: boş alanı 116,53 GB (yaklaşık %22,8). Docker veri VHDX'i 38,69 GB'dan 39,18 GB'a çıktı (+0,49 GB). Son C: boş alanı %23,25. İzlenen disk bütçesi **Geçti**. VHDX küçültme veya prune yapılmadı.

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
pwsh -NoProfile -File ./deploy/Invoke-Mt04aPerformanceScale.ps1 -TenantCount 50 -OperationsOnly
```

Koşular tek tek başlatılır. Ölçek runner'ında `50` ve `100` yalnız önceki kademenin güvenlik, disk ve kaynak sonucu incelendikten sonra kullanılır. Normal A/B fixture'ları salt okunur. Operasyon ve ölçek komutları yalnız benzersiz koşu kimliği taşıyan geçici hedefe yazabilir. Her yük adımında xUnit seçimi ve benzersiz çıktı dosyaları kullanılır. Tarayıcı, Kestrel ve gerçek ingress yükü ölçülmez. Ölçek kalibrasyonu 10'da 60 sn normal ve 45 sn yoğun, 50'de 120 sn normal ve 120 sn yoğundur. 100'de ana 10 dk + 2 dk eşiği uygulanır. Pool'lu koşular sondaki 90 sn boşta pencereyi de ölçer.

Ham örnekler ve geçici manifest Git dışındaki `.local/mt/mt04a-p` içinde. Standart temizlik `finally` üzerinden çalışır. Yarıda kesilirse konsoldaki manifest kimliğiyle `Invoke-Mt04aPerformanceScale.ps1 -RecoverManifest <kimlik>`, tek operasyon için `Invoke-Mt04aPerformanceOperations.ps1 -RunId <kimlik> -CleanOnly` kullanılır. Tamamlanmış kurulum ve doğrulanmış restore kanıtıyla kesilen DDL ölçümü `-ResumeOperations <kimlik>` ile aynı geçici DB'lerde yeni bir test sütunu kullanarak yeniden ölçülebilir. Temizlik doğrulanmış DB sahipliği, koşu damgası ve DB marker'ı ile sınırlıdır.

Kullanıcının Windows RAM'ini daha geniş kullanma onayından sonra ölçek koşuları `-UseAvailableHostRam` ile çalıştırılabilir. %75 rapor kabul eşiği olarak kalır. Bu seçenek eşiğin aşılmasını başarı olarak sınıflandırmaz. Disk, PostgreSQL bağlantı ve sürekli CPU durdurma kontrolleri çalışmaya devam eder. Olağan runner işlemleri dışında bellek boşaltma veya başka süreçleri kapatma yapılmaz.

## Karar sınırları

**Onaylanan kapsam.** Tamamlanan sentetik yerel ölçümler kabul edildi. Windows kaynak sınırı nedeniyle 100 tenant normal ve yoğun yükü, 100 DB migration ve isteğe bağlı 200 tenant stresi ölçülmedi. Gerçek VPS CPU ve RAM kapasitesi, Kestrel/TLS/ingress performansı, tüm havuz adayları için tam negatif güvenlik matrisi ve production bağlantı havuzu ile toplam fiziksel bağlantı bütçesi açık.

Yerel 16 mantıksal işlemcili ölçüm, gerçek VPS kapasitesine çevrilemez. 4 GiB senaryosunda %75 bütçe 3 GiB, 8 GiB senaryosunda 6 GiB'dir. Her iki bütçe ASP.NET Core, PostgreSQL, operatör, tanıtım sitesi, Coolify, proxy, işletim sistemi, yedekleme ve bakımı birlikte karşılamalıdır. Bunlar ölçüm için kaynak profilleridir. Yerel ölçekte 100 kabulünden ve işletim payı kontrolünden sonra 200 ileri stres koşusu değerlendirilebilir.

Ayrı VPS staging ertelendi. 100 tenant gerçek altyapı kapasite kabulü MT06 sonrasında ve production pilotundan önce yapılacak. Production kapasite onayı başarılı staging kabulüne bağlı. İlk staging için 8 GiB toplam bütçe ve bağımsız bir yük üreticisi çalışma varsayımıdır. 4 GiB için ayrı envanter ve aynı trafik tekrarı gerekir.

MT04B ve sonraki yerel geliştirmeler mevcut mimari ve `Pooling=false` varsayılanıyla devam edebilir. MT04B başlangıcı ayrı açık onay bekler. Havuz adayları yalnız benchmark içindir. Etkinleştirme öncesinde tam güvenlik matrisi, credential rotasyonu, session reset, eski havuz temizliği ve toplam bağlantı bütçesi doğrulanır.

Gözlenen HTTP 503'lerin kesin nedeni bilinmiyor. Güvenli hata sınıflandırması ve gözlemlenebilirlik sonraki kabul kapsamına alındı. Soğuk başlangıç, gerçek ürün sorguları, gerçek rezervasyon yazımı ve uzun süreli kaynak paylaşımı ayrıca ölçülecek. TB01–TB06 açık. [Mimari devam kararı ve aşama sırası](adr/019-multitenant-platform-database.md)
