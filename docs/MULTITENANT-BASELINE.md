# Firma Randevu Multi-Tenant başlangıç referansı

| Alan | Değer |
| --- | --- |
| Kaynak | [firma_randevu_sistemi](https://github.com/fatihemrertekin/firma_randevu_sistemi) |
| Kaynak commit | `89ecbd660f7b54dd165b3bae4af55d21525435fc` |
| Kaynak tree | `57ee7cbedf1bf2bb7f9c0c14c3999728dccd001d` |
| Aktarım tarihi | 27 Kasım 2026 |
| Yöntem | Clean Snapshot Import. Sabit commit `git archive` ile çıkarıldı ve her dosyanın blob hash’i kaynak tree ile karşılaştırıldı. |

Yeni deponun geçmişi bağımsız bir kök commit ile başlar. Kaynak Git geçmişi, dalları, etiketleri ve işletim ayarları aktarılmadı.

## Arındırma ve güvenli başlangıç

- `.codex/hooks.json` → `.codex/hooks.json.example` — PostToolUse ve Stop komutlarını pasif örnek dosyada saklama.
- `deploy/.env.production.example` — SMTP ve parola sıfırlama şablonunda mevcut origin yerine örnek pilot origin’i.
- `deploy/production_release.py` — GitHub paket ve Coolify depo kontrolleri yalnız hedef repo kimliğini kullanır. Release komutu varsayılan kaynak pilot dosyasını otomatik okumaz.
- `docs/OPERATIONS.md` — SMTP çalışma zamanı örneğini aynı güvenli pilot origin’iyle eşleştirme.
- `docs/PRODUCTION-RELEASE.md` — Canlı Coolify uygulama kimliği, PostgreSQL konteyneri/TLS adı, ortak ağ, API geçidi ve pilot origin’i yerine örnek değerler. Release komutuna ayrı yapılandırma dosyası açıkça verilir.
- `docs/plans/P2.md` — Mevcut pilot API geçidine ait somut loopback adresi yerine yer tutucu.
- `tests/Deployment/test_production_release.py` — Sentetik Coolify fixture’ı aynı repo kimliğini kullanır. Test senaryosu, kabul koşulları ve kapsamı korunur.

ASP.NET Core ve React kaynakları, mevcut iş kuralları, görseller, bağımlılık kilitleri ve proje talimatları blob düzeyinde korundu. 43 EF Core uygulama migration’ı, operatör kontrol migration’ı, Designer dosyaları ve model snapshot’ları korundu. Dağıtım testi fixture’ında yalnız repo kimliği uyumlandı. Çalıştırarak işlevsel eşdeğerlik doğrulaması bu aşamanın kapsamı dışındadır.

## Mimari karar ve kapsam

Hedef, mevcut teknoloji yığınıyla Multi-Tenant Modular Monolith mimarisidir. Ortak ASP.NET Core ve React uygulaması, başlangıçta ortak bir PostgreSQL instance’ında işletme başına ayrı veritabanı ve ayrı bir merkezi platform veritabanı kullanacaktır. Gelecekte birden fazla sunucu desteklenebilir.

MT00, arındırılmış başlangıç kopyasını ve aktarım doğrulamasını kapsar. MT01, onaydan sonra yerel Docker, veritabanı, test ve sağlayıcı izolasyonuyla başlar. Bu belge mimari uygulama adımı içermez.
