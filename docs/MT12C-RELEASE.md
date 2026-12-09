# MT12-C — Küçük pilot için release işletimi

Bu akış doğrulanmış Linux yönetim profili üzerinde bir ila üç işletme için sıralı çalışır. Gerçek ortamda uygulama, bakım, imaj değişimi ve veri kurtarma ayrı işletim onayları gerektirir.

1. Temiz hedef checkout'u ve önceki uyumlu checkout'u saklayın. Uygulama ve Operatör için iki revision'ın da incelenmiş OCI config digest'lerini kaydedin. Dağıtım için kullanılan registry manifest digest'lerini de doğrudan imaj incelemesiyle config digest'lerine bağlayın. Yedekleme işi ile çakışmayan bir bakım penceresi ve geri dönüş sahibi belirleyin.
2. `production_operations.py release --step package` çıktısında kaynak/hedef Git commit ve tree'yi, iki imaj çiftini, tam EF zincirlerini, tenant SQL/grant ve platform DDL hash'lerini inceleyin. Sonraki komutlarda aynı `packageSha` değerini `--approval` olarak verin. Yeni tenant migration için `deploy/release-migrations.json` girdisini migration, derlenmiş transaction-uyumlu SQL ve grant hash'leriyle birlikte inceleyin. İlk pilot sözleşmesi eski satırları ve mevcut kolon değerlerini korur. Bunları dönüştüren bir değişiklik, ayrı veri mutabakatı ve prova gerektirir. Platform EF SQL `deploy/operator-control/migrations.sql` içindedir. Ek sıra `onboarding → lifecycle → owner-access → release-routing`. Operatör Identity mevcut bağımsız şema sözleşmesinde kalır. Bir Identity migration geçişi ayrı uygulanabilir şema tanımı gerektirir.
3. `platform-plan` ile mevcut platform ve Identity ayrımını doğrulayın. `platform-apply` için ayrı `--operation` ile geçerli `--key` verin. Araç merkezi DB'leri şifreler, ağsız restore üzerinde DDL'i uygular ve uygulama sonucunu provayla karşılaştırır. İşlem kesilirse aynı parametrelerle yeniden çağırın. Tenant EF değişikliği olmayan bir sürümde, seçili tenant'ların `backup` ve izole `restore` kayıtlarını değişiklik penceresinde işletim sorumlusu doğrular. Bu kanıtı kaydettikten sonra tenant migration adımlarını atlayıp `cutover-check` ile devam edin.
4. Tenant EF değişikliğinde açık TenantId, OperationId, KeyId, başlangıç envanter sürümü ve routing revision ile `plan → prepare → prove → apply` çalıştırın. İlk hata sonraki tenant'a geçişi durdurur. `status` ile kaydı okuyun. `resume` aynı işlem için eksik adımı uzlaştırır. Önceden bakımda, taslak veya kurulumu süren bir hedefi bu akışla açmayın. Her hedef için aynı ön koşulları doğrulayın.
5. `cutover-check --targets <tenant-a> <tenant-b>` ile hazırlanan tam kapsamı doğrulayın. İmaj değişimini onaylı dağıtım mekanizmasıyla yapın ve yeni imaj kimlikleriyle operasyon profilini doğrulayın. Gerekli tenant işlemlerinde `finalize` çalıştırın. Önceden askıdaki tenant askıda kalır. Önceden aktif tenant için DB ve HTTPS doğrulamasını tamamlayın. Hata halinde bakım durumunu ve işlem kanıtlarını koruyun.

```bash
sudo python3 -B deploy/production_operations.py release --profile "$PROFILE" \
  --step package --source "$SOURCE_COMMIT" --target "$TARGET_COMMIT" \
  --previous "$PREVIOUS_APP_CONFIG_DIGEST" "$PREVIOUS_OPERATOR_CONFIG_DIGEST" \
  --images "$APP_CONFIG_DIGEST" "$OPERATOR_CONFIG_DIGEST"
```

Tenant adımlarına `--tenant`, `--operation`, `--key`, `--version`, `--routing-revision` ve `--approval` ekleyin. İşlem kanıtlarını profilin korumalı alanında tutun. Kanıt kaydı şifreli arşivin hash'ini ve `bindingSha` bilgisini içerir. Bağımsız restore yetkisi verilirse arşivle birlikte eşleşen bağı korumalı `release-binding.json` olarak teslim edin. `restore --release-binding-sha` ile eşleştirin ve yalnız izole hedefte açın.

`rollback-check`, eşleşen önceki imajlar çalışırken onaylı şemaları ve HTTPS'i kontrol eder. Tenant veya platform EF zinciri değişmişse araç önceki imaja dönüşe izin vermez. Şema uyumsuzluğunda işletme bakımda kalır. Otomatik Down veya yerinde restore uygulanmaz. Veri kurtarma kararı öncesinde yedekten sonraki ödemeleri ve ters kayıtları, randevuları, Owner/Operatör güvenlik değişikliklerini ve oturum iptallerini ayrı kaynaklardan çıkarıp karşılaştırın. Geri yüklenen sistem erişime açılmadan önce kayıtları denetimli biçimde uzlaştırın ve kimlik bilgilerini, oturumları ve izinleri mevcut kurtarma politikasına göre kontrol edin.

Yerel kabul sentetik Linux/PostgreSQL hedefindedir. Gerçek imaj yayını, private ingress, uzak yedek ve host kaybı tatbikatı ilk pilotun ayrı kabul adımlarıdır.
