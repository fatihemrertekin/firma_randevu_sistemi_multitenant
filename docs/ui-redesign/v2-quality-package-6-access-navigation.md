# V2 kalite paketi 6 — Çalışan erişimlerinde bölüm dönüşü

P2-04, Çalışan erişimleri ekranındaki mevcut dört bölüm kısayoluna dönüş yolunu tamamlar. Çalışan daveti, bekleyen davetler ve sıfırlama kodu kartlarının sonunda “Bölüm kısayollarına dön” eylemi bulunur.

## Davranış ve tasarım

- Eylem mevcut ghost Button ile sunulur ve dış tıklama hedefi 44 px yüksekliğindedir. Mobil ve masaüstünde kart sonundaki ikincil konumdadır.
- Eylem, “Erişim bölümleri” olarak adlandırılmış gezinme alanına görünür odak taşır. Sonraki Tab ilk kısayola ulaşır. Kaydırma payı mevcut yönetim üst çubuğu token’ını kullanır.
- Dönüşler form dışındadır, URL’yi değiştirmez, API isteği başlatmaz ve e-posta, alıcı onayı veya bekleyen teslim kodunu temizlemez. Formların işlem sürerken kilitlenmesi ve rotadan çıkıldığında kod temizliği mevcut davranışı izler.
- Bölümün odak ve kaydırma mantığı AccessManagement içinde kalır. Davet ve sıfırlama panelleri aynı mevcut düğmeyi kendi sonlarına yerleştirir.

## Kabul

[320 px önce/sonra](previews/v2-quality-package-6/320.png) · [390 px önce/sonra](previews/v2-quality-package-6/390.png) · [1440 px önce/sonra](previews/v2-quality-package-6/1440.png)

- Chrome 157 ve gerçek WebKit 26.6 ile iki React üretim derlemesinde 38 koşu. Chrome 320, 390, 768, 1440 px ve tarayıcının gerçek %200 yakınlaştırması. WebKit 320 ve 390 px mobil profil.
- Yeni derlemede 39 dönüş. Üç hedefin görünür odağı, ilk kısayola Tab, e-posta ve onayların korunması, 44 px yükseklik, erişilebilir düğme adı, değişmeyen URL/API trafiği ve yatay taşma denetlendi. Sabit üst çubuk testinde kısayol grubu hiçbir koşuda kapanmadı.
- Chrome CLS kontrollü eş koşullarda en yüksek 0,079012 → 0,078970. Eş koşullardaki en büyük artış 0,000573. Gerçek %200’de her iki derleme 0. WebKit sürümü CLS ölçüm kaydı sağlamadı. Anlık 503 ve ilk yükleme aynı kareye denk geldiğinde değişken sıçrama önceki derlemede de görüldü. Ayrı 750 ms gecikmeli 503 tekrarlarında tutarlı sonuç alındı.
- Davet ve sıfırlama, yalnız loopback sentetik API ile mevcut istek ve teslim alanları üzerinden doğrulandı. Typecheck, lint, build ve erişimle ilgili 73 frontend testi geçti. İlgili testler rol, işlem sırasında kilit ve rota değişiminde teslim kodunun temizlenmesini kapsıyor.
- Impeccable tasarım taraması bulgu üretmedi. Ponytail incelemesi tek geri dönüş işleyicisi, mevcut Button ve dar kapsamı doğruladı.

Yerel Docker/8080 gerçek API smoke testi açık. Fiziksel cihaz ve gerçek ekran okuyucu denenmedi. Tarayıcı erişilebilirlik ağacı, odak ve klavye davranışı doğrulandı. Mevcut PostCSS ve paket boyutu uyarıları devam ediyor.
