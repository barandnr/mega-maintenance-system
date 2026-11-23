# C1-C.1d — Salt kilit ayrıcalığı ve korumalı InventoryRead deneyi

Başlangıç `14503dcea9022b77325ef2340291fe6fc221d525`. GitHub main, origin/main ve yerel main aynı SHA'da. PR #28–#31 merge edilmişti. Deney dalı `spike/c1-c1d-protected-locks-read-audit`. Yerel çalışma, mevcut dalı ve izlenmeyen plan dosyasını koruyan ayrı bir worktree'de yapıldı.

**Sonuç — CONDITIONAL.** Salt kilit adayı, çalıştırılan gerçek membership ve association yarışlarında mevcut writer'larla aynı satırda çakıştı ve iş sütunu, lock sütunu, no-op ve sıfır satırlı UPDATE girişimlerini engelledi. Mevcut guard, gerçek `InventoryRead` (17) eklemesini reddetti. Commit atomikliği ayrı bir sentetik journal'da ölçüldü. Gerçek kind-17 guard ve role/ACL değişikliği, birleşik C1 UOW ve güvenilir A2 signer ayrı kabul gerektiriyor.

## Gerçek şema ve deney sınırı

Identity migration'ları önce, Maintenance ve C1-A migration'ları sonra uygulanır. PostgreSQL 18 üzerinde `public.__EFMigrationsHistory` ve `maintenance.__EFMigrationsHistory` ayrı kalır. B2.7 ve C1-A trigger, FK, CHECK, exclusion ve deferred denetimleri etkin kalır. Ek roller, kilit sütunları, trigger ve audit yan tablosu yalnız sentetik test veritabanındaki `spike-only` fixture'a aittir. Production DI, migration, ACL, model ve HTTP route diff'inin kapsamı dışındadır. [C1-C.1c](AUTHORIZATION_C1_C1C_REAL_SCHEMA_SPIKE.md) · [C1-A](AUTHORIZATION_C1_A_IMPLEMENTATION.md) · [B2.7](RECORD_RESPONSIBILITY_AUDIT_B2_7.md)

## Kilit modelleri

| Aday | Güvence | Kalan koşul |
| --- | --- | --- |
| Gerçek satırda `FOR SHARE`, özel kilit sütunu ve statement trigger | Yazan taraf mevcut satırı UPDATE ettiğinde çakışma PostgreSQL tarafından sağlanır. UPDATE yetkisi özel sütunla sınırlanır. `BEFORE UPDATE OF … FOR EACH STATEMENT`, UPDATE hedefi aynı değer olsa veya hiçbir satır eşleşmese de çalışır. | Sütun, trigger ve minimum ACL her tablo için birlikte kurulmalı. Partition/view/alternatif yazma yüzeyleri ve teknik role üyelik yalıtımı ayrı doğrulanmalı. |
| Ayrı koordinasyon anahtarı | Aynı anahtarda okur ve tüm yazarlar protokole katılırsa etkili olabilir. Gerçek tablolarda lock-only UPDATE yetkisi ihtiyacını kaldırır. | Her revoke, association end, grant/source değişimi ve alternatif writer koordinasyon anahtarını aynı sırada kullanmalı. PostgreSQL tablo DML'yi kendiliğinden bu anahtarla ilişkilendirmez. |
| Mevcut B2.6 protokolü | Asset advisory kilidi, resource katmanındaki mevcut installation değişiklikleriyle aynı anahtarı paylaşabilir. Asset → history head → Position sırası korunur. | Asset advisory anahtarı membership, association veya grant/source satırlarını kapsamaz. Mevcut history writer'ı read owner yapmak sürüm yazma yetkisini de taşır. |

`FOR SHARE` için seçilen tablonun en az bir sütununda UPDATE gerekir. Kolon grant'i bu önkoşulu karşılar. DML ret güvencesi, satır sayısı sıfır olduğunda da çalışan statement trigger'a bağlıdır. İş kolonlarında hiç UPDATE verilmemesi ek bir sınırdır. Revoke/end anahtar olmayan sütunları güncellediği için mevcut C1 protokolünde FOR SHARE gerekir. FOR KEY SHARE bu UPDATE'lerle çakışmayı garanti etmez. [PostgreSQL 18 SELECT](https://www.postgresql.org/docs/18/sql-select.html) · [CREATE TRIGGER](https://www.postgresql.org/docs/18/sql-createtrigger.html) · [Explicit Locking](https://www.postgresql.org/docs/18/explicit-locking.html)

C1 §14.2, account → session → membership → association → terminal grant → permission/source → Asset advisory → head → Position sırasını, grup başına deterministik sıralamayı ve kilitlerden sonra scope'u yeniden çözmeyi gerektirir. Tamamlanacak proof/verification için ayrı kilit tablosu ve kesin sırası henüz onaylanmadı. B2.6'nın gerçek resource sırası ve Location mutation'larının SERIALIZABLE sınırı korunur. Kaynak locator'ı yalnız kilit adayını belirler. `40001`, `40P01`, `55P03` ve cancellation eski Allow'un yeniden kullanımına izin vermez. Bir retry yeni UOW, actor, scope ve okuma gerektirir. [C1 tasarımı §14.2](AUTHORIZATION_C1_DESIGN.md) · [B2.6](ASSET_INSTALLATION_HISTORY_B2_6.md)

## Principal ve ACL

| Principal | Deneysel yetki | Açık sınır |
| --- | --- | --- |
| Aşama A NOLOGIN read owner | Sekiz gerçek tabloda sorgunun kullandığı kolonlarda SELECT, yalnız `c1d_spike_lock_only` üzerinde UPDATE. Tablo ve koruma trigger'ı sahibi farklı. | Salt SQL rolü, gerçek tenant bazlı authorization mekanizması değildir. Güvenilir çağıran ve sınırlandırılmış giriş noktası gerekir. |
| `mega_app_runtime` | Mevcut A2/record provenance yüzeyi korunur. Yeni business SELECT/DML, spike capability EXECUTE ve yüksek role üyelik yok. | Actor provenance tek başına protected read açmaz. |
| Aşama B NOLOGIN function owner | Fixture scope ve gereken membership/association/installation kolonlarında SELECT, mevcut actor assertion imzasında EXECUTE, companion journal'da INSERT. | Gerçek `AuditEvents` yazma yetkisi yok. Aşama A kilit sözleşmesiyle birleşik değildir. |
| Aşama B NOLOGIN test executor | Tam imzalı fixture okuma fonksiyonu ve `record_audit_begin_actor(uuid,uuid)` EXECUTE. Fixture şeması USAGE. | Test yöneticisi etkin kısıtlı role geçer. Executor, trusted test process girdisi varsayar. Gerçek A2 signer, key işletimi ve HTTP adapter'ı ayrı bağımlılıktır. |
| Mevcut audit, history ve installation writer'ları | Kendi mutation ve audit yetkileriyle mevcut akışta çalışır. | Revoke/association kapanışı, revision ve installation mutation yetkileri olduğundan yeni read owner için uygun değildir. |

Kilit fixture'ının uyguladığı desen `ALTER TABLE … ADD COLUMN c1d_spike_lock_only boolean NOT NULL DEFAULT false`, `BEFORE UPDATE OF c1d_spike_lock_only … FOR EACH STATEMENT`, `ENABLE ALWAYS TRIGGER`, ardından ayrı read owner'a gerekli kolonlarda SELECT ve yalnız bu sütunda UPDATE grant'idir. Actor ve session, membership, association, terminal/permission grant, history head ve Position tablolarındaki artış test kapsamıdır. Grant tablolarında canlı positive source-chain oluşturulmaz. SQL ve testlerdeki rol/nesne isimleri yalnız gereksinimin deneysel uygulamasıdır. [Kilit fixture'ı](../tests/MegaMaintenance.IntegrationTests/ProtectedAuthorizationLockSpikeSupport.cs) · [Audit fixture'ı](../tests/MegaMaintenance.IntegrationTests/ProtectedInventoryReadAuditSpikeSql.cs)

## InventoryRead sözleşmesi

`AuditEventKind.InventoryRead = 17`. B2.7/C1-A guard, `AuditEvents` INSERT için mevcut korumalı writer'ı denetler. Aktör dışında normal record event türleri 2 ve 3'tür. C1-A dalları yalnız tanımlı authority mutation olaylarını ve trigger bağlamını kabul eder. `record_audit_begin_actor`, gerçek A2 account/session verisini account → session sırasıyla kilitler ve aktiflik, MFA, stamp, revoke, idle ve absolute expiry'yi denetler. `ActorValidated` bu transaction'daki authentication provenance'ıdır. Complete authority path, projection veya read-audit capability yerine geçmez. [Audit guard SQL](../src/MegaMaintenance.Infrastructure/Persistence/Migrations/AddAuthorityFoundation.Sql.cs) · [A2](AUTH_SESSION_A2.md) · [B2.7](RECORD_RESPONSIBILITY_AUDIT_B2_7.md)

| Alan | Gerçek şema ve öneri |
| --- | --- |
| Olay ve actor | Statik kind, `ActorKind` ve `ActorAccountId` mevcut. Yeni read capability actor'u aynı-xid DB doğrulaması ve güvenilir A2 sunucu bağlamından türetmeli. |
| Operation ve projection | `AuthorityOperationCode` mevcut authority mutation CHECK'lerine bağlı. InventoryRead için ayrı typed operation/projection sözleşmesi gerekir. |
| Yetkili scope | `ScopeTerminalId` ve `ScopeOrganizationId` mevcut. `TargetAssociationId` authority mutation bağlamına ait. InventoryRead için exact scope ve association bağı typed read kanıtında açıkça temsil edilmeli. |
| Korelasyon ve zaman | `CorrelationId`, `DatabaseTransactionId`, `RecordedAtUtc` ve `Outcome` mevcut. Sunucu correlation'ı bağımsız üretir, DB xid ve kayıt zamanı ekler. |
| Sonuç sayısı ve typed bağlar | Üretilen sonuç sayısı için mevcut kolon yok. Mevcut typed target ve source alanları kendi CHECK/FK ailelerine bağlı. Read outcome ve count yalnız aynı sorgudan türetilmeli. Tek kaynak ve projection bağının nasıl tutulacağı sözleşme kararıdır. |

Öneri, ayrı NOLOGIN append capability ve dar özel bir typed sidecar'dır. Gerçek `AuditEvents` ile bağlantı için ayrı onaylı bir guard dalı ve CHECK/FK düzeni gerekir. Guard actor provenance, current xid, exact scope, operation/projection ve aynı SQL iş okumasına ait kanıtı birlikte denetlemeli. Mevcut creation/mutation yolları kendi rol ve transition kontrollerini korumalı. Kayıtlarda cookie, oturum ID'si, signer anahtarı/imza, ham SQL, müşteri belgesi, serbest JSON veya gizli grant içeriği yer almaz. [Audit model eşlemesi](../src/MegaMaintenance.Infrastructure/Persistence/RecordAuditConfiguration.cs) · [Rol ayrımı](RECORD_AUDIT_ROLE_SEPARATION_P1.md)

## UOW, signer ve yayın sınırı

UOW tek primary connection ve transaction'a sahip olmalı. Güvenilir A2 adaptörü doğrulanmış actor/session bağını sağlar. Caller GUC, body alanları ve DB `current_user` bu bağı sağlamaz. İmzalı kanıt actor/session, audience, operation/projection, exact scope, süre ve transaction challenge ile eşleşmeli. Geçerli imzalı kanıt yalnız güvenilir sunucu ve DB doğrulama sınırında kalır. B.2/B.3 adaptörlerine aynı UOW'ya katılan sorgu çekirdekleri gerekir. Bugünkü production catalog ve evidence reader kapalıdır. [C1-C.0](AUTHORIZATION_C1_C0_TRUST_BOUNDARY_DESIGN.md) · [C1-B.1](AUTHORIZATION_C1_B1_IMPLEMENTATION.md) · [C1-B.2](AUTHORIZATION_C1_B2_IMPLEMENTATION.md) · [C1-B.3](AUTHORIZATION_C1_B3_IMPLEMENTATION.md)

DB satırları commit'ten önce güvenilir sunucu buffer'ına gelebilir. Başarılı ve kesin commit sonrasında bounded buffer yayımlanır. Audit, commit veya cancellation hatası bütün UOW'yu kapatır. HTTP header/body yayını ve hata sınıflandırması hosting sorumluluğudur. Savepoint rollback transaction içi tüketim ve audit state'ini geri alabilir. UOW savepoint/connection kontrolünü dışarı vermez ve tüketim bayrağı tek başına replay güvencesi sağlamaz. Challenge kota, TTL, cleanup, key lifecycle ve belirsiz commit sözleşmesi ayrı kabul ister. [C1-C.1a](AUTHORIZATION_C1_C1A_SPIKE.md) · [C1-C.1b](AUTHORIZATION_C1_C1B_SPIKE.md) · [PostgreSQL ROLLBACK TO SAVEPOINT](https://www.postgresql.org/docs/18/sql-rollback-to.html)

## Gözlenen sınırların yorumu

Lock-only sütun ACL'si DML'yi engelleyen guard ile birlikte çalışır. PostgreSQL aynı sütun yetkisini farklı SELECT locking strength'leri için de kullanır. Production çağrısı sorguyu sabit tutmalı ve sadece gereken lock strength'e izin vermeli. Uzun süre kilit tutma ve yoğun geçerli çağrıların etkisi transaction/lock deadline, kota ve operasyon izlemesine bağlıdır. Aşama A, admin tarafından `SET SESSION AUTHORIZATION` ile girilen etkin NOLOGIN rolünün gerçek PostgreSQL yetkilerini ölçer.

Aşama B'de ayrı NOLOGIN executor test yöneticisi tarafından etkinleştirilir. Rol, authentication sınırının simülasyonudur. Existing `record_audit_begin_actor` çağrısındaki account/session değerleri sentetik sunucu fixture'ından gelir. Companion fonksiyon, membership/association ve gerçek installation projection'ını tek MVCC snapshot'ında çözer. Bu fonksiyon Aşama A satır kilitlerini tutmaz. Okuma snapshot'ından sonra gelen eşzamanlı bir kapanış bu fixture'ın commit'ini beklemek zorunda değildir. Bu deney, revoke ile korunan audit'in birleşik garantisini kanıtlamaz.

Companion insert yalnız tek SECURITY DEFINER fonksiyonunun sabit sorgusundan türetilir. Definer'ın test journal üzerindeki INSERT yetkisi bu fonksiyonun denetlenmiş gövdesine güvenmeyi gerektirir. Actor event kimliğine FK vardır ve xid/actor/correlation eşitliği test edilir. Bu eşitlik, definer'ın çağırabileceği her varsayımsal sorgu için bağımsız bir append guard değildir. Gerçek audit için ayrı append capability ve korunan receipt sözleşmesi hâlâ onaya ve DB doğrulamasına bağlıdır.

## Ortak kabulün sınırı

Testlerde kullanılan fixture scope, ticari ilişki belgesi veya C1 grant/source zinciri değildir. Association creation audit'i ile `ActorValidated` sırasıyla ilişki kaydının ve authentication doğrulamasının provenance'ını sağlar. ÇMU geçmişinden veya bu audit kayıtlarından pozitif `RelationshipVerificationEvidence` çıkarılmaz.

Gerçek `InventoryRead` guard kabulü eksik kaldığı sürece Aşama D'deki tek production-benzeri akışın pozitif kabulü mümkün değildir. Kilit deneyi gerçek membership/association writer'larıyla, audit deneyi ayrı typed journal ile ölçülür. Journal'da successful transaction, actual kind-17 kaydının veya gerçek C1 scope kararının kanıtı sayılmaz. Eksik gerçek guard/ACL ve A2 bağlarıyla production UOW açılmaz.

## Testlerin ölçtüğü davranış

| SQLSTATE veya gözlem | Ölçüm |
| --- | --- |
| `42501` | Business kolonu UPDATE, yetkisiz role geçiş, trigger/şema DDL, doğrudan runtime audit/table erişimi ve başka account/organization/terminal scope'u reddedilir. |
| `23514` | Lock-only kolonu için değer değişikliği, no-op ve sıfır satırlı UPDATE statement guard'ı çalıştırır. Mevcut C1 audit guard'ı gerçek kind 17'yi reddeder. Ayrı fixture CHECK hatası audit append'i anında durdurur. |
| `40001` | Serializable read, revoke veya close sonrası eski snapshot ile devam edemez. |
| `40P01` | Kasıtlı ters sıra gerçek PostgreSQL deadlock victim'ını rollback'e zorlar. |
| `55P03`, `57014` | Satır kilidi bekleyen okuyucuda lock timeout ve cancellation. Failed transaction yeni iş komutuna `25P02` verir. Taze karar revoke durumunu okur. |
| `28000` | Mevcut A2 session revalidation ve önceki xid'e ait actor kanıtı reddedilir. Pool'dan aynı fiziksel backend dönse de yeni xid gerekir. |
| `23503` | Deferrable companion FK yalnız COMMIT'te hata verir. Protected UUID buffer dolmuş olsa da publisher'a veri verilmez. |
| `23505` ve `54000` | Aynı xid'de ikinci journal append tekillik sınırında kalır. İki sonuçluk fixture projection sınırını aşmak partial sonuç veya audit yayımlamaz. |

Kilit yarışında iki işlem ve ayrı gözlemci vardır. Read-first kurgusunda writer'ı `pg_blocking_pids` ile beklemede görürüz. Read commit veya rollback sonrası gerçek writer revoke/close ve audit'i yazar. Revoke-first kurgusunda SHARE okuması bekler ve READ COMMITTED iptali görür. SERIALIZABLE davranışı ayrı ölçülür. Asset advisory testi mevcut B2.6 installation close fonksiyonunun gerçekten aynı anahtarı beklediğini gözler. Ayrı koordinasyon satırı yalnız ona katılan sentetik işlemlerin çakışmasını kanıtlar. [Kilit testleri](../tests/MegaMaintenance.IntegrationTests/ProtectedAuthorizationLockSpikeTests.cs)

Audit fixture'ı gerçek association ve membership'e bağlı tek sentetik scope, gerçek installation tablosunda sabit sıralı dar asset ID projection ve SQL'den türetilen typed journal kullanır. Projection en fazla iki sonuç döndürür. Bir ve iki satırlı başarılı dönüş test edildi. Başka kuruluş aynı terminalde gerçek association'a sahip olsa da fixture scope yetkisi yoksa çağrı reddedilir. Başka terminal, başka account, iptal edilen session ve kapanmış association ayrı ret girdileridir. Trusted test publisher, buffer'da satırı gözleyebilir ve yalnız COMMIT başarılıysa sonuç verir. Doğrudan journal append veya sorgusuz success audit yüzeyi açılmaz. Bu CLR test publisher'ı ile ölçülür. Gerçek HTTP commit kapısı önceki sentetik C1-C.1b runner'ında sınanır. [Audit testleri](../tests/MegaMaintenance.IntegrationTests/ProtectedInventoryReadAuditSpikeTests.cs)

## Çalıştırma ve kanıt

Windows üzerinde PostgreSQL 18.7 ve .NET SDK 10.0.404 kullanıldı. Gerçek şema runner'ı, ayrı loopback veritabanlarına migration uygular. Önceki sentetik C1-C.1a/C1-C.1b runner'ları SCRAM test kümeleri kullandı. Gerçek şema ve tam backend runner'ları, mevcut repo test fixture'ının güven modeline uygun loopback-only trust test kümeleri kullandı. Bu, production SQL authentication kanıtı sağlamaz. C1-C.1c regresyonu temiz main checkout'unda, son hedefli deney de ayrı checkout'ta eşleşen fixture dosyalarıyla çalışır. Tam backend gate deney worktree'sindedir. Derleme çıktıları, PostgreSQL cluster ve portlar paylaşılmaz.

Tekrarlama komutları:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/RealSchemaAuthorizationSpike/Run-Spike.ps1 -Filter 'FullyQualifiedName~ProtectedAuthorizationLockSpikeTests|FullyQualifiedName~ProtectedInventoryReadAuditSpikeTests|FullyQualifiedName~ActualProductionRegistrationStaysClosedDespiteConfigurationAndExposesNoBusinessRoutes'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/RealSchemaAuthorizationSpike/Run-Spike.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresTrustBoundarySpike/Run-Spike.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/TrustedCommitSpike/Run-Spike.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
dotnet test tests/MegaMaintenance.UnitTests --configuration Release --filter 'FullyQualifiedName~InventoryQueryPlanTests|FullyQualifiedName~TypedAuthorizationDecisionTests'
dotnet test tests/MegaMaintenance.UnitTests --configuration Release --no-build --filter 'FullyQualifiedName~StaticAuthorityPolicyTests'
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
git diff --cached --check
```

Backend betiği için repo CI ile aynı test env anahtarları ve güvenilir HTTPS/Chromium hazırlığı kullanıldı. Bağlantı test değişkenleri yalnız yeni sentetik PostgreSQL cluster'ını gösteriyordu. Hedefli Production host testi mevcut gerçek DI kayıtlarından 16 statik operation'ın her birini deniyor. Statik policy testi 16 ayrı anahtar olduğunu ayrıca doğrular.

İlk hedefli koşuda B2.6 kurulum kapatma fixture'ı, aynı transaction'da `record_audit_begin_actor` çağrısı eksik olduğundan `28000` ile durdu. Writer, gerçek audit guard'a uygun olarak reddedildi. Fixture, mevcut actor protokolünü çağıracak ve kapanışla birlikte yazılan mutation audit'ini doğrulayacak şekilde düzeltildi. İnceleme sonrası test executor'ı da NOLOGIN rolüne daraltıldı. İlk koşunun logu `artifacts/c1d-targeted-ff81cbb372954563b7f5aa3d44f15c61.log` altında saklanıyor.

| Yerel koşu | Geçen | Başarısız | Atlanan | Çıkış ve ham log |
| --- | ---: | ---: | ---: | --- |
| C1-C.1d hedefli, son kaynak | 30 | 0 | 0 | `0`, `server stopped`, `artifacts/c1d-targeted-final.log` |
| C1-C.1c varsayılan, C1-A/B2.7/A2/B2.6 ve resource regresyonları dahil | 118 | 0 | 0 | `0`, `server stopped`, `artifacts/c1d-prior-c.log` |
| C1-C.1a sentetik PostgreSQL | 11 | 0 | 0 | `0`, `server stopped`, `artifacts/c1d-prior-a.log` |
| C1-C.1b sentetik Kestrel | 16 | 0 | 0 | `0`, `server stopped`, `artifacts/c1d-prior-b.log` |
| İlk hedefli koşu, düzeltilen B2.6 fixture hatası | 29 | 1 | 0 | `1`, `server stopped`, `artifacts/c1d-targeted-ff81cbb372954563b7f5aa3d44f15c61.log` |

Son hedefli 30 test, 13 kilit vakası, 16 read-audit vakası ve 1 Production host regresyonudur. Statik policy test koşusunun 43 vakası `exit 0`, 198 typed authorization/inventory unit vakası `exit 0` verdi. Son hedefli ve tam backend logları, birebir eşleşen dört test kaynak dosyasının SHA-256 değerlerini kaydeder.

```text
Existing B2.6 installation close waited on the exact shared asset advisory key and committed after release.
Real AuditEvents InventoryRead (17): runtime ACL 42501, existing C1 guard 23514 with validated actor and record writer.
spike_commit_eligibility_fk rejected with 23503. Buffered before rejection: True. Published: false.
Total tests: 30
     Passed: 30
server stopped
RUNNER_EXIT_CODE=0
```

Tam backend geçidi 584 unit, 991 integration ve 9 coverage gate regresyonu çalıştırdı. Unit ve integration TRX toplamı 1.575 başarılı, 0 başarısız, 0 atlanan. Yeni spike ve Production host testlerinin 30'u da tam integration koşusunda geçti. Birleşik satır coverage **%99,71** (`10.826/10.857`, eşik `%81`). Domain `%99,37`, Application `%99,45`, Infrastructure `%99,78`, API `%97,94`. Release build, `dotnet format --verify-no-changes --no-restore`, `git diff --check` ve rapordaki yerel fixture linkleri geçti.

```text
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   584, Skipped:     0, Total:   584
Passed!  - Failed:     0, Passed:   991, Skipped:     0, Total:   991
Backend 99,71% (10826/10857), minimum 81%
Coverage gate passed.
BACKEND_GATE_EXIT_CODE=0
server stopped
BACKEND_CLUSTER_SHUTDOWN_EXIT_CODE=0
```

Ham backend kaydı `artifacts/c1d-backend-fbb63bed2f054bc1850a3bc98fb4db4e/backend.log`. TRX ve birleşik coverage özeti `artifacts/test-runs/c8f6c22d-24cc-4d39-a441-5d8e55fb882a/` altında. Standalone format çıktısı `artifacts/c1d-format.log`, 16 statik operation sayısını denetleyen policy testi çıktısı `artifacts/c1d-static-policy.log`. Yerel tam frontend kalite koşusu bu doğrulama kapsamına alınmadı. GitHub Backend/Frontend CI, Draft PR'ın HEAD kontrollerinde izlenir.

Gerçek kind-17 başarı/rollback akışı, birleşik Aşama D, full source/revocation zinciri, gerçek A2-to-signer entegrasyonu ve aynı-şema HTTP yayın testi çalıştırılmadı. Mevcut guard gerçek kind 17'yi reddediyor ve gerekli production sözleşmeleri ayrı onay bekliyor. Sentetik test başarısı bu kabullerin yerine geçmez.

## Ayrı onay gerektiren uygulama adımları

1. Measured lock-only DDL için gerçek tablo ve principal envanteri onaylanmalı. Onaylı migration sütun, trigger ve sütun ACL'sini tek şema geçişinde kurmalı. Rollback'te önce callable yüzey kapatılmalı, yeni çağrılar boşaltılmalı ve EXECUTE/UPDATE geri alınmalı. Ardından yalnız bağımlılıkları temizlenmiş spike'tan türeyen nesneler kaldırılabilir. Lock seviyesi, rollout sırasında writer trafiği ve monitoring operatör önkoşuludur.
2. InventoryRead için typed storage, guard, rol/ACL ve mevcut mutation regresyonları ayrı onaya sunulmalı. Rollback yeni append capability'yi kapatır. Committed audit verisinin saklama/erişim politikası iş ve operasyon onayına bağlıdır.
3. Trusted A2 adapter/signer, challenge işletimi ve B.2/B.3 transaction participant tasarımı. Sonra gerçek ilişkiler ve complete source-chain kanıtı ile aynı şemada C1 read UOW, revoke, audit/commit ve HTTP kabulü.
4. Gerçek ilişki kaynağı, doğrulayıcı, proof saklama ve production aktivasyonu kullanıcı kararıdır. ÇMU geçmişi ve association audit'i pozitif proof üretmez. B1 trusted process ve minimum DB capability koşullarını sağlayamazsa B3'ün ayrı process/login sınırı değerlendirilir. [Güvenlik karar sicili](SECURITY_DECISION_REGISTER.md)
