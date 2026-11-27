# Hesap ve Güvenlik V2

Mode: operate

Bu mevcut yönetim sayfası ilk bakışta kurtarma e-postasını, MFA durumunu ve kalan kod sayısını gösterir. Parola değiştirme ile MFA kurtarma kodu yenileme farklı işlemlerdir. Masaüstünde yan yana başlar. Mobilde parola kartı önce gelir.

MFA durumu mevcut oturumdan okunur. Owner e-posta doğrulaması ve kod sayısı mevcut yetkili uçlardan gelir. Sunucudan alınamayan değer belirsiz olarak gösterilir. Staff yalnız yetkili durum ve işlemleri görür.

Parola hatası ilgili alanla ilişkilendirilir. Kod yenileme uyarısı eski kodların geçersizleşmesini, bütün oturumların kapanmasını ve kodların bir kez görünmesini işlem öncesi açıklar. Kodlar mevcut tek kullanımlık gösterim ekranında sunulur.

Yeni servis veya veri alanı yoktur. Mevcut oturum, CSRF, e-posta doğrulama ve kurtarma kodu akışı korunur. Görsel ve teknik kabul için sentetik önce/hedef/React panoları, klavye ve geometri ölçümleri, tarayıcı durum testleri ve izole PostgreSQL regresyonları kullanılır.
