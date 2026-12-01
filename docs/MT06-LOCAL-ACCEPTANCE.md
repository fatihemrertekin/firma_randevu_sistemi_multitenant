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
