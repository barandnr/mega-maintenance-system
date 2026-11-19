# C1-A — Authority storage ve statik politika temeli

19 Kasım 2026. Branch `feature/authorization-authority-foundation-c1-a`;
başlangıç `main = origin/main = ad629aa768dc164b2594b988ed8d09ee1e2e819f`.
PR #23 GitHub üzerinden merged olarak doğrulandı. Bu çalışma C1-B/C/D/E veya
production deployment değildir. Yerel kalite kapıları geçti; aynı commit'in uzak CI
sonuçları teslim Draft PR'ında ayrıca kaydedilir.

## Onaylanan kaynak anlamı

`OrganizationTerminalAssociation.SourceEvidenceReference`, yalnız aynı association'a
bağlı `AssociationChange` audit olayının UUID'sidir. DB tarafından üretilir. Doğru typed
hedef, olay türü, A2 actor, correlation ve aynı transaction FK/deferred guard ile
doğrulanır. Association ve oluşturma audit'i birlikte commit edilir; eksik veya yanlış
audit rollback üretir. İstemcinin seçtiği bir referans kaynak güveni üretmez.

**Bu referans gerçek kuruluş–terminal iş ilişkisinin doğrulandığını göstermez.**
Yalnız kaydın hangi doğrulanmış actor tarafından oluşturulduğunu gösterir. Gerçek
ilişkinin sözleşme/belge kaynağı, yetkili kişi ve onay prosedürü bilinmiyor. Bunlar
varsayılmadı. Gelecekte ayrı typed business-evidence modeli gerekebilir. C1-B/C'de
gerçek ilişki doğrulaması ve tam authority path olmadan pozitif BusinessAccess açılamaz.

Harici referans, belge kabulü, backdating, geleceğe başlangıç planlama ve doğrulanmış
geçmiş ilişki kabulü kapalıdır. İlk association yalnız mevcut DB gözlem anında başlar.
Kaynak anlamı ve dar audit genişletmesi kullanıcı tarafından ayrı ayrı onaylandı.

## Dört tablo

| Tablo | Anahtar ve sınır |
| --- | --- |
| OrganizationTerminalAssociations | UUID Id; gerçek Organization/Terminal FK; ValidFromUtc, ValidUntilUtc?, RecordedAtUtc, UUID SourceEvidenceReference. Binding ve ilk başlangıç değişmez; yalnız bugünkü kapanış, yeniden giriş yeni Id |
| AccountOrganizationMemberships | AccountId PK ve public.AspNetUsers FK; Organization FK; RecordedAtUtc, RevokedAtUtc?. Yalnız Customer; yaşam boyu tek kuruluş, revoke geçmiş satırı silmez |
| AccountTerminalGrants | Tasarım §17'deki tüm alanlar; typed AccountKind/RoleCode/ScopeKind/AccessMode/SourceKind, account/terminal/organization/association ve authority-source FK'ları |
| AccountPermissionGrants | Tasarım §17'deki tüm alanlar; tek parent, operation/selector/MayDelegate/assignment, ayrı source ve delegation-authority FK'ları, audit bağı |

Bütün ilişkiler RESTRICT'tir. Boş UUID, terminal wildcard'ı, yanlış hesap sınıfı/rol ve
scope kombinasyonları reddedilir. AccountKind gerçek Identity satırından doğrulanır;
raw Identity AccountKind değiştirme guard'ı mevcut EF değişmezliğini DB'de de korur.

SingleRecord selector için gerçek ResourceKind + UUID gerekir. Beş generated nullable
sütun (`SelectorTerminalId`, `SelectorLocationId`, `SelectorPositionId`, `SelectorAssetId`,
`SelectorInstallationId`) gerçek hedef tablolara FK kurar. Bunlar istemci girdisi değildir.
Scope guard gerçek terminali ayrıca karşılaştırır. Current asset için açık Installation
gerekir; son terminal fallback'i yoktur. Asset kontrolü B2.6 ile aynı
`hashtextextended(asset_id,16026)` shared advisory lock anahtarını kullanır.

## Zaman, tekillik ve concurrency

Dönemler UTC timestamptz ve `[başlangıç,bitiş)` semantiğindedir. NULL bitiş açık uçtur;
açık bitiş sonlu ve başlangıçtan büyük olmalıdır. Association aynı organization/terminal
çiftinde gerçek GiST exclusion constraint kullanır; farklı kuruluşlar aynı terminali
paylaşabilir. Ayrı connection/transaction yarışları commit ve rollback ile sınanır.

Customer için iptal edilmemiş Current grant account başına partial UNIQUE'tir. Expired
satır revoke edilmeden ikinci current atama açılamaz. Genel live-scope indeksi account,
terminal, scope kind, organization, mode ve association üzerinde NULLS NOT DISTINCT'tir.
Current için ayrıca association'dan bağımsız partial UNIQUE vardır. Historical aynı
association için tek iptal edilmemiş pencereyi korur. Permission tekilliği parent +
operation + selector + resource kind/id üzerinde partial UNIQUE NULLS NOT DISTINCT'tir.

Current history alanları NULL'dır. Historical iki sonlu alan, başlangıç < bitiş <= DB
atama zamanı ve association scope'ta kaydedilmiş dönemin alt kümesini ister. Bu şekil
kontrolü gerçek ilişki doğrulaması veya geçmiş veri kabulü değildir; erişim açmaz.
Binding değişmez; revoke + yeni kimlik gerekir. Üyelik/grant oluşturma hedef account'u
UPDATE kilitler. Authority mutation yalnız READ COMMITTED kabul eder; eski snapshot
ile lock-only karar üretmemek için Repeatable Read/Serializable yazmalar reddedilir.
B2.3'ün SERIALIZABLE business writer'ı ve gelecekteki permission okuması değiştirilmez.

## Statik roller ve operation policy

BusinessRole enum: Customer.TerminalManager (1), Customer.TerminalEmployee (2),
Mega.Admin (3), Mega.TechnicalCoordinator (4), Mega.FieldTechnicalService (5), Mega.ItOt (6).
Yeni Role/Permission/RolePermission tabloları, AspNetRoles seed veya AspNetUserRoles iş
rolü ataması yoktur. Uygunluk tek başına atama veya erişim değildir.

StaticAuthorityPolicy sürüm 1; hesap sınıfı, rol üst sınırı, action, resource kinds,
visibility, mode, projection, target binding, selector ve delegable sınırını taşır.
Current inventory hedefleri yalnız Terminal, Location, FunctionalPosition ve PhysicalAsset'tır.
SQL migration aynı sabit kataloğu taşır. Audit operation numaraları aşağıdaki sıra ile
1–16'dır; gelecekte mevcut numaralar yeniden kullanılmamalıdır.

1. customer.inventory.read
2. customer.inventory.history.read
3. personnel.inventory.read
4. personnel.inventory.history.read
5. customer.employee.permissions.manage
6. personnel.authorization.manage
7. personnel.location.create
8. personnel.location.rename
9. personnel.location.reparent
10. personnel.position.create
11. personnel.position.revise
12. personnel.asset.create-and-install
13. personnel.installation.open
14. personnel.installation.close
15. personnel.installation.move
16. personnel.installation.replace

Location create ve asset create-and-install ParentCreate'tir; diğer envanter hedefleri
SingleRecord çözüm sözleşmesidir. Manage yalnız TerminalAll seçer ve devredilemez.
Customer MegaInternal operation alamaz. İç not/özel iş kaydı modülleri, geniş
personnel.inventory.write, wildcard, delete, transfer, root ve override katalog dışıdır.

## Kaynak zinciri ve kapalı bootstrap

Terminal SourceKind yalnız OperatorBootstrap/AdministrativeAssignment/PersonnelDelegation;
permission AssignmentKind bunlara ek CustomerDelegation kabul eder. AdministrativeAssignment
personel manage kaynağına; Customer/PersonnelDelegation aynı-operation MayDelegate kaynağına
ve ayrıca canlı manage kaynağına bağlanır. İki FK ayrı anlam taşır. Actor issuer ile
eşleşmeli; hedef hesap farklı, scope aynı, selector/history/expiry kaynakların alt kümesi
olmalıdır. Immutable FK kenarları, mevcut canlı source zorunluluğu ve recursive cycle/depth
kontrolü eksik/döngüsel yolu kapatır. Revoke bağlı permission ve terminal grant'lere yayılır.

Admin kendisine veya başka Admin'e yetki üretemez. Coordinator yalnız Field/ItOt alt
rolüne; Manager yalnız aynı scope'taki Employee'ye customer.inventory.read devredebilir.
Employee yönetim kaynağı olamaz. Üyelik revoke ve association kapanışı ilgili current
veri yollarını kapatır. Personelin açık authorization-manage kontrol düzlemi ayrı tutulur;
historical hak otomatik oluşmaz.

**Enum'da OperatorBootstrap bulunması bootstrap operasyonu değildir.** Onaylı operator
kimliği/teslim prosedürü ve gerçek ilişki doğrulaması bulunmadığından bootstrap INSERT
korunan writer'dan bile reddedilir. Root/Admin seed veya otomatik ilk yetki yoktur.
Gerçek pozitif grant/delegasyon lifecycle kabulü yapılmış gibi sunulmaz; ayrıca onaylı
bootstrap ve C1-C/D komut/UOW entegrasyonu gerekir. Kapalı lifecycle dalları production
kabulü değildir; yalnız bu katalog/adaptör değiştirilerek erişim açılamaz.

## Audit atomikliği ve ACL

AuditEvents'e typed association, membership-account, terminal-grant ve permission-grant
hedefleri, sayısal operation kodu ve ayrı source/delegation-authority bağları eklendi.
Eski RelatedGrantId NULL-only ve record responsibility sözleşmesi korunur. Generic JSON
veya string audit payload'ı eklenmez. Binding yalnız typed temel alanlarla karşılaştırılır;
BEFORE trigger generated selector alanlarına dayanmaz. Gerekçe [PostgreSQL 18 generated
column sırasıdır](https://www.postgresql.org/docs/18/ddl-generated-columns.html).

Protected SECURITY DEFINER capture, doğru typed hedef ve aynı transaction A2 actor'ını
zorunlu tutar. C1 audit INSERT yalnız nested capture bağlamında kabul edilir. A2 actor
authentication provenance'ıdır; gerçek ilişki veya yönetim authorization'ı değildir.
Runtime grant yönetim facade'ı/endpoint'i yoktur. Mutation ve zorunlu audit aynı transaction'dadır.
Creation FK'ları ve ters typed audit FK'ları DEFERRABLE INITIALLY DEFERRED ile döngüyü
atomik çözer. Eksik/yanlış audit commit'i reddeder; best-effort başarı yolu bulunmaz.

Mevcut mega_record_audit_writer NOLOGIN rolü authority SELECT/INSERT, kapanış/revoke
sütunlarında UPDATE ve gerekli kaynak okumasıyla genişletildi. Identity AccountKind
SELECT eklendi; mevcut dar ConcurrencyStamp lock yetkisi korunur. Eski kaynaklara yeni
business UPDATE/DELETE/TRUNCATE verilmedi. Runtime'a authority/audit DML, private authority
EXECUTE, writer/migration üyeliği veya schema CREATE verilmedi. SECURITY DEFINER owner
writer'dır; search_path sabit, PUBLIC EXECUTE kapalıdır. Runtime actor facade'ları önceki
iki fonksiyonla sınırlı kalır.

## Migration ve operator önkoşulları

Yeni forward-only migration: `20261119105238_AddAuthorityFoundation`. Eski migration'lar
ve ayrı Identity/Maintenance history'leri korunur. Down geçmişi silmek yerine reddeder.
Identity A2 ve B2.7 membership ayrımı önkoşuldur. Yeni migration aynı B2.7 membership
kontrolünü tekrar uygular. Beklenmeyen writer/evidence ACL'si, rol grafiği veya authority
default ACL'si bütün migration'ı geri alır; uygunsuz ayrıcalık sessiz onarılmaz.

Yetkili operator her hedef DB için `ops/postgresql/prepare-authority-foundation.sql` ile
public.btree_gist hazırlar. Script yeni rol, LOGIN, account veya business yetkisi oluşturmaz.
Eksik extension migration'ı reddettirir. PostgreSQL 18 kullanılır; izole kanıt sürümü 18.7'dir.
Production'a uygulanmadı. SDK 10.0.404, EF/Identity ve EF CLI 10.0.15, Npgsql/provider 10.0.3
korundu; paket veya frontend değişikliği yoktur.

## Test kanıtının sınırı

Salt okunur katalog komutu:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/c1-catalog-proof.ps1
```

Gerçek PG18.7 çıktısından tablo ve üyelik bölümü:

```text
relname                          runtime_table_privilege runtime_column_privilege
AccountOrganizationMemberships   f                       f
AccountPermissionGrants          f                       f
AccountTerminalGrants            f                       f
AuditEvents                      f                       f
OrganizationTerminalAssociations f                       f
RecordResponsibilities           f                       f

parent                    member           admin_option inherit_option set_option
mega_record_audit_runtime mega_app_runtime f            t              f
mega_record_audit_writer  mega_tests       f            f              t
```

Bu alıntıda hizalama ve tablo ayırıcıları sadeleştirildi. Sekiz authority fonksiyonunda
runtime_execute=f, mevcut record_audit_begin_actor/assert_actor fonksiyonlarında t
gözlendi. Beş stored generated selector sütunu ve iki yönlü association/audit FK'larında
RESTRICT/DEFERRABLE INITIALLY DEFERRED doğrulandı. İncelenen sentetik DB'de terminal ve
permission grant sayıları 0/0 idi. Ham çıktı `artifacts/c1-catalog-proof.log` içindedir;
bu katalog gözlemi başarılı grant/delegasyon veya production ortamı testi değildir.

Gerçek izole loopback PG18 testleri association/membership atomikliği, audit fault injection,
gerçek exclusion/account-lock yarışları, API runtime ACL, kapalı bootstrap, migration rollback/
idempotence ve SQL/Domain policy eşleşmesini sınar. Detached temporary LIKE INCLUDING ALL
tabloları gerçek CHECK/partial-index tanımlarını test eder; başarılı source zinciri veya
grant kabulü değildir. SELECT-only EF fixture UUID/enum/UTC precision mapping'ini doğrular;
veritabanına grant eklemez.

Root/Admin içermeyen, yalnız privileged fault injection ile kurulup tamamen rollback edilen
bozuk kaynak grafiği cycle/missing-edge retlerini ve SingleRecord permission/terminal grant
revoke cascade/audit mekaniğini sınar. Bu bir geçerli source ataması veya commit kabulü değildir.
B2.7 testleri açık eski migration sınırında; C1 testleri latest şemada çalışır. Eski audit
okumaları test-only projection ile yeni CLR modeline uyarlanır. Testler silinmez/skip edilmez;
coverage gate daraltılmaz.

## Son tam backend kanıtı

Komut, yalnız izole sentetik bağlantıları yükleyen wrapper üzerinden çalıştırıldı:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/c1-backend.ps1
# Wrapper çağrısı: scripts/Test-Backend.ps1
```

Gerçek terminal çıktısının ilgili bölümü:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   375, Skipped:     0, Total:   375
Passed!  - Failed:     0, Passed:   902, Skipped:     0, Total:   902
Domain 99,27% (273/275)
Application 100,00% (71/71)
Infrastructure 99,85% (9562/9576)
Api 97,94% (238/243)
Backend 99,79% (10144/10165), minimum 81%
Coverage gate passed.
```

Exit 0; integration süresi 25 m 16 s. Locked restore, Release build,
`dotnet format --verify-no-changes --no-restore`, tüm unit/integration testleri ve
değişmeyen coverage kapısı çalıştı. 43 yeni unit ve 32 yeni integration vakası vardır;
hedefli koşular tam toplamın üzerine eklenmez. Ham log `artifacts/c1-backend.log`,
TRX/Cobertura `artifacts/test-runs/325a951d-6f38-40ab-882a-69b85b561dd9` altındadır.
Son koşuda başarısız veya skipped test yoktur. Kanıtlar sentetiktir; sır maskelemesi gerekmedi.

Önceki tam koşuda güncellenmemiş model listesi nedeniyle şu gerçek sonuç alındı:

```text
Failed!  - Failed:     1, Passed:   901, Skipped:     0, Total:   902
```

Tek hata `MaintenanceCoreTests.ExpandedModelPreservesBothCoreEntitiesAndTheOriginalTwoTableMigration`
testinin eski 12 tablo/9 migration beklentisiydi. Beklenti 16/10'a güncellendi; eski iki
tabloluk migration kontrolleri korundu. Hedefli test 1/1 ve ardından yukarıdaki tam koşu geçti.
Başarısız koşu `artifacts/c1-backend-model-expectation-failure.log` ve ayrı TRX'te korunur.

İlk denemelerde ayrıca düzeltilenler:
CHECK parantezi, tamamlanmış commit'e ikinci rollback, TRUNCATE FK ön kontrolü yerine CASCADE
guard testi ve SELECT fixture parametre tırnakları. Test sırasında build Windows dosya kilidine
takıldı; build/test sıraya alındı. Current-scope unique index ve generated-column revoke
düzeltmeleri nedeniyle iki geçici tam koşu sonlandırıldı; bunlar tamamlanmış integration veya
coverage kanıtı olarak kullanılmaz. Önceki başarısız koşunun tanısal coverage sonucu
%99,78'di; yukarıdaki %99,79 son başarılı tam koşuya aittir.

Frontend dosyaları değişmedi; yerel frontend komutları tekrarlanmadı. Frontend CI ve
SonarCloud aynı commit üzerinden Draft PR'da doğrulanır. Gerçek production migration,
gerçek iş ilişkisi doğrulaması, operator bootstrap ve pozitif HTTP grant/delegasyon
lifecycle testleri kapsam gereği çalıştırılmadı; şema/ret/mekanik testleri bunların
kabulü olarak sunulmaz. Sonraki adım Draft PR güvenlik incelemesi ve açık C1-B/C/D/E
bağımlılıklarının ayrı onayla ele alınmasıdır. Merge veya production deployment yapılmaz.

Production EmptyOperationCatalog/UnavailableAuthorizationEvidenceReader DI kayıtları,
OperationAuthorizer, API BusinessAccess ve yedi auth/health endpoint'i değişmedi. Her yeni
operation'ın iki hesap sınıfında kapalı DI üzerinden Deny/UnknownOperation verdiği test edilir.
Gerçek production bağlantısı, müşteri/personel ataması, login/portal, endpoint veya deployment yoktur.

C1-B typed complete-path/sorgu modeli; C1-C ortak connection/UOW, canlı source/revoke kilitleri
ve HTTP eşlemesi; C1-D current/history okuma ve dar yönetim; C1-E kontrollü envanter komutları
ayrı kalır. Gerçek ilişki doğrulama kaynağı ve operator/Admin bootstrap teslimi açık bağımlılıktır.

## Değişen dosyalar

```text
docs/ARCHITECTURE.md
docs/AUTHORIZATION_C1_A_IMPLEMENTATION.md
docs/AUTH_IMPLEMENTATION_PLAN.md
ops/postgresql/prepare-authority-foundation.sql
src/MegaMaintenance.Domain/Authorization/AuthorityRecords.cs
src/MegaMaintenance.Domain/Authorization/AuthorityVocabulary.cs
src/MegaMaintenance.Domain/Authorization/StaticAuthorityPolicy.cs
src/MegaMaintenance.Infrastructure/Persistence/AuthorityConfiguration.cs
src/MegaMaintenance.Infrastructure/Persistence/MaintenanceContext.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261119105238_AddAuthorityFoundation.Designer.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261119105238_AddAuthorityFoundation.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/AddAuthorityFoundation.Sql.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/MaintenanceContextModelSnapshot.cs
src/MegaMaintenance.Infrastructure/Persistence/RecordAuditConfiguration.cs
src/MegaMaintenance.Infrastructure/Persistence/RecordAuditRecords.cs
tests/MegaMaintenance.IntegrationTests/AuthorityAssociationTests.cs
tests/MegaMaintenance.IntegrationTests/AuthorityConstraintTests.cs
tests/MegaMaintenance.IntegrationTests/AuthorityFoundationTests.cs
tests/MegaMaintenance.IntegrationTests/AuthorityGrantBoundaryTests.cs
tests/MegaMaintenance.IntegrationTests/AuthorityReadModelTests.cs
tests/MegaMaintenance.IntegrationTests/AuthoritySecurityTests.cs
tests/MegaMaintenance.IntegrationTests/AuthorityTestSupport.cs
tests/MegaMaintenance.IntegrationTests/MaintenanceCoreTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditRuntimeTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditSecurityTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditTestSupport.cs
tests/MegaMaintenance.UnitTests/StaticAuthorityPolicyTests.cs
```
