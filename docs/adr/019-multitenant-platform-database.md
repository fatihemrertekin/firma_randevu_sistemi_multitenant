# ADR-019 — Database-per-Tenant ve merkezi platform

MT02 tasarımı onaylandı. MT03 merkezi platform temeli, izole ve sentetik yerel PoC kapsamında kabul edildi.

## Uygulama ve veri sahipliği

- Ortak ASP.NET Core ve React, işletme başına ayrı PostgreSQL DB kullanan Modular Monolith olarak çalışır. Başlangıçta tek PostgreSQL instance, ayrı DB ve roller az işletim yüküyle açık veri sınırları sağlar. Ortak süreç veya cluster ihlali, erişebildiği birden fazla işletmeyi etkileyebilir.
- Platform DB, mevcut `OperatorControlDb` ve `control` migration zincirini kullanır. `Servers`, `Installations` ve `OperationAuditLogs` tek envanterdir. `Installation.Id` değişmez TenantId, `Code` normalize slug. `Domain` ve `DomainVerified` gelecekteki özel domain ihtiyacı için korunur. PostgreSQL yerleşimi güvenilir yapılandırmadaki opak sunucu referansına dayanır.
- Operatör ayrı uygulama ve Identity DB kullanır. MFA, CSRF, host-only oturum ve ayrı Data Protection sınırı korunur. MT yerelinde mevcut Identity konteyneri korunur. Platform mevcut işletme PostgreSQL konteynerinde ikinci DB'dir. Üretim yerleşiminin kabulü ayrıdır.
- Müşteri, randevu, işletme Identity ve abonelik/ödeme kayıtları işletme DB'sinde kalır. [ADR-011](011-subscription-record-authority.md) ve [ADR-012](012-central-subscription-targets.md) uyarınca mali transaction kilitleri, trigger, tekrar anahtarı ve Owner salt okunur yetkisi korunur. Merkezi mali tablo veya çift yazım kurulmaz.

## Yönlendirme ve yetki

`control."RoutingTargets"` dahili salt okunur bir görünüm. Yalnız açık `CentralPath` modundaki aktif ve bağlantı metadata'sı eksiksiz kayıtları verir. Mevcut kayıtların varsayılanı `Domain` olarak korunur ve merkezi görünümde yer almaz. Sentetik kayıtlar tenant domain'i veya sahte doğrulama kullanmaz. Aktivasyon MT07'de DB kimliği, rol, şema ve hedefi doğrulayacaktır. Taslak API'si aynı transaction'da Draft ve audit yazar. DB trigger'ı çalışma rolünü yönlendirilemeyen taslağa sınırlar. Güncellemelerde `Version` kontrolü ve `RoutingRevision` artışı korunur.

MT04A merkezi URL kararı, önceki host-only ve işletme başına subdomain kararlarının yerini alır. `panel.firmarandevu.com/isletme/{slug}` yönetim ve `randevu.firmarandevu.com/{slug}` rezervasyon yüzeyleridir. Her yüzey kendi prefix altındaki `/api/…` rotalarına sahiptir. İşletme çözümlemesi sabit host ve o yüzeyin doğrulanmış slug segmentiyle yapılır. Tanıtım ve Operatör hostları ayrıdır. Yerelde `panel.firma.test` ve `randevu.firma.test` TestServer Host başlıkları kullanılır. Wildcard DNS/SSL gerekmez. Mevcut canlı subdomain bağlantıları ayrı geçiş onayı ister. Rezervasyon hostunun kökü ileride marketplace için değerlendirilebilir.

Güvenilen proxy ve host/path doğrulamasını endpoint routing izler. Endpoint yüzeyi, slug ve platform hedefi doğrulanınca tek request scope'a bağlanır. İstemci başlık, cookie, query veya gövdesi DB seçmez. Varsayılan tenant ve fallback yoktur. İş sorgusundan önce aynı açık bağlantıda gerçek endpoint, DB adı, kalıcı TenantId, rol ve EF geçmişi doğrulanır. Yeniden açılışta EF doğrulamayı tekrar yapar. MT04A'da pooling kapalı ve bağlantı sayısı sınırlı.

PostgreSQL sahip rolü NOLOGIN. Ayrı migrator, operatör platform yöneticisi, routing okuma, Operatör Identity, tenant runtime ve mali yazma rolleri kullanılır. Routing rolü görünümü ve yalnız migration kimliği sütununu okur. Platform ve tenant marker'ları DB OID'ye bağlı PostgreSQL katalog kayıtlarıdır. Endpoint ve runtime secret referansları ayrı yerel profil haritalarına bağlıdır. Credential tenant, endpoint, DB ve rolle eşleşmelidir. Profil yalnız MT04A sentetik loopback kabulü içindir. TLS ve gerçek ağ sınırları production kabulüne dahildir.

MT04A `Synthetic` modu yalnız Development'ta ayrı ve geçici kabul içindir. Ürün, Identity, yönetim CLI ve worker kayıtları bu modda kapalıdır. `SingleTenant` geçiş modu mevcut 9080'i korur. Sentetik profil ve geçici mod, tenant-bound Identity ve ürün yönlendirmesi MT04B ve MT05'te kabul edildikten sonra kaldırılır. Ortak panel girişi işletme kodundan tenant giriş yoluna gider. Kullanıcı kendi DB'sinde kalır, oturumun doğrulanmış TenantId değeri istekle eşleşir. Cookie Path erişim sınırı değildir. Tenant key ring/kriptografik amaç seçenekleri MT04B'de değerlendirilir. React ve ürün API'leri tenant prefix'ini MT05'te kullanır. Operatör anahtar sınırı ayrıdır.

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
| MT04A | Fail-closed resolver ve scoped DB. Yerel sentetik kabul tamamlandı. |
| MT04A-P | [Sınırlı yerel sentetik kabul ve mimari devam kararı](../MT04A-P-PERFORMANCE.md) |
| MT04B | Tenant kimlik ve oturum güvenliği |
| MT07 | Öne alınan asgari güvenli provisioning otomasyonu |
| MT08 | Minimum yedek ve restore doğrulamasından sonra öne alınan asgari güvenli migration otomasyonu |
| MT05A/B/C | Ürün, rezervasyon ve worker modüllerinin tenant-aware uyarlaması |
| MT06 | Kapsamlı yerel PoC ve güvenlik kabulü |
| MT09 | Operatör yönetimi ve açık hedefli mali işlemler |
| MT10 | Gelişmiş yedekleme, restore ve tenant taşıma |
| MT11 | İleri ölçeklendirme, kaynak ölçümü ve birden fazla sunucu |
| MT12 | Staging, izinli CI, tam regresyon ve pilot |

MT07 ve MT08'de yalnız asgari güvenli otomasyon ürün modüllerinden önce alınır. Migration otomasyonu öncesinde minimum yedekleme ve restore mekanizması doğrulanır. MT04B ve MT05A kabulü, aynı origin'i paylaşan tenant'ların oturum, XSS, cookie, CSRF, tarayıcı depolama ve cache izolasyonunu kapsar.

MT04A-P kararı, yerel geliştirmede Database-per-Tenant, sabit panel ve rezervasyon URL'leri, ortak ASP.NET Core ve React, mevcut platform DB ve ayrı Operatör Identity ile devam etmektir. Varsayılan `Pooling=false` korunur. Havuz seçenekleri benchmark'a özeldir. Shared Database + RLS dönüşümü, Redis, PgBouncer ve ek altyapı kapsam dışıdır. MT04B ayrı başlangıç onayı gerektirir.

VPS staging ertelendi. 100 tenant gerçek altyapı kapasite kabulü MT06 sonrasında ve production pilotundan önce yapılır. Production kapasite onayı başarılı staging kabulüne bağlıdır. Herhangi bir üretim havuzu etkinleştirilmeden önce tam negatif güvenlik matrisi, credential rotasyonu, session reset, eski havuzların temizliği ve toplam fiziksel bağlantı bütçesi doğrulanır.

Açık konular MT04B anahtar uygulaması, gerçek ingress/TLS ve egress kabulü, 17 → 18 prova gereksinimi, veri aktarım yetkisi, kapasite ve ölçülen RPO/RTO'dur. [MT00 referansı](../MULTITENANT-BASELINE.md) · [Durum ve açık teknik borçlar](../STATUS.md)
