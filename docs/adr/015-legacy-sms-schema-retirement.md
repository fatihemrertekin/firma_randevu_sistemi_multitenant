# ADR-015 — Eski SMS şemasının kaldırılması

P13, SMS/Netgsm gönderimini ve rezervasyon OTP'sini kaldırdı. Eski kuyruk, bütçe, doğrulama ve sağlayıcı geçmişi yedi tabloda kaldı. Bunları güncel modelde tutmak restore, yetki ve testlerin artık kullanılmayan şemaya bağlı kalmasına yol açıyor.

## Karar

`20261110201338_RemoveLegacySmsInfrastructure`, `BookingVerifications`, `BookingSmsJobs`, `BookingVerificationQuotaEvents`, `BookingSmsPeriods`, `BookingSmsBudgetPolicies`, `BookingSmsAttempts` ve `AppointmentReminderJobs` tablolarını ve `guard_appointment_reminder_history()` fonksiyonunu kaldırır. Kaldırma, tabloya ait indeksleri, kısıtlamaları ve tetikleyiciyi de kapsar. Dış bağımlılık işlemi durdurur. Geçmiş migration ve Designer dosyaları korunur. Temiz kurulum tarihsel zinciri uygular ve 39. migration sonunda aynı şemaya ulaşır.

## Geçiş ve geri dönüş

Önce doğru firmanın 38 migration tabanını ve doğrulanmış DB, anahtar ve konfigürasyon yedeğini kontrol et. Yazıcılar kapalıyken aynı release'ten, `20261110100257_PublicBookingCreationProof` ile `20261110201338_RemoveLegacySmsInfrastructure` arasında EF Core SQL üret. İncelenmiş ileri SQL'i ve [uygulama rolü yetkilerini](../../deploy/app-user-grants.sql) kontrollü migration oturumunda uygula. Grants dosyası yalnız kalan tabloları hedefler. Uygulamayı açmadan önce 39 migration, kalan tabloların bütünlüğü ve `app_user` haklarını doğrula.

Commit sonrasında eski SMS satırları geri getirilemez. `Down` bu nedenle reddedilir. Uyumlu imajla devam et veya ileri düzeltme yap. Restore gerekiyorsa ayrı hedefte provadan sonra veri kaybı ve aradaki müşteri yazılarının uzlaştırılması için açık onay al. Otomatik restore yoktur. Eski şifreli SMS/HMAC arşivleri oluşturuldukları sürümün araçlarıyla ele alınır. Üretimde bu silici migration uygulama başlangıcında çalışmaz.
