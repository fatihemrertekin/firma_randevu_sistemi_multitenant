# Staff randevu durum işlemleri

Paket 4, mevcut randevu ayrıntısında işletmenin yetkilendirdiği Staff işlemlerini açar. Staff ve hizmet veren personel kayıtları bağımsızdır. Her işlem, tamamlanmış MFA oturumu, `AppointmentRead` ve kendine ait izni gerektirir.

| Staff izni | Mevcut POST ucu | Geçerli durum |
| --- | --- | --- |
| `AppointmentConfirm` | `/api/appointments/{id}/confirm` | Süresi dolmamış bekleyen kayıt |
| `AppointmentCancel` | `/api/appointments/{id}/cancel` | Süresi dolmamış bekleyen kayıt veya başlamamış onaylı kayıt |
| `AppointmentComplete` | `/api/appointments/{id}/complete` | Başlamış onaylı kayıt |
| `AppointmentNoShow` | `/api/appointments/{id}/no-show` | Başlamış onaylı kayıt |

Onay ve iptal diyalogları, sürüm kontrolü, CSRF, abonelik ve idempotency kuralları ortak akışta çalışır. Hesap ve izinler işlem transaction'ında tekrar doğrulanır. Yetki iptali açık Staff oturumunu geçersiz kılar. Durum ve tekrar yanıtlarında telefon alanı ayrıca `CustomerPhoneRead` gerektirir. Taşıma, yeniden atama, dışa aktarma, mesaj ayarları ve yönetim uçları Owner yetkisindedir.

## Denetim ve migration

Yeni Staff denetim türleri gerçek hesabı, randevu kimliğini ve işlem türünü korur. Owner'ın mevcut türleri aynen saklanır. Değişiklik kayıtları iki aktör grubunu ayrı etiketlerle gösterir ve müşteri telefonu içermez. Migration, mevcut audit kısıtına dört Staff türünü ekler. Bu türlerden kayıt varsa önceki şemaya dönüş denetim geçmişini korumak için reddedilir.

## Görsel kabul

- [Yalnız onay yetkisi, 390 px](previews/staff-access-package-4/onay-390.png)
- [Yalnız onay yetkisi, 1440 px](previews/staff-access-package-4/onay-1440.png)
- [İptal diyaloğu ve Vazgeç odağı, 390 px](previews/staff-access-package-4/iptal-diyalog-390.png)
- [WebKit onay diyaloğu, 390 px](previews/staff-access-package-4/webkit-onay-390.png)

Görseller izole ASP.NET Core ve PostgreSQL üzerinde sentetik verilerle üretildi. Fiziksel cihaz ve ekran okuyucu kabulü açık.
