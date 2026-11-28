# ADR-019 — Database-per-Tenant ve merkezi platform

MT02 tasarımı onaylandı. MT03 merkezi platform temeli, izole ve sentetik yerel PoC kapsamında kabul edildi.

## Uygulama ve veri sahipliği

- Ortak ASP.NET Core ve React, işletme başına ayrı PostgreSQL DB kullanan Modular Monolith olarak çalışır. Başlangıçta tek PostgreSQL instance, ayrı DB ve roller az işletim yüküyle açık veri sınırları sağlar. Ortak süreç veya cluster ihlali, erişebildiği birden fazla işletmeyi etkileyebilir.
- Platform DB, mevcut `OperatorControlDb` ve `control` migration zincirini kullanır. `Servers`, `Installations` ve `OperationAuditLogs` tek envanterdir. `Installation.Id` değişmez TenantId, `Code` normalize slug. `Domain` ve `DomainVerified` gelecekteki özel domain ihtiyacı için korunur. PostgreSQL yerleşimi güvenilir yapılandırmadaki opak sunucu referansına dayanır.
- Operatör ayrı uygulama ve Identity DB kullanır. MFA, CSRF, host-only oturum ve ayrı Data Protection sınırı korunur. MT yerelinde mevcut Identity konteyneri korunur. Platform mevcut işletme PostgreSQL konteynerinde ikinci DB'dir. Üretim yerleşiminin kabulü ayrıdır.
- Müşteri, randevu, işletme Identity ve abonelik/ödeme kayıtları işletme DB'sinde kalır. [ADR-011](011-subscription-record-authority.md) ve [ADR-012](012-central-subscription-targets.md) uyarınca mali transaction kilitleri, trigger, tekrar anahtarı ve Owner salt okunur yetkisi korunur. Merkezi mali tablo veya çift yazım kurulmaz.

## Yönlendirme ve yetki

`control."RoutingTargets"` dahili salt okunur bir görünüm. Yalnız açık `CentralPath` modundaki aktif ve bağlantı metadata'sı eksiksiz kayıtları verir. Mevcut kayıtların varsayılanı `Domain` olarak korunur ve merkezi görünümde yer almaz. Sentetik kayıtlar tenant domain'i veya sahte doğrulama kullanmaz. Aktivasyon MT07'de DB kimliği, rol, şema ve hedefi doğrulayacaktır. Taslak API'si aynı transaction'da Draft ve audit yazar. DB trigger'ı çalışma rolünü yönlendirilemeyen taslağa sınırlar. Güncellemelerde `Version` kontrolü ve `RoutingRevision` artışı korunur.

MT04A merkezi URL kararı, önceki host-only ve işletme başına subdomain kararlarının yerini alır. `panel.firmarandevu.com/isletme/{slug}` yönetim ve `randevu.firmarandevu.com/{slug}` rezervasyon yüzeyleridir. Her yüzey kendi prefix altındaki `/api/…` rotalarına sahiptir. İşletme çözümlemesi sabit host ve o yüzeyin doğrulanmış slug segmentiyle yapılır. Tanıtım ve Operatör hostları ayrıdır. Yerelde `panel.firma.test` ve `randevu.firma.test` TestServer Host başlıkları kullanılır. Wildcard DNS/SSL gerekmez. Mevcut canlı subdomain bağlantıları ayrı geçiş onayı ister. Rezervasyon hostunun kökü ileride marketplace için değerlendirilebilir.

Güvenilen proxy ve host/path doğrulamasını endpoint routing izler. Endpoint yüzeyi, slug ve platform hedefi doğrulanınca tek request scope'a bağlanır. İstemci başlık, cookie, query veya gövdesi DB seçmez. Varsayılan tenant ve fallback yoktur. İş sorgusundan önce aynı açık bağlantıda gerçek endpoint, DB adı, kalıcı TenantId, rol ve EF geçmişi doğrulanır. Yeniden açılışta EF doğrulamayı tekrar yapar. MT04A'da pooling kapalı ve bağlantı sayısı sınırlı.

PostgreSQL sahip rolü NOLOGIN. Ayrı migrator, operatör platform yöneticisi, routing okuma, Operatör Identity, tenant runtime ve mali yazma rolleri kullanılır. Routing rolü görünümü ve yalnız migration kimliği sütununu okur. Platform ve tenant marker'ları DB OID'ye bağlı PostgreSQL katalog kayıtlarıdır. Endpoint ve runtime secret referansları ayrı yerel profil haritalarına bağlıdır. Credential tenant, endpoint, DB ve rolle eşleşmelidir. Profil yalnız MT04A sentetik loopback kabulü içindir. TLS ve gerçek ağ sınırları production kabulüne dahildir.

MT04A `Synthetic` modu yalnız Development'ta ayrı ve geçici yönlendirme kabulü içindir. Bu modda ürün, Identity, yönetim CLI ve worker kayıtları kapalıdır. `SingleTenant` geçiş modu mevcut 9080'i korur.

### MT04B kimlik ve oturum kararı

- Açıkça seçilen Development `SyntheticIdentity` modu panel kökünde ve `/giris` yolunda ortak formu DB açmadan sunar. Parola doğrulanmış `/isletme/{slug}/api/auth/login` yoluna POST edilir. `/isletme/{slug}/giris` doğrudan giriş adresidir. Rezervasyon hostunda veya tenant öneki dışında kimlik API'si sunulmaz. Mod yalnız loopback Kestrel üzerinde çalışır. Ürün API'leri, yönetim CLI'si ve worker'lar kapalıdır.
- Güvenilen proxy → Host/ham path → endpoint routing ve yüzey → global/IP sınırı ve origin → platform çözümleme → aynı bağlantıda tenant DB kimlik doğrulaması → değişmez request scope → authentication → authorization ve antiforgery → izinli Identity handler. Tenant ve tarayıcı oturumu claim'leri, SecurityStamp veya hesap sorgusundan önce kontrol edilir. ASP.NET Core Identity, Owner ve Staff politikaları ile doğrulanmış MFA bilgisi korunur.
- Normal oturum ve MFA challenge cookie'leri değişmez TenantId'ye göre adlandırılır ve ayrı Identity scheme amaçlarıyla korunur. Host-only, HttpOnly, SameSite=Strict, Path=/. Yerel sentetik HTTP için Secure yalnız HTTPS isteğinde uygulanır. Production TLS ve `__Host-` öneki ayrı kabul ister. Normal ticket 8 saat, hatırlanan ticket 12 saat, MFA challenge 5 dakika. Oturum süresi kaydırılmaz. Tarayıcı profili başına tek etkin oturumu, ticket içindeki opak seçici ile panel cookie'sinin eşleşmesi belirler. Yalnız başarılı parola adımı seçiciyi yeniler. İki açık giriş yarışırsa tarayıcıya son ulaşan başarılı giriş geçerli olur. Gecikmiş logout, MFA veya refresh yanıtı kendi tenant cookie'sine işlem yapabilir.
- Tenant key ring'i doğrulanmış TenantId ile `.local/mt/mt04b/keys/tenants/{TenantId}` altında ayrılır, kayıtlı kimliklerle sınırlıdır ve süreç boyunca yeniden kullanılır. Windows anahtarları kullanıcı DPAPI ile korunur. Framework antiforgery için ayrı panel key ring'i kullanılır. AdditionalData imzası değişmez TenantId, anonim/oturum durumunu ve oturum seçicisini bağlar. MFA başlarken seçici yenilenir. Framework ayrıca kullanıcı kimliğini doğrular. Bu panel ring yalnız antiforgery içindir. Operatör ve legacy key ring'leri ayrıdır. Ortak uygulama sürecinin ele geçirilmesi erişebildiği tenant'ların anahtarlarını ve kimlik verisini etkileyebilir.
- Identity token provider'ları, reset envelope ve outbox payload tenant ring'indedir. Yeni grant ve audit kayıtlarındaki `InstanceId`, doğrulanmış TenantId'nin GUID gösterimidir. Davet hash'i TenantId'ye de bağlıdır. Tarihsel audit saklanır. Legacy anahtarlar ve bekleyen token'lar yeni oturuma aktarılmaz. Canlı geçişte eski davet ve grant'lerin kapatılması, bekleyen bildirimlerin karantinaya alınması ve doğrulama sonrası yeniden üretimi ayrı planlanır.
- Panel origin'i dışındaki POST reddedilir ve antiforgery zorunludur. Tüm uygulama 600/dakika ve güvenilen IP başına 120/dakika ile sınırlıdır. Login ve benzeri işlemler için sabit endpoint şablonu ve IP başına 10/5 dakika, ilgili hesap işlemleri için TenantId, UserId ve amaç başına 10/5 dakika sınırı bulunur. Identity 5 başarısız denemede ilgili hesabı 15 dakika kilitler. Anonim key'lerde serbest slug ve e-posta kullanılmaz. Ortak 600/dakika sınırının ürün trafiğine etkisi ileride ölçülür.
- Kimlik sayfaları ve API yanıtları `no-store`, `no-referrer` ve CSP ile sunulur. Kimlik istemcisi hassas tarayıcı depolaması kullanmaz. Tenant geçişi yeni doküman yükler. Bekleyen istekler doküman kapanırken iptal edilir. Sekmeler yalnız değer taşımayan oturum değişikliği bildirimi alır ve durumu sunucudan yeniler. Aynı origin'de çalışan XSS diğer tenant oturumlarını etkileyebilir. Ürün önbelleği, istemci durumu ve genişletilmiş XSS kabulü MT05A ve MT06 kapsamındadır.
- SMTP doğrulama ve Owner self-service teslimi yerel uygulamada kapalıdır. Sentetik test fake'i şifreli payload ve geçerli grant zincirini doğrular. MT05C, güvenilir panel origin'i ile doğrulanmış slug'dan link üretimini ve tenant kapsamlı gönderim worker'ını ele alacaktır. MT07, ilk hesap ve tenant key ring'ini güvenli şekilde oluşturmalı, ayrı yedek ve restore provasını tanımlamalıdır. Windows DPAPI ile oluşturulan yerel anahtarlar başka kullanıcıya veya sunucuya taşınabilir yedek sayılmaz. Production anahtar şifreleme ve kurtarma yöntemi ayrı kabul ister.

### MT04 zorunlu kabul koşulları

- Farklı `ServerId` kayıtları aynı fiziksel PostgreSQL endpoint'ini gösterebilir. MT04A, iş sorgularından önce gerçek endpoint'i, DB kimliğini, değişmez `TenantId` değerini, runtime rolünü ve şema uyumluluğunu doğrulamalıdır.
- Yeni tenant DB'lerinde `PUBLIC CONNECT`, `TEMP` ve ilgili varsayılan nesne yetkileri güvenli biçimde düzenlenir. İzin sınırı MT04A sentetik kurulumlarında ve MT07 otomatik provisioning'inde test edilir.
- Platform ve tenant şema uyumluluğu bağlantı ve yönlendirme sırasında da kontrol edilir. Readiness dışında da doğrulama başarısızsa işlem kapalı hata verir.
- MT04A'da dinamik yönlendirme sentetik kabul kapsamıyla sınırlıdır. Gerçek ürün erişimi için MT04B tenant kimliği ve oturum izolasyonu kabulü gerekir.
- EF migration ile deployment SQL'deki trigger ve grant'ler birlikte doğrulanır.

### MT04B yerel kabulü ve sonraki aşamaların koşulları

MT04B izole ve sentetik yerel PoC kapsamında kabul edildi. Üretim güvenliği, kapasitesi, bağlantı havuzu, gerçek ağ izolasyonu, TLS ve anahtar restore kabulleri açıktır. [PR #5](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/5)

- MT07, yeni tenant'ın doğrulanmış endpoint ve credential bilgilerini, bağlantı slotunu ve Data Protection key ring kapsamını güvenli biçimde tanımalıdır. `TenantIdentityKeys` ve `TenantResolver` başlangıçta oluşturulan sabit tenant listeleri kullanır. Provisioning sırasında yeni kaydın nasıl tanınacağı ve doğrulanacağı değerlendirilmeli, kontrolsüz dinamik kayıt eklenmemelidir. İlk Owner hesabı güvenli biçimde oluşturulmalı ve ortak varsayılan parola kullanılmamalıdır.
- Yerel Windows DPAPI anahtarları taşınabilir production yedeği olarak kullanılamaz. Üretim anahtar şifreleme, yedekleme ve restore yöntemi ayrı doğrulanır. MT08 migration otomasyonundan önce asgari yedekleme ve restore mekanizması doğrulanır.
- Aktif tarayıcı oturumu seçicisi sunucu tarafında kalıcı oturum iptali sağlamaz. MT05A ve MT06, logout sonrasında eski oturumun yeniden kullanılmasını ve gerekli iptal politikasını değerlendirecektir. Çok sayıda tenant'a girişte cookie birikimi, aynı tenant'a tekrar girişte gecikmiş yanıtlar ve eşzamanlı sekmeler de sınanır.
- Yeni ürün endpoint'leri varsayılan olarak erişimi reddeder. Erişim için host, tenant scope, endpoint metadata ve authorization kontrolleri geçmelidir. MT05A ve MT06'da ortak origin altında XSS, cache, browser storage ve istemci state izolasyonu yeniden sınanır. Uygulama genelindeki 600 istek/dakika ve IP sınırlarının gerçek multi-tenant trafikteki etkisi ölçülür. Güvenlik sınırları ancak açık onayla gevşetilebilir.
- Gerçek SMTP, WhatsApp ve tenant-aware olmayan worker'lar MT05C'ye kadar kapalı kalır. Gerçek sağlayıcılar için ağ çıkış kabulü ayrıca gereklidir. Açık opt-in MT04B testleri MT06 kapsamlı yerel PoC'de ve ayrı onaylı production öncesi kabulde korunur.

### MT07 yerel provisioning kararı

- Ayrı Windows PowerShell komutu yalnız doğrulanmış yerel MT Docker Desktop PostgreSQL hedefinde çalışır. Mevcut `mt-local` yerleşimi açıkça etkinleştirilir. Host yürütücüsü platform güncellemeleri için `operator_control_migrator`, DB ve rol oluşturmak için yerel Docker yönetim yetkisi kullanır. Operatör HTTP rolü ve tenant uygulaması bu yetkileri almaz.
- `control.Installations` ve `OperationAuditLogs` tek envanterdir. Yerel işlem kimliği ile sunucunun ürettiği değişmez TenantId eşleşir. DB ve üç rol adı TenantId'nin tire içermeyen GUID biçiminden türetilir. DB, `ALLOW_CONNECTIONS=false` ile oluşturulur. PUBLIC izinleri kaldırılıp kalıcı tenant/kurulum marker'ları ve doğru CONNECT izinleri eklendikten sonra açılır. NOLOGIN sahip, yalnız kendi sahibe `SET ROLE` yapabilen migrator ve DDL/TEMP/mali yazma yetkisi olmayan runtime ayrı rollerdir.
- Draft ve Provisioning yönlendirmeye kapalıdır. `ReadyForActivation`, mevcut 16 karakterlik durum sütununda Provisioning olarak kalır. Tam şema sürümü ve aynı transaction'daki audit bu eşiği kaydeder. Active geçişi Version karşılaştırmasıyla yapılır ve RoutingRevision artar. Loopback rota kontrolü başarısızsa kurulum Failed durumuna çekilir. Platform durumu belirsizken yayımlanan yerel credential geri çekilebilir. Aynı işlem kimliği yarım işi doğrulayıp sürdürür. Bilinmeyen DB/rol/marker, işlem veya farklı Owner reddedilir. Kurulum komutu DB silmez.
- Release derlemesi kaynak commit'i ve SQL SHA-256 değerini bildirir. Mevcut 43 migration, doğrulanmış DB ve migrator üzerinde uygulanır. Sadece işletme profili ve ilk Owner hazırlanır. Owner işlemi serializable transaction ve mevcut Identity parola politikasıyla çalışır. Tekrar mevcut hesabın parolasını değiştirmez. `.test` e-postası için yerel Identity onayı gerçek e-posta doğrulaması sağlamaz. İlk Owner normal giriş ve MFA kurulumunu tamamlar. Abonelik ve ödeme kaydı oluşturulmaz. İlk abonelik politikası MT05B ve MT09 kapsamında kalır.
- Kullanıcıya özel ACL ile korunan credential, doğrulanmış TenantId'ye ait tek dosyaya atomik yayımlanır. Dosyaya platformun doğrulanmış Active rotası üzerinden ulaşılır ve alanlar endpoint allowlist, gerçek DB marker, rol ve migration geçmişi ile eşleştirilir. Eksik veya bozuk dosyada istek kapalı hata verir. Mevcut A/B profili ve endpoint listesi yerinde kalır. Slot ve key provider kimlik başına tek kez sağlanır. Süreç başına 128 kimliklik üst sınır ve mevcut 8 genel/4 tenant slotu korunur. Başlatma ve uygulama tarafından migration uygulanmaz. Yerel dosya yaklaşımı secret rotasyonu veya üretim secret store kabulü sağlamaz.
- Anahtarlar TenantId bazında tutulur. Ayrı provider ile yeniden açma aynı Windows kullanıcı kapsamındaki yerel süreklilik kanıtıdır. MT08 öncesinde tenant ve platform DB ile Operatör Identity için ayrı `pg_dump` ve izole restore kanıtı, DB/tenant/operation kimliği, sürüm ve checksum, rol ve ACL dökümü, secret referansları ve ayrı tenant/panel/Operatör key ring yedekleri gerekir. PostgreSQL dump'ı cluster rolleri, credential'lar veya anahtarları tek başına içermez. Restore hedefine yönlendirme, kimlik, haklar ve şema doğrulanana kadar kapalı kalır. Üretim anahtar taşınabilirliği, egress, TLS ve kapasite ayrı kabul ister.

- `TenantResources` süreç başına 128 farklı tenant kimliği tutabilir. Kaynak serbest bırakma ve provider yaşam döngüsü MT06 ve MT11'de değerlendirilecektir. Üretim kapasitesi ayrı ölçülür.
- Slug ve OperationId çakışmalarında mevcut kurulum korunur. Yarım kalan işlem aynı OperationId, doğrulanmış DB ve rol kimliğiyle sürdürülür. Normal Operatör API'sinde açılmış taslakların güvenli devri MT09 kapsamındadır. Yerel `EnableVerifiedLocalServer` ve CLI audit aktörü MT09'da gerçek Operatör kimliği ve yetkilendirmesiyle ilişkilendirilecektir.
- Windows credential dosyası ve DPAPI key ring yerel sentetik kabul kapsamındadır. Production secret store ve taşınabilir anahtar restore ayrı doğrulama gerektirir. MT08 öncesinde doğrulanmış asgari yedek ve izole restore zorunludur.

Aktivasyon commit'i, tam şema, Owner, credential ve key ring doğrulamalarından sonra gelir. `Active` durumu sentetik Identity rotasını erişime açar. `Verified` audit kaydı CLI'ın sonraki HTTP kontrolünü tamamladığını belgeler. CLI bu iki adım arasında sonlandırıldığında hazırlığı tamamlanmış tenant'ın sentetik Identity rotasına erişilebildi ve MFA ile yetki kuralları uygulandı. Aynı `OperationId` ile devam mevcut durumu doğrular. Son HTTP kontrolü başarısızsa `Failed` geçişi rotayı kapatır. Gerçek ürün endpoint'leri açılmadan önce MT05A erişim sözleşmesini belirler. MT09 operatör aktivasyonu ve belirsiz işlem kurtarma politikasını tamamlar.

MT07 tamamlayıcı kesinti kabulü izole ve sentetik yerel PoC kapsamında tamamlandı. Migration ortasında süreç kesintisi ve aynı `OperationId` ile devam, aktivasyon commit'i öncesi rollback, commit sonrası belirsiz sonuç, `Failed` telafisi ve yeni tenant kurulurken açık A/B oturumlarının korunması doğrulandı. [PR #6](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/6)

## İşletim ve ilerleme

Worker açık tenant scope ve sınırlı eşzamanlılıkla mevcut PostgreSQL iş/lease mekanizmalarını kullanır. Webhook ham imza ve doğrulanmış sağlayıcı–tenant eşlemesi olmadan tenant DB açmaz. SMS geri getirilmez. Gerçek sağlayıcılar ağ çıkış kabulüne kadar kapalıdır.

Mevcut 43 işletme migration'ı korunur. Yeni migration'lar açık hedef, şema geçmişi, yedek ve kontrollü pilot/dalga ile uygulanır. HTTP başlangıcında DDL yoktur. Tenant, platform, operatör ve anahtarlar şifreli host dışı yedek ve yanlış hedefe kapalı restore provası gerektirir. İmaj dönüşü uyumlu şemaya bağlıdır. Bir tenant'ın farklı sunucuya taşınması yeni yerleşim, revision ve tek yazıcı koşuluyla yapılır.

| Faz | Kabul hedefi |
| --- | --- |
| MT03 | Ayrı platform DB, envanter ve rol sınırları |
| MT04A | Fail-closed resolver ve scoped DB. Yerel sentetik kabul tamamlandı. |
| MT04A-P | [Sınırlı yerel sentetik kabul ve mimari devam kararı](../MT04A-P-PERFORMANCE.md) |
| MT04B | Tenant kimlik ve oturum güvenliği |
| MT07 | Öne alınan asgari güvenli provisioning otomasyonu |
| MT08 | Minimum yedek ve restore doğrulamasından sonra öne alınan asgari güvenli migration otomasyonu |
| MT05A/B/C | Ürün, rezervasyon ve worker modüllerinin tenant-aware uyarlaması |
| MT06 | Kapsamlı yerel PoC ve güvenlik kabulü |
| MT09 | Operatör yönetimi ve açık hedefli mali işlemler |
| MT10 | Gelişmiş yedekleme, restore ve tenant taşıma |
| MT11 | İleri ölçeklendirme, kaynak ölçümü ve birden fazla sunucu |
| MT12 | Staging, izinli CI, tam regresyon ve pilot |

MT07 ve MT08'de yalnız asgari güvenli otomasyon ürün modüllerinden önce alınır. Migration otomasyonu öncesinde minimum yedekleme ve restore mekanizması doğrulanır. MT04B ve MT05A kabulü, aynı origin'i paylaşan tenant'ların oturum, XSS, cookie, CSRF, tarayıcı depolama ve cache izolasyonunu kapsar.

MT04A-P kararı, yerel geliştirmede Database-per-Tenant, sabit panel ve rezervasyon URL'leri, ortak ASP.NET Core ve React, mevcut platform DB ve ayrı Operatör Identity ile devam etmektir. Varsayılan `Pooling=false` korunur. Havuz seçenekleri benchmark'a özeldir. Shared Database + RLS dönüşümü, Redis, PgBouncer ve ek altyapı kapsam dışıdır.

VPS staging ertelendi. 100 tenant gerçek altyapı kapasite kabulü MT06 sonrasında ve production pilotundan önce yapılır. Production kapasite onayı başarılı staging kabulüne bağlıdır. Herhangi bir üretim havuzu etkinleştirilmeden önce tam negatif güvenlik matrisi, credential rotasyonu, session reset, eski havuzların temizliği ve toplam fiziksel bağlantı bütçesi doğrulanır.

Açık konular production key ring ve restore politikası, gerçek ingress/TLS ve egress kabulü, 17 → 18 prova gereksinimi, veri aktarım yetkisi, kapasite ve ölçülen RPO/RTO'dur. [MT00 referansı](../MULTITENANT-BASELINE.md) · [Durum ve açık teknik borçlar](../STATUS.md)
