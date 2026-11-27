# V2 tasarım galerisi

GÖREV 3: [gerçek bileşen kalite sayfası](component-quality.html) ve [uygulama/kalite raporu](../16-foundation-quality-report.md) eklendi. Aşağıdaki statik taslaklar GÖREV 2 kaydıdır; boyutlarda yeni GÖREV 3 sözleşmesi ve çalışan `tokens.css` önceliklidir.

[index.html](index.html) dosyasını tarayıcıda açın. Ekran ve durum seçicileri yalnız bu bağımsız taslağı değiştirir; uygulama veya API'ye bağlanmaz. Pencereyi 1280/768/390/320px genişliklerde inceleyin. `?screen=P01` örneği koyu rezervasyon; `?screen=M13` haftalık gündem; `?screen=C01` font/kontrol örneğidir. `embed=1` yalnız dış galeri araçlarını gizler, taslak/sentetik bandını korur.

- 50 mevcut envanter kaydı + layout/kontrol/gelecek konsepti + 8 mevcut route varyantı = 61 taslak yüzeyi.
- [screens.json](screens.json): kaynak envanter/rol/API ve yerleşim sözleşmesi; çalışan uygulama route yapılandırması değildir.
- [token-reference.json](token-reference.json), [contrast-checks.json](contrast-checks.json): tasarım değerleri ve sabit renk ölçümleri.
- [preview-checks.json](preview-checks.json): dört genişlikte yalnız taslak render ölçümü. [screenshots](screenshots) altında desktop/mobile122 PNG.
- [font-provenance.json](fonts/font-provenance.json): kaynak, hash, Türkçe glif/₺ ve tnum kontrolü. [Bricolage lisansı](fonts/BricolageGrotesque-OFL.txt), [Onest lisansı](fonts/Onest-OFL.txt) fontlarla birlikte korunur.

Tasarım dosyaları production bundle'a import edilmez. Native tarih/select/radio görüntüsü platforma göre değişebilir. İşlem düğmeleri kayıt göndermez; inputlar örnek değerlerdir. Tablo/liste çizimleri ve durum simülasyonu production HTML/handler yerine kopyalanmaz. Gerçek entegrasyon kabulü üst dizindeki [regresyon planına](../06-regression-test-plan.md) aittir.
