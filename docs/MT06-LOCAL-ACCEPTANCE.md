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
| TB05 olağan backend ve opt-in | MT06 sonuçları ve gerekli opt-in kabulü tamamlandığında kapanır |
| TB06 gerçek CI | Güncel PR commit'ine ait `CI / verify` sonucuyla doğrulanır |

Test koşuları farklı kapsamları ölçer. Sayılar koşular arasında toplanmaz. MT05C kalıcı fixture yazımı ve olay sonrası kabul edilen baseline [STATUS](STATUS.md) içinde korunur.

## Açık güvenlik ve operasyon kararları

`TenantIdentitySession.Matches` doğrulanmış TenantId ve tarayıcı selector değerini ticket'a bağlar. Logout akışındaki `SignOutAsync` tarayıcı cookie'sini kapatır. Code review'da her sunucu oturumuna ait kalıcı iptal kaydı bulunmadı. Kopyalanmış ticket/selector için sunucu tarafı iptal güvencesi, eşzamanlı giriş ve gecikmiş gerçek `Set-Cookie` staging öncesi kapı olarak açık. Aynı origin üzerindeki tenant path'leri ortak script güven sınırındadır. CSP, host-only cookie, antiforgery ve no-store bu sınırda katmanlı koruma sağlar.

Genel 600/dakika, IP 120/dakika, 8 genel ve 4 tenant admission slotu, 128 tenant kaynak kaydı ve `Pooling=false` korunur. Admission slotları fiziksel bağlantı sayısının kesin üst sınırı olarak kullanılamaz. 100 tenant staging kapasitesi, production pooling, TLS/proxy güveni, dış ağ çıkışı, Meta/SMTP kabulü, MT09 mali erişimi, çok adımlı migration, offsite backup/restore, taşınabilir key ring ve RPO/RTO ayrı kabul kapsamındadır.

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
