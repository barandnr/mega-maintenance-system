# C1-C.3a.3c — Kesin commit teyidiyle izole HTTPS yayını

Başlangıç main SHA’sı `2d6afbfbe720a387ad15160845070872cbf3a496`. Bu deney, [C1-C.3a.3b gerçek HTTPS A2 ve native verifier](AUTHORIZATION_C1_C3A3B_HTTPS_A2_NATIVE_UOW.md) koşusunu [signer tasarımının commit kapısıyla](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md#10-commit-gated-http-ve-kesin-acknowledgement) birleştirir.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresNativeVerifier/Run-Spike.ps1 -IncludeHttpsA2
```

Bu opt-in deney Windows x64, PostgreSQL 18.7, Npgsql 10.0.3, .NET 10 ve işletim sisteminin güvendiği localhost sertifikasını kullanır. SCRAM ve loopback ile doğrulanmış atılabilir cold clone içinde mevcut gerçek A2 cookie ve CSRF hattından geçer. Uygulama değişikliği ve production kaydı gerekmez. Deney tabloları sentetik kind 17 parent/receipt çiftini ve sonuç boyutunu tutar. C2b audit şeması, müşteri verisi, relationship/source-chain ve deployment kapsam dışıdır.

## Yayın koşulları

1. Aynı restricted PostgreSQL lease ve READ COMMITTED transaction içinde native A2 doğrulaması ve nonce tüketimi tamamlanır. Aynı transaction sentetik parent/receipt çiftini yazar. Deferred FK eksik çifti commit anında reddeder. Test yanıtı en fazla 64 KiB ve test boyunca sabit sentetik baytlardan oluşur.
2. Executor transaction’ında `synchronous_commit=on` zorlanır. PostgreSQL’de `fsync=on` gerekir. `CommitAsync` normal dönerse executor lease’i kapatılır. Ayrı SCRAM observer login’i read-only transaction’da bir boolean sorgu çalıştırır. Yakın xid `committed` olmalı ve aynı correlation, xid, PID, kind, boyut, audience ve epoch ile eşleşen çift mevcut olmalıdır. Observer aynı loopback primary, postmaster başlangıcı ve açık DB fence ister. Executor observer çağrısını, observer staging çağrısını çalıştıramaz. İki login de tablolara doğrudan erişemez. [PostgreSQL transaction durumu](https://www.postgresql.org/docs/18/functions-info.html) · [WAL ve commit ayarları](https://www.postgresql.org/docs/18/runtime-config-wal.html#GUC-SYNCHRONOUS-COMMIT)
3. Beş saniyelik monoton bütçe, proof son kullanma zamanı ve yerel fence, response başlatma kararı alınırken kontrol edilir. Yalnız bu geçişten sonra başarı durum kodu, header ve gövde yazılır. Buffer her sonuçta temizlenir. Bağlantı açıksa hata yolu gövdesiz `503` ve `no-store` döner. Taşıma başladıktan sonraki istemci hatası bağlantıyı kapatır. Yanıt tekrar denenmez.

## Kabul vakaları

| Vaka | Beklenen sonuç |
| --- | --- |
| Commit öncesi ve commit sonrası observer öncesi | İki ayrı duraklamada sertifikayı doğrulayan doğrudan TLS istemcisi hiçbir HTTP baytı okumaz. Ayrı DB bağlantısı sırasıyla açık ve commit edilmiş xid görür. İki teyitten sonra tam 64 KiB alınır. |
| Eksik CSRF | Gövdesiz `400`. |
| Deferred receipt eksik | Gerçek FK hatası commit’i bozar. İki evidence satırı da yoktur. |
| Aborted transaction | Sürücünün normal dönüşüne rağmen bağımsız observer, aborted xid ile eksik çifti reddeder. |
| ACK kaybı | Gerçek commit’ten sonra uygulama sınırında hata enjekte edilir. Observer’a gidilmez ve eski buffer yayınlanmaz. Bağımsız test sorgusu çiftin commit edildiğini görür. |
| Yanlış correlation, audience, epoch, PID veya boyut | Commit edilmiş çift bulunmasına rağmen gönderilen eşleşme reddedilir. |
| 64 KiB üstü | Staging ve COMMIT olmadan gövdesiz ret. |
| Observer öncesi zaman aşımı | DB commit edilmiş olsa bile gövde yayınlanmaz. |
| İstemci commit öncesi kopar | Açık transaction geri alınır. |
| Sonraki yeni istek | Yeni xid ve correlation ile başarılı olur. |
| Observer sonrası yerel fence kapanır | Commit edilmiş çifte rağmen yayın kapalıdır. Sonraki istek staging’e ulaşmaz. |
| DB fence kapanır | Önceden doğrulanmış çift, ayrı observer tarafından artık reddedilir. |

ACK kaybı uygulama sınırındaki deterministik hata enjeksiyonudur. Fiziksel ağ kesintisi, failover dayanıklılığı ve global fence/drain bu deneyin kapsamı dışındadır. Canlı A2 denetimi önceki testteki statement anını kapsar. Production BusinessAccess ve operation catalog kapalıdır.

## Doğrulama

Windows yerel koşusu `PASS real HTTPS commit-gated response (13 cases)` ve `PASS ISOLATED NATIVE VERIFIER` çıktılarıyla 0 döndü. Aynı koşuda 10 gerçek HTTPS A2/UOW, 108 native/HMAC/replay, 47 ACL ve 19 yaşam döngüsü vakası geçti. Standalone native harness, GitHub Backend CI'ın çözüm testlerinden ayrı çalışır.
