# Firma Randevu Multi-Tenant

Bu depo bağımsız MT geliştirme ortamıdır. GitHub Actions, MT06 kararıyla CI doğrulaması için açıktır. GHCR yayını, gerçek dış sağlayıcılar ve production dağıtımı ayrı onaya bağlıdır. [MT00 başlangıç referansı](docs/MULTITENANT-BASELINE.md)

## Linux staging hazırlığı

STG01, Windows MT ortamından ayrı Linux Staging modunu, TLS ve proxy sınırını ve izole yerel provayı kapsar. Ayrı Linux yönetim girişinin provisioning, backup/restore ve migration komutları [STG01 operasyon bölümünde](docs/plans/STG01.md#linux-operasyon-kapıları) yer alır. Mevcut VPS'te tanıtım sitesini koruyan plan, ayrı açık onaydan sonra [salt okunur envanterle](docs/plans/STG01.md#ayrı-onaydan-sonra-salt-okunur-envanter) başlar.

## İlk uzak production pilot hazırlığı

Güncel multi-tenant pilot hedefi 1–3 işletmedir. MT12-A, ayrı [multi-tenant production Compose](deploy/compose.mt-production.yaml) ve doğrulanmış Linux çalışma profilini tanımlar. Ağ, sır ve geçiş sözleşmesi ile ilk müşteri öncesi kapılar [MT12-A planında](docs/plans/MT12.md#mt12-a--production-çalışma-profili). Aşağıdaki Compose ve release rehberi single-tenant akışını belgeler.

Ubuntu 24.04 / AMD64 / Coolify için ayrı [production Compose](deploy/compose.production.yaml), [gizli değer içermeyen değişken şablonu](deploy/.env.production.example) ve [adım adım Linux kurulum rehberi](docs/OPERATIONS.md#6-ilk-production-pilot-kurulum-rehberi) vardır. Yalnız sentetik firma, dış gönderimler kapalı; bu dosyaların bulunması uzak deployment kabulü değildir. Yerel Compose ve mevcut hesap/volume/sırlar kullanılmaz. Kontrol: `python -m unittest discover -s tests/Deployment -p test_production.py` (Docker Compose CLI yeterli, motor gerekmez). Canlıya çıkışın açık kapıları [P06 planındadır](docs/plans/P06.md#p06-08--ilk-production-pilot-hazırlığı--04112026).

GitHub Actions yalnız CI doğrulaması yapar; imaj yayınlama otomasyonu yoktur. Coolify production hazırlığı, VPS dışında üretilmiş imajın digest ile kullanılması ve kontrollü migration adımları [operasyon rehberindedir](docs/OPERATIONS.md#63-uzak-işlem-öncesi-imaj-ve-migration-paketi).

## CI çalışma düzeni

Geliştirme dalına `push` CI başlatmaz; main hedefli PR ve main'e birleşme kontrol edilir. PR'ın eski çalışması yeni sürüm gelince iptal edilir; main çalışmaları iptal edilmez. `CI / verify` kontrolü korunur. PR ve main'de yalnız işle ilgili testler çalışır; otomatik tam test çalışması yoktur. Belge/CI yardımcı değişikliklerinde yalnız yardımcı regresyonları, diff ve yerel belge bağlantıları doğrulanır.

Bağlantı kontrolü, Git dışında tutulan `.impeccable/mocks/` tasarım referanslarını sayısıyla ayrıca raporlar; bu yerel dosyalar CI veya görsel kabul kanıtı sayılmaz. Diğer eksik dosya/başlık bağlantıları kontrolü durdurur.

Ürün değişikliğinde [.github/test-plan.json](.github/test-plan.json) aynı PR'da güncellenir: `files` değişen ürün dosyalarının tam listesi; `reason` etkilenen çağıranlar ve seçimin gerekçesi; `web` Web klasörüne göre mevcut test dosyaları; `server` tam sunucu test sınıf adları; `compose` dağıtım kabulü gerekip gerekmediğidir. Örnek seçimler: `src/features/services/Services.test.tsx`, `Server.Tests.WhatsAppReminderTests`. CI dosya listesini gerçek diff ile eşleştirir; eksik/eski plan, geçersiz test veya belirlenemeyen kapsamda durur. Değişen test dosyaları seçime dahil edilmelidir. Ortak DB, kimlik, başlangıç veya bağımlılık değişikliğinde etkilenen daha geniş grup gerekçesiyle açıkça listelenir; `*` kabul edilmez. Test kapsamının yeterliliği kod incelemesinde değerlendirilir.

Yerel CI yardımcı kontrolleri: `python -m unittest discover -s .github/scripts -p "test_*.py"` ve PowerShell 7 ile `pwsh -NoProfile -File .github/scripts/Validate-Documentation.ps1`. Seçili web testi: Web dizininde `npm.cmd test -- src/app/money.test.tsx`; seçili sunucu sınıfı: derleme sonrası kökte `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.HealthEndpointsTests`. Web kontrolü yalnız seçildiyse typecheck/lint/build, sunucu kontrolü yalnız seçildiyse restore/build/format da çalışır. Sunucu HTTP fikstürleri statik sayfaları da kullandığından sunucu testinden önce web çıktısı derlenir; bu işlem web testlerini başlatmaz. Geliştirmede yeni değişiklik/hata yoksa başarılı kontrolleri tekrarlama; CI takibinde özet/hata çıktısını kullan. Yalnız CI/belge değişmiş ve ürün kaynağı eşitse 8080 imajını yeniden üretme; eşitlik/sağlık kanıtını kaydet.

## Misafir rezervasyonu

`/randevu` hizmet → çalışan → saat → iletişim → son kontrol akışıyla SMS veya WhatsApp zorunluluğu olmadan randevu oluşturur. Telefon numarası iletişim bilgisidir; doğrulanmış sayılmaz. İşletme onayı seçimine göre Pending/Confirmed sonucu sunucudan gelir. Müşterinin WhatsApp izni ve işletmenin WhatsApp bağlantısı rezervasyon şartı değildir.

Tarayıcı32 rastgele bayttan `accessSecret` üretir ve yalnız bellekte tutar. `POST /api/public-booking/appointments` gövdesi: `requestKey`, `accessSecret`, `serviceId`, `serviceVersion`, `policyVersion`, `staffMemberId`, `startsAt`, `customerName`, `customerPhone`. Origin/CSRF,4 KiB JSON allowlist, kalıcı telefon/IP/global kota, güncel uygunluk ve PostgreSQL exclusion constraint uygulanır. İlk kabul201, aynı anahtar/içerik/erişim kanıtı200, farklı içerik/çakışma409, kota429'dur. Kayıp yanıtta aynı içerik ve sırla tekrar edilir; yeni talep kendiliğinden gönderilmez.

Erişim kaydı randevuyla atomik oluşur; DB'de yalnız hash tutulur. `/randevu/sonuc/{id}#erisim=<yetki>` yalnız o randevunun sonucunu ve koşullar uygunsa onaylı iptalini açar. Fragment açılışta temizlenir; yetki Bearer olarak bellekte kullanılır. Kaydedilen özgün bağlantı yenileme sonrası yeniden açılmalıdır. Üyelik/telefonla geçmiş araması yoktur. `PublicBooking:AccessEnabled` varsayılan true; false sadece mevcut müşteri erişimini kapatır, rezervasyon veya WhatsApp gönderimini açıp kapatmaz.

API uyumluluk rotasyonu: `POST /api/public-booking/appointments/{id}/access` için `requestKey`, ilk `accessSecret` ve `replaceExisting=true` gerekir; ilk24 saat içinde yenilenebilir. Yeni token eskisini geçersiz kılar; bitiş süresi uzamaz. Güncel bearer GET ve sürümlü/anahtarlı cancel POST sözleşmesi korunur. [Güncel mimari](docs/adr/014-sms-free-booking-consent.md), [P13 ve kabul sonuçları](docs/plans/P13.md). Önceki P04/P05 kayıtları tarihçedir.

Gerçek PostgreSQL + Kestrel + Chrome ile rezervasyondan Owner paneline kabul: önce web/backend build, sonra PowerShell'de `$env:WHATSAPP_BROWSER_ACCEPTANCE='1'`; `dotnet run --project tests/Server.Tests --no-build -- -class Server.Tests.SmsFreeBookingBrowserTests`. Test yalnız yeni sentetik loopback hedefi kullanır, dış ağı reddeder; ana8080'de yazmaz. [Tarayıcı betiği](tests/Web.E2E/p13-booking.cjs) doğrudan fixture olmadan çalıştırılmaz.

Frontend `src/Web/src/features/auth`, `features/business` ve `features/staff` altında mevcut özelliklere göre düzenlenir. `app` oturum API yardımcısını ve yönetim yerleşimini, `components` ortak bileşenleri, `styles` ortak renk/form kurallarını barındırır. Testler ilgili özelliğin yanındadır. Yönetim ekranında işletme bilgileri, hesap ve güvenlik, çalışan erişimleri ayrı bölümlerdir; çalışan hesabında yalnız hesap ve güvenlik görünür.

Giriş, kimlik formları ve ortak yönetim alanının görsel sistemi [DESIGN](DESIGN.md) içinde tutulur. Projeye kurulu [Impeccable](.agents/skills/impeccable/SKILL.md) yeni ekranlarda önce taslak/onay akışını kullanır. Dekoratif salon fotoğrafları yerleşik `image_gen` ile üretilmiştir; gerçek işletme kanıtı değildir. `assets/plates/` altında exact prompt ve onay yan kayıtlarıyla saklanır, Docker derlemesine dahildir. Harici stok fotoğraf lisansı veya yeni görsel paketi eklenmedi. Yerel Unna Bold fontu SIL Open Font License 1.1 ile kullanılır; [lisansı](src/Web/src/assets/fonts/Unna-OFL.txt) imajda `/app/Unna-OFL.txt` olarak da bulunur. Yerel motor, önbellek ve inceleme çıktıları sürümlenmez; Windows başlatıcısı motoru ilk kullanımda doğrulayarak indirir.

## Ekran adresleri

İşletme sahibi günlük randevu ekranı `/yonetim/randevular` adresindedir. `?tarih=2026-10-16&calisan=<UUID>&sayfa=2&boyut=20` filtre/sayfa durumunu taşır; listede telefon yoktur. Ayrıntı `/{UUID}`, yeni kayıt `/yeni`, taşıma `/{UUID}/tasi` alt adreslerindedir. Günlük kayıtlar çalışanlara göre gruplanır; sayfalı bir gün tam yüklenmiş gibi sunulmaz. Elle kayıt, ayrıntı, onay/iptal/tamamlandı/gelmedi ve formdan taşıma mevcut Owner API'lerine bağlıdır. Müşteri rezervasyon sayfası/OTP/SMS veya Staff yönetimi değildir.

Liste API'si `GET /api/appointments/?date=yyyy-MM-dd&staffMemberId=<UUID>&page=1&pageSize=20` kullanır; tarih/çalışan isteğe bağlıdır, tarih verilmezse sunucunun İstanbul günü seçilir. MFA Owner, `no-store`, 1–50 sayfa boyutu, başlangıç/kimlikle sıralama ve gerçek toplam vardır; kişi telefonu ve işlem anahtarı yalnız liste için dışarı verilmez. İlgili PostgreSQL kapısı: `dotnet test --project tests/Server.Tests/Server.Tests.csproj --no-restore --filter-class Server.Tests.AppointmentListTests`; web: `cd src/Web; npm.cmd test -- Appointments.test.tsx appointmentsApi.test.tsx`. [Sentetik gerçek tarayıcı komutu ve önkoşulları](tests/Web.E2E/README.md#günlük-randevu-yönetimi-kabulü), [kabul/teslim sınırı](docs/plans/P04.md).

Yönetim ekranları ayrı adresler kullanır: `/yonetim/isletme`, `/yonetim/isletme/saatler`, `/yonetim/personel`, `/yonetim/hizmetler`, `/yonetim/rezervasyon-ayarlari`, `/yonetim/calisan-erisimleri`, `/yonetim/hesap` ve `/yonetim/degisiklik-kayitlari`. Personel ayrıntısı/görevleri ve hizmet düzenlemesi de doğrudan açılabilir. Geri/ileri, yenileme ve yeni sekme ekranı korur; liste sayfası `?sayfa=2` ile taşınır. Giriş gereken adres, tamamlanmış oturum/MFA sonrasında açılır; yetkiyi mevcut API kontrol eder. Kaydedilmemiş tanım formları gezinmede onay ister, işlem sürerken geçiş engellenir. İşletme profili taslağı yönetim içinde korunur; yenilemede kalıcı olarak saklanmaz.

E-posta doğrulama/sıfırlama bağlantısının kanıtı açılışta adres çubuğundan kaldırılır, yalnız bellekte tutulur ve ekran terk edildiğinde silinir. Tekrar yenilemede e-postadaki bağlantının yeniden açılması gerekir. [Mimari karar](docs/adr/004-url-navigation.md) ve [gerçek API gezinme testi](tests/Web.E2E/README.md) ayrıntıları içerir. React Router ve bağımlılıklarının [lisansları](docs/navigation-licenses.txt) imajda `/app/navigation-licenses.txt` olarak bulunur.

## Mesajlaşma ve müşteri izni

SMS/Netgsm adaptörü, OTP endpoint/worker ve rezervasyon doğrulama zorunluluğu kaldırıldı. Eski tablolar/migration'lar veri bütünlüğü için korunur; çalışma yolunda kullanılmaz. Kimlik/MFA/e-posta kurtarma ayrı ve korunmuştur.

Otomatik hatırlatma yalnız isteğe bağlı WhatsApp'tır. `WhatsApp:Enabled=false`, `WhatsApp:DispatchEnabled=false`; işletme sahibi etkinleştirmeden gönderim yoktur. Kendi Business numarası, uygun resmî Coexistence, onaylı şablon, geçerli ödeme/tarife kanıtı ve maliyet onayı gerekir. SMS veya başka kanal yedeği yoktur. [Kurulum ve manuel kabul](docs/whatsapp-setup.md).

Müşteri sonuç bağlantısıyla süreli izin kodu oluşturur ve kendi WhatsApp hesabından firmanın doğrulanmış numarasına gönderir. Kutucuk veya sohbeti açmak izin kanıtı değildir. Yalnız imzalı webhook'ta telefon, hesap, randevu, nonce, zaman ve bağlantı nesli eşleşince izin kaydedilir. İzin yoksa rezervasyon sürer, otomatik mesaj hazırlanmaz. Owner/MFA randevu ret uçları aynı nesne/sürüm/CSRF kontrolleriyle WhatsApp için çalışır.

İlgili gerçek PostgreSQL sınıfları: `PublicAppointmentTests`, `PublicAppointmentAccessTests`, `PublicBookingQuotaTests`, `WhatsAppConsentProofTests`, `WhatsAppReminderTests`, `SmsRemovalMigrationTests`. Tam komutlar ve emekliye ayrılan SMS senaryoları [P13](docs/plans/P13.md) içindedir.

## Müşteriye açık okuma API'leri

P04-06 yalnız okuma sunar: `GET /api/public-booking/catalog?page=1&pageSize=20`, `GET /api/public-booking/staff?serviceId=<UUID>&page=1&pageSize=20` ve `GET /api/public-booking/availability?serviceId=<UUID>&staffMemberId=<UUID>&date=yyyy-MM-dd`. Oturum gerekmez. Katalog işletmenin adı/telefonu/adresi, ön süre/ufuk/adım ve iptal süresi/onay tercihini içeren politika ile aktif hizmetleri; çalışan listesi yalnız seçili hizmete atanmış aktif personelin kimlik/adını döndürür. Listeler 1–50 sayfa boyutu ve gerçek toplamla sınırlıdır; sayfa aralığı 1–10000, son sayfayı aşan istek son sayfaya çekilir. Fiyat mevcut hizmet API'sindeki gibi iki ondalıklı TRY metnidir.

Uygunluk aynı mesai/mola/izin/tampon/doluluk motorundan hesaplanan UTC `startsAt`, `timeZone`, `serviceVersion`, `policyVersion` taşır. Pasif/silinmiş/atanmamış seçim 404, geçersiz parametre veya İstanbul günü/rezervasyon ufku dışındaki tarih 400, geçerli fakat boş gün 200 ve boş dizidir. Müşteri/randevu bilgisi veya çalışan izin/mola gerekçeleri dönmez. Yanıtlar `no-store`, işlemler 15 saniye timeout; üç uç aynı gerçek IP için toplam 60/dakika ve mevcut 600/dakika uygulama limiti altındadır. Kamu 429 yanıtı ProblemDetails ve gerçek `Retry-After` taşır; istemci `X-Forwarded-For` yazarak limiti değiştiremez.

Kayıt/OTP/iptal ucu veya müşteri ekranı bu adımda yoktur; saat sorgusu randevu oluşturmaz ve saat tutmaz. Owner API'lerinin MFA/yetki sınırı değişmez. Gerçek PostgreSQL regresyonu: `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.PublicBookingTests` (önce `dotnet build FirmaRandevu.slnx --no-restore`). [Kapsam ve teslim kanıtı](docs/plans/P04.md#p04-06--müşteriye-açık-okuma-apileri--16102026).

## Gerekenler

- .NET SDK 10.0.401 (`global.json`)
- Node.js 24 LTS (`.node-version`; CI 24.21.0 kullanır)
- Docker Desktop / Docker Compose

Windows PowerShell'de `npm.ps1` imza politikası nedeniyle engelleniyorsa aşağıdaki gibi `npm.cmd` kullanın. Linux/macOS'ta aynı komutlar `npm` ile çalışır.

## MT yerel kurulum (Windows PowerShell 7 ve Docker Desktop Linux)

Depo kökünde, `desktop-linux` Docker context'i seçiliyken ilk kurulum:

```powershell
./deploy/Initialize-LocalEnv.ps1
docker --context desktop-linux image pull postgres:18.6-trixie
docker --context desktop-linux image tag postgres:18.6-trixie firma-randevu-mt-postgres:18.6-trixie
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Config
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Db
dotnet restore FirmaRandevu.slnx --locked-mode
dotnet build FirmaRandevu.slnx --no-restore
dotnet tool restore
./deploy/Apply-LocalMigration.ps1
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Build
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Up
Invoke-WebRequest http://127.0.0.1:9080/health/ready
./deploy/Bootstrap-LocalOwner.ps1
```

İmajlar mevcutsa yeniden build gerekmez. Owner için `owner@example.test` gibi bir sentetik adres ve size özel yerel parola girin. [Yerel uygulamaya](http://127.0.0.1:9080) girişte ilk kurulum için doğrulayıcı uygulamayı kullanın. Kurtarma kodlarını özel tutun. Sırlar `.local/mt/development.env` dosyasındadır ve Git'e girmez.

| Servis | Adres | Compose projesi |
| --- | --- | --- |
| Uygulama | `http://127.0.0.1:9080` | `firma-randevu-mt-local` |
| PostgreSQL | `127.0.0.1:56432` | `firma-randevu-mt-local` |
| Operatör | `http://127.0.0.1:9092` | `firma-randevu-mt-operator` |
| Auth E2E API | `http://127.0.0.1:9104` | `firma-randevu-mt-auth-v2-test` |

PostgreSQL yönetim bağlantısı `firma_randevu_mt` veritabanına `postgres` rolüyle yapılır. Parola `MT_POSTGRES_PASSWORD` alanındadır. Normal uygulama `app_user` rolünü kullanır. SQL yazmaları için Compose etiketi ve DB işaretçisi doğrulayan MT betiklerini kullanın.

Yerel Compose ağları MT’ye özeldir ve IP masquerade kapalıdır. Windows’a yalnız loopback portları yayımlanır. Uygulama ve operatör HTTP çıkışı kapalı proxy’ye yönlendirilir. Operatör yalnız MT uygulamasının ağını paylaşır ve ayrı kimlik veritabanına sahiptir. `_db_data`, `_auth_keys`, `_identity_data` ve `_operator_keys` kalıcıdır. `Stop` servisleri durdurur, `Down` yalnız MT proje konteyneri ve ağlarını kaldırır. Operatör açıksa önce operatörü durdurun. Kalıcı volume silmeyin.

```powershell
./deploy/Invoke-MtCompose.ps1 -Stack Operator -Operation Down
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Down
```

Testcontainers geçici PostgreSQL portları loopback’e bağlanır. Yerel backend koşuları için derleme sonrası `./tests/Server.Tests/Invoke-MtBackendTests.ps1` kullanın. Komut, test süreci kesilse veya hata döndürse bile yalnız kendi koşu kimliğini taşıyan geçici konteynerleri temizler.

Docker/Compose ortam override'ları, kaynak kurulumun sırları ve harici ağları kullanılamaz. Yerel ağda SMTP ve WhatsApp sağlayıcıları kapalıdır. Auth E2E yerel dosyaya posta yakalar. Doğrudan .NET launch profili çevrimdışı ve geçici loopback portundadır. Canlıya çıkış taslakları yerel kurulum komutu değildir.

### MT04A sentetik yönlendirme kabulü

Legacy yönlendirme kabulü yerel MT PostgreSQL imajını kullanarak koşuya özel Docker ağı, loopback PostgreSQL portu, üç migration'lı platform ve iki geçici tenant oluşturur. Yazma senaryoları Docker sahiplik etiketi ve DB marker'ı ile doğrulanmış fixture ister. Olağan xUnit koşusu yapılandırma ve yanlış hedef testlerini çalıştırır. Gerçek DB testlerine bu sürücüyle açıkça girilir.

```powershell
dotnet build tests/Server.Tests/Server.Tests.csproj -c Release --no-restore -m:1
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Routing
```

Önceki `TenantRoutingTests` kalıcı sentetik A fixture'ına yazmıştı. Rota alanları geri yüklendiğinde `Version` ve `RoutingRevision` ilerledi. Yeni sürücü kalıcı Compose bağlantısını kullanmadan legacy yönlendirme güvenliğini çalıştırır. [Olay ve baseline kaydı](docs/STATUS.md)

### MT04B sentetik kimlik kabulü

Docker Desktop Linux ve mevcut MT PostgreSQL imajıyla PowerShell 7 üzerinden depo kökünden çalıştırın. Tarayıcı kontrolü için kurulu Chrome, Playwright ve güncel web çıktısı gerekir.

```powershell
dotnet build tests/Server.Tests/Server.Tests.csproj -c Release --no-restore -m:1
npm.cmd --prefix src/Web run build
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt04bIdentityTests.ps1
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt04bIdentityTests.ps1 -Browser
```

Koşu, ayrı bir geçici PostgreSQL container'ında iki tenant oluşturur. Yazıdan önce Docker sahipliği, loopback portu, cluster işareti ve DB kimlikleri doğrulanır. Kestrel ve Chrome koşuya ait loopback portunu kullanır. Koşu sonunda geçici container, ağ ve anahtar dizini temizlenir. [Kimlik ve oturum kararı](docs/adr/019-multitenant-platform-database.md#mt04b-kimlik-ve-oturum-kararı)

### MT07 sentetik tenant kurulumu

Depo kökünden Release derlemesini alın. Ayrı bir PowerShell oturumunda `src/Server` dizinine geçin, `DOTNET_ENVIRONMENT` ve `ASPNETCORE_ENVIRONMENT` değerlerini `Development`, `TenantRouting__Mode` değerini `SyntheticIdentity` yapın ve `dotnet bin/Release/net10.0/Server.dll` çalıştırın. Çıktıda gösterilen loopback portunu kullanın.

```powershell
dotnet build src/Server/Server.csproj -c Release --no-restore
./deploy/Initialize-Mt07Tenant.ps1 -EnableVerifiedLocalServer
$operation = [guid]::NewGuid()
$port = Read-Host 'SyntheticIdentity loopback portu'
./deploy/Initialize-Mt07Tenant.ps1 -OperationId $operation `
    -ServerId 3d010824-71b6-4d35-9258-eb166eca4e2a -Slug sentetik-salon `
    -DisplayName 'Sentetik Salon' -OwnerEmail 'owner@example.test' -ApplicationPort $port
```

İlk Owner parolası güvenli istemde alınır. Yarım kurulum aynı işlem kimliği ve girdilerle sürdürülür. Başarılı tekrar mevcut hesabı veya parolasını değiştirmez. Araç doğrulanmış yerel MT hedefi için ayrılmıştır. Credential ve işlem kayıtları `.local/mt/mt07` altında, tenant anahtarı `.local/mt/mt04b/keys/tenants` altındadır. Sırlar ve anahtarlar Git dışındadır.

MT06 ürün kabulü için `pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Integrated` çalıştırın. Eski `Invoke-Mt07ProvisioningTests.ps1` girişleri kalıcı platforma yazabildiği için geçici fixture uyarlanana kadar çalışmayı baştan reddeder. [Yetki, yaşam döngüsü ve MT08 önkoşulları](docs/adr/019-multitenant-platform-database.md#mt07-yerel-provisioning-kararı)

### MT08A yerel şifreli yedek ve izole restore

Depo kökünde PowerShell 7, Python, .NET 10 SDK ve çalışır MT Docker Desktop servisleri gerekir. `$tenantId` yerine MT07'nin verdiği TenantId'yi kullanın.

```powershell
$tool = './deploy/Invoke-Mt08aBackup.ps1'
& $tool -Action Plan -TenantId $tenantId
$key = (& $tool -Action NewKey | ConvertFrom-Json).keyId
$backup = (& $tool -Action Backup -TenantId $tenantId -KeyId $key | ConvertFrom-Json).backupId
& $tool -Action Verify -TenantId $tenantId -KeyId $key -BackupId $backup
& $tool -Action Restore -TenantId $tenantId -KeyId $key -BackupId $backup
& $tool -Action Report -BackupId $backup
```

Şifreli paket `.local/mt/mt08a/packages`, yerel anahtar `keys`, sır içermeyen restore raporu `reports` altındadır. Anahtarı paketten ayrı koruyun. Paket kimlik bilgileri içerir ve erişimi yalnız yerel Windows kullanıcısına açıktır. Önceki sentetik restore kabulü durum belgesinde kayıtlıdır. Eski kabul sürücüsünün `-BackupRestore` modu kapalıdır. [Restore sınırları ve MT08B önkoşulları](docs/adr/019-multitenant-platform-database.md#mt08a-yerel-yedek-ve-restore)

### MT08B yerel tenant migration

MT06-C kontrollü ileri geçişi `20261201203123_TenantServerSessions` ile 43 → 44'tür. İlgili Release derlemesinden sonra yalnız geçici fixture kullanan `pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Migration` çalıştırılabilir. Oturum, profil yazımı ve çıkış sıralaması `-Scenario SessionAuthority` ile sınanır. [MT06-C kabul kapsamı](docs/MT06-LOCAL-ACCEPTANCE.md#mt06-c-sunucu-oturumu-ve-44-migration)

Üç veritabanlı yedek/restore ve migration CLI provası için aynı hazırlıkla `pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario MigrationCli` kullanın. Mevcut MT PostgreSQL ve Operatör imajlarıyla koşu etiketli, geçici kaynaklar oluşturulur. Release derlemesi checkout commit'iyle eşleşmelidir. [Kabul sınırları](docs/MT06-LOCAL-ACCEPTANCE.md#mt06-c-sunucu-oturumu-ve-44-migration)

Doğrulanmış kaynak şemadaki sentetik MT07 tenant, güncel commit'ten alınmış Release derlemesi ve ayrı `SyntheticIdentity` loopback uygulaması gerekir. Her tenant için yeni bir işlem kimliği seçin. Pilot sonrası `-PilotOperationId` ile tamamlanmış pilotu belirtin.

```powershell
$tool = './deploy/Invoke-Mt08bMigration.ps1'
$id = @{ TenantId = $tenantId; OperationId = [guid]::NewGuid() }
$key = (& ./deploy/Invoke-Mt08aBackup.ps1 -Action NewKey | ConvertFrom-Json).keyId
& $tool -Action Plan @id
& $tool -Action Prepare @id
& $tool -Action Prove @id -KeyId $key
& $tool -Action Apply @id -KeyId $key
& $tool -Action Finalize @id -ApplicationPort $port
& $tool -Action Status @id
```

Kesintiden sonra aynı kimlikle `Status` ve ardından `Resume` kullanın. Resume bir sonraki eksik adımı yürütür. Prova ve uygulama için ilk KeyId, erişime açma için hedef loopback portu gerekir. Yedek ve işlem kaydı saklanır. [Bakım ve sürüm sözleşmesi](docs/adr/019-multitenant-platform-database.md#mt08b-yerel-uygulama-sözleşmesi)

### MT05A sentetik yönetim paneli

Yerel yönetim modu Development ve geçici loopback portu kullanır. Ayrı bir PowerShell oturumunda MT07'deki uygulama çalıştırma adımlarını izleyip `TenantRouting__Mode` değerini `SyntheticManagement` seçin. Web çıktısı ve Release derlemesi gerekir. Platformda dördüncü migration uygulanmış izole fixture, güncel Verified ve varsa Finalized kanıtı gerekir. Kalıcı platformu veya MT04A A/B fixture'larını bu amaçla yükseltmeyin.

Ortak giriş `http://panel.firma.test:<port>/giris`. Doğrudan giriş `/isletme/<slug>/giris`, panel `/isletme/<slug>/yonetim`, API `/isletme/<slug>/api/...`. Tarayıcı kabulünde loopback host çözümlemesi kullanılır. Mevcut 9080 legacy ve 9092 Operatör portlarının çalışma biçimi ayrıdır. [Ürün erişim, bakım ve tarayıcı sınırları](docs/adr/019-multitenant-platform-database.md#mt05a-sentetik-yönetim-sözleşmesi) · [Kabul durumu](docs/STATUS.md)

#### MT05A kabulünü yeniden çalıştırma

Windows, PowerShell 7.4+, yerel MT Compose DB, mevcut MT PostgreSQL 18.6 imajı, Chrome, Python ve depoda sabitlenmiş .NET/Node sürümleri gerekir. Bağımlılıklar eksikse `dotnet restore FirmaRandevu.slnx --locked-mode`, `npm.cmd --prefix src/Web ci --ignore-scripts` ve `npm.cmd --prefix tests/Web.E2E ci --ignore-scripts` kullanın. Web çıktısını `npm.cmd --prefix src/Web run build` ile güncelleyin. Aşağıdaki komutları depo kökünden çalıştırın.

```powershell
dotnet build src/Server/Server.csproj -c Release --no-restore -m:1
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Products -CaptureScreenshots
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Maintenance
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Accounts
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Browser
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Session
```

`Products` ortak kimlikli kayıtlar, yazma, Excel/audit ve 1280/768/390/320 px navigasyonu kapsar. `Maintenance` güncel ürün erişim kanıtı ve gerçek profil yazımı sırasında MT08B drain'i sınar. `Accounts` Staff ve abonelik sınırlarını, `Browser` şema kesintisi, gezinme ve gecikmiş yanıtı, `Session` taslak ve eski sekmeden çıkış sınırını kapsar. Grupları sırayla çalıştırın. Sürücü her grupta iki yeni sentetik MT07 tenant'ı ve 4 migration'lı geçici platform kurar. DB tmpfs ve loopback kullanır. Kimlik bilgileri koşuda üretilir ve geçici çalışma alanı temizlenir. İsteğe bağlı sentetik ekran görüntüleri `.local/mt05a-screens-<koşu>` altında kalır. Yerel kabulde güvenli `UseAvailableCapacity` denetimiyle 1 GB çalışma payı aranır. Kalıcı platform, Operatör ve A/B fixture'ına yeni migration veya yazım uygulanmaz.

MT06 için `pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Integrated` aynı süreçte A/B oturumları açıkken C kurulumunu, tenant'a özgü rezervasyonu ve ortak IP yükünü sınar. `pwsh -NoProfile -File tests/Server.Tests/Support/Invoke-Mt06NetworkProbe.ps1` koşuya ait iç ağda dinleyen hedefi ve ağsız container'ın IPv4, IPv6 ve DNS erişim engelini karşılaştırır. Bu prob Windows Kestrel'in çıkışını kapsamaz.

### MT05B sentetik rezervasyon ve abonelik kabulü

Sürücü aynı izole Kestrel sürecinde `SyntheticManagement` ile `TenantRouting__EnablePublicBooking=true` kullanır. Yerel adresler `http://randevu.firma.test:<port>/<slug>`, `/<slug>/sonuc/<id>#erisim=…` ve `http://panel.firma.test:<port>/isletme/<slug>/yonetim/abonelik`. Host çözümlemesi yalnız test Chrome'unda loopback'e yönlendirilir. MT05B grupları kullanılabilir alanı kontrol eder ve 1 GB geçici çalışma payı hesaplar. Disk yüzdesi bilgi amaçlıdır. Kalıcı MT DB'lere dokunmadan aynı MT05A araç önkoşullarıyla çalıştırın.

```powershell
npm.cmd --prefix src/Web run build
dotnet build src/Server/Server.csproj -c Release --no-restore -m:1
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Booking -CaptureScreenshots
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario BookingMaintenance
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario BookingLedger -CaptureScreenshots
```

`Booking` A/B Chrome, müşteri erişim kanıtı, kota ve çakışmayı kapsar. `BookingMaintenance` gerçek public yazım sırasında bakım ve drain sınırını gözler. `BookingLedger` Owner/Staff erişimini, borç ve izinli iptali, dar mali rolü ve 70703 kilidini sınar. Gruplar temiz ve ayrı sentetik fixture kullanır. Koşuda üretilen sırlar geçici çalışma alanında kalır. [MT05B sözleşmesi](docs/adr/019-multitenant-platform-database.md#mt05b-sentetik-rezervasyon-ve-abonelik-sözleşmesi)

### MT05C sentetik worker ve bildirim kabulü

Windows ve yerel Docker Desktop Linux motorunda, depo kökünden Release test assembly'sini ve web paketini hazırlayın. Sürücü mevcut MT PostgreSQL imajını kullanarak yalnız koşuya ait geçici bir platform ve iki MT07 tenant kurar. Çalışan MT uygulamaları ve kalıcı veritabanları bu kurulumun dışında kalır.

```powershell
dotnet build tests/Server.Tests/Server.Tests.csproj -c Release --no-restore -m:1
npm.cmd --prefix src/Web run build
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Workers
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario Workers -CaptureScreenshots
pwsh -NoProfile -File tests/Server.Tests/Invoke-Mt05aAcceptance.ps1 -Scenario WorkerSafety
```

WorkerSafety, açık ve kapalı HostedService yaşam döngüsünü, gönderim öncesi ve uçuşta bakım, sağlayıcı kabulü sonrası kayıp sonucu, ortak slot iptali ve geçici DB kesintilerini sınar. Tarayıcı seçeneği mevcut Playwright ve Chrome kurulumunu kullanır. Sentetik ekran görüntüleri `.local/mt05c-screens-<koşu>` altında kalır. `TenantRouting:EnableWorkers` varsayılan kapalıdır ve yalnız Development, loopback Kestrel, `SyntheticManagement` ve açık public booking ile kullanılabilir. Kabul işçisi ve gönderim sağlayıcıları sürecin içindedir. Normal MT uygulaması ve operatörü mevcut adreslerinden çalışmaya devam eder.

Worker etkinleştirilince yerel MT04A routing profilindeki isteğe bağlı `SyntheticWhatsApp` bölümü benzersiz `TenantId`, slug, WABA, PhoneId, Generation ve sentetik tarife kanıtını sabitler. Kabul sürücüsü sırları rastgele üretir. Webhook doğrulama ve imza sırları gerçek sağlayıcı yapılandırmasından okunmaz. Kimlik postası yalnız `.test` alıcıları için yerel belleğe teslim edilir. [MT05C kararları](docs/adr/019-multitenant-platform-database.md#mt05c-sentetik-worker-ve-bildirim-sözleşmesi)


## Owner MFA kurtarma (yerel, yetkili operatör)

Bu işlem yalnız doğrulayıcı ve bütün kurtarma kodları kaybolduğunda, mevcut parola biliniyorsa kullanılır. Kurtarma isteyen kişinin işletme sahibi olduğunu ve işlem yetkisini mevcut sözleşme/kurulum kayıtları üzerinden bağımsız olarak doğrulayın; yalnız telefon veya e-posta bilgisi yeterli değildir. Onayı ayrı bir destek kaydında tutun. Script kimlik doğrulaması yapmaz; yetki işletim sistemi/Docker erişimine ve operatörün bu kontrolüne dayanır. Ortak admin hesabı veya web kurtarma ucu yoktur.

1. `Auth:InstanceId`, hedef DB/Compose projesi ve Owner UUID kimliğini kurulum envanterinden doğrulayın. Yerel firma kimliği `firma-randevu-mt-local`dir. UUID'yi gerekirse aşağıdaki salt okunur sorguyla bulun; gerçek kişi verisini terminal kaydına veya prompt'a taşımayın.

   ```powershell
   . ./deploy/LocalCompose.ps1
   $mtCompose = Get-MtComposeArgs Local
   Assert-MtLocalDatabase $mtCompose
   'SELECT u."Id" FROM "AspNetUsers" u JOIN "AspNetUserRoles" ur ON ur."UserId" = u."Id" JOIN "AspNetRoles" r ON r."Id" = ur."RoleId" WHERE r."Name" = ''Owner'';' | docker @mtCompose exec -T db psql -U postgres -d firma_randevu_mt -v ON_ERROR_STOP=1
   ```

2. Güncel imajı derleyip yukarıdaki migration komutunu uygulayın. Kurtarma kaydı için `P02OwnerMfaRecoveryAudit` tablosu gerekir. Uygulama rolünün bu tabloda yalnız `SELECT/INSERT` yetkisi vardır.
3. Komutu çalıştırın. Operatör ve benzersiz destek/onay kaydı referansları 1–64 karakterlik harf/rakam/alt çizgi/tire kodları olmalı; isim, telefon, e-posta veya serbest açıklama kullanmayın. Hedef firma/UUID çiftini aynen yazarak işlemi onaylayın.

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\Recover-LocalOwnerMfa.ps1
   ```

4. Komut eski doğrulayıcı anahtarı/kodları ve ana/geçici MFA oturumlarını geçersizleştirir; parola, rol ve hesap kilidini değiştirmez. Owner mevcut parolasıyla giriş yapıp mevcut ekranda MFA'yı yeniden kurar. Yeni MFA ile giriş tamamlanana kadar işletme yönetimine erişemez. Hesap kilitliyse mevcut kilit süresi beklenir.
5. Sonucu `OwnerMfaRecoveryAudits` tablosundaki firma/Owner UUID, UTC zaman, operatör ve işlem referansından doğrulayın. Hata veya timeout'ta otomatik tekrar yapmayın; önce referansın kaydedilip kaydedilmediğini kontrol edin. Aynı başarılı işlem referansı yeniden kullanılamaz. İşlem kaydı yazılamazsa MFA değişiklikleri de geri alınır.

Bu kurtarma eski anahtarı geri etkinleştirerek geri alınmaz; tamamlanması yeni MFA kurulumuyladır. Kod rollback'i için audit tablosunu silmek gerekmez. Üretim operatör yetkileri, yedek ve gerçek firma runbook'u P06 kapsamındadır; bu script yerel sentetik kurulum içindir.

## Owner parola sıfırlama (yerel, yetkili operatör)

Owner parolayı unuttuğunda destek, sahipliği bağımsız kurulum kayıtları üzerinden doğrular. Başvuranın söylediği e-posta veya telefon tek başına yeterli değildir. Operatör firma/Owner UUID, benzersiz destek referansı ve teslim kanalını doğrulamadan token üretmez. Operatör erişimi uygulamada gizli bir admin hesabı değildir; host/DB erişimi ve ayrı destek kaydıyla denetlenir.

1. Güncel imajı derleyin ve yukarıdaki migration komutunu uygulayın. `P02OwnerPasswordResetAudit` yalnız yeni işlem tablosunu ekler; uygulama rolüne bu tabloda yalnız SELECT/INSERT verilir.
2. Windows PowerShell'de aşağıdaki komutu çalıştırın. Script firma/Owner hedefini açıkça onaylatır ve token yazılmadan önce yalnız mevcut Windows kullanıcısının erişebildiği bir dizin hazırlar:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\Issue-LocalOwnerPasswordReset.ps1
   ```

   Ayrı sentetik kurulumlarda `-ComposeFile` ve `-EnvFile` ile hedef dosyalar seçilebilir; firma kimliği kontrolü yine zorunludur. Token `.local/owner-password-reset/<rastgele-dizin>/token.txt` içindedir. İçerik konsola/Docker loguna yazılmaz, mevcut dosya üzerine yazılmaz. Yeni script Windows PowerShell'in Türkçe kaynak metnini okuyabilmesi için UTF-8 BOM kullanır.
3. **30 dakika geçerli** tokenı önceden doğrulanmış özel kanaldan yalnız Owner'a teslim edin. Tokenı sohbet, destek kaydı, log veya Git'e koymayın; yeni parolayı operatör istemez/belirlemez. Teslim/kullanım sonrası geçici dosyayı silin. Bu iş otomatik e-posta/SMS göndermeyi veya herkese açık token üretme API'sini içermez.
4. Owner giriş ekranında “Parolamı unuttum” → “Özel kurtarma kodum var” formuna tokenı, yeni parolayı ve tekrarını girer. Token URL'ye veya kalıcı tarayıcı deposuna yazılmaz. POST, CSRF ve IP/hesap/global istek sınırlarıyla korunur. Token üretmek mevcut parolayı, oturumları veya MFA'yı değiştirmez.
5. Başarıda mevcut dahil tüm eski ana/geçici oturumlar ve eski sıfırlama tokenları geçersizleşir; otomatik giriş yapılmaz. MFA anahtarı/kullanılmamış kurtarma kodları, rol, kilit bitişi ve hata sayacı korunur. Yeni parola ve mevcut ikinci adımla giriş gerekir; hesap kilitliyse kilit süresi beklenir. MFA da kayıpsa ayrı yetkili MFA kurtarma prosedürü gerekir.

`OwnerPasswordResetAudits` üretim ve tamamlanmayı ayrı, değiştirilemez satırlarda kaydeder; token/parola içermez. Başarıyla kullanılana kadar aynı hesabın ayrı destek referanslarıyla üretilmiş birden çok tokenı geçerli olabilir; başarılı sıfırlama hepsini geçersizleştirir. Yeniden üretim eski oturumları kapatmaz. Aynı başarılı üretim referansı tekrar kullanılamaz.

DB/audit hatasında parola değişikliği geri alınır. Commit veya dosya teslimi sırasında bağlantı kesilirse otomatik tekrar yapmayın; önce işlem kaydını/özel dosyayı ve normal giriş sonucunu kontrol edin. Başarılı işlem kod rollback'iyle eski parolayı veya oturumları geri açmaz. Migration `Down` işlem kayıtlarını sildiği için gerçek kurulumda otomatik çalıştırılmaz; eski kodla yeni tablo korunabilir. Linux'ta doğrudan CLI kullanımı için operatör özel çıktı dizinini önceden `0700` ile hazırlamalıdır; komut dosyayı `0600` oluşturur. Üretim teslim kanalı/HTTPS/host yetkileri P06 kabulünün yerine geçmez.

## Kendi parolanızı değiştirme

Giriş yaptığınız hesap ekranında mevcut parolanızı, yeni parolanızı ve tekrarını girin.
Staff yalnız kendi parolasını değiştirebilir; Owner için tamamlanmış MFA girişi gerekir.
Yeni parola mevcut Identity kurallarını karşılamalıdır. Başarıda mevcut dahil bütün eski
oturumlar geçersizleşir. Staff yeni parolayla; Owner yeni parola ve mevcut ikinci adımla
yeniden giriş yapar. Başka hesapların parolaları ve oturumları değişmez.

Yanlış mevcut parola hesap deneme sayacına katılır; beş hatada 15 dakika kilit uygulanır.
DB işlemi başarısızsa parola/stamp değişikliği geri alınır. Bağlantı kesilirse başarı
varsaymayın ve otomatik tekrar göndermeyin; yeniden girişle sonucu kontrol edin.
Bu işlem yeni şema gerektirmez. Kod rollback'i değişmiş parolayı veya iptal edilen
oturumları geri açmaz. Staff parola kurtarma bu akışın kapsamına dahil değildir.

## Kontroller (Windows PowerShell)

Önce web çıktısını üretin; sunucu testi ana sayfanın aynı uygulamadan sunulduğunu doğrular.

```powershell
Set-Location src/Web
npm.cmd ci --ignore-scripts
npm.cmd run typecheck
npm.cmd run lint
npm.cmd test
npm.cmd run build
Set-Location ../..
dotnet restore FirmaRandevu.slnx --locked-mode
dotnet tool restore
dotnet build FirmaRandevu.slnx --no-restore
dotnet test FirmaRandevu.slnx --no-restore
dotnet format FirmaRandevu.slnx --verify-no-changes --no-restore
./deploy/Invoke-MtCompose.ps1 -Stack Local -Operation Config
```

`GET /health/live` uygulamanın yanıt verdiğini gösterir. `GET /health/ready` PostgreSQL'deki EF geçmişini ve yapılandırılmışsa firma kimliğini doğrular. Şema eksik veya uyumsuzsa 503 döner. Her iki uç da müşteri verisi veya sır döndürmez.

## Yapı

- `src/Server`: ASP.NET Core uygulaması; derlenmiş web dosyalarını aynı origin'den sunar.
- `src/Web`: React/TypeScript başlangıç ekranı; `npm run build` çıktısı `src/Server/wwwroot` içine gider.
- `tests/Server.Tests`: sağlık uçları, statik web ve gerçek PostgreSQL üzerinde Owner oturumu için xUnit testleri.
- `deploy`: yerel Compose, Dockerfile ve örnek ayarlar.
- `docs`: ürün, yol haritası, aktif aşama ve teknoloji kararı.

MFA ile giriş yaptıktan sonra hesap ekranındaki “Parola değiştir” formuyla mevcut parolanızı doğrulayarak yeni parola belirleyebilirsiniz. Başarıda bu tarayıcı dahil bütün eski oturumlar kapanır; yeni parola ve doğrulayıcı/kullanılmamış kurtarma koduyla yeniden giriş gerekir. Doğrulayıcı kurulumu ve kurtarma kodları korunur. Bağlantı kesilip sonuç belirsiz kalırsa otomatik tekrar yerine yeniden girişle durumu kontrol edin.

Şu anki ekranda rezervasyon işlemi yoktur; çalışan ve hizmet tanımları sonraki P02 işleridir. Web etkileşim testleri Vitest/jsdom üzerinde çalışır; otomatik Playwright akışı henüz yoktur. Elle tarayıcı kontrolleri ve sınırları STATUS/P02 planında ayrıca kaydedilir.

## Staff daveti — manuel teslim

1. `P02StaffInvitation` migration'ını yönetici rolüyle uygulayın; yerel `deploy/Apply-LocalMigration.ps1` bunu ve gerekli tablo yetkilerini verir. Migration `Staff` rolünü ve iki yeni tabloyu ekler; hesap oluşturmaz.
2. MFA ile giriş yapmış Owner, hesap ekranındaki “Staff daveti” formunda çalışanın e-postasını yazar. Adresin çalışana ait olduğunu bağımsız olarak doğrulayıp yalnız ona teslim edeceğini onaylar. Bu manuel doğrulama, e-posta servisinden teslim/posta kutusu sahipliği kanıtı değildir.
3. “Davet oluştur” **24 saat** geçerli, tek kullanımlık kodu yalnız o yanıtta verir. “Kodu göster”e basın, kod alanına tıklayıp seçili kodu bilgisayarda Ctrl+C, telefonda kopyalama menüsüyle elle kopyalayın. Doğrulanmış özel kanaldan teslim ettikten sonra “Kodu teslim ettim, temizle”ye basın ve geçici kopyayı/clipboard'u temizleyin. Kod DB'de yalnız SHA-256 hash'idir; URL/log/kalıcı tarayıcı deposuna yazılmaz. Otomatik e-posta/SMS veya dış servis yoktur.
4. Staff giriş ekranında “Staff davetim var”ı seçer; davet edilen e-posta, kod, kendi belirlediği parola ve tekrarını girer. Başarıda hesap ve sabit Staff rolü aynı transaction'da oluşur; otomatik giriş yapılmaz. Normal e-posta/parola girişiyle yalnız kendi hesap/çıkış ekranına erişir. Owner davet/MFA/parola yönetimine erişemez; çalışan/randevu izinleri bu işin kapsamında değildir.
5. Aktif mükerrer davet veya mevcut hesap 409'dur. Bekleyen daveti “Daveti iptal et” ile geçersizleştirin; iptal/süre dolumu sonrası aynı adres için yeni kod üretilebilir. Eski kod çalışmaz. İptal tekrarı güvenlidir; kabul edilmiş davetin iptali 409'dur ve mevcut hesabı kapatmaz. Liste süresi en yakın ilk 20 bekleyen daveti gösterir; iptal/kabul/süre dolumuyla sonraki kayıtlar görünür.

Üretim/kabul/iptal audit satırları Actor UUID/işlem/tarih/davet UUID'sini içerir; audit'te e-posta/token/parola kopyası yoktur. Audit uygulama rolünde yalnız SELECT/INSERT; davet tablosunda SELECT/INSERT/UPDATE vardır. Hash/stamp/rol, davet tüketimi ve audit aynı PostgreSQL transaction'ında; paralel kabulden yalnız biri başarı verir. DB/audit/commit hatasında hesap ve tüketim geri alınır. Sonuç/teslim belirsizliğinde otomatik tekrar yoktur: Owner listeyi yenileyip kullanılmamış daveti iptal ederek yeniden üretebilir; Staff önce normal girişle sonucu kontrol eder.

Kod rollback'inde ek tablolar/Staff rolü korunabilir. `Down` audit/davet kayıtlarını ve Staff rolünü sildiği için gerçek kurulumda otomatik kullanılmaz; kabul edilmiş hesapların erişimini etkiler. Staff MFA/hesap kapatma sonraki ayrı onaylı işlerdir. Üretim HTTPS/teslim/izolasyon/yedek kabulü henüz bu yerel işin kanıtı değildir.

## Staff parola sıfırlama — manuel teslim

1. `P02StaffPasswordResetAudit` migration'ını ayrı yönetici rolüyle uygulayın. Yerel `deploy/Apply-LocalMigration.ps1` yeni işlem tablosunu ekler; uygulama rolüne yalnız SELECT/INSERT verir. Başlangıçta otomatik migration yoktur.
2. MFA ile giriş yapan Owner, “Staff parola sıfırlama kodu” formunda mevcut çalışanın e-postasını girer. Çalışanın kimliğini/adresini bağımsız olarak doğrulayıp yalnız kendisine teslim edeceğini onaylar. Owner veya çift rollü hesap hedeflenemez. Kod üretimi mevcut parolayı veya oturumları değiştirmez.
3. Kodu gösterin, alana tıklayıp seçin ve elle kopyalayın. Özel kanaldan doğrulanmış çalışana teslim edip ekrandan temizleyin. Kod 30 dakika geçerlidir; URL, log veya kalıcı tarayıcı deposuna yazılmaz. E-posta/SMS gönderilmez; posta kutusu sahipliği otomatik doğrulanmış sayılmaz.
4. Staff çıkış durumunda “Staff parolamı unuttum”u seçer, kodu ve kendi belirlediği yeni parolayı/tekrarını girer. Başarıda kod tüketilir, eski oturumlar ve önceki kodlar geçersizleşir. Yeni parolayla normal giriş gerekir; otomatik giriş yoktur. Owner parolası/MFA'sı ve diğer hesaplar korunur. Mevcut hesap kilidi/hata sayacı sıfırlanmaz.

CSRF, rol/hesap doğrulaması, IP/endpoint/global ve hesap sınırları sunucudadır. Issue ve Complete kayıtları firma/Grant/Staff/Actor UUID, tür ve UTC zaman tutar; e-posta, kod ve parola içermez. Parola/stamp ve tüketim kaydı aynı transaction'dadır; audit veya commit hatasında geri alınır, paralel kullanımdan yalnız biri başarılı olur. Bağlantı belirsizliğinde otomatik tekrar yoktur; önce normal girişle sonucu kontrol edin. Kod teslimi belirsizse teslim etmeyin, süre dolduktan sonra yeniden üretin.

Kod rollback'inde audit tablosu korunur. `Down` işlem kayıtlarını sildiğinden gerçek kurulumda otomatik kullanılmaz. Başarılı sıfırlama eski parolayı/oturumları geri açarak geri alınmaz; gerekirse yeniden doğrulanmış sıfırlama yapılır. Staff MFA, hesap kapatma ve genel audit ekranı bu işin dışındadır.

## İşletme profili

`P02BusinessProfile` migration'ını ayrı yönetici rolüyle uygulayın; yerelde `deploy/Apply-LocalMigration.ps1` kullanılır. Migration boş bir profil ekler, hesapları/parolaları/MFA'yı değiştirmez. Uygulama rolünün profil tablosunda yalnız SELECT/UPDATE; bu işe özel işlem tablosunda yalnız SELECT/INSERT yetkisi vardır.

MFA ile giriş yapmış Owner, “İşletme profili” formunda işletme adını (2–150 karakter), isteğe bağlı telefonu, iletişim e-postasını ve adresi kaydeder. Telefon Türkiye cep/sabit biçiminde alınır ve `+90` biçiminde saklanır; e-posta en fazla 254, adres en fazla 500 karakterdir. İletişim e-postası giriş hesabının adresini değiştirmez ve bir mesaj servisi yapılandırmaz. Staff/anonim/MFA tamamlamamış Owner profil API'sini kullanamaz. `GET /api/business-profile/` okur, CSRF korumalı `POST /api/business-profile/` günceller.

Başarıda sunucudan gelen bilgiler gösterilir. Eski açık form `409` alır; “Güncel bilgileri yükle” kaydedilmemiş değişiklikleri silip son kaydı getirir. Bağlantı/500 sonucunda başarı iddia edilmez veya otomatik tekrar yapılmaz; yeniden yükleyerek sonucu kontrol edin. Profil ve Actor UUID/sürüm/UTC zaman içeren işlem kaydı aynı transaction'dadır; işlem kaydı iletişim değerlerini içermez. Kaydetme hesabın parolasını/oturumunu/MFA'sını değiştirmez.

Geri dönüşte önceki uygulama imajı kullanılabilir; yeni profil ve işlem tabloları korunur. `Down` bu tabloları sildiğinden gerçek kurulumda otomatik uygulanmaz. Logo, çalışan/hizmet/mesai, genel işlem kaydı ekranı ve kamuya açık profil bu işin dışındadır.

## İşletme sahibi kurtarma e-postasını doğrulama

P02-12, MFA Owner'ın **mevcut hesap e-postasını** doğrular; adres değiştirme veya otomatik parola sıfırlama içermez. “Hesap ve güvenlik” bölümündeki durum, eski Identity EmailConfirmed bayrağından ayrı tutulur. P02OwnerRecoveryEmail migration'ını ayrı yönetici DB rolüyle uygulayın; yerelde deploy/Apply-LocalMigration.ps1 kullanılır. OwnerRecoveryEmails için uygulama rolü SELECT/INSERT/UPDATE alır; DELETE/TRUNCATE alamaz. Migration mevcut hesap/parola/MFA/oturum verisini değiştirmez.

GET /api/auth/recovery-email/ ve CSRF korumalı POST /api/auth/recovery-email/request yalnız MFA Owner'a açıktır. Anonim CSRF POST /api/auth/recovery-email/confirm, yalnız 30 dakikalık tek kullanımlık kanıtı tüketir. Bağlantının açılması doğrulama yapmaz. Token firma/adres/stamp/Owner rolüne bağlanır; DB'de yalnız SHA-256 hash tutulur. Yeni istek önceki bekleyen token'ı iptal eder; DB'de 60 saniye yeniden gönderim aralığı, IP/genel istek limitleri vardır. Doğrulama giriş kimliğini, parolayı veya MFA'yı değiştirmez; hesap adresi değişirse doğrulanmış durum eşleşmez.

Bu işin teslim adaptörü **yalnız yerel Linux Development testi** içindir. Varsayılan kapalıdır; etkinleştirmek için özel tam dizin RecoveryEmail__LocalPickupDirectory ve sabit localhost HTTP origin RecoveryEmail__PublicOrigin tanımlanır. Örneğin ayrı sentetik Docker uygulamasında /app/keys/mail ve http://localhost:8081. Yalnız .test adresleri kabul edilir; iletiler 0700 dizinde 0600 .eml dosyalarına atomik yazılır, dışarı gönderilmez. Dizin web kökünde, symlink veya geniş izinli olamaz. Production'da veya Windows sürecinde bu modun teslim adaptörü hatayla reddedilir; Windows geliştirme testleri Linux Docker konteynerinde yürütülür. Ana yerel kurulumda bu ayarları açmayın ve mevcut Owner'ı sentetik kabul için kullanmayın.

Özel test iletisinin base64 gövdesindeki bağlantıyı test tarayıcısında açın, “E-postamı doğrula” ile onaylayın ve hesaba dönüp “Durumu yenile” ile sonucu görün. Token fragment'ten belleğe alınır ve URL'den temizlenir; token iletisi/sırrı loga, Git'e veya frontend depolarına kopyalanmaz. Teslim DB commit'inden sonra yapılır; dosya teslim hatası 503 verir ve bekleyen token iptal edilir. Kesinti/yanıt belirsizliğinde başarı varsaymayın; durumu okuyun veya bir dakika sonra yeni istek oluşturun. Parola sıfırlama için kalıcı gönderim kuyruğu P02-13, gerçek SMTP adaptörü P02-14 bölümündedir; bu yerel dosya modu gerçek posta kutusu tesliminin kanıtı değildir. Test iletilerini kabul sonunda özel test ortamıyla birlikte temizleyin.

Kod geri dönüşünde önceki imaj ve ek tablo birlikte kullanılabilir; doğrulama kaydı tutulur. Down doğrulama kayıtlarını sildiğinden gerçek kurulumda otomatik kullanılmaz; yalnız sentetik DB'de test edilir.

## Owner otomatik parola sıfırlama — yerel sentetik kabul

P02-13, P02-12 ile gerçekten doğrulanmış **mevcut hesap e-postası** için bağlantı isteme, yeni parola belirleme ve normal MFA girişini ekler. Bu bölüm özel yerel dosya teslimini anlatır; gerçek SMTP yapılandırması aşağıdadır. Varsayılan kapalıdır; ana yerel Owner hesabında açmayın. Ayrı Linux Docker Development testinde `OwnerPasswordReset__LocalEnabled=true`, açık `Auth__InstanceId`, firma başına kalıcı Data Protection anahtar dizini ve P02-12'nin özel yerel posta dizini/localhost origin ayarları gerekir. Yalnız `.test` adresleri teslim alır. Production bu yerel modu reddeder. Yeni paket veya ücretli sağlayıcı kullanılmaz; Internet e-postasının ücretsiz/sınırsız teslimi garanti edilmiş sayılmaz.

1. Ayrı yönetici rolüyle `P02OwnerSelfServiceReset` migration'ını uygulayın. Yerel `deploy/Apply-LocalMigration.ps1`, `OwnerSelfServiceResets` için yalnız SELECT/INSERT/UPDATE verir; DELETE/TRUNCATE yoktur. Migration hesap/parola/MFA verisini değiştirmez. Uygulama başlangıcında otomatik migration yapılmaz.
2. `GET /api/auth/password-reset-options` yalnız kurulumun yerel teslim özelliğinin açık olup olmadığını bildirir. “Parolamı unuttum” ekranı kapalı/erişilemeyen gönderimi açıkça gösterir; özel kurtarma kodu yolu korunur. CSRF korumalı anonim `POST /api/auth/password-reset-request` hesap e-postasını alır. Bilinmeyen, Staff, doğrulanmamış, uygunsuz veya yeniden gönderim aralığındaki hesaplar aynı 202 yanıtını alır. Bu yanıt gönderim başarısı değildir. IP/global limitleri ve hesap başına DB'de 60 saniye aralık vardır; yanıt en az 350 ms bekler, mutlak sabit süre garantisi değildir.
3. Uygun Owner satırı kilitlenir; 30 dakikalık mevcut Identity token'ı ve değiştirilemez `SelfIssued` işlem kaydı, firma anahtarıyla ayrıca şifrelenmiş DB teslim işiyle aynı transaction'da yazılır. Yeni kabul edilen talep önceki otomatik bağlantıyı geçersizleştirir; manuel kod kayıtları korunur. Talep mevcut parolayı, oturumları, kilidi veya MFA'yı değiştirmez.
4. `BackgroundService` DB işini 30 saniyelik lease ile alır; dış teslim transaction dışında ve en çok 10 saniye sürer. En çok dört deneme, 15/30/60 saniye yeniden deneme aralığı ve 30 dakika sona erme uygulanır. Worker yeniden açıldığında süresi dolmuş lease alınabilir. Firma/rol/adres/doğrulama/stamp/güncel talep teslim ve kullanım öncesi kontrol edilir; eski worker sonucu yeni talebi ezemez. Yerel ileti adı teslim kimliğiyle sabittir; yeniden deneme aynı dosyayı çoğaltmaz. Bu, gelecekteki dış sağlayıcı için mutlak exactly-once sözü değildir.
5. Özel `.eml` bağlantısındaki `reset-owner-password` fragment'i belleğe alınır ve URL'den temizlenir. Bağlantı açılması parolayı değiştirmez. Yeni parola/tekrar açık POST ile gönderilir; token için kopyalama alanı yoktur. Parola ve `Completed` kaydı atomiktir; tek kullanım/paralel kullanım korunur. Başarı eski oturumları iptal eder; otomatik giriş yapılmaz, mevcut MFA ile normal yeni parola girişi gerekir. MFA anahtarı/kurtarma kodları korunur.

Çalışan worker teslim, tamamlanma, iptal, son başarısızlık ve sona ermede DB'deki şifreli teslim içeriğini temizler. Worker kapalıysa bu temizlik çalışmaz; bağlantının sunucu tarafındaki süre sınırı yine geçerlidir. Özel test ileti/link/anahtar dosyalarını kabul sonunda yalnız ayrı test ortamıyla birlikte temizleyin. Kod geri dönüşünde önceki imaj kullanılabilir ve yeni tablo korunur; yeni worker/talepler durur. `Down` yalnız boş sentetik DB'de test edilir. Değişmiş parolayı veya kapatılmış oturumu imaj geri dönüşü geri açmaz. Staff/davet otomasyonu, adres değiştirme ve DNS/VPS ayrı onaylı işlerdir.

## Owner e-postası

MT geliştirme ortamında gerçek SMTP kapalıdır. Parola sıfırlama ve doğrulama testleri mevcut yerel dosyaya teslim mekanizmasını kullanır. [Auth E2E](tests/Web.E2E/README.md#mt-auth-e2e) ve kaynak sistemin [işletim referansı](docs/OPERATIONS.md) bu iki akışı açıklar.

### Parola ve MFA kurtarmasının farkı

- E-posta bağlantısı **parolayı yeniler**; mevcut MFA uygulaması ve yedek kodları korunur.
- **Parola sıfırlama kodum var**, e-posta erişimi kaybedildiğinde kimlik ayrıca doğrulanarak yetkili işletmeci tarafından teslim edilen 30 dakikalık parola kodunu kullanır. MFA yedek kodları bu formda geçerli değildir; normal e-posta sıfırlama destek görüşmesi gerektirmez.
- **Kurtarma kodu kullan**, önce mevcut parola ile giriş yaptıktan sonra MFA uygulama kodunun yerine bir adet saklanmış MFA kodunu kullanır. Her kod tek kullanımlıdır.
- MFA Owner, **Hesap ve güvenlik** bölümünde kalan kod sayısını görür; mevcut parolasını ve açık onayını vererek sekiz yeni kod oluşturabilir. Eski kodlar ve bütün oturumlar iptal edilir; parola ve MFA anahtarı değişmez. Yeni kodlar yalnız bir kez gösterilir. Sonuç ağ kesintisiyle belirsiz kalırsa normal parola + uygulama koduyla yeniden giriş yapıp kodları tekrar oluşturun.
- Telefon ve tüm MFA kodları kaybedildiğinde e-posta sıfırlaması MFA'yı atlamaz. Mevcut bağımsız kimlik doğrulamalı işletmeci MFA kurtarma prosedürü son çaredir; ortak gizli yönetici girişi yoktur.
- **Girişe dön** MFA bekleme ekranında geçici giriş cookie'sini de kapatır. Çıkış CSRF gerektirir; kapalı/geçersiz oturumda tekrar güvenle yapılabilir.

## Haftalık işletme saatleri (P02-20)

MFA ile giriş yapan Owner, **İşletme saatleri** bölümünde Pazartesi–Pazar için kapalı günleri ve açık günlerin tek açılış/kapanış aralığını kaydeder. Saatler Europe/Istanbul bölgesindedir; dakika hassasiyetinde 00:00–23:59 kullanılır ve kapanış aynı gün içinde açılıştan sonra olmalıdır. İlk kurulumda saatler belirlenmemiştir; ekrandaki başlangıç seçimleri işletme adına kaydedilmez. Personel mesaisi, istisna/mola ve randevu uygunluğu bu özelliğin dışındadır.

`BusinessOpeningHours` migration'ı yalnız saat/audit tablolarını ekler. Yerel migration komutu `powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\Apply-LocalMigration.ps1` komutudur; mevcut uygulamada önce tutarlı yedek alınır, kontrollü yönetici DB yetkisiyle uygulanır ve sonrasında imaj/sağlık/veri koruma doğrulanır. Başlangıçta otomatik migration yoktur. Saat başlığı SELECT/UPDATE, günler SELECT/INSERT/UPDATE, audit SELECT/INSERT ile sınırlıdır. `Down` kaydedilmiş saatleri ve audit'i siler; ana veride otomatik çalıştırılmaz. Eklemeli yeni şemada eski imajla çalışma kabulü aşama planına kaydedilir; imaj geri dönüşü DB restore kabulü değildir.

Özelliğe ait senaryolar dahil tüm gerçek PostgreSQL sunucu testleri depo kökünde `dotnet test FirmaRandevu.slnx --no-restore` ile çalışır. Tam kalite kapıları yukarıdaki test bölümündedir; kabul ve işletim kanıtının tek kaynağı [P02 planıdır](docs/plans/P02.md#p02-20--haftalık-işletme-saatleri).

## Personelin haftalık çalışma saatleri (P02-21)

MFA Owner, **Personel → Çalışma saatleri** bölümünde her personelin yedi günlük haftasını kaydeder. Çalışılmayan günlerde saat tutulmaz; çalışılan günde tek başlangıç/bitiş aralığı, Europe/Istanbul ve aynı gün içinde artan dakika kuralı kullanılır. Saatler kendiliğinden doldurulmaz. Pasif personelin saatleri korunur ve görüntülenir; düzenleme için personelin aktifleştirilmesi gerekir. Bu tanımlar giriş hesabını veya işletme saatlerini değiştirmez; mola/izin/özel tarih ve randevu uygunluğu bu işte yoktur.

`StaffWorkingHours` migration'ı yalnız iki boş saat/audit tablosu ekler. Yukarıdaki kontrollü migration/yedek yöntemi uygulanır; uygulama rolü günlerde SELECT/INSERT/UPDATE, audit'te SELECT/INSERT ile sınırlıdır. Personel sürümü ad/aktiflik/hizmet seçimiyle ortak kullanılır; eski taslak reddedilir. `Down` yeni saat/audit verisini siler; ana ortamda otomatik çalıştırılmaz. Kabul/geri dönüş kanıtı [P02 planındadır](docs/plans/P02.md#p02-21--personelin-haftalık-çalışma-saatleri); test ve kalite komutları yukarıdaki mevcut kapılardır.

## Logo özelliğinin kaldırılması

İşletme logosu yükleme/ayar/gösterim özelliği kaldırıldı. Eski `/api/business-logo/` ve görüntü adresleri 404 döner. SkiaSharp ve native görüntü işleme paketleri kullanılmaz. Önceki P02-22 kabulü tarihsel kayıttır.

`RemoveBusinessLogo` migration'ı yalnız `BusinessLogos` tablosunu ve saklanan görüntüyü kaldırır; geçmiş `BusinessLogoAudits` kayıtları korunur ve uygulama rolü yalnız SELECT alır. Eski migration'lar değiştirilmez. Mevcut kurulumda önce yedek alıp SQL'i inceleyin, sonra yukarıdaki kontrollü migration komutunu çalıştırın. `Down` boş logo tablosunu yeniden oluşturur; eski görüntüyü geri getirmez ve önceki imaj için tablo yetkileri ayrıca gerekir. Görüntülü geri dönüş migration öncesi yedeği gerektirir. [Kapsam ve kanıt](docs/plans/P02.md#logo-özelliğinin-kaldırılması--04102026).

## Değişiklik kayıtları (P02-23)

MFA Owner, **Değişiklik kayıtları** bölümünde mevcut tanım, çalışan erişimi ve kurtarma kayıtlarını tarih/işlem/yapan hesap/ilgili kayıt olarak görür. Tümü/Tanımlar/Hesap ve güvenlik kategorileri, yenileme ve önceki/sonraki sayfa vardır. Saatler İstanbul bölgesinde, hesap ve hedef adları güncel kayıtlardan gösterilir; yerel kurtarma işlemlerinin aktörü “Yerel bakım”dır. Eski/yeni değerler, giriş geçmişi, kodlar, silme, dışa aktarma veya yeni audit yazımı eklenmez.

`GET /api/audit-log/` yalnız MFA Owner içindir; no-store, 30/IP/dakika ve kategoriye bağlı cursor kullanır. Varsayılan sayfa 20 kayıt; sunucu sınırı 1–50'dir. `AuditLogIndexes` migration'ı yalnız 12 mevcut audit tablosuna sıralama indeksi ekler. Uygulama DB yetkileri değişmez; Down yalnız bu indeksleri kaldırır, kayıt silmez. Kontrollü yedek/migration ve kabul ayrıntıları [P02 planında](docs/plans/P02.md#p02-23--değişiklik-kayıtlarını-görüntüleme).

İlgili kontroller: kökten `dotnet test FirmaRandevu.slnx --no-restore --filter FullyQualifiedName~AuditLogTests`; web dizininde `npm.cmd test -- AuditLog.test.tsx`. Yayında yukarıdaki tüm kalite kapıları çalıştırılır.

## Randevu motorunun ilk API'si (P03-02)

MFA Owner için tek hizmet/çalışan: `GET /api/appointments/availability?serviceId&staffMemberId&date`, `POST /api/appointments/` ve `GET /api/appointments/{id}`. Slot sorgusu tek gün içindir; müşteri bilgisi içermez. Oluşturmada mevcut CSRF sözleşmesi, UUID requestKey, serviceId/serviceVersion, staffMemberId, saat dilimli startsAt ve asgari customerName/customerPhone gerekir. Fiyat/süre/durum sunucudan gelir; aynı anahtar/içerik aynı kaydı, farklı içerik veya zaman çakışması 409 döndürür. Başlangıç politikası 60 dakika ön süre/30 gün ufuk/15 dakika saat adımıdır. Müşteri rezervasyon ekranı/anonim API, SMS, taşıma/iptal bu ilk işte yoktur.

`AppointmentEngine` eklemeli migration'ı randevu/blok/audit/politika tablolarını ve GiST/btree_gist korumasını ekler; yukarıdaki kontrollü migration komutu kısıtlı app_user yetkilerini uygular. Mesai daraltması mevcut randevuyu dışarıda bırakırsa iki saat formu açıklama gösterir ve daha geniş saatlerle düzeltmeye izin verir. Randevu verisi oluştuktan sonra eski imaj mesai güvencesini bilmez: otomatik Down/restore/uyumsuz imaj dönüşü yapmayın. [Kabul ve geri dönüş sınırları](docs/plans/P03.md#p03-02-yerel-geliştirme-kabulü--14102026).

İlgili regresyon komutu: kökten `dotnet test FirmaRandevu.slnx --no-restore --filter "FullyQualifiedName~AppointmentTests|FullyQualifiedName~AppointmentStorageTests|FullyQualifiedName~BusinessHoursTests|FullyQualifiedName~StaffHoursTests"`; web dizininde `npm.cmd test -- BusinessHours.test.tsx StaffHoursEditor.test.tsx`. Yayında mevcut tam CI kapıları korunur.

## Hizmet tamponu API'si (P03-03A)

MFA Owner `GET /api/services/{id}/buffers` ile hizmet sürümü ve ön/arka tamponu okur; CSRF ile aynı yolun POST'u `version`, `bufferBeforeMinutes` ve `bufferAfterMinutes` alır. İki süre 0–120 tam dakikadır, eksik alan 400 ve eski sürüm 409'dur. Mevcut/yeni hizmette başlangıç 0; mevcut hizmet formu tampon ayarını sıfırlamaz. Tampon editörü veya yeni ekran bu işte yoktur.

Randevunun hizmet başlangıcı/bitişi değişmez; iki tampon snapshot'ı ile genişleyen dolu aralık uygunluk, mesai ve PostgreSQL GiST kontrolünde kullanılır. Yeni ayar geçmiş kaydı büyütmez; randevu okuması snapshot'ları ve dolu anları içerir. `AppointmentBuffers` migration'ı önceki blokları 0 tamponla korur. Tampon şeması eklendikten sonra eski P03-02 imajı yeni blok kolonlarını yazamaz; otomatik eski imaj/Down/restore kullanılmaz. Sıfır dışı tampon varsa Down ayrıca DB'de reddedilir.

İlgili regresyon: `dotnet test FirmaRandevu.slnx --no-restore --filter "FullyQualifiedName~AppointmentBufferTests|FullyQualifiedName~AppointmentStorageTests|FullyQualifiedName~AppointmentTests"`. [Kabul ve teslim](docs/plans/P03.md#p03-03a-hizmet-tamponu-kabulü--14102026).

## Haftalık mola API'si (P03-03B)

MFA Owner için GET/POST `/api/business-hours/breaks` ve `/api/staff-members/{id}/breaks`; POST `{version,days:[{day,breaks:[{startsAt,endsAt}]}]}` ile yedi günü birlikte gönderir. Saatlerle aynı parent sürümü kullanılır. Her gün en fazla 8 sıralı, kesişmeyen, aynı gün mesai içinde mola; boş liste o gün molayı kaldırır. Kapalı günde mola yoktur. CSRF ve mevcut Owner yetkisi gerekir; sürüm veya mevcut randevu/tampon kesişimi 409. Aynı değer yan etkisiz 200'dür.

Uygun saatler ve kayıt, işletme/personel molalarını tampon dahil aralıktan çıkarır. Mesai daraltması mevcut molayı dışarıda bırakırsa `breaks_outside_hours` ile 409; mevcut saat formları açıklama gösterir ve düzeltilebilir kalır. Bu teslim mola düzenleme ekranı, tarihli izin/istisna veya müşteri rezervasyon ekranı içermez.

`WeeklyBreaks` eklemeli migration'ı iki boş tablo ve eski saat audit'lerine başlangıç `Hours` türü ekler. Mola yapılandırması veya `Breaks` audit'i varken Down reddedilir. Eski imaj yeni molaları uygulamadığından yeni şemada otomatik eski imaj/Down/restore kullanılmaz. İlgili regresyon: `dotnet test FirmaRandevu.slnx --no-restore --filter "FullyQualifiedName~WeeklyBreakTests|FullyQualifiedName~AppointmentStorageTests"`. [Kabul ve sınırlar](docs/plans/P03.md#p03-03b-haftalık-mola-kabulü--14102026).

## Tarihli takvim ve izin API'si (P03-03C)

MFA Owner GET/POST `/api/business-hours/exceptions/{yyyy-MM-dd}` ve `/api/staff-members/{id}/exceptions/{yyyy-MM-dd}`; POST `{version,isClosed,opensAt,closesAt,breaks:[{startsAt,endsAt}]}` tam günü değiştirir. Kapalı günde saatler null ve mola listesi boş gerekir. Aynı yolun `/remove` POST'u `{version}` ile haftaya döner; mevcut randevuyu bozan dönüş 409. İstisna yalnız kendi kaynağının haftalık saat/molasının yerine geçer; işletme ve personelin etkin günleri birlikte uygulanır.

Personel izni: GET `/api/staff-members/{id}/leave?from=<offsetli-an>&to=<offsetli-an>&page=1&pageSize=50`; aralık en fazla 366 gün, sayfa boyutu 1–50, sıralama UTC başlangıç/kimlik. URL'de `+` işaretini `%2B` olarak kodlayın. POST aynı yola `{id,version,startsAt,endsAt}`; düzenleme POST `/{leaveId}` ile `{version,startsAt,endsAt}`, kaldırma POST `/{leaveId}/remove` ile `{version}`. Sonlu tam dakika, başlangıç < bitiş ve en fazla 366 gün; kesişen izin 409, bitişik izin geçer. Oluşturma kimliği ilk içeriğin özetiyle korunur; aynı içerikle tekrar yan etkisiz 200, farklı içerik veya kaldırılmış kimlik 409. Kaldırma kayıt kimliğini korur; GET listesine çıkarmaz. İzin açık istisnayla aşılmaz; iki tampon dahil kayıt ve uygunluk aynı kurala bağlıdır. Parent sürümü/CSRF/yetki zorunlu; eski sürüm veya mevcut randevu kesişimi 409.

`DatedCalendar` beş boş tablo ve audit türleri ekler; eski kolonlar/Kind değerleri korunur. Tarihli tanım, izin kimliği veya yeni audit geçmişi varsa Down reddedilir; eski imaj kuralları bilmediğinden otomatik eski imaj/Down/restore kullanılmaz. Yeni ekran/menü yoktur. İlgili regresyon: `dotnet test FirmaRandevu.slnx --no-restore --filter "FullyQualifiedName~DateCalendarTests|FullyQualifiedName~WeeklyBreakTests|FullyQualifiedName~AppointmentStorageTests"`. [Kabul ve sınırlar](docs/plans/P03.md#p03-03c-tarihli-takvim-kabulü--15102026).

P03-03D birleşik kabulü: `dotnet test --project tests/Server.Tests/Server.Tests.csproj --no-restore --filter-class Server.Tests.DateCalendarTests Server.Tests.AppointmentStorageTests`. Mola/istisna/izin/tampon, farklı Owner yarışları, doğrudan DB kısıtları, 429/timeout ve sentetik restore kanıtı [P03 planında](docs/plans/P03.md#p03-03d-birleşik-kabul--15102026). D yalnız kabul/test değişikliğiydi; sonraki P03-04A uygulaması aşağıdadır.

## Owner iptal ve durum API'si (P03-04A)

MFA Owner + CSRF: `POST /api/appointments/{id}/cancel`, `/complete`, `/no-show`; gövde `{ "version": "UUID", "requestKey": "UUID" }`. Confirmed başlangıçtan önce iptal, başlangıç anı dahil Completed/NoShow; geçmiş durum sıradan iptalle açılmaz. 200 başarı/aynı komut tekrarı, 400 alan/CSRF, 401/403 yetki, 404 eksik kayıt, 409 sürüm/durum/zaman/anahtar uyuşmazlığı, 429 limit. Aynı başarılı anahtar içerik değişirse reddedilir; timeout sonrası yeni anahtar üretmeden aynı istek tekrar edilir.

`AppointmentStatus` eklemeli migration'ı makbuz tablosu ve audit türü ekler; eski kolonlar korunur. Tarihçe varsa Down reddedilir. Ana ortamda otomatik eski imaj/Down/restore yoktur. P03-04A ile eklenen app_user yetkileri sürüm/durum kolonlarıyla sınırlıdır; snapshot ve append-only kayıtları değiştiremez. İlgili test: `dotnet test --project tests/Server.Tests/Server.Tests.csproj --no-restore --filter-class Server.Tests.AppointmentStatusTests Server.Tests.AppointmentStorageTests Server.Tests.AppointmentTests`. [Kabul/geri dönüş](docs/plans/P03.md#p03-04a-owner-iptal-ve-durum--15102026). Yeni ekran, taşıma veya Pending işçisi bu alt işte yoktur.

## Owner atomik taşıma API'si (P03-04B)

MFA Owner için `GET /api/appointments/{id}/move-availability?staffMemberId=UUID&date=yyyy-MM-dd`; güncel randevu sürümü, Europe/Istanbul ve uygun başlangıçlar döner. Mevcut randevunun kendi bloğu hariç tutulur, ilk hizmetin süre/tampon değerleri kullanılır. Yeni rezervasyon önizlemesi güncel hizmet değerlerini kullandığından taşıma için bu ayrı önizleme gerekir.

CSRF ile `POST /api/appointments/{id}/move`; gövde `{ "version": "UUID", "requestKey": "UUID", "staffMemberId": "UUID", "startsAt": "2026-10-16T11:00:00+03:00" }`. Yalnız başlamamış Confirmed taşınabilir. İlk fiyat/süre/tampon/hizmet/müşteri bilgisi korunur; hedef personel, yetkinlik ve güncel politika/takvim yeniden doğrulanır. Zaman çakışması 409 ve eski kayıt korunur. Aynı başarılı istek tekrarında mevcut kayıt döner; farklı içerik/eski sürüm 409. Aynı saat/personel yan etkisizdir fakat işlem anahtarı ayrılır. 400/401/403/404/429 ve 15 saniye timeout sözleşmesi mevcut randevu uçlarıyla aynıdır. Yeni ekran yoktur.

İlgili gerçek PostgreSQL kapısı: `dotnet test --project tests/Server.Tests/Server.Tests.csproj --no-restore --filter-class Server.Tests.AppointmentMoveTests Server.Tests.AppointmentStorageTests`. Taşıma komutu veya Moved audit geçmişi varsa migration Down reddedilir; uyumlu ileri düzeltme kullanılır. Ana ortamda otomatik Down/restore yapılmaz.

## Bekleyen randevu ve süre sonu (P03-04C)

MFA Owner + CSRF ile `POST /api/appointments/pending` mevcut oluşturma DTO'sunu alır ve Pending üretir. Normal `/api/appointments/` Confirmed üretmeye devam eder. İki uç aynı oluşturma anahtarı alanını kullanır; aynı anahtarı diğer uçta kullanmak 409'dur. İlk yanıt ve tekrar, PostgreSQL'de kaydedilmiş aynı son anı döndürür. DTO'da `pendingExpiresAt` UTC son anıdır; normal Confirmed kayıtta null, Pending'den çıkan kayıtta tarihçe olarak korunur.

`POST /api/appointments/{id}/confirm` mevcut `{version,requestKey}` sözleşmesini kullanır; yalnız son anından ve başlangıcından önce Pending onaylanır. Son an dahil onay 409'dur. `/cancel` süresi dolmamış Pending'i de iptal eder; Pending taşınamaz/tamamlanamaz/NoShow yapılamaz. Snapshot ve dolu aralık onayda değişmez; yeni rezervasyon hesabı yapılmaz. Eski başarılı işlem anahtarı güncel kaydı döndürür, yeni/eski sürümle tekrar işlem 409 verir.

Bekleme son anı oluşturma +30 dakika, daha yakın başlangıç varsa başlangıç anıdır; başlamış Pending oluşturulmaz. Varsayılan 60 dakika ön sürede bekleme tam 30 dakikadır. Gerçek BackgroundService başlangıçta ve sonra 5 saniyelik aralıklarla, 15 saniyelik bütçede en fazla 20 kayıt seçer. Personel→randevu kilidi, SKIP LOCKED ve yeniden durum/son an kontrolüyle tek transaction Cancelled/yeni Version/Expired audit yazar. Sistem audit'inde ActorId null'dır; Owner'a mal edilmez. Hata veya restart kayıt kaybettirmez; hata metnine kişi/bağlantı verisi yazılmaz. DB sorgu hatasında 30 saniye beklenir; son anı dolan slot açık Cancelled geçişi yapılana kadar DB'de bloke kalır.

İlgili kapı: `dotnet test --project tests/Server.Tests/Server.Tests.csproj --no-restore --filter-class Server.Tests.AppointmentPendingTests Server.Tests.AppointmentStorageTests`. Migration yeni tablo açmaz; son an kolonu, filtreli indeks ve audit/durum CHECK'lerini ekler. Eski şemada Pending varsa tarih uydurmak yerine Up reddedilir; açık inceleme gerekir. Yeni Pending tarihçesi varsa Down reddedilir. Yeni ekran, anonim rezervasyon veya mesaj gönderimi yoktur. [Kabul/geri dönüş](docs/plans/P03.md#p03-04c-pending-onay-ve-süre-sonu--15102026).

### Rezervasyon ayarları Owner API'si (P03-05A)

MFA Owner `GET /api/booking-policy/` ile sürüm, ön süre (dakika), ileri rezervasyon süresi (gün), başlangıç adımı (dakika), saat bölgesi ve P04-07A'nın `customerCancellationLeadMinutes`/`requiresBusinessApproval` alanlarını okur. CSRF korumalı `POST /api/booking-policy/` sürüm ve beş ayarın tamamını ister; eksik boolean dahil 400 olur. Ön süre 0–43200 dakika, ufuk 1–365 gün, adım 1–60 dakika; ön süre ufuktan kısa olmalıdır. İptal süresi 0–43200 tam dakikadır; 0, randevu başlamadan iptal sınırını ifade eder. Başlangıç 60/30/15 ve 120 dakika/işletme onayıdır. Güncel aynı değer no-op, eski sürüm 409; belirsiz sonuçta GET ile güncel kayıt okunur. Zaman ayarları yeni oluşturma/taşıma ve uygunluğu etkiler; mevcut randevu ve Pending son anı değiştirilmez.

Politika/audit aynı transaction'da yazılır; işlem mevcut “Değişiklik kayıtları” ekranının Tanımlar kategorisinde görünür. Yeni `BookingPolicyAudits` tarihçesi varken migration Down reddedilir; uyumlu ileri düzeltme gerekir. Yeni ayar ekranı, müşteri iptal sınırı/onay tercihi veya anonim rezervasyon bu alt işte yoktur. Build sonrasında ilgili kontroller: `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.BookingPolicyTests -class Server.Tests.AppointmentStorageTests -class Server.Tests.AuditLogTests`; web dizininde `npm.cmd test -- AuditLog.test.tsx`. [Kapsam ve kabul](docs/plans/P03.md#p03-05a-mevcut-rezervasyon-ayarları--15102026).

### Rezervasyon ayarları ekranı (P03-05C)

MFA Owner, İşletme → Rezervasyon ayarları üzerinden ön süre, ileri rezervasyon süresi ve başlangıç aralığını düzenler. P04-07A genişletmesi iptal süresini ve iki açıklamalı onay seçeneğini aynı forma/tek Kaydet işlemine ekler. Sayfa `/yonetim/rezervasyon-ayarlari`; mevcut GET/POST kullanılır. Çakışmada veya belirsiz kayıt sonucunda taslak korunur ve yeniden kaydetmeden önce güncel ayarlar yüklenir. Staff menüsü/API yetkisi genişletilmez.

İlgili frontend kontrolü `src/Web` içinde `npm.cmd test -- BookingPolicy.test.tsx URLNavigation.test.tsx ManagementLayout.test.tsx`; ayrıca typecheck/lint/tüm web testleri/build. [Onaylı taslak ve gerçek kabul](docs/plans/P03.md#p03-05c-rezervasyon-ayarları-görsel-taslağı--15102026).

### Müşteri politika ayarları (P04-07A)

`customerCancellationLeadMinutes` ve `requiresBusinessApproval` kamu katalog `policy` görünümünde de döner. Bu ayar teslimi müşteri rezervasyon yazımını, OTP/SMS'i veya iptal bağlantısını açmaz; Owner Confirmed/Pending oluşturma davranışı ve mevcut randevular korunur. Müşteriye gösterilen koşulun randevuda snapshot olarak saklanması sonraki müşteri yazma dilimidir.

`20261016222045_CustomerBookingPolicy` yalnız iki mevcut tabloya alan/CHECK ekler. `BookingPolicies` başlangıcı 120/true, eski `BookingPolicyAudits` yeni alanları null kalır; geçmiş koşul uydurulmaz. Yeni kayıtlar audit'e iki değeri birlikte yazar. `app_user` yalnız izinli politika kolonlarını günceller; audit append-only kalır. Yeni politika değeri veya yeni alanlı audit varsa Down reddedilir. Geri dönüşte şema Down kullanılmaz; eski imaj uyumu önce sentetik olarak doğrulanmalı, tercihler/tarihçe korunmalıdır.

Backend kapısı: `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.CustomerBookingPolicyTests -class Server.Tests.BookingPolicyTests -class Server.Tests.PublicBookingTests` (önce kilitli restore/build). [Kapsam, kabul ve ana teslim kaydı](docs/plans/P04.md#p04-07a--rezervasyon-ayarları-brief-ve-görsel-taslağı--17102026).

### Son motor kabulü (P03-06)

Locked restore/build sonrasında depo kökünde mevcut motor ve bağlı mesai/hizmet testleri:

```powershell
dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class 'Server.Tests.Appointment*' -class Server.Tests.BookingPolicyTests -class Server.Tests.DateCalendarTests -class Server.Tests.WeeklyBreakTests -class Server.Tests.BusinessHoursTests -class Server.Tests.StaffHoursTests -class Server.Tests.StaffServiceAssignmentTests -class Server.Tests.ServiceDefinitionTests
```

Bu komut gerçek PostgreSQL/Testcontainers için çalışan Docker ister. Paralel API/DB yazımları, snapshot/idempotency, takvim/politika yarışları, durum/Pending, yetki ve migration korumaları [P03-06 kabul kaydında](docs/plans/P03.md#p03-06-son-motor-kabulü--16102026) izlenir. Yeni müşteri ekranı veya anonim rezervasyon kabulü değildir; yayın için son commit'in tam CI kapıları da zorunludur.


### Abonelik okuma API temeli (P07-02)

`GET /api/subscription?page=1&pageSize=12` yalnız Owner+MFA içindir; en fazla24 kayıt, no-store ve bağımsız30/dakika kota. TRY tutarlar ondalık metin, `EndsOn` hariç bitiş; İstanbul `asOf`, güncel dönem ve sayfalı dönemler döner. P07-05 ile başlamış/vadesi geçmiş herhangi bir eksik net dönem borcu salt okunur kısıtlama uygular; borç kapanınca sonraki işlem açılır. Operatör referansı/not/hash/kimliği yanıtta yoktur. Normal uygulama DB rolü iki tabloya yalnız SELECT alır; bu origin'de yazma API'si yoktur. Ayrı operatör uygulaması aşağıdadır. Owner UI ve vadenin ertesi günü otomatik kısıtlama/açılma yerelde kabul edildi; çok firma yönetimi ve internet kurulumu açık kalır.

Yeni mali veri testleri depo kökünden (Docker açıkken):

```powershell
dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.SubscriptionTests -class Server.Tests.SubscriptionLedgerTests
```

Önce yukarıdaki mevcut restore/build kapıları çalışmış olmalıdır. Eklemeli migration ve `Apply-LocalMigration.ps1` yeni tabloları/grant'leri hazırlar; gerçek kurulumda yedek ve kontrollü migration sırası geçerlidir. Kayıt varsa Down veri silmez, reddeder; imaj geri dönüşünde ek şema korunur. [Kabul ve sınırlar](docs/plans/P07.md#p07-02-kabul-ve-yedekli-ana8080-teslimi).

### İşletme sahibinin abonelik ekranı (P07-04)

Owner+MFA için **Hesap → Aboneliğiniz** veya `/yonetim/abonelik`: mevcut dönem,vade,doğrulanan ödeme/kalan borç ve kapalı geçmişte12'li sayfalama. Yalnız GET `/api/subscription?page=...&pageSize=12`; ödeme yazma/tahsilat/banka referansı yoktur. Staff menüde veya doğrudan adreste erişemez. Hata/yenilemede eski bakiye kaldırılır;401 normal girişe,403 yetki açıklamasına,429 beklemeye bağlanır. P07-05 kısıtlama kararını sunucu verir; merkezi çok firma yönetimi bu ekrana dahil değildir. [Gerçek kabul ve geri dönüş](docs/plans/P07.md#p07-04-kabul-ve-yedekli-ana8080-teslimi).

### Abonelik erişim kuralı (P07-05)

İstanbul gününde başlamış herhangi bir dönemde `DueOn < bugün` ve net ödeme bedelden düşükse yeni randevu/taşıma/durum ve işletme/personel/hizmet/takvim/rezervasyon ayarı yazımları403 `subscription_read_only` döner. Kısmi ödeme yetmez; gecikmiş bütün dönemler kapanınca sonraki yazım restart olmadan açılır. Gelecek dönem veya kayıtsız kurulum kapanmaz; dönemler otomatik üretilmez,bankadan otomatik kontrol yapılmaz. Mevcut okuma/Excel,giriş/kimlik güvenliği,müşterinin mevcut iptal/hatırlatma ret hakkı korunur. Önceden kaydedilmiş randevunun aynı anahtarlı sonucu çözülebilir. Yeni public rezervasyon durur; public hata borç/tutar açıklamaz. SMS OTP uçları P13 ile kaldırılmıştır.

`GET /api/subscription/access` Owner+MFA/Staff için no-store boolean'dır; başka mali alan içermez. İşletme yazımı shared,operatör mali yazımı exclusive70703 transaction kilidi alır; ReadCommitted'de bekleme sonrası güncel bakiye,commit'e kadar kilit. En çok5 saniyede doğrulanamazsa503 `subscription_unavailable`,yazmama. Randevu ekranındaki **Erişimi yeniden kontrol et** durumunu yeniler. Yeni schema/config/elle süre uzatma yoktur; eski normal imaj rollback'i yeni kısıtlamayı kaldırır. [Kabul ve güvenli geri dönüş](docs/plans/P07.md#p07-05-kabul-ve-yedekli-ana8080-teslimi).

### Yerel abonelik operatörü

Ana MT uygulaması ve migration tamamlandıktan sonra:

```powershell
./deploy/Initialize-LocalEnv.ps1
./deploy/Invoke-MtCompose.ps1 -Stack Operator -Operation Build
./deploy/Invoke-MtCompose.ps1 -Stack Operator -Operation Db
./deploy/Initialize-LocalOperator.ps1
./deploy/Invoke-MtCompose.ps1 -Stack Operator -Operation Up
Invoke-WebRequest http://127.0.0.1:9092/health/ready
```

[Operatör paneline](http://127.0.0.1:9092) `operator@example.test` ve ilk kurulumda seçilen sentetik parolayla girin. Operatör kimlik veritabanı `firma_randevu_mt_operator` yalnız operatörün MT ağındadır. Firma erişim rolü MT abonelik tablolarıyla sınırlıdır.

Mevcut MT01 kurulumunu yükseltirken `Initialize-LocalEnv.ps1` iki platform sırrını ekler ve mevcut sırları korur. Her iki mevcut MT PostgreSQL konteyneri çalışırken `./deploy/Initialize-LocalOperator.ps1 -PlatformOnly` ile `firma_randevu_mt_platform` DB'sini işletme ile aynı MT PostgreSQL konteynerinde kurun. Komut eski Identity `control` şeması veya sahipliği doğrulanamayan platform DB görürse durur. Kimlik verisi aktarımı ayrı onay gerektirir. Platform şeması ve roller tekrar doğrulanabilir. Ardından güncel Operatör imajıyla yalnız Operatör servisini yeniden oluşturun ve `9092/health/ready` kontrol edin. Yerel Postgres endpoint referansı `mt-local` ve sağlayıcı yapılandırmaları kapalıdır. [Platform kararı](docs/adr/019-multitenant-platform-database.md)

## P06 sentetik A/B ve operatör kurulumu

Yalnız depo kökünden; Python≥3.12, PowerShell≥7, Docker Compose `run --env-from-file` desteği, mevcut .NET build/EF aracı ve aynı kaynaktan hazırlanmış yerel firma/operatör imajları gerekir. Komut imaj çekmez/derlemez; örnekteki etiketler yalnız değişmez yerel imaj ID'sini bulmak içindir. Gerçek `deploy/.env`, ana8080 ve mevcut hesaplara işlem yapmaz.

```powershell
$fixtureApp = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$fixtureOperator = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$fixturePostgres = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python deploy/initialize_synthetic.py --instance fr-synthetic-mt-demo --ports 8203 8204 8205 --app-image $fixtureApp --operator-image $fixtureOperator --postgres-image $fixturePostgres
```

Çıktı `.local/synthetic/fr-synthetic-mt-demo/manifest.json` konumudur. Firma A/B HTTP8203/8204; operatör HTTPS8205; DB portları yayımlanmaz. Ayrı DB/volume/anahtar/parola vardır. A/B uygulama ağları, her DB için ayrı operatör erişim ağı ve Identity ağı toplam5 ağdır; operatör iki DB erişim ağı ve Identity ağına bağlıdır. Firma uygulaması operatörle ağ paylaşmaz. İletişim/rezervasyon gönderimi kapalıdır. Sentetik CA yalnız dosyadadır, OS güven deposu değişmez; sertifikalar7günlüktür. Sırlar `private/` altında kullanıcı erişimli dosyalardadır; Git'e, argümanlara veya konsola konmaz. Test hesapları `owner@example.test`/`operator@example.test`; üretilmiş parolalar ilgili `owner-a.env`, `owner-b.env`, `operator-bootstrap.env` dosyasından yalnız yerelde okunur; MFA normal akışta kurulur.

Aynı komutun ikinci çalışması yalnız dosya/kaynak/sağlık doğrular; hesap, MFA, marker veya anahtar üretmez. Farklı config/kaynak/imaj, kullanımda port, yabancı/eksik/değişmiş/durmuş kaynak ve yarım kurulum reddedilir. Onarım/reset/upgrade/silme seçeneği yoktur; başarısız hedef korunur. Bilerek durdurulan fixture'ı aynı `compose.json` ile `docker compose -f <tam-yol> start`/`stop` yönetin; volume silmeyin. Bu şablon üretim/host dışı yedek veya tam izolasyon kabulü değildir; [sınırlar ve kabul](docs/plans/P06.md#p06-02--tekrar-güvenli-sentetik-kurulum) planındadır.

Gerçek Docker kabul testi yalnız **yeni** bir kimlik ister; ilk/tekrar kurulum, üç hesabın gerçek MFA akışı, tüm tablo/işaret/anahtar koruması, TLS ve yanlış hedefleri sınar. Bittiğinde kendi servislerini durdurur; volume/dosyaları ve çakışma için oluşturduğu boş test volume'unu korur:

```powershell
python tests/Deployment/verify_synthetic.py --instance fr-synthetic-mt-check --ports 8213 8214 8215 --app-image $fixtureApp --operator-image $fixtureOperator --postgres-image $fixturePostgres
```

P06-03 aynı kabul komutunda [negatif izolasyon ve kaynak ölçümünü](docs/plans/P06.md#p06-03--izolasyon-matrisi-ve-kaynak-sınırları) de çalıştırır; sonuç fixture içindeki `isolation.json` dosyasındadır. Yalnız sentetik servislere0,5 CPU/128 süreç; DB384MiB/uygulama512MiB bellek, ek swap olmaması, uygulamada64MiB tmpfs ve serviste1MiB×2 log sınırı uygulanır. Kalıcı DB volume disk kullanımı ölçülür; hard kota yoktur. Eski fixture yeniden yazılmaz; yeni bir `fr-synthetic-mt-*` kimliği seçilir.

### P06 sentetik şifreli kurtarma provası

Depo kökünde, mevcut kabul imajlarının tam yerel `sha256:...` ID'leriyle (gerçek veri/sır kullanılmaz):

```powershell
$recoveryAppImage = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$recoveryOperatorImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$recoveryPostgresImage = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_recovery.py --instance fr-synthetic-mt-recovery-demo --ports 8243 8244 8245 --app-image $recoveryAppImage --operator-image $recoveryOperatorImage --postgres-image $recoveryPostgresImage
```

Üç kaynak portuna ek olarak ilk port+3 hedef için kullanılır (örnekte 8246). ID/portlar yeni ve boş olmalı; Docker/Python3.12+/PowerShell7.4+/dotnet tool/build ön koşulları önceki sentetik kurulumla aynıdır. Test kendi kaynaklarını ve hedefini sonunda durdurur; volume/paket/anahtar silmez. Yedi ilgili PostgreSQL test sınıfı `.github/test-plan.json` içindedir. [Kapsam, güvenlik ve kabul](docs/plans/P06.md#p06-04--şifreli-tek-firma-paketi-ve-temiz-restore).

Tekil komutlar yalnız manifesti doğrulanan yeni sentetik kurulum içindir:

```powershell
python deploy/synthetic_recovery.py backup --source .local/synthetic/fr-synthetic-mt-example --package .local/recovery-packages/example/firm.frbk --key .local/recovery-keys/example/recovery.key
python deploy/synthetic_recovery.py restore --package .local/recovery-packages/example/firm.frbk --key .local/recovery-keys/example/recovery.key --expected-firm fr-synthetic-mt-example-a --target fr-restore-mt-example --port 8246
```

Yedek komutu A uygulamasını ve fixture operatörünü durdurur; otomatik tekrar açmaz. Paket/anahtar dizinleri yeni ve ayrı olmalıdır. Restore yeni hedef ister, mevcut hedef/ana8080 üzerine yazamaz. Araç yalnız 64MiB bellek içi sentetik paketi destekler; üretim veya host dışı yedek aracı değildir. Kaynak dosyaları ve kurtarma anahtarları Git'e gönderilmez; anahtar kaybolursa paket açılamaz. Paket şifreli olsa da anahtarı aynı kayıp alanında tutmak host kaybına karşı koruma sağlamaz.

### P06 sentetik imaj güncelleme ve geri dönüş provası

Depo kökünde; Docker, Git geçmişi (P07-05 dahil), Python3.12+, PowerShell7.4+ ve önceki sentetik kurulumun dotnet tool/build ön koşulları gerekir. Yeni ve boş ID/port seçin:

```powershell
$updateOperatorImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$updatePostgresImage = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_update.py --instance fr-synthetic-mt-update-demo --ports 8263 8264 8265 --operator-image $updateOperatorImage --postgres-image $updatePostgresImage
```

Test başlangıç imajını P07-05 Git kaynağından, adayı mevcut Git HEAD'den ayrı etiketlerle üretir; ana `firma-randevu-mt:local` etiketini değiştirmez. İsteğe bağlı `--baseline-image` yalnız bu kabulün tam P07-05 imaj ID'sini kabul eder. Mevcut worktree'deki commit dışı ürün değişiklikleri imaja alınmaz. Bu yüzden ürün kaynağı değiştiyse önce kaynak commit'i ve ilgili kabul gerekir. Şifreli backup, yanlış/sağlıksız aday, geçiş, yeni ödeme/profil ve rollback; B'nin veri/runtime ve no-op kontrolleri birlikte çalışır. Sonunda kendi servisleri kapalı, volume/dosyaları korunur. [Kapsam ve sınırlar](docs/plans/P06.md#p06-05--tek-firmada-kontrollü-imaj-geçişi).

Geçiş modülünün tekil çağrısı açık firma, beklenen mevcut imaj, onaylı imaj, işlem modu, sürüm listesi ve doğrulanmış paket/anahtar ister. İlk upgrade için güncel başlangıç yedeği gerekir. Tam kabul sonunda yeni ödeme/profil verisi bulunduğundan eski yedekle ikinci upgrade reddedilir; bu araç otomatik yeni yedek veya genel filo döngüsü kurmaz. Çalışan tekrar güvenli kabul komutu yukarıdadır.

`rollback` modu yalnız uyumlu imaja döner; DB yedeğini restore etmez. Şema farkında migration veya Down otomatik çalışmaz. `review`/yarım kayıt durumu, gerçek firma veya değiştirilmiş kaynak/config desteklenmez. Bu yerel sentetik araç üretim dağıtımı, registry'den imaj çekme veya filo yönetimi değildir.

### P06 yerel izleme ve kayıp-kurtarma provası

Depo kökünde, önceki sentetik kurulumun Docker/Git/.NET tool/PowerShell7.4+/Python3.12+ ön koşullarıyla yeni ID ve boş portlar seçin:

```powershell
dotnet restore src/Server/Server.csproj --locked-mode
dotnet build src/Server/Server.csproj --no-restore
dotnet tool restore
$monitorAppImage = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$monitorOperatorImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$monitorPostgresImage = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_monitoring.py --instance fr-synthetic-mt-monitor-demo --ports 8283 8284 8285 --app-image $monitorAppImage --operator-image $monitorOperatorImage --postgres-image $monitorPostgresImage
```

Kabul kendi geçici loopback sahte alıcısını, A/B/operatörü ve ayrıca8286 temiz restore hedefini kurar. A app/DB kesintisi, sınırlı64MiB tmpfs doluluğu, yedek eksik/başarısız/eski/hash kaybı, TLS/disk eşikleri, değişmeyen durum/düzelme, yanıt kaybı ve yeni süreçte backoff sınanır. Yedekten sonra yazılan sentetik ödeme, kaynak servis/dosyaları ve özgün paket/anahtar konumları yokken temiz restore'da bilerek geri gelmez; kurtarma noktası ve yerel süre bileşenleri raporlanır. Host diski doldurulmaz; gerçek mesaj/ücretli hizmet yoktur. [Kapsam ve sınırlar](docs/plans/P06.md#p06-06--yerel-izleme-ve-ölçülmüş-kurtarma-provası).

`deploy/monitor_synthetic.py` içinde `arm` yalnız hazır, yeni sentetik hedefi ve ayrı `--receiver-port` değerini bağlar; `backup --package ... --key ...` mevcut tek-firma yardımcısının sonucunu güvenli receipt'e yazar; `scan` tek salt okunur taramadır. Tümünde açık `--instance` zorunludur. Scan çıkışı0 sakin/onaylı,2 aktif uyarı/onaylı,3 bekleyen veya blocked teslim,1 ret/hata demektir. Alıcı ve fixture'lar tam kabul sonunda kapatılır; bu komut arka planda çalışan alarm servisi veya gerçek uptime izleyicisi değildir. Olaylarda sır/kişisel veri yoktur. Üç teslim hatasında pending kayıt silinmez; otomatik sıfırlama olmadan elle inceleme gerekir. Volume, private dosyalar, şifreli paket ve ayrı anahtarlar korunur; gerçek host dışı yedek/alarm/RPO/RTO hâlâ açık kapıdır.

### Readiness ve liveness

Normal uygulamada `/health/live` DB kesintisinde de 200 döner. `/health/ready` PostgreSQL bağlantısını ve gerekli migration geçmişini doğrular. İleri şema yalnız veritabanına kaydedilmiş uyumluluk onayı varsa kabul edilir. Bağlantı, sorgu veya uyumluluk hatasında boş 503 döner. Sorgu ve bağlı iptal bütçesi 3 saniyedir, sürücü ve ağ dahil kesin yanıt SLA'sı değildir. [Üretim kontrolleri](docs/PRODUCTION-RELEASE.md)

İlgili sunucu regresyonu: `dotnet run --project tests/Server.Tests/Server.Tests.csproj --no-build -- -class Server.Tests.HealthEndpointsTests -class Server.Tests.AppointmentPendingTests`. Gerçek HTTP/Docker kesinti kabulü [P06-06a planında](docs/plans/P06.md#p06-06a--gerçek-sorguyla-readiness); ana8080 DB'sini durdurmak bu testin parçası değildir.

Paketli imajın ayrı sentetik kabulü (yukarıdaki build/EF tool ön koşullarıyla, yeni ID/boş port):

```powershell
$readyAppImage = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$readyOperatorImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$readyPostgresImage = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_readiness.py --instance fr-synthetic-mt-ready-demo --ports 8303 8304 8305 --app-image $readyAppImage --operator-image $readyOperatorImage --postgres-image $readyPostgresImage
```

### P06 gönderim kapalı HMAC kurtarma kabulü

Firma paketinin HMAC/kota bağı kabulü, depo kökünde önceki dotnet build/tool ve Docker/Python/PowerShell ön koşullarıyla çalışır. Yeni ve boş ID/port gerekir:

```powershell
$hmacAppImage = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$hmacOperatorImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$hmacPostgresImage = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_hmac_recovery.py --instance fr-synthetic-mt-hmac-demo --ports 8363 8364 8365 --app-image $hmacAppImage --operator-image $hmacOperatorImage --postgres-image $hmacPostgresImage
```

Temiz hedef ilk port+3 (8366). Mevcut firma yardımcısı, bütün gönderim ayarları kapalıyken isteğe bağlı `BookingVerification__HmacKey` alanını aynı şifreli pakette taşır; kota kaydıyla bağını doğrular. Anahtar CLI'ya/loga yazılmaz, yenisi üretilmez; yok/farklı anahtar kotayı gizleyemez. Kapalı request/resend/verify API503, bütçe/erişim iptali,56 tablo/DP/MFA/iki restart ve TLS bayt eşitliği sınanır. Test kendi kaynak/hedefini sonunda durdurur, volume/özel dosyaları silmez. [Kapsam ve sınırlar](docs/plans/P06.md#p06-07c--gönderim-kapalı-hmac-kurtarma--01112026). `retire_ci_fixtures.py` yalnız GitHub CI içindir; yerelde çalıştırılmaz.

### P06 yerel operatör kimlik kurtarma provası

Depo kökünde Docker, Python3.12+, PowerShell7.4+ ve mevcut kabul imajlarıyla; her çalıştırmada yeni ID ve boş portlar gerekir:

```powershell
dotnet restore src/Server/Server.csproj --locked-mode
dotnet build src/Server/Server.csproj --no-restore
dotnet tool restore
$operatorRecoveryApp = docker image inspect firma-randevu-mt:local --format '{{.Id}}'
$operatorRecoveryImage = docker image inspect firma-randevu-mt-operator:local --format '{{.Id}}'
$operatorRecoveryPostgres = docker image inspect firma-randevu-mt-postgres:18.6-trixie --format '{{.Id}}'
python tests/Deployment/verify_operator_recovery.py --instance fr-synthetic-mt-oprec-demo --ports 8323 8324 8325 --app-image $operatorRecoveryApp --operator-image $operatorRecoveryImage --postgres-image $operatorRecoveryPostgres
```

Hedef TLS portu üçüncü port+1'dir (örnekte8326). Tek sahte `operator@example.test` hesabı kabul edilir. Yedekten sonra kaynakta hesap/oturum iptal edilir. Özgün operatör/Identity DB/özel dizin/paket/anahtar konumları yokken, ayrı kopyadan yedi Identity tablosu+DP/config/TLS temiz hedefte ham olarak doğrulanır. Ardından eski parola/MFA/kurtarma kodları temizlenir, oturum damgaları yenilenir ve hesap incelemeye kadar kilitlenir. Eski oturum/parola/bekleyen MFA/kurtarma401, iki restart ve iki firmanın Owner borç özeti/veri/anahtar/başlangıç koruması sınanır. Test sonunda kaynak/hedef kapalı, volume ve özel dosyalar korunur. [Güncel kabul ve sınırlar](docs/plans/P06.md#p06-07d--operatör-iptallerini-kurtarmada-koruma--02112026).

Tekil `python deploy/synthetic_operator_recovery.py backup --source .local/synthetic/fr-synthetic-mt-example --package .local/operator-recovery-packages/example/operator.frbk --key .local/operator-recovery-keys/example/recovery.key` mevcut ve doğrulanan fixture operatörünü durdurur. `restore` aynı `--package`/`--key` yanında `--expected-operator fr-synthetic-mt-example-operator --target fr-oprestore-mt-example --port 8326` ister. Paket/anahtar dizinleri yeni ve ayrı; restore hedefi yeni olmalıdır. Sonuç `restored_closed`, `reviewRequired=true`, `accessInvalidated=true`: operatör otomatik açılmaz; test amacıyla açılsa da eski kimlik bilgileri giriş sağlamaz. Bu davranış mevcut version1 paketleri okunduktan sonra da uygulanır. Güncel ve bağımsız yetki kanıtı olmadan otomatik hesap açma/yeniden kayıt yoktur. Araç, en fazla64MiB bellek içi tek sahte hesap provasıdır; gerçek/çok hesap, güncel iptal listesinin taşınması, host dışı yedek veya üretim aktivasyonu aracı değildir.

## WhatsApp hatırlatmaları — yerel geliştirme

İsteğe bağlı, varsayılan kapalı WhatsApp Cloud API/Coexistence hatırlatmaları için [kurulum ve manuel Meta kabulü](docs/whatsapp-setup.md), [P12 kapsamı ve test kanıtı](docs/plans/P12.md) ve [runtime environment örneği](deploy/.env.whatsapp.example). Bu dosyalar gerçek Meta bağlantısı/mesajı veya production aktivasyonu kanıtı değildir. SMS/Netgsm ve SMS OTP P13 ile kaldırılmıştır; kimlik e-postası korunur. Güncel izin mekanizması [P13](docs/plans/P13.md) içindedir.
