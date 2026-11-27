# C1-C.3a.3b — Gerçek HTTPS A2 ve aynı transaction’da native verifier

Başlangıç main SHA’sı `115bd8d1691c81643f296fbd466c38dc88b84815`. PR #42 gerçek Kestrel HTTPS üzerinden A2 cookie provenance ve imzasız proof bağını doğruladı. Bu dilim o bağı, [C1-C.3a.2b native verifier](AUTHORIZATION_C1_C3A2B_ISOLATED_NATIVE_VERIFIER.md) ile birleştiriyor. Production BusinessAccess ve operation catalog kapalı.

## İzole çalışma sınırı

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresNativeVerifier/Run-Spike.ps1 -IncludeHttpsA2
```

Koşu, Windows x64 PostgreSQL 18.7, dağıtımla gelen OpenSSL, .NET 10 ve güvenilir localhost geliştirme sertifikası kullanır. `-IncludeHttpsA2` seçeneği sertifikanın güvenilirliğini başlangıçta denetler. Varsayılan native verifier koşusu bu seçeneğe ihtiyaç duymaz. Mevcut runner’ın PID, loopback, SCRAM, log, test dizini ACL ve native yükleme kontrolleri uygulanır.

Mevcut native, replay, restart ve cold-clone kontrolleri tamamlanınca HTTPS deneyi yalnız doğrulanmış disposable clone üzerinde çalışır. Mevcut EF Identity migration’ları scratch DB’ye uygulanır. Ayrı sınırlı A2 uygulama rolü ve verifier executor rolü kullanılır. Kestrel loopback adreste, varsayılan TLS doğrulaması ve bellekteki test cookie anahtarları ile başlar. Probe yolu yalnız test host’una eklenir. Uygulama anahtarlarını, kanıtı, veriyi ve receipt’i yanıt olarak sunmaz.

## Aynı lease içinde kanıt

1. A2 cookie ve CSRF kontrolü gerçek uygulama hattından geçer. İmza girdisi olan actor, mevcut güvenilir request kanıtından alınır. Gövde ve query’deki hesap ve oturum iddiaları bu kaynağı değiştiremez.
2. Test koordinatörü toplam beş saniyelik bütçeyi lease açılmadan başlatır. Bir restricted Npgsql lease ve bir READ COMMITTED transaction üzerinde kanonik payload ile DB challenge alınır. Actor, operation, scope, digest, PID, top-level xid, nonce ve süre bağları mevcut codec ile eşleştirilir.
3. Bellekteki geçici 32 bayt key, exact doğrulanmış epoch ve audience için yalnız bu gövdenin HMAC tag’ini üretir. Zarf **267**, gövde **235**, tag **32** bayt olarak kalır.
4. Yeni test wrapper’ı, aynı transaction içinde mevcut native verifier’ı çağırır. Başarılı HMAC ve nonce tüketiminden sonra imzalı hesabı ve oturumu gerçek Identity tablolarından tekrar okur. Aktiflik, MFA, eş güvenlik damgası, revoke ve idle/absolute expiry kontrol edilir. Sonuç boolean’dır. Executor ve history login’lerinin eski verifier’a doğrudan EXECUTE izinleri bu opsiyonel scratch modunda kaldırılır.
5. Başarılı tüketim aynı proof ile ikinci kez çağrıldığında ret verir. Probe başarı dalında dahi rollback yapar. HTTP sonucu yalnız kabul veya reddi gösterir. Tag taşıyan geçici wire tamponu temizlenir. Runner iki PostgreSQL logunu runtime key temsilleri açısından tarar ve kalıntı DB/DLL dizinlerini kaldırır.

## Kabul matrisi

| Vaka | Beklenen sonuç |
| --- | --- |
| Anonim / CSRF eksik | `401` / `400`. Challenge veya native tüketim oluşmaz. |
| Geçerli HTTPS cookie ve sahte dış actor/session alanları | `204`. Trusted A2 oturumu, aynı DB transaction’ında doğrulanır. Zarf ikinci kez tüketilemez. |
| Challenge sonrasında bütçe aşımı | `403`. Native tüketim yapılmaz ve challenge satırı rollback ile kaybolur. Sonraki istek aynı pool üzerinde çalışır. |
| Challenge sonrasında idle expiry | Native HMAC nonce’u tüketir. Canlı Identity revalidation `403` verir. |
| Challenge sonrasında gerçek A2 revoke | Native HMAC nonce’u tüketir. Canlı Identity revalidation `403` verir. Bir sonraki istek revoked cookie ile `401` alır. |
| Restricted executor | A2 wrapper çağrılabilir. Eski doğrulayıcı, raw key ve Identity satırları doğrudan okunamaz. |

Canlı A2 denetimi READ COMMITTED statement anına bağlıdır. C1-C.3a.3c, kesin COMMIT teyidi, sınırlı response buffer, ilk baytın yayını ve commit belirsizliği için ayrı kabul ister. İş verisi, ilişki kanıtı ve production rollout bu deneyin dışında kalır.

## Doğrulama

Windows x64, PostgreSQL 18.7 ve OpenSSL 3.5.9 üzerindeki standalone koşu `PASS real HTTPS A2 and native UOW (10 cases)` döndürdü. Aynı koşuda önceki 108 native/replay, 47 ACL ve 19 lifecycle vakası, restart/cold clone ve log taraması geçti. Kapanıştan sonra `PASS ISOLATED NATIVE VERIFIER` ve çıkış kodu `0` alındı. Standalone native harness, GitHub Backend CI’ın standart çözüm testlerinden ayrı çalışır.
