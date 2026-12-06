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
