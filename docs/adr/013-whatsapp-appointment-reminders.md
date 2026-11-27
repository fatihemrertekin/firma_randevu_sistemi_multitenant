# ADR-013 — WhatsApp randevu hatırlatmaları

10.11.2026 · Kabul: kullanıcı ekran ve geniş regresyon kapsamını onayladı; gerçek Meta aktivasyonu bu kararın kapsamında değildir.

## İhtiyaç

İşletmenin kendi numarasıyla, varsayılan kapalı, yalnız WhatsApp üzerinden24/2 saat hatırlatması; doğrulanmış bağlantı, şablon, ödeme/tarife, müşteri izni ve mükerrer önleme. Eski SMS hatırlatma modeli tek iş ve sabit3 saat CHECK'iyle OTP bütçesine bağlıdır.

## Alternatifler

Eski tabloyu değiştirerek iki kanalı aynı bütçede işletmek, geçmiş ve OTP sözleşmesini etkiler. Ayrı scheduler/Redis/servis gereksiz operasyon yükü getirir. WhatsApp Web otomasyonu resmî yetkilendirme ve güvenlik gereksinimlerini karşılamaz.

## Karar

WhatsAppSettings/Consents/Jobs/Attempts/DeliveryEvents eklemeli tabloları ve mevcut AppointmentReminderWorker süreç döngüsü kullanılır. Mevcut beş randevu transaction çağrısı WhatsApp açıkken yeni planlayıcıya yönlenir; eski SMS geçmişi tutulur, production DI kaydında SMS hatırlatma sağlayıcısı kapalıdır. SMS OTP ve kimlik e-postası aynıdır. Bir kurulum bir firma; ayrı DB ve Data Protection application name/anahtar kapsamı devam eder.

İş kimliği randevu + başlangıç UTC + lead dakikadır. Aynı saate dönmek eski gönderimi/iptal edilmiş işi yeniden yaratmaz. Gönderim başlatma ve ücret rezervasyonu kalıcıdır; dış HTTP transaction dışındadır. Provider HTTP kabulü teslim değildir; webhook teslimi uzlaştırır. Belirsiz cevap veya lease kaybı otomatik tekrar üretmez. İptal ile başlamış dış çağrı arasında mutlak geri alma/ exactly-once garantisi verilmez.

Meta doğrudan ödeme hazırlığı ve tarife için panelin yazamadığı, firma/WABA/phone bağları, kanıt referansı, decimal üst fiyat, para birimi, resmî kaynak ve sonlu geçerlilik taşıyan sunucu dosyası kullanılır. Bu bir yönetici doğrulama kaydıdır, Meta API'sinin ödeme hesabını otomatik doğruladığı iddiası değildir. Kanıt yenilendiğinde Owner maliyet onayı yenilenir. Otomatik fatura tahsilatı veya ortak kredi hattı yoktur.

Müşteri, mevcut doğrulanmış randevu erişim bağlantısından önceden seçilmemiş ayrı izin verir. İzin geri alma tekrar güvenlidir; Owner onay uyduramaz. Hatırlatma mesajında ayrı süreli, hash doğrulamalı detay/izin geri alma capability bulunur; randevuyu iptal/değiştirme yetkisi vermez. Token fragment'ten bellek içine alınır ve history'den kaldırılır.

## Bedel ve açık kabul

Yeni tablolar, kısıt/grant ve restore iptal adımları bakımı gerektirir. Coexistence ve tarife/ödeme kanıtı güncelliği işletim sorumluluğudur. Meta doküman erişiminin429 ile sınırlı olması ve gerçek hesap yokluğu nedeniyle gerçek Embedded Signup/token değişimi, App Review, Coexistence, webhook aboneliği ve şablon URL davranışı manuel kabul kapılarıdır. Mock başarı bunları kanıtlamaz. Ayrıntı ve kanıt [P12](../plans/P12.md) içindedir.
