# ADR-017 — Operatör envanterinin ayrı şeması

## İhtiyaç

Merkezi panel, kurulum ve sunucu kimliklerini bağımsız olarak yönetirken mevcut operatör hesabını ve firma bazlı mali kayıtları korumalı. Kimlik kurulumu, `InitializeAsync` içinde boş DB veya yedi `public.AspNet*` tablosu bekliyor ve `EnsureCreatedAsync` kullanıyor.

## Seçenekler

Identity modeline yeni tablolar eklemek mevcut bootstrap ve kurtarma sözleşmesini değiştirir. Ayrı bir Operatör DB konteyneri yeni işletim ve kurtarma yükü getirir. Mevcut Operatör PostgreSQL DB'sindeki ayrı şema, eklemeli geçiş ve ayrı DB yetkileri sağlar.

## Karar

`OperatorControlDb`, `control` şemasını ve kendi migration geçmişini kullanır. Operatör hesabı ilk kurulan bileşendir. Kontrollü SQL, doğru DB işaretçisini, ayrı migration rolünü ve Identity temelini doğrular. Envanter çalışma rolü kendi şemasında sınırlı veri yetkileri alır. Günlük çalışmada DDL uygulanmaz. Mevcut abonelik hedefleri yapılandırmadan çözülür. Envanterdeki açık eşleme, mevcut abonelik işaretçisini değiştirmez.

## Bedel ve geri dönüş

İki bağlantı rolünün ve şemaya özel SQL paketinin yönetilmesi gerekir. Geri dönüşte önceki imaj ve mevcut kimlik yapılandırması yeniden kullanılır. Envanter verisi korunur. Gelecekteki Operatör restore prosedürü, Identity, envanter ve anahtarları aynı kurtarma planında doğrulamalı. [Uygulama ve kabul](../plans/P1.1.md)
