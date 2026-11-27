# V2 görsel onay seti

**Bağımsız HTML/CSS prototipi. React uygulamasına entegre değildir; API, oturum veya kayıt işlemi yapmaz.** Tüm gösterim kayıtları sentetiktir. Üstteki değerlendirme şeridi ürün tasarımının parçası değildir. Mevcut uygulama ekranları ve DESIGN.md değiştirilmedi.

Depo kökünden:

```powershell
node docs/ui-redesign/previews/v2-overhaul/serve.cjs
```

[Son görsel kabul galerisi](final-acceptance/index.html) tek HTML dosyasıdır; 40 görüntü dosyanın içine gömülüdür ve çevrim dışı açılır. [Masaüstü panosu](final-acceptance/desktop-comparison-board.png), [mobil panosu](final-acceptance/mobile-comparison-board.png), [son değerlendirme](../../20-final-visual-acceptance.md). [Yerel galeriyi aç](http://127.0.0.1:5184/docs/ui-redesign/previews/v2-overhaul/final-acceptance/index.html), [etkileşimli prototipi aç](http://127.0.0.1:5184/). Eski `comparison.html` yalnız önceki, beş ekranlı tarihsel karşılaştırmadır. Sunucu yalnız prototip/token/iki font dosyasını sunar; API ve environment dosyalarını sunmaz. Durdurma: terminalde `Ctrl+C`; arka plandaysa başlangıç çıktısındaki PID ile `Stop-Process -Id <PID>`. PID yeniden başlatmada değişir.

## Dokuz öncelikli görünüm

- [Hizmet listesi](index.html?screen=services), [düzenleme](index.html?screen=service-edit), [oluşturma](index.html?screen=service-new).
- [Günlük](index.html?screen=day), [haftalık](index.html?screen=week), [yeni randevu](index.html?screen=appointment-new).
- [Giriş](index.html?screen=login), [MFA](index.html?screen=mfa), [müşteri rezervasyonu](index.html?screen=booking).

Ekran/durum/içerik seçicileriyle normal, boş, loading, hata ve0/1/20/uzun/çok kayıt varyasyonlarını inceleyin. Menüde henüz tasarlanmayan yüzeyler faz bilgisini açar; bu paneller tamamlanmış ekran veya yeni uygulama işlevi sayılmaz. İşletme sahibi görünümü örneklenir; Staff ve bağımsız operatörün yetkili ekranları kaynak envanteri/uygulama planında ayrı tutulur.

## Kanıt ve sınır

```powershell
node docs/ui-redesign/previews/v2-overhaul/verify.cjs
```

Sunucu önceden açık olmalı. Mevcut `tests/Web.E2E/node_modules/playwright` kullanılır; Windows'ta kurulu Chrome, diğer ortamlarda mevcut Chromium gerekir. Yeni paket eklenmedi. [checks.json](evidence/checks.json)396 kombinasyon ve DOM/kontrast sonuçlarını içerir. Ekran görüntüleri [evidence](evidence) altında; önceki gerçek uygulama görüntüleri [before](before), kaynak/tazelik sınırı [before-provenance.json](before-provenance.json) içindedir. Geçmiş kabul görüntüsü yeni ürün entegrasyon testi değildir.

[Öneri ve kapsam](../../17-overhaul-design-proposal.md), [faz/mimari plan](../../18-overhaul-implementation-plan.md), [araç ve kalite raporu](../../19-overhaul-validation-report.md). Referans [mevcut50 kayıt](../../02-page-inventory.md); [27 gerçek route örneği ve kaynak eşleştirmesi](route-verification.json).

Telefon doğrulamasının beşinci adımında gönderim kapalı durumu korunur; kod gönderildi/randevu oluştu başarısı uydurulmaz. Bu prototip gerçek OTP/MFA/kimlik doğrulamasının yerine geçmez. Genel görsel yön ve yalnız Faz 1 kabuk kullanıcı tarafından onaylandı. [Gerçek uygulama kabulü](../../21-global-app-shell-phase1.md); sonraki sayfa redesign'ları ayrı onay bekler.
