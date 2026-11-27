# Çalışan hesabı: Salt okunur operasyon erişimi

Paket 2, Paket 1'de kaydedilen izinlerden randevu, personel, hizmet ve müşteri telefonu okumalarını etkinleştirir. Giriş yapan çalışan hesabı, hizmet veren personel kaydından bağımsızdır. MFA ile tamamlanmış oturum ve güncel izin kaydı hem menüde hem API'de değerlendirilir.

| İzin | Staff erişimi |
| --- | --- |
| `AppointmentRead` | İşletmenin günlük ve haftalık ajandasını, bütün personelin randevularını ve randevu ayrıntılarını okur. Çalışan filtresi kimlik, ad ve aktiflik bilgisi kullanır. |
| `CustomerPhoneRead` | `AppointmentRead` ile birlikte randevu ayrıntısındaki telefonu açar. Ajanda listelerinde telefon alanı bulunmaz. |
| `PersonnelRead` | Personel listesi, profil, haftalık çalışma planı ve atanmış hizmet adlarını okur. |
| `ServiceRead` | Hizmet listesini, durumunu, süresini ve güncel fiyatını okur. |

Randevu oluşturma, taşıma, durum değişikliği, dışa aktarma, mesaj ayarları ve yönetim yazmaları Owner yetkisindedir. Önceden kaydedilmiş Staff yazma bayrakları bu uçları açmaz. İzin düzenlemesi mevcut Staff oturumunu geçersiz kılar. Yeni migration veya PostgreSQL yetkisi gerekmez. Paket 1'in şeması tabandır.

## Kabul

- Çalışan menüsü, doğrudan rota erişimi, MFA öncesi 403, telefon iznine göre JSON alanı, Owner telefon erişimi ve izin iptali için regresyon kontrolü.
- Gerçek ASP.NET Core ve iki ayrı PostgreSQL veritabanı ile dokuz tarayıcı/API senaryosu. İki personel, günlük/haftalık ajanda, sayfalama, filtre, izin kapsamı, yazma reddi, oturum iptali ve diğer işletmenin nesnesi için 404 doğrulandı.
- Chromium 320, 390, 768 ve 1440 px. WebKit 320 ve 390 px. Dar menüde klavye odağı ve yatay taşma kontrol edildi. Görseller sentetik veriye aittir.
- Test uygulamaları yalnız loopback üzerinden yayınlandı. Uygulama ağları dışarıya kapalıydı. Her iki veritabanında WhatsApp iş, deneme ve teslimat kayıtları sıfırdı.

## Görseller

- [Günlük ajanda, 390 px](previews/staff-access-package-2/ajanda-390.png)
- [Haftalık ajanda, 1440 px](previews/staff-access-package-2/hafta-1440.png)
- [Telefon izni olmayan randevu ayrıntısı, 390 px](previews/staff-access-package-2/telefon-390.png)
- [Personel çalışma saatleri, 1440 px](previews/staff-access-package-2/saatler-1440.png)
- [Hizmet ayrıntısı, 1440 px](previews/staff-access-package-2/hizmet-1440.png)

Fiziksel mobil cihaz ve ekran okuyucu kabulü açık. Gerçek sağlayıcı gönderimi test kapsamının dışındadır.
