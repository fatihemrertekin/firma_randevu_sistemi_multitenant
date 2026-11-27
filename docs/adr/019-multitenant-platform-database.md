# ADR-019 — Database-per-Tenant ve merkezi platform

MT02 tasarımı onaylandı. MT03 merkezi platform temeli, izole ve sentetik yerel PoC kapsamında kabul edildi.

## Uygulama ve veri sahipliği

- Ortak ASP.NET Core ve React, işletme başına ayrı PostgreSQL DB kullanan Modular Monolith olarak çalışır. Başlangıçta tek PostgreSQL instance, ayrı DB ve roller az işletim yüküyle açık veri sınırları sağlar. Ortak süreç veya cluster ihlali, erişebildiği birden fazla işletmeyi etkileyebilir.
- Platform DB, mevcut `OperatorControlDb` ve `control` migration zincirini kullanır. `Servers`, `Installations` ve `OperationAuditLogs` tek envanterdir. `Installation.Id` değişmez TenantId, `Code` normalize slug, `Domain` ilk yönetim hostudur. Coolify metadata'sı isteğe bağlıdır. PostgreSQL yerleşimi dağıtımın güvenilir yapılandırmasındaki opak sunucu referansına dayanır.
- Operatör ayrı uygulama ve Identity DB kullanır. MFA, CSRF, host-only oturum ve ayrı Data Protection sınırı korunur. MT yerelinde mevcut Identity konteyneri korunur. Platform mevcut işletme PostgreSQL konteynerinde ikinci DB'dir. Üretim yerleşiminin kabulü ayrıdır.
- Müşteri, randevu, işletme Identity ve abonelik/ödeme kayıtları işletme DB'sinde kalır. [ADR-011](011-subscription-record-authority.md) ve [ADR-012](012-central-subscription-targets.md) uyarınca mali transaction kilitleri, trigger, tekrar anahtarı ve Owner salt okunur yetkisi korunur. Merkezi mali tablo veya çift yazım kurulmaz.

## Yönlendirme ve yetki

`control."RoutingTargets"` dahili salt okunur bir görünüm. Aktif ve domain'i doğrulanmış, bağlantı metadata'sı eksiksiz kayıtları verir. İnsan onayı gerektiren aktivasyon daha sonra gelir. Onay öncesinde DB hedefi, kalıcı marker, rol, şema uyumu, doğrulanmış domain ve route revizyonu kontrol edilir. Taslak API'si aynı transaction'da Draft ve audit yazar. DB çalışma rolünün INSERT sınırı da yalnız yönlendirilemeyen taslağa izin verir. Güncellemeler beklenen `Version` değerine göre yapılır ve DB, `RoutingRevision` değerini artırır.

MT04 resolver'ı doğrulanmış host veya sabit rezervasyon hostundaki slug ile tenant'ı bulur. Sunucu kestirimi, istemci TenantId başlığı, varsayılan tenant ve fallback yoktur. Tenant yoksa veya platform, marker, rol ve şema doğrulanamıyorsa istek kapalı hata verir. Tenant scope kesinleşmeden işletme DbContext'i açılmaz.

PostgreSQL sahip rolü NOLOGIN. Ayrı migrator, operatör platform yöneticisi, routing okuma, Operatör Identity, tenant runtime ve mali yazma rolleri kullanılır. Routing rolü yalnız görünümü okur. Platform marker'ı DB OID'ye bağlı PostgreSQL katalog kaydıdır. TLS ve dar ACL production kabulüne dahildir. Envanter bağlantı metni ve parola yerine `PostgresEndpointReference` ile güvenilir endpoint, `RuntimeSecretReference` ile dağıtımın güvenilir secret kaynağına işaret eder. MT04 bu iki referansı ayrı allowlist üzerinden çözmeli, literal bağlantı girdisini reddetmeli ve açılan DB'yi doğrulamalıdır.

Tenant key ring'leri ile tenant'a özgü kriptografik amaçların uygulanması MT04B'de karşılaştırılacak. Operatör anahtar sınırı ayrıdır.

### MT04 zorunlu kabul koşulları

- Farklı `ServerId` kayıtları aynı fiziksel PostgreSQL endpoint'ini gösterebilir. MT04A, iş sorgularından önce gerçek endpoint'i, DB kimliğini, değişmez `TenantId` değerini, runtime rolünü ve şema uyumluluğunu doğrulamalıdır.
- Yeni tenant DB'lerinde `PUBLIC CONNECT`, `TEMP` ve ilgili varsayılan nesne yetkileri güvenli biçimde düzenlenir. İzin sınırı MT04A sentetik kurulumlarında ve MT07 otomatik provisioning'inde test edilir.
- Platform ve tenant şema uyumluluğu bağlantı ve yönlendirme sırasında da kontrol edilir. Readiness dışında da doğrulama başarısızsa işlem kapalı hata verir.
- MT04A'da dinamik yönlendirme sentetik kabul kapsamıyla sınırlıdır. Gerçek ürün erişimi için MT04B tenant kimliği ve oturum izolasyonu kabulü gerekir.
- EF migration ile deployment SQL'deki trigger ve grant'ler birlikte doğrulanır.

## İşletim ve ilerleme

Worker açık tenant scope ve sınırlı eşzamanlılıkla mevcut PostgreSQL iş/lease mekanizmalarını kullanır. Webhook ham imza ve doğrulanmış sağlayıcı–tenant eşlemesi olmadan tenant DB açmaz. SMS geri getirilmez. Gerçek sağlayıcılar ağ çıkış kabulüne kadar kapalıdır.

Mevcut 43 işletme migration'ı korunur. Yeni migration'lar açık hedef, şema geçmişi, yedek ve kontrollü pilot/dalga ile uygulanır. HTTP başlangıcında DDL yoktur. Tenant, platform, operatör ve anahtarlar şifreli host dışı yedek ve yanlış hedefe kapalı restore provası gerektirir. İmaj dönüşü uyumlu şemaya bağlıdır. Bir tenant'ın farklı sunucuya taşınması yeni yerleşim, revision ve tek yazıcı koşuluyla yapılır.

| Faz | Kabul hedefi |
| --- | --- |
| MT03 | Ayrı platform DB, envanter ve rol sınırları |
| MT04A–B | Fail-closed resolver, scoped DB ve tenant kimlik sınırı |
| MT05 | Ürün, rezervasyon ve worker uyarlaması |
| MT06 | İki sentetik tenant ile güvenlik ve yerel PoC kabulü |
| MT07 | İdempotent kurulum ve doğrulanmış aktivasyon |
| MT08 | Merkezi migration paketi ve kontrollü sürüm geçişi |
| MT09 | Operatör kataloğu ve açık hedefli mali yönetim |
| MT10 | Yedekleme, restore ve tenant taşıma |
| MT11 | Havuz, kaynak ölçümü ve birden fazla sunucu |
| MT12 | Staging, izinli CI, tam regresyon ve pilot |

Açık konular MT04B anahtar uygulaması, gerçek ingress/TLS ve egress kabulü, 17 → 18 prova gereksinimi, veri aktarım yetkisi, kapasite ve ölçülen RPO/RTO'dur. [MT00 referansı](../MULTITENANT-BASELINE.md) · [Durum ve açık teknik borçlar](../STATUS.md)
