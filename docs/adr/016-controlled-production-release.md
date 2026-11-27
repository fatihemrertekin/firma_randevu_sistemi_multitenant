# ADR-016 — Firma bazında kontrollü üretim release

## İhtiyaç

Yeşil CI, çalışacak uygulama ile canlı şemanın uyumunu tek başına kanıtlamaz. Firma verisini, çalışma zamanı yetkilerini ve dağıtılan sürüm kimliğini aynı geçişte doğrulamak gerekir.

## Karar

Başarılı main CI, tam kaynak SHA'ya ve içerik hash'lerine bağlı EF Core SQL aralıklarını üretir. Operatörün VPS'te başlattığı komut CI koşusunu ve arşiv özetini doğrular, yedeği geri yükler ve aynı SQL'i prova eder. PostgreSQL'de firma kimliği, başlangıç geçmişi, advisory lock, SQL, grants ve sonuç kontrolleri tek transaction'da doğrulanır. İlk pilot için tüm geçişler bakım ve operatör onayı ister. Coolify'ın Git tabanlı Dockerfile dağıtımı tam SHA ile pinlenir.

Aynı VPS pilotunda restore ayrı Linux hesabında ağsız systemd birimiyle çalışır. İşletim hesabı yalnız sabit restore birimini başlatabilir. Birim yalnız gereken arşivi ve SQL'i okur. Yerel PostgreSQL araçlarının patch sürümü kaynakla eşleşir. Bellek içi çalışma alanı ve şifreli arşiv depolaması ayrı boyut sınırlarına tabidir. Daha büyük veri için ölçüm sonrası ayrı prova ortamı gerekir.

Release hesabı root tarafından yapılandırılmış tek konteyner/ağ adresini argümansız yardımcı komutla okur. libpq güncel IP'ye bağlanır ve sertifikayı sabit DNS adıyla doğrular. Bu yaklaşım ayrı bir TCP proxy veya Docker port yayını işletme gereksinimini kaldırır. Bedeli root sahipliğinde korunması gereken kısa bir yardımcı dosya ve dar sudoers kuralıdır. Aynı makinede yeni firma eklenirken bu yetki sınırı firma bazında tekrar değerlendirilir.

## Alternatif ve bedel

EF Core Bundle migration kilidini ve uygulanmış geçmişi yönetir. Bu projede ayrıca SQL'i önceden incelemek ve migration ile grants doğrulamasını tek PostgreSQL transaction'ında tutmak gerekiyor. Operatör yerel araçla EF tarafından üretilen SQL'i çalıştırır. Bunun bedeli sınırlı bir sistem hesabı, şifreli yedek alanı ve sürüme bağlı inceleme kaydıdır. Transaction dışında çalışması gereken DDL ayrıca tasarlanır. Dağıtım hatasında kurtarma kararı operatöre aittir.

[Kurulum, kanıt ve geri dönüş](../PRODUCTION-RELEASE.md)
