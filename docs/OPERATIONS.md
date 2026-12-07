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

## 3. Yedek ve kurtarma

- Şifreli host dışı yedek: DB, dosya, anahtar ve kurulum bilgisi; ayrı erişim anahtarı. Canlı volume kopyası tutarlı DB yedeği değildir; Coolify yedeği uygulama verisini kapsıyor varsayılmaz. İlk hedef RPO <=24 saat/RTO <=4 saat; ölçmeden sözleşmeyle garanti etme. Gerekiyorsa WAL/PITR.
- Günlük yedek/hata/disk/kuyruk kontrolü; aylık restore/güncelleme provası. Öneri 7 günlük+4 haftalık yedek; hukuki silme/saklamayla kesinleştir. Restore silinen kişiyi geri etkinleştirmesin; kurtarma anahtarı ayrıca korunmalı.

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
