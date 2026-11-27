# V2 kalite paketi 1 — CLS kök nedenleri

Yerleşim kaymaları `394190a54943ff135e83e570f1fd5dbc58e0e36f` kaynaklarının derlenmiş React çıktısında incelendi. Chrome’da sentetik API yanıtı ilgili istek için bekletildi. İlk görünüm ölçüldü, yanıt serbest bırakıldı ve aynı genişlikte yeni konumlar kaydedildi. Her ekran bir kez fontlar hazırken, bir kez web fontları engellenerek ölçüldü. Aşağıdaki puanlar yanıt serbest bırakıldıktan sonra ölçülen kaymaya aittir.

| Ekran | Genişlik | Fontlar hazır | Fontlar engelli | Konum değişimi |
| --- | --- | ---: | ---: | --- |
| Personel hizmet eşleştirmeleri | 768 px | 0,2472 | 0,2396 | Form 428,6 px’ten 931,1 px’e uzadı. Sayfalama başlangıcı 682,2 px’ten 1.153,8 px’e indi. |
| Personel çalışma saatleri | 320 px | 0,1341 | 0,1341 | Durum satırının yerine y=598 px’te 1.141,1 px yüksekliğinde haftalık form açıldı. Form eylemleri ve yardım bölümü görünümün altına indi. |
| Haftalık ajanda | Chrome %200 · 712 CSS px | 0,0380 | 0,0376 | Haftanın günleri ve seçili gün başlığı 151,6 CSS px yukarı kaydı. |

## Doğrulanan nedenler

- **Hizmet eşleştirmeleri.** `StaffServicesEditor`, ilk GET beklenirken durum satırı ve kısa bir iskelet gösteriyor. Yanıt gelince durum alanı kalkıyor, hizmet satırları `fieldset`i büyütüyor ve sayfalama yeni veriyle genişliyor. Profil başlığı ve görev sekmeleri deneyin iki anında da aynı konumdaydı. İlk yüklemedeki seçilen sayfa için gerçek satır ve sayfalama düzenine yaklaşan bir iskelet kullan. Sayfa yenilemelerinde mevcut liste çerçevesini koru. [StaffServicesEditor](../../src/Web/src/features/staff/StaffServicesEditor.tsx)
- **Personel saatleri.** `WeeklyHoursEditor`, `snapshot` gelene kadar kısa bir durum satırı gösteriyor. Yedi günlük düzenleyici geldiğinde daha önce görünür olan eylemler ve açıklama aşağıya itiliyor. Özellikle dar ekranda gerçek gün satırlarının düzenine uyan bir yükleme yüzeyi ayır. Boş, kapalı gün ve hata görünümlerinin aynı yerleşim alanında açılmasını ölç. [WeeklyHoursEditor](../../src/Web/src/components/WeeklyHoursEditor.tsx) · [StaffHoursEditor](../../src/Web/src/features/staff/StaffHoursEditor.tsx)
- **Haftalık ajanda.** `Appointments`, veri beklerken `WeeklyAppointments` gün şeridinin önünde ayrı bir yükleme kartı gösteriyor. Kart kaldırıldığında gün şeridi ve seçili tarih aynı miktarda yukarı taşınıyor. Gün şeridini araç çubuğunun altında sabit tut. İskeleti seçili tarihin sonuç alanına yerleştir. `Listeyi yenile` ve çalışan filtresinin durum satırı değişirken araç çubuğu için aynı alanı kullan. [Appointments](../../src/Web/src/features/appointments/Appointments.tsx) · [WeeklyAppointments](../../src/Web/src/features/appointments/WeeklyAppointments.tsx) · [AppointmentChoices](../../src/Web/src/features/appointments/AppointmentChoices.tsx)

## Ölçüm sınırları ve sonraki kabul

İlk denetimde haftalık ajandanın %200 koşusunda 0,157 CLS ölçüldü. Kontrollü deneyde bekleme ve yanıt anı birbirinden ayrıldığı için aynı puan tekrarlanmadı. Haftalık veri gelmeden önce araç çubuğu ve liste başlığında her iki font koşulunda yaklaşık 0,0362’lik ayrı bir kayma vardı. Bu ek kaymanın filtre durum metni ve araç çubuğunun hangi parçaları arasında ne oranda dağıldığı ölçülmedi.

Personel profilinin gerçek adı ve durum rozetinin ilk gelişi, alt ekranın geciktirilen isteğinden önce tamamlandı. Bu nedenle ana kaymayı açıklamıyor. Personel saatlerinde yanıt öncesi yaklaşık 0,0062’lik ayrı kayma gözlendi. Profil başlığına ait katkı ayrı bir gecikme deneyi gerektiriyor.

Kaymalar aynı genişlikte ve aynı yakınlaştırma ayarında tekrarlandı. Responsive düzen, dar ekranda satırların kapladığı alanı ve görünümde kalan içeriği değiştiriyor. Ölçülen ana kaymayı bir breakpoint geçişi tetiklemedi. Web fontları olmadan ana kaymalar devam etti. Bu deney yavaş font yüklemesinin diğer oturumlara etkisini ölçmüyor.

Sonraki pakette üç ekranın aynı testini 320, 390, 768 ve 1440 px ile gerçek %200’de yinele. Hızlı ve gecikmeli yanıt, boş liste ve hata koşullarında üst kontrollerin konumunu ve CLS ≤0,10 hedefini doğrula.
