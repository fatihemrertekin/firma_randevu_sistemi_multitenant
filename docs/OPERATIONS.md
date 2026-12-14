# OPERATIONS — Kurulum, işletim ve büyüme

Multi-tenant production taslağı ve işletim sınırı [MT12-A](plans/MT12.md#mt12-a--production-çalışma-profili) bölümünde. Aşağıdaki P06/P13 kurulum ve release yönergeleri single-tenant akışına aittir.

P13 güncel işletim sözleşmesi: SMS/Netgsm, SMS OTP ve eski SMS gönderim worker'ları kaldırıldı. Ayrıntı [P13](plans/P13.md) ve [WhatsApp manuel kurulum](whatsapp-setup.md) içindedir. Tarihsel P04/P05 belgeleri eski sürümün kanıtını tutar; yeni sürüme SMS ayarı ekleme talimatı değildir. Bu görev production/ana8080 DB'sinde migration veya deployment yapmadı.

## 1. Kurulum ve kapasite

Rezervasyon mesajlaşmadan bağımsızdır. `PublicBooking:AccessEnabled=true` varsayılanı müşteri sonuç/iptal bağlantısını çalıştırır; bu kapı SMS doğrulaması değildir. WhatsApp feature/dispatch başlangıçta false kalır. Kimlik/MFA/operatör kurtarma ve firma başına ayrı DB, sır, anahtar ve ağ sınırları korunur.

İleri geçişte hedef firmayı, migration geçmişini ve yedeği doğrula. Eski uygulama ve worker'ları durdur. Yetkili rolle yalnız onaylanmış migration aralığını, ardından aynı commit'teki `deploy/app-user-grants.sql` dosyasını uygula. Şema ve hakları doğruladıktan sonra uyumlu imajı aç. `20261110201338_RemoveLegacySmsInfrastructure` eski SMS tablolarını kalıcı olarak kaldırır. [ADR-015](adr/015-legacy-sms-schema-retirement.md) kapsamı ve geri dönüş koşullarını açıklar.

Onay gerektiren pilot CI/CD akışı ve etkinleştirme koşulları [üretim release rehberinde](PRODUCTION-RELEASE.md) yer alır.

Restore sırasında uygulama ve gönderimler kapalı kalır. Firma, DB, DP anahtarları ve konfigürasyonu doğrulandıktan ve onaylı migration ile grants uygulandıktan sonra migration rolüyle `psql -v ON_ERROR_STOP=1 -f deploy/Invalidate-RestoredPublicAccess.sql` çalıştır. Betik müşteri erişim token ve oluşturma kanıtını, WhatsApp bağlantı/nesil/izin/challenge ve işlerini geçersizleştirir. Randevu ve iptal denetim geçmişi korunur. WhatsApp ancak yeni bağlantı, güncel tarife, Owner onayı ve yeni müşteri kanıtıyla açılır. Ham restore otomatik algılanmaz.

Eski SMS/HMAC arşivlerini kendi sabit sürümünün araçları ve kapalı gönderimle ayrı ortamda doğrula. Onaylı ileri geçişi bu restore kopyası üzerinde yap. Güncel sentetik kurtarma aracı kapalı WhatsApp ayarlarıyla çalışır. Rezervasyon kota olayları telefon/IP SHA-256 özeti ve zaman tutar. Günlük ve 15 dakikalık kontroller kalıcıdır. Kota kayıtlarının saklama süresi ayrı planlanır.

- Yerelde geliştir; VPS'i pilotta aç. 4 GB deneme, Coolify+ayrı DB süreçleri için 8 GB sınıfı üretim adayıdır; kapasite garantisi değildir. Firma sayısını yük testiyle belirle: RAM/CPU/disk, DB bağlantısı, p95 gecikme, kuyruk.
- Tek Compose şablonu ve tekrar güvenli kurulum komutu: firma/domain/sırlar → servis/migration/sağlık sonucu. CPU/RAM/log/disk sınırı ve yanlış firma kaynağını silmeme kontrolü. Coolify ortak proxy ağı izolasyon kanıtı değildir.
- SSH anahtarı, firewall, güncelleme; yönetim paneline kısıtlı erişim/MFA. Docker/panel tüm hostu etkiler. Web portları açık, DB iç ağda; uptime alarmı host dışında.

## 2. Dağıtım ve yükseltme

- CI imajını digest ile test → pilot → diğerlerine sırayla dağıt. Migration başlangıçta otomatik değil; yedek sonrası tek kontrollü iş. Silici değişimde genişlet/taşı/daralt. İmaj rollback'i DB uyumu ister; restore son veriyi kaybettirebilir. Sunucuda elle kod yamalama yok.
- Filo yönetimi (P06): N firmaya toplu sürüm dağıtımı ve migration için runbook/script. Sırayla ilerler, her firmada önce yedek alır, firma başına sonuç (başarılı/başarısız/atlandı) raporlar, ilk hatada durur. Firma sayısı arttıkça elle yapılan iş burada toplanır.

### Özel MultiTenantProduction ortamını Coolify ile yönetme

Coolify 4.7.10, Raw Compose üzerinde özel başlatma komutunun oluşturduğu container'ları sahiplik etiketleriyle bulur. Mevcut Compose proje adını, Compose dosyasını ve digest ile sabitlenmiş imajları koruyun. Uygulama, Operatör ve iki PostgreSQL servisi için Coolify uygulama UUID’sine bağlı `policy/coolify-labels.yml` ek dosyasını, `policy/run` üzerinden hem Compose doğrulamasına hem dağıtıma geçirin. Yeni release için `base.yml` güncellenirken ek dosyayı ve `-f` sırasını koruyun. Özel HTTPS proxy container’ı dört servisin sahiplik kapsamının dışında kalır. [Coolify 4.7.10 sahiplik kaynak kodu](https://github.com/coollabsio/coolify/blob/v4.7.10/bootstrap/helpers/docker.php)

Onaylı bir yaşam döngüsü işleminden sonra Coolify durumu, dört servisin sağlık kontrolleri ve çalışma zamanı loglarının bulunması kontrol edilir. Container kimlikleri değiştiğinde, mevcut Compose sahipliği, imajlar, ağ/volume ve PostgreSQL cluster kimlikleriyle karşılaştırıp `operations.json` dosyasını mevcut operasyon kilidi altında atomik olarak güncelleyin. `production_operations.Production.validate` ile profil ve VerifyFull kontrolleri geçmeden yedek, provisioning veya release işlemi başlatmayın. Özel panel ve Operatör readiness ile Operatör MFA erişimini doğrulayın. DB container’larını koruması gereken release’lerde aşağıdaki MT12-D sınırı geçerlidir.

Tüm uygulamayı durdurmak ayrı onaylı bakım işidir. Coolify 4.7.10’un varsayılan Stop işlemi yardımcı UUID ağını silebilir. Önceki provada ağı koruyan stop seçeneği yetkili sunucu oturumunda doğrulandı. Rutin sürüm geçişi ve imaj geri dönüşünde aşağıdaki B yöntemini kullanın. [Coolify 4.7.10 Stop işlemi](https://github.com/coollabsio/coolify/blob/v4.7.10/app/Actions/Application/StopApplication.php)

11 Aralık 2026 özel ortam kabulünde Coolify Deploy, ağ koruyan Stop, Start ve Restart tamamlandı. Coolify dört servisi `running:healthy` olarak gördü. Son Restart sonrasında özel panel ve Operatör readiness 200 döndü, PostgreSQL profili ve VerifyFull geçti, MFA sonrasında Operatör erişimi açıldı ve logout sonrası korumalı uç erişimi reddetti. İmaj digest'leri, servis kaynak limitleri, iki PostgreSQL cluster'ı, volume ve ağ kimlikleri, sertifikalar, key ring'ler ve dokuz korunan container kontrol edildi.

**PostgreSQL container kimliğini koruyan sürüm geçişi.** Coolify 4.7.10 Raw Compose Deploy, özel başlatma komutundan önce uygulamaya ait container’ları kaldırır. App ve Operator’ü seçen başlatma komutu bu kaldırma kapsamını daraltmaz. Mevcut dört servis aynı sahiplik kapsamında olduğu sürece DB kimliğini koruma şartıyla bu Deploy akışını kullanmayın. 12 Aralık prova geri dönüşünde özgün PostgreSQL volume’ları ve cluster kimlikleriyle önceki özel release ayağa kaldırıldı. Dinamik App ve Operator IP’leri mevcut dar HBA kurallarıyla eşleşecek biçimde eski değerlerine döndürüldü. [Coolify Raw Compose dağıtım sırası](https://github.com/coollabsio/coolify/blob/v4.7.10/app/Jobs/ApplicationDeploymentJob.php#L905-L936)

**MT12-D, yürürlükteki release yöntemi.** Mevcut Compose proje ve servis kimlikleriyle yalnız App ve Operator güncellenir. Coolify bu kaynakta sağlık ve log takibinde kullanılır. Production API tokenı kendi projesine sınırlı ve yalnız Read yetkili. Git tabanlı otomatik ve preview deploy kapalı, repository webhook listesi boş. Coolify’ın yerleşik pre-deployment komutu çalışan App container’ında hata dönerek Deploy yolunda eski container’lar kaldırılmadan işi durdurmak üzere ayarlandı. Coolify, çalışan container bulamadığında bu komutu atlayabilir. Yönetici Stop, silme, ayarı kaldırma ve Docker erişimi de korumanın kapsamı dışındadır. Bu kaynakta Coolify Deploy, Start, Stop, Restart ve rollback düğmelerini kullanmayın. Coolify, host release için ayrı bir deployment kaydı üretmez. Arayüzdeki “Configuration changes not applied” uyarısını Deploy ile gidermeye çalışmayın. [Coolify 4.7.10 pre-deployment akışı](https://github.com/coollabsio/coolify/blob/v4.7.10/app/Jobs/ApplicationDeploymentJob.php#L6529-L6566)

Onaylı, şema değişikliği içermeyen release’de operasyon ve monitor kilitleri altında MT12-C `cutover-check` ve `rollback-check` kullanılır. Root denetimindeki `policy/run release-runtime` yalnız App ve Operator’ü hedefler ve aynı Compose proje kimliğiyle `up -d --no-deps --no-build --pull never --wait app operator` çalıştırır. `policy/base.yml` özel ağ IP’lerini sabitler ve mevcut HBA’ya dayanır. `policy/inputs.env` iki immutable release digest’ini, `policy/coolify-labels.yml` mevcut sahipliği taşır. İlk uygulama `28c57b9` checkout’u ve MT12-C paket SHA-256 kaydıyla bağlandı. Policy dosyalarının hash’leri, immutable imajlar ve operasyon profili FRBK01 release kaydında ve host dışındaki şifreli deployment kitinde izlenir.

Her iki DB’nin container ID, StartedAt, cluster, volume, ağ ve sertifika kimliklerini önce ve sonra karşılaştırın. HBA, VerifyFull, key ring, credential, CPUWeight 150, 1.536 MiB ortak RAM ve sıfır swap korunur. Checkout ve `operations.json` yalnız doğrulanmış App ve Operator kimlikleriyle uzlaştırılır. Doğrulama başarısızsa şema uyumunu koruyarak eski iki digest’i aynı sabit IP’lerle geri alın ve eski checkout ile profili eşleştirin. Bir DB kimliği değişirse işlemi durdurun. PostgreSQL restore veya yeniden oluşturma ayrı onay gerektirir.

Gelecek bir release öncesinde mevcut `policy/run`, Compose dosyaları ve `operations.json` hash’lerini en son release ve kurtarma kitiyle karşılaştırın. Onaylı eski ve yeni digest’leri önceden doğrulayın. Hedef Compose çözümlemesindeki servis, port, mount, ağ ve kaynak farklarını listeleyin. Hazırlanan iki imaj ile paket kapsamı dışı bir fark görünürse durun. Değişiklik sonrası doğal Healthchecks sinyali ve şifreli kitin Drive geri okumasıyla release kaydını kapatın.

**SSH işletim bağımlılığı.** Coolify’ın kendi sunucu kaydı `root` SSH kullanıyor. Sunucu yönetimi ve Coolify web terminali bu kayıt üzerinden çalışır. Özel Operatör tüneli ve B yöntemiyle bakım işlemleri ayrı yönetim hesabı üzerinden yürür. B yönteminin sunucu komutları gerektiğinde `sudo` ile yetki yükseltir. Ortak yedek, production yedeği ve monitör doğrudan sistem servisleri olarak çalışır. Coolify’ın root anahtarı iptal edilmeden önce alternatif sunucu bağlantısı ve gerekli işlemler ayrı kabulden geçmelidir. Coolify’ın root olmayan kullanıcı desteği deneysel ve parolasız `sudo` gerektirir. Bu denetimde SSH veya firewall ayarı değiştirilmedi. [Coolify OpenSSH](https://coolify.io/docs/core/infrastructure/servers/openssh) · [Coolify root olmayan kullanıcı](https://coolify.io/docs/core/infrastructure/servers/non-root-user)

## 3. Yedek ve kurtarma

- Şifreli host dışı yedek: DB, dosya, anahtar ve kurulum bilgisi; ayrı erişim anahtarı. Canlı volume kopyası tutarlı DB yedeği değildir; Coolify yedeği uygulama verisini kapsıyor varsayılmaz. İlk hedef RPO <=24 saat/RTO <=4 saat; ölçmeden sözleşmeyle garanti etme. Gerekiyorsa WAL/PITR.
- Günlük yedek/hata/disk/kuyruk kontrolü; aylık restore/güncelleme provası. Öneri 7 günlük+4 haftalık yedek; hukuki silme/saklamayla kesinleştir. Restore silinen kişiyi geri etkinleştirmesin; kurtarma anahtarı ayrıca korunmalı.

### VPS'teki ortak yedekleme işleri

04.15 günlük ve 04.45 yapılandırma işleri, doğrulanmış LUKS2 alanı yazılabilir bağlandığında çalışır. Eski imaj ve ona özgü açma betiği onayla kaldırıldı. Yeni alanın iki bağımsız anahtar yuvası ve korumalı yerel age zarfları vardır. Zarfları ve onları açan age kimliğini bağımsız saklayın. Drive'a yazan iki servis immutable aktarım kullanır ve dönen şifreli çıktının SHA-256 değerini denetler.

Reboot sonrasında imaj yolu ve mapper adını yetkili sunucu envanterinden, anahtarı güvenli kasadan alın. Doğrulanmış aygıtı `sudo cryptsetup open --type luks2 <imaj> <mapper>` ile açıp anahtarı gizli isteme girin. Kurulu mount birimi dosya sistemini bağladıktan sonra yedek mount kontrolü başarılı olmalı. Mount eksikliğinde iki servis yedek komutuna geçmeden durur ve journal’a `BACKUP_STORAGE_UNAVAILABLE` yazar. VPS’te kalıcı açma anahtarı tutulmaz.

Sıradaki işi `systemctl list-timers firma-randevu-daily-backup.timer firma-randevu-config-backup.timer` ile görün. Planlı pencere sonunda iki ilgili servisin `Result`, `ExecMainStatus` ve son çıkış saatini `systemctl show` ile, yeni olayları `journalctl -u <servis>` ile denetleyin. Her iş için o koşunun Drive arşivini geri okuyup yerel şifreli çıktının SHA-256 değeriyle karşılaştırın. Systemd başarısı, uzak bütünlük ve izole restore kanıtı ayrı kaydedilir. 06.30 staging görevi kendi zamanlayıcısı ve FRBK01 kayıtlarıyla izlenir.

İki ortak yedek için Healthchecks.io check'leri `Europe/Istanbul` saat diliminde 04.15 ve 04.45 Cron zamanlaması ve 15 dakika tolerans kullanır. Systemd başarı sinyalini yedek servisi Drive geri okuması ve SHA-256 kontrolünü tamamlayınca gönderir. Hata sinyali servis başarısız olduğunda gönderilir. Zamanında ping gelmezse Healthchecks kendi zamanlamasından e-posta alarmı üretir. VPS'teki ping URL'leri yalnız root erişimli systemd credential olarak yüklenir. `BACKUP_HEALTHCHECK_DELIVERED` ve `BACKUP_HEALTHCHECK_DELIVERY_FAILED` journal kayıtlarını paneldeki ping ve bildirim geçmişiyle karşılaştırın.

11 Aralık 2026 zamanlanmış koşularında 04.15 günlük işin dört DB ve rol arşivi ile 04.45 yapılandırma arşivi doğrulandı. İki servis başarılı tamamlandı, Healthchecks başarı sinyallerini kabul etti ve Drive'dan yeniden okunan beş şifreli arşivin SHA-256 değerleri yerel kopyalarla eşleşti. Bu kontrol ortak yedekleme işlerine aittir. MultiTenantProduction yedeği ve bağımsız kurtarma provası ayrı kabul kapsamındadır.

### MultiTenantProduction kaynak ve izleme politikası

11 Aralık 2026 onayıyla production ortak CPU kotası kalıcı olarak kaldırıldı. Kökte `firma.slice`, production dalında `firma-randevu-production.slice` ağırlığı 150. Ağırlık CPU çekişmesi olduğunda devreye girer. Coolify, işletim sistemi ve ortak yedekler `system.slice` ağırlık ve kota ayarlarıyla çalışmaya devam eder. `firma.slice` altında staging yeniden açıldığında kendi kotası geçerlidir. Dört Compose servisinin CPU tavanı mevcut hostun iki vCPU'suna eşit. Canlı container ve kalıcı Compose eki birlikte güncellendi. Ortak 1.536 MiB, 512/512/768/768 MiB servis limitleri ve swap sınırı korundu. Private HTTPS proxy ve kısa işletim işlerinin kendi kotaları korunur. [Systemd kaynak denetimi](https://manpages.ubuntu.com/manpages/noble/man5/systemd.resource-control.5.html)

Monitör CPU yüzdesini efektif çekirdek sayısına ve varsa kotaya göre hesaplar. İki çekirdekte %70, 1,4 vCPU'ya karşılık gelir. Bellek uyarısı 1.536 MiB tavanın %75'inde, disk uyarısı %80'de çalışır. `cpu.stat` toplam throttling ve örnek farkını, `memory.events` OOM sayacını gösterir. `docker stats` ile cgroup `memory.current` farklı bellek muhasebesi kullandığından doğrudan toplanmamalıdır. Daha yüksek RAM tavanı veya `MemoryHigh` için sürekli bellek baskısı ve hizmet etkisini birlikte ölçün.

Kurtarma ve planlı bakım sonrası kalıcı systemd özelliklerini `systemctl cat firma.slice firma-randevu-production.slice` ile kontrol edin. Production cgroup değeri `cpu.max = max 100000`, iki slice ağırlığı 150, `memory.max = 1610612736` ve `memory.swap.max = 0` olmalı. Dört servisin CPU değeri Compose ekinde 2.0 olmalı. İlk monitör örneği iki efektif çekirdek bildirdi. Arka arkaya iki örnek arasındaki CPU süresi farkını mevcut efektif çekirdek sayısına bölerek eşikleri değerlendirin.

### MultiTenantProduction yedeği ve harici alarm

`firma-randevu-mt-production-backup.timer` her gün **07.45 TSİ** çalışır. Production Drive klasörü, ortak ve staging hedeflerinden ayrıdır. FRBK01 paketinin 32 baytlık anahtarı her gün yeniden üretilir ve yalnız root erişimli `/run` tmpfs altında tutulur. Uzak arşive, kurtarma operatörünün host dışındaki age kimliğiyle açılabilen şifreli zarf ve kurtarma metadata'sı eşlik eder. VPS'e yalnız açık age anahtarı kurulur. Tamamlanan sette tmpfs anahtarı kaldırılır. Reboot sırasında yarım kalan set için saklanan şifreli arşivi ve alıcı zarfını incelemeden yeni içerikle aynı arşiv kimliğini kullanmayın. Diskteki geçici FRBK01 dosyası şifrelidir. Ortak yedek LUKS2 alanı ayrı işlerin mount ve alarm sınırını korur.

Başarılı durum için Drive nesnesinin boyutu, geri okunan SHA-256 ve kurtarma kaydı eşleşmelidir. Yedi günlük ve dört haftalık setler saklanır. Yalnız doğrulanmış ve bu production hedefinde süresi dolan nesneler çöp kutusuna taşınır. `BACKUP` ve `MONITOR` işlemlerinin durumunu `systemctl list-timers firma-randevu-mt-production-backup.timer firma-randevu-mt-production-monitor.timer` ve ilgili `journalctl -u` kayıtlarından kontrol edin. Healthchecks production yedeği için 30 dakika tolerans ve sağlık için bir dakika periyot ile beş dakika tolerans kullanır. Sağlık sinyali mevcut yerel monitörün özel TLS, readiness, kaynak ve hata gözlemlerinden gelir. Her iki ping adresi root erişimli systemd credential'dır. [Healthchecks sinyal sözleşmesi](https://healthchecks.io/docs/http_api/)

#### VPS tamamen kaybedilirse

1. Olay başlangıcını kaydedin. Ayrı bir Google oturumuyla son doğrulanmış production FRBK01 dosyasını, `*.frbk.json` kaydını ve aynı release'e ait şifreli deployment kitini alın. İki şifreli dosyanın SHA-256 değerlerini ve kit içindeki dosya hash'lerini doğrulayın. Arşiv kaydındaki commit, tree ve immutable imaj referanslarını aynı release ile eşleyin.
2. Ayrı Linux hedefini hazırlayın. İmajları sabit digest ile temin edin ve indirme bittiğinde kurtarma hedefinin dış ağ çıkışını kaldırın. Şifreli zarfları host dışında tutulan age kimliğiyle açın. Deşifre edilen materyali erişimi sınırlı geçici bellek ya da şifreli geçici alanda işleyin. Kasa envanterinde age kimliği, parola kurtarma yolu, Google ve GitHub hesabı için MFA kurtarma ve yetkili erişim bulunmalı. Bu bilgiler kayıp VPS, mevcut Windows kurulumu veya DPAPI kasası olmadan erişilebilir olmalı.
3. Platform ve Operatör Identity veritabanlarını boş ve birbirinden ayrı PostgreSQL cluster'larına geri yükleyin. `production_operations.py restore` geçici ağsız provada DB rollerini, ACL, marker, migration ve veri parmak izlerini doğrular, Operatör erişimini karantinaya alır ve prova hedefini temizler. Tam sistem hazırlığında doğrulanmış ve karantinaya alınmış veriyi yeni cluster'lara taşıyın. Yeni hedef kimlikleriyle operasyon profilini yeniden oluşturun. Yeni hedef için ayrı SCRAM kimlik bilgileri kurun. Kitteki TLS ve yedekteki ayrı Data Protection kapsamlarını doğrulayın. Kaynak CA veya özel anahtarın açığa çıkmış olabileceği olaylarda hedef TLS anahtarlarını yenilemeden erişim açmayın.
4. App ve Operator imajlarını bağlı oldukları iç DB ağlarına alın. Özel HTTPS proxy'sine yalnız ingress ağını bağlayın. Public port açmadan panel ve Operatör readiness, PostgreSQL VerifyFull, hostname ve rol kontrollerini tamamlayın. Sağlayıcılar kapalı kalsın. Önce anonim ve eski erişimin reddedildiğini doğrulayın. Bağımsız olarak yetkilendirilmiş operatöre tek kullanımlık teslim, yeni parola ve yeni MFA uygulayın. Mevcut production ile aynı anda yazıcı açmayın. Canlı DNS ve müşteri erişimi ayrı onay gerektirir. [MT09-A kontrollü hesap kurtarma](plans/MT12.md#mt09-a--operatör-oturum-güvenliği-ve-hesap-kurtarma)
5. Olay başlangıcı, doğrulanmış son yedek yakalama anı, Drive ve registry hazırlığı, şema ve veri doğrulaması, özel HTTPS ile Operatör MFA başarısı zamanlarını ayrı kaydedin. RTO saatini yetkili işlemler yeniden kullanılabilir olduğunda durdurun. RPO hedefi 24 saat ve RTO hedefi 4 saattir. Sürekli RPO'yu günlük systemd sonucu, Drive geri okuma, SHA-256 ve Healthchecks geçmişiyle değerlendirin.

Coolify API erişimini gereken en dar proje ve işlem kapsamıyla sınırlandırın. Salt okunur takip için kısa ömürlü `Read` kullanın. Geniş kurulum erişimi ayrı onaya bağlıdır. Süre yenilenirse yeni yetkiyi mevcut güvenli erişim üzerinden doğrulayın ve korumalı kasayı güncelleyin.

**GHCR kurtarma erişimi.** Token süresi dolduğunda paketleri okuma izni olan GitHub hesabıyla giriş yapın. Yalnız `read:packages` seçili, kısa ömürlü bir classic PAT üretin. Girdiyi güvenli terminal veya kasa üzerinden `docker login ghcr.io --username <GitHub hesabı> --password-stdin` komutuna iletin. Yeni Linux hedefinde geçici Docker config kullanın. İki imajı arşiv yan kaydındaki `@sha256:` referanslarıyla `linux/amd64` olarak çekin, registry digest ve OCI revision'ı doğrulayın. Oturumu kapatıp geçici config'i kaldırın. Kurtarma operatörü token'ı kendi yetkili GitHub oturumundan yeniden üretebilmeli. [GitHub Container Registry erişimi ve digest kullanımı](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-container-registry)

Production paketini güncellerken ayrı Drive imaj referanslarını, `*.frbk.json` kurtarma kaydını ve şifreli deployment kitini sürümle eşleyin. Kitin yanındaki SHA-256 kaydı yeniden okuma kontrolü içindir. Kitten alınan CA ve sunucu anahtarlarını geçici bellekte veya ayrı şifreli hedefte açın. Yeni host profiline eski container kimliklerini taşımayın. [Production işletim aracı](../deploy/production_operations.py) · [Production monitörü](../deploy/production_monitor.py)

### MultiTenantProduction domain ve HTTPS kabulü

Public TLS için mevcut Coolify Traefik `http` ve `https` girişleri, dinamik dosya sağlayıcısı ve Let's Encrypt HTTP-01 çözümleyicisi kullanılır. Üç production adı için ilk dinamik dosya HTTP’yi HTTPS’e yönlendirir ve HTTPS’te 403 döndürür. Dosyada uygulama upstream’i yoktur. Bu aşamada sertifika alınabilirken ürün erişimi kapalı kalır. Coolify Deploy, Redeploy ve proxy restart bu adımın parçası değildir. [HTTP-01 doğrulaması](https://letsencrypt.org/docs/challenge-types/)

Cloudflare kayıtlarında `panel`, `randevu` ve `operator` adları ayrı A kayıtlarıdır. Tanımlı VPS IPv4 adresini, **DNS only** ve **TTL Auto** seçeneklerini kullanın. Hetzner Cloud Firewall kuralları iki adres ailesi için incelendi. Önceki test istemcisinin IPv6 yolu yoktu. AAAA yayımlamadan önce bağımsız IPv6 istemcisinden HTTPS/SNI, public Operatör reddi ve doğrudan yönetim ile DB portlarının erişim sınırlarını doğrulayın. DNS değişikliği ayrı onaya bağlıdır. Mevcut kök, www, e-posta ve staging kayıtlarını koruyun. [Cloudflare DNS kayıtları](https://developers.cloudflare.com/dns/manage-dns-records/how-to/create-dns-records/)

Panel ve rezervasyon upstream’lerini açmadan önce public proxy’nin yalnız doğrulanmış istemci adresini ilettiğini ve production App’in mevcut tek güvenilen proxy IP’sinden doğru adresi aldığına dair kanıt alın. Handoff kullanılıyorsa ayrı internal ağ, sabit uç IP’leri, iç TLS hostname ve CA doğrulaması ile kaynak-IP kısıtlaması birlikte uygulanır. Ortak Traefik DB ağlarına eklenmez. Operatör public rotası ürüne bağlanmaz. Yönetim erişimi özel HTTPS ve yetkili SSH tüneli üzerinden, mevcut MFA ile yapılır.

Her aday geçişten önce özel readiness, ops profilinin DB kimliği ve VerifyFull doğrulaması, son yedek ve tanıtım sitesi sağlığı kaydedilir. Public açılışta önce yönlendirme, cert zinciri, hostname, anonim panel ve iki rezervasyon yolu denenir. Ardından doğru istemci IP’si, rate limit, yetkisiz Host, forwarded başlıklar, doğrudan backend portu, cookie, MFA, CSRF, tenant ayrımı, mobil ve Healthchecks kontrol edilir. Açılış sorunu varsa etkilenen iki yeni domainin upstream bağını geri alıp HTTPS 403 rotasına dönün. Mevcut tanıtım ve özel erişim yönlendirmeleri geri dönüş kapsamının dışındadır.

#### Domain yapılandırmasının kaynakları ve bakım sınırı

| Kaynak | İçerik |
| --- | --- |
| Cloudflare → `firmarandevu.com` → DNS → Records | Üç DNS-only A kaydı. Operatörün DNS kaydı genel TLS içindir. HTTPS ürün trafiği 403 döner. |
| Coolify → Servers → Proxy → Dynamic Configurations | HTTP yönlendirmesi, ACME, panel ve randevu HTTPS rotaları ile Operatör 403 kuralı. |
| İç CA kopyası ve ACME deposu | İç TLS güven zinciri ve Traefik sertifika durumu. ACME deposu özel anahtar içerir ve kısıtlı izinle tutulur. |
| Şifreli production kurtarma kiti | Public handoff, özel HTTPS rotaları, iç güven zinciri ve sabit Docker ağ bağlantılarının manifesti. |

Public akış ortak Traefik’ten ayrı internal ağ üzerinden özel proxy ile aynı ağ kimliğini kullanan yardımcı Traefik’e ve oradan App’e ulaşır. Sabit uç adresleri ve güvenilen proxy eşlemesi yetkili envanterde ve şifreli kitte tutulur. Yardımcı proxy tam kaynak adresini doğrular ve host portu yayınlamaz. App readiness ve bilinmeyen host dışarıdan ürün yanıtı almaz.

Yönlendirme ve ACME dosyaları kalıcı ext4 üzerinde bulunur. Docker boot’ta etkin, üç proxy container’ında `unless-stopped` ve iki uçta sabit Docker IP bağlantısı doğrulandı. Aynı container’lar kullanıldığında Docker sabit IP’leri yeniden başlatmada uygular. Tam VPS reboot provası yapılmadı. İncelenen Coolify v4.7.10 yükseltme betiğinin doğrudan kaldırdığı container’lar Coolify yönetim servisleridir. Proxy Start/Restart yolu mevcut ortak proxy container’ını ayrıca kaldırıp Compose’dan yeniden oluşturabilir. Ek internal ağ bağlantısı ortak proxy Compose dosyasında tanımlı olmadığı için bu durumda kaybolur. Güncelleme veya proxy değişiminden sonra ağdaki iki uç, IP’leri, sertifikalar, özel ve public erişim yeniden doğrulanır. Özel proxy kimliği değişirse yardımcı proxy de yalnız yeni doğrulanmış ağ kimliğine bağlanır. [Coolify dinamik yapılandırma](https://coolify.io/docs/core/networking/proxy/traefik/dynamic-config) · [Coolify v4.7.10 yükseltme](https://github.com/coollabsio/coolify/blob/v4.7.10/scripts/upgrade.sh) · [Proxy başlatma](https://github.com/coollabsio/coolify/blob/v4.7.10/app/Actions/Proxy/StartProxy.php) · [Docker sabit ağ bağlantısı](https://docs.docker.com/reference/cli/docker/network/connect/)

Public sertifikalar `letsencrypt` HTTP-01 resolver’ına bağlı. Üç sertifika dış istemcide doğrulandı. Traefik yenilemeyi otomatik izler. İlk gerçek zamanlanmış yenileme henüz gerçekleşmedi. Mevcut Healthchecks monitor özel readiness’i izler. Genel sertifika zinciri ile public rotalar da planlı proxy bakımından sonra bir dış istemciden kontrol edilir. [Traefik otomatik yenileme](https://doc.traefik.io/traefik/v3.8/reference/install-configuration/tls/certificate-resolvers/acme/)

**Coolify kullanım sınırı.** Running/Healthy, Runtime Logs, Metrics, Deployment Logs, Domains, Dynamic Configurations ve Changes pending → View changes salt okunur olarak kullanılabilir. Domains ekranı bu uygulama üzerinde boş kalır. Production sürüm geçişinde B yöntemi kullanılır. Coolify’daki Add Domain, Deploy, Redeploy, Rollback, Start, Stop, Restart ve sunucu Proxy Restart işlemleri gündelik kontrolün dışındadır. Geniş lifecycle işlemleri için ayrı plan gerekir. 12 Aralık ekranında bekleyen üç alan Docker Compose, dağıtım öncesi komut (`exit 1`) ve ön komutun hedef container’ıydı. Bu alanlar public DNS geçişinde uygulanmadı.

**Yedek kapsamı.** Ortak yapılandırma yedeği Coolify proxy dizinini kapsıyor. 13 Aralık 04.45 TSİ otomatik koşusunda Healthchecks teslimi ve şifreli Drive arşivinin SHA-256 eşitliği doğrulandı. Yerel age üye kontrolü düzeltilmiş Traefik dosyası ile CA kopyasının SHA-256 eşleşmesini ve ACME deposunun varlığını doğruladı. Public handoff ve sabit Docker ağ tanımları, Drive geri okuması doğrulanan ayrı şifreli production kurtarma kitinde tutulur. Tam host kaybında önceki özel restore kabulüne public ağ ve TLS doğrulaması eklenir.

**Dinamik dosya onarımı.** 13 Aralık 2026’da eski handoff yardımcısının dosya sonuna yazdığı düz metin `\n`, gerçek satır sonuyla değiştirildi. Korunan orijinal kopya ve mevcut dosya izinleri doğrulandı. Traefik yeni dosyayı açık oturumunda okudu ve yeni ayrıştırma hatası görülmedi. Düzeltilen dosya, Drive’dan geri okunan şifreli kitteki geçerli üyenin parmak iziyle eşleşti. Yeniden benzer bir değişiklik gerektiğinde yazılacak baytları ayrıştırıp doğrulayın ve izlenen dizinde atomik değiştirme kullanın. Runtime doğrulaması için dosya okuması, hata kayıtları ve HTTPS sonuçlarını birlikte kontrol edin. [Traefik dosya sağlayıcısı](https://doc.traefik.io/traefik/v3.0/providers/file/)

**Proxy değişiminden sonra kontrol.** Şifreli kit manifestini ve yetkili envanteri açın. `docker network inspect <handoff-ağı>` ile internal ağı, iki ucu ve kayıtlı sabit adresleri doğrulayın. `docker inspect` ile yardımcı proxy’nin özel proxy container kimliğine ve beklenen dosyalara bağlı olduğunu kontrol edin. Ortak proxy yeniden oluşturulduysa ve yalnız onun bağlantısı eksikse, kayıtlı adres boştayken yetkili oturumda `docker network connect --ip <ortak-proxy-adresi> <handoff-ağı> <ortak-proxy>` ile aynı bağlantıyı kurun. Ağ veya kimlik uyuşmuyorsa erişimi genişletmeden durun ve mevcut HTTPS 403 kapısını kullanın. Ardından doğru SNI ve CA, iki sentetik rezervasyon, anonim panel reddi, dış Operatör 403, özel Operatör ve tanıtım sitesi 200 sonuçlarını kontrol edin. Tam host kaybında önce FRBK01 ile özel ortamı kurtarın. Bu bağlantının geri kurulması mevcut manuel prosedürdür.

#### Sentetik manuel kullanıcı kabulü

İki onaylı sentetik işletmenin panel ve rezervasyon bağlantılarını yetkili manuel teslim kaydından alın.

Operatör, yetkili masaüstü istemcisinde mevcut özel SSH tüneli üzerinden `operator.firmarandevu.com` adına bağlanır. Özel CA ve hostname doğrulanır. İnternet bağlantısı üzerinden aynı ad ürün erişimi vermez. Owner, ilgili işletmenin `/hesap-kurulumu` adresinden tarayıcıda doğrulama kodunu üretir. Yetkili Operatör onayından sonra parolayı ve MFA’yı kullanıcı kendi ekranında oluşturur. Mevcut Staff hesabı gerekiyorsa Owner üzerinden tek kullanımlık parola yenileme koduyla devredilir. Kod yalnız doğrulanmış özel teslim kanalından paylaşılır.

1. Masaüstünde ayrı tarayıcı profilleriyle A ve B Owner oturumlarını açın. Doğru işletme adı ile ajandayı görün. A oturumundan B’nin paneli açıldığında giriş istenmeli.
2. A Staff ile ayrı oturum açın. Ajanda ve randevu ayrıntılarını görün. Çalışan erişimleri ile Owner ayarlarına izin verilmemeli. Çıkıştan sonra aynı panel yeniden giriş istemeli.
3. Telefonda mobil veriyle iki rezervasyon adresini ve iki panel girişini açın. Hizmet ve takvim seçimi ile düğmelerin yerleşimini kontrol edin. Prova kaydı gerekiyorsa yalnız sentetik ad ve numara kullanın.
4. Özel Operatör oturumunda MFA, İşletmeler ve Kurulum ve denetim görünümünü kontrol edin. İki mevcut işletme aktif olduğu için yeni aktivasyon düğmesi beklenmez. Hazır işletmede aktivasyon düğmesi ve ikinci onay, uygun ilk yetkili kurulumda manuel kontrol olarak kaydedilir.

### İlk işletmenin kurulumu ve desteği

1. Onaylı release'i, özel HTTPS ve production operasyon profilini doğrulayın. DB bağlantı politikasında yeni işletmenin migrator, uygulama ve mali rollerine kendi DB'si için gereken dar erişimi kontrol edin. Kurulum sırasında başka migration ve yedekleme çalışması başlamamalı. İşletme ve Owner kimliğini onaylı bağımsız destek kanalından doğrulayın.
2. MFA ile Operatör paneline girin. Onaylı production sunucusunu seçin, benzersiz işletme kodu ve görünen adla taslak açın. Kurulum talebini kaydedin. Değişmez TenantId ve OperationId'yi saklayın. Yetkili yönetim ortamında `production_operations.py provision --step prepare --profile <profile> --tenant <TenantId> --operation <OperationId>` çalıştırın. Doğrulanmış Owner e-postası stdin üzerinden verilir. Araç ayrı DB ve rolleri, sürüme bağlı 44 tenant migration'ını, marker ve VerifyFull bağlantısını doğrular. Kurulum kesilirse kayıtlı işlem kimliğiyle sonucu uzlaştırıp aynı işlemden devam edin.
3. Owner kendi tarayıcısında hesap kurulumu sayfasındaki doğrulama kodunu oluşturur. Bağımsız doğrulama sonrası yönetim ortamında aynı TenantId/OperationId için `issue-owner`, benzersiz onay kimliği ve `--verified-recipient` kullanın. Doğrulama kodu stdin üzerinden aktarılır. Owner parolasını ve MFA'yı kurar, sekiz kurtarma kodunu kendi kasasına alır. `confirm-owner` komutu yönetim ortamında tamamlanmış kurulumu denetler. [Owner teslimi ve hesap kurtarma](plans/MT12.md#mt09-e--güvenli-owner-teslimi-ve-kurtarma)
4. Aktivasyon öncesinde işletmenin FRBK01 yedeğini, Drive'dan geri okumayı ve SHA-256 eşitliğini doğrulayın. Operatör aktivasyon kararını kaydeder. Yetkili yönetim ortamında `provision --step activate` aynı işlem kimliğiyle uygulanır. Owner girişi ve ilgili rezervasyon rotası doğrulanır. Operatör abonelik dönemini ve vadeyi işletme hedefi üzerinde kaydeder.
5. Destekte kayıp parola veya MFA için aynı Owner kimliğini ve e-posta sahipliğini bağımsız kanaldan yeniden doğrulayın. Operatör kurtarma onayını, yönetim ortamı tek kullanımlık izni kaydeder. Owner yeni parola ve MFA'yı kendi tarayıcısında kurar. Borç kısıtı ve manuel askı ayrı işlemlerdir. Ödeme, manuel askıyı kendiliğinden kaldırmaz.
6. Prova kayıtlarını sentetik olarak işaretleyin. Prova bittiğinde Operatör üzerinden yalnız ilgili sentetik işletmeyi manuel askıya alın ve eski oturumun reddedildiğini doğrulayın. TenantId, DB, işlem kayıtları ve doğrulanmış Drive yedeklerini saklayın. Kalıcı veriyi kaldırma kararı ayrı onay ve etki incelemesi gerektirir.

### Merkezi Gmail ile Owner e-postası

Bu prosedür, kaynak ve yerel kabul sonrası ayrıca onaylanan MT production etkinleştirmesi içindir. Yapılandırma yokken teslimat kapalı başlar.

1. Platform yedeğini ve uygun App sürümünü doğrulayın. `install.sql` sonrasında [owner-email-quota.sql](../deploy/operator-control/owner-email-quota.sql) dosyasını kontrollü platform şema işi olarak `operator_control_migrator` rolüyle uygulayın. Hedef `firma_randevu_mt_platform`, production marker `firma-randevu-production-platform`. Runtime router'a yalnız `control.reserve_owner_smtp_attempt()` çağırma yetkisi verildiğini doğrulayın. Sayaç tablosuna doğrudan rol erişimi kapalı kalır. Temel platform kurulum SQL'i yeniden uygulanırsa kota SQL'ini arkasından tekrar uygulayın. Tenant DB migration zinciri bu adımda değişmez.
2. Hesap politikası izin veriyorsa merkezi Gmail hesabında iki adımlı doğrulama ile uygulama parolası hazırlayın. Ayırıcı boşlukları kaldırılmış değer, App'in özel salt okunur yapılandırma mount'undaki `owner-smtp-app-password` dosyasına yerleştirilir. Dosya yalnız çalışma kullanıcısına okunabilir olmalı. Hesap parolası, uygulama parolası ve bağlantı tokenları Git, ortam çıktısı, frontend veya loglara girmez. Taşıma `smtp.gmail.com:587` üzerinde sertifika doğrulamalı zorunlu STARTTLS kullanır. [Gmail SMTP](https://developers.google.com/workspace/gmail/imap/imap-smtp) · [Google uygulama parolaları](https://support.google.com/accounts/answer/185833)
3. App runtime'da `TenantOwnerEmail__Enabled=true`, `TenantOwnerEmail__Tenants__0=<onaylı TenantId>`, `TenantOwnerEmail__Username` ve `TenantOwnerEmail__FromAddress` tanımlanır. İsteğe bağlı `TenantOwnerEmail__TenantDailyLimit` UTC günü başına varsayılan 10'dur. Platform tavanı UTC günü başına toplam 100 SMTP denemesidir. Doğrulama ve kurtarma tekrarları da bu kapsamdadır. Legacy `IdentityEmail__Mode=Disabled` ve WhatsApp kapatma ayarları korunur. Merkezi Gmail hesabındaki diğer sistem gönderimleri sağlayıcı kotasını da tüketir.
4. Ayrı gerçek teslimat onayı alındıktan sonra yalnız pilot Owner'ın kontrol edilen posta kutusuna doğrulama ve sıfırlama iletisi gönderin. İki iletinin gelen kutusuna ulaştığını, tenant'a ait HTTPS bağlantılarını ve yanlış tenant reddini doğrulayın. Sıfırlamadan önce açık tuttuğunuz Owner oturumunun reddedildiğini, yeni parolayla normal Authenticator kodu kullanarak giriş yapılabildiğini ve diğer tenant'ın mevcut oturumunun çalışmaya devam ettiğini kontrol edin. Bilinmeyen ve doğrulanmamış adres talepleri aynı genel yanıtı almalı. İzin verilmeyen tenant'ın gönderimi kapalı kalmalı. Teslimat raporuna uygulama parolası, sıfırlama bağlantısı, token veya MFA kodu eklemeyin.
5. Geri kapatmak için `TenantOwnerEmail__Enabled=false` yapın ve onaylı çalışma yöntemiyle App'i yeniden yükleyin. Yeni gönderim durur. Daha önce teslim edilmiş ve hâlâ geçerli olan tokenlar tek kullanım ve normal sona erme kurallarına tabidir. Platform sayacı ve tenant verisi korunur.

### Paylaşılan VPS'te isteğe bağlı multi-tenant staging

Production hazırlığı ve pilot sırasında staging'i yalnız onaylı çalışma pencerelerinde açın. Paylaşılan VPS'te iki ortamın eşzamanlı kalması gerekiyorsa, başlangıç belleğini ve yedek penceresindeki `MemAvailable`, cgroup bellek baskısı ve CPU payını mevcut pasif ölçümlerden doğrulayın. Bellek bütçesinde staging dosya önbelleğini iki kez saymayın. [Production kapasite ve kurtarma kapıları](plans/MT12.md#mt12-d--gerçek-ortam-hazırlığı-ve-son-sentetik-prova) · [STG03 işletim sözleşmesi](plans/STG01.md#stg03-coolify-ve-günlük-yedek)

1. Son tamamlanmış staging FRBK01 setinin tenant kapsamını, Drive nesne kimliklerini ve şifreli dosyaların geri okunan SHA-256 değerlerini doğrulayın. Geri dönüş için çalışan revision, imaj kimlikleri ve operasyon profili sürümünü kaydedin.
2. Yeni staging operasyonu başlatmayın. Yalnız `firma-randevu-stg03-backup.timer` için etkinlik durumunu kaydedip planlı duraklatmayı uygulayın. Uzun pencere ve reboot ihtimali varsa zamanlayıcıyı onaylı pencere boyunca devre dışı bırakın. Çalışan backup servisine kesinti göndermeden staging operasyon kilidinin ve açık deployment, migration ya da restore işleminin boşalmasını bekleyin.
3. Yalnız doğrulanmış `firma-randevu-stg01` projesindeki uygulama, Operatör ve iki PostgreSQL servisini durdurun. Mevcut sabitlenmiş Compose girdisiyle `docker compose stop` kullanın. Coolify tanımını, ağları, DB volume'larını, sır bağlarını ve Data Protection key ring'lerini koruyun. Korunan tanıtım sitesi ve ortak yedekleme zamanlayıcılarının sağlığını kontrol edin.
4. Yeniden açma penceresinde .NET güvenlik güncellemesini içeren ayrıca onaylanmış revision ve imaj kimliklerini kullanın. Mevcut Coolify staging akışıyla checkout, imaj ve operasyon profili eşleşmesini yeniden kurun. PostgreSQL cluster kimliklerini, volume ve key ring sürekliliğini, TLS, kaynak kotalarını ve yetkili 200 ile yetkisiz 403 sonuçlarını doğrulayın.
5. Uygun pencerede yeni şifreli staging setini tamamlayıp Drive SHA-256 geri okuma sonucunu kontrol edin. `firma-randevu-stg03-backup.timer` için önceki etkinliği geri yükleyin ve `systemctl list-timers firma-randevu-stg03-backup.timer` ile sıradaki 06.30 TSİ çalışmasını doğrulayın. Önceki ortak yedek veya production yedek penceresiyle çakışmada operasyon kilidini ve mevcut zamanlama kurallarını kullanın.

## 4. Büyüme ve taşıma

- Sürekli %70 RAM/disk ilk alarm eşiği; ölç → sorgu/indeks/iş yükü → VPS büyüt/firmayı taşı. Taşırken yazmayı durdur, son tutarlı yedeği aktar/doğrula, DNS değiştir; iki yazıcı açma.
- Tek host kesintisi tüm firmaları etkiler; ilk aşamada HA kümesi yok.

## 5. Planlanan destek ve işletim ekranı

**Karar/durum:** 02.10.2026 ürün sahibi, PowerShell gerektiren bütün ürün kurulum/bakım/destek işlemlerini ileride kendisine özel bir ekrandan yapmayı istedi. `planned`; yalnız plan kaydı onaylıdır. P06 işletim hazırlığı ve P07 satış sonrası destek kabulüne bağlanır. Şimdi kod, ekran, servis veya uzak erişim kurulmaz; ayrıntılı uygulama planı ilgili aşamada ayrı onayla hazırlanır.

**Hedef akış:** Yetkili operatör MFA ile giriş yapar, firmayı seçer, izinli işlemi açar, gerekli bilgi ve onayı verir; işlem ilerlemesi/başarı/hata/geri dönüş sonucunu görür. Rutin ürün işletiminde PowerShell veya sunucu komutu yazması gerekmez. Mevcut komutlar doğrulanmış işlemlerin altyapısı ve acil teknik müdahale yolu olarak kalabilir; destek ekranı genel terminal değildir.

### İşlem envanteri ve kapsam

| İşlem | Mevcut temel / gelecekteki hedef |
| --- | --- |
| İlk firma kurulumu ve kurulum ayarları | [Initialize-LocalEnv.ps1](../deploy/Initialize-LocalEnv.ps1); doğru firma/kurulum seçimi, ayrı sırlar ve tekrar güvenli kurulum |
| İlk Owner hesabını açma | [Bootstrap-LocalOwner.ps1](../deploy/Bootstrap-LocalOwner.ps1); yalnız boş kurulumda, mevcut hesabı yeniden oluşturmadan |
| E-postaya erişim kaybında Owner parola kurtarma | [Issue-LocalOwnerPasswordReset.ps1](../deploy/Issue-LocalOwnerPasswordReset.ps1); bağımsız sahiplik doğrulaması sonrası süreli tek kullanımlık kod |
| Telefon ve bütün MFA yedek kodları kayıpken kurtarma | [Recover-LocalOwnerMfa.ps1](../deploy/Recover-LocalOwnerMfa.ps1); bağımsız doğrulama sonrası mevcut kurallarla yeniden MFA kurulumu |
| Gönderim ayarlarını hazırlama/güncelleme ve durumu kontrol etme | [Initialize-LocalIdentityEmail.ps1](../deploy/Initialize-LocalIdentityEmail.ps1); sırları koruyan giriş/değişiklik, günlük limit ve kontrollü gönderim testi |
| Ayrı test kurulumunda posta teslimini deneme | [Initialize-LocalSmtpTest.ps1](../deploy/Initialize-LocalSmtpTest.ps1); yalnız test ortamında, ana firma/hesapla karışmadan |
| Migration ve sürüm yükseltme/geri dönüş | [Apply-LocalMigration.ps1](../deploy/Apply-LocalMigration.ps1) ve planlanan dağıtım işlemleri; yedek sonrası kontrollü iş, şema/imaj uyumluluğu |
| Sağlık, yeniden başlatma, yedek/geri yükleme ve firma taşıma | İlgili aşamada geliştirilecek işletim işlemleri; açık firma hedefi, sonuç/ilerleme ve geri dönüş kanıtı |

Envanter mevcut `deploy/*.ps1` yardımcılarının tamamını kapsar. Bunlar bugün yerel araçlardır; tabloda canlı karşılıkları yapılmış sayılmaz. İleride eklenen ürün işletim komutları da aynı ekran hedefine eklenir. Geliştirme/CI komutları müşteriye verilen destek işlevi değildir. Normal Owner e-posta sıfırlaması, Staff daveti/parola işlemleri ve işletme panelinde zaten yetkili kullanıcıya açık işlevler kendi akışlarını korur.

### Güvenlik ve kabul hedefleri

29.10.2026 dar istisna: kullanıcı P07-03'te ayrı operatör abonelik dönem/ödeme alanına internetten bilgisayar ve telefon erişimini seçti. Yalnız bu işlem ailesi için ayrı uygulama/kimlik DB'si/MFA ve tek firma yazma sınırı [P07-03](plans/P07.md#p07-03--ayrı-operatör-kimliği-ve-tek-firma-abonelik-kayıt-akışı--29102026) ve [ADR-011](adr/011-subscription-record-authority.md#p07-03-somut-taşıyıcı-kararı--29102026)'de somutlaştırıldı. Envanterdeki kurulum/kurtarma/filo işlemleri hâlâ plandır; bu abonelik dilimi tam işletim platformunu veya internet/P06 kabulünü tamamlamaz.

- Müşterinin Owner/Staff panelinden ayrı, yalnız yetkili operatöre açık erişim ve MFA; ortak gizli müşteri admin hesabı veya firma izolasyonunu aşan giriş yolu yok. Merkezde randevu/müşteri verisi biriktirmez; firma hedefi ve gerekli işletim referanslarıyla sınırlıdır.
- Her işlem için açık firma/hesap hedefi ve sunucu tarafı yetki kontrolü; kurtarmada bağımsız sahiplik doğrulaması ve destek referansı, yıkıcı işlemde etki/geri dönüş bilgisi ve açık onay. Sadece onay kutusu sahiplik kanıtı sayılmaz.
- Yalnız önceden tanımlı eylemler; kullanıcı girdisini shell komutu yapma, serbest PowerShell/terminal/SQL çalıştırma yok. Müşteri uygulamasına Docker socket veya diğer firmaların sır/volume erişimi verilmez. Operatör yürütme yöntemi ilgili aşamada seçilir.
- Parola operatör tarafından belirlenmez; sıfırlama kodu yalnız yetkili kişiye sınırlı gösterilir/teslim edilir. Parola/token/SMTP sırrı log, işlem kaydı veya kalıcı tarayıcı deposunda tutulmaz; yeni kod gösterimi süreli ve tek kullanımlık kuralları değiştirmez.
- Kim/ne/zaman/hangi firma/sonuç kaydı, tekrar/çift tıklama koruması, sonlu işlem süresi ve kesinti sonrası durum takibi. Hata/belirsiz sonuç başarı olarak gösterilmez; kontrolsüz yeniden deneme yok.
- Her eylem kabulünde PowerShell açmadan ekran üzerinden uçtan uca işlem; anonim/yetkisiz/yanlış firma reddi, sır görünmezliği ve gerekli hata/rollback/restart/izolasyon kontrolleri. Yedek/geri yükleme/taşıma için ayrıca gerçek sentetik işletim kanıtı gerekir.

Planın yazılması ekranın veya üretim işletiminin hazır olduğu anlamına gelmez. Özellikler küçük onaylı işlere bölünür; mevcut P02 işleri ve aşama sırası bu kayıtla değiştirilmez.

### Geçici depo görünürlüğü kararı — 30.10.2026

GitHub API depo görünürlüğünü açık doğruladı. Kullanıcı, geliştirme sırasında GitHub erişimini kolaylaştırmak için depoyu kendisinin açtığını ve geliştirme bitince tekrar özel yapacağını açıkça belirtti; bu süreçte kod gönderimine izin verdi. Agent görünürlüğü değiştirmez. AGENTS'ın hedef özel depo kuralı korunur; bu kullanıcı kararı geçici geliştirme istisnasıdır. Sır, kişisel veri, özel yedek veya gerçek hesap bilgisi Git'e gönderilmez.

31.10.2026 kullanıcı, bu depoya onaylı işin gönderilmesi, PR açılması ve başarılı head/main CI sonrasında birleştirilmesi sorusuna **“bu tarz işlemler için her zaman iznin var”** yanıtını verdi. `github.com/fatihemrertekin/firma_randevu_sistemi` hedefindeki onaylı iş kapsamının rutin GitHub teslimlerinde yeniden izin istenmez. Bu yetki depo görünürlüğünü değiştirme, sır/kişisel veri paylaşma, kapsam dışı geliştirme, ücretli hizmet veya gerçek üretim verisine işlem izni değildir; mevcut korunmuş dal/CI ve veri güvenliği sınırları sürer.

P06-02 yerel sentetik kurulum komutu, tekrar/ret ve veri koruma sözleşmesi [aktif planda](plans/P06.md#p06-02--tekrar-güvenli-sentetik-kurulum), çalıştırma örnekleri [README](../README.md#p06-sentetik-ab-ve-operatör-kurulumu) içindedir. Bu yardımcı gerçek firma kurulumu, genel operatör terminali veya otomatik onarım değildir.

## 6. İlk production pilot kurulum rehberi

04.11.2026 kapsamı: **hazırlık**, Ubuntu 24.04 LTS / linux/amd64 / tek sentetik firma. Aşağıdaki uzak komutlar bu hazırlıkta çalıştırılmadı. Sunucu satın alma, bağlantı, DNS, deployment ve gönderim ayrı işlemdir. Mevcut Windows ana8080, MFA, DB, env ve volume'larına dokunulmaz. Bu rehber yerel PowerShell yardımcılarını Linux komutu saymaz.

### 6.1 Eksikler ve verilen sınır

Yerel Compose Development, loopback host portları ve sabit InstanceId kullanıyordu; uzak proxy güven listesi ve production şablonu yoktu. Registry yayını [pilot otomasyonunda](PRODUCTION-RELEASE.md) isteğe bağlı ve varsayılan olarak kapalıdır. P06 sentetik araçları Coolify kurulumu değildir. Yeni [Compose](../deploy/compose.production.yaml) build içermez, Production kullanır, yalnız digest imaj çeker, uygulama UID1654/read-only/cap-drop/kaynak-log sınırlarını tanımlar. DB ayrı internal ağda ve TLS zorunludur. Proxy yapılandırması mevcut cookie/MFA/CSRF kurallarını gevşetmez; yalnız tek IP'den gelen bir hop X-Forwarded-For/Proto işlenir, X-Forwarded-Host işlenmez. HTTP ürün isteği 400; probe uçları container içinde HTTP kullanabilir. HTTPS yönlendirmesini proxy yapar; HSTS, nosniff ve DENY uygulamada eklenir.

Tercih **Git tabanlı Docker Compose Application + Raw/as-is**. Coolify normal modda ağ/etiketleri değiştirebildiğinden bu şablonda ağ ve proxy etiketlerini kendimiz koruyoruz. Raw modda Domains alanı etiket üretmez; domain aşağıdaki APP_HOST üzerinden gelir. [Coolify Compose belgesi](https://coolify.io/docs/applications/builds/docker-compose), [Traefik belgesi](https://coolify.io/docs/core/networking/proxy/traefik/overview), [ASP.NET güvenilen proxy belgesi](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0). Seçilen Coolify sürümünde oluşan son Compose incelenmeden yayına geçilmez.

### 6.2 Zorunlu ayarlar ve sırlar

[Şablon](../deploy/.env.production.example) yalnız anahtar isimlerini ve temsili yolları verir. Dolu dosya Git dışında, firma başına ayrı, root/işletim sahibi erişimli 0600 tutulur; panelde aynı değerler resource'a özel Environment Variables alanına girilir. Paylaşılan ortam değişkeni/preview/build argümanı kullanılmaz. `docker compose config` sırları açabilir: yalnız `config --quiet` kullanın; panel/inspect/env ekranlarını rapora veya prompt'a kopyalamayın.

| Değişken | Zorunlu değer / sınır |
| --- | --- |
| INSTANCE_ID | Benzersiz, kalıcı küçük harf/rakam/tire kimlik; ör. `fr-pilot-001`. DB/keys/ağ isimlerini ve Auth:InstanceId'yi belirler; başka firmayla tekrarlanmaz. |
| APP_HOST | Tek gerçek DNS adı; şema/port/yol/wildcard yok. `example.test` internette sertifika alamaz; örneği değiştirin. AllowedHosts buna ve iç probe için localhost'a sınırlıdır. |
| APP_IMAGE | Özel registry'deki kabul edilmiş normal firma imajı repository adresi; operatör imajı değil. |
| APP_IMAGE_SHA256 | linux/amd64 için test edilmiş imaj digest'inin 64 hex kısmı; `sha256:` prefix'i eklemeyin. |
| POSTGRES_IMAGE_SHA256 | `postgres:18.6-trixie` için doğrulanan AMD64 digest'in 64 hex kısmı. Mevcut sabit sürüm bu işte yükseltilmez. |
| POSTGRES_PASSWORD | Yalnız bu DB'nin admin sırrı, rastgele 32 baytın 64 hex karşılığı; app'e verilmez. |
| APP_DB_PASSWORD | Admin parolasından farklı, rastgele 32 baytın 64 hex karşılığı; bağlantı metninde özel karakter sorunu önlenir. Mevcut volume'da env değiştirmek DB parolasını değiştirmez. |
| TRUSTED_PROXY_IP | Yalnız bu firmanın ingress ağındaki gerçek Traefik IP'si; subnet/CIDR veya bütün Docker ağı değil. IP sabitlenir, yeniden yaratma sonrası doğrulanır. |
| DB_TLS_DIRECTORY | Hostta bu firmaya özel tam dizin; server.crt, server.key, pg_hba.conf. App bu dizini görmez. |
| DB_CA_FILE | Aynı firmanın CA sertifikasının hosttaki tam yolu; yalnız public ca.crt. CA private key app/DB/VPS'e verilmez. |

Compose, `ASPNETCORE_ENVIRONMENT=Production`, `Auth__KeysDirectory=/app/keys`, `ReverseProxy__Enabled=true` ve boş pickup dizinini sabitler. WhatsApp özellik ve gönderim bayrakları ile yerel parola sıfırlama kapalıdır. `PublicBooking__AccessEnabled=true` korunur. E-posta modu varsayılan olarak `Local`, otomatik parola sıfırlama kapalıdır. Boş pickup diziniyle Local modunda e-posta teslimi kapalıdır. `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` açık proxy yapılandırmasında uygulamanın açılışını engeller.

#### 6.2.1 SMTP ve işletme sahibi parola sıfırlama

Mevcut Coolify Dockerfile uygulamasında değerleri uygulamaya özel gizli runtime ayarlarına girin. Raw Compose şablonu da aşağıdaki değerleri yalnız uygulama container'ına aktarır. `IdentityEmail__Smtp__Password` bir runtime sırrıdır. Örnek dosyada boş bırakılır ve depoya, build argümanına veya loga yazılmaz.

| Değişken | Değer |
| --- | --- |
| `IdentityEmail__Mode` | `Smtp` |
| `OwnerPasswordReset__Enabled` | Otomatik sıfırlama için `true` |
| `IdentityEmail__PublicOrigin` | İzole pilot uygulamasının izin verilen HTTPS adresi, ör. `https://pilot.example.test` |
| `IdentityEmail__Smtp__Host` | Gmail için `smtp.gmail.com` |
| `IdentityEmail__Smtp__Port` | `587` zorunlu STARTTLS veya `465` bağlantı başından itibaren TLS |
| `IdentityEmail__Smtp__Username` | Gönderen hesabın tam adresi |
| `IdentityEmail__Smtp__Password` | Gmail için hesabın oluşturduğu App Password |
| `IdentityEmail__Smtp__FromAddress` | Gönderen adresi veya sağlayıcının izin verdiği doğrulanmış diğer adres |
| `IdentityEmail__Smtp__DailyLimit` | UTC günü başına deneme sınırı. Varsayılan `50`, aralık `1–500` |

SMTP modunda eksik ayar veya geçersiz HTTPS origin açılışta reddedilir. TLS sertifikası doğrulanır. Teslim hataları sınıflandırılarak loglanır. Alıcı, kimlik bilgisi, token ve sağlayıcının ham yanıtı loglanmaz. Gmail App Password oluşturmak için hesabın iki adımlı doğrulamasını açın. [Google App Password](https://support.google.com/accounts/answer/185833), [Gmail SMTP ayarları](https://developers.google.com/workspace/gmail/imap/imap-smtp).

Parola sıfırlama kuyruğu, SMTP gönderiminden önceki geçici hataları ve sunucunun açık geçici ret yanıtlarını sınırlı olarak tekrarlar. Gönderim başladıktan sonra son yanıt doğrulanamazsa sonuç belirsiz olarak kaydedilir ve otomatik tekrar durur. Kullanıcıya ulaşmış bir bağlantı süresi dolana kadar bir kez kullanılabilir. SMTP zaman aşımı uyarı olarak kaydedilir. Çağıranın işlemi iptal etmesi kendi başına zaman aşımı uyarısı üretmez.

Kurtarma e-postası doğrulamasında kesin gönderim hatası, yalnız ilgili isteğin token özetini iptal eder. Son SMTP yanıtı kaybolursa API `202 Accepted` döndürür ve önceden kaydedilmiş bağlantı bir kez kullanılmak üzere 30 dakika geçerli kalır. Bu durum gelen kutusuna teslimi doğrulamaz. Yeni talep önceki bağlantıyı geçersiz kılar. Doğrulama isteği arka planda tekrar gönderilmez.

Parola sıfırlama için süreç SMTP kabulü ile kuyruk durumunun kaydı arasında çökerse veya PostgreSQL sonucu kaydedemezse işin süresi dolan kilidi tekrar alınabilir. Bu aralıkta aynı e-posta yeniden gönderilebilir. Her iki kopya da aynı tek kullanımlık bağlantıyı taşır.

Otomatik sıfırlama için aktif Owner hesabında MFA açık, hesap ve kurtarma e-postaları doğrulanmış olmalıdır. `/api/auth/password-reset-options` yanıtındaki `available:true` yapılandırmayı doğrular. Teslimi doğrulamak için ayrıca onaylanmış bir test hesabıyla e-postanın ulaştığını, bağlantının doğru HTTPS adresini açtığını, tek kullanıldığını ve yeni parolayla girişte MFA istendiğini kontrol edin. Kayıtlı ve kayıtsız adreslere aynı genel yanıt dönmelidir.

Otomatik isteği kapatmak için `OwnerPasswordReset__Enabled=false` kullanın. Bu ayar daha önce gönderilmiş bağlantıların kendi süre ve kullanım kurallarını değiştirmez. `IdentityEmail__Mode=Local` ve boş pickup ile e-posta doğrulama dahil SMTP teslimi kapanır. Bu değişiklik için şema yükseltmesi gerekmez.

### 6.3 Uzak işlem öncesi imaj ve migration paketi

Önceki GHCR bootstrap ve canary yönergeleri emekli edildi. Yeni [pilot release akışında](PRODUCTION-RELEASE.md) GHCR yayını isteğe bağlıdır. Registry'den bağımsız manuel hazırlık ve §6.6'daki Coolify Raw Compose yolu da kullanılabilir. Yerel CI imaj derlemesi tek başına registry yayını veya deployment başlatmaz.

1. Son PR head ve birleşen main CI başarılı olmalı. Kabul commit'ini, normal imaj digest'ini, PostgreSQL digest'ini ve şema son migration kimliğini sır içermeyen sürüm kaydına alın. Registry yayınlama şu an otomatik değildir; bu adım yapılmadan pilot hazır değildir.
2. Güvenilir CI/derleme makinesinde o commit'ten `deploy/Dockerfile` ile `docker buildx build --platform linux/amd64 -f deploy/Dockerfile --push -t <özel-registry>/<firma-imaji>:<commit> .` çalıştırılır. Bu bir komut şablonudur; placeholder'ları doldurun. Registry'yi özel tutun; push yetkisi yalnız builder'da, VPS/Coolify'da yalnız pull yetkisi. Digest için kabulü aynı imaj üzerinde yapın; etiketi değiştirmek sürüm kanıtı değildir. 4 GB VPS üzerinde kaynak build yapmayın.
3. Aynı commit'te, VPS dışında, migration SQL üretin. Örneğin Linux derleme makinesinde repo kökünde:

   ```bash
   dotnet restore src/Server/Server.csproj --locked-mode
   dotnet build src/Server/Server.csproj --no-restore
   dotnet tool restore
   mkdir -p .local/production-release
   ASPNETCORE_ENVIRONMENT=Development dotnet tool run dotnet-ef migrations script \
     --idempotent --no-build --project src/Server --startup-project src/Server \
     --output .local/production-release/migrations.sql
   sha256sum .local/production-release/migrations.sql deploy/app-user-grants.sql
   ```

   Buradaki Development yalnız SQL üreten tasarım sürecidir; HTTP uygulaması açılmaz. SQL'i inceleyin; commit/checksum eşliğinde `migrations.sql`, grants ve provisioning dosyalarını operatörün özel release dizinine aktarın. Migration HTTP başlangıcında veya Coolify pre-deploy otomasyonunda çalışmaz. Tamamen boş DB kurulumu ile mevcut DB yükseltmesini karıştırmayın.

### 6.4 Sunucu, TLS ve ilk DB (ayrı yetkili uzak oturumda)

1. Ubuntu24.04 AMD64, Docker Engine/Compose eklentisi ve self-hosted Coolify resmi kurulumunu seçilen sabit sürümle hazırlayın. Güvenlik güncellemeleri, SSH anahtarı, kapalı parola/root SSH girişi ve Hetzner firewall: 80/443 açık; SSH yalnız yetkili IP/VPN; 5432/8080 kapalı. Paneli HTTPS ve MFA ile yalnız işletim erişimine açın; Coolify/PostgreSQL panellerini herkese açık bırakmayın. Docker yayınlarının UFW'yi aşabilmesini hesaba katın; dış ağdan ayrıca tarayın. 4 GB yalnız tek sentetik pilot adayıdır; app768MiB+DB768MiB dışında Coolify/proxy/host payı izlenir, kapasite garantisi değildir. OOM, swap ve disk kullanımı kabulde ölçülür.
2. Firma DB TLS sertifikasını güvenli, ayrı bir makinede üretin: firmaya özel CA, server sertifikasında **SAN DNS:db** ve serverAuth, sonlu geçerlilik. Örnek OpenSSL sırası özel dizinde, terminal kaydı ve shell tracing kapalı:

   ```bash
   set +x
   umask 077
   openssl genpkey -algorithm RSA -aes-256-cbc -pkeyopt rsa_keygen_bits:3072 -out ca.key
   openssl req -new -x509 -sha256 -days 365 -key ca.key -subj /CN=fr-pilot-001-db-ca -out ca.crt
   openssl req -new -newkey rsa:3072 -nodes -keyout server.key -subj /CN=db -out server.csr
   printf 'subjectAltName=DNS:db\nextendedKeyUsage=serverAuth\n' > server.ext
   openssl x509 -req -sha256 -days 90 -in server.csr -CA ca.crt -CAkey ca.key \
     -CAcreateserial -extfile server.ext -out server.crt
   openssl verify -CAfile ca.crt -verify_hostname db server.crt
   ```

   CA private key parolası ayrı kasada; CA key/signer VPS'e taşınmaz. Yalnız server.crt/key ile public ca.crt güvenli kanaldan aktarılır. `DB_TLS_DIRECTORY` root dizini 0750, server.key root:postgres-grubu 0640; seçilen imajın `id postgres` çıktısıyla grup ID'sini doğrulayın (sabit 999 varsaymayın). Sertifika/hba0644, public CA0644 ve üst dizin app UID1654 tarafından geçilebilir olmalı. `deploy/production-pg_hba.conf` dosyasını TLS dizinine pg_hba.conf adıyla kopyalayın. Yeni HBA yalnız app_user için TLS+SCRAM kabul eder; admin yalnız container Unix socket'i üzerinden çalışır. Yerel TLS dosyalarını kopyalamayın. Sertifika sona erme alarmını kurun.
3. Ayrı yetkili Bash oturumunda, repo/release köküne geçin. Güvenilir root-owned env dosyasını okuyun; dosya yalnız bu şablonun shell-safe değerlerini içermeli. Komutlar aşağıda `dc` üzerinden **yalnız bu pilotu** hedefler:

   ```bash
   set -euo pipefail
   set +x
   umask 077
   ENV_FILE=/srv/fr-pilot-001/production.env
   set -a
   . "$ENV_FILE"
   set +a
   [[ "$INSTANCE_ID" =~ ^fr-pilot-[a-z0-9-]+$ ]]
   [[ "$POSTGRES_PASSWORD" =~ ^[a-fA-F0-9]{64}$ ]]
   [[ "$APP_DB_PASSWORD" =~ ^[a-fA-F0-9]{64}$ ]]
   [[ "$POSTGRES_PASSWORD" != "$APP_DB_PASSWORD" ]]
   dc() { docker compose --project-name "$INSTANCE_ID" --env-file "$ENV_FILE" -f deploy/compose.production.yaml "$@"; }
   dc config --quiet
   ```

4. Yeni hedefi envanterde doğrulayın. INSTANCE_ID, domain ve volume/ağ isimleri başka kurulumda bulunmamalı. Önce aşağıdaki isimlerin **hepsinin yokluğunu** `docker volume inspect` / `docker network inspect` ile kontrol edin; varsa durun, silmeyin/üzerine kurmayın. Sonra:

   ```bash
   docker volume create --label tr.firmarandevu.instance="$INSTANCE_ID" "${INSTANCE_ID}-db"
   docker volume create --label tr.firmarandevu.instance="$INSTANCE_ID" "${INSTANCE_ID}-keys"
   docker network create --internal --label tr.firmarandevu.instance="$INSTANCE_ID" "${INSTANCE_ID}-database"
   docker network create --subnet 172.30.42.0/24 --label tr.firmarandevu.instance="$INSTANCE_ID" "${INSTANCE_ID}-ingress"
   dc pull
   dc up -d --wait db
   dc exec -T db psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < deploy/production-provision.sql
   ```

   Subnet temsili; host/VPN/diğer firma ağlarıyla çakışmamalı. `TRUSTED_PROXY_IP` bu ağın boş sabit adresi olmalı. Provision SQL yalnız boş hedef içindir, var olan rolde fail-closed durur; tekrar çalıştırarak parola rotasyonu yapılmaz. DB admin sırrı app'e verilmez. Migration sahibi NOLOGIN `migration_owner`; app_user superuser, şema sahibi veya migration rolü üyesi değildir.
5. Yalnız bu yeni DB'de kontrollü migration ve mevcut dar grant dosyasını çalıştırın:

   ```bash
   dc exec -T -e PGOPTIONS='-c role=migration_owner -c lock_timeout=5s -c statement_timeout=120s' db \
     psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < .local/production-release/migrations.sql
   dc exec -T db psql -X -q -U postgres -d firma_randevu -v ON_ERROR_STOP=1 < deploy/app-user-grants.sql
   dc exec -T db psql -X -U postgres -d firma_randevu -v ON_ERROR_STOP=1 \
     -c 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";'
   ```

   SET ROLE yalnız bu admin socket oturumunda geçerlidir; HTTP uygulamasına migration yetkisi/credential verilmez. `btree_gist` provisioning'de admin tarafından kurulur. İlk hata/timeout'ta durun; otomatik tekrar/Down yok. Son migration ve şema/grant kontrolü kayıttaki sürümle eşleşmeli. `app_user` için `has_schema_privilege(...,'CREATE')=false`, `rolsuper=false`, `rolcreatedb=false`, audit UPDATE/DELETE ve abonelik yazma reddi doğrulanır. Readiness yalnız SELECT1 yapar; migration kabulü yerine geçmez.

### 6.5 İlk Owner ve MFA

Proxy henüz bu ağa bağlı olmadan, aynı kabul imajından tek seferlik CLI çalıştırın; internetten kayıt ucu yoktur. Yalnız sentetik `.test` e-posta, güçlü benzersiz parola kullanın. Terminal kaydı/tracing kapalı; parolayı komut argümanına veya dosyaya yazmayın:

```bash
read -r -p 'Sentetik Owner e-posta: ' APP_BOOTSTRAP_OWNER_EMAIL
read -r -s -p 'Owner parolası: ' APP_BOOTSTRAP_OWNER_PASSWORD
printf '\n'
export APP_BOOTSTRAP_OWNER_EMAIL APP_BOOTSTRAP_OWNER_PASSWORD
bootstrap_status=0
dc run --rm --no-deps --label traefik.enable=false \
  -e APP_BOOTSTRAP_OWNER_EMAIL -e APP_BOOTSTRAP_OWNER_PASSWORD app bootstrap-owner || bootstrap_status=$?
unset APP_BOOTSTRAP_OWNER_EMAIL APP_BOOTSTRAP_OWNER_PASSWORD
test "$bootstrap_status" -eq 0
```

Komut yalnız boş Identity DB'de hesap açar; ikinci kez çalıştırmak hesap/parola sıfırlamaz. App Data Protection volume'u UID1654 tarafından yazılabilir olmalı; volume'un imajdaki `/app/keys` dizin sahipliğini devraldığını doğrulayın, 0777 vermeyin. Sunucunun encrypted disk seçimi ve erişim sınırı belgelenmeli: mevcut Data Protection XML'leri volume'da uygulama düzeyinde sertifikayla şifrelenmiyor; root/Docker host ihlaline karşı ayrı VM/anahtar kasası güvencesi iddia edilmez. DB ve keys yedekleri aşağıdaki gibi ayrıca şifrelenir.

İlk HTTPS parola girişi yalnız MFA kurulumuna eriştirir; doğrulayıcı uygulama kurulup TOTP onaylanmadan Owner işlemleri açılmaz. Kurtarma kodlarını bir kez ayrı kasaya alın; log/screenshot/sohbete koymayın. Logout sonrası parola+TOTP ile tekrar giriş, MFA'sız yetki reddi, kurtarma kodu tek kullanım, CSRF reddinde yazmama, cookie Secure/HttpOnly/SameSite/host-only ve restart sonrası oturum/anahtar sürekliliği kabul edilir. SMTP kapalı olduğundan otomatik e-posta kurtarma çalışmaz; bağımsız sahiplik doğrulaması gerektiren mevcut operatör prosedürü ayrı yetkiyle uygulanır.

### 6.6 Coolify ayarları ve proxy bağlantısı

1. Project → ayrı pilot Environment → New Resource → Git repository `fatihemrertekin/firma_randevu_sistemi`. Gerekirse salt okuma deploy key. Branch: başarılı CI sonrası main, kabul commit'ini sabitleyin. Build strategy/pack: **Docker Compose**; Base Directory `/`; Compose Location `/deploy/compose.production.yaml`.
2. Advanced → Docker compose → Compose deployment: **Raw (deploy file as-is)**. Connect to predefined/shared network kapalı. Otomatik deploy/webhook ve preview kapalı; manuel sürüm geçişi. Repository koruma bu dosyada gerekmez: bind'lar özel `/srv/...` dosyalarına gider, repo script'i container'a mount edilmez. Custom build/start ve otomatik migration komutu eklemeyin. Registry'de yalnız pull yetkisini yapılandırın.
3. Resource Environment Variables'a §6.2'deki 10 anahtarı girin; sır olanları masked/secret tutun, build/preview ortamına vermeyin. Dolu env dosyasıyla panel değerleri aynı hedefi göstermeli. Raw Compose'ta `name` sabitlemiyoruz: Coolify proje ismi farklı olabilir, dış volume/ağ adları kalıcıdır. Host CLI ile ön hazırlanan **yalnız db container'ını** `dc stop db` ve ardından `dc rm -f db` ile kaldırın; önce isim/mount/INSTANCE_ID'yi doğrulayın. Volume veya ağ silinmez. Aynı DB volume'unu iki PostgreSQL süreci aynı anda açmamalı. Coolify'ın yaratacağı app/DB container'larının mount'larını inceleyin.
4. Servers → server → Proxy → Configuration: Traefik'in mevcut network bağlantılarını koruyarak bu firmanın ingress external ağını ekleyin ve coolify-proxy servisine `ipv4_address: <TRUSTED_PROXY_IP>` ile bağlayın. Top-level network tanımında `external: true`, `name: <INSTANCE_ID>-ingress` kullanın. DB ağına proxy bağlamayın. Konfigürasyonu **Coolify UI'da** kaydedin; host dosyasına tek seferlik elle yama restart'ta kaybolabilir. Proxy restart'ı bu yeni hostta yapın; başka kurulum varsa ayrıca etki değerlendirin. Mevcut `http`/`https` entrypoint ve `letsencrypt` resolver adlarının şablonla eşleştiğini doğrulayın.
5. App için Domains alanından ikinci etiket seti/otomatik domain üretmeyin. Raw şablon APP_HOST için HTTP→HTTPS yönlendirmesi ve TLS router'ı içerir. Gerçek DNS A/AAAA kaydını hazırlayın; IPv6 çalışmıyorsa AAAA yayımlamayın. CDN/ikinci proxy bu kabulde yoktur; bir hop varsayımını bozmayın. Traefik entrypoint `forwardedHeaders.insecure` kapalı olmalı; istemciden gelen sahte başlıkları güvenilir sayan upstream eklemeyin.
6. Deploy sonrası generated Compose ve `docker inspect` üzerinden app'in yalnız firma database+ingress, DB'nin yalnız internal database, proxy'nin yalnız ingress yolunda olduğunu, host portu yayınlanmadığını, IP/volume/digest/resource/UID/read-only/log sınırlarını kontrol edin. Kontrol çıktıları sır içerebilir; yalnız redakte edilmiş kanıt kaydedin. Hatalı IP ile forwarded proto kabul edilmez ve ürün isteği 400 olur; CIDR/evrensel güven açarak düzeltmeyin. IP'yi doğru sabitleyin.

### 6.7 Şifreli uzak yedek, temiz restore ve rollback

İnternet pilot kabulünden önce host dışı depolama, bölge/saklama ve sorumlu seçilir. Günlük DB `pg_dump -Fc`, aynı firmanın keys volume'u, DB TLS private key/public CA, secret config ve sürüm/migration/checksum manifest'i tutarlı bir paket olarak alınır. Yazmayı ve gönderimleri durdurup in-flight işlemleri bitirin; bu ilk pilotta bütün dış gönderimler zaten kapalıdır. Canlı PGDATA volume kopyasını dump yerine kullanmayın. Owner/MFA/DP anahtarları kişisel sırdır; ham paketi log/Git'e koymayın.

Paket, örneğin ayrı bir **age recipient public key** ile şifrelenip aktarılır; decrypt private key ve storage hesabı kurtarma bilgisi host dışında ayrı kasada tutulur. Yedek yükleme hesabı mümkünse mevcut yedekleri silememeli; ayrı restore yetkisi ve saklama/immutability kullanın. Windows DPAPI bu Linux kurtarma yöntemi değildir. Sağlayıcı/araç/anahtar sorumlusu seçilmeden otomatik host dışı yedek kuruldu denmez. §3'teki RPO≤24saat/RTO≤4saat yalnız hedef, gerçek saat ölçümüyle doğrulanır.

Temiz restore provası: farklı InstanceId/domain ve **yeni boş volume/ağlarda**, uygulama ve bütün gönderimler kapalıyken decrypt/checksum → roller/extension → aynı sürüm DB dump restore → aynı firmaya ait DP/config/TLS → kontrollü gerekli migration/grants → `deploy/Invalidate-RestoredPublicAccess.sql` → güncel iptal/kimlik mutabakatı → anonim/MFA/yetki/veri ve restart testleri. Canlı kaynak volume'una restore yok; iki yazıcı açılmaz. Eski token/receipt ve SMS bütçesi yeniden geçerli olmamalı; silinen/iptal edilen hesaplar yedekten canlandırılmaz. Güncel bağımsız kimlik yetki kaynağı yoksa restore internetten kapalı kalır, hesap incelemesi yapılmadan açılmaz. Merkezi operatör bu pakette yoktur; kendi DB/kimlik/MFA/keys sınırı ve `Invalidate-RestoredOperatorAccess.sql` prosedürü ayrı kalır.

Yükseltme: kabul edilmiş eski digest/config/şema kimliği + şifreli doğrulanmış yedek → yazmayı durdur → tek kontrollü migration → yeni digest → ilgili kabul → aç. Hata halinde yeni yazmaları durdurun. Yalnız mevcut şemayla uyumu test edilmiş önceki imaja dönün; otomatik Down/restore yok. Restore sonraki yazıları kaybettirir; veri kaybı kapsamı ve yetki ayrıca belirlenir. Coolify Rollback yalnız imajı geri alır; DB/DP/config uyumunun kanıtı değildir.

### 6.8 İzleme ve yayına geçiş kapısı

Host dışında HTTPS live/ready alarmı; sertifika ve DB sertifikası sona erme, son başarılı yedek yaşı, decrypt/restore kontrolü, disk/inode, RAM/OOM/swap, CPU, PostgreSQL bağlantı sayısı, restart ve HTTP5xx gözlenir. Container healthcheck başarısızlığı otomatik restart garantisi değildir; alarm/operatör müdahalesi gerekir. Alıcı/sorumlu seçilir, kasıtlı kontrollü kesintide gerçek alarm ve düzelme bildirimi denenir; sır/PII mesajlara konmaz. İlk eşik sürekli %70 RAM/disk; tek sayı kapasite ölçümü değildir.

Uzak kabul bitmeden **production hazır** denmez: gerçek DNS/sertifika/HTTP yönlendirme, bilinmeyen Host reddi, sahte forwarded IP/proto/host reddi, doğru IP/rate-limit, MFA+cookie+CSRF, anonim401/Staff403, kapalı SMTP/WhatsApp ve sıfır dış gönderim, kaldırılan OTP uçlarında404, DB dış port/diğer firma ağ TCP reddi, TLS yanlış CA/host reddi, migration/grant/Owner tekrar reddi, dört responsive genişlikte gerçek tarayıcı ve CSP/asset uyumu incelemesi, iki restart, temiz restore+eski erişim iptali, uyumlu rollback, bağımsız gerçek alarm ve 4GB kaynak ölçümü gerekir. Bu hazırlık CSP sertifikasyonu, gerçek Coolify veya uzak backup kabulü değildir.

Abonelik operatörü servisi/Identity DB/ağı/domaini bu Compose'a eklenmez. Firma uygulaması mevcut abonelik erişim kurallarını korur; DB'ye elle ödeme uydurulmaz. Operatörün ayrı MFA ve dar hedef DB modeli ayrıca kabul edilmeden internete açılmaz. Gerçek müşteri verisi, SMS, tahsilat ve hukuki aktarım kapıları bu sentetik pilotun dışında kalır.


## P13 sonrası eski production ayarları ve worker geçiş kontrolü

Bu bir çalıştırma planıdır; mevcut production ayarları/konteynerleri görülmedi veya değiştirilmedi. Yalnız repo yapılandırmasından envanter çıkarıldı. Gerçek hedef ayrıca yetkilendirilene kadar aşağıdaki işlemler yapılmaz.

| Eski runtime anahtarı | P13 davranışı / geçiş notu |
| --- | --- |
| BookingVerification__Enabled, BookingVerification__HmacKey | P13 rezervasyonunda okunmaz; OTP uçları kaldırıldı. HMAC yalnız eski şifreli arşiv bütünlüğü için gerekli olabilir; arşiv/anahtar envanteri olmadan kasadaki eski anahtarı silmeyin. |
| BookingSms__DispatchEnabled, BookingSms__BudgetApprovalId | P13 DI/worker/bütçe akışında kullanılmaz. Eski binary durdurulup gönderim engellenmeden rollback config’ine bırakmayın. |
| Netgsm__Enabled, Netgsm__RemindersEnabled | Eski süreçte her ikisi de false; yeni sürümde adaptör kaydı yok. Yalnız env dosyasını değiştirmek eski çalışan süreci durdurmaz. |
| Netgsm__Username, Netgsm__Password, Netgsm__Header, Netgsm__MaximumUnitPriceTry, Netgsm__ReminderMaximumUnitPriceTry | P13 runtime’ına aktarılmaz. Gerçek sağlayıcı sırrı varsa iptal/rotasyon ayrı yetkili işlem; repo/loga alınmaz. |
| AppointmentReminders__Enabled | Eski SMS hatırlatma kapısı kaldırıldı. Aynı adlı AppointmentReminderWorker P13’te yalnız WhatsApp ProcessOne çağırır; sınıf adı SMS taşıyıcısının çalıştığı anlamına gelmez. |
| PublicBooking__AccessEnabled | SMS anahtarı değildir; P13’te varsayılan true ve güvenli müşteri sonucu/iptalini açar. Eski false override kalırsa kayıt oluşabilir ama müşteri bağlantısı503 verir; gelecekteki kurulum kabulünde kontrol edin. |
| WhatsApp__Enabled, WhatsApp__DispatchEnabled | Yeni/korunan ayrı kapılar; varsayılan false. Owner ayarı ve maliyet kabulü de ayrıca gereklidir. Eski SMS anahtarının kaldırılması bunları açmaz. |

İleride yetkili geçişte: firma/domain/DB/anahtar ve çalışan image digest’ini doğrula; aynı DB’yi kullanan eski app/worker replica, cron, servis veya kuyruk tüketicilerini envanterle. Eski SMS gönderimlerini kapatıp süreçleri kontrollü durdur; başlamış çağrıyı iptal edilmiş varsayma, belirsiz denemeyi uzlaştır. Şifreli yedek ve ayrı migration rolüyle ileri şema/grant adımını uygula; yeni digest ile tek yazıcı aç, sağlık ve anonim SMS’siz rezervasyon→Owner paneli/erişim kabulünü yap. Feature/dispatch false ve sıfır dış gönderim kanıtını ayrıca kontrol et. Kimlik e-postası, MFA/TOTP ve parola sıfırlama ayarları SMS temizliği diye kaldırılmaz.

Rollback yalnız uygulama imajını eskiye çevirmek değildir: eski binary ve eski env birlikte SMS/OTP’yi yeniden açabilir, yeni erişim/izin sözleşmesini anlayamaz. P13’ün yeni kanıt/kota/creation-proof kayıtları varken silici Down reddedilir. Gönderim kapalı, SMS ağ çıkışı engelli, şema uyumlu önceden denenmiş binary veya ileri düzeltme tercih edilir. Restore’da DB/firma/DP eşleşmesi, güncel migration/grant ve erişim/izin/bağlantı iptal betiği zorunlu kabul kapılarıdır; eski SMS bütçesi, eski doğrulama receipt’i veya müşteri izni canlandırılmaz. Veri kaybettiren restore/temizlik bu GitHub görevinin parçası değildir.

Güvenli saklama/otomatik temizlik tasarımı ve geçmişe uygulama sınırı [P13 saklama planındadır](plans/P13.md#amaçla-sınırlı-saklama-ve-otomatik-temizlik-planı). Mevcut geçmiş tablolarını doğrudan silmeyin.
