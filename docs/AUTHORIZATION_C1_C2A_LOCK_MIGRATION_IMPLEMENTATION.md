# C1-C.2a — Korumalı authorization kilit altyapısı

Başlangıç `dcd109eb1d522dd398bc19667ec357282724a5ce`, PR #33 merge commit'i ve doğrulanan main HEAD'i. Dal `feature/c1-c2a-protected-lock-migration`. Ayrı worktree kullanıldı. Hedef PostgreSQL 18.7, EF Core 10.0.15 ve Npgsql/provider 10.0.3. Uygulama ve prova kapsamı sentetik izole PostgreSQL 18. [Onaylı tasarım](AUTHORIZATION_C1_C2A_LOCK_MIGRATION_DESIGN.md) · [PR #33](https://github.com/barandnr/mega-maintenance-system/pull/33)

## Migration ve kolon ACL'si

`20261123141000_AddAuthorizationLockInfrastructure` forward-only bir Maintenance migration'dır. Identity A2 ve Maintenance C1-A geçmişini ve aynı etkin migrator'ın sekiz hedefi sahiplenmesini doğrular. Deployment'taki gerçek owner adları ve split-owner topolojisi ayrıca onay gerektirir.

Her hedefte `c1_lock_only boolean NOT NULL DEFAULT false`, `c1_authorization_lock_reject_update` ve `ENABLE ALWAYS` kurulur. `maintenance.c1_reject_authorization_lock_update()`, SECURITY INVOKER ve sabit `pg_catalog, pg_temp` search path kullanır. PUBLIC EXECUTE kaldırılır. Marker'a yönelik UPDATE, aynı değer ve sıfır satır dahil `23514` ile durur. PostgreSQL'in `FOR SHARE` için aradığı UPDATE yetkisi marker ile sınırlıdır. Kolon EF entity, inventory projection veya policy girdisi değildir. [Migration](../src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261123141000_AddAuthorizationLockInfrastructure.cs) · [PostgreSQL SELECT](https://www.postgresql.org/docs/18/sql-select.html) · [PostgreSQL triggers](https://www.postgresql.org/docs/18/sql-createtrigger.html)

| Hedef | PK | `mega_authorization_read_owner` SELECT | UPDATE |
| --- | --- | --- | --- |
| `public."AspNetUsers"` | Id | Id | c1_lock_only |
| `public."UserSessions"` | Id | Id, UserId | c1_lock_only |
| `maintenance."AccountOrganizationMemberships"` | AccountId | AccountId, OrganizationId | c1_lock_only |
| `maintenance."OrganizationTerminalAssociations"` | Id | Id, OrganizationId, TerminalId | c1_lock_only |
| `maintenance."AccountTerminalGrants"` | Id | Id, AccountId, TerminalId, OrganizationId, AssociationId | c1_lock_only |
| `maintenance."AccountPermissionGrants"` | Id | Id, TerminalGrantId | c1_lock_only |
| `maintenance."TerminalLocationHistoryHeads"` | TerminalId | TerminalId | c1_lock_only |
| `maintenance."FunctionalPositions"` | Id | Id, TerminalId | c1_lock_only |

Ayrı rol NOLOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOINHERIT, NOREPLICATION ve NOBYPASSRLS bayraklarını taşır. İki yönlü role membership, ownership, grant option, business DML, geniş SELECT, TRIGGER ve schema CREATE verilmez. Doğrudan Maintenance USAGE verilir. Public USAGE mevcutsa kullanılır. Eksikse migration login'inin o şemada doğrulanmış USAGE grant option'ı gerekir. Provada public schema sahibi ile tablo migrator'ının farklı olabildiği görüldü. Mevcut meşru A2/C1-A writer ve audit ACL'leri korunur. Mevcut tablo düzeyi SELECT/INSERT marker'ı kapsayabilir. Marker policy veya projection'da kullanılmaz.

## Operatör ve atomiklik

- `prepare-authorization-lock-role.sql`, direct superuser ile yalnız izole PostgreSQL 18 hedefinde inert rol hazırlar. Non-superuser CREATEROLE yolunun PostgreSQL 18'de bıraktığı otomatik ADMIN kenarı kabul edilmez. Tekrar hazırlık inert durumda desteklenir. Kurulumdan sonra tekrar doğrulama yolu verifier'dır.
- Normal operator script'leri TCP loopback ve sentetik DB hedefi arar. GitHub servisinin Docker bridge adresi için, doğrulanmış fixture tarafından hazırlanan tam sentetik DB adı ve güvenilir admin DB comment'i gerekir. Comment iş ilişkisi veya authorization kanıtı değildir.
- `authorization-lock-catalog.sql` EF assembly resource'u ve psql verifier için ortak denetimdir. Doğrudan restricted migrator, sentetik hedef, owner, PK/kolon, FK/CHECK dahil constraint parmak izleri, trigger biçimi, eski guard gövdesi SHA-256, mevcut writer rol grafiği, etkili ve varsayılan ACL, RLS, inheritance, publication/replica identity, rule ve view bağımlılıklarını kontrol eder. Geçmiş guard gövdelerinde pinned normal ve provider-idempotent üretimden alınan iki tam parmak izi tanınır. CRLF normalleştirilir. Diğer drift reddedilir.
- `verify-authorization-lock-migration.sql` REPEATABLE READ READ ONLY altında ortak manifesti, iki ayrı history ve guard/history uyumunu denetler. Her normal/idempotent uygulama öncesi ve sonrası ayrı doğrulama gerekir. EF history Up'ı atlayabilir. Guard/ACL drift'i bu nedenle tekrar uygulamayla otomatik düzeltilmez. Beklenmeyen history trigger'ı hem verifier'da hem Up'da reddedilir.
- DDL'den önce ve sekiz `ACCESS EXCLUSIVE` kilidi altında katalog yeniden denetlenir. Guard, kolon, trigger, ACL ve EF history aynı provider transaction'ındadır. Up dışarıda ayarlanmış pozitif `lock_timeout < statement_timeout` ister ve değerleri transaction boyunca sabitler. Provider history lock'u Up öncesinde alınabilir. Dış bağlantı ve toplam komut deadline'ı EF çağrısından önce kurulmalı. Test süreleri üretim kapasite ölçümü değildir.

[Rol hazırlığı](../ops/postgresql/prepare-authorization-lock-role.sql) · [Salt okunur doğrulayıcı](../ops/postgresql/verify-authorization-lock-migration.sql) · [Katalog denetimi](../ops/postgresql/authorization-lock-catalog.sql) · [PostgreSQL rol attribute'ları](https://www.postgresql.org/docs/18/role-attributes.html)

## Açık rollout sınırı

Canonical sıra account/session → membership → association → terminal grant → permission/source → Asset advisory → history head → Position. Gelecekteki proof deposu ayrı karardır. Mevcut C1-A ingress ve source revoke cascade'i bazı kaynaklarda ters sıra kullanabilir. Bu PR writer sırasını değiştirmez. Role ACL'si yalnız lock altyapısını verir. Pozitif grant/source, A2 signer, gerçek `InventoryRead` append ve ortak C1-C UOW ile HTTP yayın sınırı ayrı kabul gerektirir. [C1 §14.2](AUTHORIZATION_C1_DESIGN.md) · [C1-A SQL](../src/MegaMaintenance.Infrastructure/Persistence/Migrations/AddAuthorityFoundation.Sql.cs) · [C1-C.1d](AUTHORIZATION_C1_C1D_LOCK_AND_READ_AUDIT_SPIKE.md)

Repo API startup'ında, iş akışlarında, release/ops ve script kaynaklarında otomatik EF migration veya deployment yolu bulunmadı. Host kapalı operation catalog ve evidence reader'ı kullanıyor. Harici şirket pipeline'ları ve canlı ortam konfigürasyonu ayrıca doğrulanmalı. Bu commit yalnız onaylanan izolasyon koşullarında çalıştırıldı. [Production host](../src/MegaMaintenance.Api/Program.cs) · [Kapalı authorization](../src/MegaMaintenance.Infrastructure/Authorization/ClosedAuthorizationRegistration.cs)

Geri dönüş ayrı bir forward correction gerektirir. Önce varsa gelecekteki facade ve çağıran ACL kapatılır. Uygulama işlemleri ve bağlantılar drain edilir. Yeni role ait grant'ler geri alınır ve bağımlılıklar doğrulanır. Fiziksel kaldırma gerekiyorsa dönüştürme bakım penceresinde aynı DDL kilit sırasıyla uygulanır. Audit, business kayıtları ve migration geçmişi korunur. Gerçek ortama çıkmadan önce owner manifesti, rollout/rollback, backup/PITR, bakım penceresi ve deployment onaylanır.

## Komutlar ve operatör provası

Hedefli PostgreSQL komutu mevcut `tests/RealSchemaAuthorizationSpike/Run-Spike.ps1` runner'ını kullanır. Kalite kapıları aynı çözümde çalıştırılır.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/RealSchemaAuthorizationSpike/Run-Spike.ps1 -Filter 'FullyQualifiedName~AuthorizationLockMigrationTests|FullyQualifiedName~AuthorizationLockMigrationRaceTests|FullyQualifiedName~ActualProductionRegistrationStaysClosedDespiteConfigurationAndExposesNoBusinessRoutes'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresTrustBoundarySpike/Run-Spike.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/TrustedCommitSpike/Run-Spike.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
git diff --check dcd109eb1d522dd398bc19667ec357282724a5ce...HEAD
```

Tam backend, repo CI ile aynı test environment anahtarlarını kullanan fresh, loopback PostgreSQL 18 kümesinde çalışır. Chromium kimlik doğrulama testleri için locked frontend bağımlılıkları ve yerel güvenilir HTTPS sertifikası kullanılır. Ayrı hedefli koşu aynı test/migration kaynaklarının SHA-256 değerlerini kaydeder. C1-C.1c/C1-C.1d regresyon runner'ı doğrulanmış başlangıç SHA'sını ve kendi filtresini loglar. Tam backend, C1-A/1c/1d senaryolarını da implementation kaynaklarıyla tekrar kapsar.

Bağımsız operator provasında hem normal hem geçmiş idempotent EF SQL'iyle kurulmuş sentetik PostgreSQL 18.7 başlangıçları kullanıldı. `psql -X` preflight `ready for migration`, uygulanmış ve tekrar çalıştırılmış SQL sonrasında `installed` döndürdü. Son katalog gözlemi bir history satırı ve sekiz `ENABLE ALWAYS` statement trigger gösterdi. Bootstrap yetkisi ve unsafe rol üyeliği `42501` verdi. History/guard uyumsuzluğu ve kapatılmış trigger `42501` ile reddedildi. Read owner'ın sıfır satırlı marker UPDATE'i `23514` verdi. Bu prova dış şirket deployment sistemi veya production owner manifesti için ölçüm değildir.

`$port` ve `$database` fresh loopback fixture'ın değerleridir. Sentetik setup superuser rolü hazırlar. Doğrudan restricted tablo migrator'ı aynı verifier'ı migration öncesi ve sonrası çalıştırır.

```powershell
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $port -U mega_history_test_admin -d $database -f ops/postgresql/prepare-authorization-lock-role.sql
psql -X -v ON_ERROR_STOP=1 -h 127.0.0.1 -p $port -U mega_tests -d $database -f ops/postgresql/verify-authorization-lock-migration.sql
```

## Geliştirme koşularındaki düzeltmeler

- İlk hedefli derleme testteki `Migration` ad çakışmasını, sonraki bir derleme audit regresyonundaki eksik test yardımcı adı referansını bildirdi. Bunlar sırasıyla `CS0229` ve `CS0103` idi.
- Ara hedefli koşu 45 vakadan 43'ünü geçti. Provider history lock hatası gerçek `55P03` kodunu taşıyordu. Npgsql EF sarmalayıcısı testte doğrulandı. B2.6 kapatma testi aynı gerçek fonksiyondan sadece `Id` alacak şekilde düzeltildi. İlk sorgu Npgsql'in spesifik bileşik satır tipini scalar olarak okumaya çalışıyordu.
- İlk bağımsız idempotent SQL provası, EF kaynak biçimleme farkı nedeniyle guard gövdesi kontrolünde durdu. Bağımsız katalog sorgusu kısmi DDL, ACL veya EF history kaydı kalmadığını gösterdi. Guard biçimi düzeltildi. Mevcut guard'ların normal ve idempotent EF biçimleri için iki tam parmak izi ayrı ayrı prova edildi.
- Backend'in önceki yerel denemeleri restore/format hazırlığı ve test import sıralaması nedeniyle kalite kapısında durdu. Final test kaynaklarında import sırası düzenlendi. Başlangıç loglarının exit code'ları başarılı koşuyla birleştirilmedi.
- İlk GitHub Backend CI koşusunda 584 unit vaka geçti, entegrasyon koşusu 1037 başarılı ve 4 başarısız vaka bildirdi. İki migration-order vakası, assembly migration listesi ve C1-A fixture'ının pending migration kontrolü eski sınırda kalmıştı. History beklentileri güncellendi. C1-A fixture'ı hâlâ yalnız C1-A'yı uygular ve C2a'nın beklediğini doğrular. Bu düzeltme SQL'i, ACL'leri veya test fixture'larının migration hedeflerini değiştirmez. [İlk Backend CI](https://github.com/barandnr/mega-maintenance-system/actions/runs/45557169512)
- 23 Kasım'da kesilen hedefli ve eski şema koşularının kısmi logları saklandı. Yeni koşular 25 Kasım'da ayrı küme ve checkout'larda başlatıldı.

Tarihsel `AuthorityTestStore` C1-A migration'ına sabitlendi. Eski C1c/C1d deneyi kendi önceki şemasında kalır. C2 testleri exact yeni migration'ı, gerçek NOLOGIN/effective role ve runtime login'i ayrı fixture ile kullanır. [Tarihsel fixture](../tests/MegaMaintenance.IntegrationTests/AuthorityTestSupport.cs) · [Yeni migration ve ACL testleri](../tests/MegaMaintenance.IntegrationTests/AuthorizationLockMigrationTests.cs) · [Yarış testleri](../tests/MegaMaintenance.IntegrationTests/AuthorizationLockMigrationRaceTests.cs)

## Kaynak commit ve hedefli kabul

Migration ve operator kaynakları `a97cf514c315661d01bd3652c168dc2e1cf08b61` commit'inde. Son uygulama ve test kaynağı `6b204efe6032a529ba5b310cf48a3a4adc964981`. İkinci commit yalnız iki tarihsel regresyon testinin migration beklentilerini güncelledi. [Draft PR #34](https://github.com/barandnr/mega-maintenance-system/pull/34) · [Son kaynak commit'i](https://github.com/barandnr/mega-maintenance-system/commit/6b204efe6032a529ba5b310cf48a3a4adc964981)

25 Kasım hedefli koşu 30 migration/ACL, 20 lock race ve 1 Production host vakasında 51 başarılı, 0 başarısız ve 0 atlanan test verdi. Gerçek PostgreSQL 18.7 kapanışı tamamlandı. Runner `exit 0`.

| Gözlem | Kanıt |
| --- | --- |
| Dar NOLOGIN owner ve gerçek runtime login | Role/DDL/fonksiyon erişim denemeleri `42501`. Delegation uyarısı `01007` yeni hak bırakmadı. Bağımsız observer exact ACL'yi tekrar ölçtü. |
| Lock-only DML | Gerçek değer, no-op ve sıfır satır girişimleri `23514`. Replica modundaki trusted sentetik deneme de guard'ı çalıştırdı. Kolon ve mevcut audit satırları korunarak geri dönüldü. |
| History ve atomiklik | Provider history lock bağımsız observer tarafından `pg_blocking_pids` ve `pg_locks` ile görüldü. Dış server budget `55P03` verdi. EF ve generated-idempotent SQL yollarında sentetik `P0001` hatası, yazılmış history satırı ve sekiz yeni DDL/ACL'nin tamamını rollback etti. Her yolun temiz tekrarı başarılı. |
| Drift ve tekrar | Yanlış owner, eksik/üyeliği olan rol, history trigger, kaldırılmış CHECK, RLS, view, grant/default ACL ve kapatılmış trigger `42501`. History mevcutken tekrar yapılan bağımsız kontrol drift'i reddetti. |
| Eşzamanlılık | Gerçek membership revoke ve association end iki sıralı. Gerçek A2 logout/deactivation sonrası yeni doğrulama ret, eski B2.7 actor yolu `28000`. Ters sıra `40P01`, eski serializable görünüm `40001`, lock timeout `55P03`, DB cancellation `57014` ve failed transaction `25P02`. |
| Mevcut resource writer ve audit | Asset advisory → head → Position sırası ile gerçek close/move, Location rename ve revision yarışları. Meşru writer commit'i mutation audit'iyle görüldü. `InventoryRead` (17) C2 sonrası da `23514`. |
| Production host | Gerçek kayıtlar üzerinden 16 statik operation fail-closed. Kaynak SHA test, migration ve operator dışında production DI diff'i içermiyor. |

Hedefli ham log `artifacts/c2a-target-20261125.log`. TRX, aynı logun `Results File` satırındaki ayrı checkout artifact'ıdır. Önceki sentetik C1-C.1a ve C1-C.1b koşuları sırasıyla **11/11** ve **16/16** geçti. Kapanışlar dahil `exit 0`. Ham loglar `artifacts/c2a-prior-a.log` ve `artifacts/c2a-prior-b.log`.

```text
Test Run Successful.
Total tests: 51
     Passed: 51
server stopped
RUNNER_EXIT_CODE=0
```

C1-C.1c/C1-C.1d ve A2, C1-A, B2.6, B2.7 için birleşik gerçek-şema regresyonu başlangıç SHA'sında **155 başarılı, 0 başarısız, 0 atlanan, PostgreSQL kapanışı dahil exit 0** sonucunu verdi. Ham log `artifacts/c2a-prior-cd-20261125.log`. Exact filtre ve başlangıç SHA'sı logun başında kayıtlıdır. Tek koşu 13 korumalı lock, 16 korumalı audit, 8 gerçek C1-C.1c, 13 installation race, 8 session race, 4 record-audit race vakası ve bunlarla ilişkili diğer yetkilendirme testlerini içerir.

Exact uygulama kaynağındaki salt okunur psql postflight `installed`, `VERIFIER_EXIT_CODE=0` ve `SHUTDOWN_EXIT_CODE=0` verdi. Ham log `artifacts/c2a-operator-exact-head.log`.

Migration geçmişi beklentileri düzeltildikten sonra PostgreSQL 18.7 üzerindeki dört vakalık hedefli regresyon **4 başarılı, 0 başarısız, 0 atlanan, kapanış dahil exit 0** verdi. Ham log `artifacts/c2a-pending-migration-regression.log` test kaynaklarının SHA-256'larını ve exact filtreyi içerir.

## Tam kalite kapısı

`6b204efe6032a529ba5b310cf48a3a4adc964981` üzerinde GitHub Ubuntu workflow'u gerçek PostgreSQL 18.7 servisiyle `./scripts/Test-Backend.ps1` çalıştırdı. Restore, Release build, format, coverage kapısı, whitespace ve servis kapanışı başarılı. Derlemede 0 uyarı ve 0 hata var. [Backend CI ve ham job logu](https://github.com/barandnr/mega-maintenance-system/actions/runs/45558742100/job/139017026202)

| Backend kapısı | Başarılı | Başarısız | Atlanan |
| --- | ---: | ---: | ---: |
| Unit | 584 | 0 | 0 |
| Entegrasyon | 1041 | 0 | 0 |
| Coverage hesaplama regresyonu | 9 | 0 | 0 |

| Katman | Satır kapsamı |
| --- | ---: |
| Domain | %99,37 (314/316) |
| Application | %99,45 (360/362) |
| Infrastructure | %99,80 (11173/11195) |
| API | %97,94 (238/243) |
| Birleşik backend | %99,74 (12085/12116), eşik %81 |

Backend ham artifact dizini job logunda `artifacts/test-runs/0d2f1668-0700-470b-89b0-ee7447d472c3`. TRX, Cobertura XML, özet ve Chromium authentication çıktısı `backend-test-results` artifact'ına yayınlandı. Yerel tam `dotnet format --verify-no-changes` ve başlangıç commit'inden `git diff --check` ayrı olarak `exit 0` döndürdü. Ham log `artifacts/c2a-format-and-diff-20261125.log`. [CI artifact'ları](https://github.com/barandnr/mega-maintenance-system/actions/runs/45558742100)

Frontend CI, 32/32 bileşen ve 14/14 tarayıcı testini geçti. Bileşen satır kapsamı %97,70, dal kapsamı %96,29. TypeScript, lint ve production build adımları başarılı. [Frontend CI ve ham job logu](https://github.com/barandnr/mega-maintenance-system/actions/runs/45558742152/job/139017026888)

## Karar

**PASS — ISOLATED MIGRATION.** Sekiz fiziksel tablonun dar `FOR SHARE` yetkisi, marker UPDATE reddi, writer ve audit uyumu, drift kontrolü ve provider history dahil atomiklik sentetik PostgreSQL 18.7'de doğrulandı. Production host kapalı yetkilendirme kayıtlarıyla kalır. Dağıtım ve C1-C aktivasyonu için ayrıca onay gerekir.

## Dağıtım öncesi açık doğrulamalar

- Şirket veritabanındaki gerçek tablo/schema sahipleri, mevcut rol grafiği, ACL drift'i ve harici pipeline incelemesi çalıştırılmadı. Sentetik dump/restore provası, üretim boyutundaki DDL kilit süresi, backup/PITR ve bakım penceresi ölçülmedi. Her biri gerçek ortam rollout onayının girdisidir.
- Doğrulanmış iş ilişkisi, pozitif grant/source revoke ve gerçek proof deposu için kullanıcı kararı bekleniyor. Yarış kanıtı mevcut sentetik satırlara ve aktif writer yollarına aittir. Gelecekteki facade için writer kilit sırası ayrıca gözden geçirilmeli.
- Korumalı `InventoryRead` audit sözleşmesi C1-C.2b'de ayrı kabul gerektirir. Gerçek A2 signer entegrasyonu, ortak C1-C UOW ve commit sonrası HTTP yayını açık bağımlılıklardır. Production BusinessAccess, operation catalog ve Customer erişimi kapalıdır.
