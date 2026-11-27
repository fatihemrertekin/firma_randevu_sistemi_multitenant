# Firma Randevu V2 — Görsel tutarlılık ve UX kabul listesi

Tarih: 06.11.2026. İki kapı vardır: **taslak teslimi** ve **gelecek production UI kabulü**. Birinin işaretlenmesi diğerini tamamlamaz. Tüm ekran ID'leri [11](11-page-wireframes.md), gerçek testler [06](06-regression-test-plan.md).

## 1. Tasarım incelemesi

| Kontrol | Hedef / kanıt | Bu teslimin kapsamı |
| --- | --- | --- |
| Kullanıcı kararı | Bordo/kırmızı,Onest/Bricolage,açık yönetim/koyu public | [07](07-final-design-decisions.md) sabit kararları |
| Tam envanter | M00–M26,A01–A10,P01–P08,O01–O05 | 50kayıt,embedded/state/API-uyumu ayrımı; [11](11-page-wireframes.md) |
| Ortak bileşenler | 30bileşen ×14boyut | [10](10-component-specifications.md); gereksiz kütüphane kurulmadı |
| Token tutarlılığı | Rol/semantik eşleşme; açık/koyu action ve focus | [09](09-design-tokens.md), [token-reference.json](previews/token-reference.json) |
| Font kanıtı | Dosya/lisans/hash/TR/₺/tnum | [font-provenance.json](previews/fonts/font-provenance.json); product fontları değişmedi |
| Kontrast | Normal4.5,büyük/UI3.0 hedef;turuncu istisnası doğru | [contrast-checks.json](previews/contrast-checks.json) düz renk çiftleri;render'a özgü kabul ayrıca |
| Gerçek fontlu taslak | Başlık/UI aile ayrımı,dört genişlik,taşma/44px | [Galeri](previews/index.html), [render raporu](previews/preview-checks.json) |
| Gelecek özellik etiketi | F01 API yok;CRM/tam takvim ayrı | [15](15-future-feature-api-requirements.md); normal menüye eklenmedi |
| Veri doğruluğu | Sentetik veri etiketi,hayali gelir/score/trend yok | Her taslak üst bandı;F01 ölçümler çizgi/placeholder |
| Sınır | Source/API/DB/env/CI/deploy aynı | Task2 kaynak eşitliği yerel dosya kontrolünde doğrulanır |

Taslak incelemesinde işaretlenebilecekler bunlardır. `preview-checks.json` sonucu okunmadan “bütün görüntüler geçti” denmez. Otomatik taşma ölçümü görsel eleştiri yerine geçmez; başlık hiyerarşisi,koyu kart seçimi,uyarı yoğunluğu,uzun label ve mobil görev sırası ayrıca görüntülerden incelenir.

## 2. Uygulama sırasında her ekran için

- [ ] Aynı scope'ta tüm renkler/ölçüler merkezi token;hardcoded feature rengi yok. Koyu nav'ın text/focus rolleri açık sayfadan bağımsız.
- [ ] H1 Bricolage700 ve tek görev;Onest tablo/alan/uyarı. Heading/key value küçük metin/yardım yerine kullanılmamış.
- [ ] Boşluk ritmi:label8px,form grubu24px,actions16px,panel24px,mobil16px. Radius kontrol8/panel12/dialog16px.
- [ ] Gerçek metinler/uzun ad/para/zaman satırları 320px'te sarılıyor;kritik bilgi ellipsis ile kesilmiyor.
- [ ] Primary görevde bir baskın aksiyon;danger açık fiilli ayrı onay;normal CTA ile karışmıyor.
- [ ] Hover/focus/pressed/selected/busy/disabled/error ayrı ve tutarlı;durum yalnız renkle değil metin/işaretle.
- [ ] Varsayılan,loading,gerçek empty,field error,read error,success;gerekliyse dirty/stale/unknown/read-only/forbidden varyantları var.
- [ ] Her görünen buton gerçek yetkili API/handler'a bağlı;mock başarı/tahsilat/teslim iddiası yok. UI uygunluk/sürüm/rol/borç kararını yeniden hesaplamıyor.
- [ ] RequestKey/challenge/version/ref'ler UI parçalama/route değişiminde korunuyor;unknown tekrar yeni komut üretmiyor.
- [ ] Desktop/tablet/mobile bütün mevcut route ve embedded görevler kayıpsız;Staff yalnız hesabına,MFA kurulmamış Owner yalnız kuruluma erişiyor.
- [ ] Menü/başlık/alan focus'u doğru;Tab/Shift+Tab/Enter/Space/Escape ve skip-link;başlık odağı input odağını gereksiz çalmıyor.
- [ ] Modal ve nonmodal popover ayrımı doğru;inert/trap gerekiyorsa gerçek uygulanmış;Vazgeç açana dönüyor;busy/unknown güvenlik kilidi kaybolmuyor.
- [ ] Native date/select/radio/checkbox semantics korunuyor. OTP tek input ve doğru paste/autocomplete/inputMode.
- [ ] Kontrast render edilmiş default/hover/active/focus/error/selection üzerinde ölçüldü;target≥44px;200%zoom/fallback/reducedmotion.
- [ ] Fontlar local,CSP uyumlu,lisans dosyası birlikte,gerçek WOFF2 TR/₺/tnum doğrulanmış;gereksiz aile/ağırlık/harici font isteği yok.
- [ ] UI bundle/ilk kullanılabilir form fontun yüklenmesine kilitli değil;fotoğraf/gradient okunurluğu bozmuyor.
- [ ] Sentetik screenshot/raporlarda parola/OTP/receipt/bearer/MFA anahtarı maskeli;gerçek PII yok.

## 3. Yüzeye özgü kontroller

| Yüzey | Atlanmaması gerekenler |
| --- | --- |
| Yönetim kabuğu | Bütün mevcut bağlantılar,rol filtresi,güvenli dönüş URL,dirty/busy/profile mount,menü Escape/odak,current URL |
| Hizmet/personel/saat | Liste ve form ayrımı,durum/silme ayrı onay,snapshot geçmiş,pasif salt okunur,sayfalı hizmet seçim taslağı |
| Randevu | Gün/hafta/filtre/pagination,Pending son anı,Confirmed zaman geçişi,terminal read-only,aynı komutla retry,XLSX sınır/PII ve hatırlatma kapalı durumu |
| Abonelik | Mevcut dönem≠tüm gecikmiş borç;vadenin ertesi gün İstanbul kısıtı;okuma/export açık,yazma kapalı;kısmi ödeme tek başına açmaz |
| Auth | Kanal kapalı/manuel/link reset;Owner/Staff ayrı;MFA kurulumu/recovery;tek gösterim kod;parola değişimi sonrası oturum iptali |
| Public |5adım;seçim invalidation;OTP slot tutmaz;son gönderim ayrı;unknown create/cancel;link proof temizliği,kopyalama fallback;yanlış ID/token yetki sağlamaz |
| Operatör | Ayrı origin/kimlik;firma adı+ID;12lik filtre,kısmi unavailable;dönem/ödeme/reverse/correct;unknown hedef kilidi;re-login korunumu |

## 4. İnceleme kaydı

Her bulgu: ekranID/commit/viewport/durum → dosya/konum → kullanıcı etkisi → öncelik → somut düzeltme → tekrar kontrol sonucu. P0 görev yapılamıyor,P1 ciddi kullanım/AA veya veri/yetki kaybı,P2 sınırlı engel,P3 kozmetik. Kaynak veya görsel kanıt olmadan güvenlik açığı/AA geçti ilan edilmez. Tasarım tercihi ile gerçek bug ayrı yazılır.

Uygulama kapanışı:ilgili testler + güncel PR head/main CI + gerekli yerel uygulama/API kabulü ve görseller + açık risk kaydı. Bu listede production UI kutuları henüz işaretlenmez. Şimdiki teslim taslak/dokümantasyondur.

## 5. GÖREV 2 kontrol kaydı — 06.11.2026

| Kontrol | Sonuç |
| --- | --- |
| Doküman kapsamı | 50 envanter kaydı tam; 30 bileşende 14 boyut kontrol edildi |
| Düz renk kontrastı | 95 tanımlı çift hedef eşiğini sağladı; bu sonuç yalnız ölçülen foreground/bg çiftlerine aittir |
| Gerçek font | Türkçe/₺ glif tabloları ve tnum doğrulandı; iki dosya hash'i manifestle aynı; 244 render'da Onest ve Bricolage fontları yüklendi |
| Galeri ölçümü | 61 yüzey/varyant × 320/390/768/1280px = 244 render; yatay taşma veya 44px altı görünür buton/link hedefi yok |
| Görseller | 61 yüzey için 1280 ve 390px toplam 122 PNG; [screenshots](previews/screenshots) |
| JavaScript/ağ | Page error yok; harici HTTP(S) isteği yok; galeri kodunda fetch/XHR/WebSocket çağrısı yok; CSP connect-src none |
| Galeri davranış örnekleri | Dokuz durum örneği ve Menü/Escape/odak dönüşü kontrol edildi; gerçek iş API'si kullanılmadı |
| Kaynak sınırı | Git durumundaki bütün yeni/değişmiş yollar docs/ui-redesign altında; tracked ürün/CI/deploy/env kaynaklarında diff yok |

Görsel eleştiri temsilci ekranlarda yapıldı: haftalık gündem, hizmet mobil listesi, koyu rezervasyon/OTP, giriş, Staff hesabı ve operatör düzeltme formu. İlk ölçümde marka/Aç bağlantısı hedefleri küçüktü; 44px'e çıkarıldı. İncelemede günlük çalışan grupları, OTP doğrulamasından önce kapalı son gönderim ve mobil hizmet satırlarının süre/fiyat hizası düzeltildi. Kısa mobil formların tepeden başlaması ve başlık sözcük boşluğu da doğrulandı. Sonuç, bütün122 görüntünün tek tek uzman erişilebilirlik incelemesinden geçtiği iddiası değildir; bütün yüzeyler otomatik ölçüldü, temsilci görüntüler görsel olarak incelendi.

Açık kabul sınırları: gerçek API/DB/MFA/OTP ve banka/mesaj entegrasyonları çalıştırılmadı; fiziksel cihaz, Safari/iOS klavyesi, ekran okuyucu ve tam WCAG kabulü yapılmadı. Bu sınırlar mevcut ürün koduna dokunulmayan tasarım göreviyle uyumludur. İleride onaylı UI uygulanınca [06](06-regression-test-plan.md) gerçek kabul kapıları gerekir.
