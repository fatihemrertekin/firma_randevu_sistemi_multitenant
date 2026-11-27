# Firma Randevu V2 — Bütün ekranların wireframe ve yerleşimleri

Tarih: 06.11.2026. **İncelemeye hazır taslak; uygulama entegrasyonu değildir.** [Galeri](previews/index.html), [sistem](07-final-design-decisions.md), [responsive](12-responsive-design.md). Galeri desktop/tablet/mobile genişliklerinde aynı tokenlar ve gerçek yerel Bricolage/Onest ile render edilir; kullanıcı işlemleri API çağırmaz. Bütün veri “sentetik taslak” olarak etiketlidir.

## Kapsama ve okuma anahtarı

GÖREV 1 envanterindeki **50 kaydın tamamı** aşağıda birebir kimliğiyle korunur: 27 yönetim (M00 yönlendirme ve embedded panel dahil),10 auth state/route,8 public adım/sonuç,5 operatör (O05 API uyumu ekran değildir). Ayrı uygulama/rol ayrımı korunur. Galerideki C01 ortak kontrol/tipografi örneği, L01 layout ve F01 gelecek dashboard bu sayıya ek tasarım yüzeyleridir. Yeni müşteri CRM bu mevcut kapsama dahil değildir.

Wireframe dilinde `|` geniş ekranda kolon, `↓` mobil dikey sıra anlamındadır. Başlık/alan/eylem ölçüleri [09](09-design-tokens.md), davranışlar [10](10-component-specifications.md). Her kayıtta envanterdeki dosya/API/koruma sözleşmesi aynen bağlantılıdır; çizimdeki örnek değerler yeni backend alanı değildir. `L/E/H/S`: Loading / Empty / Hata / Success. Formdaki “empty” boş liste değil, başlangıç alan durumudur.

## Ortak kabuklar

```text
DESKTOP YÖNETİM 1280
[ Bordo ray 240 ] [ Üst hesap/rol + çıkış             ]
[ gerçek menü   ] [ breadcrumb                        ]
[ aria-current  ] [ Bricolage başlık | mevcut aksiyon ]
[               ] [ filtre / uyarı                   ]
[               ] [ gerçek liste/form | gerekirse özet]
[               ] [ sayfalama / form eylemleri       ]

MOBİL YÖNETİM 390/320
[Randevu                         Menü]
[gerekirse açılmış mevcut in-flow menü]
[breadcrumb] ↓ [başlık] ↓ [ana eylem]
[filtre] ↓ [etiketli satır/form] ↓ [sayfalama]

DESKTOP REZERVASYON 1280
[Randevu / işletme] [5 adım                          ]
[mevcut adım ve seçimler  8 kolon] [özet 4 kolon    ]

MOBİL REZERVASYON 390/320
[Randevu / işletme] ↓ [Adım n / 5 + başlık]
[kısa seçim özeti / Değiştir] ↓ [alan/seçimler]
[geri] ↓ [tek ana işlem] ↓ [iptal/politika açıklaması]
```

## Ekran bazında sözleşmeler

### M00 — Açılış yönlendirmesi

- **Mevcut konum/rol:** M00 `/`, `/yonetim`; Owner / Staff / anonim yönlendirme.
- **Kaynak:** [Application](../../src/Web/src/app/Application.tsx).
- **Amaç ve mevcut işlev:** Hesaba uygun mevcut açılışa git. GET /api/auth/me; oturuma göre yönlendirme
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Yeni dashboard yok; yönlendirme kararını kısa bekleme yüzeyi taşır.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Aynı karar, tek status satırı.
- **Etkileşim / ana işlem:** Yönlendirme; ek CTA yok.
- **Loading / empty / error / success:** L:oturum kontrolü; E:veri listesi yok; H:oturum okunamadı; S:Owner profil/Staff hesap/giriş hedefine geçiş.
- **API ve korunacak kural:** `GET /api/auth/me`; oturuma göre yönlendirme Owner → `/yonetim/isletme`, Staff → `/yonetim/hesap`, anonim → `/giris`; dashboard değildir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M00); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M01 — İşletme bilgileri

- **Mevcut konum/rol:** M01 `/yonetim/isletme` Owner; Owner + MFA.
- **Kaynak:** [BusinessProfile](../../src/Web/src/features/business/BusinessProfile.tsx).
- **Amaç ve mevcut işlev:** İşletmenin gerçek iletişim ve ad bilgilerini düzenle. GET/POST /api/business-profile/; ad, telefon, e-posta, adres, version
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Form8 kolon + onaylı/taslak özet4 kolon.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Form sonra başlıklı özet; uzun ad ve adres sarılır.
- **Etkileşim / ana işlem:** Değişiklikleri kaydet.
- **Loading / empty / error / success:** L:profil iskeleti; E:eksik isteğe bağlı alanlar; H:alan409/belirsiz kayıt; S:onaylı veri ve başlık.
- **API ve korunacak kural:** `GET/POST /api/business-profile/`; ad, telefon, e-posta, adres, version Taslak özeti/onaylı veri ayrımı; 409/yenileme onayı; yönetim içinde taslak mount kalır; üst başlık yalnız onaylı adla değişir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M01); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M02 — İşletme saatleri

- **Mevcut konum/rol:** M02 `/yonetim/isletme/saatler` Owner; Owner + MFA.
- **Kaynak:** [BusinessHours](../../src/Web/src/features/business/BusinessHours.tsx) → [WeeklyHoursEditor](../../src/Web/src/components/WeeklyHoursEditor.tsx).
- **Amaç ve mevcut işlev:** Yedi gün açılış/kapanışını sürümlü kaydet. GET/POST /api/business-hours/; yedi günlük açılış/kapanış/kapalı
- **Yeni yapı / bileşenler:** Mevcut WeeklyHoursEditor; C03 Input, C07 Checkbox, C01 Button, C21 Alert.
- **Desktop:** Gün/durum/açılış/kapanış dört hizalı sütun.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Gün+durum,altında etiketli iki saat; kapalı günde saat yok.
- **Etkileşim / ana işlem:** Haftayı kaydet.
- **Loading / empty / error / success:** L:hafta okunuyor; E:kapalı gün boş hata değildir; H:gün/alan409; S:güncel hafta.
- **API ve korunacak kural:** `GET/POST /api/business-hours/`; yedi günlük açılış/kapanış/kapalı Haftanın tümünü sürümle kaydet; alan/gün hataları; kirli taslak ve belirsiz kayıtta yeniden yükleme
- **Taslak:** [Görsel taslak](previews/index.html?screen=M02); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M03 — Rezervasyon ayarları

- **Mevcut konum/rol:** M03 `/yonetim/rezervasyon-ayarlari` Owner; Owner + MFA.
- **Kaynak:** [BookingPolicy](../../src/Web/src/features/booking-policy/BookingPolicy.tsx).
- **Amaç ve mevcut işlev:** Ön süre,ufuk,slot ve iptal/onay koşullarını düzenle. GET/POST /api/booking-policy/; ön süre, ufuk, slot, müşteri iptal süresi, manuel onay
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Her ayar label/açıklama + kontrollü değer; tek form.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Açıklama→alan tek sütun; onay radio seçeneklerinin alanı44px.
- **Etkileşim / ana işlem:** Ayarları kaydet.
- **Loading / empty / error / success:** L:ayar iskeleti; E:ayar yok başarı değildir; H:alan/409/429; S:sunucu ayarı.
- **API ve korunacak kural:** `GET/POST /api/booking-policy/`; ön süre, ufuk, slot, müşteri iptal süresi, manuel onay Server limitleri ve version; İstanbul sabit zaman bölgesi; kaydet/yeniden yükle ayrımı
- **Taslak:** [Görsel taslak](previews/index.html?screen=M03); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M04 — Personel

- **Mevcut konum/rol:** M04 `/yonetim/personel` Owner; Owner + MFA.
- **Kaynak:** [StaffMembers](../../src/Web/src/features/staff/StaffMembers.tsx).
- **Amaç ve mevcut işlev:** Hizmet veren kişileri ve aktifliklerini bul. GET /api/staff-members/?page&pageSize; liste/yeni/ayrıntı
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Ad/durum/tek Ayrıntılar satırı; üstte Yeni personel.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Ad+durum,altta Ayrıntılar; sahte avatar yok.
- **Etkileşim / ana işlem:** Yeni personel / Ayrıntılar.
- **Loading / empty / error / success:** L:satır iskeleti; E:henüz personel yok; H:liste hatası; S:güncel sayfalı liste.
- **API ve korunacak kural:** `GET /api/staff-members/?page&pageSize`; liste/yeni/ayrıntı Ad ve yazılı aktiflik; sayfa/10-20-50 seçimi URL'de; pasif kişi geçmişten silinmez
- **Taslak:** [Görsel taslak](previews/index.html?screen=M04); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M05 — Yeni personel

- **Mevcut konum/rol:** M05 `/yonetim/personel/yeni` Owner; Owner + MFA.
- **Kaynak:** Aynı route host → [StaffMemberEditor](../../src/Web/src/features/staff/StaffMemberEditor.tsx).
- **Amaç ve mevcut işlev:** Yeni hizmet veren kişi oluştur. POST /api/staff-members/; ad
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** 44rem sınırında tek ad formu; liste form altında yok.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tam genişlik alan; kısa eylemler sığarsa yan yana.
- **Etkileşim / ana işlem:** Personeli kaydet.
- **Loading / empty / error / success:** L:submit bekler; E:boş ad başlangıcı; H:ad/400/belirsiz; S:gerçek kimlikle ayrıntı/listesi.
- **API ve korunacak kural:** `POST /api/staff-members/`; ad Çift gönderim/kirli form; başarılı yanıt sonrası dönüş ve kayıt kimliği
- **Taslak:** [Görsel taslak](previews/index.html?screen=M05); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M06 — Personel ayrıntısı

- **Mevcut konum/rol:** M06 `/yonetim/personel/:id` Owner; Owner + MFA.
- **Kaynak:** [StaffMemberDetail](../../src/Web/src/features/staff/StaffMemberDetail.tsx) + StaffMemberEditor.
- **Amaç ve mevcut işlev:** Kişi bilgisi ve durumunu ayrı işlemlerle yönet. GET/POST /api/staff-members/:id; POST .../:id/status, POST .../:id/delete
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Ad+durum; Bilgiler/Hizmetler/Saatler URL görevleri; tek form ve ayrı durum/silme bölümü.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Sekmeler sarılır; bilgi formu önce,tehlike işlemleri sonra.
- **Etkileşim / ana işlem:** Adı kaydet; durum/silme ayrı onay.
- **Loading / empty / error / success:** L:kayıt okunuyor; E:404 bulunamadı; H:dirty/stale409; S:güncel kişi,görev korunur.
- **API ve korunacak kural:** `GET/POST /api/staff-members/:id`; `POST .../:id/status`, `POST .../:id/delete` Bilgi düzenlemesi ve durum/silme ayrı onay; dirty/busy/stale kilidi, 204 sonrası liste; personel ≠ giriş hesabı
- **Taslak:** [Görsel taslak](previews/index.html?screen=M06); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M07 — Personelin hizmetleri

- **Mevcut konum/rol:** M07 `/yonetim/personel/:id/hizmetler` Owner; Owner + MFA.
- **Kaynak:** [StaffServicesEditor](../../src/Web/src/features/staff/StaffServicesEditor.tsx).
- **Amaç ve mevcut işlev:** Kişinin hizmet yetkinliklerini sayfalar arası seç. GET/POST /api/staff-members/:id/services; sayfalı hizmet referansları
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Checkbox etiketleri geniş grid; sayfa/boyut ve kaydet altta.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek kolon hizmet adı,süre/fiyat; seçim kaybolmaz.
- **Etkileşim / ana işlem:** Hizmetleri kaydet.
- **Loading / empty / error / success:** L:seçim okunuyor; E:atanabilir hizmet yok; H:referans409; S:sunucuda doğrulanan seçim.
- **API ve korunacak kural:** `GET/POST /api/staff-members/:id/services`; sayfalı hizmet referansları `hizmetSayfa/hizmetBoyut`; sayfalar arasında seçim taslağı, hizmet ve personel sürümleri; pasif personelde salt okunur
- **Taslak:** [Görsel taslak](previews/index.html?screen=M07); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M08 — Personelin saatleri

- **Mevcut konum/rol:** M08 `/yonetim/personel/:id/saatler` Owner; Owner + MFA.
- **Kaynak:** [StaffHoursEditor](../../src/Web/src/features/staff/StaffHoursEditor.tsx) → WeeklyHoursEditor.
- **Amaç ve mevcut işlev:** Seçili kişinin haftalık çalışma saatlerini düzenle. GET/POST /api/staff-members/:id/hours
- **Yeni yapı / bileşenler:** Mevcut WeeklyHoursEditor; C03 Input, C07 Checkbox, C01 Button, C21 Alert.
- **Desktop:** Personel başlığı/sekme+ortak hafta düzenleyici.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Ad sürekli okunur; günler dikey.
- **Etkileşim / ana işlem:** Saatleri kaydet.
- **Loading / empty / error / success:** L:kişi/hafta okunuyor; E:çalışmıyor günleri; H:409/pasif salt okunur; S:aynı kişi/görevde kal.
- **API ve korunacak kural:** `GET/POST /api/staff-members/:id/hours` Adı görünür; pasif kişi için salt okunur; geri dönüş liste bağlamı; hafta/sürüm doğrulaması
- **Taslak:** [Görsel taslak](previews/index.html?screen=M08); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M09 — Hizmetler

- **Mevcut konum/rol:** M09 `/yonetim/hizmetler` Owner; Owner + MFA.
- **Kaynak:** [Services](../../src/Web/src/features/services/Services.tsx).
- **Amaç ve mevcut işlev:** Ad,süre,fiyat ve aktiflik üzerinden hizmetleri yönet. GET /api/services/?page&pageSize
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Başlık+Yeni hizmet; ad/süre/fiyat/durum/düzenle satırları.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Ad üstte,süre/fiyat/durum etiketli,altta Düzenle.
- **Etkileşim / ana işlem:** Yeni hizmet / Düzenle.
- **Loading / empty / error / success:** L:satır iskeleti; E:henüz hizmet yok; H:GET/403/429; S:güncel sayfa.
- **API ve korunacak kural:** `GET /api/services/?page&pageSize` Ad/süre/fiyat/aktiflik; tek düzenleme bağlantısı; sayfalama ve boş/hata ayrımı
- **Taslak:** [Görsel taslak](previews/index.html?screen=M09); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M10 — Yeni hizmet

- **Mevcut konum/rol:** M10 `/yonetim/hizmetler/yeni` Owner; Owner + MFA.
- **Kaynak:** Services → [ServiceEditor](../../src/Web/src/features/services/ServiceEditor.tsx).
- **Amaç ve mevcut işlev:** Hizmeti tek formda oluştur. POST /api/services/; ad, dakika, TRY fiyat
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Ad tam; süre/fiyat ikili;44rem form.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Ad/süre/fiyat tek sütun,TRY yardım metni.
- **Etkileşim / ana işlem:** Hizmeti kaydet.
- **Loading / empty / error / success:** L:submit; E:boş form; H:ad/süre/fiyat400; S:server onayı sonrası liste.
- **API ve korunacak kural:** `POST /api/services/`; ad, dakika, TRY fiyat Türkçe ondalık girişi; sıfır fiyat desteği; server doğrulaması; kayıttan önce başarı yok
- **Taslak:** [Görsel taslak](previews/index.html?screen=M10); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M11 — Hizmeti düzenle

- **Mevcut konum/rol:** M11 `/yonetim/hizmetler/:id/duzenle` Owner; Owner + MFA.
- **Kaynak:** [ServiceRouteEditor](../../src/Web/src/features/services/ServiceRouteEditor.tsx), [ServiceActions](../../src/Web/src/features/services/ServiceActions.tsx), ServiceEditor.
- **Amaç ve mevcut işlev:** Hizmet değerini ve ayrı aktiflik/silme işlemini yönet. GET/POST /api/services/:id; POST .../:id/status, POST .../:id/delete
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Üst bilgi formu; ayırıcı altında durum/silme bölümü.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Alanlar dikey; ayrı onay,gerekirse Güncel kaydı yükle.
- **Etkileşim / ana işlem:** Kaydet; durum/silme ayrı.
- **Loading / empty / error / success:** L:GET/submit; E:404; H:dirty/stale409; S:status sonrası GET,silme204 sonrası liste.
- **API ve korunacak kural:** `GET/POST /api/services/:id`; `POST .../:id/status`, `POST .../:id/delete` Kaydet ve durum/silme ayrı; dirty/busy kilidi; durumdan sonra GET güncel sürüm; referanslı geçmiş korunur
- **Taslak:** [Görsel taslak](previews/index.html?screen=M11); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M12 — Randevular

- **Mevcut konum/rol:** M12 `/yonetim/randevular` Owner; Owner + MFA.
- **Kaynak:** [Appointments](../../src/Web/src/features/appointments/Appointments.tsx).
- **Amaç ve mevcut işlev:** Seçili gün ve çalışanın randevularını tarayıp ayrıntıya git. GET /api/appointments/?date&staffMemberId&page&pageSize; personel seçenekleri; GET /api/subscription/access
- **Yeni yapı / bileşenler:** C01 Button, C17 Tabs/link, C18 Badge, C21 Alert, C27 Calendar Event, C28 Pagination; export/hatırlatma alt yüzeyi.
- **Desktop:** Başlık/Excel/Yeni;görünüm/tarih/çalışan;çalışan grupları ve sayfalama.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Başlık→ana aksiyon→gün/çalışan→randevu satırı; saat güçlü.
- **Etkileşim / ana işlem:** Yeni randevu / Ayrıntılar.
- **Loading / empty / error / success:** L:satır yükleniyor; E:günde/filtrede yok; H:401/403/429/503; S:güncel sayfalı gün.
- **API ve korunacak kural:** `GET /api/appointments/?date&staffMemberId&page&pageSize`; personel seçenekleri; `GET /api/subscription/access` Tarih/çalışan/sayfa URL'de; yalnız mevcut sayfanın çalışan grupları; satırda telefon yok; günlük toplam ile sayfa adedi ayrılır
- **Taslak:** [Görsel taslak](previews/index.html?screen=M12); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M13 — Haftalık gündem

- **Mevcut konum/rol:** M13 aynı URL `?gorunum=hafta` Owner; Owner + MFA.
- **Kaynak:** Appointments → [WeeklyAppointments](../../src/Web/src/features/appointments/WeeklyAppointments.tsx).
- **Amaç ve mevcut işlev:** Yedi gün sayacıyla gün seç ve yalnız o günün randevularını gör. GET /api/appointments/week?date&staffMemberId&page&pageSize
- **Yeni yapı / bileşenler:** C01 Button, C17 Tabs/link, C18 Badge, C21 Alert, C27 Calendar Event, C28 Pagination; export/hatırlatma alt yüzeyi.
- **Desktop:** Hafta araçları;7 gün şeridi;seçili gün tablosu.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** 7 gün 4+3 grid;seçili günün dikey gündemi.
- **Etkileşim / ana işlem:** Gün seç / Ayrıntılar / Yeni randevu.
- **Loading / empty / error / success:** L:sayılar bilinmiyor; E:seçili gün boş; H:liste hatası; S:gerçek sayılar+seçili gün satırları.
- **API ve korunacak kural:** `GET /api/appointments/week?date&staffMemberId&page&pageSize` 7 günlük gerçek sayılar + seçili günün listesi; önceki/sonraki/bu hafta; ay veya tüm hafta saat grid'i değildir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M13); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M14 — Yeni randevu

- **Mevcut konum/rol:** M14 `/yonetim/randevular/yeni` Owner; Owner + MFA.
- **Kaynak:** [AppointmentEditor](../../src/Web/src/features/appointments/AppointmentEditor.tsx), [AppointmentChoices](../../src/Web/src/features/appointments/AppointmentChoices.tsx).
- **Amaç ve mevcut işlev:** Hizmet/çalışan/slot ve müşteri bilgisiyle elle randevu oluştur. GET /api/services/, /api/staff-members/, /api/services/:id, /api/appointments/availability; POST /api/appointments/
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Form8kolon,özet4;seçim→uygunluk→iletişim.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Özet kompakt;alanlar dikey;slotlar2-3kolon.
- **Etkileşim / ana işlem:** Randevuyu kaydet.
- **Loading / empty / error / success:** L:seçenek/uygunluk/submit; E:slot yok; H:409/alan/unknown; S:server randevu,gün listesine dön.
- **API ve korunacak kural:** `GET /api/services/`, `/api/staff-members/`, `/api/services/:id`, `/api/appointments/availability`; `POST /api/appointments/` Hizmet/çalışan/tarih/slot/ad/telefon; requestKey ve serviceVersion; uygun olmayan slot seçilemez; belirsiz create aynı gövde/anahtarla denenir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M14); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M15 — Randevu ayrıntısı

- **Mevcut konum/rol:** M15 `/yonetim/randevular/:id` Owner; Owner + MFA.
- **Kaynak:** [AppointmentRecord](../../src/Web/src/features/appointments/AppointmentRecord.tsx).
- **Amaç ve mevcut işlev:** Snapshot bilgiyi ve izinli işlemleri aynı bağlamda gör. GET /api/appointments/:id; POST .../confirm, /cancel, /complete, /no-show; reminder API
- **Yeni yapı / bileşenler:** C01 Button, C17 Tabs/link, C18 Badge, C21 Alert, C27 Calendar Event, C28 Pagination; export/hatırlatma alt yüzeyi.
- **Desktop:** Müşteri+durum;bilgi8/işlem4kolon;hatırlatma ayrı alt grup.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Bilgiler→izinli işlem→hatırlatma;sabit panel yok.
- **Etkileşim / ana işlem:** Duruma göre taşı/onayla/iptal/tamamla/gelmedi.
- **Loading / empty / error / success:** L:kayıt; E:404; H:stale/unknown; S:güncel durum; terminal durumda mutation yok.
- **API ve korunacak kural:** `GET /api/appointments/:id`; `POST .../confirm`, `/cancel`, `/complete`, `/no-show`; reminder API Ad/telefon, snapshot hizmet/süre/fiyat; Pending onayı, ileri Confirmed iptali/taşıma; başlamış Confirmed Tamamlandı/Gelmedi; son durum yeniden açılmaz; version/requestKey/onay
- **Taslak:** [Görsel taslak](previews/index.html?screen=M15); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M16 — Randevuyu taşı

- **Mevcut konum/rol:** M16 `/yonetim/randevular/:id/tasi` Owner; Owner + MFA.
- **Kaynak:** AppointmentRecord → AppointmentEditor.
- **Amaç ve mevcut işlev:** Mevcut randevunun personel/zamanını snapshot koruyarak değiştir. GET .../:id/move-availability?staffMemberId&date; POST .../:id/move
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Mevcut hizmet/müşteri read-only özet;çalışan/tarih/slot formu.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Önce mevcut saat özeti,sonra yeni seçimler.
- **Etkileşim / ana işlem:** Yeni zamanı kaydet.
- **Loading / empty / error / success:** L:move-availability; E:yeni slot yok; H:409/unknown; S:tek taşıma ve gün listesi.
- **API ve korunacak kural:** `GET .../:id/move-availability?staffMemberId&date`; `POST .../:id/move` Mevcut snapshot korunur; yalnız yetkili durum/zaman; version/requestKey; formdan taşıma vardır, drag-drop yoktur
- **Taslak:** [Görsel taslak](previews/index.html?screen=M16); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M17 — Excel’e aktar

- **Mevcut konum/rol:** M17 M12/M13 içinde export paneli Owner; Owner + MFA.
- **Kaynak:** [AppointmentExport](../../src/Web/src/features/appointments/AppointmentExport.tsx).
- **Amaç ve mevcut işlev:** Mevcut filtreyle en fazla31gün/5000 kayıt xlsx indir. GET /api/appointments/export?from&to&staffMemberId
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Randevu bağlamı üstünde tarih aralığı popover paneli.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Viewport-32px panel,alanlar dikey;PII uyarısı ve iptal görünür.
- **Etkileşim / ana işlem:** Excel’i indir.
- **Loading / empty / error / success:** L:dosya hazırlanıyor; E:boş export server sözleşmesi; H:tarih/limit/401/429; S:indirmeye gönderildi,yazma yok.
- **API ve korunacak kural:** `GET /api/appointments/export?from&to&staffMemberId` Gerçek `.xlsx`, 31 gün/5.000 kayıt sınırı; PII uyarısı; indirme iptali, odak dönüşü; salt okunurda okuma/ihracat devam eder
- **Taslak:** [Görsel taslak](previews/index.html?screen=M17); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M18 — SMS hatırlatması

- **Mevcut konum/rol:** M18 M15 içinde hatırlatma Owner; Owner + MFA.
- **Kaynak:** [AppointmentReminder](../../src/Web/src/features/appointments/AppointmentReminder.tsx).
- **Amaç ve mevcut işlev:** Tek randevunun gerçek gönderim/tercih bilgisini gör ve kapat. GET .../:id/reminder, POST .../:id/reminder/disable
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Ayrıntı içinde dar bölüm;dispatch/schedule/preference ayrı.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tam içerik genişliği;onay aşağıda.
- **Etkileşim / ana işlem:** Bu randevuda hatırlatmayı kapat.
- **Loading / empty / error / success:** L:durum; E:planlanan saat yok ayrı; H:unknown/güncel GET; S:suppressed doğrulandı; aç butonu yok.
- **API ve korunacak kural:** `GET .../:id/reminder`, `POST .../:id/reminder/disable` Dispatch kapalıysa bunu söyler; hatırlatmayı kapatma sürüm/onay/güncel GET; yeniden etkinleştirme butonu yok
- **Taslak:** [Görsel taslak](previews/index.html?screen=M18); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M19 — Çalışan erişimleri

- **Mevcut konum/rol:** M19 `/yonetim/calisan-erisimleri` Owner; Owner + MFA.
- **Kaynak:** [StaffAccounts](../../src/Web/src/features/staff/StaffAccounts.tsx).
- **Amaç ve mevcut işlev:** Giriş hesaplarını personelden ayrı yönet. GET /api/staff-accounts/; POST .../:id/activate, /deactivate
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Hesap listesi tam;satırda etkinlik eylemi;davet/reset panelleri altta.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Hesap satırı/durum/eylem,sonra görevler.
- **Etkileşim / ana işlem:** Hesabı etkinleştir/pasifleştir;ayrı onay.
- **Loading / empty / error / success:** L:hesap listesi; E:hesap yok; H:version409/oturum; S:güncel hesap ve açıklama.
- **API ve korunacak kural:** `GET /api/staff-accounts/`; `POST .../:id/activate`, `/deactivate` Hesap ve personel farklı; version/onay/odak dönüşü; liste sayfa parametreleri hesaba aittir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M19); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M20 — Çalışan daveti

- **Mevcut konum/rol:** M20 M19 içinde davet paneli Owner; Owner + MFA.
- **Kaynak:** [StaffInvitations](../../src/Web/src/features/staff/StaffInvitations.tsx).
- **Amaç ve mevcut işlev:** Doğrulanmış alıcıya elle teslim edilecek tek kod üret. GET/POST /api/staff-invitations/; POST .../:id/revoke
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** E-posta+alıcı beyanı formu;tek gösterim kodu;bekleyen davetler.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Aynı sıra;uzun e-posta/kod sarılır.
- **Etkileşim / ana işlem:** Davet oluştur;bekleyen daveti iptal et.
- **Loading / empty / error / success:** L:liste/submit; E:bekleyen davet yok; H:belirsiz üretimde otomatik tekrar yok; S:kod yalnız burada.
- **API ve korunacak kural:** `GET/POST /api/staff-invitations/`; `POST .../:id/revoke` Doğrulanmış alıcı beyanı; tek gösterilen 24 saatlik kod; kodu saklamama; iptal kullanılmış hesabı kapatmaz; otomatik yeniden üretme yok
- **Taslak:** [Görsel taslak](previews/index.html?screen=M20); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M21 — Çalışan parola sıfırlama

- **Mevcut konum/rol:** M21 M19 içinde sıfırlama paneli Owner; Owner + MFA.
- **Kaynak:** [StaffPasswordReset](../../src/Web/src/features/staff/StaffPasswordReset.tsx).
- **Amaç ve mevcut işlev:** Doğrulanmış çalışan için süreli reset kodu üret. POST /api/staff-password-resets/
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** E-posta+alıcı beyanı ve tek gösterim30dk kodu.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek sütun;yardım metni eylemden önce.
- **Etkileşim / ana işlem:** Sıfırlama kodu üret.
- **Loading / empty / error / success:** L:submit; E:boş form; H:400/401/403/429/belirsiz; S:kodu elle güvenli teslim et.
- **API ve korunacak kural:** `POST /api/staff-password-resets/` Kimlik/alıcı beyanı, 30 dakikalık kod, tek gösterim; belirsiz sonuçta otomatik tekrar yok; alandan ayrılınca temizlenir
- **Taslak:** [Görsel taslak](previews/index.html?screen=M21); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M22 — Hesap ve güvenlik

- **Mevcut konum/rol:** M22 `/yonetim/hesap` Owner/Staff; Owner + MFA / Staff (yalnız parola).
- **Kaynak:** [PasswordChangeForm](../../src/Web/src/features/auth/PasswordChangeForm.tsx), [useAuthentication](../../src/Web/src/features/auth/useAuthentication.ts).
- **Amaç ve mevcut işlev:** Rolün izin verdiği güvenlik görevlerini yürüt. POST /api/auth/change-password
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Owner:kurtarma e-posta tam,MFA/parola yan yana;Staff:yalnız parola.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Paneller dikey;Staff’a Owner panelleri yok.
- **Etkileşim / ana işlem:** Parolayı değiştir;diğer güvenlik görevleri ayrı.
- **Loading / empty / error / success:** L:hesap/alt okuma; E:kurulmamış e-posta açıklaması; H:alan/oturum; S:parola değişince yeniden giriş.
- **API ve korunacak kural:** `POST /api/auth/change-password` Eski/yeni/tekrar, çift gönderim önleme; başarıda oturumlar kapanır; Staff'a Owner panelleri açılmaz
- **Taslak:** [Görsel taslak](previews/index.html?screen=M22); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M23 — Kurtarma e-postası

- **Mevcut konum/rol:** M23 M22 içinde kurtarma e-postası Owner; Owner + MFA.
- **Kaynak:** [OwnerRecoveryEmail](../../src/Web/src/features/auth/OwnerRecoveryEmail.tsx).
- **Amaç ve mevcut işlev:** Kanal ve doğrulanmış e-posta durumunu gerçek API’den gör. GET /api/auth/recovery-email/, POST .../request
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Adres/durum açıklaması,uygunsa doğrulama isteği.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Adres kırılır;status→eylem sırası.
- **Etkileşim / ana işlem:** Doğrulama bağlantısı iste (kanal uygunsa).
- **Loading / empty / error / success:** L:durum; E:doğrulanmamış/kanal yok; H:GET/submit; S:istek alındı≠doğrulandı;kontrollü polling.
- **API ve korunacak kural:** `GET /api/auth/recovery-email/`, `POST .../request` Kanal kullanılabilirliği ve doğrulanmışlık ayrı; yalnız uygun görünür/boşta durumda periyodik GET; iletiyi otomatik yollamaz
- **Taslak:** [Görsel taslak](previews/index.html?screen=M23); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M24 — MFA kurtarma kodları

- **Mevcut konum/rol:** M24 M22 içinde MFA kurtarma Owner; Owner + MFA.
- **Kaynak:** [MfaRecoveryCodes](../../src/Web/src/features/auth/MfaRecoveryCodes.tsx).
- **Amaç ve mevcut işlev:** Kalan kodu gör ve parola/onayla yenile. GET/POST /api/auth/mfa/recovery-codes
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Adet→eski kod iptal açıklaması→parola/onay→yenile.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek sütun;kritik açıklama küçültülmez.
- **Etkileşim / ana işlem:** Kurtarma kodlarını yenile.
- **Loading / empty / error / success:** L:adet/submit; E:0 kod gerçek değer; H:parola/oturum; S:yeni kodlar bir kez,sonra giriş.
- **API ve korunacak kural:** `GET/POST /api/auth/mfa/recovery-codes` Adet/yenileme, mevcut parola; eski kodların iptali; yeni tek gösterim ve yeniden giriş; sırları kalıcı saklamama
- **Taslak:** [Görsel taslak](previews/index.html?screen=M24); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M25 — Aboneliğiniz

- **Mevcut konum/rol:** M25 `/yonetim/abonelik` Owner; Owner + MFA.
- **Kaynak:** [Subscription](../../src/Web/src/features/subscriptions/Subscription.tsx).
- **Amaç ve mevcut işlev:** Dönem ve doğrulanan ödemeleri yalnız görüntüle. GET /api/subscription?page&pageSize=12
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Mevcut dönem ve4 bilgi;erişim notu;dönem geçmişi.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Etiketli bilgi çiftleri alt alta;geçmiş details.
- **Etkileşim / ana işlem:** Bilgileri yenile / dönem geçmişi.
- **Loading / empty / error / success:** L:dönem; E:kayıt yok veya bugün dönemi yok ayrı; H:403/429; S:asOf ve server erişim durumu.
- **API ve korunacak kural:** `GET /api/subscription?page&pageSize=12` Mevcut dönem, borç/ödenen/geçmiş; salt okunur; ödeme kaydet/tahsil et yok; dönem bitişi exclusive DTO → inclusive gösterim
- **Taslak:** [Görsel taslak](previews/index.html?screen=M25); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### M26 — Değişiklik kayıtları

- **Mevcut konum/rol:** M26 `/yonetim/degisiklik-kayitlari` Owner; Owner + MFA.
- **Kaynak:** [AuditLog](../../src/Web/src/features/audit/AuditLog.tsx).
- **Amaç ve mevcut işlev:** İşlem zamanı/yapan/ilgili kaydı kategorisiyle oku. GET /api/audit-log/?category&cursor&pageSize
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Kategori+yenile,4kolon mantıklı kayıt,sayfalama.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tarih/işlem/yapan/ilgili etiketleri dikey.
- **Etkileşim / ana işlem:** Kategori seç / Listeyi yenile.
- **Loading / empty / error / success:** L:cursor read; E:kategori boş; H:eski veri etiketi/retry; S:yeni cursor sayfası;toplam uydurulmaz.
- **API ve korunacak kural:** `GET /api/audit-log/?category&cursor&pageSize` Tümü/tanımlar/güvenlik; cursor geçmişi; toplam/son sayfa uydurulmaz; eski veri gösterilirse güncel olmadığı yazılır
- **Taslak:** [Görsel taslak](previews/index.html?screen=M26); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A01 — İşletme girişi

- **Mevcut konum/rol:** A01 `/giris` anonim; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** AuthenticationScreens.
- **Amaç ve mevcut işlev:** Owner/Staff hesabına mevcut güvenli oturumla gir. GET /api/auth/me, POST /api/auth/login; e-posta/parola/rememberMe, güvenli donus; hatalı giriş ve 429
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Açık28rem form + koyu tipografik marka alanı.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Kısa bordo marka bandı;tek form ve mevcut yardımcı linkler.
- **Etkileşim / ana işlem:** Giriş yap.
- **Loading / empty / error / success:** L:me/submit; E:boş alan; H:401/403/429; S:MFA gereksinimi veya rol açılışı.
- **API ve korunacak kural:** `GET /api/auth/me`, `POST /api/auth/login`; e-posta/parola/rememberMe, güvenli `donus`; hatalı giriş ve 429 `GET /api/auth/me`, `POST /api/auth/login`; e-posta/parola/rememberMe, güvenli `donus`; hatalı giriş ve 429
- **Taslak:** [Görsel taslak](previews/index.html?screen=A01); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A02 — İkinci adımı tamamlayın

- **Mevcut konum/rol:** A02 MFA giriş durumu; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** TOTP veya tek kullanımlık recovery ile ikinci adımı doğrula. POST /api/auth/mfa/login veya /recovery-login; altı haneli kod / tek kullanımlık recovery; 202 sonrası ikinci adım; kod temizliği
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Açık formda tek kod;mod değiştir/geri ayrı.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek input;numeric keyboard;yardım alt sırada.
- **Etkileşim / ana işlem:** Doğrula.
- **Loading / empty / error / success:** L:submit; E:boş kod; H:yanlış/eski kod/429; S:me ve yetkili açılış;tek kullanımlık kod saklanmaz.
- **API ve korunacak kural:** `POST /api/auth/mfa/login` veya `/recovery-login`; altı haneli kod / tek kullanımlık recovery; 202 sonrası ikinci adım; kod temizliği `POST /api/auth/mfa/login` veya `/recovery-login`; altı haneli kod / tek kullanımlık recovery; 202 sonrası ikinci adım; kod temizliği
- **Taslak:** [Görsel taslak](previews/index.html?screen=A02); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A03 — İki aşamalı girişi kurun

- **Mevcut konum/rol:** A03 MFA kurulum durumu; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Owner’ın doğrulayıcı uygulama kurulumunu tamamla. POST /api/auth/mfa/setup, /enable; parola tekrar doğrulama, uygulamaya elle anahtar girme, recovery codes bir kez gösterme; QR özelliği varsayılmaz
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Parola ile setup→elle girilecek anahtar→parola+kod enable.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Anahtar sarılır/seçilebilir;adım başlıkları görünür.
- **Etkileşim / ana işlem:** Kuruluma başla / İki aşamalı girişi aç.
- **Loading / empty / error / success:** L:setup/enable; E:henüz anahtar yok; H:parola/kod; S:tek gösterim recovery ve yeniden giriş.
- **API ve korunacak kural:** `POST /api/auth/mfa/setup`, `/enable`; parola tekrar doğrulama, uygulamaya elle anahtar girme, recovery codes bir kez gösterme; QR özelliği varsayılmaz `POST /api/auth/mfa/setup`, `/enable`; parola tekrar doğrulama, uygulamaya elle anahtar girme, recovery codes bir kez gösterme; QR özelliği varsayılmaz
- **Taslak:** [Görsel taslak](previews/index.html?screen=A03); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A04 — Kurtarma kodlarını saklayın

- **Mevcut konum/rol:** A04 kurtarma kodları / yeniden giriş / yükleniyor; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Tek gösterim güvenlik kodlarının saklandığını teyit et. Kodları kaydettim, oturum kontrolü ve çıkış; kurtarma kodu görünürken sayfadan ayrılma uyarısı
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Açık uyarı→kod listesi→kaydettiğini teyit.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek kolon seçilebilir kod kutuları;ekran yüksekliği scroll.
- **Etkileşim / ana işlem:** Kodları kaydettim.
- **Loading / empty / error / success:** L:başka okuma yok; E:kod yoksa bu dal açılmaz; H:geçersiz yanıt başarısızlık; S:yeniden giriş/geçerli sonraki durum.
- **API ve korunacak kural:** Kodları kaydettim, oturum kontrolü ve çıkış; kurtarma kodu görünürken sayfadan ayrılma uyarısı Kodları kaydettim, oturum kontrolü ve çıkış; kurtarma kodu görünürken sayfadan ayrılma uyarısı
- **Taslak:** [Görsel taslak](previews/index.html?screen=A04); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A05 — Parolamı unuttum

- **Mevcut konum/rol:** A05 `/parola-yenile`; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** [OwnerPasswordResetRequest](../../src/Web/src/features/auth/OwnerPasswordResetRequest.tsx).
- **Amaç ve mevcut işlev:** Owner için desteklenen reset kanalını kullan. GET /api/auth/password-reset-options, POST /api/auth/password-reset-request; e-posta kanalının kapalı/açık durumu; hesap varlığını ifşa etmeyen sonuç; manuel kod alternatifine geçiş
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Kanal bilgisi→e-posta isteği→manuel kod alternatifi.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek form,kanal uyarısı eylem yanında.
- **Etkileşim / ana işlem:** Yenileme bağlantısı iste / Manuel kod kullan.
- **Loading / empty / error / success:** L:options/submit; E:boş email; H:kapalı kanal/429; S:hesap varlığını ifşa etmeyen yanıt.
- **API ve korunacak kural:** `GET /api/auth/password-reset-options`, `POST /api/auth/password-reset-request`; e-posta kanalının kapalı/açık durumu; hesap varlığını ifşa etmeyen sonuç; manuel kod alternatifine geçiş `GET /api/auth/password-reset-options`, `POST /api/auth/password-reset-request`; e-posta kanalının kapalı/açık durumu; hesap varlığını ifşa etmeyen sonuç; manuel kod alternatifine geçiş
- **Taslak:** [Görsel taslak](previews/index.html?screen=A05); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A06 — Parolayı yenileyin

- **Mevcut konum/rol:** A06 `/parola-yenile/kod`; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** [PasswordResetForm](../../src/Web/src/features/auth/PasswordResetForm.tsx) / [LinkPasswordReset](../../src/Web/src/features/auth/LinkPasswordReset.tsx).
- **Amaç ve mevcut işlev:** Owner link/manuel kanıtıyla yeni parola belirle. POST /api/auth/reset-password; manuel veya e-posta bağlantısı kanıtı, yeni parola/tekrar; başarıda yeniden MFA giriş; link sırrı URL'den temizlenir
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Kanıt bağlamı→yeni parola/tekrar;manuelde sıfırlama kodu.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek sütun;linkte token inputu gösterilmez.
- **Etkileşim / ana işlem:** Parolayı yenile.
- **Loading / empty / error / success:** L:submit; E:boş form; H:süreli/geçersiz kanıt/uyuşmazlık; S:oturumlar kapalı,parola+MFA ile giriş.
- **API ve korunacak kural:** `POST /api/auth/reset-password`; manuel veya e-posta bağlantısı kanıtı, yeni parola/tekrar; başarıda yeniden MFA giriş; link sırrı URL'den temizlenir `POST /api/auth/reset-password`; manuel veya e-posta bağlantısı kanıtı, yeni parola/tekrar; başarıda yeniden MFA giriş; link sırrı URL'den temizlenir
- **Taslak:** [Görsel taslak](previews/index.html?screen=A06); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A07 — Çalışan parolasını yenile

- **Mevcut konum/rol:** A07 `/calisan/parola-yenile`; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** PasswordResetForm (`staff`).
- **Amaç ve mevcut işlev:** Çalışan manuel reset kodunu kullan. POST /api/staff-password-resets/complete; çalışan kodu/parola/tekrar; oturum iptali
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Kod/yeni parola/tekrar;açıklama kısa.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Alanlar tam genişlik;back link mevcut.
- **Etkileşim / ana işlem:** Parolayı yenile.
- **Loading / empty / error / success:** L:submit; E:boş; H:yanlış/süreli kod; S:tüm oturumlar kapalı,yeni giriş.
- **API ve korunacak kural:** `POST /api/staff-password-resets/complete`; çalışan kodu/parola/tekrar; oturum iptali `POST /api/staff-password-resets/complete`; çalışan kodu/parola/tekrar; oturum iptali
- **Taslak:** [Görsel taslak](previews/index.html?screen=A07); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A08 — Çalışan davetini kabul et

- **Mevcut konum/rol:** A08 `/calisan/davet-kabul`; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** [StaffInvitationAcceptForm](../../src/Web/src/features/auth/StaffInvitationAcceptForm.tsx).
- **Amaç ve mevcut işlev:** Davetli çalışan kendi parolasını belirlesin. POST /api/staff-invitations/accept; e-posta/kod/parola/tekrar, kullanılmış/sona ermiş kod hatası; açık kayıt sayfası değildir
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** E-posta/davet kodu/yeni parola/tekrar.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek sütun;davet kapsamı açık.
- **Etkileşim / ana işlem:** Daveti kabul et.
- **Loading / empty / error / success:** L:submit; E:boş; H:kullanılmış/süreli kod; S:hesap açıldı→giriş;ücretsiz açık kayıt değil.
- **API ve korunacak kural:** `POST /api/staff-invitations/accept`; e-posta/kod/parola/tekrar, kullanılmış/sona ermiş kod hatası; açık kayıt sayfası değildir `POST /api/staff-invitations/accept`; e-posta/kod/parola/tekrar, kullanılmış/sona ermiş kod hatası; açık kayıt sayfası değildir
- **Taslak:** [Görsel taslak](previews/index.html?screen=A08); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A09 — E-posta doğrulaması

- **Mevcut konum/rol:** A09 `/eposta-dogrula` + link kanıtı; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** [OwnerEmailConfirmation](../../src/Web/src/features/auth/OwnerEmailConfirmation.tsx), [useLinkProof](../../src/Web/src/features/auth/useLinkProof.ts).
- **Amaç ve mevcut işlev:** Link kanıtını mevcut POST doğrulama akışında işle. POST /api/auth/recovery-email/confirm; GET/navigation doğrulama POST'una alternatif değildir; kanıtsız URL “Doğrulama bağlantısı gerekli”
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Açık durum paneli;geçerli/yanlış/kanıtsız dallar.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Kısa görev başlığı ve Girişe dön.
- **Etkileşim / ana işlem:** Doğrulama mevcut handler’ı / Girişe dön.
- **Loading / empty / error / success:** L:confirm POST; E:kanıt yok bağlantı gerekli; H:geçersiz/süreli; S:doğrulanmış e-posta.
- **API ve korunacak kural:** `POST /api/auth/recovery-email/confirm`; GET/navigation doğrulama POST'una alternatif değildir; kanıtsız URL “Doğrulama bağlantısı gerekli” `POST /api/auth/recovery-email/confirm`; GET/navigation doğrulama POST'una alternatif değildir; kanıtsız URL “Doğrulama bağlantısı gerekli”
- **Taslak:** [Görsel taslak](previews/index.html?screen=A09); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### A10 — Sayfa bulunamadı

- **Mevcut konum/rol:** A10 bulunamayan URL / korunan URL anonim; Anonim/kimlik durumuna göre Owner veya Staff.
- **Kaynak:** Application.
- **Amaç ve mevcut işlev:** Bilinmeyen URL veya yetkisiz yönetim yolunu açıkla. Anonim bulunamadı veya /giris?donus=...; yalnız izinli yönetim dönüş yolu; external/open redirect yok
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Auth veya yönetim bağlamında açıklama ve gerçek yetkili dönüş.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek blok;404/403 sıfır veri değildir.
- **Etkileşim / ana işlem:** Girişe / Yetkili ekrana dön.
- **Loading / empty / error / success:** L:me gerekiyorsa; E:liste yok; H:404 veya403 açık; S:yalnız doğru dönüş rotası.
- **API ve korunacak kural:** Anonim bulunamadı veya `/giris?donus=...`; yalnız izinli yönetim dönüş yolu; external/open redirect yok Anonim bulunamadı veya `/giris?donus=...`; yalnız izinli yönetim dönüş yolu; external/open redirect yok
- **Taslak:** [Görsel taslak](previews/index.html?screen=A10); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P01 — Hizmet seçin

- **Mevcut konum/rol:** P01 `/randevu`, adım 1; Misafir müşteri.
- **Kaynak:** [BookingWizard](../../src/Web/src/features/public-booking/BookingWizard.tsx).
- **Amaç ve mevcut işlev:** Müşterinin tek hizmet seçimini yap. GET /api/public-booking/catalog?page&pageSize; işletme/politika/hizmetler
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Koyu marka/adım;sol seçenekler,sağ seçim özeti.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Adım1/5→hizmet kartları→Devam;dekoratif hero yok.
- **Etkileşim / ana işlem:** Devam et.
- **Loading / empty / error / success:** L:catalog; E:online hizmet yok; H:GET/503; S:hizmet seçimi sonraki adıma,rezervasyon değil.
- **API ve korunacak kural:** `GET /api/public-booking/catalog?page&pageSize`; işletme/politika/hizmetler Yükleniyor, boş hizmet, hata/yeniden dene; seçim sürümü
- **Taslak:** [Görsel taslak](previews/index.html?screen=P01); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P02 — Çalışan seçin

- **Mevcut konum/rol:** P02 aynı URL, adım 2; Misafir müşteri.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Seçili hizmete uygun mevcut çalışanı seç. GET .../staff?serviceId&page&pageSize
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Aynı koyu kabuk;katalog uygun çalışan kartları+özet.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Adım2/5;isimli radio satırları,sayfalama,geri/ileri.
- **Etkileşim / ana işlem:** Devam et / Geri.
- **Loading / empty / error / success:** L:staff; E:uygun çalışan yok; H:409/GET; S:çalışan seçimi;herhangi biri/şube yok.
- **API ve korunacak kural:** `GET .../staff?serviceId&page&pageSize` Seçilen hizmete uygun çalışan; sıfır çalışan gerçek boş durum
- **Taslak:** [Görsel taslak](previews/index.html?screen=P02); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P03 — Tarih ve saat seçin

- **Mevcut konum/rol:** P03 aynı URL, adım 3; Misafir müşteri.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Politika sınırında gerçek uygun zamanı seç. GET .../availability?serviceId&staffMemberId&date
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Native tarih→İstanbul notu→radio saat grid;özet sağ.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Adım3/5;tarih tam,saatler2-3kolon.
- **Etkileşim / ana işlem:** Devam et / Geri.
- **Loading / empty / error / success:** L:availability; E:seçilen güne slot yok; H:tarih/409; S:seçim saat tutmaz.
- **API ve korunacak kural:** `GET .../availability?serviceId&staffMemberId&date` Gün/ön süre/ufuk, İstanbul saati, boş slot; eski istek iptali
- **Taslak:** [Görsel taslak](previews/index.html?screen=P03); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P04 — İletişim bilgileri

- **Mevcut konum/rol:** P04 aynı URL, adım 4; Misafir müşteri.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Asgari ad/telefonu doğrulama isteğine bağla. POST .../verification/request
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** İki alan ve kısa telefon doğrulama açıklaması;özet.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Adım4/5;name/tel keyboard;tek CTA.
- **Etkileşim / ana işlem:** Doğrulama kodu iste / Geri.
- **Loading / empty / error / success:** L:request; E:boş alan; H:ad/telefon400/429/503; S:challenge→5.adım,gönderildi/teslim edildi garantisi yok.
- **API ve korunacak kural:** `POST .../verification/request` Asgari iletişim, alan hatası, challenge, aynı talep kimliği; gönderim kapalı/503
- **Taslak:** [Görsel taslak](previews/index.html?screen=P04); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P05 — Telefon doğrulaması ve kontrol

- **Mevcut konum/rol:** P05 aynı URL, adım 5; Misafir müşteri.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** OTP ile telefonu doğrula,sonra açıkça randevu talebi gönder. POST .../verification/resend, /verify, POST .../appointments
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Maskeli telefon/tek6haneinput/süre/resend→doğrulandı→son kontrol.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Adım5/5;tek OTP input,paste/autofill;son gönderim ayrı.
- **Etkileşim / ana işlem:** Kodu doğrula;sonra Randevu talebi gönder.
- **Loading / empty / error / success:** L:verify/resend/create; E:boşkod; H:süre/429/403/409/unknown; S:doğrulandı≠randevu,sonuçPending/Confirmed.
- **API ve korunacak kural:** `POST .../verification/resend`, `/verify`, `POST .../appointments` Maskeli telefon, süre/429, doğrulama rezervasyon değildir, Pending/Confirmed, belirsiz sonucu aynı anahtarla çözme
- **Taslak:** [Görsel taslak](previews/index.html?screen=P05); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P06 — Randevu sonucu

- **Mevcut konum/rol:** P06 `/randevu/sonuc/:id`; Misafir müşteri.
- **Kaynak:** [BookingResult](../../src/Web/src/features/public-booking/BookingResult.tsx).
- **Amaç ve mevcut işlev:** Tek randevu kanıtıyla sonuç ve güvenli bağlantıyı gör. POST .../appointments/:id/access, GET .../appointments/:id
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Durum başlığı→bilgi/bağlantı işlemleri+özet.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Durum ve tarih/hizmet üstte;bağlantı kopyala açıklaması görünür.
- **Etkileşim / ana işlem:** Sonuç bağlantısını kopyala / Durumu güncelle.
- **Loading / empty / error / success:** L:result/access; E:kanıt yok≠yeni rezervasyon; H:403/link hazırlanamadı; S:gerçekPending/Confirmed/terminal metni.
- **API ve korunacak kural:** `POST .../appointments/:id/access`, `GET .../appointments/:id` Receipt veya Bearer erişim; `#erisim` URL'den çıkarılır; bağlantı kopyalama/elle kopyalama/yeniden üretme; erişimsiz 403
- **Taslak:** [Görsel taslak](previews/index.html?screen=P06); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P07 — Randevu iptal onayı

- **Mevcut konum/rol:** P07 aynı sonuç URL'sinde iptal; Misafir müşteri.
- **Kaynak:** Aynı dosya.
- **Amaç ve mevcut işlev:** Süre ve yetki uygunsa tek randevuyu iptal et. POST .../appointments/:id/cancel
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Sonuç içinde kayıt adı/saat ve açık iptal etkisi.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Açıklama→Vazgeç→tehlike onayı;unknown ayrı.
- **Etkileşim / ana işlem:** Evet,randevuyu iptal et.
- **Loading / empty / error / success:** L:cancel; E:iptal edilemez durumda neden; H:409/403/unknown; S:Cancelled ve güncel sonuç.
- **API ve korunacak kural:** `POST .../appointments/:id/cancel` Ayrı onay, iptal son anı, version/requestKey, unknownCancel; salt GET iptal yaratmaz
- **Taslak:** [Görsel taslak](previews/index.html?screen=P07); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### P08 — Geçersiz randevu adresi

- **Mevcut konum/rol:** P08 geçersiz `/randevu/*`; Misafir müşteri.
- **Kaynak:** [PublicBooking](../../src/Web/src/features/public-booking/PublicBooking.tsx).
- **Amaç ve mevcut işlev:** Geçersiz public root/sonuç adresini açıkla. Geçerli sonuç ID'si/root doğrulaması
- **Yeni yapı / bileşenler:** C07/C08 seçim, C25 Date Picker, C26 Time Slot Picker, C30 Stepper, C01 Button, C21 Alert; sonuca göre C14 onay.
- **Desktop:** Koyu kabukta sade bulunamadı açıklaması.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Public seçim özeti form öncesinde kompakt kalır.
- **Mobil:** Aynı;geçersiz ID ile sonuç uydurulmaz.
- **Etkileşim / ana işlem:** Mevcut açıklama;otomatik yeni talep yok.
- **Loading / empty / error / success:** L:işletme varsa okuma; E:geçersiz adres; H:bulunamadı; S:doğru bağlantı kullanıcıdan gerekir.
- **API ve korunacak kural:** Geçerli sonuç ID'si/root doğrulaması Sahte randevu sonucu veya sıfır veri gösterilmez; bulunamadı
- **Taslak:** [Görsel taslak](previews/index.html?screen=P08); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### O01 — Abonelik yönetimine giriş

- **Mevcut konum/rol:** O01 operatör origin `/`, giriş/MFA/kurulum/kodlar; SubscriptionOperator + MFA.
- **Kaynak:** [OperatorApplication](../../src/Web/src/features/subscription-operator/OperatorApplication.tsx).
- **Amaç ve mevcut işlev:** Ayrı operatör kimliğiyle MFA girişi yap. Kendi /api/auth/me, /csrf, /login, /mfa/login, /mfa/setup, /mfa/enable, /logout
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Ayrı operatör başlığı;açık form/koyu marka.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Tek form;Owner paneliyle karıştırılmayan bağlam.
- **Etkileşim / ana işlem:** Giriş yap / Doğrula / Kurulum.
- **Loading / empty / error / success:** L:me/auth; E:boş; H:401/429; S:operatorAccess sonrası firmalar;kurulum/kodlar ayrı dallar.
- **API ve korunacak kural:** Kendi `/api/auth/me`, `/csrf`, `/login`, `/mfa/login`, `/mfa/setup`, `/mfa/enable`, `/logout` Kendi kimlik DB/cookie/yetkisi; MFA tamamlanmadan firmalar yok; parola/kod temizliği
- **Taslak:** [Görsel taslak](previews/index.html?screen=O01); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### O02 — Firmalar

- **Mevcut konum/rol:** O02 aynı root, firmalar; SubscriptionOperator + MFA.
- **Kaynak:** [OperatorFirms](../../src/Web/src/features/subscription-operator/OperatorFirms.tsx).
- **Amaç ve mevcut işlev:** Sayfalı hedeflerde arama/erişim ve bağlantı durumunu gör. GET /api/targets?page&search&access&includeSummary=true
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Başlık/yenile→arama/erişim→firma/dönem/borç/erişim/Aç.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Her firmada etiketli durum ve44px Aç;12lik kapsam açıklaması.
- **Etkileşim / ana işlem:** Firmayı aç.
- **Loading / empty / error / success:** L:summary; E:hedef yok/filtre boş ayrı; H:kısmi bağlantı Bilinmiyor; S:güncel sayfa,selected target.
- **API ve korunacak kural:** `GET /api/targets?page&search&access&includeSummary=true` 12'lik sayfa; erişim filtresi mevcut sayfadaki en fazla 12 hedefe uygulanır; kısmi bağlantı hatası Bilinmiyor; yeni firma ekleme yok
- **Taslak:** [Görsel taslak](previews/index.html?screen=O02); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### O03 — Abonelik kaydı

- **Mevcut konum/rol:** O03 seçilen firma, dönem/hareketler; SubscriptionOperator + MFA.
- **Kaynak:** [SubscriptionOperator](../../src/Web/src/features/subscription-operator/SubscriptionOperator.tsx), [operatorApi](../../src/Web/src/features/subscription-operator/operatorApi.ts).
- **Amaç ve mevcut işlev:** Seçili firmanın dönem ve ödeme hareketlerini yönet. GET /api/targets/:targetId/subscription?page&periodId&paymentsPage
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Firma adı/ID→toplam gecikmiş borç→dönem4bilgi→hareketler.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Kimlik üstte kalır;bilgi çiftleri ve hareket satırları dikey.
- **Etkileşim / ana işlem:** Dönem ekle / Ödeme kaydet.
- **Loading / empty / error / success:** L:ledger; E:dönem yok; H:503/409; S:sunucu defteri ve doğrulanan ödeme;12/20sayfalama.
- **API ve korunacak kural:** `GET /api/targets/:targetId/subscription?page&periodId&paymentsPage` Hedef adı/ID, gecikmiş toplam ve dönem seçimi; 12 dönem/20 hareket sayfalama; firmalara dönüş odağı
- **Taslak:** [Görsel taslak](previews/index.html?screen=O03); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### O04 — Abonelik işlem formu

- **Mevcut konum/rol:** O04 dönem/ödeme/düzeltme/geri alma formu; SubscriptionOperator + MFA.
- **Kaynak:** Aynı dosya, manual popover.
- **Amaç ve mevcut işlev:** Dönem/ödeme/ters hareket/düzeltmeyi doğru hedefe kaydet. Aynı ledger altında POST /periods, /payments, /payments/:id/reverse, /payments/:id/correct
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** Açılır görev formunda hedef kimliği,kayıt ve tutar,tarih/referans/gerekçe.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** Viewport sınırında dikey form;keyboard ve hedef görünür.
- **Etkileşim / ana işlem:** Kaydet / belirsizde Aynı işlemle yeniden dene.
- **Loading / empty / error / success:** L:submit; E:boş form; H:400/409/unknown; S:kayıt/ters hareket;para tahsil/iade değil.
- **API ve korunacak kural:** Aynı ledger altında `POST /periods`, `/payments`, `/payments/:id/reverse`, `/payments/:id/correct` Bankadan doğrulanmış ödeme kaydı; tahsilat/iade değil; ters hareket, version/requestKey; busy/uncertain durumunda hedef/çıkış kilidi; yeniden girişte hedef/taslak korunması
- **Taslak:** [Görsel taslak](previews/index.html?screen=O04); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

### O05 — Legacy API uyumu

- **Mevcut konum/rol:** O05 legacy tek hedef API uyumu; SubscriptionOperator + MFA.
- **Kaynak:** [SubscriptionLedger.cs](../../src/Operator/SubscriptionLedger.cs), operatorApi.
- **Amaç ve mevcut işlev:** Tek-hedef eski API uyumunu koru;ayrı ürün ekranı yaratma. /api/subscription aynı mali yolları taşır; çok hedefte seçilmemiş legacy yol kullanılamaz
- **Yeni yapı / bileşenler:** C01 Button, C03–C06 alanlar, C21 Alert, C23/C24 boş/hata; gereken C28 Pagination.
- **Desktop:** O03 kompozisyonu;teknik bağlama notu galeri dışında.
- **Tablet:** 768px: kapalı mobil menü; içerik kendi genişliğine göre tek/iki sütun; form alanları asla dar kolonlara sıkıştırılmaz. Aynı API/işlem ve bilgi sırası korunur.
- **Mobil:** O03 ile aynı.
- **Etkileşim / ana işlem:** Yeni UI eylemi yok.
- **Loading / empty / error / success:** L/E/H/S:O03;çok hedefte seçilmemiş legacy yazma409;bu bir route değil.
- **API ve korunacak kural:** `/api/subscription` aynı mali yolları taşır; çok hedefte seçilmemiş legacy yol kullanılamaz Yeni menü/route ekleme nedeni değildir; UI açık seçili hedef yolunu kullanır; legacy uyumluluk kaldırılmaz
- **Taslak:** [Görsel taslak](previews/index.html?screen=O05); 1280/768/390/320 genişlik seçimi veya tarayıcı resize.

## Aynı route içindeki kritik varyantlar

| Yüzey | Aynı taslak içinde gereken varyantlar |
| --- | --- |
| M06/M07/M08/M11 | Aktif/pasif,sürüm409,dirty,onay/silme;aynı kişi/görevde kalma |
| M12–M18 | Gün/hafta,filtre boş,sayfa2,read-only,Pending onay,gelecek Confirmed taşı/iptal,başlamış Confirmed tamamla/gelmedi,terminal read-only,unknown işlem,dispatch kapalı/started/suppressed |
| M20/M21 | Boş/üretildi/üretim belirsiz,tek gösterim kodu temizlenmesi;sentetik maskeli kod örneği |
| M22–M24 | Owner üç görev,Staff yalnız parola,doğrulanmamış/kapalı kanal,MFA yenileme ve tek gösterim kodları |
| A01–A04 | Login,me loading,MFA TOTP/recovery,setup parola/anahtar+enable,recovery codes,hesap MFA açık yeniden giriş |
| A05–A09 | Kanal açık/kapalı,manuel/link reset,Staff reset,davet geçersiz/kullanılmış,verify kanıtsız/başarılı/süresi dolmuş |
| P01–P05 | Katalog/çalışan/slot boş,field errors,429süre,resend,OTP geçersiz/expired/doğrulandı,create unknown,403 tekrar yetki,409 yeniden seçim,503 gönderim yok |
| P06/P07 | Pending/Confirmed/Cancelled/Completed/NoShow,kanıt yok/geçersiz,access link hazırlanamadı/rotate,clipboard fallback,iptal süresi doldu,unknown iptal |
| O01–O04 | Login/TOTP/recovery/setup/codes;firma bağlantısız/filtre boş;dönem yok;dönem/ödeme/ters/düzeltme formları;409/unknown ve yeniden girişte korunan hedef |

Varyantlar bu belgede layout/durum sözleşmesiyle kapsanır. Galerinin durum seçicisi loading/empty/error/success/409/unknown/read-only/403/503 örneklerini gösterir; bunlar gerçek HTTP response testi değildir. Input alt hata ve spesifik kod süreleri, asıl uygulama görevinde gerçek handler ile bağlanır.

Galeride ayrıca aynı route'ların şu somut varyantları bulunur: [S01 Staff hesabı](previews/index.html?screen=S01), [A02R MFA kurtarma](previews/index.html?screen=A02R), [A03E MFA etkinleştirme](previews/index.html?screen=A03E), [O04P ödeme](previews/index.html?screen=O04P), [O04R ters hareket](previews/index.html?screen=O04R), [O04C düzeltme](previews/index.html?screen=O04C), [P05V doğrulandı/son gönderim](previews/index.html?screen=P05V), [P06P bekleyen sonuç](previews/index.html?screen=P06P). Bunlar yeni ürün route'u değildir. Normal P05'te son gönderim doğrulamaya kadar kapalıdır.

## F01 — Gelecek dashboard konsepti

Ayrı [konsept](previews/index.html?screen=F01); **mevcut route ve backend yok**. Desktop: bordo kimlik + sayfa başlığı; üç ölçüm yuvası (bugün/hafta,gelir,memnuniyet),altında gündem ve analitik alanı. Mobil: başlık→tek kolon ölçüm yuvaları→gündem→analitik boşluğu. Gelir/memnuniyet değerleri “— / veri kaynağı tanımlanmadı”; trend/yüzde verilmez. Mevcut week sayıları olası adet kaynağıdır,gelir değildir. Hangi kartların gerçekten yapılacağı ve gerekli API’ler [15](15-future-feature-api-requirements.md) ayrı değerlendirmesinde. Konsept normal menüye eklenmez.

## Taslak kalite/kanıt sınırı

Wireframe ve gerçek fontlu görsel taslak üretildi; mevcut uygulamanın V2 ekranları uygulanmadı. Font/render/taşma kontrolü yalnız galeriye aittir. Mevcut backend ile işlevsel kabul bu teslimin parçası değildir; [06](06-regression-test-plan.md) kapıları sonraki uygulama görevinde gerekir.

Galeri çizim HTML'si production bileşen kaynağı değildir: bazı liste satırları görsel yerleşimi göstermek için div ile çizilir. Uygulamada mevcut semantik liste/table/caption/th ilişkileri ve handler'lar korunur; galeri markup'ı kör kopyalanmaz. Bütün 50 kayıt 1280/390px görüntülendi; dört genişlik otomatik ölçümleri ve inceleme sınırı [13](13-visual-consistency-checklist.md) içindedir.
