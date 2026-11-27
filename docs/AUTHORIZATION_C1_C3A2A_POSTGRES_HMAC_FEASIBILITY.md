# C1-C.3a.2a — İzole PostgreSQL HMAC uyumluluğu

Başlangıç main SHA’sı `2914867b3581200c6cfe5cc853092c5cb5d06037`. Uygulama SHA’sı `e9596cab84cf147a56c4849f166eb94b3cc472bb`. Doğrulama kayıtlarını içeren son HEAD, [görev PR’ında](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a2a-postgres-hmac-feasibility) izlenir. Başlangıç main SonarCloud kontrolü başarılı. [Main kontrolü](https://github.com/barandnr/mega-maintenance-system/runs/139914499812)

Bu çalışma, [C1-C.3a tasarımında](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md) ve [C1-C.3a.1 uygulamasında](AUTHORIZATION_C1_C3A1_TRUSTED_BOUNDARY_CANONICAL_ENVELOPE_IMPLEMENTATION.md) tarif edilen wire sözleşmesini test eder. C ve E onayları geçici test anahtarı ve izole sentetik PostgreSQL ile sınırlı. F onayı verilmedi. Production BusinessAccess ve 16 statik işlem için default-deny korunuyor.

## İzole koşu ve anahtar sınırı

Windows x64 PostgreSQL 18.7 (MSVC 19.44.35229), `pgcrypto` 1.4, .NET SDK 10.0.404 ve Npgsql 10.0.3 kullanıldı. Mevcut PostgreSQL kurulumundaki `pgcrypto`, her koşunun boş sentetik veritabanında ayrı şemaya kurulur. Yeni native modül oluşturulmaz.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresHmacFeasibility/Run-Spike.ps1
```

- PowerShell önce locked restore ve Release build çalıştırır. `SpikePostgres.ps1` yeni `artifacts/c1-c3a2a-<id>/data` dizini ve bağımsız port kullanır. SCRAM ile başlatılan sunucu yalnız `127.0.0.1` dinler. Bootstrap SCRAM parolası ayrı üretilir, yalnız ilk kurulumda kullanıcıya özel ACL’li geçici dosyaya yazılır, ardından dosya silinir. Uygulama parolayı stdin’den alır. Test login’leri ayrı rastgele parolalar ve SCRAM verifier’ları kullanır.
- Harness ilk DDL’den önce IPv4 adreslerini, portu, PostgreSQL sürümünü, sunucunun asıl data directory’sini, primary durumunu, SCRAM HBA’yı ve log ayarlarını doğrular. Oluşturduğu veritabanında cluster doğrulamasını tekrarlar, rastgele run ID’ye bağlı sentetik database comment’ini kontrol eder. Bağlantı hedefi dışarıdan gelen bir connection string’den alınmaz. `finally`, yalnız kendi çalışma dizini ve PID dosyasıyla doğrulanmış süreci durdurur.
- İki geçici **32 bayt** HMAC anahtarı .NET CSPRNG ile üretilir. Yalnız bellekte ve tipli `bytea` bind parametresinde kullanılır. Anahtar, komut satırına, ortam değişkenine, registry tablosuna, console, TRX veya build çıktısına yazılmaz. İstemci parametre loglaması ve ayrıntılı PG hataları kapalıdır. Sunucuda statement ve parametre loglaması, duration sampling, debug plan çıktısı ve preload hook’ları için canlı ayarlar doğrulanır. HMAC aşamasının `finally` bloğu PostgreSQL logunu ham, hex ve Base64 temsilleri için tarar. Tarama başarısız olursa ilgili scratch log, cluster kapatıldıktan sonra atılır. Harness kendi anahtar tamponlarını sıfırlar. Bu önlemler DB sunucusu, istemci ve yerel OS’nin güvenilir olduğu izole koşuyla sınırlıdır. [Harness](../tests/PostgresHmacFeasibility/Run-Spike.ps1) · [pgcrypto güvenlik sınırları](https://www.postgresql.org/docs/18/pgcrypto.html#PGCRYPTO-NOTES-SEC-LIMITS) · [PostgreSQL log ayarları](https://www.postgresql.org/docs/18/runtime-config-logging.html)

## Bayt düzeyinde sonuç

V1 zarfı 267 bayt, HMAC girdisi ilk 235 bayt, tag 32 bayt. Payload sınırı 2.048 bayt. PostgreSQL `hmac(bytea, bytea, 'sha256')` ile .NET 10 `HMACSHA256.HashData` aynı gövde için karşılaştırılır. Karşılaştırma, yalnız harness’te eşit genişlikli tag’lere .NET `CryptographicOperations.FixedTimeEquals` uygulanarak yapılır. [PostgreSQL 18 pgcrypto HMAC](https://www.postgresql.org/docs/18/pgcrypto.html#PGCRYPTO-GENERAL-HASHING-FUNCS-HMAC) · [.NET 10 HMAC](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.hmacsha256.hashdata?view=net-10.0) · [.NET 10 FixedTimeEquals](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.cryptographicoperations.fixedtimeequals?view=net-10.0)

| Sabit sentetik vektör | Bağımsız beklenen değer |
| --- | --- |
| 235 baytlık golden body SHA-256 | `E56E1C5DAFB5E3E05ECE7A8F97A2FB05C30F2A7479324F0CBBE1B053B297AAF0` |
| Aynı gövde, yalnız **TEST-ONLY** açık `00…1F` vektör anahtarı ile HMAC-SHA-256 | `6B856B18A84D108D6C98618C1D23B1F4C07FD72EEF8D228A3825D83398C801CF` |
| List payload SHA-256 | `34861E54818562B6A668FA0EF179A5E6645C175E2626A67821D122D0442F69A6` |
| Historical Count payload SHA-256 | `AD32CDA3BB317B24BF9F57BF3DD992845D517AC12A23690DE64EEF06689C3984` |

Golden HMAC, sabit baytlar üzerinden bağımsız Python `hmac` hesaplamasıyla doğrulandı. Test koşusunda golden ve rastgele anahtar vakalarını her iki motor hesaplar. Yanlış anahtar ve tag ile gövdenin tek bitlik değişimleri eski tag ile eşleşmez. Yeniden hesaplanan tag taşıyan değişmiş `kid`, audience, epoch, executor, PID, xid, nonce, account/session, operation/policy/projection/mode/kind ve payload digest bağımsız beklenen alanlara bağlanamaz ya da yapısal kontrolde reddedilir.

Tam genişlik, desteklenen sürüm, reserved scope bitleri, RFC UUID sırası ve UTC mikrosaniye temsili test edilir. PostgreSQL’in epoch mikrosaniye sonucu golden wire ile eşleşir. Geçersiz interval ve mikrosaniye altı girdi reddedilir. Sabit geçmiş tarihli geçerli biçim parse edilebilir, ancak bağımsız taze challenge’a bağlanamaz. Bu kontrol DB duvar saatiyle çalışan bir verifier yerine geçmez. Geçerli, değiştirilmiş payload farklı digest üretir. Hatalı UTF-8, NFC dışı metin, trailing byte, geçersiz List page size ve Count için alternatif kullanılmayan alan değeri codec tarafından reddedilir. [Vektörler ve negatif vakalar](../tests/PostgresHmacFeasibility/ProofVectorTests.cs)

## Sentetik rol ve ACL deneyi

| Rol | Test edilen yüzey |
| --- | --- |
| Bootstrap | Doğrulanmış scratch DB’de fixture oluşturur, izinleri bir transaction’da bağlar. |
| Lifecycle operator | SCRAM login. Yalnız placeholder registry satırının ID’sini okuyup `enabled` alanını değiştirebilir. |
| Restricted executor | SCRAM login. Yalnız iki tam imzalı, sabit değer döndüren invoker probe’a EXECUTE. Registry içeriği, gizli probe, observer, tablo yazımı ve rol devralma reddedilir. |
| Verifier owner | NOLOGIN, rol üyeliği yok. Gizli invoker probe sahibi ve yalnız placeholder sütununu okuma izni var. |
| Observer | Ayrı SCRAM login. Sadece sentetik commit probe’u çağırabilir, doğrudan kanıt tablosunu okuyamaz ve executor probe’larına erişemez. |
| Genel login | Ayrı SCRAM login. Key/registry, probe ve kanıt tablosu erişimi yok. |

Varsayılan fonksiyon EXECUTE’i oluşturucu ve owner için katalogdan ölçülür. Exact grant, owner, `SET ROLE`, PUBLIC grant, CREATE/TEMP ve role graph kontrol edilir. Kullanıcı `search_path` ve sentetik account/session GUC değerlerini ayarlayabilir. Bu ayarlar gizli fonksiyon, registry veya kanıt yazma yetkisi sağlamaz. Bağımsız oturumda kanıt tablosu boş kalır. Problar sabit değer döndürür. Fixture test key registry’sine gerçek HMAC anahtarı koymaz ve actor doğrulaması yapmaz. [Fixture](../tests/PostgresHmacFeasibility/RoleBoundaryTests.cs) · [Mevcut C2b yetkileri](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_IMPLEMENTATION.md)

C1-C.3a.2b’de exact fonksiyon imzası, actor ve executor ayrımı, `session_user`, sahibi NOLOGIN olan dar definer, şema nitelikli SQL ve güvenli `search_path` ayrıca doğrulanmalı. Varsayılan ACL gerçek nesne oluşturucusuna uygulanmalı. `CREATE`, PUBLIC EXECUTE kaldırma ve seçili grant aynı transaction’da yürümeli. Gerçek C2a/C2b manifestlerinin DDL öncesi ve sonrası eşitliği ayrı kabul koşulu. [PostgreSQL SECURITY DEFINER](https://www.postgresql.org/docs/18/sql-createfunction.html#SQL-CREATEFUNCTION-SECURITY) · [Varsayılan yetkiler](https://www.postgresql.org/docs/18/sql-alterdefaultprivileges.html)

## Sabit süreli karşılaştırma ve B1/B3

PostgreSQL 18.7 `bytea =` implementasyonu eşit uzunlukta `memcmp` çağırır. SQL equality, SQL döngüsü ve `pgcrypto` HMAC primitive’i 32 baytlık sabit süreli tag karşılaştırma sözleşmesi sağlamaz. Timing karşılaştırması test harness’inde .NET ile sınırlı. [PostgreSQL 18.7 bytea eşitliği](https://github.com/postgres/postgres/blob/REL_18_7/src/backend/utils/adt/varlena.c#L3700-L3727) · [pgcrypto](https://www.postgresql.org/docs/18/pgcrypto.html)

OpenSSL `CRYPTO_memcmp`, süreyi uzunluğa bağlar ve aynı uzunluk için içeriğe bağımsızlık sözleşmesi sunar. Hedef, NULL ve yanlış boyutu reddedip yalnız iki tam 32 baytlık tag’i karşılaştıran özel bir primitive. Bu güvence, key lookup, expiry, metadata, planner, ağ veya genel SQL hata davranışını kapsamaz. Ret yüzeyi tek tip olmalı ve ayrı timing analizi yapılmalı. [OpenSSL CRYPTO_memcmp](https://docs.openssl.org/3.5/man3/CRYPTO_memcmp/)

Linux için hedef PostgreSQL’in `pg_config`, server headers ve uygun PGXS ile üretilen `.so` gerekir. Windows için hedef dağıtımın PostgreSQL header/import lib, mimari, MSVC/UCRT ve libcrypto uyumlu `.dll` gerekir. Extension control ve versioned kurulum tanımı, `$libdir` yükleme ve `PG_MODULE_MAGIC` denetlenmeli. Magic kaydı bariz major uyumsuzluğunu yakalar. Hedef ABI ve bağımlılık yükleme testi ayrıca gerekir. PostgreSQL, OS ve OpenSSL güncellemeleri için kaynak revizyonu, toolchain ve bağımlılık pinleri, binary digest ve imza, SBOM, rebuild kanıtı, patch sahibi ve Windows/Linux tekrar kabul matrisi kaydedilmeli. [C loader](https://www.postgresql.org/docs/18/xfunc-c.html) · [PGXS](https://www.postgresql.org/docs/18/extend-pgxs.html) · [Windows desteği](https://www.postgresql.org/docs/18/installation-platform-notes.html) · [Extension paketleme](https://www.postgresql.org/docs/18/extend-extensions.html) · [PostgreSQL sürüm politikası](https://www.postgresql.org/support/versioning/) · [OpenSSL sürüm politikası](https://openssl-library.org/policies/releasestrat/)

- **B1 koşullu öneri.** Aynı trusted API, A2 kanıtı ve tek restricted transaction ile okumayı ve commit sonrası yayını yönetir. Key ve DB bağlantısı aynı güvenilir process sınırında yer alır. C1-C.3a.2b için native paketin kaynak, build, yükleme ve bakım kapsamı ayrıca açıkça onaylanmalı.
- **B3 geri dönüşü.** Native paket veya B1 process sınırı kabul edilemezse ayrı trusted authorization/read servisi, kendi restricted login’i, bağımsız veya audience-bound A2 kanalı ve tam UOW sahipliğiyle ayrı tasarım ister. Uygulama içinde yönetilen eşitlik kontrolü bu trust boundary içinde değerlendirilebilir. Servis kimliği veya ayrı bir imzalama isteği, kullanıcı ve transaction kanıtını tek başına sağlamaz. [B1/B3 tasarımı](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md#3-mimari-kararı)

## C1-C.3a.2b kabul kriterleri

Bu koşuda farklı backend, aynı backend’de farklı top-level xid, pool lease yenileme, savepoint sonrası top-level xid sabitliği ve geçici sequence’in geri alınmaması ölçülür. Statement timeout ve istemci iptali sonrasında transaction’ın başarısız durumda kaldığı doğrulanır. Bu metadata deneyleri consume fonksiyonu çalıştırmaz. [Metadata testleri](../tests/PostgresHmacFeasibility/TransactionMetadataTests.cs)

| Sonraki test | Başarı ölçütü |
| --- | --- |
| Aynı proof, ikinci challenge ve savepoint | İlk nonce tüketiminden sonra ikinci deneme ret. Hata veya `ROLLBACK TO` eski nonce’u geri getirmez. Bir UOW’da ikinci issuance ret. |
| Backend, xid ve pool reuse | Farklı backend ya da top-level xid, aynı fiziksel bağlantının yeni lease’i dahil, eski proof’u reddeder. Reset tek başına güven kanıtı sayılmaz. |
| Audience, epoch, restart, clone ve restore | Yanlış audience veya stale epoch ret. Restart, restore/PITR ve clone/promotion sonrası doğrulama yeni epoch, primary fence, eski lease drain ve pool temizlenene kadar kapalı. |
| İptal, timeout ve COMMIT belirsizliği | Eski proof, nonce ve response buffer kullanılamaz. Kesin commit teyidi ve beklenen atomik audit/receipt çifti görülünce yayın. İzinli retry yeni lease, top-level xid ve proof kullanır. |
| DB verifier ve B1 hosting | Tag, actor ve payload bağının PostgreSQL’de doğrulanması, scope/ACL manifesti, geçici key rotation/fence, eksiksiz log redaction, kaynak ve binary yükleme kanıtı. Beş saniyelik bütçe gerçek izole HTTPS akışında ayrıca ölçülür. |

[Sequence semantiği](https://www.postgresql.org/docs/18/functions-sequence.html) · [Savepoint](https://www.postgresql.org/docs/18/sql-rollback-to.html) · [PostgreSQL iptal protokolü](https://www.postgresql.org/docs/18/protocol-flow.html#PROTOCOL-FLOW-CANCELING-REQUESTS) · [Npgsql pool ayarları](https://www.npgsql.org/doc/connection-string-parameters.html)

## Test kanıtları

- `Run-Spike.ps1` çıkış kodu 0. Terminalde `38 cases` HMAC/kanonik, `64 cases` SCRAM/ACL, `9 cases` transaction metadata, `server stopped` ve ardından `PASS ISOLATED HMAC INTEROPERABILITY`. PostgreSQL logunda geçici runtime key temsili saptanmadı.
- `dotnet test tests/MegaMaintenance.UnitTests -c Release --no-restore --filter ...` ile envelope, payload, trusted actor ve one-shot sınıfları `Failed: 0, Passed: 144, Skipped: 0`.
- `dotnet format ... --verify-no-changes --no-restore` solution ve standalone harness için ayrı çalıştırıldı. `git diff --check` temiz.

Son HEAD’de Backend, Frontend ve SonarCloud sonuçları [görev PR’ında](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a2a-postgres-hmac-feasibility) aynı SHA ile ilişkilendirilir. Standalone Windows harness, solution’daki CI paketine dahil değildir. [Actions](https://github.com/barandnr/mega-maintenance-system/actions?query=branch%3Afeature%2Fc1-c3a2a-postgres-hmac-feasibility)
