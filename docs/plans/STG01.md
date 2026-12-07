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

MT06'nın üç dinamik oturum koşulu açık ve zorunlu kalır. Restore karantinası korunur. Ayrıca staging TLS ve proxy yetkisi, doğrudan bağlantı reddi, gerçek egress, aynı-origin XSS, Operatör ayrı MFA ve anahtar/credential geri yüklemesi kabul edilmelidir. Gerçek kullanıcı açılışı bu kapılardan sonra değerlendirilir.

### STG03 Coolify ve günlük yedek

Coolify 4.7.10, ham Compose dosyasını çalıştırmadan önce değişken içeren bind kaynaklarını reddeder. `deploy/compose.coolify-staging.yaml` bu altı kaynak için staging sunucusundaki sabit yolları, ortak cgroup sınırını ve mevcut iç ağ adreslerini kullanır. Taşınabilir `deploy/compose.staging.yaml` yerel ve CI provası için korunur. `python3 -B tests/Deployment/verify_stg03_compose.py`, onaylı staging ayarlarıyla iki Compose çıktısının eşitliğini denetler.

Coolify kaynak UUID'si, `firma-randevu-stg01` Compose proje adı, iki PostgreSQL volume'u ve özel ingress korunur. Raw Compose'un varsayılan Git ve volume doğrulamaları geçerli kalır. İş `pull_policy: never` ile onaylanan commit için yerelde hazırlanıp kimliği doğrulanan imajları kullanır. Yeni deployment öncesi aynı commit'teki checkout ve imajlar hazırlanır. Önceki çalışan imajlar ve checkout geri dönüş için korunur. Deploy sırasında profil güncellenmeden CLI işlemleri başlatılmaz. Dört yeni container'ın sahiplik, health, cgroup, mount ve imaj revision değerleri ile PostgreSQL cluster ve ağ kimlikleri doğrulandıktan sonra `operations.json` atomik güncellenir ve mevcut `staging_operations.py` doğrulaması çalıştırılır. Otomatik ve preview deploy kapalı kalır.

`firma-randevu-stg03-backup.timer` her gün 06.30 TSİ’de `firma-randevu-stg03-backup.service` servisini başlatır. Servis mevcut staging profilini ve FRBK01 aracını kullanır. Platform, ayrı Operatör Identity ve doğrulanmış tüm aktif tenant DB’leri kapsanır. Staging operasyon kilidi yedek ve migration'ın çakışmasını engeller. Servis payı 512 MiB ve 0,5 vCPU, ortak staging sınırı 1.536 MiB ve 1 vCPU. Tanıtım ve Coolify görevleri çalışırken yedek başlamaz. Kimlik ve erişim dosyaları sunucuda kalır. Servis, şifreli dosyaların Drive’dan okunarak SHA-256 ile doğrulandığı setleri tamamlanmış sayar. Başarılı son yedi günlük set ve son dört başarılı haftadan birer set tutulur. Saklama işlemi yalnız tamamlanmış staging kayıtlarının tanıdığı dosyaları çöp kutusuna taşır. Başarı ve güvenli hata kaydı `journalctl -u firma-randevu-stg03-backup.service` üzerinden izlenir. Kurtarma anahtarları Drive arşivinden ayrı korunur.

## STG04 kapasite planı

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

Kısmi kabul ve exact-head CI sonrasında onaylı main revision'ı önce havuzsuz doğrulanır. Yeni revision'a bağlı izinle yalnız platform havuzu açılır. Üç korunan tenant salt okunur referans sağlar. Oluşturma, iptal, panel oturumu ve sentetik worker işlemleri yalnız koşuya ait yedi fixture'ı kullanır. Yetkili dış HTTPS'te dengeli ve yoğun tenant ek yükü ayrı ölçülür. Sağlıklı tenant programı korunur. Mevcut ingress limitleri ile kaynak ve sağlık durma koşulları geçerlidir. 2× adalet eşiği ayrıca raporlanır. 20/50 RPS izole backend ile 50/100 tenant sonraki onaylara bağlıdır.
