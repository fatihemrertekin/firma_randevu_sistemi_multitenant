# URL gezinme kabulü

## MT Auth E2E

MT yerel imajı hazırken boş, geçici Auth DB'yi ve API 9104'ü `./tests/Web.E2E/Initialize-AuthV2.ps1` ile kurun. Web ve E2E bağımlılıklarını kendi dizinlerinde `npm.cmd ci --ignore-scripts` ile kurun. Auth frontend'i ayrı terminalde depo kökünden çalıştırın:

```powershell
node src/Web/node_modules/vite/bin/vite.js --config tests/Web.E2E/auth-v2-vite.config.mjs
```

Depo kökünde `node tests/Web.E2E/auth-v2.cjs` çalıştırın. Bu test yalnız 6197 → 9104 hedefleriyle, geçici sentetik işletme ve yerel posta yakalama diziniyle çalışır. Diğer görsel fixture'ların ayrıca kurulması gerekir. Ana depo veya MT geliştirme veritabanı fixture olarak kullanılamaz. Kabul çıktısı `.local/mt/auth-e2e` altında tutulur. İş bitiminde Vite sürecini ve `./deploy/Invoke-MtCompose.ps1 -Stack Auth -Operation Down` ile Auth servislerini durdurun. Kalıcı MT geliştirme kaynakları ayrı projededir.


## P13 güncel SMS’siz rezervasyon ve WhatsApp kabulü

Önce web/backend build ve E2E bağımlılıkları/Chrome gerekir. PowerShell: `$env:WHATSAPP_BROWSER_ACCEPTANCE='1'`; kökten `dotnet run --project tests/Server.Tests --no-build -- -class Server.Tests.SmsFreeBookingBrowserTests -class Server.Tests.WhatsAppReminderTests`. Her test yeni Testcontainers PostgreSQL ve loopback Kestrel açar; gerçek Meta yerine DI sahtesi, gelen izin için yerel imzalı webhook kullanılır. Dış browser ağı reddedilir. Fixture cookie/sırları RAM’de kalır; ana8080/production hedef değildir.

`p13-booking.cjs`: hizmet→personel→zaman→iletişim→son kontrol→SMS/WhatsApp olmadan201→Owner panelinde aynı müşteri. İletişim/son kontrol/sonuç320/390/768/1280 ve Owner1280 görüntüleri; sonuç44px/no-overflow. `whatsapp-reminders.cjs`: mevcut settings/consent/view dört genişlik, gerçek API, kod hazırlamanın izin sayılmaması, imzalı müşteri mesajıyla izin ve geri alma; bağlantıdan bağımsız kapatma. Bu betikler kendi başına gerçek hesapla çalıştırılmaz; ortamını C# fixture sağlar. Raporlar `docs/ui-redesign/previews/p13/` ve `whatsapp-reminders/real/` içindedir. Windows dosya paylaşım hatasında rapor atomik yeni dosya→rename ile yazılır; assert veya hata atlanmaz.

Aşağıdaki tarihsel P04/P05 SMS/OTP betikleri eski sürümün kabul kaydıdır; P13’ün geçerli komutu değildir. Test geçiş defteri ve kesin sonuçlar [P13](../../docs/plans/P13.md) içindedir.


## V2 Faz 3 — Randevu yönetimi

`node tests/Web.E2E/appointments-v2.cjs` yalnız yeni, boş `firma-randevu-mt-appointments-v2-test` test kurulumunda çalışır. Güncel React kaynakları `http://127.0.0.1:6192` Vite origin'inde, `/api` proxy'si yalnız ayrı ASP.NET8099'a bağlı olmalıdır. Normal8080/9097/9098 veya gerçek firma hesabı kullanılmaz. Mevcut şema ve backend, dar app_user yetkileri, tüm dış gönderimleri kapalı test ayarları ve MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` gerekir. Test kendi MFA kurulumunu yapar; anahtar/cookie/storageState dosyası yazmaz. Dolu ortamı sıfırlamaz veya var olan hesaba tekrar MFA kurmaz; başlangıç204 reddinde durur.

Mevcut `tests/Web.E2E` Playwright ve Chrome kullanılır; yeni bağımlılık yoktur. Onaylı hedefler yalnız statik prototip sunan `http://127.0.0.1:6184/docs/ui-redesign/previews/v2-overhaul/` adresinden erişilmelidir. Yerel5192 başlatma komutu Web dizininden `npm.cmd exec -- vite --config ../../.local/appointments-v2/vite.config.mjs` idi; config ve Docker fixture ortam dosyaları yerel/ignored tutulur. Bunlar production ayarı değildir. Provisioning betiği test kodundan otomatik çağrılmaz; mevcut Docker veya DB sıfırlanmaz.

Fixture iki çalışan, hizmetler, davetli Staff ve yalnız sentetik müşteri/randevu kayıtları oluşturur. Oluşturma/taşıma/durum/CSRF/Owner–Staff/400–409, sayfalama/filtre/URL, SMS kapatma ve XLSX gerçek API ile doğrulanır. Tamamlandı/Gelmedi için yalnız bu testin oluşturduğu iki kaydın zamanı, adı açıkça sabitlenmiş izole fixture DB'sinde geçmişe alınır; şema veya gerçek veri değiştirilmez.503 okuma ve yükleme tarayıcıda enjekte/bekletilmiş durumlardır. Hız sınırları gevşetilmez; pencereler beklenir. Tek çalıştırma birkaç dakika sürer; test başarısızsa var olan veriyi otomatik silmez.

360/390/768/1024/1440/1920px görselleri ve JSON kanıtları `docs/ui-redesign/previews/appointments-phase3/` içine yazılır. Son uzun ad düzeltmesi aynı RAM oturumunda ilgili24 liste çekimi yenilenerek doğrulandı. `node docs/ui-redesign/previews/appointments-phase3/build-gallery.cjs` başarılı kanıtları kullanır; referans bilgi modalını da çeker, offline HTML ve iki PNG pano üretip galeri/zoom/Escape kabulünü çalıştırır. [Kapsam, tam test sonucu, farklar ve korunma kanıtı](../../docs/ui-redesign/24-appointments-phase3.md). Gerçek SMS/e-posta, production, fiziksel cihaz veya tam WCAG kabulü değildir.

Son PR kabulü için `appointments-v2-final.cjs` mevcut fixture oturumunu RAM nesnesi olarak alan `run(state)` fonksiyonunu sunar; kendi başına dolu DB'yi provision etmez. Aynı test Owner'ıyla normal MFA girişi yalnız yerel/ignored yardımcıda yapılır; anahtar, cookie veya storageState dosyası yoktur. Önce mevcut `appointments-v2.cjs` regression kabulü, sonra final kabulü çalıştırılır. Yeni oluşturulan test randevularında commit sonrası kesilen taşıma/iptal yanıtları, aynı istekle tekrar ve tek gönderim; yeni Pending onayı, SMS kapatma, gerçek400/409 ve altı genişlikte30 güncel ana ekran doğrulanır.360/390/768 için cookie nesnesi diske yazılmadan dokunma emülasyonu bağlamına aktarılır. Başarısızlıkta mevcut veri silinmez; yalnız aynı RAM fixture'ındaki tamamlanmış adımlar korunur. Sonuç `final-acceptance.json` içine yalnız ölçüm/test ID'leriyle yazılır.

## Günlük randevu yönetimi kabulü

`appointments.cjs` yalnız `http://127.0.0.1:9097` üzerindeki ayrı ve boş sentetik kurulum içindir. Güncel uygulama imajı, mevcut migration'ları ve dar `app_user` yetkileri uygulanmış PostgreSQL, Local e-posta modu ve henüz MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` test Owner'ı gerekir. Ana 9080 veya gerçek firma hesabı kullanılmaz. Test randevu/personel/hizmet oluşturur; tekrar için yalnız sentetik kurulum yeniden hazırlanır, ana volume silinmez.

Depo kökünde `node tests/Web.E2E/appointments.cjs` çalıştırılır; öncesinde bu dizinde `npm.cmd ci --ignore-scripts` ile mevcut Playwright bağımlılığı hazırlanır. Test MFA/CSRF, çalışan grupları/filtre/F5, elle oluşturma, kirli gezinme ve çift gönderim kilidi, sunucuda commit sonrası kesilen yanıtın aynı anahtarla tekrarı, taşıma, Pending onay ve iptal/salt okunur geçmişi doğrular. Son iki liste hata örneği kontrollü yanıt enjeksiyonudur; gerçek 401 de doğrulanır. Durum/görüntü kabulü gerçek API ile yapılır; yalnız enjeksiyon sonuçları gerçek 403 kanıtı sayılmaz.

320/390/768/1280 px görüntüleri ve rapor `.local/p04-02/` altına yazılır. Yerel ek kabul gerçek 400/409/429, Staff 403, geçmiş Tamamlandı/Gelmedi, sayfalama ve geri/ileri gecikmesini kapsar; kanıtın sürümü ve sınırları [P04 planında](../../docs/plans/P04.md) kayıtlıdır. Testler üretim, yük veya tam WCAG sertifikası değildir.

## Mevcut gezinme kabulü

Bu test yalnız `http://127.0.0.1:9104` üzerinde `Initialize-AuthV2.ps1` ile hazırlanan ayrı, geçici MT Auth kurulumunu kullanır. Ana uygulamadaki hesap veya veriler kullanılmaz. Test; mevcut şeması uygulanmış boş PostgreSQL, Local e-posta modu, henüz MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` sentetik Owner hesabı ve Chrome gerektirir. Aynı ortama ikinci kez çalıştırmadan önce yalnız test kurulumu yeniden hazırlanır. Üretim parolaları bu dosyaya veya test ortamına girilmez.

Depo kökünden Windows PowerShell:

```powershell
cd tests/Web.E2E
npm.cmd ci --ignore-scripts
npm.cmd test
```

Playwright 1.63.0 geliştirme bağımlılığıdır (Apache-2.0); üretim imajına girmez. Test gerçek CSRF/oturum/API kullanır, sahte yanıt üretmez. Bekleyen kayıt kontrolünde istek geciktirilir, sonra gerçek sunucuya iletilir. Sayfalama için 21 sentetik personel hazırlanırken mevcut hız sınırının pencereleri beklenir. API doğrulama/oturum/yetki/çatışma/hız sınırı hataları da kontrol edilir.

Doğrudan adres, yenileme, geri/ileri, liste sayfasına dönüş, yeni sekme, MFA sonrası dönüş, kirli form ve bekleyen işlem koruması doğrulanır. 320/390/768/1280 px görüntüleri, yatay taşma ve görünür işlem hedefleri/kontrast ölçümleri `.local/url-navigation/browser/` içine yazılır. Kabul raporu gerçek API başarısıyla üretilir; ekran görüntülerinin görsel incelemesi ayrıca yapılır. Bunlar sürümlenmez. Test açıkça izin verilen geçici CI dışında 9080'i kabul etmez.

T04 hizmet/buton kabulü için aynı boş sentetik ortamda depo kökünden `$env:T04_TEST='true'; node tests/Web.E2E/navigation.cjs` çalıştırılır. Bu kip ayrıca kirli formda durum/silme kilidini, durum onayı ve odak dönüşünü, GET ile yenilenen sürümle düzenlemeyi ve 204 sonrası silme/listeden çıkarma akışını doğrular. Görünür buton/ekran bağlantılarının 14 px/600 ortak metni de ölçülür; rapor ve dört genişlik görüntüleri `.local/t04/browser/` altında oluşur.

06.10.2026 mevcut yüzey düzeltmeleri için `$env:T04_TEST='true'; $env:MENU_TEST='true'; node tests/Web.E2E/navigation.cjs` kullanılır. Rapor `.local/menu-login/browser/` içindedir. Seçili grubun tekrar tıklama/Enter ile açılıp kapanması, sağ üst ikon ve mobil odak dönüşü ek olarak doğrulanır. İlk girişte eski buton ölçüleri kullanılır; diğer ekranlarda T04 ortak stili korunur.

Sade menü/sayfalama kabulü için ayrı MT Auth fixture boş olarak hazırlandıktan sonra depo kökünden $env:MINIMAL_TEST='true'; $env:MENU_TEST='true'; $env:T04_TEST='true'; node tests/Web.E2E/navigation.cjs çalıştırılır. Bu kip 21 hizmeti API üzerinden, 12 ek sentetik Staff hesabını yalnız test DB'sinde hazırlayıp beş sayfalama yüzeyi, boyut/ilk/son/F5/geçmiş, geçersiz son sayfa, hizmet taslağı/kayıt/liste dönüşü, dar menü/Escape/etiket ve dört genişliği doğrular. SQL hazırlığı gerçek veri veya ana kurulum kullanmaz; API yanıtı taklit edilmez. Yeni menü/sayfalama metni 500/600/700 ağırlıklarıyla T04 işlem butonlarından ayrıdır. Rapor/görüntüler .local/minimal-navigation/browser/ içindedir.

## V2 Faz 2 — Hizmetler

Depo kökünden `node tests/Web.E2E/services-redesign.cjs` yalnız `http://127.0.0.1:9098` üzerinde ayrı, boş `firma-randevu-mt-services-ui-test` sentetik kurulum içindir. Mevcut şema/uygulama, dar DB yetkileri, Local e-posta modu ve henüz MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` gerekir. Test MFA kurar ve hizmet/personel davet kayıtları oluşturur; tekrar öncesi yalnız sentetik ortam yeniden hazırlanır. Ana8080 ve gerçek firma hesabı kullanılmaz. Test kodu migration veya fixture provision etmez.

Mevcut `tests/Web.E2E` Playwright bağımlılığı ve Chrome kurulu olmalıdır. Onaylı statik prototip ayrıca depo kökünü sunan `http://127.0.0.1:6184/docs/ui-redesign/previews/v2-overhaul/` adresinden erişilebilir olmalıdır.360/390/768/1024/1440/1920px gerçek CRUD/validasyon/sürüm/yetki/modal ve geometri/kontrast kontrol edilir. API hız sınırı pencereleri beklenir; sınırlar gevşetilmez. Okuma500 ve loading kontrollü tarayıcı yanıtlarıdır; diğer başarı/yetki/409/404/400 kontrolleri gerçek API'dir.

84 gerçek durum ve18 prototip görüntüsü/rapor `docs/ui-redesign/previews/services-phase2/` içine yazılır. Kabul başarılı olduktan sonra `node docs/ui-redesign/previews/services-phase2/build-gallery.cjs` offline HTML ve iki PNG panoyu üretip6 genişlik/14 durum/zoom/Escape doğrular. [Kapsam ve sınırlar](../../docs/ui-redesign/22-services-phase2.md). Safari/gerçek cihaz veya tam WCAG sertifikası değildir.

## Faz 2 finalizasyonu — Pagination V2

`node tests/Web.E2E/pagination-v2.cjs` gerçek React bileşenini `http://127.0.0.1:6190/pagination.html` geliştirme sayfasında altı genişlikte doğrular. Mevcut Playwright/Chrome kullanılır; yeni bağımlılık yoktur.0/1/tek/iki/çok sayfa, ilk/orta/son, loading/disabled, cursor, filtre daralması, klavye/focus ve açık/koyu kontrast kapsanır. API veya veri yazımı yoktur. Normal production build bu test HTML'ini giriş olarak almaz.

Mevcut dolu sentetik8098 kurulumu sıfırlanmadan final gerçek API kabulü için `services-final.cjs` hazırdır. Yalnız bu çalışmada oluşturulan test hizmeti değişir; önceden var olan26 hizmetin içerikleri/sürümleri sonunda karşılaştırılır. Başarısızlıkta oluşturulan test ID'si logda bırakılır, mevcut kayıtlar otomatik temizlenmez. Kimlikli çalıştırma yalnız kullanıcı onayıyla hazırlanan `.local/pagination-v2/authenticate.cjs` yardımcısını gerektirir; bu dosya/sırlar Git'e eklenmez. 07.11.2026 kullanıcı yalnız mevcut sentetik hesap için bellek içi MFA girişine açık izin verdi; yardımcı yalnız bu scope içindir. Başka hesap/ortam için aynı iznin var olduğu varsayılmaz. `services-redesign.cjs` önceki boş fixture akışıdır; bu görevde DB reset/provision için kullanılmaz.

`node docs/ui-redesign/previews/services-phase2/build-gallery.cjs --final` yalnız başarılı final report varsa final Hizmetler karşılaştırmasını üretir. Önceki galeri korunur. [Durum, entegrasyon ve sınırlar](../../docs/ui-redesign/23-services-final-pagination-v2.md).


## V2 Faz 4 — İşletme yönetimi

`node tests/Web.E2E/business-v2.cjs` yalnız ayrı `http://127.0.0.1:6193` frontend → `http://127.0.0.1:9100` yerel API için tasarlanmıştır. Önce proxy hedefini ve Docker Compose proje etiketini `firma-randevu-mt-business-v2-test`, DB adını `auth_design` olarak doğrulayın. Main8080 veya production bağlantısı kullanmayın. Yeni sentetik kurulumda mevcut şema, app_user yetkileri, Local e-posta, henüz MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` gerekir. Mevcut gerçek kullanıcı verileri kopyalanmaz. Normal API üzerinden MFA, hizmet/personel, saat ve randevu fixture'ı kurar; yalnız RAM'de oturum tutar. MFA zaten etkinse ilk login beklentisi başarısız olur; hesap/DB'yi kendiliğinden sıfırlamaz.

Faz3 fixture'ı5192 varsayılanını korur ve yalnız5193 yerel hedefi ek olarak kabul eder. Ortak fixture mantığı çoğaltılmaz. Gerçek POST/GET/400/401/403/409, profil taslak onayı, saat sırası/kapalı gün, politika ve uygunluk; altı genişlikte geometri, durumlar ve klavye/kontrast kontrolleri çalışır. Test sonrası sentetik görsel veriler normal örneğe döndürülür. Kontrollü503/loading/uzun metin yanıtları gerçek API regresyonundan ayrı raporlanır.

`node tests/Web.E2E/business-v2-gallery.cjs` mevcut önce/hedef/gerçek PNG'lerini tek HTML ve iki PNG panoya dönüştürür. Görüntüleri yeniden üretmez veya API verisi değiştirmez. Yerel geçici fixture tekrar oluşturulursa tarayıcı kabulünü yeniden çalıştırın; kalıcı MFA/cookie/storageState dosyası üretmeyin. [Kapsam, kontroller ve görsel farklar](../../docs/ui-redesign/25-business-phase4.md).


Faz4 son kabul: gerçek API validasyon/onay ve başarılı kaydetme bildirimleri altı genişlikte görüntülenir;18 ekran klavye/kontrast kontrolü seçili onay yüzeyinin error/warning yüzeyinden ayrılmasını ve disabled durumları da doğrular. `run(state, 'isolation')` yalnız açıkça doğrulanan Windows Docker Desktop npipe/yerel firma-randevu-local8080 için isteğe bağlı manuel kabul işlemidir: test cookie'siyle üç işletme GET ucunun401 dönmesini bekler, yazma yapmaz. Varsayılan CLI bu ana yerel kontrolü otomatik çalıştırmaz. Tarihsel ana DB farkının istemci atfı tam HTTP erişim kaydı olmadığı için belirsizdir; bu test geçmişe dönük atıf kanıtı oluşturmaz.

## V2 Faz 5 — Personel yönetimi

`node tests/Web.E2E/personnel-v2.cjs` yalnız ayrı5194 frontend →9101 API üzerinde YENİ sentetik fixture içindir. Docker hedefinin yerel npipe/Compose `firma-randevu-mt-personnel-v2-test`, DB'nin `auth_design`, proxy'nin8101 olduğunu önce doğrulayın. Mevcut şema ve uygulama rolü yetkileri kurulmuş, Local e-posta ve henüz MFA kurulmamış `owner@example.test` / `Synthetic!Owner123` hesabı gerekir; MFA/oturum yalnız bellekte tutulur. Production veya ana8080 DB verisi kopyalanmaz. Fixture mevcut hesabı sıfırlamaz. Güncel oturumla tekrar çalıştırma, export edilen `run(state, op)` üzerinden yapılabilir.

İşlemler: `visuals` beş ekran × altı genişlikte gerçek API görüntüsü/geometri; `regression` oluştur/ad/atama/saat/durum/silme ve401/403; `availability` yalnız yeni sentetik personelle mesai kesişimi/kapalı gün/geri açma. Mevcut30/dakika staff-management limitine uymak için bekler; limitleri değiştirmez. `node tests/Web.E2E/personnel-v2-edges.cjs` ayrıca84 kontrollü durumun geometri, etiket, görünür odak ve metin kontrastını test eder; API kabulü değildir.

`node tests/Web.E2E/personnel-v2-gallery.cjs --capture-targets` bağımsız hedefleri görüntüler, mevcut önce/hedef/gerçek90 PNG'yi doğrular ve tek HTML + masaüstü/mobil PNG panolarını üretir. Bayraksız kullanım mevcut hedef görüntülerini korur. Önce görüntüleri başlangıç kodunun tarihsel fixture kayıtlarıdır; yeni hedefler bu fazda oluşturulmuş ve görsel onay beklemektedir. `run(state,'isolation')` isteğe bağlı yerel Windows Docker guard'ından sonra test cookie'sinin ana8080'de personel GET uçlarına yetki vermediğini401 ile sınar; yazma yapmaz. Varsayılan CLI ana8080'e erişmez. [Ayrıntılı kapsam ve sonuçlar](../../docs/ui-redesign/26-personnel-phase5.md).

`run(state,'foreign-id')` yalnız korumaları doğrulanan yerel F4 API8100 public katalog/personel listesinden alınan mevcut UUID'nin F5 Owner oturumunda bilgi/hizmet/saat404 olduğunu; F5 cookie'sinin F4 korumalı personel ucunda401 döndüğünü sınar. İki kurulumda da yazma yapmaz. Varsayılan CLI bu ek ortam bağımlı kontrolü otomatik çalıştırmaz.

## V2 Faz6 — Çalışan hesapları ve erişim yönetimi

`access-v2-fixture.cjs` yalnız `http://127.0.0.1:6195` frontend→9102 API, Windows npipe Docker Desktop, Compose `firma-randevu-mt-access-v2-test`, tmpfs `auth_design` DB, `Auth__InstanceId=access-v2-test`, Local identity email ve dış sağlayıcı kimlik bilgisi yokluğu guard'larıyla çalışır. Yeni boş yerel DB'ye mevcut şema/grants ve sentetik Owner kurulmuş olmalıdır. Mevcut MFA'lı hesapta fixture kendiliğinden reset yapmaz. İlk Staff gerçek davet/kabul API'siyle, yoğun liste11 ek sentetik Identity kaydı yalnız yerel SQL ile kurulur; gerçek kullanıcı verisi kopyalanmaz. MFA/token/cookie yalnız RAM'de, trace/storageState dosyası yoktur.

Export edilen `access-v2.cjs.run(state, 'visuals')` tek mevcut yönetim route'undaki dört görevi altı genişlikte gerçek API ile görüntüler. `run(state,'regression')` liste pager, davet e-posta/tek gönderim/iptal/yeniden üretme/kabul, geçersiz-süresi dolmuş-tek kullanımlık kod, hesap durum/onay/oturum iptali, reset manager/complete, rol/CSRF/kurulum sınırlarını test eder. Kodlar JSON/log veya PNG'ye yazılmaz; ekran görüntüleri ayrıca issued alanlarını maskeler. Yalnız mevcut Local/manual teslim akışı kullanılır; gerçek e-posta/SMS gönderimi yoktur. Fixture/tüm yazmalar öncesinde yerel hedef guard'ı çalışır. Mevcut10 istek/5 dakika limitine uyulur; sahte IP veya limit gevşetme yapılmaz.

`node tests/Web.E2E/access-v2-edges.cjs` yalnız kontrollü browser yanıtlarıyla14 durum×6 genişlik geometri,44px mobil hedef, uzun e-posta/20 kayıt, native+inline validation, masked code/busy/error/focus/kontrast kontrolüdür. Gerçek API kabulü değildir. `node tests/Web.E2E/access-v2-gallery.cjs --capture-targets` bağımsız hedefleri görüntüler;72 önce/hedef/gerçek PNG'nin fiziksel genişliğini doğrulayıp HTML ve iki PNG panosu üretir. Hedefler Faz6 içinde oluşturuldu; genel kompozisyon son kabul görevinde kullanıcı tarafından onaylandı. Son gerçek görüntüler ayrıca dört kompakt bölüm kısayolunu içerir. Başlangıç görüntüleri değişiklik öncesi gerçek React ve yalnız sentetik GET yanıtlarıdır. [Scope, API/rol matrisi ve sonuçlar](../../docs/ui-redesign/27-access-phase6.md).

`run(state, 'final-security')` regresyonun oluşturduğu yalnız sentetik `kabul.calisan@example.test` hesabıyla çalışır: dört bölümün odak/kaydırması ve kodun korunması, reset göster/gizle ve mevcut alanı seçerek manuel kopyalama, reload/okuma API'lerinde kod yokluğu, sentetik grant süresi/tek kullanım ve mevcut native mobil drawer klavye/Escape davranışı. Art arda tekrar için mevcut5 dakikalık hız penceresini bekleyin; limiti veya beklenen durumları değiştirmeyin. Son kontrollü görsel hata ve429 denemeleri başarı olarak sayılmaz; başarılı tekrar ayrı `final-security-report.json` içindedir.
## V2 Faz7 — Abonelik ve değişiklik kayıtları

`node tests/Web.E2E/subscriptions-audit-v2.cjs` yalnız YENİ yerel5196 frontend→9103 API, Compose `firma-randevu-mt-subscriptions-audit-v2-test`, tmpfs `auth_design` ve `Auth__InstanceId=subscriptions-audit-v2-test` fixture'ı içindir. Mevcut şema/grants, Local identity email ve henüz MFA kurulmamış sentetik `owner@example.test` hesabı gerekir. Guard npipe/Development/DB-port-kapalı/dış sağlayıcı kimlik bilgisi yokluğunu her SQL öncesinde doğrular. Mevcut MFA'lı DB'yi kendiliğinden resetlemez. Normal MFA API'siyle giriş yapar; yalnız RAM'de oturum tutar.15 dönem/ödeme kaydı yerel SQL fixture'ıdır,24 tanım ve2 davet audit'i normal API'den oluşur. Gerçek ödeme/e-posta/SMS yoktur. Paylaşılan TOTP yardımcısı mevcut Faz6 fixture'ından yeniden kullanılır.

İşlemler export edilen `run(state, op)` üzerinden de çağrılır: `actual` üç görünüm×altı genişlik; `regression` dönem geçmişi/clamp/URL-back, audit cursor/kategori/boyut/odak,401/403, ayrı main cookie reddi ve gerçek boş/dönemsiz/kısıtlı durumlar; `supplemental`320/1280; `filtered` gerçek kategori ve ikinci sayfa görüntüleri. `before` yalnız değişiklik öncesi tarihsel kaynakta üretildi; yeni UI'dan başlangıç kanıtı üretmek için kullanılmaz. Regresyon, append-only ödeme trigger'ına dokunmadan yalnız GUARD'lı geçici fixture'ın SubscriptionPayments/SubscriptionPeriods tablolarını TRUNCATE edip RAM snapshot'ını geri INSERT eder. Mevcut veya production DB için kullanmayın. Geçerli cursor'ın snapshot/category bağı, sıralama ve ortak PaginationV2 korunur. İsteğe bağlı gerçek ayrı-kurulum kontrolü yalnız doğrulanan yerel8080'e GET gönderir ve401 bekler; ana veri okunmaz/yazılmaz.

`node tests/Web.E2E/subscriptions-audit-v2-edges.cjs` commitlemeye uygun tamamen sentetik `controlled-fixture.json` ile72 browser-kontrollü durumdur; gerçek API kabulü değildir. `node tests/Web.E2E/subscriptions-audit-v2-gallery.cjs --capture-targets` üç bağımsız onaysız hedefi görüntüler;54 önce/hedef/gerçek PNG genişliğini doğrular ve tek HTML/iki PNG pano üretir. Bayraksız kullanım hedef ekran görüntülerini korur. Yeni bağımlılık yok. [Kapsam, gerçek API/sır sınırları ve sonuçlar](../../docs/ui-redesign/28-subscriptions-audit-phase7.md).

## V2 Faz8 — Auth

Yalnız yerel Docker Desktop / `firma-randevu-mt-auth-v2-test`, tmpfs `auth_design`, API8104 ve frontend5197 içindir. Ana8080/production kullanılmaz. `auth-v2-compose.yaml` mevcut Phase7 main backend imajını sabitler; backend değişmez, yeni frontend bu daldaki kaynaklardan sunulur. Sentetik kimlik bilgileri fixture sabitleridir; gerçek hesap bilgisi girmeyin. Local mail capture yalnız `.test` alıcı/loopback origin, container özel0700/0600 tmpfs dosyasıdır; SMTP/SMS yoktur.

Önkoşullar: mevcut locked backend build ve repo EF aracı, yerel sabit Docker imajı, Web/E2E paketleri ve Chrome. Repo kökünden `pwsh -NoProfile -File tests/Web.E2E/Initialize-AuthV2.ps1` yalnız boş yeni test DB'sine mevcut migration script/grants uygular ve sentetik Owner kurar. Boş olmayan fixture'ı kendiliğinden sıfırlamaz. `src/Web/node_modules/.bin/vite.cmd --config tests/Web.E2E/auth-v2-vite.config.mjs` ayrı süreçte çalıştırılır. `node tests/Web.E2E/auth-v2.cjs` yeni/MFA'sız fixture içindir; kullanılan hesabı tekrar resetlemez. TOTP/posta proof'u/cookie yalnız RAM'de tutulur. Ratelimit değişmez; kabul on giriş denemesinin mevcut5 dakikalık bütçesini kullanır. Ek gerçek girişler için pencereyi bekleyin, limiti veya IP'yi değiştirmeyin.

`auth-v2-visuals.cjs actual`:13 mevcut React auth durumu×6 viewport; kontrollü sentetik browser yanıtları, gerçek API kabulü değildir. `auth-v2-edges.cjs`:60 hata/loading/validation/kontrast/geometri kontrolü +320/1280 kısa viewport/klavye; gerçek cihaz klavyesi değildir. `auth-v2-gallery.cjs`: eski fotoğraflı `before/`, onaylanmayan sade `simple/`, yeni fotoğraflı `actual/` için234 PNG genişlik doğrulaması, HTML ve iki PNG pano. `target/` önceki sade taslağın tarihsel kaydıdır. `auth-v2-photo.cjs`: altı taze DPR1 oturumunda WebP seçimi/byte eşitliği, mobilde0 gerçek fotoğraf isteği,1440/390 yükleme hatasında form geometrisi/klavye ve iki fallback PNG. Fotoğraf üzerinden LCP veya gerçek cihaz kabulü iddia etmez. `before` yalnız tarihsel başlangıç kaynağı üzerinde üretilir; yeni UI'dan eski ekran kanıtı üretmek için kullanılmaz. `real/`32 görsel gerçek yerel ASP.NET/PostgreSQL + sentetik hesaptır; dolu parola/e-posta/kod ve MFA sırları maskelenir. Trace/storageState veya geçerli URL proof'u yazılmaz. [Kapsam, API/rol matrisi, test ayrımları ve sınırlamalar](../../docs/ui-redesign/29-auth-phase8.md).


Faz8 son kabul ekleri: `node tests/Web.E2E/auth-v2-final.cjs` dört ana ekranda20 yükseklik,13 gerçek Chrome200% zoom, geciktirilmiş fotoğrafın form x/y/genişlik/yükseklik eşitliği ve üç auth rotasında tek fotoğraf isteğini doğrular. İlk toplam CLS ayrıca ölçülür; fotoğraf stabilitesiyle karıştırılmaz. `node tests/Web.E2E/auth-v2-cls.cjs final`52 soğuk/sıcak masaüstü/mobil ölçümünü≤0,1 kapısıyla çalıştırır; `... diagnostics` son rapora Onest/Bricolage400ms ve session-check300ms için6 ayrı tanı ekler ve aynı kapıyı korur. Loopback8105 sentetik HTTP API ve5198 Vite süreçlerini başlatıp finally kapatır. Normal cache testinde request interception yoktur. `auth-v2-visuals.open` externalApi seçeneği yalnız bu kontrollü CLS sunucusunun kullanımı içindir; ürün/gerçek backend bağlantısını değiştirmez. Eski `baseline` raporu0,1006 ile başarısız tarihsel ölçümü korur; son başarılı sonuç yerine kullanılmaz.
