# WhatsApp Hatırlatmaları — ekran taslağı

09.11 taslağı10.11.2026 kullanıcı tarafından onaylandı ve gerçek uygulamaya taşındı. Durum: yerel görsel/API kabulü ve P12 regresyon kapanışı tamam; gerçek Meta/yayın kapıları açıktır. Bu yüzey mevcut V2 işletme ayarlarına ektir; Faz8 auth kaynaklarını değiştirmez. Mode: Operate. Görsel kaynak: mevcut [DESIGN](../../DESIGN.md), `tokens.css`, BusinessSettings ve ManagementLayout. İlk Impeccable context, `docs/PRODUCT.md`yi yanlışlıkla bulamadı; mevcut ürün belgesi doğrudan okundu, yeni ürün veya görsel kimlik icat edilmedi.

Araç ayrıca DESIGN.md ile `.impeccable/design.json` arasında güncellik farkı bildirdi. Devam eden Faz8'e ait ortak sistem ve sidecar bu görevde değiştirilmedi; görsel kaynak doğrudan mevcut token/bileşenlerdir.

- Amaç: Owner'ın kendi WhatsApp hesabını bağlaması, izinli randevuların zamanını yönetmesi ve gönderim sonucunu incelemesi.
- Ana işlem: önce “WhatsApp hesabını bağla” ile SDK/state hazırlığı, sonra doğrudan tıklamayla “Meta penceresini aç”; gerekli kontroller tamamlanınca “Ayarları kaydet”.
- Bilgi sırası: bağlantı ve eksikler → açık/kapalı/zaman → şablon → adet/tahmini maliyet → sayfalı gönderim geçmişi.
- Mobil: aynı okuma sırası, tek sütun; geçmiş satırı etiketli blok olur. İşlemler minimum44×44;320 px taşmasızlık hedefi.
- API: [P12 uç ve yetki tablosu](../plans/P12.md#meta-bağlantısı-ve-api-sözleşmesi); Owner ayarları ve mevcut misafir sonuç bağlantısında ayrı izin gerçek API'ye bağlıdır. OTP/kimlik uçları korunur; gerçek Meta kabulü yapılmadı.
- Durumlar: ilk bağlantı yok, bağlantı sürüyor/yarım/hatalı/uygun değil, hazır/kapalı/açık, token iptali, şablon/ödeme eksik, loading, boş/hatalı geçmiş ve belirsiz teslim. Gerçek API başarısından önce başarı gösterilmez.

## Kompozisyon

Mevcut bordo kabuk ve nötr çalışma yüzeyi korunur. Masaüstünde ana ayar yüzeyi ile daha dar şablon/maliyet açıklaması yan yana; geçmiş tam genişlikte altta. Yeni WhatsApp yeşili teması, dekoratif grafik veya yapay performans metrikleri yoktur. Maliyet/adet metin halinde; fiyat bilinmiyorsa “Hesaplanamıyor” görünür. Kaydet, bağlantı kaldırma ve özellik kapatma ayrı anlamlarını korur.

İlk ekran “Bağlı değil / Hatırlatmalar kapalı” durumudur. Hesap bağlanmadan zaman tercihleri okunabilir; etkinleştirme hazır olma koşullarına bağlıdır. Sağlıklı bağlantıda24 saat/2 saat/her ikisi native radio; açma tercihi native checkbox. Kapatınca başlamamış işler iptal; başlamış mesaj geri alınmış gibi sunulmaz. Bağlantı kaldırmada onay, odak dönüşü ve çift gönderim kilidi uygulandı.

Şablon örneği ve bütün geçmiş değerleri açıkça taslak/sentetik olarak işaretlidir. Galerinin durum sekmeleri yalnız önizlemeyi değiştirir; Meta SDK, fetch veya API çağrısı yoktur. Bağla/kaydet düğmeleri gerçek işlemi taklit etmez. Taslak screenshot'ı ürün/Meta/gerçek API kabulü değildir.

## API/hata ve izin yüzeyleri

401 oturum yenileme;403 Owner/MFA yetkisi;400 alan yanında doğrulama;409 sürüm/bağlantı/şablon/ödeme eksikliği;429 sunucu Retry-After ile bekleme. Yanıt kaybında önce güncel GET; tekrar bağlama/kaydetme kör POST değildir. Token veya ham Meta hata gövdesi UI'a taşınmaz.

Uygulamada izin, doğrulanmış misafir sonuç bağlantısında önceden işaretlenmemiş randevuya özel tercihle alınır; mevcut rezervasyon iletişim/OTP akışı değiştirilmez. Hatırlatma detay bağlantısı yalnız randevu bilgisini ve açık POST ile izin geri almayı sağlar. Lead bazlı gönderim durumu Owner geçmişindedir. İzin aydınlatması gerçek işletmenin mevcut hukuki metniyle tamamlanmalıdır; sahte bir uygunluk bağlantısı eklenmez.

## İnceleme ve kabul sınırı

[Etkileşimli taslak](previews/whatsapp-reminders/index.html), [masaüstü PNG](previews/whatsapp-reminders/preview-1280.png), [mobil PNG](previews/whatsapp-reminders/preview-390.png). `capture.cjs` dört genişlikte bütün taslak durumlarında taşma ve gerekli içerik assertion'larını çalıştırır; sonuç `preview-report.json`. Görsel incelemede bilgi önceliği, token uyumu, metin uzunluğu ve mobil sıra değerlendirilir. Gerçek API, izin/rol, ekran okuyucu,200% metin ve Meta acceptance sonraki uygulama kapılarıdır.

Kompozisyon ve geniş regresyon10.11 onaylandı. [Gerçek API masaüstü](previews/whatsapp-reminders/real/settings-1280.png), [mobil](previews/whatsapp-reminders/real/settings-390.png), [200% metin](previews/whatsapp-reminders/real/text-200.png) ve [tarayıcı raporu](previews/whatsapp-reminders/real/report.json) sentetik veri/Kestrel/PostgreSQL/fake Meta kullanır.320/390/768/1280 taşma,44px hedef, gerçek API ile yalnız gönderimi kapatıp bağlantıyı koruma, kaldırma onayından vazgeçme, odak dönüşü/klavye ve200% kabulü geçti. Desktop44px hedef ve200% sütun çökmesi yalnız bu yüzeyde düzeltildi; ortak token/bileşen/auth kaynakları aynı kaldı. Kaynakta gerçek sentetik durum sekmesi yoktur. Ayrıntılı görev/test/geri dönüş ve Meta açık kapıları [P12](../plans/P12.md) içindedir.

[Müşteri izni](previews/whatsapp-reminders/real/consent-390.png) ve [hatırlatma detayı](previews/whatsapp-reminders/real/view-320.png) dört genişlikte ayrıca yakalandı. Randevu sonucu önce, izin sonra; seçim varsayılan boş. Gerçek API kaydetme/geri alma ve tokensız ret geçti. Ajan bu görüntüleri de inceledi; ek yüzeyler mevcut tipografi/kontrol ve44px hedeflerle uyumludur. Aynı sekmede tekrar bağlantı açılışında token temizliği de doğrulandı.
