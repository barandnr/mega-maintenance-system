# PR #23 — B2.7 PostgreSQL rol ayrımı P1 düzeltmesi

18 Kasım 2026. Branch: `feature/record-responsibility-audit-b2-7`.
İlk uygulama commit'i: `ba14366907a17a784c54f08cd8f9e5eb9eabdee8`.
Bu rapor [ilk B2.7 raporundaki](RECORD_RESPONSIBILITY_AUDIT_B2_7.md) runtime
ayrımı iddiasını düzeltir: önceki HTTP factory migration hesabını kullanıyordu.
Eski secondary-runtime ret testleri gerçek API bağlantısının güvenli olduğunu
kanıtlamıyordu. Bağımsız incelemenin P1 bulgusu geçerlidir.

## Değişiklik ve güven sınırı

Yeni `20261118110508_SeparateRecordAuditRuntime` migration'ı eklenmiştir.
Önceki Identity/Maintenance migration dosyaları, model snapshot, tasarım ve
AGENTS.md değiştirilmemiştir. Yeni tablo, endpoint, frontend, C1 authorization,
grant/membership/association, MFA, Provider/Supplier veya deployment yoktur.

Operator script'i önceden hazırlanmış, farklı migration ve runtime LOGIN
hesaplarını ister. `mega_record_audit_writer` yalnız migration hesabına
INHERIT FALSE / SET TRUE ile verilir. Ayrı `mega_record_audit_runtime`
NOLOGIN/NOSUPERUSER/NOCREATEDB/NOCREATEROLE/NOINHERIT/NOREPLICATION/NOBYPASSRLS
capability rolü runtime hesabına INHERIT TRUE / SET FALSE ile verilir.
Bu capability yalnız iki actor fonksiyonunun EXECUTE ve maintenance şemasının
USAGE hakkını taşır. Runtime hesabından migration veya writer'a doğrudan ya da
dolaylı üyelik yolu kabul edilmez.

Yeni migration capability rolünü ve gerçek üyelerini recursive pg_auth_members
ile inceler. Superuser'ın pg_has_role fonksiyonundaki örtük yetkisi gerçek
üyelik gibi yorumlanmaz. Tehlikeli rol bayrakları, migration/üç writer rolüne
üyelik, schema CREATE, evidence tablo/kolon ayrıcalıkları ve private capture
fonksiyonlarına EXECUTE migration'ı 42501 ile reddettirir. Kötü ACL sessizce
temizlenmez. Down güvenlik ayrımını geri açmaz.

Uygulama bağlantısının ayarı `ConnectionStrings:PostgreSql` runtime hesabıdır;
API migration çalıştırmaz. Testte `mega_tests` yalnız açık `bootstrap: true`
factory/storage fixture ve migration/fault injection için kullanılır.
AuthApiFactory'nin normal yolu, HTTPS Kestrel/Chromium dahil, `mega_app_runtime`
hesabını kullanır. ApiBrowser migration kullanıcı adıyla kurulmayı reddeder.
Readiness HTTP testi de runtime bağlantısını kullanır. Bozuk/eksik bağlantı
testleri kendi sentetik başarısız bağlantılarını korur.

## Gerçek rol erişim matrisi

Aşağıdaki migration/API isimleri sentetik test ortamındaki hesaplardır.
Operator script'i gerçek hedefte bu iki hesabın adını parametre alır; parola
veya LOGIN hesabı üretmez. Hiçbir production ortamına uygulanmamıştır.

| DB rolü | begin_actor / assert_actor | Private capture/complete fonksiyonları | AuditEvents / RecordResponsibilities | SET ROLE writer |
| --- | --- | --- | --- | --- |
| mega_app_runtime (gerçek API LOGIN) | EXECUTE, runtime capability üzerinden | EXECUTE yok | SELECT/INSERT/UPDATE/DELETE/TRUNCATE yok; kolon ayrıcalığı yok | Ret 42501; MEMBER ve SET false |
| mega_record_audit_runtime (NOLOGIN) | EXECUTE | EXECUTE yok | Ayrıcalık yok | Üyelik/yol yok |
| mega_tests (migration/bootstrap LOGIN) | Önceki migration'ın verdiği EXECUTE korunur | Trusted owner/migration işlemleri | Tablo sahibi SELECT; normal INSERT/UPDATE/DELETE/TRUNCATE guard ile ret; DDL yapabilir | İzinli, INHERIT FALSE / SET TRUE |
| mega_record_audit_writer (NOLOGIN) | SECURITY DEFINER owner | Owner/EXECUTE | SELECT/INSERT; UPDATE/DELETE/TRUNCATE guard ile ret | Uygulama bu role geçemez |
| mega_history_runtime (eski saldırı test hesabı) | EXECUTE yok | EXECUTE yok | Ayrıcalık yok | Ret |
| PUBLIC | EXECUTE yok | EXECUTE yok | Ayrıcalık yok | Üyelik yok |

Migration/DBA güvenilir yönetim sınırıdır: DDL yapabilen veya writer'a geçebilen
operatörü append-only trigger ile sınırlama iddiası yoktur. EventKind=1 guard'ının
privileged writer'a güvenmesi bu sınırda kalır. P1 düzeltmesi, gerçek API
bağlantısından bu role geçiş ve doğrudan proof INSERT yolunu kaldırır.
Gerçek API kullanıcısı valid A2 account/session çiftiyle yalnız facade üzerinden
transaction proof oluşturabilir. Body/role/header/GUC actor kaynağı değildir.

A2'nin mevcut login/validate/logout davranışı için test runtime hesabında
AspNetUsers/UserSessions SELECT/INSERT/UPDATE ve yalnız gerekli Identity
rol/claim tablolarında SELECT vardır. Role assignment DML, schema CREATE ve
migration history erişimi yoktur. A2 session issuance zaten güvenilir server
sürecindedir; uygulama DB kimliğinin tamamen ele geçirilmesine karşı yeni bir
authentication mimarisi veya nonrepudiation garantisi iddia edilmez.
Yalnız test assembly'deki mevcut sentetik mutation endpoint'i için Terminals
INSERT fixture tarafından açıkça verilir. Production business DML açılmaz.

## Otomatik kabul kanıtı

RecordAuditRuntimeTests gerçek API factory'sinin IdentityStorageContext ve
MaintenanceContext bağlantılarında current_user = session_user =
mega_app_runtime olduğunu doğrular. Migration ve writer üyeliği/SET yolu yoktur.
İki actor fonksiyonunun EXECUTE hakkı vardır. Tam ActorValidated INSERT,
private fonksiyon çağrısı, migration history okuması, iki evidence tablosunda
beş doğrudan işlem ve TRUNCATE CASCADE 42501 ile reddedilir.

Gerçek hesapla yanlış session, gerçek başka hesapla session eşleşmezliği,
olmayan/boş account/session ve GUC-only proof 28000 ile reddedilir; audit sayısı
değişmez. Mevcut gerçek A2 cookie/body-spoof testinin başarılı mutation
callback'i içinde de bağlantı rolü kontrol edilir; actor sorumluluğu gerçek
session hesabına bağlanır. Operator script'i ortak/privileged hesapları,
migration ise dolaylı migration üyeliği dahil unsafe ACL'leri reddeder.
Önceki testler silinmemiş veya skip edilmemiştir; storage stage testleri açık
bootstrap factory kullanır. Test beklenen migration listesine yeni migration
eklenmiştir; eski B2.1–B2.6 sınırı değişmemiştir.

İlk hedefli gerçek API komutu:

```text
dotnet test tests/MegaMaintenance.IntegrationTests --no-build -c Release --filter 'FullyQualifiedName~ActualApiIdentityAndMaintenanceConnections|FullyQualifiedName~RealA2CookieSuppliesActor'
Passed!  - Failed:     0, Passed:     7, Skipped:     0, Total:     7
```

Log/TRX: `artifacts/b27-role-smoke.log`, `artifacts/b27-role-smoke/smoke.trx`.

İlk tam koşudaki hatalar giderildikten sonra hedefli komut:

```text
dotnet test tests/MegaMaintenance.IntegrationTests --no-build -c Release --filter 'FullyQualifiedName~BothMigrationOrdersKeepIndependentHistories|FullyQualifiedName~RealA2DeactivationAndMutation'
Test Run Successful.
Total tests: 4
     Passed: 4
```

TRX: `artifacts/b27-role-fixes/fixes.trx`. İki migration sırası ve iki gerçek
A2 deactivation/mutation sırası yeniden geçti. Bu sonuç tam suite yerine
sayılmaz; son tam koşu ayrıca aşağıda kaydedilir.

Tam backend ve frontend sonuçları bu raporun son doğrulama bölümündedir.

## Legacy CorrelationId incelemesi

İlk B2.7 migration'ının legacy audit INSERT'i
`md5('B27-legacy-observation|' || current_database())::uuid` kullanır.
Bu değer account/session/request kaynaklı değildir; fakat tasarım bölüm
15.2'nin bağımsız **rastgele** ID beklentisini karşılamaz. Aynı DB'nin legacy
gözlemleri aynı deterministik correlation değerini paylaşır. Önceki raporun
genel bağımsız UUID ifadesi legacy için rastgelelik kanıtı sayılmamalıdır.
Runtime actor başlangıcı ise `gen_random_uuid()` kullanır.

Bu düzeltmede eski migration dosyasını değiştirmeme ve append-only geçmişi
koruma sınırları nedeniyle eski correlation değerleri yeniden yazılmadı.
Yeni corrective migration bir önceki migration'ın capture'ından sonra çalışır;
boş DB kurulumu da eski capture kodunu yürütür. Dolayısıyla bu sınırlama fresh
install için de devam eder; düzeltilmiş gibi raporlanmaz. İleride açıkça
onaylanan baseline migration düzenlemesinde legacy capture için
gen_random_uuid kullanılabilir. Veri kaybı, fake actor veya izin açığı üretmez;
tasarım uyumu açısından açık bir inceleme maddesidir. PR Draft kalmalıdır.

## SonarCloud incelemesi ve düzeltmesi

GitHub bot'unun [PR #23 yorumu](https://github.com/barandnr/mega-maintenance-system/pull/23#issuecomment-6972145509)
Quality Gate passed, 1 New issue, 0 Accepted issues, 0 Security Hotspots bildirdi.
SonarCloud anonim issue araması total=0, proje metadata API 404 döndürdü.
Tarayıcı aracı mevcut Windows browser URL'sini doğrulayamadığı için durdu;
UI erişimi zorlanmadı. İlk kullanıcı sorusundan sonra ayrıntı alternatif
kaynakta bulundu; kullanıcıdan artık ek bilgi gerekmiyor.

GitHub check-runs bağlayıcısı Sonar check `134649821238` içinde bir anotasyon
bildirdi. Bağlayıcı annotations endpoint'ini desteklemediği için aynı resmi
GitHub API, yerel Git credential helper üzerinden salt okunur çağrıldı.
Credential yalnız process belleğinde kullanıldı; stdout/log/dosya/Git'e
aktarılmadı ve SonarCloud'a gönderilmedi. Gerçek anotasyon:

```text
path: ops/postgresql/prepare-record-audit-role.sql
start_line: 6
end_line: 6
annotation_level: failure
title: Define a constant instead of duplicating this literal 3 times.
issue: AaHtkoeKWoGSF9I-VWO7
```

[Sonar issue bağlantısı](https://sonarcloud.io/project/issues?id=barandnr_mega-maintenance-system&issues=AaHtkoeKWoGSF9I-VWO7&open=AaHtkoeKWoGSF9I-VWO7&pullRequest=23).
Anotasyon rule kodunu/severity'yi içermediğinden bunlar tahmin edilmedi.
Bu literal duplication bakım bulgusu P1 rol ayrımı açığıyla aynı değildir.

Operator script'inde writer/runtime capability adları, membership kontrolü
ve ret SQLSTATE'i PL/pgSQL CONSTANT olarak tanımlandı. Hazırlık/validasyon
tek pg_temp fonksiyonunda aynı sabitleri kullanır. GRANT/CREATE ROLE
ifadeleri yalnız sabit rol adı ve psql tarafından literal-quote edilmiş
hesap parametreleriyle format('%I',...) kullanır; SQL injection yolu açılmaz.
Runtime/migration üyelik seçenekleri ve güvenlik retleri korunur.
Son sabitli script ile `OperatorScriptRejectsSharedOrPrivileged` ve
`ActualApiIdentityAndMaintenanceConnections` filtresi yeniden çalıştırıldı:

```text
Test Run Successful.
Total tests: 5
     Passed: 5
```

TRX: `artifacts/b27-role-operator/operator.trx`.
 Issue
accepted/false-positive yapılmadı; kaynak düzeltildi. Yeni Sonar analizinin
sonucu PR'da ayrıca doğrulanır.

## İlk koşul hataları ve saklanan kanıtlar

İlk tamamlanan tam suite TRX'i: `d13a9523-0c74-4451-a469-edb7744d74f8`.
Gerçek TRX counters: total=836, executed=836, passed=833, failed=3,
notExecuted=0. Başarı olarak sayılmadı. İki BothMigrationOrders testinde
pending listesinde yeni runtime migration'ı eksikti. Ayrıca bu testin
startup HTTP client'ı bootstrap factory'den ayrı runtime factory'ye alındı.
RealA2DeactivationAndMutation(mutationFirst=true) testinde migration
hesabı başka DB rolünün pg_stat_activity wait ayrıntısını göremediğinden
observer zaman aşımına uğradı. Yalnız gözlem bağlantısı mevcut izole test
admin'ine taşındı; A2 mutation runtime hesabında kaldı. pg_read_all_stats
veya yeni runtime/migration ayrıcalığı verilmedi. İki yarış sırası korunur.


- Üretilen migration'ın namespace biçimi IDE0161 ve HTTP testindeki eksik
  EF extension using'i CS1061 derleme hataları giderildi.
- İlk hedefli komutta PowerShell execution policy env wrapper'ını yükletmedi;
  129 test eksik explicit DB env nedeniyle fail oldu. Kayıt
  `artifacts/b27-role-targeted.log`/TRX altında korunur. Wrapper dosyası normal
  test çalıştırma biçimiyle `powershell.exe -NoProfile -ExecutionPolicy Bypass
  -File ...` üzerinden yeniden çalıştırıldı.
- Üç geliştirme koşusu kod değişikliği nedeniyle testhost durdurularak
  kesildi; başarı olarak sayılmaz. Kanıtları `b27-role-targeted-2` ve
  `b27-role-backend-full` ve Sonar düzeltmesinden önce kesilen
  `b27-role-backend-verified` log/TRX dizinlerinde korunur.
- İzole PostgreSQL bootstrap wrapper'ı pg_ctl exit-code değerlendirmesinde
  hata bildirdi; server log ve pg_isready gerçek 18.7 loopback kümesinin hazır
  olduğunu gösterdi. Sentetik test DB'si o kümede oluşturuldu; production
  bağlantısı kullanılmadı.
- Frontend ilk E2E wrapper'ı native stderr renk uyarısını PowerShell terminating
  error yaptı; test başarısı olarak sayılmadı. Exit-code kontrollü ayrı E2E
  koşusu tamamlandı. Test veya assertion kaldırılmadı.

## Son doğrulama

Son tam backend komutu (yalnız izole PostgreSQL 18.7 test env yüklendikten sonra):

```text
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/b27-role-verified.ps1
# Wrapper: scripts/Test-Backend.ps1
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   332, Skipped:     0, Total:   332
Passed!  - Failed:     0, Passed:   836, Skipped:     0, Total:   836
Domain 100,00% (141/141)
Application 100,00% (71/71)
Infrastructure 99,80% (6628/6641)
Api 97,94% (238/243)
Backend 99,75% (7078/7096), minimum 81%
Coverage gate passed.
```

Process exit 0. Gerçek integration süresi 23 m 24 s. TRX counters:
total=836, executed=836, passed=836, failed=0, notExecuted=0.
Önceki 808 integration testi korunur; 28 rol ayrımı/ACL/saldırı senaryosu
artmıştır. Son tam koşuda başarısız veya atlanan test yoktur. Önceki 3
başarısızlık giderilmiştir; ilk TRX/loglar saklanır.

Tam log: `artifacts/b27-role-backend-complete.log`.
TRX/Cobertura: `artifacts/test-runs/b77b27b4-b412-4163-ba4b-0fe2233e8e3a`.
Coverage satır sayısı yeni generated migration designer'ını da içerir;
DB güvenliği line coverage yüzdesinden değil gerçek SQL saldırı testlerinden
ve ACL çıktısından değerlendirilmelidir.

Frontend typecheck/lint/build/coverage ve E2E yeniden çalıştı:

```text
npm.cmd run typecheck       > tsc --noEmit                 exit 0
npm.cmd run lint            > eslint . --max-warnings 0    exit 0
npm.cmd run build           > tsc --noEmit && vite build   exit 0
npm.cmd run test:coverage
Test Files  2 passed (2)
Tests  32 passed (32)
Lines 97.7% (85/87)
npm.cmd run test:e2e
14 passed (26.0s)
```

Frontend logları `artifacts/b27-role-frontend-*` ve
`artifacts/b27-role-frontend-e2e-final.log` altındadır. Bunlar ignored yerel
kanıtlardır; credential/connection string commit edilmedi.

## Bağımsız psql ACL çıktısı

Aynı sentetik B2.7 DB üzerinde, gerçek API LOGIN hesabıyla salt okunur
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/b27-role-acl-proof.ps1`
komutu exit 0 verdi. Gerçek terminal çıktısı:

```text
   current_user   |   session_user   | writer_member | writer_set | migration_member
------------------+------------------+---------------+------------+------------------
 mega_app_runtime | mega_app_runtime | f             | f          | f
(1 row)

            proname            | execute
-------------------------------+---------
 record_audit_append_guard     | f
 record_audit_assert_actor     | t
 record_audit_begin_actor      | t
 record_audit_capture          | f
 record_audit_require_complete | f
(5 rows)

        relname         | sel | ins | upd | del | trunc
------------------------+-----+-----+-----+-----+-------
 AuditEvents            | f   | f   | f   | f   | f
 RecordResponsibilities | f   | f   | f   | f   | f
(2 rows)
```

## Değişen dosyalar

Bu P1 düzeltmesinin dosya listesi (24 dosya):

```text
docs/DEVELOPMENT.md
docs/RECORD_AUDIT_ROLE_SEPARATION_P1.md
docs/RECORD_RESPONSIBILITY_AUDIT_B2_7.md
ops/postgresql/prepare-record-audit-role.sql
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261118110508_SeparateRecordAuditRuntime.Designer.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261118110508_SeparateRecordAuditRuntime.cs
tests/MegaMaintenance.IntegrationTests/AssetTestSupport.cs
tests/MegaMaintenance.IntegrationTests/AuthenticationApiTests.cs
tests/MegaMaintenance.IntegrationTests/FunctionalPositionMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/HistoryTestEnvironment.cs
tests/MegaMaintenance.IntegrationTests/IdentityStorageTests.cs
tests/MegaMaintenance.IntegrationTests/LocationHistoryMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/LocationHistoryQueryTests.cs
tests/MegaMaintenance.IntegrationTests/LocationTestSupport.cs
tests/MegaMaintenance.IntegrationTests/MaintenanceCoreTests.cs
tests/MegaMaintenance.IntegrationTests/PhysicalAssetMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/PositionTestSupport.cs
tests/MegaMaintenance.IntegrationTests/PostgresConnectionTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditHttpTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditRaceTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditRuntimeTests.cs
tests/MegaMaintenance.IntegrationTests/RecordAuditTestSupport.cs
tests/MegaMaintenance.IntegrationTests/SessionTestSupport.cs
```

## Çalıştırılmayan alanlar ve sonraki adım

C1 business izin/query/association/membership/grant testleri, MFA,
production deployment/migration, production yük/retention/backup testleri
çalıştırılmadı: kullanıcı bunları bu PR kapsamının dışında bıraktı.
SonarCloud issue anotasyonu bulundu ve literal duplication kaynağı düzeltildi;
yeni server analizi ayrıca doğrulanır. İlk legacy correlation
uyumsuzluğu yukarıda açık bırakıldı. PostgreSQL 18.7, .NET SDK 10.0.404,
.NET/EF/Identity 10.0.15, Npgsql 10.0.3 sürümleri korunur; yeni paket yoktur.

Sonraki adım yeni commit'in Draft PR incelemesi ve legacy baseline için ayrı
karar verilmesidir.
Migration hesabının API'de kullanılmaması operator/configuration
önkoşuludur; credential dağıtımı ve dar production A2/işlem facade ACL'leri
bu sentetik test ortamında tamamlanmış production işletimi sayılmaz.
