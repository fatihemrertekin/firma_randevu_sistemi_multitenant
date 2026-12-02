# MT06 — Kapsamlı yerel sistem kabulü

Başlangıç commit'i `2f20e2223c1e9a025f7b27454507bee78e560e07`, tree `4e6b9cb0741abfa04cc38d7c79604cd84cd77347`. Kaynak repository `main` başlangıç SHA'sı `89ecbd660f7b54dd165b3bae4af55d21525435fc`.

## Test envanteri

| Grup | Sınır |
| --- | --- |
| Vitest, typecheck, lint ve build | Yerel statik web, harici sağlayıcı yok |
| Olağan backend | Tek filtresiz xUnit çağrısı. PostgreSQL gerektiğinde yereldeki MT imajı, koşu etiketi ve geçici loopback portu |
| Explicit DB ve Kestrel/Chrome | MT05A sürücüsünde Routing, Identity, IdentityBrowser, Products, Maintenance, Accounts, Browser, Session, Booking, BookingMaintenance, BookingLedger, BookingGrant, Workers, WorkerSafety ve Integrated. Her çağrı ayrı PostgreSQL container'ı kullanır |
| Legacy SingleTenant | Olağan backend ve ilgili gerçek Chrome opt-in kabulleri, geçici Testcontainers |
| Provisioning ve kurtarma | Integrated'ta MT07. MT08A/MT08B yapılandırma ve manifest testleri çevrimdışı. Önceki gerçek restore ve 42 → 43 kabulü ayrıca izlenir |
| Eski sürücüler | MT07 ve MT08 operasyon sürücülerinin eski çağrıları kalıcı platforma yazabildiğinden MT06 için kullanılmaz. MT04B Identity varsayılan çağrısı geçici fixture'a taşındı |
| Dış servis | Yerel sentetik Meta/SMTP sağlayıcıları. Ağ probunda sadece dinleyen, koşuya ait iç PostgreSQL hedefi |

## Kabul durumu

| Koşul | Sonuç |
| --- | --- |
| Kalıcı başlangıç | Geçti. A/B `Active`, revizyon 93/1. A/B 43, platform 3 migration. 9080/9092 HTTP 200 |
| Tam web, typecheck, lint ve build | Geçti. 36 dosyada 616 test |
| Locked restore ve backend build | Geçti. Release build 0 hata/0 uyarı |
| Solution formatı | Geçti. Başlangıçta biçim hataları bulundu. Mevcut `dotnet format` kapısının işaret ettiği boşluklar düzeltildi |
| CI scope testleri | Geçti. 31 geçti, dört atlandı |
| Compose ve recovery yapılandırma testleri | Geçti. 64 geçti, bir atlandı |
| TB04 sentetik container ağı | Geçti. Aynı dinleyen hedefe iç ağdan erişildi. `--network none` probunda doğrudan IPv4, IPv6 ve DNS adıyla erişim engellendi |
| TB04 Windows Kestrel ve production | Ayrı aşamada doğrulanacak. Ağsız container kanıtının kapsamı yalnız prob container'ıdır |
| TB05 olağan backend | Geçti. Tek filtresiz çağrıda 609 başarılı, 0 başarısız, 0 atlanan, 22 çalıştırılmayan explicit test. Süre 2.620,608 saniye |
| Routing ve Identity opt-in | Geçti. Routing 17, Identity 7 ve gerçek Chrome Identity 1. Her biri ayrı koşu |
| Ürün yönetimi ve bakım | Geçti. Ortak randevu kimliği, Excel/audit, 1280/768/390/320 px Personel menüsü, gerçek profil yazımı ve drain |
| Staff, abonelik ve panel sekmeleri | Geçti. Staff yetki sınırı, eski SecurityStamp, pasif hesap ve borç kısıtı. A/B DB ve şema kesintileri, eski sekmeden çıkış ve gecikmiş ürün yanıtı |
| A/B/C dinamik kurulum ve ürün akışı | Geçti. 4 platform ve her tenant için 43 migration. A/B oturumları açıkken MT07 C'yi aynı Kestrel sürecine ekledi. C Owner MFA, çalışma saatleri, hizmet, personel ataması, Chrome rezervasyonu ve yalnız C panelinde görünme doğrulandı |
| Gerçek Chrome rezervasyon | Geçti. 1280/768/390/320 px. CSRF, origin, erişim token'ı, kota, çakışma, iptal ve geri/ileri. Bakımda başlamış yazım, kuyruktaki eski rota 503 ve yeni rota 404 |
| Ortak IP yükü | Geçti. 2,667 saniyede 132 istek. 72 HTTP 200, 60 HTTP 429. Tenant başına 24 başarı ve 20 limit. Tüm örneklerin p50/p95/p99 değerleri 237,8/318,9/320,9 ms |
| Fiziksel PostgreSQL bağlantıları | Örneklenen tepe 16. Platform routing tepe 8, tenant runtime tepe 8. Sonuç yalnız bu kısa yük denemesine ait |
| Legacy SingleTenant Chrome | Geçti. Gerçek `/randevu` akışından oluşturulan rezervasyon Owner panelinde göründü. Tek opt-in test, 1280/768/390/320 px, mesajlaşma kapalı |
| Rezervasyon borcu ve AccessGrant | Geçti. Dar mali rol, `70703`, idempotent iptal ve Owner/Staff ayrımı. AccessGrant PostgreSQL opt-in 1 geçti |
| Workers ve WorkerSafety | Geçti. İki ayrı opt-in koşuda birer test. Workers koşusunda dört olağan test seçilmedi. Otomatik expiry, imzalı çok tenant consent/webhook, 24/2 saat, opt-out, Owner reset, bakım ve acknowledgement sınandı |
| Önceki gerçek restore ve 42 → 43 migration | Önceki kanıt korundu. Güncel bakım/drain senaryoları izole ortamda yeniden geçti. Genel veya çok adımlı migration ayrı aşamada doğrulanacak |
| Kalıcı kaynaklar ve readiness | Geçti. Aynı container, network, volume, DB, rol ve dosya parmak izleri. 9080/9092 HTTP 200, kalıcı platform üç migration. Koşuya ait container, ağ, volume ve çalışma dizini kalmadı |
| TB06 gerçek CI | İlk PR head `0f21031` üzerinde `CI / verify` geçti. Güncel head'in kapanış kanıtı PR kontrollerinde. [İlk CI koşusu](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/46696466707) · [PR #12 kontrolleri](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/12/checks) |

Test koşuları farklı kapsamları ölçer. Sayılar koşular arasında toplanmaz. MT05C kalıcı fixture yazımı ve olay sonrası kabul edilen baseline [STATUS](STATUS.md) içinde korunur.

İlk bütünleşik deneme, Release çıktısının farklı kaynak SHA taşıdığını saptayan MT07 denetiminde durdu. Mevcut commit için yeniden build yapıldı. C'yi başlatan Node alt sürecindeki Windows konsol kodlaması, Türkçe karakter içeren Compose yolu karşılaştırmasını bozuyordu. UTF-8 açıkça ayarlandı. C için doğrudan tenant giriş yolu kullanıldı. Ortak giriş yolu A'da doğrulandı. C ortak girişte HTTP 202 verdiğinde MFA ekranı zaman aşımına uğradı. Bu davranışın nedeni ayrıca doğrulanacak. Her denemede koşuya ait geçici kaynaklar temizlendi.

TB01–TB03 kapalı. TB05, tek tam olağan koşu ve ilgili ayrı opt-in kabulleriyle kapalı. Legacy Chrome için koşullu çağrı ayrıca geçti. Üç benchmark explicit testi ve birebir MT08B HTTP migration fixture koşusu yeniden çalıştırılmadı. WorkerSafety, bakım sonrası yeni gönderim engelini, başlamış gönderimin drain'ini, kayıp PostgreSQL acknowledgement'ını, `Unknown` olarak uzlaştırmayı ve slotların yeniden kullanılmasını doğruladı. Workers, `Uncertain` Owner tesliminin otomatik yeniden gönderilmediğini doğruladı.

## Kalıcı kaynak parmak izleri

Kimlik, satır ve sequence parmak izleri salt okunur PostgreSQL oturumlarından alındı. Tabloda önce ve sonra eşleşen SHA-256 özetlerinin ilk 16 hanesi yer alır.

| Kapsam | Önce ve sonra |
| --- | --- |
| `firma_randevu_mt` | `732c2ce13d114bdb` |
| `firma_randevu_mt_platform` | `3280df9671c75dae` |
| `firma_randevu_mt_operator` | `68a209942a382beb` |
| `firma_randevu_mt_tenant_a` | `f5a1e38e4b04af2d` |
| `firma_randevu_mt_tenant_b` | `8d5ae48c0584c161` |
| Rota envanteri ve Version/revision | `ee000bfb3d0f1292` |
| Kalıcı routing profilinin SHA kaydı | `1d90267a295d2118` |
| Yerel tenant key ring dosya envanteri | `0df9843b12f6ead2` |

## Açık güvenlik ve operasyon kararları

`TenantIdentitySession.Matches` doğrulanmış TenantId ve tarayıcı selector değerini ticket'a bağlar. Logout akışındaki `SignOutAsync` tarayıcı cookie'sini kapatır. Code review'da her sunucu oturumuna ait kalıcı iptal kaydı bulunmadı. Kopyalanmış ticket/selector için sunucu tarafı iptal güvencesi, eşzamanlı giriş ve gecikmiş gerçek `Set-Cookie` staging öncesi kapı olarak açık. Aynı origin üzerindeki tenant path'leri ortak script güven sınırındadır. CSP, host-only cookie, antiforgery ve no-store bu sınırda katmanlı koruma sağlar.

Genel 600/dakika, IP 120/dakika, 8 genel ve 4 tenant admission slotu, 128 tenant kaynak kaydı ve `Pooling=false` korunur. Admission slotları fiziksel bağlantı sayısının kesin üst sınırı olarak kullanılamaz. 100 tenant staging kapasitesi, production pooling, TLS/proxy güveni, dış ağ çıkışı, Meta/SMTP kabulü, MT09 mali erişimi, çok adımlı migration, offsite backup/restore, taşınabilir key ring ve RPO/RTO ayrı kabul kapsamındadır.

A/B/C ürün akışında worker açıktı. WABA, sentetik gönderim ve e-posta kesinti sınırları ayrı A/B Workers koşularında doğrulandı. Tüm bu işlemleri ve bakım/restore'u üç işletmeli tek koşuda birleştiren uçtan uca kanıt açık. Worker açık/kapalı karşılaştırması, batch ve slot bekleme dağılımı, CPU/RAM ve uzun süreli yoğun tenant etkisi bu ölçümde alınmadı. Tam restart/Generation, yeni reset grant'i ve consent yarışı için genişletilmiş tenant matrisi açık. Başka tenant'ın cookie'si, değişen SecurityStamp, pasif hesap ve eski sekmeden çıkış sınandı. Kopyalanmış oturumun logout sonrası sunucu tarafında iptali, eşzamanlı login ve gerçek gecikmiş `Set-Cookie` ayrı staging kapılarıdır. Eşzamanlı isteklerde görülen 429 ve ortak giriş MFA zaman aşımı staging öncesi izlenmelidir.

## Tekrar komutları

```powershell
dotnet restore FirmaRandevu.slnx --locked-mode
npm.cmd --prefix src/Web run build
dotnet build FirmaRandevu.slnx -c Release --no-restore -m:1
dotnet format FirmaRandevu.slnx --verify-no-changes --no-restore
pwsh -NoProfile -File tests/Server.Tests/Invoke-MtBackendTests.ps1 -Configuration Release
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Integrated
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt04bIdentityTests.ps1
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt04bIdentityTests.ps1 -Browser
pwsh -NoProfile -File tests/Server.Tests/Support/Invoke-Mt06NetworkProbe.ps1
python -m unittest discover -s .github/scripts -p 'test_*.py'
python -m unittest discover -s tests/Deployment -p 'test_*.py'
```

Legacy tarayıcı kabulünü yalnız geçici PostgreSQL'de çalıştırmak ve önceki ekran görüntülerini korumak için yeni bir PowerShell oturumunda aşağıdaki çağrıyı kullanın.

```powershell
$env:WHATSAPP_BROWSER_ACCEPTANCE='1'
$env:FIRMA_MT06_NO_SCREENSHOTS='1'
& ./tests/Server.Tests/Invoke-MtBackendTests.ps1 -Configuration Release -TestArguments @('-noColor','-class','Server.Tests.SmsFreeBookingBrowserTests')
```

## MT06-B tamamlayıcı kabul

Başlangıç PR head `874ea5a1e9d62cc95542feb60484ca0016553cb2`, tree `60b8e6f38b453134250f1f4631a421231be1db6e`. Önceki tam backend ve web koşuları ile TB01–TB03, TB05 ve TB06 kapanışı kabul edildi. Hedef ve kaynak `main` başlangıç SHA'larında kaldı.

### Ortak giriş ve MFA

Gerçek Chrome izlemesinde C parola isteği HTTP 202 döndürdü. Selector ve C kapsamlı challenge cookie'sinin adları doğrulandı. Sonraki tenant giriş dokümanı HTTP 429 ve `Retry-After: 60` verdi. `/auth/me` ve MFA durum çağrıları bu hata sayfasında başlamadı. A ve B aynı akışta başarılıydı. Kök neden aynı IP'nin 120/dakika kotasının doğru tenant'a yönlendirmeden hemen sonra tükenmesiydi.

Yalnız tenant giriş sayfasının GET yanıtı okunabilir 429 verir ve sunucunun `Retry-After` süresi sonunda bir kez aynı sayfaya döner. Parola isteği tekrar edilmez. Retry yanıtı `no-store`, aynı-origin ve statik rota kapsamındadır. Genel/IP kotaları ve tenant güvenlik kontrolleri korunur. Chrome kabulünde C gerçek 429'dan `200` sayfaya geçti. `/auth/me` 401, MFA status 200 ve MFA doğrulama 204 izlendi. A/B/C ortak girişten doğru panellere ulaştı. Mevcut A/B oturumları korundu. Yönetim endpoint testleri 12 geçti.

### Oturum ve worker sınırları

Kod incelemesinde selector eşleşmesi, tenant'a özgü anahtar ve `SecurityStamp` doğrulaması korundu. Logout kendi cookie'lerini siler. Aynı tarayıcı ailesi için kalıcı iptal/sürüm otoritesi yok. Kopyalanmış oturum veya gerçek gecikmiş cookie için dinamik kabul yapılmadı. Kalıcı session önerisi ve 44. migration etkileri [ADR-019](adr/019-multitenant-platform-database.md#mt06-b-sunucu-oturumu-tasarımı) içinde. Staging için iptal, paralel giriş ve yazım yarışları açık.

`WorkerSafety` geçici PostgreSQL'de geçti. Kayıp acknowledgement sonrası eski host kapandı. Aynı fixture üzerindeki yeni hosted worker lease süresi dolduğunda işi `Unknown` yaptı ve ikinci gönderim olmadı. Claim sonrası consent iptali, eski `Generation` ve claim'den sonra gönderim öncesi cancellation sıfır gönderimle sonuçlandı. Claim öncesi iptalde `Pending` kayıt korundu. `Workers` koşusunda sentetik e-posta taşıyıcısında bekleyen eski işin sonucu yeni Owner reset grant'ini değiştirmedi. Yeni grant ayrı mesaj kimliğiyle teslim edildi. Restart deneyi aynı test sürecinde ASP.NET host değişimidir. İşletim sistemi süreç kesintisi ve gerçek sağlayıcı teslimi açık.

Eski MT07 ve MT08 kabul komutları kalıcı ayarı okumadan durur. Geçici ortamı doğrulayan güncel `Integrated` ve `WorkerSafety` sürücüleri kullanılabilir. Başarılı eski kanıtlar korunur. Gerçek MT07/MT08 yönetim komutları değişmedi.

### Ağ izolasyonu ve TB04

Gerçek Linux Kestrel `SingleTenant` modunda, yalnız koşuya ait iç Docker ağına bağlı olarak başladı. Aynı iç ağdaki 43 migration'lı PostgreSQL ile readiness 200 döndü. Başka iç ağdaki aynı sentetik hedefe pozitif IPv4, IPv6 ve DNS kontrolü geçti. Ağsız container ve Kestrel'in kendi ağ ad alanı bu hedefe erişemedi. Kestrel container'ında proxy devre dışı bırakılarak aynı hedefe doğrudan TCP denendi ve kurulan bağlantı sayısı sıfırdı. İç ağın host port yayını doğrulanamadı. Bu yapıdaki host tarayıcısı, Windows Kestrel çıkışı ve production egress kabulü açık.

Staging için izinli veritabanı/DNS hedeflerini, tarayıcı üzerinden ingress'i ve aynı uygulama ağ ad alanında varsayılan dış TCP/DNS reddini doğrulayan ayrı kanıt gerekiyor. Gerçek sağlayıcı rotaları bu kabulün ardından ayrı onayla açılır.

### Tek Kestrel sürecinde ürün kabulü

Gerçek Chrome koşusunda sonradan eklenen C'de hizmet, personel, eşleştirme ve çalışma saatleri kaydedildi. Müşteri rezervasyonu `Pending` oldu ve Owner onayıyla `Confirmed` durumuna geçti. Ayrı bir rezervasyonu hosted worker kapattı ve tek `Expired` audit kaydı yazdı. A ve B C'nin randevusuna erişemedi. C için sentetik Owner reset e-postasının DB teslim kaydı ve kota adedi doğrulandı. C bakım ve drain sırasında A/B panel HTTP 200 döndü ve ikisinin Owner reset işi de teslim edildi. C güncel revision ile açıldı. Yalnız C'nin geçmiş borç kaydı C profil yazımını `subscription_read_only` ile reddetti. A ve B'nin mali tablolarına kayıt eklenmedi.

WhatsApp consent, imzalı sentetik webhook ve 24/2 saat hatırlatma kanıtı aynı branch'teki iki tenant'lı `Workers` koşusunda geçti. Üç tenant'ı ve WhatsApp'ı tek Chrome/Kestrel koşusunda birleştiren kabul açık. Sentetik WABA eşleştirmesi uygulama başlangıcında yüklenir. Geçici C'nin kimliği süreç başladıktan sonra provisioning ile oluşur. Bu kabul için mevcut çalışma zamanı eşleştirme sözleşmesi değiştirilmedi.

### Ortak IP trafiği ve kaynaklar

Taze kota penceresinde her modda 27 normal ve 60 yoğun istek kullanıldı. Normal dağılım `9/9/9`, yoğun dağılım `48/6/6` idi. Her iki koşuda 87 HTTP 200 ve sıfır HTTP 429 veya diğer hata elde edildi. Satırlardaki gecikmeler A, B ve C sırasındadır. Her üçlü milisaniye cinsinden p50/p95/p99 değerini verir.

| Worker | Normal A, B, C | Yoğun A, B, C | Süre | Kestrel CPU ve çalışma kümesi |
| --- | --- | --- | --- | --- |
| Açık | 82,7/99,6/99,6 · 82,0/98,7/98,7 · 82,0/99,2/99,2 | 143,6/230,4/237,6 · 235,6/254,4/254,4 · 236,8/253,0/253,0 | 14,320 sn | 3.859 ms · 221 → 223 MiB |
| Kapalı | 82,3/108,8/108,8 · 81,5/107,6/107,6 · 81,8/106,5/106,5 | 149,4/247,2/265,9 · 222,7/266,3/266,3 · 239,1/273,4/273,4 | 14,388 sn | 3.500 ms · 198 → 223 MiB |

Örneklenen PostgreSQL tepe bağlantıları toplam/routing/runtime olarak worker açık `10/5/6`, kapalı `11/8/6` idi. Sütunlar bağımsız tepe değerleridir. Yoğun A trafiğinde B/C p95 aynı koşunun normaline göre yaklaşık 2,5 kat arttı. `Integrated` içindeki taze olmayan burst'te 132 istek 0,342 saniyede tamamlandı. 9 HTTP 200 ve 123 HTTP 429, tüm örneklerde 236,6 ms p95 ölçüldü. Bu burst kurulum ve ürün adımlarının IP kotasını taşır. Bu pencereler kapasite ve CPU sınırı kabulü vermez. Slot bekleme ve worker batch sürelerinin dağılımları ölçülmedi. Paylaşılan slot ve iptal sonrası slot temizliği `WorkerSafety` içinde doğrulandı.

```powershell
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario WorkerSafety
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Workers
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Integrated -CompareTraffic
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Integrated -CompareTraffic -WorkersDisabled
pwsh -NoProfile -File tests/Server.Tests/Support/Invoke-Mt06NetworkProbe.ps1 -Application
```

### Regresyon ve teslim

Release build ve format kontrolü başarılı. Yönetim kapsamı ve yeni 429 regresyonunda 12 sunucu testi geçti. Geçici PostgreSQL'de `WorkerSafety` ve `Workers` explicit testlerinin her biri bir başarı verdi. Deployment Python kontrolleri 64 başarı ve bir atlama, CI kapsam kontrolleri 31 başarı ve dört atlama verdi. Eski PowerShell kabulünün altı giriş biçimi kalıcı hedefi çözümlemeden reddedildi. Eski slot kuyruğu sürücüsünün dinamik tekrarı yeni geçici adaptöre kadar açık. Önceki filtresiz backend ve tam web başarıları kendi commit'lerinin kabulünü korur. Yeni PR head için 55 sunucu sınıfı, 27 web dosyası ve Compose kapısı korunur. [PR #12 ve head CI](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/pull/12/checks)

Kalıcı beş PostgreSQL DB, tablolar ve sıra değerleri, migration geçmişi, rol ve ACL özetleri, routing profili ve key ring parmak izleri öncesiyle eşleşti. A/B revision 93/1, tenant migration zinciri 43 ve kalıcı platform zinciri üç kaldı. MT Docker container, imaj, ağ ve volume kimlikleri eşleşti. Koşu etiketli geçici container, ağ, volume ve çalışma dizini kalmadı. Kalıcı `9080` ve `9092` readiness HTTP 200.

## MT06-C sunucu oturumu ve 44. migration

Başlangıç commit `c9e11c3e75a5a28bfc30626c1e24d0875a2f0021`, tree `2d76eb6d1283ad3af26cf6f2f31b5a3619745a79`. MT06 ve MT06-B sonuçları kendi head'lerinde geçerlidir. Önceki tenant çerezi doğrulaması imza, tenant, selector ve SecurityStamp kontrolleriyle sınırlıydı. Çıkış, ilgili oturum için kalıcı bir iptal kaydı yazmıyordu. Eski sürüm davranışı kaynak üzerinden incelendi. [Oturum ve geçiş sözleşmesi](adr/019-multitenant-platform-database.md#mt06-c-oturum-otoritesi-ve-şema-geçişi)

Yerel geçici şema `20261201203123_TenantServerSessions` ile 44 migration kullanır. Yeni uygulamada her geçerli ticket için aynı doğrulanmış tenant bağlantısında bir oturum sorgusu çalışır. Yetkili yazımlar ayrıca aile kilidi edinir. Başlangıç veya restore sonrası eksik satır erişimi reddeder. İptal, kaynak business ve finansal satırları değiştirmez. SingleTenant oturum kodu ayrı kalır. Production ve staging kabulü bu çalışma kapsamında açılmaz.

`Integrated` 44 migration üzerinde gerçek Chrome ile A/B/C ortak girişini ve dinamik C akışını doğruladı. `SessionAuthority` aynı ailede yeniden giriş ve tek challenge tüketimini, ayrı cihazı, süre sonunu ve başlayan profil yazımı ile logout sırasını doğruladı. İlk tam backend koşusundaki dört eski şema beklentisi yeni tabloyla uyumlu hale getirildi. Tam web koşusunda 616 test geçti.

`Migration`, PostgreSQL 18.6 üzerinde Git incelemesine bağlı SQL'i kullandı. 44 sürümlü runtime 43 şemayı 503 ile reddetti. Bakımda yeni bağlantı kapısı ve drain doğrulandı. Şifreli tenant dump'ı ağsız hedefe restore edildi. Prova ile kaynak üzerinde uygulanan migration sonrası şema ve mevcut satırların parmak izleri eşleşti. `Finalized` öncesi ürün rotası kapalı kaldı. Sonrasında Owner MFA, beş randevu ve mali dönem korundu. Ayrı 44 şema restore kontrolünde iki oturum/challenge satırı temizlendi. Bu koşu MT08A/MT08B'nin ortak SQL ve restore doğrulayıcılarını kullanır. Tam üç veritabanlı paket ve 43 → 44 `Resume` kesinti matrisi için yeni çalışma kanıtı açıktır.

`WorkersThree` ile önceden kurulmuş üç tenant tek loopback Kestrel sürecinde doğrulandı. Ayrı WABA/PhoneId ve tenant anahtarları, HMAC webhook, consent, 24/2 saat hatırlatma ve Owner reset teslimi sınandı. Dinamik C keşfi `Integrated` koşusuna aittir. Gerçek sağlayıcı, staging ağ çıkışı ve TB04'ün Windows kısmı açık kalır.

### MT06-C son CLI kabulü

Başlangıç head'i `5acf6dcbe7b7aea45fc93763a4aa322b24b30b6c`, tree `0358ca73bbb005a1cf42464c7e0bbaa13ced1f05`. Bu head'in önceki 610 backend ve 616 web başarısı, 22 çalıştırılmayan opt-in test, normal Chrome oturum/MFA ve gerçek Kestrel restart kanıtı korunur. Başarılı gruplar bu ek kabul için yeniden çalıştırılmadı. [Başlangıç CI](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/46750896980)

`MigrationCli`, mevcut PowerShell girişlerini ve Python operasyonlarını Windows'ta doğrulanmış koşu dizinindeki çalışma kopyalarından çalıştırır. Fiziksel kapasite, container etiketi ve tam kimliği, loopback PostgreSQL, platform ve tenant marker'ı, runtime/migrator rolleri ve ayrı Operatör Identity cluster'ı denetlenir. Kalıcı giriş noktalarının Compose ve dizin korumaları yürürlüktedir. Kesinti denetimi yalnız bu çalışma kopyasında bulunur.

- MT08A `NewKey`, `Backup`, `Verify` ve `Restore` ile tenant, platform ve Operatör Identity için gerçek şifreli paket oluşturuldu. 44 şemalı izole restore hedefinde üç DB'nin kaynak parmak izleri doğrulandı. Key ring sürekliliği doğrulandıktan sonra karantinada bağlantı kapatıldı. Tenant restore'unda iki oturum/challenge kaydı temizlendi. Diğer tenant satırları, Identity, şema ve mali veriler korundu.
- MT08B `Plan`, `Prepare`, `Prove`, normal `Apply`, `Status` ve `Finalize` tamamlandı. Yanlış işlem kimliği ve farklı yedek anahtarı reddedildi. İki ayrı kesinti provasında kaynak 43 şeması önceki işlem tamamlandıktan sonra yalnız geçici B'de yeniden hazırlandı. Commit öncesi doğrulanmış PostgreSQL backend'i kesilince kaynak 43 zincirinde ve bakımda kaldı. Aynı `OperationId` ile `Resume` 44'ü uyguladı. Commit sonrasında kontrollü süreç çıkışı sonucu kaybettirdi. `Resume` mevcut 44 zincirini ve bağlı yedeği doğruladı ve DDL uygulamadı. `Finalized` öncesi ürün çağrısı 503 verdi. Sonrasında B Owner MFA ve ürün erişimi geçti, randevu ve mali kayıtlar korundu.
- Replay, gerçek gecikmiş `Set-Cookie` ve restore hedefinde eski tarayıcı kanıtıyla dinamik HTTP kabulü açık. Key ring doğrulaması ve tablo temizliği karantina içinde yürütüldü. Aynı-origin XSS, gerçek TLS/proxy ve TB04'ün Windows/host tarayıcısı/production ağ sınırları açık. Slot bekleme ve worker batch süreleri MT11 kapsamına kaydedildi. TB01–TB03, TB05 ve TB06 kapanışları korunur.

Tekrar için checkout ile eşleşen Release derlemesi, mevcut MT PostgreSQL ve Operatör imajları, yerel Chrome ve README hazırlığı gerekir. Depo kökünden `pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario MigrationCli` çalıştırın. [Yerel hazırlık](../README.md#mt-yerel-kurulum-windows-powershell-7-ve-docker-desktop-linux)

## MT06 koşullu yerel PoC kabulü

Kullanıcı, `e565bbace5e0e6d5fcfa2258ce1b890c26745185` commit'ini izole ve sentetik yerel PoC kapsamında kabul etti. Kabul edilen sonuçlar arasında A/B/C ürün ve worker izolasyonu, sunucu oturumu, 44. tenant migration, üç DB şifreli yedek ve 43 → 44 CLI kesinti kabulü bulunur. Önceki 610 backend ve 616 web sonucu kendi test edilmiş commit'inin kanıtıdır. [Onaylanan commit'in CI koşusu](https://github.com/fatihemrertekin/firma_randevu_sistemi_multitenant/actions/runs/46867677260)

Staging güvenlik kabulü için aşağıdaki üç dinamik test zorunludur. Her biri açık ve çalıştırılmamış durumdadır. Yetkili bir test ortamında yalnız sentetik verilerle üçünün de sonucu doğrulanana kadar gerçek kullanıcı erişimi kapalı kalır. Kaynak incelemesi ve karantinadaki oturum tablosu temizliği ayrı kanıtlardır.

- Kopyalanmış eski oturum kanıtının dinamik replay kabulü.
- Gerçek gecikmiş `Set-Cookie` tarayıcı kabulü.
- Restore sonrası eski oturumun HTTP üzerinden reddi.

TB01–TB03, TB05 ve TB06 kapalı. TB04, doğrulanmış Linux Kestrel kapsamıyla kısmi kabulde. Windows Kestrel ve production ağ izolasyonu, aynı-origin XSS sınırı, gerçek TLS/proxy, 100 tenant staging kapasitesi, worker slot bekleme ve batch süreleri, yoğun tenant etkisi, production pooling, gerçek Meta ve SMTP, MT09 merkezi Operatör ve mali erişim, çok adımlı migration, offsite yedek ve production restore, taşınabilir key ring ve credential kurtarma açık. Staging ve sonraki aşamalar ayrı onay gerektirir.
