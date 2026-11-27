# GÖREV 4 — Görsel mimari önerisi ve onay kapsamı

07.11.2026 · **Tasarım/prototip hazır; görsel onay bekliyor.** Bu belge üretim tasarımının değiştiği anlamına gelmez. Çalışma dalı `codex/v2-overhaul-prototypes`; uygulama kaynak başlangıcı `0097bc4`. [Canlı prototip](http://127.0.0.1:5184/), [önce/sonra](http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/comparison.html), [yerel giriş ve komutlar](previews/v2-overhaul/README.md).

## Ürün ve route gerçeği

[Mevcut50 envanter kaydı](02-page-inventory.md) yeniden kullanıldı. [Doğrulama çıktısı](previews/v2-overhaul/route-verification.json), gerçek [routes.ts](../../src/Web/src/app/routes.ts) modülünü Node'un TypeScript desteğiyle çalıştıran27 somut ana uygulama yolu örneğini kaydeder; hepsi mevcut resolver ile eşleşti. **50 ekran/durum kaydı,50 ayrı URL değildir.** Kimliğin bazı durumları, sayfa içi paneller ve beş rezervasyon adımı aynı URL içinde yaşar.

- Owner: [ManagementLayout](../../src/Web/src/app/ManagementLayout.tsx) içinde MFA/Owner/Staff birleşimiyle mevcut yetki kontrolü; yönetim ekranları. Staff yalnız izinli hesap/güvenlik yüzeyini görür. Yeni bir Admin rolü oluşturulmaz.
- Misafir: [App](../../src/Web/src/App.tsx) → [PublicBooking](../../src/Web/src/features/public-booking/PublicBooking.tsx); `/randevu`, sonuç ve erişim/iptal durumları.
- Operatör: [OperatorApplication](../../src/Web/src/features/subscription-operator/OperatorApplication.tsx) ayrı origin, kimlik DB/cookie ve kendi root yüzeyini kullanır. Normal menüye `/operator` eklenmez.
- `/` ve `/yonetim` bir dashboard değildir; mevcut Owner işletme bilgisi/Staff hesap yönlendirmesi korunacak. Prototipin Hizmetler ile açılması yalnız görsel inceleme kolaylığıdır.
- Referanstaki dashboard, müşteri CRUD, gelir/memnuniyet grafiği, bildirim merkezi, sosyal giriş, açık kayıt ve ay görünümü mevcut özellikmiş gibi eklenmedi. Haftalık ürün, [WeeklyAppointments](../../src/Web/src/features/appointments/WeeklyAppointments.tsx) içindeki gün adetleri + seçilen gün gündemidir; kaynak takvimi veya sürükle-bırak değildir.

API ve korunacak davranışların dosya bazlı asıl kaynağı02 envanteridir. Buradaki taslak hiçbir endpoint, DTO, rol veya veri modeli değişikliği önermez.

## Direction contract — önerilen, henüz onaylanmamış

**THESIS:** İşletme sahibi önce günlük işi, sonra işletme tanımlarını, en son erişim/hesabı tarar. Yeni deneyim; kompakt kabuk, okunabilir liste ve işe göre değişen form/özet düzenidir.

**OWN-WORLD:** Kullanıcının bordo/kömür navigasyon, açık nötr çalışma yüzeyi, kırmızı ana işlem, Bricolage/Onest kararları korunur. Renk sayfa sınırlarını ve seçimleri anlatır; grafik/3D/glow ile doldurulmaz.

**STORY:** Kullanıcı bulunduğu görevi, kayıt durumunu ve yapabileceği ana işlemi ilk bakışta görür. Hizmet listesi bir katalog çalışma alanıdır; form ve geri alınması zor işlemler ayrıdır. Gün/hafta aynı randevu ürününün iki okuma biçimidir.

**FIRST VIEWPORT:** Masaüstünde15rem koyu navigasyon,64px asgari topbar, en çok80rem içerik; başlık yanında tek ana işlem. Mobilde44px menü/hesap hedefleri, native drawer ve tam genişlikte tek akış. Formlar52rem sınırı ve19rem yan panelle kontrollüdür; bunlar yalnız prototip token önerileridir.

**FORM:** Kullanıcının referansı ve ayrıntılı brief'i yönü belirledi. Yeni rastgele estetik seçimi yapılmadı. Concept-seed denemesi ürün belgesini kökte aradığı için `NO_PRODUCT_MD` ile durdu; gerçek ürün otoritesi `docs/PRODUCT.md` olarak elle okundu. Tohum/otomatik yön seçimi yapılmış sayılmaz.

**FINISH:** unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance.

Bu aşamada DESIGN.md **değiştirilmez**: öneri onaylanmadı ve üretim ekranları dönüştürülmedi. Contract'ın DESIGN.md/ekran brief'lerine aktarılması görsel onay ve gerçek uygulama kabulü sonrasıdır. Yeni raster üretilmedi; mevcut gerçek uygulama görüntülerinin kaynağı [before-provenance](previews/v2-overhaul/before-provenance.json), yeni ekranlar HTML/CSS render kanıtıdır.

## Bilgi mimarisi ve kabuk

Menü artık eski İşletme/Ekip/Hesap sırasının boyanmış hali değildir:

| Grup | Ekranlar | Neden |
| --- | --- | --- |
| Günlük iş | Randevular, Hizmetler, Personel | En sık tekrarlanan çalışma görevleri birlikte |
| İşletme | Bilgiler, Saatler, Rezervasyon ayarları | Uygunluğu etkileyen tanımlar aynı bölgede |
| Erişim ve hesap | Çalışan erişimleri, Hesap/güvenlik, Abonelik | Yetki ve hassas işlemler günlük kayıttan ayrı |
| Alt yardımcı alan | Değişiklik kayıtları | Denetlenebilir geçmiş doğrudan erişilebilir |

Topbar büyük “Randevu” başlığını tekrar etmez; konum, onaylı işletme adı, mevcut hesap e-postası/rolü ve hesap erişimini taşır. Ad/soyad veya avatar fotoğrafı API'de varmış gibi eklenmez. Arama/bildirim zili yoktur. Mobil tam metin hesap alanı yerine erişilebilir isimli hesap düğmesi ve bilgi penceresi vardır. Navigasyon/çıkışın mevcut kirli/bekleyen işlem koruması gerçek uygulamada korunacaktır; bu prototip kimlik doğrulama veya güvenlik katmanı değildir.

## İlk onay seti: dokuz görünüm

| Taslak | Kompozisyon ve değişiklik | Korunacak gerçek davranış |
| --- | --- | --- |
| Hizmetler | Kapalı liste yüzeyi, ortak kolon ritmi, kırılmayan ücret/süre, metinli durum badge'i; mobil satır düzeni | Mevcut sayfa/sayfa boyutu ve Düzenle. Desteklenmeyen arama/filtre yok |
| Hizmet oluşturma | Kontrollü genişlik; ad tam satır, süre/ücret iki kolon; aynı action bar | ServiceEditor validasyon, fiyat ayrıştırma, çift gönderim ve taslak koruması |
| Hizmet düzenleme | Bilgi formu ve yayın/silme yan paneli ayrı; mobilde panel aşağıda | Güncel sürümü yükleme,409, aktif/pasif/silme ayrı onay; kaydı bulunamadı durumunda başka hizmet gösterilmez |
| Günlük randevular | Kompakt tarih/gün-hafta/çalışan satırı; çalışan başlıkları ve zaman+kimlik+durum gündemi | Gün/çalışan query'si, sayfalama, durum ve ayrıntı, listede gereksiz telefon yok |
| Haftalık | Yedi günün adetleri, seçili günün tek gündemi; mobilde7 gün erişilebilir | Mevcut veri modeli; ay görünümü ve drag-and-drop eklenmez |
| Yeni randevu | Hizmet/zaman ve müşteri bölümleri; masaüstü yan özet, mobilde altta; uygunluk boşluğu açık | Sıralı bağımlılıklar, güncel slot, aynı idempotency anahtarı ve409 taslağı |
| Giriş | Fotoğraflı eski sol form/sağ hero yerine bordo marka alanı ve kontrollü sağ form; mobil tek form | Aynı e-posta/parola/rememberMe/dönüş ve kanal kullanılabilirliği |
| MFA | Aynı auth ailesinde tek kod alanı ve kurtarma alternatifi; parola/secret uydurulmaz |202 sonrası sunucu ikinci adımı, OTP/recovery ayrımı, kod temizliği |
| Rezervasyon | Koyu müşteri kabuğu, beş adım, seçilebilir hizmet/çalışan ve net zaman; mobil önce | Hizmet→çalışan→zaman→asgari iletişim→telefon doğrulama. Gönderim kapalı mesajı, sahte başarı yok |

Normal/boş/loading/hata varyasyonları,0/1/20 kayıt ve uzun içerik seçicileri galeriye dahildir. Üst tasarım değerlendirme şeridi ürüne taşınmayacak. Yeni prototipin buton/alan şablonları HTML'dir; mevcut React bileşenlerini kullandığı **iddia edilmez**. Yalnız çalışan token/font kaynakları doğrudan okunur.

Personel, işletme/hesap/erişim/abonelik/audit ekranları ve operatörün bütün durumları bu ilk dokuz görüntüye sıkıştırılmadı. Bunlar [mimari/faz planı](18-overhaul-implementation-plan.md) ve mevcut50 envanter kaydında kapsanır. Menüdeki faz açıklaması pencereleri tamamlanmış sayfa değildir. İlk set bütün ürünün yeniden tasarımının tamamlandığı anlamına gelmez.

## Mevcut uygulamayla somut fark

[Karşılaştırma](previews/v2-overhaul/comparison.html), Hizmetler, düzenleme, günlük/yeni randevu ve giriş için aynı genişlikte önce/sonra sunar. Mevcut görüntüler gerçek API ile daha önce alınmış sentetik kabul görüntüleridir; yeni bir canlı ürün testi olarak sunulmaz. Hizmet/auth/kabuk kaynak eşliği dosya bazında doğrulandı; tarih/kayıt sayısı estetik ölçüt değildir.

- Marka ve navigasyon artık üstte büyük başlık + beyaz yan menü yerine görev gruplu koyu kabuğa bağlı.
- Hizmet bilgileri dağınık satırlar yerine aynı kolon ritminde; ücret/süre tek parça. Durum ile ana aksiyon ayrılıyor.
- Düzenleme formu sınırsız yataya yayılmıyor; yayın/silme işlemi form kaydından ayrı. Ücretsiz fiyat açıklaması ilgili alanın altında.
- Mobil tarih/çalışan satırı iki düzenli sırada; kartta zaman sütunu daha kompakt. Uzun adlar doğal büyüyor.
- Girişin anlatı/form yönü, fotoğraf bağımlılığı ve mobil markalama değişiyor; kimlik sözleşmesi korunuyor.

## Kullanıcıdan beklenen görsel karar

1. Koyu kabuk, menü grupları, kompakt hesap alanı ve mobil drawer yönü.
2. Hizmet listesi ve form/yayın-silme ayrımı; liste/form yoğunluğu.
3. Günlük/haftalık gündem, auth ailesi ve koyu rezervasyonun aynı görsel aileye ait olması.

Onay, bu dokuz taslağın görsel yönü içindir; henüz çizilmeyen50 envanter durumunun tümüne veya API/özellik eklemeye peşin onay değildir. Sonraki uygulama işi yalnız Faz1 kabuktur; kod aktarımı bu yanıttan sonra ayrı kullanıcı onayı bekler.
