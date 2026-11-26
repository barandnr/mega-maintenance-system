# C1-C.2b — İzole korumalı InventoryRead audit uygulaması

Başlangıç `fbed8c634074d11e5f14c81ab12a0f4a401cf9f7`, PR #35 merge commit'i ve doğrulanan GitHub main. Dal `feature/c1-c2b-protected-inventory-read-audit`. Ayrı worktree kullanıldı. [Draft PR #36](https://github.com/barandnr/mega-maintenance-system/pull/36) · [Uygulama kaynak commit'i](https://github.com/barandnr/mega-maintenance-system/commit/048a11678264822a8776ab1ff051d55dd9efc673) PostgreSQL 18.7, .NET 10, EF Core 10.0.15 ve Npgsql/provider 10.0.3. [Onaylı tasarım ve T01–T36](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_DESIGN.md) · [PR #35](https://github.com/barandnr/mega-maintenance-system/pull/35)

## Gerçek şema ve guard

Forward-only `20261125123000_AddProtectedInventoryReadAudit`, C2a'dan sonra yalnız Maintenance history'ye eklenir. Identity A2 ve exact C2a predecessor aranır. `AuditEvents`'e kolon, index, historical backfill veya legacy correlation değişikliği gelmez. Yeni `maintenance."InventoryReadAuditDetails"`, gerçek read receipt'tir. EF entity'si immutable metadata okuması için eşlenir. Yazma yüzeyi SQL capability'dir.

| Alan | Kurallar |
| --- | --- |
| AuditEventId, ActorValidationEventId | uuid, nonempty. AuditEventId PK ve deferred NO ACTION FK. ActorValidationEventId unique ve immediate FK. Karşı event'ler sırasıyla kind 17 ve kind 1. |
| ActorAccountId, DatabaseTransactionId, CorrelationId | uuid, xid8, uuid. DB actor, exact top-level xid ve bağımsız read correlation. Correlation unique ve actor correlation'dan farklı. |
| OperationCode, PolicyVersion, ProjectionCode, AccessMode, ReadKind | Typed smallint/integer. Dört sabit operation, v1, current/historical mode-projection eşleşmesi, altı read kind. |
| ScopeTerminalId, ScopeOrganizationId, ScopeAssociationId | Terminal zorunlu. Customer için üçlü exact association FK, personel başlangıç yolu için organization/association NULL. |
| AsOfUtc, ObservedAtUtc | timestamptz. Current için AsOf NULL, historical için sonlu ve zorunlu. Gözlem DB clock ile canlı actor doğrulamasının ardından ve audit append'den önce. |
| TargetKind, TargetResourceId, ResultCount | Detail 7/current asset veya 8/historical installation ve count 1. Collection target 0/NULL, count bigint ≥0. |
| BindingDigest | DB'nin ürettiği 32 bytea. İmza, sorgu, envanter içeriği, key veya session token saklanmaz. |

`record_audit_append_guard()`, BEFORE INSERT ROW ve exact AuditEvents ilişkisinde etkin append owner'a yalnız kind 17 dalını açar. `record_audit_assert_actor()`, aynı transaction'daki canlı kind 1'i doğrular. Guard, receipt'i aynı xid ve Id ile bulur. Actor, scope, target ve correlation eşitliğini, sabit başarı ve authority shape'ini denetler. Eski B2.7/C1-A dalları ve trigger mode'ları korunur. Receipt guard, doğru facade rolü, actor, xid ve zamanla INSERT kabul eder. İki taraftaki yeni ALWAYS deferred constraint trigger'ları eksik çifti `23503` ve uyumsuz çifti `23514` ile reddeder. Receipt'in UPDATE/DELETE/TRUNCATE statement guard'ı sıfır satırda da çalışır. [Kurulum SQL'i](../ops/postgresql/inventory-read-audit-install.sql) · [EF migration](../src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261125123000_AddProtectedInventoryReadAudit.cs)

## Principal ve ACL

| Principal | Etkin izin |
| --- | --- |
| mega_inventory_read_facade_owner | NOLOGIN. Maintenance USAGE, 19 receipt kolonunda INSERT, nonce sequence USAGE, exact append ve B2.7 actor begin/assert EXECUTE. |
| mega_inventory_read_append_owner | NOLOGIN. Maintenance USAGE, 19 receipt kolonunda SELECT. AuditEvents INSERT yalnız Id, EventKind, ActorKind, ActorAccountId, TargetKind, TargetAssetId, TargetInstallationId, ScopeTerminalId, ScopeOrganizationId, Outcome, ReasonCode, CorrelationId, DatabaseTransactionId, RecordedAtUtc. SELECT aynı alanlar ve AuthorityTargetKind. Exact actor assert EXECUTE ve append/complete fonksiyon sahipliği. |
| mega_authorization_read_owner | C2a kolon ACL'leri. Audit/receipt ayrıcalığı ve yeni üyelik yok. |
| mega_app_runtime, mevcut writer'lar, PUBLIC | Yeni read facade, sequence veya sidecar erişimi yok. Legacy writer'ların eski yetkileri ve actor çağrıları korunur. |
| İzole test login ve verifier | Sentetik fixture'ı ve iki exact test fonksiyonunu çalıştırır. Test key doğrulayıcısı sentetik seal için gerekli dar SELECT'e sahiptir. Ürün migration'ı bu login'i veya fixture'ı oluşturmaz. |
| Restricted DDL login / bootstrap operator | Operator doğrudan izole bootstrap bağlantısında append-owner için geçici SET-only kenarı açar. Transfer için gereken schema CREATE provider transaction'ında verilir ve aynı transaction'da kaldırılır. Ayrı close adımı bootstrap üyelik kenarını kaldırır. |

NOLOGIN rollerde NOSUPERUSER, NOCREATEROLE, NOCREATEDB, NOINHERIT, NOREPLICATION ve NOBYPASSRLS. Audit tablosu ve receipt DDL owner'da kalır. Fonksiyonlar sabit search path ve exact imza kullanır. Role graph, effective default/PUBLIC ACL, TEMP/CREATE ve session_replication_role parametre ayrıcalıkları katalogda ölçülür. Kurulum için geçici pencere dışında kalıcı migration/member kenarı kabul edilmez. Başarısızlıkta bootstrap cleanup ve bağımsız verify gerekir. [Role hazırlığı](../ops/postgresql/prepare-inventory-read-audit-roles.sql) · [Pencere kapanışı](../ops/postgresql/close-inventory-read-audit-role-window.sql) · [Salt okunur verifier](../ops/postgresql/verify-inventory-read-audit.sql)

Migration PostgreSQL 18 primary ve işaretli izole fixture'ı denetler. Önce bounded READ COMMITTED, A2/C2a history ve predecessor catalog. Ardından AuditEvents ACCESS EXCLUSIVE ve yeni association FK'sı için SHARE ROW EXCLUSIVE altında yeniden doğrulama. C2a ve yeni C2b manifesti DDL sonrasında tekrar çalışır. Ayrı read-only verifier geçmiş satırı ile kurulu nesnelerin uyumunu ve SET penceresinin kapanışını sınar. C2b manifesti exact sütun, index, CHECK/FK, owner, fingerprint, trigger mode ve grantor/grantee kontrol eder. EF history kilidi Up öncesinde alınabilir. Bu inceleme production bakım süresi ölçümü değildir. [C2b preflight](../ops/postgresql/inventory-read-audit-preflight.sql) · [C2b catalog](../ops/postgresql/inventory-read-audit-catalog.sql) · [C2a catalog](../ops/postgresql/authorization-lock-catalog.sql)

## Sorgu, nonce ve yayın sınırı

Test fixture'ı gerçek A2 account/session actor protokolünü kullanır. İş ilişkisi ve source-chain verileri açıkça sentetik ve test-only. Sabit SQL, exact terminal/kuruluş/association ve signed canonical request'le yetkili satırları okur. Receipt'in ResultCount alanı SQL'in gerçekten döndürdüğü kümeden hesaplanır. Boş yetkili sonuç da audit edilir. SQL caller, receipt, result count veya append rolü elde etmez. Rolün sahibi olan operator ve DDL değişiklikleri ayrı yönetim güven sınırındadır.

Challenge aynı backend, top-level xid, audience, login, expiry ve request'e bağlanır. NO CYCLE, CACHE 1 nonce sequence'in backend-local currval'ı doğrulanır ve nextval ile tüketilir. Savepoint geri dönüşü imzalanmış nonce'u canlandırmaz. Bir UOW'da ikinci imza çıkarmama trusted fixture sözleşmesidir. Gerçek signer/anahtarın production dağıtımı, restore/failover ve hosting kabulü açık kalır. İmzalı envelope ve key audit'e yazılmaz. Privileged test fault'ları parent/sidecar ve COMMIT sınırlarını gösterir.

Test publisher'ı korunan sonucu sınırlı buffer'a alır. Npgsql 10, PostgreSQL'in başarısız transaction sonrası ROLLBACK command tag'iyle COMMIT çağrısından normal dönebilir. Test-only bağımsız admin observer, COMMIT yanıtından sonra exact xid için pg_xact_status ve exact kind-17/receipt çiftini doğrular. Bu ek doğrulama ve yayın deadline'ı sağlanınca buffer yayımlanır. Immediate/deferred hata rollback eder. COMMIT cevabı kaybolduğunda audit commit edilmiş olabilir, buffer yayımlanmaz. Bu, gerçek müşteri HTTP yolu veya source revoke ile birleşik C1-C UOW kabulü değildir. [Sentetik SQL](../tests/MegaMaintenance.IntegrationTests/InventoryReadAuditCapabilitySql.cs) · [Test fixture](../tests/MegaMaintenance.IntegrationTests/InventoryReadAuditCapabilityFixture.cs) · [Test koşulları](../tests/MegaMaintenance.IntegrationTests/InventoryReadAuditCapabilityTests.cs)

## Açık rollout kararları

Production BusinessAccess, operation catalog, InventoryRead facade EXECUTE ve Customer erişimi kapalıdır. Gerçek A2 signer, ilişki kanıtı/source-chain, canonical lock sırası ve C2a manifestiyle birleşik UOW ayrı kabul ister. Tarihsel saklama, purge, denetçi rolü, kapasite, bakım penceresi ve gerçek şirket DB'sine dağıtım ayrıca onaylanır. Yeni migration yalnız sentetik PostgreSQL 18 hedefi için uygulanabilir. Rollout geri dönüşü, varsa çağrı yüzeyini kapatma, active transaction drain ve ayrı forward correction gerektirir. Tarihsel audit satırları korunur. [Kapalı Production DI](../src/MegaMaintenance.Infrastructure/Authorization/ClosedAuthorizationRegistration.cs)

## Kabul matrisi

Y mevcut şema ve gerçek rol regresyonu. S PostgreSQL 18, yeni gerçek audit şeması ve sentetik sorgu/relationship/source/signer. G gerçek production zinciri ve HTTP entegrasyonu için ayrıca onay gerekir. **L** restricted test login, **R** mega_app_runtime, **K** mega_authorization_read_owner, **W** mevcut mutation writer, **A** mega_inventory_read_append_owner, **D** restricted DDL migrator, **O** izole bootstrap admin. O, A veya K davranışı için yalnız test oturumunda ilgili principal'a geçer. Başarıdaki 00000, SQL işleminin tamamlanmasını ifade eder. “Çift 0” bağımsız bağlantıdan görülen yeni committed kind 17 ve receipt sayısıdır. Satırların durumunu aşağıdaki gerçek koşu sonuçları belirler.

| Vaka | Principal ve yürütme | SQLSTATE ve observer | Sınır |
| --- | --- | --- | --- |
| T01 S | L, execute_read ile bound List ve Count | 00000, kind 1 ve 17, tek typed çift ve sonuç eşleşir | Sentetik relationship/source, test publisher. |
| T02 Y/S | R, AuditEvents INSERT | 42501, çift 0 | Runtime doğrudan yazamaz. |
| T03 Y/S | K, AuditEvents INSERT ve append EXECUTE | 42501, çift 0 | C2a read owner ayrıcalığı yazmaya açılmaz. |
| T04 S | W, geçerli actor ile kind 17. A, başka kind. R/L, append veya yanlış imza | 23514, 42501, 42883, çift 0 | Exact branch, ACL ve imza. Ayrı bir tabloya guard taşıma kontrolü çalıştırılmadı. |
| T05 S/G | L, geçerli actor ve sentetik authority yok | 42501, kind 1 de rollback, çift 0 | ActorValidated tek başına erişim sağlamaz. |
| T06 S/G | L, yanlış account/session ve değişmiş veya sahte envelope | 28000 veya 42501, çift 0 | Gerçek DB actor protokolü ve test imzası. |
| T07 Y/S/G | L, kapalı/expired session. Y, mevcut A2 regressions | 28000, çift 0 | Gerçek A2 canlılık yolu. |
| T08 S/G | L, farklı terminal/organization/association | 42501, çift 0 | Exact typed bağ. |
| T09 S | L, farklı operation/projection/mode/read kind | 42501, çift 0 | Fixture allowlist'i. Sidecar tutarlılığı ayrıca DB CHECK. |
| T10 S/G | L, aynı terminalde yanlış association/organization | 42501, yabancı sonuç ve committed çift yok | Sentetik karma tenant yolu. |
| T11 S/G | L, sentetik eksik, cycle, revokeli, yanlış origin | 42501, çift 0 | Test kaynak durumları. Gerçek graph traversal G. |
| T12 S | L/W/A, doğrudan yazım veya receipt yok. L, projeksiyon hatası | 42501 veya 23514, çift 0 | Protected query koşmadan başarılı append yok. |
| T13 S | L, değişmiş payload ya da üçüncü count argümanı | 42501 veya 42883, çift 0 | Sayım sabit SQL'den türetilir. |
| T14 S/G | L, boş ve yetkili List/Count. Ayrı scope reddi | 00000 ve ResultCount 0, çift 1. Yetkisiz 42501, çift 0 | Boş sonuç ile erişim reddi ayrılır. |
| T15 S | L, aynı envelope'u aynı transaction'a yeniden verir | 42501, rollback sonrası çift 0 | Canlı replay reddi. |
| T16 S | L, başarı veya query fault sonrasında savepoint rollback | Yeniden kullanım 42501, çift 0 | Sequence tüketimi geri alınmaz. |
| T17 S | L, backend/xid değişimi ve eski actor. A, eski receipt | 42501, stale actor 23514, yeni çift 0 | Eski committed çift testinde önceki tek çift korunur. |
| T18 S | L, aynı fiziksel pool bağlantısı veya ayrı bağlantı | 42501, çift 0 | Pool lease değişse de eski xid bağlanmaz. |
| T19 Y/G | C2a/A2/B2.7 gerçek writer ve mevcut lock testleri | Regresyonun mevcut lock/SQLSTATE beklentileri | Yeni audit ile birleşik read/revoke ve gerçek source revoke G. |
| T20 S | L, immediate receipt CHECK ve query hatası | 23514, çift 0 | Başarılı yayın yok. |
| T21 S | L ve kontrollü test fault, eksik veya uyuşmayan çift | 23503 veya 23514, COMMIT başarısız, çift 0 | Buffer atılır. |
| T22 S | L, bekleyen COMMIT, iptal, timeout, bağlantı veya ack kaybı, rollback command tag | 57014, 55P03 veya transport hatası. Kesin olmayan durumda yayın yok. Ack kaybında audit kalabilir. | Test publisher ve gerçek DB. Deadlock, yeni publisher COMMIT yolunda ayrıca enjekte edilmedi. |
| T23 S | L, aynı actor event'i ikinci receipt'e bağlar | 23505, çift 0 | Tekil actor event ve atomik rollback. |
| T24 Y | W, B2.7/C1-A legacy yazımları ve önceki audit hash | Yeni meşru legacy event'ler 00000. Eski hash aynı. | Legacy davranışı ve veri korunumu. |
| T25 Y/S | D, sidecar UPDATE/DELETE/TRUNCATE, sıfır satır. Y, legacy guard | 42501. Yeni committed satır ve değişiklik yok. | Statement guard ve ACL. |
| T26 S | D/O, PUBLIC default, replication parametresi, rol kenarı ve trigger drift | 42501. Preflight'ta DDL yok. Kapalı trigger verifier'da reddedilir. | Effective ACL ve exact catalog. |
| T27 S | R/K/L, SET ROLE ve iç append/verifier/actor fonksiyonları | 42501, çift 0 | İç actor EXECUTE kısıtı test login'e, mevcut R actor sözleşmesi ayrı. |
| T28 Y/S | D, A2 history eksik | 23514, yeni history ve DDL yok | Identity-first. |
| T29 Y/S | D, iki history ve yanlış marker | 23514 veya doğru sırada 00000. C2b yalnız Maintenance. | Ayrı history ve exact sıra. |
| T30 S | D/O, Up sonrası EF history fault ve katalog drift | P0001 ve 42501. History/ACL/guard rollback sonrası retry 00000. | EF ve üretilmiş idempotent SQL. Ayrı karşı oturumda C2b history lock bekletme testi çalıştırılmadı. |
| T31 Y/S | Gerçek Production host ve R, 16 operation ve çağrı yüzeyi | Deny/Unavailable/route yok. R SQL 42501, çift 0. | Aktivasyon kapalı. |
| T32 S/G | L, C1-A association mevcut, sentetik proof yok | 42501, çift 0 | Gerçek ÇMU ve source doğrulaması G. |
| T33 S/G | L, bounded List/Count, eksik yetki ve fazla satır | 00000/42501/54000. Taşmada kısmi sonuç ve çift yok. | Tam B3 search/distinct, pagination ve gerçek projection G. |
| T34 S | L, yanlış key/tag/audience/login, değişmiş payload; R/K/L privilege | 42501, çift 0 | Geçerli zarfı aynı trusted bağlantıya veren taraf girdi sınırında güvenilir olmalıdır. |
| T35 S/G | L, okumadan önce, sorgu sırasında, yayından önce expiry | 42501 ve çift 0 veya DB commit 00000 ve çift 1 ama yayın yok. | Birleşik gerçek lock bekleme/expiry ve hosting G. |
| T36 S | L, savepoint sonrası yeni challenge ve tekrar issuer çağrısı | Issuer reddi, zorlanan eski zarf 42501, çift 0 | Bir attempt/UOW issuer sözleşmesi. |


## İzole operatör provası

PostgreSQL 18.7 loopback cluster'ında `mega_c2b_final_ordinary_tests` ve `mega_c2b_final_idempotent_tests`, mevcut C2a hazırlığı ile ayrı ayrı kuruldu. Identity A2 ve Maintenance C2a önce uygulandı. Pencere açma/kapatma `mega_history_test_admin`, migration ve salt okunur verifier `mega_tests` login'iyle çalıştı. Kanıt logundaki komut sırası aşağıda. `$target` sadece işaretli sentetik veritabanıdır, `$migrationFile` C2a–C2b aralığında EF'nin ürettiği ordinary veya idempotent SQL'dir.

```powershell
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_tests -f ops/postgresql/verify-inventory-read-audit.sql
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_history_test_admin -f ops/postgresql/prepare-inventory-read-audit-roles.sql
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_tests -c "SET lock_timeout='3s'; SET statement_timeout='15s';" -f $migrationFile
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_history_test_admin -f ops/postgresql/close-inventory-read-audit-role-window.sql
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_tests -f ops/postgresql/verify-inventory-read-audit.sql
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p 54797 -d $target -U mega_tests -f ops/postgresql/verify-authorization-lock-migration.sql
```

İki hedefte final observer 2 Identity, 12 Maintenance history satırı, 0 geçici rol kenarı, 0 yeni şema CREATE izni ve 4 `ENABLE ALWAYS` trigger gördü. `ready for migration` ve `installed` kontrolleri exit 0. İşaretsiz hedef, yanlış operator, açık rol penceresi ve history şema sapması `42501` ile, beklenmedik önceki history marker'ı `23514` ile reddedildi (psql exit 3). İkinci close ve tamamlanmış idempotent tekrar exit 0. PostgreSQL sunucusu temiz kapandı. Ham log ve üretilmiş SQL, çalışma alanında `artifacts/c2b-operator-validation/` altında. Okunabilir kopya `psql-operator-final-readable.log`.

## Sonraki entegrasyon sırası

1. Gerçek signer/key, bağlanan gerçek A2 contract ve hosting sınırı ayrı onaylanır. Commit acknowledgement ve deadline uygulama sözleşmesi ayrı ölçülür.
2. Gerçek ticari kaynak, doğrulayıcı rolü ve source-chain onaylandıktan sonra C2a kilit sırasıyla birleşik C1-C UOW, gerçek revoke yarışları ve B3 projection varyantları sınanır.
3. Production aktivasyon kararı ayrı ele alınır. Retention, purge, denetçi erişimi, hedef veritabanı ve kapasite için kullanıcı onayı gerekir.


## Koşu geçmişi ve ham kanıtlar

| Deneme | Gerçek sonuç | Ham log |
| --- | --- | --- |
| Red metadata | 1 test başarısız. C2b migration ve receipt henüz yoktu. Metadata testinin yeşil koşusu 1/1, exit 0. | `artifacts/c2b-test-first-red.log` ve `artifacts/c2b-test-first-green.log` |
| İlk native migration provaları | Katalog SQL'indeki CASE parse hatası `42601`, testin legacy association zaman damgasında guard reddi `23514`, hazırlık sırasındaki C# derleme hataları. Düzeltmelerden sonra migration history, atomik rollback ve retry kontrolleri geçti. | `artifacts/c2b-migration-smoke.log`, `artifacts/c2b-migration-smoke-retry.log`, `artifacts/c2b-acceptance-first.log` |
| İlk birleşik native koşu | 34 geçti, 34 başarısız. 31 vakada test-only sorgudaki PL/pgSQL ad çakışması `42702`, 3 vakada buna bağlı COMMIT hook timeout. Sunucu kapandı, runner exit 1. | `artifacts/c2b-acceptance-20261125.log` |
| Örtüşen yeniden deneme | Windows testhost Release dosya kilidi `MSB3027/MSB3021`. Test başlamadı. Sunucu kapandı, runner exit 1. | `artifacts/c2b-acceptance-recheck-20261125.log` |
| Düzeltme sonrası hedefli prova | 13 geçti, 0 başarısız, 0 atlanan. Dört List/Count sonucu, sekiz atomicity fault ve rollback command tag. PostgreSQL 18.7 kapanışı dahil runner exit 0. Test edilen 23 kaynak dosyasının SHA-256 değeri uygulama commit'iyle eşleşti. | `artifacts/c2b-acceptance-fixed-20261125.log` |
| Yerel format ve patch | `dotnet format MegaMaintenance.sln --verify-no-changes --no-restore` ve `git diff --cached --check` exit 0. Uygulama commit'i ile başlangıç main arasında `git diff --check` de exit 0. | `artifacts/c2b-format-and-diff.log` |

Yukarıdaki yerel test yolları, PostgreSQL operatör provası hariç, bu dalın ayrı worktree köküne göredir. Runner logu exact filtreyi, çalıştırılan kaynakların SHA-256 değerlerini ve gerçek exit code'u içerir. SQLSTATE beklenen negatif testler bağımsız observer ile commit durumunu doğrular.


## Doğrulanan kabul ve kalite kapıları

**PASS — ISOLATED AUDIT.** PostgreSQL 18.7, geçerli sentetik guarded query sonucu için gerçek kind 17 ve tek typed receipt çiftini aynı transaction'da commit etti. Sıfır sonuçta da audit oluştu. Yetkisiz principal, yanlış actor/session/scope, replay, eksik ya da uyumsuz çift ve başarısız COMMIT korunan uygulama yayını üretmedi. Gerçek G zinciri ve production kabulü açıktır.

| Kontrol | Ölçülen sonuç | Kanıt |
| --- | --- | --- |
| PostgreSQL 18.7 hedefli tam filtre | 68 geçti, 0 başarısız, 0 atlanan. 53 capability, 13 migration/ACL, 1 migration metadata, 1 Production host. Sunucu kapanışı dahil exit 0. | `artifacts/c2b-acceptance-final-20261125.log`. `artifacts/c1-c1c-a84cc53daea34123af21899da60255cf/results/spike.trx`. |
| Backend kalite kapısı | `./scripts/Test-Backend.ps1`, GitHub Ubuntu ve PostgreSQL 18.7 ile exit 0. 584 unit, 1.108 integration, 9 coverage gate regresyonu. 0 başarısız, 0 atlanan. Build 0 uyarı, 0 hata. | [Backend ham job logu](https://github.com/barandnr/mega-maintenance-system/actions/runs/45626635639/job/139248467837) · [TRX ve Cobertura](https://github.com/barandnr/mega-maintenance-system/actions/runs/45626635639) |
| Backend satır kapsamı | %99,60 (13.472/13.526, eşik %81). Domain %99,37, Application %99,45, Infrastructure %99,64, API %97,94. | `backend-test-results` içindeki `artifacts/test-runs/36ae5c8a-2e37-4708-8c83-8adcfabde1f0/coverage-summary.txt`. |
| Frontend CI | 32 bileşen ve 14 Chromium testi geçti. Coverage satır %97,70, dal %96,29. | [Frontend ham job logu](https://github.com/barandnr/mega-maintenance-system/actions/runs/45626635672/job/139248467640) |
| SonarCloud | Quality Gate başarı. Yeni kod tekrarı %0,0, yeni kod coverage metriği %0,0, 0 security hotspot ve 15 yeni issue. Coverage kapısı ayrıca backend'in Cobertura ölçümüne göre çalıştı. | [SonarCloud PR analizi](https://sonarcloud.io/dashboard?id=barandnr_mega-maintenance-system&pullRequest=36) |

Bu sonuçlar uygulama kaynak commit'i `048a11678264822a8776ab1ff051d55dd9efc673` için. GitHub'ın geçici merge checkout'u `2a1c616a4545c68c6be80ad904dac6111884a92e`. Rapor güncellemesinden sonraki dal HEAD'i ve o HEAD'e ait kalite kapıları PR üzerinde görülebilir. [Güncel Draft PR kontrolleri](https://github.com/barandnr/mega-maintenance-system/pull/36/checks)

Tam backend kapısı C2a migration/ACL ve gerçek lock race, C1-C.1d korumalı audit, C1-A authority/association, B2.7 legacy mutation/audit, A2 session/security ve Production host regresyonlarını içerdi. T19'un ortak revoke/read UOW'su G aşamasında. T30'daki provider history lock timeout regresyonu mevcut C2a testiyle yürütüldü, yeni C2b timeout oturumu ayrıca çalıştırılmadı. T33 tam B3 projection ve T35 gerçek birleşik lock/expiry sınırı sonraki entegrasyona açık. Yerel tam backend kalite kapısının tekrarı yapılmadı, tam komut GitHub'daki izole PostgreSQL işinde çalıştı.
