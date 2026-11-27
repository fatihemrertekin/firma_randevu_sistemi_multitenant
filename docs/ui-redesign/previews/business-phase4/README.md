# Faz 4 görsel kanıtları

[Tek galeri](index.html), [masaüstü panosu](desktop-board.png), [mobil panosu](mobile-board.png). PNG'ler tarayıcıdan alınmıştır; imaj üretimi veya çizim değildir. Her pano önce/hedef/gerçek sırasındadır. Galeri altı genişliği ve önce/gerçek, hedef/gerçek modlarını sunar.

- `before/`: UI değişmeden önce, gerçek React route'larında browser-only sentetik GET yanıtları. Gerçek API kabulü değildir.
- `target-*.html`, `target.css`, `prototype.css`, `target/`: bağımsız yeni Faz4 hedefi, genel kompozisyonu son kabul isteğiyle onaylandı; API bağlantısı yoktur. DESIGN ve önceki wireframe yönünün yeni kompozisyonlarıdır.
- `actual/`: gerçek geliştirme kodu5193 + ayrı API8100, normal sentetik Owner/MFA hesabı ve gerçek sunucu kayıtları.
- `states/`: `actual-*` gerçek API validasyonu, başarılı kayıt bildirimi veya mevcut inline onay; diğerleri kontrollü503/yükleme/eksik yapılandırma/uzun metin yanıtlarıdır.
- JSON sonuçları [ayrıntılı teslim raporunda](../../25-business-phase4.md) açıklanır. Tarayıcı testi tam WCAG/Safari/iOS/NVDA kabulü değildir.

Galeri üretimi: depo kökünden `node tests/Web.E2E/business-v2-gallery.cjs`. Bu komut mevcut PNG'leri okur, HTML ve iki pano üretir; gerçek API'ye yazmaz. [Gerçek API fixture koşulları ve test komutları](../../../../tests/Web.E2E/README.md).
