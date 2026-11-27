# ADR-018 — Coolify salt okunur yönetim bağlantısı

Durum: 4.7.5 ve 4.7.6 için kaynak ve sentetik protokol kanıtı. Gerçek Coolify uyumu [P2-B prova kapısında](../plans/P2-B-coolify-lab.md) bekliyor. [Merkezi kontrol şeması](017-operator-control-schema.md) ve [kontrollü pilot release](016-controlled-production-release.md) yürürlükte kalır.

## Karar

Operatör, merkezi ServerId üzerinden `control.Servers` kaydını okur. `ManagementReference`, yalnız sunucu yapılandırmasındaki sabit HTTPS yönetim noktasına çözülür. Aynı referans birçok sunucuda kullanılabilir. Tek Coolify instance ile başlanabilir. Ayrı instance kullanıldığında her birinin referansı ve erişim anahtarı ayrıdır. Coolify UUID, yönetim noktası içinde anlamlıdır. Sunucu adı eşleme anahtarı olarak kullanılmaz.

Salt okunur istemci kodda açıkça izin verilen 4.7.5 ve 4.7.6 sürümleri ile iki `GET` sözleşmesine bağlıdır. Coolify team seviyesindeki `read` görünürlüğünün özellikle sunucu envanterinde geniş olabileceği kabul edilir. Dönen sunucu kimliği kayıtla birebir karşılaştırılır. Kaynakların yalnız izin verilen kimlik, tür ve durum alanları işlenir. Operatör tarayıcısına bağlantı sonucu, zaman ve yalnız doğrulanmış sürüm gönderilir. Coolify erişimi mevcut readiness ve mali işlemlerden bağımsızdır.

## Alternatifler ve bedel

Genel Coolify proxy'si veya pilot release istemcisini paylaşmak, yazma yetkilerini ve uzak veri yüzeyini Operatör'e taşır. Sunucu başına ayrı Coolify kurulumu yönetim maliyetini artırır. Yalnız proje veya environment kapsamlı token güncel sürümde sunucu uçlarını açamaz. Team genelinde `read` kullanılacaksa işletim sınırı ve görünür kaynak kapsamı P2-B'de doğrulanmalıdır. Gereğinden fazla görünürlük varsa bağlantı kapalı kalır ve ayrı team veya ayrı yönetim noktası değerlendirilir.

Bilinmeyen sürümde istemci sunucu sorgusuna geçmeden uyumsuzluk döndürür. Yeni sürümün rotaları, yetkileri ve JSON yapısı kaynak denetimi ve protokol testiyle incelenir. Production etkinleştirmesi için gerçek Coolify ve TLS provası gerekir. Kimlik, kaynak ve yedek eşlemesi [P2 planında](../plans/P2.md) tarif edilir.
