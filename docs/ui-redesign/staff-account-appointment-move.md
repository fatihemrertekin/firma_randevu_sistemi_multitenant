# Çalışan hesapları Paket 5 — Randevu taşıma ve yeniden atama

Çalışan hesabı, bağlı olduğu işletmede yetki verilen işlemleri yürütür. Personel kaydıyla eşleşme gerektirmez. Staff için MFA tamamlanmış olmalı ve aşağıdaki işlemlerin tümünde `AppointmentRead` bulunmalıdır. İzinleri işletme sahibi verir veya değiştirir. İzin değişikliği açık oturumları geçersiz kılar.

| İşlem | Owner | Staff |
| --- | --- | --- |
| Tarihi veya saati değiştirme | Evet | `AppointmentReschedule` |
| Aynı tarih ve saatte başka personele atama | Evet | `AppointmentReassign` |
| Zaman ve personeli birlikte değiştirme | Evet | Her iki işlem izni |
| İlk taşıma yanıtında ve tekrar yanıtında müşteri telefonu | Evet | `CustomerPhoneRead` |

## API ve veri

- `GET /api/appointments/{id}/move-availability` yetkiye göre mevcut personeli veya mevcut başlangıç saatini sınırlar. Personel değiştirme izni tek başına varsa API en fazla randevunun mevcut saatini döndürür.
- `GET /api/appointments/{id}/move-staff` randevudaki hizmete atanmış aktif personeli sayfalayarak gösterir. Kapsamı kimlik, ad ve aktifliktir. Personel veya hizmet yönetimini açmaz.
- `POST /api/appointments/{id}/move` MFA, CSRF, abonelik, randevu sürümü, uygunluk ve çakışma denetimlerini kullanır. Hesap ve izinler transaction içinde yeniden okunur. Gerekli izinler kilitli randevu ile istek karşılaştırılarak belirlenir. Tekrarda ilk işlemin başlangıç bilgileri ve hesabın güncel izinleri kullanılır.
- Gerçek aktör audit kaydında kalır. Değişiklik Kayıtları ekranı işletme sahibi ve çalışan işlemlerini ayırır. Yeni işlemlerde önceki ve sonraki personel ile İstanbul saati gösterilir. Personel adları güncel kayıttan çözümlenir ve eski taşıma kayıtları mevcut bilgilerle gösterilir. Denetim görünümü müşteri telefonu içermez.
- WhatsApp zamanlaması mevcut transaction içinde eşitlenir. Yeni saatteki işler güncellenir. Yalnız personel değiştiğinde aynı saat için yeni iş oluşturulmaz. Önceden işlenmiş gönderim geçmişi korunur. Başlamış bir dış çağrı sonradan geri alınamaz.

## Migration ve geri dönüş

`StaffAppointmentMoveAudit` taşıma komutuna iki nullable alan ekler ve yeni audit türünü tanımlar. Eski komutlar ve audit kayıtları korunur. Yeni taşıma geçmişi oluştuğunda downgrade veri silmeden reddedilir. Yeni şema ve önceki sürümün imajıyla geri dönüş uyumu ayrıca dağıtım aşamasında değerlendirilir.

## Görsel kanıt

Görüntüler iki ayrı yerel PostgreSQL kurulumu ve gerçek ASP.NET Core API ile çalışan V2 arayüzünden alınmıştır. Hesaplar ve müşteri kayıtları sentetiktir.

- Zaman değişikliği [390 px](previews/staff-access-package-5/zaman-chromium-390.png) ve [1440 px](previews/staff-access-package-5/zaman-chromium-1440.png)
- Sabit saatte yeniden atama [320 px WebKit](previews/staff-access-package-5/personel-webkit-320.png) ve [390 px WebKit](previews/staff-access-package-5/personel-webkit-390.png)
- [İki izinli taşıma formu](previews/staff-access-package-5/iki-izin-chromium-1440.png) ve [Değişiklik Kayıtları](previews/staff-access-package-5/denetim-chromium-1440.png)

Chrome 320, 390, 768 ve 1440 px ile WebKit 320 ve 390 px genişliklerinde kontrol edildi. Klavye ile saat seçimi, görünür odak, taşıma sonucu ve yatay taşma denetlendi. Fiziksel iPhone ve ekran okuyucu kabulü açıktır.
