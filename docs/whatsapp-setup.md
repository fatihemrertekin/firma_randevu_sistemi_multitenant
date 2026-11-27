# WhatsApp kurulumu ve manuel kabul

Bu rehber kurulumun yapıldığı iddiası değildir. Görev kapsamında gerçek Meta hesabına bağlanılmadı, mesaj gönderilmedi, ücret oluşmadı ve production değiştirilmedi. Kod varsayılan kapalıdır. Yerel mock kabulü, App Review veya gerçek Coexistence kabulü yerine geçmez.

## İşletme ve Meta hazırlığı

1. Her firma için ayrı uygulama kurulumu/DB, Auth InstanceId ve Data Protection anahtarlarını koruyun. Ortak App Secret birden çok kurulumda kullanılıyorsa bu sırrın ele geçirilmesinin etki alanını değerlendirin; ayrı firma DB'si bunun etkisini ortadan kaldırmaz.
2. Resmî Meta uygulaması ve uygun Tech Provider/partner statüsü, App Review/advanced access, Facebook Login for Business ve Embedded Signup configuration hazırlayın. Gerekli izinleri güncel Meta paneli/dokümanıyla doğrulayın. Ürün içine gerçek hesap bilgilerini veya token kopyalamayın.
3. Firmanın kendi Business Portfolio kimliğini `WhatsApp__BusinessId` olarak belirleyin. Sunucu WABA `owner_business_info.id` ve WABA'nın phone_numbers listesini doğrular; frontend'in bildirdiği ID tek başına yetki değildir. Erişim token'ı frontend'e dönmez; firma DP anahtarıyla DB'de korunur.
4. Coexistence destekleyen WhatsApp Business App numarasıyla resmî Business App onboarding akışını kullanın. UI `featureType=whatsapp_business_app_onboarding` ister; sunucu Cloud API + Business App bilgisini tekrar kontrol eder. Uygunluk doğrulanmayan hesapta gönderim kapalıdır. Ayrı uygun Business Platform numarası bir alternatiftir; bu sürümde Coexistence kapısı otomatik atlanmaz. Mevcut numarayı taşımadan veya uygulama hesabını silmeden Meta desteğiyle uygun kurulumu netleştirin.
5. Meta'da firma WABA'sı için doğrudan ödeme hesabını kurun; ortak FirmaRandevu kredi hattı yoktur. Vergi, sağlayıcı farkı veya fatura sorumluluğu uygulamadaki tahminden çıkarılamaz. Aylık abonelik ödemesi farklı süreçtir.

## Şablon ve domain

`firma_randevu_hatirlatma`, `tr`, `UTILITY` adayı:

> Merhaba {{1}}, {{2}} işletmesindeki randevunuz {{3}} tarihinde saat {{4}} için planlanmıştır. Randevu detaylarınızı aşağıdaki bağlantıdan görüntüleyebilirsiniz.

Parametreler müşteri/firma adı ve işletmenin saat bölgesindeki tarih/saat. URL butonu “Randevuyu görüntüle”; URL `https://FIRMA-DOMAIN/hatirlatma/{{1}}`. Dinamik suffix randevu-job ID ve fragment erişim kanıtıdır. HTTPS origin kurulumun sahibi olduğu domain olmalıdır. Şablonun URL fragment davranışını, Meta link önizleme ve istemci açılışlarını gerçek kabulde doğrulayın. Mevcut iptal token'ını yeniden üretmeyin veya boşa düşürmeyin. Meta'nın kategori ve onay kararı garanti değildir.

Meta SDK yalnız Owner bağlantıyı başlatınca yüklenir. Proxy/CSP uyguluyorsanız yalnız ihtiyaç duyulan `connect.facebook.net`, resmî Facebook Login popup ve mesajlaşma origin'lerine izin verin; wildcard veya unsafe-inline eklemeyin. OAuth callback/izinli domain/configuration eşleşmesini gerçek hesap kabulünde test edin. Popup engellenmesi/yarım bağlantı hatırlatmayı açmaz; on dakika tek kullanımlık state yeniden başlatılmalıdır.

İlk tıklama SDK/state hazırlığını yapar; “Meta penceresini aç” ikinci doğrudan tıklamada popup'ı başlatır. İstemci `FINISH` ve `FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING` olaylarını kabul eder; kod ve varlık olayı birlikte gelmeden başarı üretmez. Coexistence yalnız WABA döndürürse sunucu sahipliği doğrulayıp **yalnız tam olarak bir numara varsa** numarayı çözer. Çoklu/sayfalı belirsiz listede ilk numarayı seçmez; bağlantı kapalı kalır. Bu durumda Meta akışından açık numara kimliği dönmesi veya firmanın tek numaralı uygun WABA yapılandırması gerekir. [Resmî Coexistence rehberi](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users) ile hesabın güncel Embedded Signup sürümü, tamamlanma verisi ve varsa zorunlu eşitleme adımlarını gerçek kurulumda doğrulayın. Bu oturumda Meta rehberinin doğrudan erişimi429 verdi; güncel hesap uygunluğu doğrulanmış sayılmaz. Ürün sohbet/kişi geçmişi içe aktarmaz.

## Webhook

Firma HTTPS domain'inde `/api/whatsapp-reminders/webhook`: GET challenge için rastgele en az32 karakter verify token; POST için raw-body HMAC SHA256 ve X-Hub-Signature-256. Doğrulama token'ını access log query string'ine yazmayın. Mesaj durumları WABA + phone ID + provider ID/opaque correlation ile mevcut işe bağlanır; başka firmanın payload'ı yan etki üretmez. Gelen sohbet/mesaj geçmişi saklanmaz. Bağlantı tamamlanırken bu kurulumun HTTPS callback'i `override_callback_uri` ve firma verify token'ı ile WABA aboneliğine yazılır; alanlar [Meta'nın resmî Business SDK kaynağında](https://github.com/meta/facebook-python-business-sdk/blob/main/facebook_business/adobjects/whatsappbusinessaccount.py) doğrulandı. Ortak Meta uygulaması kullanıldığında her WABA'nın kendi kurulumuna ulaşmasını gerçek hesap kabulünde ayrıca doğrulayın.

Abonelik önce normal `subscribed_apps` kaydı, sonra firmaya ait callback override olarak iki çağrıyla kurulur. Her iki cevap doğrulanmadan bağlantı tamamlanmaz. Meta App Dashboard'daki webhook ürün/alan izinleri ve doğrulama adresi gerçek kurulumda ayrıca tamamlanmalıdır.

API kabulü `Accepted`, webhook teslimi `Delivered` veya `Read`; timeout/çökme `Unknown`. Unknown için tekrar gönder düğmesi yoktur. Meta'daki kayıtla manuel uzlaştırma gerekebilir. API'de limit (429) en fazla3 kez kontrollü denenir;5xx kesin red sayılmaz. Gecikmiş/tekrar webhook yeni mesaj yaratmaz.

## Ödeme/tarife kanıtı ve runtime

[Environment örneği](../deploy/.env.whatsapp.example) uygulamanın runtime environment'ıdır; Compose dosyası otomatik aktarmıyor. Coolify Dockerfile build kullanımı için build arg yerine runtime ayarı gerekir; bu görev Coolify yapılandırmadı.

[Doğrulama dosyası örneği](../deploy/whatsapp-readiness-review.example.json) özellikle geçmiş tarih ve sıfır fiyatla geçersizdir. Yönetici Meta ödeme hesabını ve güncel resmî tarife üst sınırını gerçekten inceleyip şu alanları doldurur: kurulum InstanceId, WABA/phone, dahili ödeme inceleme referansı (kart bilgisi içermez), kontrol/sona erme zamanı, Türkiye pazarı (`TR`), `UTILITY`, decimal üst fiyat, ISO para birimi ve resmî tarife URL'si. Dosyayı repo dışında, uygulamaya salt okunur mount edin. En çok31 gün geçerli olabilir; ekranda gösterilen tarife sürümü kayıt sırasında değişmişse409 döner. Yeni tarife kanıtı Owner'ın yeni maliyet onayını gerektirir. UI'daki “ödeme doğrulaması” bu yönetici kanıtını ifade eder; otomatik Meta billing API kanıtı değildir.

Başlangıçta iki kapı da false. Yalnız ayrıca yetkili gerçek kabulde `WhatsApp__Enabled=true` ile bağlantı açılır. Onaylı şablon/bağlantı/ödeme-tarife hazır olmadan Owner enable409 alır. Dispatch ayrıca true olmadıkça dış gönderim başlamaz. Onaylanan tarife içeriğinin SHA256 özeti ayarda saklanır; doğrulama tarihi aynı bırakılsa bile dosya değişikliği gönderimi durdurur. Panelden güncel durum yüklenip yeni maliyet onayı verilmelidir. Gönderim adet ve tutar tavanları, belirsiz denemelerin rezervasyonları dahil DB'de korunur. Para birimi aynı ay içinde değişirse eski-yeni tutarlar kur uydurularak toplanmaz; gönderim kapalı kalır.

Depolama ve tavanlar dört ondalıklıdır. Doğrulanmış birim üst fiyat daha hassassa üst tahmin **yukarı** yuvarlanır (örnek:0.00633→0.0064); bütçe rezervasyonu aynı gösterilen üst fiyatı kullanır. Bu, doğrulanmış tarifeden türetilen ihtiyatlı üst sınırdır; fatura fiyatı değildir.

## Müşteri izni ve veri

Rezervasyon SMS veya WhatsApp gerektirmez. Sonuç bağlantısına sahip müşteri ayrı WhatsApp bölümünden15 dakikalık izin kodu hazırlayabilir. Bu işlem yalnız challenge oluşturur; izin veya gönderim oluşturmaz. Kod `RANDEVU IZIN <tek-kullanımlık-kanoniksır>` mesajıyla firmanın sahipliği doğrulanmış Business numarasına yönlenir. Müşteri mesajı kendi WhatsApp hesabından bizzat göndermelidir. Sohbet bağlantısını açmak veya form onayı yeterli değildir. İzin durumu yenilendiğinde yalnız sunucunun doğruladığı sonuç gösterilir.

Meta webhook'ta `messages` alanına abonelik ve gelen metin/contacts verisi gereklidir. Callback raw-body HMAC doğrulamasından sonra WABA/phone ID, `messages.from`, `contacts.wa_id`, mesaj ID/zamanı ve nonce'ı denetler. Gönderen numara, randevudaki normalize telefonla ve challenge ile aynı olmalıdır. Yanlış numara/hesap/bağlantı nesli, gecikmiş mesaj, tüketilmiş/süresi dolmuş kod veya iptal/geçmiş randevu izin oluşturmaz. Kodun iletilmesi veya yanlış numarayla rezervasyon yapılması yanlış numaraya izin vermez. İzin kaydı v2 `WhatsAppWebhook` kaynağı, sağlayıcı-ID hash'i ve doğrulama zamanını taşır; ham gelen metin saklanmaz. Bu mekanizma global telefon doğrulaması değildir.

İzin yoksa rezervasyon sürer, mesaj işi oluşmaz. İzin geri alınınca bekleyen işler iptal; uçuşa geçmiş belirsiz işler Unknown olur. Geri alınan mevcut izin o randevuda yeniden açılamaz. Gelen geçerli mesaj işletme hatırlatmaları kapalıyken kanıt olarak alınabilir; Owner hatırlatmaları etkinleştirmedikçe gönderim yapılmaz. Owner müşterinin yerine izin veremez. Eski checkbox izinleri P13 migration'ında iptal edilir.

`PublicBooking__AccessEnabled=true` yeni sürüm varsayılanıdır; SMS anahtarı/OTP şartı yoktur. Bu erişim özelliğinin ayrıca kapalı tutulduğu kurulumda müşteri sonuç/izin bağlantısı çalışmaz. Ürün için müşteri erişimi açık, WhatsApp feature/dispatch başlangıçta kapalı tutulur.

Gerçek hesapla ayrı manuel kabul: firmanın doğrulanmış Business numarasının `wa.me` hedefini, Meta'nın kanonik gönderici/contacts alanlarını ve saniye timestamp'ini; aynı/yanlış numara, link açıp mesaj göndermeme,15 dakika aşımı, webhook tekrarı ve izin geri almayı gerçek cihazlarda doğrulayın. Bu çalışma bunları yalnız imzalı sentetik webhook ile test eder. Gerçek webhook panel aboneliği, hesap uygunluğu ve istemci davranışı mock testle kanıtlanmış sayılmaz.

Randevu ve telefon Meta'ya aktarıldığı için işletmenin aydınlatma, saklama/silme, veri işleyen sözleşmeleri ve yurt dışı aktarım mekanizması gerçek kullanımdan önce tamamlanmalıdır. Bu rehber hukuki uygunluk kanıtı değildir. Erişim/Meta token'ını loglamayın. Süreli mesaj bağlantısının korumalı payload'ı başlangıçtan24 saat sonra worker tarafından temizlenir; durum/maliyet kayıtları ayrıca amaçla sınırlı saklanmalıdır.

## Migration, kapatma ve geri dönüş

P12/P13 migration’ları eklemelidir; WhatsApp yeni kurulum ayarı kapalıdır. P13 iki migration ile atomik erişim creation-proof, kalıcı rezervasyon kotası ve webhook izin kanıtını ekler; eski SMS tablolarını silmez. `deploy/app-user-grants.sql` minimum yeni tablo yetkilerini içerir. Yeni migration yalnız yetkili hedefte ayrı migration rolüyle uygulanır; bu görev production veya ana8080 DB'sinde uygulamadı. Yeni şemada önceki binary yeni tabloları görmezden gelir; eski SMS hatırlatmalarının eski binary'de açılmaması için eski reminder dispatch config'i de kapalı tutulmalıdır.

Hatırlatmaları kapatmak numara/token bağlantısını korur. Bağlantıyı kaldırmak token'ı siler ve Meta aboneliğini kaldırmayı dener; uzak sonuç başarısızsa UI bunu açıklar. Business App ve numara silinmez. Başlamış dış çağrı iptal edilemez; belirsiz sonuç tekrar gönderilmez. Yeniden açma geçmiş/iptal edilmiş işi canlandırmaz; sadece gelecekteki yeni uygun işler planlanır.

Rollback: dispatch/özelliği kapatın, başlamamış işleri iptal edin, eklemeli tabloları koruyarak önceki binary'ye dönün. Dolu teslim/izin/bağlantı verisi varsa Down reddedilir. Restore'da `deploy/Invalidate-RestoredPublicAccess.sql` WhatsApp token/state/bağlantı nesli/izinleri iptal eder; eski yedek eski izni etkinleştiremez. Yeniden bağlantı ve güncel müşteri/harcama kanıtı olmadan tekrar açmayın.

## Kabul komutları

Yerel backend sınıfı: `dotnet run --project tests/Server.Tests --no-build -- -class Server.Tests.WhatsAppReminderTests -class Server.Tests.MetaWhatsAppCloudApiTests`. Gerçek tarayıcı kabulü için önce web build, sonra aynı komutta `WHATSAPP_BROWSER_ACCEPTANCE=1`; PowerShell: `$env:WHATSAPP_BROWSER_ACCEPTANCE='1'`. Bu test yalnız loopback Kestrel + sentetik PostgreSQL + DI fake Meta kullanır ve dış browser ağını reddeder. Playwright/Chrome için `tests/Web.E2E` bağımlılıkları kurulu olmalıdır. Görseller `docs/ui-redesign/previews/whatsapp-reminders/real/` altındadır. Statik sekmeli galeri ürün arayüzüne dahil değildir.

P12 temel kaydı [P12](plans/P12.md), SMS’siz geçiş ve güncel regresyon sonuçları [P13](plans/P13.md) içinde tutulur. Gerçek Meta hesabı, izinleri, Coexistence, abonelik, ödeme ve gerçek cihaz mesaj teslimi halen manuel/dış kabul kapılarıdır.


## Ayrı harici kurulum kontrol listesi

Bu kutular tamamlanmış değildir. GitHub CI başarısı Meta/production yetkisi vermez; gerçek bağlantı/mesaj/ücret için kullanıcının sonraki ayrı onayı gerekir.

- [ ] İşletmenin kendi Business Portfolio/WABA/numara sahipliği ve hesap yöneticisi yetkisi doğrulandı; başka firmanın/yazılımcının ortak numarası seçilmedi.
- [ ] Resmî Meta App, gerekli izinlerin App Review/advanced access durumu, uygun Tech Provider/partner ve Facebook Login for Business/Embedded Signup configuration hesabın güncel panelinde teyit edildi. Gerekli izinlerin adları/erişim düzeyleri o hesap için kontrol edildi; varsayılan hazır sayılmadı.
- [ ] WhatsApp Business App numarası için resmî Coexistence uygunluğu doğrulandı. Business App kullanımı/numara korunuyor; uygun olmayan hesapta kapı zorla atlanmıyor. Zorunlu eşitleme/onboarding adımları Meta paneliyle netleştirildi.
- [ ] Firmaya ait HTTPS domain, geçerli sertifika, AllowedHosts/proxy, PublicOrigin ve OAuth izinli/callback domainleri eşleşiyor; CSP yalnız gerekli resmî origin’leri kapsıyor.
- [ ] Uygun sabit Graph API sürümü ve runtime AppId/ConfigurationId/BusinessId/AppSecret/verify token salt yetkili sır kasasında hazır; sır repo/frontend/loga yazılmıyor.
- [ ] Firma callback’i /api/whatsapp-reminders/webhook için GET doğrulaması ve raw-body HMAC POST, messages aboneliği ve WABA callback override panelde/hesapta doğrulandı. Çok firmada her WABA yalnız kendi kurulumuna yönleniyor; query verify token access loga yazılmıyor.
- [ ] Türkçe UTILITY şablonu, doğru parametreler ve firma randevu URL butonu Meta tarafından onaylandı. Gerçek cihazda fragment, önizleme ve link davranışı ayrıca kabul edildi.
- [ ] İşletmenin doğrudan Meta ödeme hesabı ve ödeme sorumluluğu doğrulandı. Güncel TR/UTILITY tarife/para birimi/üst fiyat ve kaynak tarihli salt okunur readiness review sağlandı; bilinmeyen ücret uydurulmadı.
- [ ] Owner şart ve olası ücretleri görüp güncel tarife sürümüne maliyet onayı verdi; mevcut zaman seçenekleri, günlük/aylık adet ve maliyet limitlerini kaydetti. Bağlantı kurmak tek başına hatırlatma etkinleştirmiyor; feature ve dispatch başlangıçta kapalı.
- [ ] Veri sorumluluğu, aydınlatma/saklama/silme ve yurt dışı aktarım değerlendirmeleri gerçek veriden önce tamamlandı. CI veya bir onay kutusu bu incelemelerin yerine sayılmadı.
- [ ] Ayrı mesaj/ücret onayından sonra yalnız yetkili test cihazlarıyla gelen nonce/sender/contacts eşleşmesi, yanlış numara/hesap/nonce,15dk aşımı, tekrarlı/sırasız webhook, izin geri alma, token hatası ve disconnect kabulü yapıldı. Link açıp mesaj göndermemek izin oluşturmadı; rezervasyon WhatsApp yokken de çalıştı.

10.11.2026 kaynak kontrolü: [resmî fiyatlandırma sayfası](https://whatsappbusiness.com/products/platform-pricing/) erişilebildi; ücretin alıcı pazarı/kategoriye göre değiştiği belirtiliyor. Bu kontrol hesaba ait birim fiyat/ödeme doğrulaması değildir; sayfadan sabit ücret koda alınmadı. [Resmî Coexistence rehberi](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users) ve [webhook rehberi](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/overview) doğrudan erişimde429 verdi. Bu yüzden güncel hesap izinleri, uygunluk ve sürüm kabulü yukarıdaki açık manuel kapılar olarak tutuluyor.
