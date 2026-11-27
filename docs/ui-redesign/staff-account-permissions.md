# Çalışan hesabı izinleri

Paket 1, işletme sahibinin davet sırasında izin seçmesini ve hesabın izinlerini daha sonra değiştirmesini sağlar. Personel kaydı ile giriş hesabı bağımsızdır. Her kurulum tek işletmenin uygulamasını, veritabanını ve oturum anahtarlarını kullanır. İzin sınırı çalışan hesabıdır.

## Yetki matrisi

| İşlem | Owner | Staff için gerekli izin | Paket |
| --- | --- | --- | --- |
| Çalışan davet etme, izin düzenleme, hesabı pasifleştirme ve yeniden açma, sıfırlama kodu üretme | MFA ile | — | 1 |
| Kendi parolasını ve MFA kurtarma kodlarını yönetme | Mevcut MFA kuralları | Kendi hesap güvenliği, işlem gerektiriyorsa MFA | 1 |
| Günlük ve haftalık ajanda, işletmenin bütün personelleri, filtre ve randevu detayı | Mevcut erişim | `AppointmentRead` | 2 |
| Personel listesi, detay, hizmet ilişkileri ve çalışma programı | Mevcut erişim | `PersonnelRead` | 2 |
| Hizmet listesi, detay, fiyat ve süre | Mevcut erişim | `ServiceRead` | 2 |
| Randevudaki tam müşteri telefonu | Mevcut erişim | `AppointmentRead` ve `CustomerPhoneRead` | 2 |
| Yeni randevu, formda gerekli uygun personel/hizmet ve saat seçimi | Mevcut kurallar | `AppointmentRead` ve `AppointmentCreate` | 3 |
| Bekleyeni onaylama | Mevcut kurallar | `AppointmentRead` ve `AppointmentConfirm` | 4 |
| İptal veya bekleyen talebi reddetme | Mevcut kurallar | `AppointmentRead` ve `AppointmentCancel` | 4 |
| Tamamlandı veya Gelmedi olarak işaretleme | Mevcut kurallar | `AppointmentRead` ve sırasıyla `AppointmentComplete` veya `AppointmentNoShow` | 4 |
| Tarih veya saat değiştirme | Mevcut kurallar | `AppointmentRead` ve `AppointmentReschedule` | 5 |
| Personel değiştirme | Mevcut kurallar | `AppointmentRead` ve `AppointmentReassign`. Tarih veya saat de değişiyorsa iki işlem izni birlikte gerekir. | 5 |
| Yapılandırma, hizmet/personel yazma, denetim ekranı, abonelik, mesajlaşma, Excel dışa aktarımı ve toplu müşteri verisi | Yalnız Owner | — | Mevcut sınırlar |

Paket 1 tüm izin adlarını kaydeder. Operasyon uçları ve menüler Paket 2–5 kapsamında ilgili izinle birlikte açılır. Randevu işlemleri ve tam telefon görüntüleme ajanda okuma iznine bağlıdır. Uygunluk seçimlerinde gereken sınırlı veri, ileride randevu oluşturma/taşıma uçları üzerinden sağlanır. Tam personel veya hizmet yönetim erişimi ayrı izin olarak kalır. Reddetme mevcut iptal davranışıyla karşılanır.

## Paket 1 sözleşmesi

- `POST /api/staff-invitations/` izin dizisini kabul eder. Önceki istemciler alanı göndermezse boş izin yazılır. Kilit altındaki davet kabulü, geçerli davet koduna bağlı izinleri aynı işlemde yeni AppUser’a aktarır. Boş veya eski davetler yeni hak kazandırmaz.
- `GET /api/staff-accounts/` hesapla birlikte izinleri sayfalar. `POST /api/staff-accounts/{id}/permissions` yalnız MFA ile giriş yapmış Owner’a açıktır. CSRF, hedef hesabın rolü ve sürümü, Owner oturumu ve hesap kilitleri doğrulanır. Aynı izin dizisini yeniden kaydetme ek kayıt oluşturmaz. Gerçek değişiklik Staff güvenlik damgasını yeniler ve eski oturumun sonraki isteği reddedilir.
- `GET /api/auth/me` yalnız etkin doğrulayıcıya ve tamamlanmış MFA oturumuna sahip Staff kullanıcısına etkin izin listesini verir. Staff kendi hesabı için mevcut TOTP kurulumunu ve kurtarma kodu akışını kullanır. Owner kurtarma e-postası ve Owner işlem politikaları mevcut sınırlarla devam eder.
- Owner’ın mevcut Değişiklik kayıtları görünümü, ilk atama ve düzenlemeyi aktör, hedef ve zamanla gösterir. Önceki ve yeni izin kümeleri eklemeli tabloda saklanır. Pasifleştirme mevcut denetim kaydını kullanır.
- İzin adları açık bir listeyle ve sabit bit değerleriyle doğrulanır. Gelecekte yeni değerler eklenebilir. Var olan bitlerin anlamı korunmalıdır.
- Migration sırası eski şemadan sonra `StaffAccountPermissions` ile devam eder. Yeni hesap tablosu AppUser’a yabancı anahtarla bağlıdır. Boş kayıt etkin izin vermez. Şema, izin geçmişi oluştuğunda geri migration’ı reddeder. İmaj değiştirme aracı farklı migration geçmişlerini güvenli biçimde reddetmeye devam eder. Dağıtım ve geri dönüş planı, izin ve denetim kayıtlarını koruyacak biçimde ayrıca onaylanmalıdır.

## Sonraki PR kapıları

| Paket | İçerik | Kabul kanıtı |
| --- | --- | --- |
| 2 | Ajanda, randevu detayı, personel ve hizmet okuma uçlarının işlem bazında açılması. Ortak Owner grup politikaları yerinde kalır. | İzinli/izinsiz iki Staff, doğrudan URL/API, MFA ve oturum iptali, ayrı işletme, boş/hatalı liste ve sayfalama, maskeli/tam telefon yanıtları ve Owner gerilemesi. |
| 3 | Randevu oluşturma ve yalnız bu işlem için dar seçim verisi. | İzin, geçersiz saat, çakışma ve mükerrer istek, abonelik kuralı, işlem yapan Staff denetim kaydı, PostgreSQL ve gerçek tarayıcı. |
| 4 | Onay, iptal, Tamamlandı ve Gelmedi için ayrı işlem kontrolleri. | Her geçiş için izin ve zaman matrisi, tekrarlanan ve eşzamanlı istekler, CSRF, aktör kaydı ve Owner eşdeğerliği. |
| 5 | Tarih/saat ve personel değişiminin ayrı izinlerle açılması. | İzinli ve izinsiz birleşik değişiklik, uygunluk/çakışma, sürüm kontrolü, eski hatırlatma güvenliği ve aktör kaydı. |
| 6 | Birleşik güvenlik ve işletme izolasyonu kabulü. | Ayrı PostgreSQL kurulumları, eski oturumlar, diğer işletmeden kimlik/nesne kullanımı, parola ve MFA kurtarma, rol sınırları, uçtan uca görsel ve erişilebilirlik kabulü. |

Her yazma paketinde mevcut randevu geçmişi ve işlem aktörü aynı teslim içinde doğrulanır. Paketler hedefli GitHub CI ve ayrı inceleme ile teslim edilir.

### Sonraki paketlerin mevcut bağlantıları

- Paket 2, `/yonetim/randevular` ve randevu detayı için `GET /api/appointments/`, `GET /api/appointments/week` ve `GET /api/appointments/{id}` uçlarını ele alır. Personel filtresi için işin gerektirdiği dar kimlik ve ad listesi gerekir. Tam personel okuması `/yonetim/personel` altında `GET /api/staff-members/`, `/{id}`, `/{id}/services` ve `/{id}/hours` ile sınırlanır. Hizmet liste ve ayrıntısı `/yonetim/hizmetler` altında `GET /api/services/` ve `/{id}` kullanır.
- Paket 3, `/yonetim/randevular/yeni` için `GET /api/appointments/availability` ile `POST /api/appointments/` ve `/pending` uçlarını değerlendirir.
- Paket 4, detay ekranındaki `POST /api/appointments/{id}/confirm`, `/cancel`, `/complete` ve `/no-show` uçlarını ayrı izinlerle korur.
- Paket 5, `/yonetim/randevular/{id}/tasi` için `GET /api/appointments/{id}/move-availability` ve `POST /api/appointments/{id}/move` işlemlerini kapsar. İzin kararı, eski ve istenen değerler kilit altında karşılaştırılarak verilir.

## Paket 1 kabul kanıtı

- Gerçek ASP.NET Core ve PostgreSQL, iki ayrı sentetik kurulum. Temiz kurulum 40 migration ile tamamlandı. 39→40 geçişinde 55 mevcut tablonun verisi korundu. Eski aktif Staff hesabı ve eski davet boş izinle taşındı. Temiz ve yükseltilmiş şema ile uygulama rolü izinleri eşleşti. İzin geçmişi bulunduktan sonra geri migration reddedildi ve veriler aynı kaldı.
- Gerçek React üretim derlemesinde iki ayrı Staff hesabına farklı izinler, MFA öncesi ve sonrası izin yanıtı, CSRF, işletmeler arası oturum ve hesap sınırı, Owner denetim görünümü, izin değişimi ve pasifleştirmede açık oturumun iptali doğrulandı.
- Chromium’da 320, 390, 768 ve 1440 px genişliklerinde geometri, etiketler, klavye ve görünür odak kontrol edildi. Yeni mobil denetimlerin dokunma hedefi en az 44 px. 390 px ilk yüklemede ölçülen CLS 0,000000. Fiziksel cihaz ve ekran okuyucu kabulü açık.
- Görseller sentetik hesap ve gerçek yerel API ile alındı. [Davet 320](previews/staff-access-package-1/davet-320.png), [Davet 390](previews/staff-access-package-1/davet-390.png), [Davet 768](previews/staff-access-package-1/davet-768.png), [Davet 1440](previews/staff-access-package-1/davet-1440.png), [Düzenleme 390](previews/staff-access-package-1/duzenle-390.png), [Düzenleme 1440](previews/staff-access-package-1/duzenle-1440.png), [Denetim 1440](previews/staff-access-package-1/denetim-1440.png), [Staff güvenliği 390](previews/staff-access-package-1/staff-guvenlik-390.png).
