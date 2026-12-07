# STG01 — Linux ve staging dağıtım hazırlığı

Başlangıç `f4b8fa20b28bdc7f68368ec4c05cb3717452313d`. Bu plan yalnız yerel ve sentetik doğrulama içindir. Gerçek sunucu erişimi, deployment, DNS, yayın ve mevcut kaynakların temizliği ayrı onay gerektirir.

## Uyumluluk envanteri

| Yüzey | Önceki sınır | STG01 yaklaşımı |
| --- | --- | --- |
| Ürün başlangıcı ve routing | Development, dinamik IPv4 loopback ve sabit `.firma.test` hostları | Linux ve açık `Staging` modu, ayrı sabit host çiftleri, doğrudan erişim reddi |
| Platform ve tenant PostgreSQL | Loopback, plaintext ve yerel platform marker'ı | Staging'e özel kalıcı platform marker'ı, özel Docker alias'ı, tam TLS ve beklenen server IP'si. 44 tenant ve dört platform migration'ı, rol ve admission kontrolleri korunur |
| Kimlik | Windows DPAPI veya Linux Unix izinleri, sentetik hostlar | Linux'ta ayrı tenant ring'leri ve sertifikayla şifrelenen panel ile tenant anahtarları. Operatör için bağımsız ring ve sertifika |
| Operatör | Ayrı Identity DB ve legacy abonelik hedefi | Ayrı TLS Identity ve platform bağlantısı. STG01'de legacy mali uçlar ve Coolify API ayarları kapalı |
| Windows MT07 | Docker Desktop, PowerShell, Windows ACL ve yerel profil | Linux'ta çevrimdışı 44 migration paketi ve doğrulanmış pending credential ile ayrı Owner bootstrap. Runtime DDL çalıştırmaz |
| Windows MT08A/B | Desktop Docker context, 56432, Windows kilidi ve DPAPI prova aracı | Mevcut araçlar kendi sınırlarında kalır. Linux yetkili hedef, kilit, şifreli paket ve ağsız restore sözleşmesi aşağıda |
| Dağıtım | SingleTenant production Compose ve yerel MT Compose | Ayrı dört servisli staging Compose. Var olan production ve tanıtım tanımları korunur |

## Yerel çalışma sözleşmesi

Ürün için `TenantRouting__Mode=Staging` ve ASP.NET Core ortamı `Staging`, Operatör için `Operator__StagingEnabled=true` ve aynı ortam gerekli. Yerel kabulde `Staging__UseTestHosts=true` ile `panel-staging.firma.test`, `randevu-staging.firma.test` ve `operator-staging.firma.test` kullanılır. Gelecekteki staging adları sırasıyla `panel-staging.firmarandevu.com`, `randevu-staging.firmarandevu.com` ve `operator-staging.firmarandevu.com`. Panel ve rezervasyon path sözleşmeleri aynı kalır.

Staging proxy'si ayrı ingress ağındaki tek güvenilir özel IPv4 peer'dir. Gerçek kullanıcı erişimi kapalıdır. STG02'de proxy önünde yönetici IP allowlist'i veya özel VPN doğrulanır. Proxy, doğrulanmış HTTPS şemasını ve tam hostu taşır. Staging uygulamaları yalnız 8080 container portunu dinler. DB ve backend için host portu yayınlanmaz. Uygulamalar doğrudan ağ erişimini reddeder, loopback sağlık uçları Compose içindir. Secure, host-only ve SameSite cookie sınırı, tenant CSRF, HSTS ve CSP korunur.

PostgreSQL `VerifyFull` sırasında ayrı CA ile `stg01-tenant-db` ve `stg01-identity-db` adları sertifika SAN'ıyla eşleşmelidir. Ürün bağlantısı ayrıca sabit özel sunucu IP'sini, tenant/operation marker'ını, rolü ve migration zincirini denetler. Stage cluster'ı için `app.platform_instance=firma-randevu-staging-platform`, Operatör Identity için `app.operator_identity=firma-randevu-staging-operator` kullanılır. Platform ve tenant veritabanları aynı instance, Operatör Identity farklı instance üzerindedir. Kayıt envanteri bağlantı dizeleri veya host üretemez. Pooling kapalıdır. [Npgsql TLS sözleşmesi](https://www.npgsql.org/doc/security.html)

`compose.staging.yaml` sahibince hazırlanmış bind mount'ları ister. Runtime UID/GID 1654, capability yok, root filesystem salt okunur. Ürün ve Operatör için farklı çalışma dizinleri, anahtar dizinleri ve koruma sertifikaları kullanılır. Config mount salt okunur, anahtar mount yazılabilir ve `0700`. Dosyalar en fazla `0600`, üst dizinler güvenilir yönetim hesabının kontrolünde olmalıdır. DB TLS mount'larında `server.crt`, `server.key`, `pg_hba.conf` ve `admin-password` bulunur. HBA yalnız DB servis ağından TLS ve SCRAM’a izin vermeli, TLS'siz bağlantıyı reddetmelidir. Uygulama mount'larına DB özel anahtarı veya yönetici parolası verilmez. Ürün config'i `postgres-ca.crt`, `protection.crt`, `protection.key`, `platform-password` ve özel `credentials/` dizinini kullanır. Operatör ayrıca kendi `identity-password` dosyasını kullanır. Runtime dizinlerine secret veya yedek commit edilmez. Koruma sertifikasının özel anahtarı, şifreli key ring arşivinden ayrı kurtarılabilir olmalıdır. [ASP.NET Core anahtar şifreleme seçenekleri](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest)

Staging outbound kabulü için DB ağları ve proxy ingress ağı iç ağ olmalıdır. Compose'daki dışarıdan tanımlı ingress ağı için uygulanmış `Internal=true` konfigürasyonunu ve runtime'dan kontrollü dış hedefe erişim reddini ayrıca doğrulayın. Coolify proje adı tek başına ağ sınırı sağlamaz. Varsayılan ortak `coolify` destination ağının ve site ağlarının staging'e bağlanması bu sözleşmeye dahil değildir. Gerçek Meta, SMTP, dış Coolify API ve legacy mali Operatör çağrıları kapalı kalır. [Coolify Compose](https://coolify.io/docs/applications/builds/docker-compose) · [Coolify ağ modeli](https://coolify.io/docs/core/networking-in-coolify)

## Linux operasyon kapıları

`stg01-package` yalnız çevrimdışı gözden geçirilmiş EF paketi üretir. `stg01-owner` yalnız Linux'ta açık `FIRMA_STG01_OPERATIONS=1` ve iki ortam değeri `Staging` iken çalışır. Bu adım TLS platform ve operasyon marker'ı, ayrı pending credential, 44 şema, profil ve sentetik Owner doğrulamasından geçer. DB/rol oluşturma ve aktivasyon ayrıca kontrollü yönetim işlemidir. Üretim runtime'ı veya proxy yönetim bilgisi operasyon container'ına aktarılmaz.

STG01-B Linux yönetim girişi `deploy/staging_operations.py` dosyasıdır. Yetkili Linux yönetim bağlamından, kayıtlı Compose projesi ve Unix Docker socket ile çalışır. Ürün ve Operatör container'larına Docker socket veya yönetici yetkisi verilmez. Python 3.12+, PowerShell 7, .NET 10 ve gözden geçirilmiş staging imajları gerekir. Windows MT07/MT08 girişleri kendi kapsamlarında kalır.

`operations.json` profilini staging çalışma dizininde, root sahipliğinde `0600` oluşturun. Alanlar `project`, `revision`, `containers` (`tenant`, `identity`, `app`, `operator` tam kimlikleri), `clusters` (`tenant`, `identity` PostgreSQL system identifier değerleri), `tenantAddress`, `proxyAddress`, `ingressNetwork` (tam ağ kimliği) ve `testHosts` değerleridir. Profil sır taşımaz. Uygulama ve Operatör imajlarının OCI revision değeri profile ve checkout'a bağlanır. PostgreSQL TLS dizininde ayrıca salt okunur `ca.crt`, yönetim dizininde `ingress-ca.crt` gerekir. Yerleşim platform envanterinde açıkça etkinleştirilir. Operatör Identity veritabanı ayrı cluster'da yerel PostgreSQL sahibi ve ayrı runtime rolüyle hazırlanır.

Yönetim dizini root sahibi `0700`, `operations`, `owner-passwords`, `backup/{keys,packages,reports,migrations}` dizinleri özel olmalıdır. Compose'a bağlanan `app-config`, `operator-config`, `app-keys`, `operator-keys`, `app-config/{credentials,pending}` ve `app-keys/tenants` runtime UID 1654 ve `0700` ile hazırlanır. Provisioning için `.test` Owner parolası, ayrı yönetim alanında `owner-passwords/<OperationId>.txt` altında `0600` saklanır. Çalıştırma dizininde root sahipli özel `operations.lock`, provisioning, backup ve migration araçlarını birbirinden dışlar.

```sh
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" provision \
  --tenant "$TENANT_ID" --operation "$OPERATION_ID" --slug stg-sentetik --name 'Sentetik işletme' --email owner@stg.test
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" backup newkey --key "$KEY_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" backup backup \
  --tenant "$TENANT_ID" --backup "$BACKUP_ID" --key "$KEY_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" backup restore \
  --tenant "$TENANT_ID" --backup "$BACKUP_ID" --key "$KEY_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" migrate status \
  --tenant "$TENANT_ID" --operation "$MIGRATION_ID" --key "$KEY_ID"
```

İleri migration sırası `plan`, `prepare`, `prove`, `apply`, `finalize`. Kesintiden sonra aynı TenantId, OperationId ve KeyId ile `status` ve `resume` kullanılır. Komut her çağrıda mevcut işleme bağlı bir adımı ilerletir. Yeni kaynak açmadan önce çalışma profili, tam SQL ve Git kontrolü, DB marker ve roller doğrulanır. Paket, üç DB manifesti ve parmak izleri, runtime credential'ları ve şifrelenmiş ring'leri içerir. Koruma sertifikaları ve özel anahtarları yedek paketinin dışında tutulur. Restore provası ayrı güvenli materyali `recovery-certificates/{app,operator}` altında `protection.crt` ve `protection.key` adlarıyla bekler. Restore edilen cluster ağsızdır, DB bağlantıları kapatılır ve 44 sürümlü tenant veritabanında kalıcı oturum satırları temizlenir. Uzak saklama ve felaket ortamında canlıya dönme ayrı kabul gerektirir.

## Yerel prova ve kapsamı

### İlk STG01 tesliminin kanıtları

`verify_stg01_linux.py` içindeki ilk proxy yalnız GET ile çalıştı. Önceki [PR açıklaması](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/13), aynı checkout'ta ayrıca geçici Python HTTPS istemcisi ve GET/POST yönlendiren ayrı bir test proxy'si ile yürütülen Owner MFA, yönetim ve rezervasyon yazımı kanıtlarını da içerir. Bu geçici komutlar checkout'a kaydedilmedi. Yukarıdaki tek komutla tekrar üretilen kanıt, GET sürücüsünün kapsamıdır. Ayrı HTTP koşularında sentetik tenant ve süre koşulları SQL ile hazırlanmıştı. Normal login, MFA ve ürün yazımları HTTPS API üzerinden gerçekleşti. Tarayıcı kanıtı üretilmedi. Worker durumu ve e-posta kotası PostgreSQL'den salt okunur doğrulandı, e-posta taşıyıcısı bellek içindeydi.

Mevcut MT imajları, Docker Desktop Linux, Python 3.12+, PowerShell 7 ve yerel OpenSSL gerekir. İmaj indirmeyen koşu, yalnız kendi etiketli container ve iç ağında çalışır. Uygulama ve Operatör mevcut Linux ASP.NET imajlarında checkout'un Release assembly'leriyle başlar. `deploy/compose.staging.yaml` değişkenleri temsili değerlerle `docker compose config --quiet` üzerinden doğrulanır. Gerçek Coolify kurulumu ayrı kabul gerektirir.

```powershell
dotnet build FirmaRandevu.slnx -c Release --no-restore -m:1
npm.cmd --prefix src/Web run build
python -B tests/Deployment/verify_stg01_linux.py 'C:/Program Files/Git/usr/bin/openssl.exe'
```

`506f7d91a571478b942388debc3d3005` koşusunda kontrollü HTTPS proxy üzerinden platform readiness, bilinmeyen host ve slug, doğrudan Kestrel erişiminin reddi, doğrulanmış PostgreSQL TLS ve yanlış ad/TLS’siz bağlantı reddi geçti. Üç sentetik tenant'ta ayrı runtime yetkileri, mevcut 44 migration, Owner bootstrap, şifreli tenant ring ve `Verified` kaydından sonra ayrı katalog verisi gözlendi. A/B katalogları eşzamanlı okundu. Üçüncü tenant, Kestrel durdurulmadan keşfedildi. Operatör readiness, ayrı Identity PostgreSQL instance'ı ve ayrı runtime kimliğiyle geçti.

Bakım başlatıldığında C'nin yeni katalog isteği 404 döndü ve açık DB bağlantıları sıfıra indi. A/B katalogları kullanılabilir kaldı. Tenant, platform ve Operatör Identity için Linux PostgreSQL dump'ı bellekte alındı, yerel PowerShell 7 üzerinden mevcut FRBK01 yöntemiyle şifrelendi ve ağsız üçüncü PostgreSQL instance'ında ayrı hedef adlarına geri yüklendi. Örnek veri kontrolleri geçti ve restore veritabanları bağlantıya kapatıldı. Bu prova DB taşıma ile şifreleme ve karantinanın temelini sınar. Tam MT08A manifest/rol/anahtar kurtarma ve MT08B bakım çevrimi ayrı kabuldür.

Yerel kontrol sonuçları, Release derlemesi ve biçim kontrolü başarılı, web tip/lint ve derleme başarılı, 620 web testi, 15 hedefli staging/proxy sunucu testi, 35 kapsam testi (4 koşullu atlama) ve beş mevcut production Compose sözleşme testi. Web derlemesi paket boyutu uyarısı verdi.

İlk STG01 koşusunda kalıcı beş MT veritabanı, routing, anahtar halkaları ve Docker kaynaklarının parmak izleri eşleşti. 9080 ve 9092 HTTP 200 döndü. [MT06-C Windows kanıtı](../MT06-LOCAL-ACCEPTANCE.md#mt06-c-son-cli-kabulü) kendi ortamı için geçerlidir.

### STG01-B kabulü

STG01-B yerel Compose provasında `deploy/compose.staging.yaml` dört servisi gerçek Dockerfile imajlarıyla başlattı. `verify_stg01_compose.py` ayrı ağları, iki readiness sonucunu, non-root ve salt okunur runtime'ı, capability, log ve kaynak limitlerini ve imaj/assembly revision bilgisini denetler. `--operations` Linux yönetim ortamında tekrar edilebilir işlem zincirini açar. Aktif PR sonucunuzu [PR kontrollerinde](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/13/checks) doğrulayın. Bu sürücü HTTP ürün kabulünü kullanır. Gerçek Chrome ve Coolify kabulü ayrıdır.

```sh
revision=$(git rev-parse HEAD)
docker build --build-arg SOURCE_COMMIT="$revision" -f deploy/Dockerfile -t "fr-stg01-app:$revision" .
docker build --build-arg SOURCE_COMMIT="$revision" -f deploy/Dockerfile.operator -t "fr-stg01-operator:$revision" .
python3 -B tests/Deployment/verify_stg01_compose.py --operations --revision "$revision" \
  --app "fr-stg01-app:$revision" --operator "fr-stg01-operator:$revision"
```

Linux Compose koşusu, eksik sentetik Owner girdisiyle duran provisioning işleminin aynı OperationId ile tamamlanmasını, yayımlanmadan önce erişim reddini ve çalışan uygulamanın yeni tenant'ı keşfetmesini doğruladı. Üç DB için şifreli MT08A paketi ağsız hedefe açıldı. Manifest, şema ve veri parmak izleri, roller, tenant oturum temizliği ve yanlış kurtarma anahtarının reddi doğrulandı. Koruma sertifikaları ayrı kurtarma malzemesiydi.

HTTPS ürün adımları Owner MFA, personel yetkileri, yönetim yazımı, rezervasyon ve doğru panelde okuma, sentetik e-posta ve worker ile restart boyunca geçerli oturumu kapsadı. Linux MT08B provasında bakım, drain, işleme bağlı yedek ve restore, 43 → 44 geçişi, commit sonrasında süreç kesilmesi, `Resume` ve `Finalize` doğrulandı. Tarayıcı gözlemleri, kalıcı MT kaynaklarının parmak izleri ve 9080/9092 sonuçları [STG01-B PR kabul kaydında](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/13) yer alır.

### STG01 kapanış kararı

Yerel ve sentetik Linux hazırlığı, Chrome ortak giriş ve Owner MFA dahil kabul edildi. İlk STG01 kapsamındaki 615 backend ve 620 web testi başlangıç commit'inin kanıtıdır. Onaylanan `ab92bc06c7291262b5ce7f4302e89e20ca0cba6b` commit'inde seçilmiş CI kapsamındaki 576 sunucu ve 488 web testi geçti. Sunucu koşusunda 22 opt-in test kapsam dışında kaldı. Kalıcı `9080` HTTP 200 döndü. Kalıcı `9092` STG01-B başında ve sonunda kapalıydı. Geçici staging Operatörü readiness HTTP 200 döndü. [Onaylanan CI](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/47358827847)

STG02-A için yalnız mevcut VPS ve Coolify envanteri onaylandı. Kaynak temizliği, staging kurulumu ve kullanıcı erişimi ayrı kararlar olarak açık.

## STG02 — mevcut VPS'te tanıtımı koruyan kurulum planı

1. Ayrı açık onaydan sonra salt okunur envanter alın. Coolify kaynak UUID'leri, imaj digest'leri, bağımlı DB ve volume'lar, ağ üyelikleri, ters proxy rotaları, SSH/firewall ve DNS/TLS sahipliği ile CPU, RAM, disk, swap ve I/O başlangıç ölçümünü kaydedin. Ayar değerleri ve sırlar rapora taşınmaz.
2. `firmarandevu.com` ve bağlı servisleri koruma listesine işaretleyin. Uygulama ve bildirim ayarları, SMTP, veri, ağ ve volume'lar, DNS, TLS, GitHub bağlantıları ve deployment ayarları yerinde kalır. Coolify, Ubuntu, Docker, SSH ve firewall yeniden kurulmaz veya sıfırlanmaz. Tanıtım sitesi için dışarıdan erişilebilirlik, TLS ve p95 referansı alın.
3. Eski single-tenant ve demo kaynaklarını ancak bağımlılık grafiği, şifreli yedek, izole geri yükleme kanıtı ve tek tek ayrı silme onayı sonrasında ele alın. Bir kaynak tanıtım sitesi veya Coolify ile ortaksa temizleme listesinden çıkarın. Genel prune uygulanmaz. Önce geri alınabilir izolasyon ve durdurma seçeneğini değerlendirin.
4. Ayrı Coolify staging projesi, ayrı servisler, ağlar ve volume'larla temiz kurulum hazırlayın. İnceleme için Git digest, gerçek deployable Compose, proxy peer IP, yalnız test hostları, erişim allowlist'i, TLS ve egress sınırlarını karşılaştırın. İlk kurulumda otomatik deploy ve preview kapalı. Canlı ana hostlar bu işlemden etkilenmemeli.
5. Önce şifreli yedek ve izole restore, sonra ayrı onaylı kurulum provası. Rollback yalnız staging kaynaklarını etkiler. Sağlık ve kaynak tüketimi tanıtım referansıyla karşılaştırılır. İlerideki ürün hostları `panel.firmarandevu.com`, `randevu.firmarandevu.com` ve `operator.firmarandevu.com` için geçiş ayrı onaydır.

### Ayrı onaydan sonra salt okunur envanter

Komutları yalnız onaylanan SSH hedefinde çalıştırın. Coolify proje ve kaynak kimlikleri, rotalar ve sertifika sahipliği Coolify arayüzünde salt okunur görünümden kaydedilir. Gizli değer pencerelerini açmayın. Tam `docker inspect`, `docker compose config`, ortam listesi ve veritabanı dump'ı bu envantere dahil edilmez.

```sh
nproc
free -m
swapon --show=NAME,SIZE,USED
df -hT
uptime
lsb_release -ds
docker version --format '{{.Server.Version}}'
docker compose version --short
docker ps -a --format '{{.ID}} {{.Names}} {{.Image}} {{.Status}} {{.Ports}}'
docker image ls --digests --format '{{.Repository}} {{.Tag}} {{.Digest}} {{.ID}}'
docker volume ls --format '{{.Name}} {{.Driver}}'
docker network ls --format '{{.ID}} {{.Name}} {{.Driver}}'
docker network inspect --format '{{.Name}} {{.Internal}} {{range .Containers}}{{.Name}} {{end}}' VERIFIED_NETWORK_ID
docker inspect --type container --format '{{.Name}} {{range .Mounts}}{{.Type}} {{.Name}} {{.Destination}} {{end}}' VERIFIED_CONTAINER_ID
docker stats --no-stream --format '{{.Name}} {{.CPUPerc}} {{.MemUsage}} {{.BlockIO}}'
docker exec VERIFIED_POSTGRES_CONTAINER psql -XqAt -w -U postgres -d postgres -c \
  'BEGIN READ ONLY; SELECT datname FROM pg_database WHERE NOT datistemplate ORDER BY datname; COMMIT;'
```

Son sorgu yalnız envanterde PostgreSQL olarak eşleştirilmiş container ve mevcut yerel Unix socket yetkisiyle çalıştırılır. İzin yoksa erişim açmadan DB adlarını yetkili yönetim görünümünden kaydedin. `dig +short firmarandevu.com A` ve `dig +short firmarandevu.com AAAA` DNS referansını verir. `curl --head --max-time 10 --silent --show-error -o /dev/null -w '%{http_code} %{time_total}\n' https://firmarandevu.com/` dış erişim ve gecikme örneğidir. Sertifika sahibi, SAN ve süre için `openssl s_client -connect firmarandevu.com:443 -servername firmarandevu.com -verify_hostname firmarandevu.com -verify_return_error </dev/null | openssl x509 -noout -subject -issuer -dates -ext subjectAltName` kullanılır. IP ve süreleri raporlayın. Özel anahtarlar ve bağlantı ayarları rapora girmez.

| Sınıf | Kaynak ve sahiplik | Bağımlılık kanıtı | Sonraki karar |
| --- | --- | --- | --- |
| Kesinlikle korunacak | Coolify UUID, container ve volume/ağ kimlikleri, tanıtım rotası | Tanıtım isteği, SMTP ayar adları ve bağlantılı servisler | Koruma listesine ekle |
| İnceleme ve yedekten sonra kaldırılabilecek | Eski uygulama ve ilişkili DB/volume | Ortak bağımlılık bulunmadığının kanıtı, şifreli yedek ve izole restore | Kaynak başına açık onay |
| Bağımlılığı belirsiz | Eksik kimlik, paylaşım veya sahiplik | Eksik kanıt | Yerinde beklet |

## STG03 güvenlik durakları

MT06'nın dinamik oturum kapıları daha sonra sentetik özel staging ve ağsız restore kopyasında doğrulandı. Bu kapsam ile gerçek müşteri açılışı için kalan ingress, egress, Operatör ve kurtarma sınırları güncel pilot planındadır. [Kanıt uzlaştırması](MT12.md#kabul-kanıtlarının-güncel-durumu)

### STG03 Coolify ve günlük yedek

Coolify 4.7.10, ham Compose dosyasını çalıştırmadan önce değişken içeren bind kaynaklarını reddeder. `deploy/compose.coolify-staging.yaml` bu altı kaynak için staging sunucusundaki sabit yolları, ortak cgroup sınırını ve mevcut iç ağ adreslerini kullanır. Taşınabilir `deploy/compose.staging.yaml` yerel ve CI provası için korunur. `python3 -B tests/Deployment/verify_stg03_compose.py`, onaylı staging ayarlarıyla iki Compose çıktısının eşitliğini denetler.

Coolify kaynak UUID'si, `firma-randevu-stg01` Compose proje adı, iki PostgreSQL volume'u ve özel ingress korunur. Raw Compose'un varsayılan Git ve volume doğrulamaları geçerli kalır. İş `pull_policy: never` ile onaylanan commit için yerelde hazırlanıp kimliği doğrulanan imajları kullanır. Yeni deployment öncesi aynı commit'teki checkout ve imajlar hazırlanır. Önceki çalışan imajlar ve checkout geri dönüş için korunur. Deploy sırasında profil güncellenmeden CLI işlemleri başlatılmaz. Dört yeni container'ın sahiplik, health, cgroup, mount ve imaj revision değerleri ile PostgreSQL cluster ve ağ kimlikleri doğrulandıktan sonra `operations.json` atomik güncellenir ve mevcut `staging_operations.py` doğrulaması çalıştırılır. Otomatik ve preview deploy kapalı kalır.

`firma-randevu-stg03-backup.timer` her gün 06.30 TSİ’de `firma-randevu-stg03-backup.service` servisini başlatır. Servis mevcut staging profilini ve FRBK01 aracını kullanır. Platform, ayrı Operatör Identity ve doğrulanmış tüm aktif tenant DB’leri kapsanır. Staging operasyon kilidi yedek ve migration'ın çakışmasını engeller. Servis payı 512 MiB ve 0,5 vCPU, ortak staging sınırı 1.536 MiB ve 1 vCPU. Tanıtım ve Coolify görevleri çalışırken yedek başlamaz. Kimlik ve erişim dosyaları sunucuda kalır. Servis, şifreli dosyaların Drive’dan okunarak SHA-256 ile doğrulandığı setleri tamamlanmış sayar. Başarılı son yedi günlük set ve son dört başarılı haftadan birer set tutulur. Saklama işlemi yalnız tamamlanmış staging kayıtlarının tanıdığı dosyaları çöp kutusuna taşır. Başarı ve güvenli hata kaydı `journalctl -u firma-randevu-stg03-backup.service` üzerinden izlenir. Kurtarma anahtarları Drive arşivinden ayrı korunur.

## STG04 kapasite planı

**Güncel karar.** 10 tenant düşük yük kanıtı, 50 tenant kurulumu ve 1,00 RPS erişim ve kaynak ölçümleri ile sentetik logout kabul edildi. 50 tenant 1,25 ve 1,50 RPS, 100 tenant ve izole 20/50 RPS ihtiyaç oluşana kadar ertelendi. Sürekli yüksek yükte 2× adalet açık risk olarak izlenir. Aşağıdaki yük planı tekrar gerektiğinde referanstır. İlk 1–3 işletmelik pilotun kapıları ayrı yönetilir. [Production pilot planı](MT12.md)

Önceki kanıt 50 tenant ile sınırlıdır. Güncel 44 migration, kalıcı oturum, müşteri rezervasyonu ve worker içeren gerçek Kestrel ile önce 2, sonra 10, 50 ve 100 tenant ölçülür. Bütçe ve kaynak paylaşımı her kademede yeniden ölçülür. Yük üretici ayrı izole istemcilerden, bilinen sentetik IP dağılımından çalışır. HTTP global 600/dk ve IP 120/dk kotası ile backend kapasitesi ayrı kaydedilir. Global kota tek süreçte sürekli 10 istek/sn kabul ettiğinden tablodaki 20 ve 50 istek/sn, mevcut kota altında uçtan uca başarılı trafik hedefi olarak geçemez. Limitler korunur. 429 oranı ve kaynağı, kabul edilen HTTP yükü ve kontrollü servis kapasitesi ayrı ölçülür.

| Ölçüm | Başlangıç hedefi |
| --- | --- |
| Normal | 20 istek/sn, 10 dk, p95 ≤ 250 ms, p99 ≤ 500 ms, beklenmeyen hata ≤ %0,1 |
| Yoğun | 50 istek/sn, 2 dk, p95 ≤ 750 ms, beklenmeyen hata ≤ %1 |
| Sağlıklı tenant p95 | Yoğun tenant yokken ölçülen referansın en fazla iki katı |
| Sürekli kaynak | CPU %70, RAM %75 hedefi. WAL, disk alanı ve I/O rezervi ayrıca |
| Operasyon | Tek tenant kurulum ≤ 60 sn, 100 DB temsili küçük migration ≤ 15 dk |

Worker açık/kapalı, slot kuyruğu, batch, fiziksel DB bağlantıları, CPU/RAM, WAL ve disk ayrı serilerde alınır. Tanıtım sitesinin erişim hatası, referansa göre kalıcı gecikme artışı, kaynak hedefinin aşılması veya yedek için disk rezervinin kaybında deney durdurulur. Paylaşılan VPS'te 100 tenant koşusundan önce daha düşük aşamaların ölçülmüş başlığı ve tanıtım için ayrılmış kaynak payı aranır.

| Profil | Varsayımsal pay |
| --- | --- |
| 4 vCPU / 8 GB | Linux, Coolify, proxy ve site için 2,5 GB, iki PostgreSQL instance ve iki uygulama için 2,5 GB, bir bakım işi için 0,5 GB, yaklaşık 2,5 GB marj |
| 8 vCPU / 16 GB | Ana sistem ve site için 4 GB, iki DB ve iki uygulama için 4,5 GB, bakım için 1,5 GB, yaklaşık 6 GB marj |

Bu tahminler mevcut VPS boyutunu veya 100 tenant kapasitesini doğrulamaz. İlk kurulum limitleri temkinli başlanır. İçeride yük üretici, yedek ve migration eşzamanlı çalıştırılmaz. 4/8 ve 8/16 profillerinin gerçek CPU marjı, PostgreSQL bağlantı/WAL/disk tüketimi ve tanıtım p95'i STG02 envanteri ve STG04 ile doğrulanır. Güvenli başlık yoksa ayrı staging seçeneği yalnız öneri olarak raporlanır. [Önceki kapasite verisi](../MT04A-P-PERFORMANCE.md)

### STG04-B benchmark tenant yaşam döngüsü

Linux staging operasyon hesabı, yalnız bu araçla başlatılmış sentetik koşu için benchmark tenant yönetir. Önce UUIDv4 RunId seçilir ve root sahibi, özel `benchmarks/<run>/run.json` oluşturulur. Her slotun TenantId, provisioning OperationId ve slug değeri koşudan türetilir. Üç STG03 tenant kimliği açık koruma listesindedir. Bir mevcut kayıt, DB, rol, credential veya key ring yeni koşuya alınamaz. `STG04Benchmark / Registered` olayı platform taslak işlemiyle aynı transaction’da yazılır. Tamamlanınca DB/rol OID’leri, platform kaydı ve ilk routing revision, credential ile key ring yolları ve dosya kimlikleri manifestte tutulur. Sahiplik ve drain belgelerinin parmak izi ayrıca platform audit’ine bağlanır.

```sh
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" benchmark init --run "$RUN_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" benchmark provision --run "$RUN_ID" --slot 1
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" benchmark plan --run "$RUN_ID" --tenant "$TENANT_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" benchmark apply --run "$RUN_ID" --tenant "$TENANT_ID"
python3 -B deploy/staging_operations.py --profile "$STG_PROFILE" benchmark status --run "$RUN_ID" --tenant "$TENANT_ID"
```

`plan` ve `status` veri değiştirmez. `apply` bakım revision’ını ve runtime bağlantı sınırını aynı platform transaction’ında uygular. Yeni ürün ve worker yönlendirmesi kapanır. Açık bağlantılar, advisory lock’lar ve prepared transaction’lar doğal yoldan boşalır. İki login rolü ve veritabanı yeni bağlantılara kapatılır. Platform kaydı `Archived` durumunda audit FK’si ile durur. DB, özel roller ve dosyalar bu aşamadan sonra kesin kimlikle silinir. Komut açık oturumları zorla sonlandırmaz ve rol bağımlılıklarını zincirleme silmez. Kesintiden sonra `status` ile durumu okuyup aynı `apply` komutunu tekrarlayın. DB silinmiş ve roller duruyorsa mevcut OID ve penceredeki audit kanıtı ile devam edilir. Yarım provisioning aynı slotla doğrulanmış duruma tamamlanır. Planlı Drive görevi benchmark tenant’ını dışarıda bırakmadan önce platform audit’ini, türetilmiş tenant kimliğini ve root manifestini doğrular.

Gerçek Linux Compose kabulü yanlış RunId, TenantId, cluster, marker, DB/rol OID’leri ve manifest yollarını reddeder. Farklı DB’ye yetki bulunan rolü reddeder. Gerçek bir HTTPS isteği DB kilidinde beklerken bakımda yeni erişim reddini, bekleyen isteğin tamamlanmasını, DB silindikten sonraki kesintiyi ve tekrar uygulamayı sınar. Korunan sentetik DB ile oturum kayıtlarının sürekliliğini ve benchmark’ın planlı yedeğe dahil olmadığını kontrol eder.

VPS uygulamasından önce PR merge ve birleşen commit CI onayı gerekir. Linux yönetim checkout’u, ürün/Operatör imaj revision’ları ve `operations.json` aynı commit’e bağlanır. Değişen checkout ve takvim betiğini mevcut Coolify onay süreciyle eşleyin. Önceki sürümü geri dönüş için koruyun, ayrı Traefik file provider yapılandırmasını yerinde bırakın. Yeni kod kabul edilene kadar canlı yönetim aracı çalıştırılmaz.

STG04 kapasitesinde kabul edilmiş üç tenant referansını yeniden kullanın. Tek RunId ile 7 slotla 10, sonra 47 slotla 50 ve sonunda 97 slotla 100 hedeflenir. Her kapıda iş yükü ve kaynak payı doğrulanır. Sonra yalnız o koşunun hedefleri kaldırılır. Mevcut 128 kimlikli süreç içi kayıtlar silinen tenant’ı bellekte tutar. Aynı slotları bu koşu boyunca koruyun. Yeni bir dalga başlatmadan önce aynı süreçte daha önce tüketilmiş kimlikleri değerlendirin. Uzun ömürlü kayıt yaşam döngüsü MT11 kapsamındadır.

Önceki 0,655 ve 0,892 RPS sonuçları Windows sürücüsünün tanımladığı gönderim hızlarından geldi. İstemci üst sınırı üç istek, gözlenen eşzamanlılık bir ve ikiydi. HTTPS bağlantısı ölçüm pencerelerinde tekrar kullanıldı. Gecikme SSH tüneli ve gerçek HTTPS/Kestrel toplamını içerir. Kota veya sekiz/dört admission slotu doymadı. Tek IP 120/dk, rezervasyon API’si 60/dk ve global 600/dk sınırları aynen kalır. İzinli bir servis ölçüm yüzeyi yoksa 20/50 başarılı RPS açık kabul olarak kalır.

#### MT11-A sonrası kapasite sırası

Önce hedefli admission kapısını doğrulayın. Dört aktif ve dört bekleyen aynı tenant isteği, sağlıklı tenant p95'ini referansın 7,07–7,55 katına çıkardı. Küçük çözüm önerisi ve rollback koşulları MT11-A kaydındadır. [Admission kabulü](MT11-A.md#hedefli-admission-kabulü)

1. 10 tenant'ta önceki HTTPS tabanını kullanın. Değişen admission davranışı için sabit sağlıklı trafiği tekrar ölçün. Staging ingress'te mevcut IP, rezervasyon IP ve global limitlerin altında izinli ölçüm, 429 kaynağı, başarılı RPS ve tanıtım sağlığı ayrı raporlanır.
2. 20 ve 50 hedef RPS için yerel, izole sentetik backend yüzeyinde `TenantPerformanceTests.Scale` ile `Invoke-Mt04aPerformanceBaseline.ps1 -ScaleManifest <id> -Pool platform` sürücüsünü değerlendirin. Gerçek PostgreSQL, doğrulanmış router ve tenant rolleri, run-owned manifest ve kanonik sorgular korunur. Mevcut test TestServer ve yerel fixture içerir. Güncel 44 migration, Kestrel, gerçek rezervasyon yazımı ve VerifyFull kabulünü ilgili Linux Compose kontrolüyle ayrı eşleyin. HTTP veya üretim kapasitesi TestServer sonucu ile kapatılmaz.
3. 10 → 50 → 100 için aynı koşuda türetilen slotları ve temizleme kanıtını koruyun. 128 sınırı süreçte geçmişte görülmüş kimlikleri de kapsar. 100 aktif hedef öncesinde geçmiş kimlikleri sayın, eski dalgaları aynı süreçte biriktirmeyin ve gerekli ise staging başlangıcı öncesinde ayrı onaylı temiz süreç kullanın. 10 tenant kapısı geçmeden 50, 50 tenant kaynak ve güvenlik kapıları geçmeden 100 başlatılmaz.
4. Her kademede `max_connections` değerinden ayrılmış PostgreSQL slotlarını, mevcut client backend'leri ve yönetim/backup/migration marjını çıkarın. Süreç başına en çok iki platform bağlantısını, global admission ve işçinin tenant bağlantılarını ayrı bütçeleyin. Operatör Identity cluster'ını ayrı ölçün. Disk hesabında tenant DB, indeks, WAL, geçici dump ve korunan ortak hizmet alanı bulunur. RAM'de cgroup tepe/basıncı, PostgreSQL aktif/idle bağlantıları, swap, OOM ve CPU throttling ölçülür. Bakım veya yedek penceresiyle çakışma, site etkisi veya yetersiz marj üst kademeyi durdurur.

50 ve 100 tenant oluşturma ile 20/50 RPS koşuları sonraki onaylı kapasite çalışmasına aittir.

#### MT11-B sonrası ilk 10 tenant

7 Aralık 2026'da `7075353e5ce1a2d1e13bd8223b1cc2fa9a1b2061` Coolify işi `u1boalp02t0dpwbxsckplwdk` ile özel staging'e dağıtıldı. Önce havuzsuz, ardından revision'a bağlı izinle yalnız platform havuzu (min 0, max 2, idle 30 sn, pruning 5 sn) doğrulandı. Tenant havuzu, batch ve routing cache kapalı kaldı. Üç kalıcı tenant yalnız okuma trafiğine katıldı. Koşu `272e4017-3220-4fe7-b5b2-b7683f9125e0` için eklenen yedi tenant'ın her birinde 500 sentetik kişi, 3.000 randevu, 3.000 audit kaydı, beş personel ve on hizmet vardı. [MT11-B dağıtım kaydı](MT11-B.md)

Yetkili dış HTTPS istemcisiyle hizmet, personel, müsaitlik, rezervasyon sayfası, panel haftalık randevu ve aktif oturum okuma ölçüldü. Yedi sentetik tenant'ta oturum hazırlığı, iki rezervasyon oluşturma (201) ve iki iptal (200) ayrı yapıldı. Aynı rezervasyonların başka tenant üzerinden okunması iki kez 404 döndü. Worker yalnız koşuya ait bir bekleyen randevuyu sona erdirdi. Başlangıçtan doğrulamaya 2.555 ms, son kullanma zamanından işlenmeye 3.695 ms geçti. Sürekli yazma veya worker yükü ölçülmedi.

| Dış HTTPS penceresi | Süre | Başarı | Sunulan / başarılı RPS | p50 / p95 / p99 / maksimum (ms) |
| --- | ---: | ---: | ---: | --- |
| İlk kontrol | 40 sn | 40/40 | 1,00 / 1,00 | 148,76 / 213,79 / 248,60 / 248,60 |
| Dengeli | 200 sn | 250/250 | 1,25 / 1,25 | 142,81 / 210,87 / 246,34 / 310,42 |
| Bir tenant ek yüklü | 200 sn | 300/300 | 1,50 / 1,50 | 144,95 / 209,74 / 248,05 / 288,97 |

Pencerelerin üçünde p95 ≤ 250 ms, p99 ≤ 500 ms ve beklenmeyen hata %0. Her sağlıklı tenant aynı programda 25 istek aldı. Ek yüklü tenant 25 yerine 75 istek aldı ve sağlıklı tenant oranı hesabına girmedi. Diğer dokuz tenant için en yüksek oran 1,177×. Önceki MT11-A, 10 tenant dış HTTPS yeniden kullanım p95'ini 186,22 ms ve %80/%90 yoğunluk p95 oranlarını 1,230×/1,451× olarak kaydetti. Farklı rota karışımı ve yoğunluk nedeniyle koşular üzerinden iyileşme oranı çıkarılamaz. [MT11-A ham koşu özeti](MT11-A.md)

| Tenant | İlk kontrol n | p50 / p95 / p99 / maks. ms | Dengeli n | p50 / p95 / p99 / maks. ms | Ek yüklü n | p50 / p95 / p99 / maks. ms | p95 oranı |
| --- | ---: | --- | ---: | --- | ---: | --- | ---: |
| Korunan 1 | 4 | 147,77 / 248,60 / 248,60 / 248,60 | 25 | 127,15 / 210,76 / 260,43 / 260,43 | 25 | 139,12 / 248,05 / 253,91 / 253,91 | 1,177× |
| Korunan 2 | 4 | 161,80 / 178,77 / 178,77 / 178,77 | 25 | 145,38 / 208,19 / 213,79 / 213,79 | 25 | 153,27 / 179,07 / 211,10 / 211,10 | 0,860× |
| Korunan 3 | 4 | 153,90 / 207,52 / 207,52 / 207,52 | 25 | 140,60 / 184,06 / 196,48 / 196,48 | 25 | 146,57 / 157,87 / 162,28 / 162,28 | 0,858× |
| Fixture 1 | 4 | 136,76 / 157,22 / 157,22 / 157,22 | 25 | 139,69 / 198,53 / 209,26 / 209,26 | 25 | 146,98 / 179,09 / 179,23 / 179,23 | 0,902× |
| Fixture 2 | 4 | 98,38 / 196,12 / 196,12 / 196,12 | 25 | 141,10 / 202,61 / 208,02 / 208,02 | 25 | 183,33 / 211,28 / 222,82 / 222,82 | 1,043× |
| Fixture 3 | 4 | 97,11 / 213,79 / 213,79 / 213,79 | 25 | 151,00 / 211,76 / 219,59 / 219,59 | 25 | 125,99 / 208,29 / 217,29 / 217,29 | 0,984× |
| Fixture 4 | 4 | 198,67 / 214,83 / 214,83 / 214,83 | 25 | 156,97 / 216,15 / 228,28 / 228,28 | 25 | 153,44 / 214,94 / 223,75 / 223,75 | 0,994× |
| Fixture 5 | 4 | 168,95 / 197,63 / 197,63 / 197,63 | 25 | 132,78 / 201,89 / 225,85 / 225,85 | 25 | 139,43 / 203,09 / 215,56 / 215,56 | 1,006× |
| Fixture 6 (ek yüklü) | 4 | 93,32 / 124,09 / 124,09 / 124,09 | 25 | 149,95 / 246,34 / 310,42 / 310,42 | 75 | 141,34 / 208,18 / 288,97 / 288,97 | — |
| Fixture 7 | 4 | 93,26 / 165,32 / 165,32 / 165,32 | 25 | 166,11 / 205,28 / 222,97 / 222,98 | 25 | 157,91 / 209,74 / 272,68 / 272,68 | 1,022× |

25 gözlemle tenant p99 değeri ölçülen uçları gösterir. Uzun süreli adalet ve gecikme dağılımı açık kalır. Hazırlıkta login IP kotasından tek 429 (`Retry-After: 300`) geldi. Süre dolduktan sonra kalan iki sentetik oturum açıldı. Ölçüm pencerelerinde 429, 503 ve timeout sıfır. Kapanıştaki logout öncesi CSRF isteğinde istemci bağlantısı kesildi ve logout POST gönderilemedi. İstemci özetinde bu nedenle `admittedBalanced=false` yazıyor. Ayrı kapanış testi açık, üç ölçüm penceresinin istek sayıları ve gecikme eşikleri doğrulandı.

| Sunucu p95 (ms) | İlk kontrol | Dengeli | Ek yüklü |
| --- | ---: | ---: | ---: |
| Global / tenant / platform admission | 0,0014 / 0,0022 / 0,0006 | 0,0013 / 0,0020 / 0,0006 | 0,0013 / 0,0020 / 0,0007 |
| Platform mantıksal edinim | 0,35 | 0,38 | 0,34 |
| Platform fiziksel açılış (n) | 11,75 (1) | 19,23 (9) | 19,48 (7) |
| Tenant fiziksel açılış | 14,92 | 15,93 | 16,64 |
| Platform marker/rol / migration / rota | 2,89 / 0,77 / 2,11 | 3,64 / 0,97 / 2,92 | 3,18 / 0,99 / 2,63 |
| Tenant marker/rol / migration / advisory lock | 5,65 / 1,15 / 0,45 | 7,11 / 1,76 / 0,63 | 6,80 / 1,43 / 0,65 |
| Routing revalidation / EF komutu | 5,57 / 1,61 | 6,75 / 1,55 | 7,46 / 2,11 |
| HTTP sunucu işlemi | 43,11 | 52,07 | 52,73 |

Platform edinim süresi Npgsql çağrısının tamamını kapsar. Saf havuz sırası ayrı ölçülmedi. Sunucu ölçümlerine gözlem ve readiness istekleri de girdi. Bileşen yüzdelikleri çıkarılarak ağ gecikmesi hesaplanmadı.

| Örneklenen kaynak | İlk kontrol | Dengeli | Ek yüklü |
| --- | ---: | ---: | ---: |
| Staging / uygulama / PostgreSQL CPU ortalaması, bir çekirdeğin yüzdesi | %9,67 / %2,58 / %5,03 | %10,38 / %3,26 / %5,31 | %11,38 / %3,51 / %6,04 |
| VPS CPU ortalaması, host kapasitesinin yüzdesi | %16,63 | %14,86 | %15,38 |
| Staging cgroup throttle periyodu ve toplam süre | 3/287, 44,16 ms | 7/1.926, 201,44 ms | 9/1.815, 160,81 ms |
| Staging RAM tepe / VPS RAM yüzdesi tepe | 908 MiB / %56,01 | 922 MiB / %58,97 | 923 MiB / %56,51 |
| PostgreSQL en yüksek router / runtime / toplam istemci bağlantısı | 1 / 0 / 1 | 2 / 1 / 3 | 2 / 1 / 2 |
| PostgreSQL cgroup disk okuma / yazma ve WAL artışı | 0 / 0 / 0 bayt | 0 / 1.011.712 / 320 bayt | 0 / 0 / 0 bayt |
| Tanıtım HTTPS p95 (n) | 399,51 ms (5) | 439,93 ms (25) | 383,09 ms (24) |

Bağlantılar anlık örneklemdir. `max_connections` 100 kaldı. Router örneklerinde en çok iki idle ve sıfır aktif oturum görüldü. Mantıksal edinimler ve fiziksel açılışlar üstteki sunucu kayıtlarındadır. Staging kotası 1 vCPU ve 1.536 MiB, ölçüm penceresindeki örneklenmiş bellek en fazla %60,11. Cgroup başlangıcından son kontrole kadar kayıtlı tepe 1.217 MiB. Ölçümde swap ve OOM sıfır, serbest disk en az 20,865 GiB. Tanıtım için 69 örneğin tümü HTTPS 200 ve TLS doğrulaması başarılı. Tanıtım sitesinde ayrı yük testi yapılmadı.

Koşunun yedi tenant'ı mevcut benchmark yaşam döngüsüyle `Maintenance → Archived → Completed` aşamalarından geçti. Ölçüm aktarım dosyaları ve geçici istemci anahtarı temizlendi. Üç kalıcı tenant'ın veri, volume, DB ve key ring kimlikleri ile dokuz korunan container doğrulandı. Güncel operasyon profili doğrulandı ve üç staging adresi yetkili istemcide 200, yetkisiz dış istemcide 403 döndü. Son üç tenant yedeği 7 Aralık'ta doğrulandı. Zamanlayıcı etkin ve sonraki çalışma 8 Aralık 06.30 TSİ. Platform havuzu geçerli permit ile özel staging'de kaldı.

Bu ilk ölçüm sonrasında sentetik logout ve düşük hızlı 50 tenant koşusu ayrıca yapıldı. Sürekli trafik 2× kabulü açık. Mevcut 600/dk global ve 120/dk IP limitleri ile rezervasyon API IP limiti korunur. Bu düşük yükte yeni admission değişikliği, tenant havuzu veya batch için ölçülmüş bir darboğaz çıkmadı. [50 tenant devam kanıtı](#50-tenant-düşük-yük-kabulü)

Ham kanıtlar `.local/mt11b-stg04-http.jsonl`, `.local/mt11b-stg04-host-remote.jsonl`, `.local/mt11b-stg04-site.jsonl`, `.local/mt11b-stg04-summary.json` ve `.local/mt11b-staging-final-result.json` içinde. HTTP ve host ham dosyalarının SHA-256 değerleri sırasıyla `ce51556bba3aadd123ea9a9e0ba9cb50706ba032b0a514274fbb2227db37e1e8` ve `609b46a944b77c166dcfa0b87b88258919868a9eb4776b20d2213b8a9464d483`.

#### 50 tenant düşük yük kabulü

Kullanıcı 10 tenant düşük yük ölçümünü kabul etti ve sonraki kademeyi sentetik logout koşuluyla onayladı. Koşu `3378d5c4-023d-4456-8994-6a8c7f5e1c7e`, aynı staging revision'ı ve platform permit'i kullanır. Başlangıç envanteri üç aktif tenant ve geçmiş kayıtlar dahil 34 kimlik gösterdi. 47 yeni kimlikle muhafazakâr toplam 81, süreç sınırı 128. Başlangıç serbest disk 21,06 GiB. Planlı yedek üç kalıcı tenant'ı kapsar.

**Logout geçti.** Önceki kanıtta yalnız logout öncesi CSRF GET isteği `ConnectionAbortedError` döndü. O istemci logout POST'a geçmedi. Yeni koşuda iki sentetik işletme sahibi login ve MFA tamamladı. Taze TLS bağlantısı üzerinden CSRF 200 ve logout 204 döndü, tenant'a ait uygulama cookie'si temizlendi. Temizlenmiş ve önceki cookie ile panel erişimi ayrı ayrı 401 döndü. Eski cookie ile geçerli bir sentetik randevu yazımı 401 döndü. Diğer tenant'ın kimlik ve haftalık randevu uçları 200 kaldı. PostgreSQL, A'da bir iptal edilmiş ve sıfır aktif oturum, B'de sıfır iptal edilmiş ve bir aktif oturum gösterdi. İki DB de 3.000 randevu ile kaldı. Ham kanıt `.local/stg04-50-logout-http.json` ve `.local/stg04-50-logout-proof-result.json` içinde.

**Kurulum ve yedek ölçümü.** İki logout fixture'ı dahil 47 sentetik tenant tamamlandı. Kontrol noktalarında toplam 5, 13, 23, 33, 42 ve 50 aktif tenant doğrulandı. Her sentetik tenant önceki koşudaki 500 kişi, 3.000 randevu ve 3.000 audit satırlı profili kullandı. Tenant başına provisioning 15,56–17,72 sn, medyan 16,26 sn ve toplam 764,33 sn sürdü. Seed 2,42–3,22 sn, medyan 2,60 sn ve toplam 123,05 sn. Dalga aralarındaki kaynak kontrolleri ve beklemeler bu işlem sürelerinin dışında. Son disk envanterinde 47 veritabanı 659,62 MiB, bunun içindeki kullanıcı indeksleri 138,04 MiB. Disk serbest alanı 21,06 GiB'den 20,33 GiB'ye indi ve rezerv korundu. Mevcut tenant başına DB, rol, credential ve key ring manifest doğrulaması kullanıldı.

Tek dolu sentetik tenant'a ait sıkıştırılmış PostgreSQL custom dump 756.895 bayt ve 0,30 sn sürdü. Planlı şifreleme, yükleme veya restore bu ölçüme dahil değil. 47 eşdeğer dump için yaklaşık 34 MiB ve 14 sn yalnız doğrusal dump tahmini. Planlı 06.30 TSİ yedeği üç kalıcı tenant ile sınırlı kaldı. Worker tek sentetik randevuyu 2.547 ms çalışma süresinde işledi. Vade ile doğrulanan expiry arasındaki süre 3.689 ms. Bu smoke kontrolünde uygulama worker kuyruğu yük altında çalıştırılmadı.

| Altı örnekli boşta pencere | 3 tenant | 50 tenant |
| --- | ---: | ---: |
| Staging / uygulama / tenant PostgreSQL RAM tepesi | 834 / 170 / 345 MiB | 988 / 193 / 502 MiB |
| VPS RAM tepesi, host kapasitesine göre | %60,36 | %57,15 |
| Staging / uygulama / tenant PostgreSQL ortalama CPU, bir vCPU'ya göre | %4,72 / %0,61 / %2,31 | %5,57 / %0,68 / %3,08 |
| VPS ortalama CPU, host kapasitesine göre | %10,26 | %9,13 |
| Staging CPU throttle | 0/481 periyot | 3/494 periyot, 17,60 ms |
| En çok PostgreSQL istemci / router idle / router aktif | 1 / 1 / 0 | 1 / 1 / 0 |
| Tenant PostgreSQL disk okuma / yazma / WAL artışı | 0 / 8.192 / 56 bayt | 0 / 7.049.216 / 232 bayt |

Boşta değerler kullanıcı trafiği olmadan, gözlem sorguları çalışırken alındı. 50 tenant örneği provisioning sonrasına denk geldi. Bu kapsamda swap ve OOM görülmedi. Kısa I/O penceresi uzun dönem disk yazımını temsil etmez.

**Dış HTTPS sonucu.** Kurulumda 50 tenant'ın katalog kimliği doğrulandı. Korunan üç tenant salt okunur kaldı. Koşuya özel iki Owner MFA ile giriş yaptı. Panel, personel, müsaitlik, iki randevu oluşturma (201), iki iptal (200) ve iki çapraz tenant okuma reddi (404) doğrulandı. Yazma ve worker smoke kontrolleri yük pencerelerinden önce yapıldı. İlk iki hazırlıkta ölçüm başlamadan yerel gözlemci faz onay dosyası oluşturulamadı. Gözlemcide eksik `O_CREAT` bayrağı giderildi ve hazırlık kayıtları saklandı. Uygulama kodu ve staging ayarları aynı kaldı.

| Dış HTTPS penceresi | 10 tenant başarı | 10 tenant p95 / p99 | 50 tenant başarı | 50 tenant p95 / p99 | 50 tenant kararı |
| --- | ---: | ---: | ---: | ---: | --- |
| 1,00 RPS erişim kontrolü | 40/40 | 213,79 / 248,60 ms | 50/50 | 214,06 / 258,43 ms | Her tenant'a tek erişim başarılı |
| 1,25 RPS dengeli | 250/250 | 210,87 / 246,34 ms | 162/164 | 208,33 / 221,08 ms | Kaldı. İki 429 ile durdu |
| 1,50 RPS ek yüklü | 300/300 | 209,74 / 248,05 ms | — | — | Ölçülemedi |
| Sağlıklı tenant p95 oranı | 1,177× | — | — | — | Ölçülemedi |

Dengeli pencere 1.250 planlı isteğin 164'ü ile durdu. İlk ve son örnek arasında 130,25 sn geçti. Gerçekleşen yaklaşık 1,23 başarılı RPS ve %1,22 HTTP hata oranı kaydedildi. 208,33 ms p95 ve 221,08 ms p99, kesilen pencerenin tamamlanan 164 isteğini ve 429 gecikmelerini içerir. Pencere p50/maksimum 145,83/295,57 ms. 1,00 RPS kontrolünde p50/maksimum 140,84/258,43 ms. 503 veya timeout yoktu. Tenant başına yeterli örnek oluşmadığı için gecikme yüzdelikleri veya 2× adalet kabulü verilmedi.

İlk 429'dan önceki 60 sn içinde aynı istemciden 75 HTTP isteği tamamlandı. Bunların 60'ı başarılı `public-booking` katalog, personel ve müsaitlik çağrılarıydı. İki ret müsaitlik ucundan geldi ve `Retry-After: 60` döndü. İş yükü aynı rota türünü arka arkaya dolaştığından 600/dk global ve 120/dk IP sınırının altında kalırken rezervasyon API'sinin IP başına 60/dk sınırına ulaştı. Yoğun aşama başlatılmadı. [Rezervasyon uçları](../../src/Server/Features/Scheduling/PublicBookingEndpoints.cs#L22) · [Kota sözleşmesi](../../src/Server/Features/Identity/IdentityStartupExtensions.cs#L324)

| Aktif pencere kaynakları | 10 tenant 1,25 RPS | 50 tenant 1,00 RPS | 50 tenant 1,25 RPS, kesildi |
| --- | ---: | ---: | ---: |
| Staging / uygulama / tenant PostgreSQL CPU ortalaması, bir vCPU'ya göre | %10,38 / %3,26 / %5,31 | %9,20 / %2,19 / %5,33 | %10,21 / %2,56 / %5,92 |
| VPS CPU ortalaması / RAM tepesi, host kapasitesine göre | %14,86 / %58,97 | %14,62 / %58,31 | %15,04 / %57,68 |
| Staging RAM tepesi | 922 MiB | 1.000 MiB | 996 MiB |
| Staging throttle | 7/1.926 periyot, 201,44 ms | 3/488 periyot, 33,37 ms | 6/1.314 periyot, 115,41 ms |
| Örneklenen en çok PostgreSQL router / runtime / istemci bağlantısı | 2 / 1 / 3 | 1 / 0 / 1 | 1 / 0 / 1 |
| Tenant PostgreSQL disk okuma / yazma / WAL artışı | 0 / 1.011.712 / 320 bayt | 598.016 / 167.936 / 0 bayt | 2.441.216 / 487.424 / 0 bayt |

50 tenant dengeli kesitte uygulama RAM tepesi 195 MiB, tenant PostgreSQL RAM tepesi 503 MiB. Staging 1 vCPU / 1.536 MiB kotasında en yüksek pencerede 1.000 MiB, yaklaşık %65. CPU %70 ve RAM %75 sürekli hedeflerinin altında kaldı. Swap ve OOM sıfır, boş alan en az 20,32 GiB. Bağlantı sayaçları anlık örneklemdir. Sunucu dengeli kesitte 333 mantıksal platform edinimi, dört fiziksel platform açılışı ve 162 fiziksel tenant açılışı kaydetti. p95 değerleri sırasıyla 0,37 ms, 16,69 ms ve 16,77 ms. Global, tenant ve platform admission p95 değerleri 0,002 ms ve altında. Kısa kesitte kaynak baskısı görünmedi.

47 fixture güvenli akışta `Maintenance → Archived → Completed` aşamalarını tamamladı. DB, özel rol, credential ve key ring temizliğini manifest doğruladı. Geçici ölçüm dosyaları ve istemci anahtarı temizlendi. Üç kalıcı tenant'ın parmak izleri, DB/volume sınırları, dokuz korunan container ve operasyon profili son kontrolde eşleşti. Yetkili readiness 200, yetkisiz dış HTTPS 403 ve tanıtım HTTPS 200. Aynı staging revision'ı ve yalnız platform permit'i kullanılıyor. Yedekleme hedefleri üç kalıcı tenant ve zamanlayıcı etkin. Son yedek 7 Aralık'ta doğrulandı, sıradaki çalışma 8 Aralık 06.30 TSİ. [Staging işletim sözleşmesi](../OPERATIONS.md)

**Karar.** 50 tenant kurulumu, sentetik logout, düşük hızlı erişim ve ölçülen kaynak marjı kabul edildi. 50 tenant 1,25 ve 1,50 RPS, 100 tenant ve izole 20/50 RPS yeniden ihtiyaç oluşana kadar ertelendi. Yük testi tekrar açılırsa mevcut IP ve rota kotaları planda önceden doğrulanır. Daha büyük bir ölçümden önce süreçte kullanılan tenant kimlikleri, PostgreSQL, yedek ve disk marjı yeniden bütçelenir. Sürekli yüksek yükte 2× ve production kabulü açık. [Güncel pilot öncelikleri](MT12.md)

Ham dosyalar `.local/stg04-50-http.jsonl`, `.local/stg04-50-host-remote.jsonl`, `.local/stg04-50-summary.json` ve `.local/stg04-50-observe-result.json` içinde. HTTP ve host dosyalarının SHA-256 değerleri sırasıyla `a6c864dceeba9f1d1bbf7048dc24e5dd454cb081c7bed1bc3e599cc11c563145` ve `af0b25911bb6470d71fb1823c170bd5420115a0723cb6f8e31e31adb51d3c86c`.
