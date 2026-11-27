# Manuel pilot dağıtımı ve migration

İlk hedef panel.firmarandevu.com. Firma başına uygulama, PostgreSQL, bağlantı, yedek ve kilit ayrımı korunur. Merkezi operatör kurulumu gerekmez.

## Akış

1. Başarılı main push CI'ı, tam commit SHA için EF Core migration envanterini, bitişik aralıkların SQL'ini ve grants dosyasını hazırlar. Bekleyen model farkı, eksik artifact veya sağlama toplamı hatası geçişi durdurur. Taban en az 38 olmalıdır. Yeni pilot veritabanı kurulumunda mevcut işletim prosedürü uygulanır.
2. İsteğe bağlı GHCR işi aynı SHA'dan linux/amd64 imajı yayınlar ve registry digest'ini kaydeder. Pilot mevcut Git tabanlı Coolify Dockerfile yöntemini kullanır. Coolify build'i tam commit üzerinden doğrulanır. GHCR imajının digest'iyle eşitliği varsayılmaz.
3. Operatör VPS'te `fr-release` hesabıyla komutu başlatır. Komut başarılı main push CI koşusunu, güncel tam SHA'yı ve o koşunun süreli arşivini GitHub'dan doğrular. Arşiv adı, SHA-256, izin verilen dosya adları, manifest ve SQL hash'leri doğrulanır. Dağıtım paketi komut sırasında yeniden indirilir. GitHub Actions yalnız CI ve paket üretimini yapar. Üretim işlemleri host ve veritabanı kilitleriyle sıralanır.
4. Dağıtım hesabı şifreli ve boyutu sınırlı dosya sistemine PostgreSQL yedeği alır. Ayrı hesap ve ağsız systemd servisi yeni bir PostgreSQL kümesine restore eder. Servis geçici kümeyi sınırlı RAM diskinde tutar, arşivi aynı diskten salt okunur okur ve aynı bekleyen SQL, grants, geçmiş ve yetkileri doğrular. Taze kanıt özetinden sonra arşiv `.dump` olur. Başarısız veya yarım arşiv `.partial` kalır. Yedek veya bağlantı bilgileri GitHub artifact/loglarına yüklenmez.
5. Üretim transaction'ı PostgreSQL advisory lock alır. Aynı oturumda hedef DB kimliği ve tam başlangıç geçmişi yeniden doğrulanır. Bekleyen SQL ve grants aynı transaction'da çalışır, şema ve temel haklar ile sonuç geçmişi doğrulanır ve commit edilir. SQL yöntemi, incelenebilir EF içeriğini veri ve yetki doğrulamasıyla atomik tutar. Transaction dışında çalışan operasyonlar desteklenmez. Bekleyen migration yoksa yalnız doğrulama yapılır. Migration içermeyen bir yetki değişikliği ayrı onaylı işletim işlemi gerektirir.
6. Coolify Git SHA pinlenir, bir kez deploy istenir. Dönen UUID izlenir. Dış HTTPS üzerinden readiness'in kaynak SHA, firma ve migration alanları, ana sayfa ve rezervasyon katalog API'si doğrulanır. Son DB geçmişi tekrar okunur. Katalog kontrolü sentetik veya pilot için test edilmiş, aktif rezervasyon rotası gerektirir.
7. Bağlantı ve komut zaman aşımı ile sınırlı okuma tekrarları vardır. Deploy yazma isteği belirsizse otomatik tekrar edilmez. İlk üretim transaction'ından önce `incomplete.json` yazılır. Sonraki bir hata, yeni release'leri operatör uzlaştırmasına kadar durdurur.

[EF Core SQL dağıtımı](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying) · [Coolify API yetkileri](https://coolify.io/docs/api/permissions)

## Migration politikası

`deploy/release-migrations.json` her geçiş için inceleme kararını, gerekçeyi ve incelenen içeriğin SHA-256 değerlerini taşır. Up ve Designer dosyaları bu sırayla birleştirilir. EF'nin `--no-transactions` ile ürettiği bitişik SQL ve grants ayrı hash'lenir. Hash girdileri BOM'suz, LF UTF-8 metindir. Politikası bulunmayan veya hash'i uyuşmayan bekleyen migration manuel akışta da durur.

- `expand` için Up ve Designer, etkilenen veriler, kilitler, yeni constraint ve default'lar, grants, API sözleşmeleri, iki sürümün eşzamanlı yazıları ve worker'ları birlikte incelenir. Eski ve yeni imaj ayrı ayrı genişletilmiş şemada sınanır. Pilot komutu bu sınıf için de bakım ve onay ister.
- `maintenance` silme, yeniden adlandırma, eski sürümü bozan constraint veya yetki, uyum kanıtı eksik değişiklikler ve birden fazla bekleyen migration içindir. 39–43 bu sınıftadır. Kaynak, tam migration geçmişi, doğrulanmış yedek, yazıcıların durduğuna ilişkin bakım kontrolleri ve sürüme özel açık onay gerekir.
- Genişlet → taşı → daralt. Uyumlu kolon/tablo eklemesi önce gelir. Backfill ayrı, ölçülü ve tekrar güvenli iş olarak yürütülür. Her iki sürümün okuyup yazabilmesi sağlanır. Eski imaj kullanım dışına alındıktan sonra silici adım ayrı bakım sürümünde uygulanır.

Readiness tam gerekli migration dizisini veya runner'ın aynı migration transaction'ında DB kataloğuna kaydettiği eski → yeni uyumluluk geçişini kabul eder. Kayıtsız ileri şema 503 döner. Bakım geçişi compatibility işaretini kaldırır. Runner tam hedef diziyi zorunlu tutar. Readiness bütün şema sapmalarını veya worker yazılarını engellemez. Bakımda eski uygulama tüm replikalarıyla durdurulur.

### 39 → 40 çalışan izinleri

`20261119051909_StaffAccountPermissions` mevcut davetlere nullable `PermissionTokenHash` ve `StaffPermissions = 0` ekler. Çalışan izinleri ve izin denetimi için ayrı, başlangıçta boş tablolar eklenir. Yeni imaj 39'da readiness 503 verir. Eski imaj yeni davetlerin izinlerini aktaramaz ve yeni personel MFA davranışını uygulamaz. Eski uygulamayı yeni şema açılmadan önce tüm yazıcılarıyla durdurun. Geçiş sonrasında sorun olursa uyumlu şema 40 imajı veya ileri düzeltme kullanın. Migration `Down`, izin kaydı, izin denetimi veya izinli davet varsa PostgreSQL hatasıyla durur. Dağıtım akışı `Down` çağırmaz.

### 40 → 43 çalışan randevu denetimi

41 ve 42, `CK_AppointmentAudits_Kind` kısıtını değiştirerek çalışan oluşturma, onaylama, iptal, tamamlandı ve gelmedi denetim kayıtlarını kabul eder. Mevcut kayıtlar ve aktör kısıtı korunur. Grants dosyası aynı kalır. Release denetim tablolarına yalnız okuma ve ekleme yetkilerini, randevu sürümü ve zaman bloğu durumunda da gerekli sütun güncelleme yetkilerini doğrular.

43, `StaffMoved` denetimini ve önceki çalışan ile zaman bilgisini ekler. Var olan taşıma kayıtlarında yeni sütunlar boş kalır. Yeni CHECK kısıtı iki değerin beraber ve gerçek bir değişikliği temsil etmesini ister. Eski indeksin yerini önceki durum kaydı bulunan satırlara özel benzersiz indeks alır. Mevcut tablo düzeyi grants yeni sütunlar için yeterlidir. Release taşıma kayıtlarında yalnız okuma ve ekleme, zaman bloklarında ilgili sütun güncellemelerini doğrular.

DDL adımları tablo kilidi, mevcut satırların doğrulanması ve indeks oluşturma gerektirir. Eski uygulama yeni denetim türlerini eksik gösterir. Bekleyen adımlar aynı bakım transaction'ında işler. Hedef 43 ise şema 39'dan 40–43, şema 40'tan 41–43, şema 42'den yalnız 43 uygulanır. `Down` yeni denetim veya taşıma snapshot kaydı varsa durur. Hata sonrası önceki imajı ancak mevcut şemada ve denetim semantiğinde uyum kanıtıyla kullanın.

## Pilot etkinleştirme kontrol listesi

- [ ] Main branch koruması, zorunlu CI ve release kodu/politikası için yetkili inceleme. Başarılı main push koşusunun kimliğini, tam SHA'yı ve 14 gün saklanan `release-<SHA>` paketini kaydedin.
- [ ] `fr-release` ve `fr-restore` ayrı sistem hesaplarıdır. VPS, GitHub Actions'a kaydedilmeden kullanılır. Üretim sırları VPS'te kalır. Yalnız tek özel depoya erişen süreli bir fine-grained token veya GitHub App kurulum token'ı için `Actions: read` ve `Contents: read` verin. Coolify'ın özel repo erişimi için mevcut ve ayrı kaynak kimliğini doğrulayın.
- [ ] `COOLIFY_TOKEN` yalnız pilot uygulama UUID'si için read, deploy ve SHA pinlemek için write yetkisine sahip olur. Token ile uygulama ve dağıtım kuyruğu okumayı ayrıca sınayın. Kaynak kapsamı sağlanamazsa pilotu durdurun. GitHub ve Coolify token'larını `/etc/firma-randevu/gh-token` ve `/etc/firma-randevu/coolify-token` altında `fr-release` hesabına özel, tek satırlı 0600 dosyalarda saklayın. Yenileme ve iptal sorumlusunu belirleyin.
- [ ] Linux, systemd, cgroup v2, Python 3.11+, gh, sudo, util-linux, güncel CA sertifikaları ve kaynakla aynı patch PostgreSQL 18 sunucu/istemci araçları gerekir. `psql`, `pg_dump`, `pg_restore`, `postgres`, `initdb` ve `pg_ctl` erişimini doğrulayın. Paket kurulumunda varsayılan PostgreSQL cluster'ının açılmasını engelleyin. Dağıtım ve restore hesaplarını Docker grubuna eklemeyin.
- [ ] Release hesabından GitHub ve Coolify'a HTTPS, yalnız hedef DB'ye özel ağ üzerinden PostgreSQL TLS erişimi gerekir. DB portunu internete açmayın. Sertifika zincirini ve DNS adını `verify-full` ile doğrulayın. Restore hesabı ağ erişimi olmadan çalışır.
- [ ] Ayrı ve superuser olmayan release login'i yalnız pilot DB'ye bağlanır ve NOLOGIN `migration_owner` rolünü kontrollü biçimde kullanır. DBA mevcut database, public şeması ve migration nesnelerinin sahipliğini inceler. Boş veritabanı için tasarlanan `production-provision.sql` mevcut pilotta çalıştırılmaz. `pgpass` ve servis dosyası 0600 olur. Pilot bağlantısı için aşağıdaki Docker rota kurulumu kullanılır.
- [ ] Yetkili operatör doğru hedefe DB düzeyinde `app.release_instance` kimliğini kaydeder. Kişisel veri içermeyen bu kimlik, Coolify `Release__Instance` ve `pilot.json` ile eşleşir. Migration transaction'ındaki grants, `app_user` için geçmişten yalnız `MigrationId` okumasını ekler. DDL ve geçmiş yazma yetkileri kapalı kalır.
- [ ] Operatör DBA yetkisiyle yalnız `GRANT SET ON PARAMETER "app.release_compatibility" TO migration_owner` verir. Release login'i superuser olmadan onaylı geçişi katalogda kaydedebilir.
- [ ] Yedek dizini şifreli ve özel, durum dizini özel olur. Her ikisi 0700. Restore RAM kotası, gerçek veritabanı ve WAL boyutuna göre ölçülür. Runner swap alanı kapalı veya şifreli olur. Host dışı kopyalama, saklama, boş alan alarmı ve DB dışındaki kalıcı dosyalar, Data Protection anahtarları ve config mevcut yedek planına dahildir. Tam felaket kurtarma provası ayrı ortamda, dış gönderimler kapalıyken yapılır.
- [ ] Örnek Coolify hedefi `mtpilotexampleapp`, verilen repo/main, Dockerfile build, kök bağlam, `/deploy/Dockerfile`, iç port 8080. Git auto-deploy, preview ve rakip tetikleyiciler kapalı. `SOURCE_COMMIT` build aşamasında kullanılabilir. Kalıcı volume ve runtime sırları korunur. Healthcheck `/health/ready` kullanır. PATCH SHA sabitleme, deploy ve izleme API yanıtları önce sentetik Coolify kaynağında doğrulanır.
- [ ] Bakım onayı için root'a ait, `fr-release` hesabının yazamadığı dizine `<revision>.json` konur. Alanlar `instance`, `revision`, doğrulanmış `manifest_sha256`, `maintenance: true` ve en fazla dört saat geçerli saat dilimi ofsetli `expires_at`. Onayı vermeden önce manifestteki tam geçmişi, hedef migration'ı ve firma/DB kimliğini kontrol edin. Tüm yazıcıları durdurun ve bakım boyunca diğer DB istemcilerinin yeniden bağlanmasını engelleyin. Komut yedek öncesinde ve transaction içinde açık oturumları kontrol eder.

[Artifact API yetkileri](https://docs.github.com/en/rest/actions/artifacts#download-an-artifact) · [GitHub App kurulum token'ı](https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-an-installation-access-token-for-a-github-app)

### Aynı VPS için restore kurulumu

1. Ayrı onay ve izole Linux kabulünden sonra root, boyutu sınırlı şifreli ayrı dosya sistemini `/var/lib/firma-randevu-rehearsal` altında bağlar. Bağlı dosya sistemi yoksa işlem durur. Yedek, geçici girdi ve sonuç dizinleri için bu mount kullanılır. Arşiv için 512 MiB üst sınır, yeni iş öncesi 1 GiB boş alan eşiği ve başarısız `.partial` dosyalarına saklama politikası vardır. Host dışı yedeklemeyi ayrıca doğrulayın.
2. Onaylı main SHA'dan `production_release.py`, `release_restore.py`, `release_capacity.py` ve `release-schema-check.sql` dosyalarını root sahipliğinde, kullanıcı yazmasına kapalı `/opt/firma-randevu/` altına kurun. `pilot.json` ve `approvals/` root sahipliğinde, `fr-release` tarafından okunabilir ve yazılamaz olur. Restore servisi ve sudoers kuralı sabit dosya adlarıyla kurulur. İşletim hesabına genel sudo verilmez.
3. `deploy/systemd/` altındaki sysusers, tmpfiles, unit ve sudoers dosyalarının kurulum hedefleri sırasıyla `/etc/sysusers.d/firma-randevu.conf`, `/etc/tmpfiles.d/firma-randevu.conf`, `/etc/systemd/system/firma-randevu-restore.service` ve `/etc/sudoers.d/firma-randevu-restore`. Root, `systemd-sysusers` ve bağlı dosya sistemi üzerinde `systemd-tmpfiles --create` çalıştırır. Sudoers dosyasını 0440, diğerlerini 0644 tutun. `visudo -cf` ve `systemd-analyze verify` kontrollerinden sonra `daemon-reload` çalıştırın. Birimi boot için etkinleştirmeyin. Çağıran hesabın yalnız sabit restore servisini başlatabildiğini doğrulayın.
4. Restore hesabı yalnız Unix soketi kullanır. Üretim DB soketi, Docker socket'i, yedek dizini ve yapılandırma sırlarına erişimi kapalıdır. Servis bütçesi 0,75 vCPU, 512 MiB bellek baskısı eşiği, 768 MiB sert bellek tavanı, 64 görev, sıfır swap ve 384 MiB geçici çalışma alanıdır. Geçici alan bellek tavanına dahildir. Yedek ve WAL projeksiyonu bu alana sığmıyorsa kota aşımı geçişi durdurur. Daha büyük disk tabanlı prova ayrıca tasarlanıp ölçülür.
5. İlk yoğun saat ölçümü için normal bir Linux hesabıyla `python3 -B deploy/release_capacity.py --samples 120 --interval 30` kullanın. Araç JSON satırlarını stdout'a verir ve DB/Docker/Coolify çağırmaz. `MemAvailable`, sistem diski ve CPU eşiğini release ayrıca kontrol eder. Raporu tanımlı web p95/5xx ve disk gecikmesi gözlemleriyle karşılaştırın. Başlangıçta 2 vCPU, 1536 MiB kullanılabilir RAM ve 10 GiB sistem diski rezervi gerekir. Bu kapılar anlık değerlendirme yapar. Kaynak DB'deki dump I/O'su ve Coolify build yükü için yoğun saat provası ayrı gerekir.

### Pilot PostgreSQL Docker rotası

Release komutu `postgres_route` ayarı `docker` olduğunda, root tarafından izin verilen tek çalışan konteynerin tek ağdaki IPv4 adresini okur. Adres yalnız o çalışma için libpq'ya `PGHOSTADDR` olarak verilir. Profildeki `host` ise `verify-full` sertifika adı ve `pgpass` anahtarıdır. Docker IP'si profil dosyasına yazılmaz. DNS erişimi olan mevcut kurulumlar varsayılan `dns` moduyla devam eder.

1. Root, onaylı main SHA'dan `deploy/resolve-postgres-route.py` dosyasını `/opt/firma-randevu/resolve-postgres-route.py` olarak `root:root` ve 0755 ile kurar. Kurulum ağacı ve üst dizinler `fr-release` hesabına yazılabilir olmamalıdır. `deploy/systemd/firma-randevu-postgres-route.sudoers` dosyasını `/etc/sudoers.d/firma-randevu-postgres-route` olarak `root:root` ve 0440 ile kurun. Etkinleştirmeden önce `visudo -cf` ile doğrulayın. Kural yalnız bu komutu argümansız çalıştırır.
2. Root, `/etc/firma-randevu/postgres-route.json` dosyasını `root:root` ve 0600 ile oluşturur. Örnek içerik `{"container":"mtpilotexampledb","network":"mt-pilot-database"}` olur. `/usr/bin/docker` ve yerel Docker soketi root yardımcı komutunun bağımlılıklarıdır. `fr-release` hesabının Docker grubu, soket veya genel sudo erişimi olmadığını doğrulayın. Ağda PostgreSQL'e yerel bridge üzerinden ulaşılabilmeli. Host port yayını gerekmez.
3. `pilot.json` içinde `"postgres_route": "docker"` ayarlayın. `pg_service.conf` içindeki `[fr-release]` profili aşağıdaki biçimde olmalı. Eski statik `hostaddr` satırını kaldırın. Dosyadaki port 5432 olarak kalır. `sslrootcert` operatörün doğruladığı, güvenilir PostgreSQL CA dosyası olmalıdır.

~~~ini
[fr-release]
host=mtpilotexampledb
port=5432
dbname=firma_randevu
user=fr_release_login
sslmode=verify-full
sslrootcert=/etc/firma-randevu/postgres-ca.pem
~~~

4. Pasif bağlantı kontrolünden önce `pgpass` girdisinin `mtpilotexampledb:5432:firma_randevu:fr_release_login:<parola>` yapısında olduğunu doğrulayın. İlk alan sertifika adıdır. Parolayı komuta, terminal çıktısına veya repoya taşımayın. libpq için paroladaki ters eğik çizgi ve iki nokta karakterleri ters eğik çizgiyle kaçırılır.
5. Coolify API yerel HTTPS geçidi ise `coolify_api` alanına `https://127.0.0.1:<gecit-portu>/api/v1`, `coolify_ca_file` alanına bu geçidi imzalayan CA'nın root yönetimindeki okunabilir PEM yolunu yazın. Geçidin sertifikasında `IP:127.0.0.1` SAN olmalıdır. PostgreSQL ve geçit farklı CA'lar kullanıyorsa ayrı dosyalar gerekir. Bu CA yalnız Coolify API çağrılarına uygulanır. Genel site ve readiness kontrolleri normal HTTPS güven zincirini kullanır.

Kurulumdan sonra root oturumunda aşağıdaki salt okunur kontrolü çalıştırın. Beklenen çıktı pilot DB adı, release login'i ve `t` değeridir. Çalıştırıcı ayrıca migration öncesinde DB'ye kayıtlı firma kimliğini, rol üyeliğini, geçmişi ve bakım oturumlarını doğrular.

~~~bash
sudo -u fr-release -- /usr/bin/python3 -EBs - <<'PY'
import json
from pathlib import Path
import sys

sys.path.insert(0, "/opt/firma-randevu")
from production_release import Database, postgres_environment

config = json.loads(Path("/etc/firma-randevu-mt/pilot.json").read_bytes())
env, _ = postgres_environment(config)
db = Database([], "", env)
print(*db.run("SELECT current_database(), session_user, ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid();",
              "Salt okunur PostgreSQL TLS kabulü"))
PY
~~~

Konteyner aynı ad ve ağla yeniden oluşturulursa sonraki release yeni IP'yi alır. Çalışma sırasında konteyner veya adres değişirse release kontrolü durur. `incomplete.json` varsa aşağıdaki kurtarma sırasını izleyin. Yeni isim, ağ veya CA ile değişiklik planlandıysa root rota ayarını, TLS adını, CA'yı ve `pgpass` eşleşmesini birlikte güncelleyin. DNS veya port yayını eklemeden önce salt okunur kontrolü tekrarlayın.

VPS'teki `/etc/firma-randevu-mt/pilot.json` için örnek

~~~json
{
  "instance": "<rastgele-firma-kimligi>",
  "database": "firma_randevu",
  "coolify_api": "https://127.0.0.1:<gecit-portu>/api/v1",
  "coolify_ca_file": "/etc/firma-randevu/coolify-gateway-ca.pem",
  "coolify_app": "mtpilotexampleapp",
  "site": "https://pilot.example.test",
  "postgres_route": "docker",
  "pgservicefile": "/etc/firma-randevu/pg_service.conf",
  "pgpassfile": "/etc/firma-randevu/pgpass",
  "state_dir": "/var/lib/firma-randevu-release",
  "backup_dir": "/var/lib/firma-randevu-rehearsal/backups",
  "approval_dir": "/etc/firma-randevu/approvals"
}
~~~

## İlk pilot ve hata halinde

1. Sentetik Coolify ve yedekten geri yükleme kabulünü, VPS yoğun saat ölçümünü ve şifreli host dışı yedeği inceleyin. Koşu kimliği ve tam SHA ile aşağıdaki `fetch` komutunu çalıştırın. Çıktıdaki migration, manifest özeti ve paket içeriğini onayla eşleştirin. Bu adım GitHub'dan okur ve yalnız inceleme dizinine dosya yazar.
2. İlk geçişten önce ayrı onay alın. Pilot firma kimliğini, çalışan imajı, başlangıç migration geçmişini, bakım saatini, uygulamayı durduracak operatörü ve geri dönüş sahibini kaydedin. Bakımda trafiği ve tüm yazıcıları durdurun. DB bağlantılarını boşaltın ve bakım boyunca yalnız release hesabına erişim verin. Root onay dosyasını hazırladıktan sonra aşağıdaki `release` komutunu bir kez çalıştırın. Başarılı sonuçtan sonra tam SHA, migration, readiness ve rezervasyon akışını kontrol edin. Owner/MFA, sonuç bağlantısı, WhatsApp ve SMTP kontrollerini pilot için izin verilen hesap ve gönderimlerle tamamlayın. Ardından normal erişimi geri verin.
3. Bir hata sonrası release kuyruğunu durdurun ve özel durum dizinindeki `incomplete.json` kaydını koruyun. `db_transaction` aşamasında gerçek geçmişi beklenen önceki ve sonraki listeyle karşılaştırın. Bağlantı kaybı commit sonucunu belirsiz bırakabilir. Geçmiş ayrışmışsa işlem kapalı kalır. `db_confirmed` aşaması commit'in döndüğünü gösterir ve Coolify isteği başlamamıştır.
4. `coolify_request` aşamasında isteğin API tarafından alınıp alınmadığı belirsiz olabilir. Yeni POST göndermeden önce uygulama UUID'si ve sabitlenen SHA ile Coolify kuyruğunu ve dağıtım geçmişini okuyun. `coolify_deployment` aşamasında kaydedilen deployment UUID'sini sorgulayın. Gerçekte çalışan SHA, readiness ve katalog sonucunu DB geçmişiyle eşleştirin. Pipeline commit edilmiş bir migration için SQL'i yeniden oynatmaz.
5. Genişletici geçişten sonra eski imajı yalnız mevcut şemada iki sürümün uyumluluğu kanıtlandıysa çalıştırın. Silici geçişte bakım ve yazım engeli sürer, mevcut şemayla uyumlu imaj veya ileri düzeltme hazırlanır. Çalışan imaj ve DB geçmişi uzlaştırıldıktan sonra olay kaydını arşivleyin. Önceki yedeği yalnız ayrı hedefe geri yükleyerek doğrulayın. Canlı restore ancak sonradan yapılan müşteri yazıları uzlaştırılırsa ve veri kaybı için açık onay alınırsa değerlendirilir.

### Operatör komutları

`CI_RUN` ve `REVISION` değerlerini başarılı main push koşusundan alın. Yeni bir özel inceleme dizini seçin. Token dosyalarının satır sonuyla bittiğini doğrulayın ve shell trace'i kapalı tutun. İlk komut bakım dışı da çalıştırılabilir. İkinci komut yalnız onaylı bakım adımı içindir.

~~~bash
sudo -u fr-release -- /bin/bash -c '
  set -eu
  IFS= read -r GH_TOKEN </etc/firma-randevu/gh-token
  export GH_TOKEN
  exec python3 -EBs /opt/firma-randevu/production_release.py fetch \
    --ci-run "$1" --revision "$2" --directory "/var/lib/firma-randevu-release/review-$2"
' -- "$CI_RUN" "$REVISION"

sudo -u fr-release -- /bin/bash -c '
  set -eu
  IFS= read -r GH_TOKEN </etc/firma-randevu/gh-token
  IFS= read -r COOLIFY_TOKEN </etc/firma-randevu/coolify-token
  export GH_TOKEN COOLIFY_TOKEN
  exec python3 -EBs /opt/firma-randevu/production_release.py release --ci-run "$1" --revision "$2" \
    --config /etc/firma-randevu-mt/pilot.json
' -- "$CI_RUN" "$REVISION"
~~~

[İşletim rehberi](OPERATIONS.md) · [ADR-016 ve mimari karar](adr/016-controlled-production-release.md) · [ADR-015 ve SMS geçişi](adr/015-legacy-sms-schema-retirement.md)
