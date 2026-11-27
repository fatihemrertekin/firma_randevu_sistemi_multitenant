# Hetzner pilotu yükseltme öncesi kontrol listesi

Bu liste, Çalışan Hesapları Paket 6 ve iki CLS düzeltmesinin ardından ayrı onaya sunulacak pilot yükseltmesi içindir. Canlı envanter, yedek, restore ve dağıtım adımları bu incelemede çalıştırılmadı. Önceki yerel kanıtlar [Paket 6 kabul raporunda](staff-account-final-acceptance.md), genel işletim adımları [OPERATIONS](../OPERATIONS.md) belgesindedir.

## Canlıdan yetkili oturumda alınacak envanter

| Kayıt | Şimdiki kanıt | Yükseltme kapısı |
| --- | --- | --- |
| Çalışan kaynak SHA, `sha-` etiketi ve imaj digest’i | Canlı değer doğrulanmadı. `4ceaae636d8347dd00221cc1ba5332b91b81b03a`, Paket 6’nın main SHA’sıdır. | Coolify hedefi ile çalışan konteynerin OCI revision’ı ve digest’ini karşılaştırın. Eski digest’i geri dönüş adayı olarak saklayın. |
| Canlı PostgreSQL migration geçmişi | Canlı liste doğrulanmadı. Hedef kaynakta 43 migration var. | Firma DB/InstanceId eşleşmesini doğrulayın ve `__EFMigrationsHistory` listesini kaydedin. Liste hedef geçmişin birebir ön eki olmalı. Tanınmayan migration veya boşlukta durun. |
| Hedef | CLS PR’ı onaylı squash ve main CI sonrası kesinleşir. | Son birleşme SHA’sı, CI bağlantısı, anahtar/yedek manifesti, SQL hash’i ve çekilecek `linux/amd64` digest aynı teslim kaydında bulunsun. |

## Yedek ve izole prova

- PostgreSQL için tutarlı `pg_dump -Fc`, uygulama Data Protection anahtar volume’u ve gerçekten kullanılan diğer kalıcı mount’ları kapsayın. TLS ve kurulum yapılandırmasını sırları maskeleyen bir envanterle eşleştirin. Şifreli, sunucu dışı kopyanın checksum ve geri okuma sınamasını kaydedin.
- Ayrı ağ, boş volume, firma kimliği ve gönderim engeliyle restore provası yapın. Sırları terminal çıktısına veya Git’e koymayın. Restore edilen kullanıcı oturumları ve tek kullanımlık bağlantıları [geri yükleme prosedürüne](../OPERATIONS.md) göre ele alın. Hedef APP digest’iyle şema, veri özetleri, Owner/Staff rolleri, MFA, kısıtlı DB grant’leri ve iki yeniden başlatma ölçülsün. RPO ve RTO ölçülmeden bakım penceresini kesinleştirmeyin.
- Paket 6 sentetik kabulü temiz 43, 39→43, aynı betiğin yeniden çalıştırılması ve geçmiş varken 43→42 reddini doğruladı. Canlı yedeğinin izole restore kabulü ayrıca açık.

## Geçiş sırası

1. Canlı başlangıca göre **yalnız eksik** migration’ları aynı kaynak SHA’dan üretin. Eski 38 migration tabanından sıra `RemoveLegacySmsInfrastructure` → `StaffAccountPermissions` → `StaffAppointmentCreationAudit` → `StaffAppointmentStatusAudit` → `StaffAppointmentMoveAudit`. Şema zaten 39 ise ilk adım uygulanmış demektir. SMS temizliği yedi tarihsel tabloyu ve bir fonksiyonu kaldırır. Yedekte tarihsel verileri doğrulayın ve bu etkiyi ayrı onaya bağlayın.
2. Bakım süresini duyurun. Kurulumun bütün HTTP yazıcıları, worker’ları ve varsa ayrı operatör yazıcısını durdurup devam eden işleri ve bildirim kuyruğunu uzlaştırın. Eski sürümün yeniden başlatılmadığını doğrulayın. Son şifreli yedeği ve eski digest’i sabitleyin.
3. Migration’ı ayrı yetkili tek oturumda kontrollü ileri yönde çalıştırın. Şema ve grant’leri 43’e ve hedef kaynak listesine göre doğrulayın. Uygulama rolünde şema oluşturma ve audit satırlarını düzenleme/silme kapalı kalmalı. Hata halinde yazmaları kapalı tutup nedeni inceleyin.
4. Güncel manuel pilot prosedürüyle Coolify Git hedefini tam SHA’ya sabitleyin. Ayrı onaydan sonra bir kez dağıtım isteyin ve UUID’yi izleyin. Pilot mevcut Coolify Dockerfile yapısını kullanır. İsteğe bağlı GHCR yayını ayrı onaylı iştir. GHCR digest eşitliğini varsaymayın. Proxy, HTTPS, DB ağı, sırlar ve kalıcı mount’ların sahaya ait eşleşmesini onaylayın.
5. `live`, `ready`, sağlık logları ve sunulan varlıkların revision’ını doğrulayın. Sentetik Owner ile Çalışan Erişimleri, Staff ile MFA sonrası ajanda, telefon izni ve izinli taşıma/atama kontrollerini yapın. Yetkisiz doğrudan erişim, izin iptali, güvenli hata ve audit izi kabulünden sonra yazmaları ve önceden onaylı gönderimleri sırayla açın.

## Geri dönüş kararı ve paralel çalışma

- Eski imajı yalnız hedef şemayla uyumlu olduğu restore provasında kanıtlanırsa kullanın. Mevcut izinler veya Staff denetim geçmişi oluştuğunda aşağı migration’lar reddedilebilir. `StaffMoved` ya da taşıma snapshot’ı 43→42’yi engeller. SMS tablolarını geri oluşturmak eski tarihçeyi geri getirmez.
- Tercih, yazmalar kapalıyken aynı şemayı destekleyen ileri düzeltmedir. Eski yedeğe dönüş sonradan yazılan veriyi kaybettirebilir. Bu karar ayrı onay, kayıp aralığı, tek yazıcı doğrulaması ve kimlik/erişim mutabakatı gerektirir.
- [PR #271](https://github.com/fatihemrertekin/firma_randevu_sistemi/pull/271) ayrı teslim olarak `34c0a74a73aa7583c88cb24a6cb6911d0e6d68c4` ile main’e alındı. Güncel [manuel pilot release prosedürü](../PRODUCTION-RELEASE.md) tam main CI paketini, SQL ve grants hash’lerini, ağsız restore provasını, tek bakım transaction’ını ve `incomplete.json` uzlaştırmasını zorunlu kılar. Pilot çalıştırmak için ayrı onay gerekir.
