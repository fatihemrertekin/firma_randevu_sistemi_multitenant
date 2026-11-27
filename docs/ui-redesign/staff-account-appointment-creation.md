# Çalışan hesabıyla randevu oluşturma

Paket 3, MFA oturumunda hem `AppointmentRead` hem `AppointmentCreate` verilen Staff hesabına mevcut yeni randevu formunu açar. Staff hesabını bir personel kaydına bağlama koşulu yoktur. Owner ve Staff aynı sunucu kayıt akışından geçer. Kayıt transaction'ı, hesabı kilit altında doğrular ve Staff izinlerini tekrar okur.

| Uç | İşlev |
| --- | --- |
| `POST /api/appointments/` | Mevcut randevu oluşturma akışı. Kayıt ve mükerrer yanıt, telefon alanını geçerli izne göre döndürür. |
| `GET /api/appointments/availability` | Mevcut kurallarla uygun saatler. |
| `GET /api/appointments/creation-services` | Aktif hizmetlerin formda gereken seçim bilgileri. |
| `GET /api/appointments/creation-services/{id}` | Güncellenen hizmetin süre, fiyat ve sürüm bilgisi. |
| `GET /api/appointments/creation-staff?serviceId=...` | Seçilen aktif hizmeti veren aktif personel. |

Form, katalog izinlerinden bağımsız bu uçları kullanır. İzin yönetimi, bekleyen randevu oluşturma için kullanılan ayrı uç, iptal, taşıma, durum değişimi, Excel ve yönetim işlemleri Owner yetkisindedir.

## Denetim ve şema

Yeni `StaffCreated` denetim türü, Staff hesabının gerçek kimliğiyle randevuya bağlanır. Owner'ın `Created` ve mevcut geçmiş olayları korunur. Değişiklik kayıtlarında iki işlem farklı etiketle gösterilir. Hedef, müşteri adı veya telefon yerine randevunun kimliğini içerir.

EF migration mevcut audit türü kısıtını genişletir. Temiz veritabanına 41 migration ve 40 → 41 geçişi izole PostgreSQL'de doğrulandı. Geri dönüş, Staff oluşturma geçmişi varsa işlemden önce durur. Bu kayıtlar oluştuğunda şema geri dönüşü yerine geçmişi koruyan ayrı bir sürüm planı gerekir.

## Kabul kanıtları

Dar WebKit ölçümünde uzun hizmet seçeneği, sayfanın kaydırılabilir genişliğini 320 px'ten 452 px'e çıkarıyordu. Seçim kontrolü sınırlandı. Aynı senaryo 320 px olarak ölçüldü ve gerçek API'ye bağlı form 320/390 px'te yatay taşma olmadan açıldı.

- [Staff formu, 390 px](previews/staff-access-package-3/staff-form-390.png)
- [Staff formu, 1440 px](previews/staff-access-package-3/staff-form-1440.png)
- [Telefon doğrulama hatası ve klavye odağı, 390 px](previews/staff-access-package-3/staff-validation-390.png)
- [WebKit, saat seçimi, 390 px](previews/staff-access-package-3/webkit-staff-390.png)

Ekranlar, ayrı Docker Compose ağı üzerindeki gerçek ASP.NET Core ve sentetik veriden alındı. Fiziksel mobil cihaz ve ekran okuyucu kabulü açık. Üretim migration ve dağıtım kararı ayrı tutulur.
