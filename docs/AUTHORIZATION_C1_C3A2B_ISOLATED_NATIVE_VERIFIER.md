# C1-C.3a.2b — İzole PostgreSQL native HMAC verifier

Başlangıç main SHA’sı `7e4737e421cf762b95f142dc44c0930587987c96`. Uygulama commit’i `838d28c62f9fe08c035339b9a6fe3c0cbc813f66`. Belgeyi içeren son HEAD ve aynı SHA’daki uzak kontroller [görev PR’ında](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a2b-isolated-native-verifier) izlenir.

Bu çalışma [C1-C.3a tasarımının](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md) B1 yolunu ve [C1-C.3a.2a HMAC uyumluluğunu](AUTHORIZATION_C1_C3A2A_POSTGRES_HMAC_FEASIBILITY.md) sentetik PostgreSQL’de verifier ve nonce tüketimine taşır. C, E ve ayrı native geliştirme onayları yalnız bu deney kapsamındadır. Production F onayı verilmedi. Production BusinessAccess ve operation catalog kapalıdır.

## Windows derleme ve yükleme sınırı

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresNativeVerifier/Run-Spike.ps1
```

Koşu Windows x64 PostgreSQL **18.7**, dağıtımla gelen OpenSSL **3.5.9**, MSVC **19.51.36256.0**, .NET SDK **10.0.404** ve Npgsql **10.0.3** ile doğrulandı. `Build-Native.ps1` kurulu x64 toolchain’i, `postgres.h`, `postgres.lib`, `openssl/crypto.h`, `libcrypto.lib` ve çalışacak `libcrypto-3-x64.dll` dosyasını aynı PostgreSQL dağıtımından doğrular. PE makine türünü, `Pg_magic_func`, `pg_finfo_c3a2b_equal_tag` ve `c3a2b_equal_tag` export’larını, `postgres.exe` ve `libcrypto-3-x64.dll!CRYPTO_memcmp` import’larını ölçer. OpenSSL ve oluşan DLL’nin SHA-256 değeri koşu kanıtına yazılır.

`Run-Spike.ps1` fresh `artifacts/c1-c3a2b-<id>` dizini açar. Native derlemeden ve `initdb` işleminden önce Windows ACL’sinde yalnız çalıştıran kimlik ile SYSTEM’e erişim tanır. Harness, bootstrap DDL’den önce exe, postmaster PID ve başlangıç zamanı, gerçek data directory, rastgele port, `127.0.0.1`, PostgreSQL 18.7, UTF-8, SCRAM HBA ve log ayarlarını doğrular. Database comment’i run ID’ye bağlanır. Aynı kontroller restart ve klonda tekrarlanır.

DLL, run-private `native` dizininde kalır. Bootstrap, test fonksiyonuna doğrulanmış mutlak DLL yolunu bağlar. PostgreSQL backend’inin modül listesinden aynı DLL ve dağıtımın libcrypto yolunun yüklendiği doğrulanır. Global `libdir` ve extension dosyalarına yazılmaz. `pgcrypto` yalnız scratch database kataloglarına kurulur. Kapanışta iki cluster’ın PID ve dizini doğrulanır, ardından yalnız bu koşunun data dizinleri ile native build kaldırılır. Başarısız worker koşusundan log saklanmaz.

Native fonksiyon SQL NULL, yanlış sayı ve tam 32 bayt dışındaki girdilerde `false` döndürür. Uzunluk metadata’sı büyük TOAST değerini çekmeden kontrol edilir. Packed bytea boyu tekrar doğrulandıktan sonra OpenSSL `CRYPTO_memcmp(..., 32)` çalışır. Detoast kopyaları serbest bırakılır. Geçerli 32 baytlık tag’ler için içerik sabit süreli primitive’e gider. Bu güvence key lookup, network, PostgreSQL planner veya bütün verifier çağrısını kapsamaz. [PostgreSQL C API](https://www.postgresql.org/docs/18/xfunc-c.html) · [OpenSSL sözleşmesi](https://docs.openssl.org/3.5/man3/CRYPTO_memcmp/) · [Native kaynak](../tests/PostgresNativeVerifier/native/tag_compare.c)

## Verifier ve tüketim

1. `open_challenge(smallint, smallint, bytea)`, PostgreSQL top-level xid, PID ve `session_user` ile çalışır. READ COMMITTED read/write transaction, canlı sentetik role-to-actor kaydı, açık epoch ve tam kanonik typed payload ister. Dört operation kodu için List ve Count desteklenir. Fixture bağımsız request digest ve 235 baytlık beklenen gövde üretir.
2. Test signer mevcut .NET codec ile aynı v1 gövdeyi oluşturur ve HMACSHA256 uygular. İmza için kaynak, geçici 32 bayt CSPRNG key’dir. Wire **267 bayt**, gövde **235 bayt**, tag **32 bayt**, payload üst sınırı **2.048 bayt**. Envelope ve payload codec’leri değişmedi.
3. `verify_and_consume(bytea, bytea)`, tam wire biçimini, kayıtlı challenge gövdesini ve digest’i eşleştirir. `kid`, audience, epoch, executor, actor, session, policy, projection, mode, kind ve scope saklanan canlı satırlardan türetilir. Byte order, UUID, UTF-8/NFC, List/Count ve UTC mikrosaniye biçimleri bağımsız PostgreSQL canonicalization ile test edilir. Signed tag, `pgcrypto.hmac` sonucu ile yalnız native fonksiyonda karşılaştırılır. Yalnız boolean sonuç çağırana döner.
4. Hatalı tag, çağırana gate veya key satır kilidi bırakmaz. İlk doğrulamadan sonra gate → key → actor sırasıyla kilit alınır. Kilit altındaki HMAC, actor, generation, payload ve son DB wall-clock kontrolü tekrarlanır. Yarış nedeniyle ret oluşursa alt transaction kilitleri geri alınır. Geçerli tüketimin kilitleri çağıran transaction sonuna kadar kalır. Bu dilimin başarılı doğrulama sonucu yalnız sentetik proof kabulüdür.
5. Backend-local `currval` ve challenge nonce’u aynı olmalıdır. Başarılı doğrulama `CACHE 1 NO CYCLE` sequence üzerinde `nextval` ile `currval` değerini ilerletir. Bu ilerleme, sorgu hatası, statement timeout, istemci iptali ve `ROLLBACK TO` ile geri alınmaz. Aynı proof hâlâ geçerliyken ikinci kullanım reddedilir. Ayrı PID/xid, yeni transaction ve fiziksel bağlantıyı yeniden kullanan pool lease’i de önceki proof’u reddeder.

Saklanan challenge satırı aynı backend/xid’de ikinci open çağrısını sınırlar. Issuance öncesindeki savepoint’e dönmek o satırı kaldırabilir. Yeni open, eski nonce’u geçerli kılmaz. Gerçek signer’ın aynı UOW’da ikinci proof üretmemesi ayrı C1-C.3a.1 one-shot sözleşmesidir. Test-only sequence ve challenge modeli production state kapasitesi, kotası, satır saklama veya temizleme politikası belirlemez. [SQL verifier](../tests/PostgresNativeVerifier/Verifier.sql) · [PostgreSQL sequence semantiği](https://www.postgresql.org/docs/18/functions-sequence.html) · [Savepoint](https://www.postgresql.org/docs/18/sql-rollback-to.html)

## ACL, key ve fencing

| Rol | Test edilen yüzey |
| --- | --- |
| Bootstrap | Yalnız attested scratch DB’de native fonksiyon, sentetik roller ve fixture kurulumu. |
| Verifier owner | NOLOGIN ve üyelik kenarı yok. Özel registry, challenge, sequence ve actor satırlarının sahibi. Native comparator ile exact `pgcrypto.hmac` ve `digest` imzalarına erişir. |
| Restricted executor ve history | Ayrı SCRAM login’leri. Yalnız `open_challenge` ve `verify_and_consume`. Registry, sequence, raw HMAC, comparator, lifecycle ve observer erişimi reddedilir. |
| Lifecycle operator | Yalnız `fence()` ve `activate(uuid,uuid)`. Key byte’larını okuyamaz veya actor değiştiremez. |
| Observer | Yalnız `is_ready()`. Fixture readiness ölçer. |
| General login | Fixture API, native fonksiyon ve registry’ye erişemez. |

Katalog manifesti exact grantee, grantor, schema USAGE, function EXECUTE, owner, `SECURITY DEFINER` ayarları, PUBLIC/default yetkileri ve özel tablo/sütun erişimini doğrular. Definer fonksiyonlarında `pg_catalog, pg_temp` ve nitelikli nesneler kullanılır. Runtime caller rol değiştirme ve TEMP oluşturma girişimlerinde reddedilir. Caller `search_path`, standart string ayarı ve account/session GUC’leri trusted actor değerine dönüşmez. [ACL manifesti ve gerçek login denemeleri](../tests/PostgresNativeVerifier/VerifierAcl.cs) · [PostgreSQL definer güvenliği](https://www.postgresql.org/docs/18/sql-createfunction.html#SQL-CREATEFUNCTION-SECURITY)

Geçici key registry yeni scratch DB’de yaşar. Key’ler yalnız tipli bind ile aktarılır, stdout veya build artifact’ına yazılmaz. Raw, büyük/küçük hex ve Base64 temsilleri iki PostgreSQL logunda taranır. Key tamponları sıfırlanır. Primary ve klon data dizinleri kapatma sonrasında kaldırılır. Yerel OS ve PostgreSQL bootstrap kimliği bu deneyin güven alanındadır.

Key disabled, retired, expired, not-yet-valid, unknown ve yanlış ortam senaryoları reddedilir. Kod eski epoch’u yeni key ile ve eski key ID’sini yeni epoch ile açmaz. Kötü tag doğrulayan açık transaction ayrı bağlantıdan acil fence’i engellemez. Bu regresyon, düzeltme öncesinde `55P03`, düzeltme sonrasında başarılı fence ve eski proof reddi verdi.

SQL instance bağı, loopback primary için gerçek port ve `pg_postmaster_start_time()` değerlerini korumalı generation kaydına bağlar. Aynı portta normal restart ile durdurulmuş kaynaktan ayrı portta fiziksel cold clone ayrı ayrı kapalı başlar. Eski proof ve epoch reddedilir. Her yeni test instance’ı yeni epoch ve key ile açıldıktan sonra yeni proof kabul edilir. Bu yerel deney dış control-plane lease, HA split-brain, PITR ya da production restore fencing kanıtı sağlamaz. [Lifecycle testleri](../tests/PostgresNativeVerifier/LifecycleCases.cs)

## Test kanıtları ve CI

| Koşu | Terminal kanıtı |
| --- | --- |
| Windows native harness | `PASS native, HMAC, payload and replay matrix (108 cases)`. Dört operation × iki kind ve gerçek harici/sıkıştırılmış TOAST dahil. |
| SCRAM/ACL ve lifecycle | `PASS exact ACL manifest and restrictive login boundaries (47 cases)` ve `PASS key, actor, epoch and emergency fence matrix (19 cases)`. |
| Restart, clone ve cleanup | `PASS same-port restart rejects prior proof and requires fresh epoch/key`, `PASS cold clone on separate port is fenced until fresh epoch/key`, log taraması ve cleanup sonrasında `PASS ISOLATED NATIVE VERIFIER`. Çıkış kodu 0. |
| Önceki HMAC feasibility | `38 cases` HMAC, `64 cases` ACL ve `9 cases` metadata. Çıkış kodu 0. |
| Yerel A2, C1-A, B2.7, C2a, C2b ve production default-deny | Ayrı PostgreSQL 18.7 SCRAM loopback kümesinde `Failed: 0, Passed: 17, Skipped: 0`. |

Uygulama regresyonları, `dotnet format`, Backend CI, Frontend CI ve SonarCloud kontrollerinin exact son SHA kanıtları [görev PR’ında](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a2b-isolated-native-verifier) yer alır. Native ve önceki HMAC harness’leri çözüm ve standart Backend CI dışında ayrı çalıştırılır. Mevcut Backend CI fixture’ı kendi container’ında sentetik trust bağlantıları kullanır. Native verifier’ın ve yerel hedefli PostgreSQL regresyonlarının SCRAM koşuları ayrıdır.

## Paketleme ve C1-C.3a.3 çıkış koşulları

Linux için hedef PostgreSQL 18.7 server headers ve `pg_config`, eş mimari OpenSSL libcrypto development headers/shared runtime ve PIC derleme gerekir. PGXS ile `MODULE_big=mega_c3a2b_compare`, `OBJS=tag_compare.o`, `SHLIB_LINK=-lcrypto` ve hedef `PG_CONFIG` kullanılabilir. `.so` mutlak scratch yolundan yüklenebilir. Sistem düzeyi `make install` gerekmez. Linux derleme ve yükleme bu dilimde çalıştırılmadı.

Native CI için ayrı, imaj özeti sabitlenmiş Windows x64 runner önerilir. Hedef 18.7 dağıtımı, OpenSSL bağımlılıkları, WSDK/MSVC ve .NET önceden doğrulanmış olmalı. Her iş fresh SCRAM cluster ve özel DLL yolu kullanmalı. Yalnız temizlenmiş özet çıktı saklanmalı. Linux için ayrı doğrulanmış imaj gerekir. PostgreSQL, OpenSSL ve OS patch’lerinde ABI, binary digest ve runtime modül yolu tekrar sınanmalı. [PGXS](https://www.postgresql.org/docs/18/extend-pgxs.html) · [PostgreSQL platform notları](https://www.postgresql.org/docs/18/installation-platform-notes.html) · [OpenSSL sürüm politikası](https://openssl-library.org/policies/releasestrat/)

C1-C.3a.3 için gerçek HTTPS A2 provenance, tek UOW, canlı A2/session revalidation ve kesin COMMIT sonrası HTTP yayın kapısı ayrı doğrulama ister. Geçerli ve açık bir UOW lifecycle yazımını bekletebildiğinden ingress fencing, işlem drain’i, beş saniyelik istek bütçesi ve iptal davranışı o aşamada ölçülmeli. Gerçek C2a/C2b ACL bütünlüğü, atomik audit/receipt ve relationship/source-chain birleşimi ayrı test sınırlarında kalır. Production aktivasyonu için F gerekir.
