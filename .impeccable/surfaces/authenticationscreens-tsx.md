---
version: 1
slug: "c-web-src-features-auth-authenticationscreens-tsx"
primary_target: "src/Web/src/features/auth/AuthenticationScreens.tsx"
related_targets: ["src/Web/src/features/auth/AuthenticationScreens.module.css","src/Web/src/features/auth/OwnerEmailConfirmation.tsx"]
---

# Authentication surface

Mode: operate. Audience: existing Owner and Staff accounts. Scope: login and existing anonymous identity screens; preserve API, DTO, cookie, CSRF, role and busy/error behavior. No management screen redesign, new capability or dark mode.

Approved desktop comp: .impeccable/mocks/decision/login-cream-photo-desktop-v2.png
Approved mobile comp: .impeccable/mocks/decision/login-cream-photo-mobile-v2.png
Approval: human message “onaylıyorum”, 2026-10-04, after the revised cream/photo comps and implementation scope were presented.

## Direction contract

THESIS: İlk fotoğraflı girişin geniş yapısını açık krem temaya taşır; sade standart kontroller ana işi görünür tutar.

OWN-WORLD: Kullanıcı paleti 001524/15616D/FFECD1/FF7D00/78290F; krem geniş zemin, petrol bağlantı, lacivert yazı, turuncu düz eylem ve sıcak kahverengi vurgu. Fotoğraf ayrı raster; metin/alan/düğme semantik kod.

STORY: Kullanıcı hesabıyla girer; gerektiğinde MFA tamamlar. Parola kurtarma ve çalışan daveti açık ikincil yollardır. Başarı yalnız sunucu onayından sonra.

FIRST VIEWPORT: Solda yaklaşık üçte bir krem form, sağda tam yüksekliğe yayılan salon arka planı/karşılama. Metin altı krem katman. Mobilde kısa fotoğraflı üst alan ve tek sütun form; kurtarma ayrı dokunma satırında.

FORM: Kullanıcının sabitlediği ilk giriş yerleşimi; önceki motor araştırması ab68271f/aday 3, kullanıcının renk/yapı tarifi bu atamayı geçersiz kıldı. Gönderim aynı formda görünür durum değişimiyle kalır; süslü hareket yok.

FINISH: unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance

Constraints: 320/390/768/1280px, 44px targets, keyboard/focus/reduced-motion, WCAG AA, Turkish, strict TS/CSS Modules and centrally recorded tokens. Exact user palette wins over sampled mock colors. No fundamental UI text/control baked into images. Photo proportion on mobile may adapt for short viewport/keyboard, as stated in the approved brief.

## Kullanıcı düzeltmesi — 06.10.2026

Yalnız ilk girişte önceki 18 px ana işlem, 16 px yardımcı metin ve genişlikler geri alınır. MFA ve diğer kimlik ekranlarında kompakt butonlar korunur. Kullanıcının mevcut ekran üzerinde doğrudan istediği dar düzenlemedir; yeni ekran/taslak veya başka aşama başlatılmaz. Kabul kanıtı P02 planındaki mevcut yüzey düzeltmeleri kaydına eklenir.

## Beni hatırla — 16.10.2026

Kullanıcı mevcut giriş formuna “Beni hatırla” eklenmesini istedi. Parola ile giriş düğmesi arasında varsayılan kapalı, klavyeyle kullanılabilir ve en az 44 px etiket hedefli kutu bulunur; altındaki açıklama 8 saatlik süreyi ve yalnız kişisel cihazda kullanımı belirtir. Mevcut tek sütun/mobil yerleşim, fotoğraf, renkler ve tokenlar korunur. Tercih parola, MFA ve kurtarma kodu isteklerine gider; başarı yalnız mevcut API onayıyla gösterilir. İkinci adım atlanmaz; yükleme sırasında kutu kilitlenir, hata mesajları ve CSRF korunur. Yeni ekran veya görsel sistem değişikliği yoktur.

## Form altı düğme hizası — 27.10.2026

Kullanıcı mevcut parola yenileme, çalışan parola sıfırlama/davet ve MFA uygulama/kurtarma kodu ekranlarında input altındaki iki düğmenin aynı satırda input genişliğini eşit paylaşmasını istedi. Form içindeki işlem satırı 320/390/768/1280 px'te iki eşit sütundur; arada mevcut token boşluğu kalır, dış kenarlar inputla hizalanır. Ortak parola sıfırlama formunun işletme sahibi sürümü de aynı davranır. Kompakt yazı/boyut, renkler, fotoğraf ve ayrı satırdaki alternatif işlemler korunur. İlk giriş ve form dışında duran hesap e-postası doğrulama satırı değişmez. Bu doğrudan kullanıcı düzeltmesi önceki kompakt düğme kararının yalnız genişlik/yerleşim kısmını günceller; yeni ekran veya API değişikliği değildir.

## Beni hatırla süresi — 27.10.2026

Kullanıcı seçili “Beni hatırla” oturumunun 8 yerine 12 saat sürmesini istedi. Yardım metni 12 saati söyler; varsayılan kapalı kutu ve mevcut yerleşim korunur. Yeni başarılı parola/MFA uygulama kodu/MFA kurtarma kodu girişinde seçili oturum 12 saatlik kalıcı çerez kullanır. Seçilmeyen veya tercih gönderilmeyen girişte 8 saatlik geçici oturum korunur; bekleyen ikinci adım 5 dakika kalır. MFA ve çıkış davranışı değişmez; mevcut açık çerezlerin süresi geriye dönük uzatılmaz. Bu karar 16.10.2026 kaydındaki seçili süreyi günceller; yeni ekran veya görsel sistem değildir.


## Kullanıcı düzeltmesi — 10.11.2026: genel marka grafiği

FirmaRandevu yazısının solunda mevcut beyaz ürün logosu kullanılır. Sektöre özgü salon fotoğrafı kaldırılır; aynı sol panelde düz, dekoratif takvim/saat geometrisi bulunur. Grafik aria-hidden ve etkileşimsizdir; takvim/uygunluk verisi, sahte istatistik veya yeni işlev değildir. Formlar, metinler ve auth akışları korunur. Mobilde kısa logo/marka başlığı sürer, büyük grafik gizlenir. Bu doğrudan mevcut yüzeye yönelik kullanıcı düzeltmesidir; yeni ekran değildir.
