# Erişim kısayolları ve elle tarih girişi — yerel düzeltme

10.11.2026 kullanıcı iki mevcut davranış sorununu bildirdi.

AccessManagement kısayolları yalnız HTMLElement.focus çağırdığı için zaten görünür başlıkta kaydırma olmuyordu. Ortak handler başlığı block:start/instant ile açıkça hizalar; odak preventScroll ile taşınır, hedef başlıkta görünür outline ve kısayolda aria-current vardır. Yeni davet aynı handler ile başlığa kaydırıp mevcut e-posta alanını odaklar. Hiçbir child form unmount edilmez: mevcut taslak/kod yaşamı, API, yetki ve busy kilitleri korunur. Bunlar mevcut bölüm kısayollarıdır; ayrı içerik gizleyen yeni bir tab sistemi değildir.

Appointments günlük tarih alanının onChange'i her geçerli ara değerde hemen filter/navigate çağırıp loading ile inputu disabled yapıyordu. Gün1 yazıldığında01 tarihi veya yıl2 yazıldığında0002 yılına istek gidiyor, focus kayboluyordu. Native input korunarak klavye girişi draft tutulur; Enter veya blur geçerli son tarihi uygular. Boş/eksik girişte son uygulanmış gün korunur. Picker/pointer input/change sözleşmesi hemen filtrelemeye devam eder. Gezinme/ok/çalışan filtreleri eski draftı temizler; backend uygunluk kuralları, min/max, isDay, query ve pagination değişmez. Yeni tarih seçici bağımlılığı eklenmedi. Yardımcı title elle yazmayı bitirme yolunu açıklar.

5 mevcut/yeni frontend test dosyası83 test başarılı: dört kısayol/aktif durum/scroll çağrısı/disabled/taslak, elle ara tarih/focus/tek istek, blur/boş giriş, native seçimin hemen uygulanması ve ok/geri gezinmenin draftı temizlemesi. Typecheck, lint ve build başarılı. Mevcut erişim E2E assertionı görünürlük yanında açık hizalama ve aria-current kontrol edecek biçimde güçlendirildi; kapsamlı E2E API matrisi yeniden çalıştırılmış sayılmaz.

Gerçek frontend5200 + izole ASP.NET/PostgreSQL8104 sentetik Owner:390/1440px,8 kısayol (hedef üst hizası veya sayfa sonu clamp, odak/outline/aktif durum), Enter klavye ve Yeni davet odak, draft koruma başarılı. Gün:1→01 ve2→12; ay:11; yıl:0002→0020→0203→2030 gerçek Chrome tuşlarıyla yazıldı. Hiçbir ara değerde URL/API isteği veya focus kaybı olmadı; Enter/blur bir istekle uyguladı.2 native date input/change sözleşmesi kontrolü de geçti. Calendar popover tıklanmadı; yapıldı diye raporlanmaz. UI kontrolleri boyuncaPOST/iş verisi/mesaj yazımı0; sentetik login/MFA yalnız yerel test hesabında, sırlar bellekte tutuldu.

Kanıt `.local/navigation-date-fixes/browser.json`, `tests.log`, `typecheck.log`, `lint.log`, `build.log`, `result.json`. Bu rapor ilk yerel kabul anını belgeler. Sonraki kullanıcı mesajı GitHub teslimi ve8080 güncellemesini yetkilendirdi. Yalnız ilgili frontend/test/belgeler güncel main tabanından hazırlanır; kesin PR/main CI ve derlenmiş8080 kabulü `.local/navigation-date-delivery/delivery.json` kaydından doğrulanır. Production kapsam dışıdır. Safari/gerçek iOS/NVDA ve mevcut PostCSS/bundle uyarıları açık.


## Temiz main CI farkı

İlk PR head CI82/83 geçti; main StaffInvitations.test.tsx eski native input kardeşini bekliyordu. Mevcut shared Input kontrolünün data-ui-control kapsayıcısından sonraki aynı hata mesajı assert edilir. Hata göndermeden ret, sır temizliği, aria-invalid/aria-describedby ve odak assertionları aynen korunur; test silinmedi veya gevşetilmedi. Yerel p13 çalışma ağacında zaten bulunan bu tek satırlık test uyumu dışında başka kaynak alınmadı. İlk başarısız run42844915229 kaydı korunur; yeni head CI yeniden zorunludur.
