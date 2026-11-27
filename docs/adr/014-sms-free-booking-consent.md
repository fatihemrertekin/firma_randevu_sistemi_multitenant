# ADR-014 — SMS’siz rezervasyon ve gelen WhatsApp izin kanıtı

Durum: kabul edildi; kullanıcı10.11.2026 geçiş uygulamasını ve kapsamı koruyan test uyarlamasını onayladı. ADR-006/007/008/009/010'un SMS şartları güncel ürün için bu kararla değiştirilir; tarihsel kayıt/migration silinmez.

## İhtiyaç ve alternatifler

Rezervasyon SMS veya WhatsApp bağlantısı/izni gerektirmemelidir. Form kutucuğu ve sohbet açma telefon sahibinin kanıtı değildir. SMS OTP’yi sürdürmek kesin ürün kararına aykırıdır. Telefonu doğrulanmış saymak veya kullanıcı adına mesaj göndermek reddedildi. Mevcut Cloud API, worker, ücret/limit, webhook ve yetkilendirme korunur.

## Karar

Tarayıcı32 bayt CSPRNG erişim sırrı üretir; requestKey ve normalize içerikle bağlanır. Sunucu telefon doğrulaması iddia etmeden transaction içinde randevu/blok/audit/erişim/kota yazar. İlk erişim hash'i ve24 saatlik rotasyon creation-proof hash'i saklanır; ham sır yalnız tarayıcı belleğinde/özel bağlantıdadır. Aynı komut mevcut kaydı döndürür; farklı içerik/kanıt reddedilir. Yeni kalıcı telefon/IP/global kota ve mevcut IP limiti, kilitler, GiST çakışma constraint'i, güncel uygunluk ve işletme onayı korunur.

Randevu bearer'ı15 dakikalık tek kullanımlık WhatsApp izin kodu üretebilir. Şifreli challenge randevu, telefon hash'i ve bağlantı nesline bağlıdır. Müşteri kendi hesabından firmanın sahipliği doğrulanmış Business numarasına kodu gönderir. Mevcut raw-body HMAC webhook WABA/phone, kanonik sender/contacts, mesaj zamanı ve tekil sağlayıcı-ID hash'ini denetler. Kanıt yalnız bu randevu için izin verir. Challenge Data Protection amacı Meta tokenından ayrıdır; ayrıca randevu/nesle bağlanır ve nonce hash’i yeniden doğrulanır. Ham mesaj gövdesi saklanmaz; VerifiedAt/provider hash/generation kaydedilir. Eski checkbox izinleri iptal edilir. İzin oluşmadan verilen ret `OptOut` tombstone’udur; olumlu kanıt sayılmaz ve geç gelen kodla aşılamaz.

SMS adaptör/DI/worker/OTP uçları kaldırılır; ortak güvenlik yardımcıları SMS’den ayrılır. Tarihsel tablo ve migration’lar korunur, eski gönderimler iptal/Unknown yapılır ve runtime yazma yetkileri kaldırılır. İleri migration dolu yeni kota/challenge/kanıt/creation-proof verisini silen Down’ı reddeder. Restore bütün erişim/creation-proof/izin/challenge/bağlantı neslini iptal eder. Gönderim kapalı eski arşivlerin offline HMAC doğrulaması bütünlük için korunur.

## Bedel ve sınırlar

Telefon sahipliği rezervasyon anında doğrulanmaz; sahte/başkası adına talepler tamamen önlenemez. Kota, işletme onayı ve çakışma önlemleri azaltır; müşterinin WhatsApp izni ayrı doğrulanır. Tarayıcı belleği kaybolur ve özel bağlantı kaydedilmezse telefonla kurtarma/arama yapılmaz. Kota hash’leri anonim veri sayılmaz; amaçla sınırlı saklama gerekir. Otomatik retention işi bu dilimde eklenmez.

Meta onay/Coexistence/ödeme/tarife/Owner maliyet onayı ve gönderim limitleri her gönderimde geçerlidir. Bilinmeyen ücret uydurulmaz; başka kanala geçiş yoktur. Gerçek Meta ve cihaz kabulü yerel mock kanıtından ayrıdır. Uçuşa geçmiş dış çağrı iptal edilemez; Unknown otomatik yeniden gönderilmez. SMS’li eski binary rollback’i ancak ayrı uyum kabulü, gönderim kapıları kapalı ve SMS ağ çıkışı engelli halde değerlendirilebilir.
