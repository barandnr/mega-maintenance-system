# B2.3.1 — Güvenli konum geçmişi ve revizyon altyapısı

17 Kasım 2026, PR #18 görevi. Kullanıcı Seçenek A'yı, üç tabloyu, DB'de zorunlu atomik yakalamayı, ayrı rol hazırlığını, gerçek PostgreSQL testlerini ve Draft PR teslimini onayladı. Gerçek konum yönetimi, C1 yetki ataması, frontend, cihaz/servis modeli ve production deployment kapsam dışıdır.

## Model ve değişmez sınırlar

Locations'ın beş alanı ve Domain davranışı değişmedi. Organizations/Terminals ve mevcut Identity modeli korunur. Eski migration dosyaları değiştirilmedi. Yeni migration `20261117053448_AddLocationHistory` ve onun SQL partial dosyası ileri eklemedir. Maintenance history yine `maintenance.__EFMigrationsHistory`, Identity history `public.__EFMigrationsHistory`'dir. Startup migration/seed çalıştırmaz.

Üç yeni tablo:

| Tablo | Alanlar / anahtar |
| --- | --- |
| TerminalLocationHistoryHeads | TerminalId uuid PK/Terminal FK; LastTreeVersion bigint ≥ 0; RecordingGenerationId boş olmayan uuid |
| LocationChangeSets | (TerminalId, TreeVersion) PK; RecordingGenerationId uuid; DatabaseTransactionId xid8; FirstRecordedAtUtc timestamptz; OriginKind smallint (1 baseline, 2 DML) |
| LocationRevisions | (TerminalId, LocationId, RevisionNumber) PK; PreviousRevisionNumber bigint?; TreeVersion/CaptureOrdinal bigint; DisplayName text; ParentId uuid?; RecordedAtUtc timestamptz; ChangeKind smallint; ActorUserId uuid?; EffectiveAtUtc timestamptz? |

```mermaid
erDiagram
    Terminals ||--o{ Locations : contains
    Locations o|--o{ Locations : parent
    Terminals ||--o| TerminalLocationHistoryHeads : tracks
    TerminalLocationHistoryHeads ||--o{ LocationChangeSets : orders
    LocationChangeSets ||--o{ LocationRevisions : groups
    Locations ||--o{ LocationRevisions : versions
    LocationRevisions o|--o| LocationRevisions : previous
```

ChangeSet unique anahtarı `(TerminalId, RecordingGenerationId, DatabaseTransactionId)`'dir. Location/parent FK'ları `(TerminalId, Id)`'yi hedefler; bütün FK'lar RESTRICT, nullable parent/önceki revizyon MATCH SIMPLE'dır. Revizyon sırası ilk satırda 1/önceki NULL, sonra önceki+1 olur. Kind: 1 baseline gözlemi, 2 INSERT, 3 rename, 4 reparent, 5 ikisi. İlk revizyon yalnız 1/2, sonraki revizyonlar yalnız 3/4/5 olabilir.

Ad CHECK'i B2.1/B2.3'teki aynı 25 .NET Unicode whitespace karakterini kullanır; trim/normalizasyon, uzunluk sınırı veya ad unique kuralı eklenmedi. ActorUserId ve EffectiveAtUtc için IS NULL CHECK vardır. Gerekçe zorunluluğu veya gerçek olay zamanı uydurulmadı; bu alanların gelecekte açılması ayrı onay ve migration gerektirir.

PK'ya ek olarak terminal/konum/sürüm/revizyon indeksi geçmiş kesitini; terminal/sürüm/capture/konum indeksi grup okumalarını destekler. FK indeksleri de EF tarafından oluşturulur. Geçmiş entity'lerinin public constructor/mutator'ı yoktur. EF after-save Throw yapılandırması ve DB koruması birlikte kullanılır; EF nesnesinin salt okunurluğu DB yetkisinin yerine geçmez.

## Zorunlu yakalama

Mevcut dört B2.3 SECURITY INVOKER fonksiyonu ve beş trigger değiştirilmedi. Yeni `locations_zz_history_insert` ve `locations_zz_history_update` AFTER STATEMENT trigger'ları ad sırasıyla mevcut acyclic trigger'larından sonra çalışır. INSERT NEW, UPDATE OLD+NEW transition table kullanır; yasak UPDATE OF sütun listesi yoktur.

UPDATE, değişmez Id/TerminalId üzerinden eski/yeni satırları eşleştirir; yalnız ad veya parent DISTINCT ise kayıt ekler. Son geçmiş durumu OLD ile uyuşmuyorsa hata verir. Eski değerler PreviousRevisionNumber bağlantısından, yeni değerler tam durum revizyonundan okunur. Sıfır satır/no-op sahte revizyon veya grup oluşturmaz. INSERT/UPDATE upsert'inde iki trigger'ın kendi satır kümeleri bir kez yakalanır.

Geçmiş yazımı aynı transaction'dadır. History constraint/trigger hatası Location yazımını da geri alır. Döngü/immutable/isolation hataları ve rollback başarılı geçmiş bırakmaz. Başarısızlığı yutup geçmişsiz commit eden yol yoktur. History capture Locations'ı tekrar UPDATE etmez.

LocationChangeSets/LocationRevisions UPDATE/DELETE/TRUNCATE, owner'ın normal DML'sinde de append-only trigger ile reddedilir. Head silme/truncate reddedilir; normal head UPDATE yalnız LastTreeVersion'ın bir artışına izin verir, kimlik/nesil değişmez. DDL sahibi bu guard'ları değiştirebilir; dış/kriptografik denetim garantisi ileri sürülmez.

## DB rol modeli ve işletim sırası

| Aktör | Gerekli sınır |
| --- | --- |
| Rol hazırlayan işletim yöneticisi | Önceden ayrıca yetkilendirilmiş role administrator; EF/runtime değildir |
| Migration uygulayıcısı | Maintenance schema/tablo/history DDL, LOCK ve REFERENCES yetkileri; function owner role SET üyeliği; SUPERUSER/CREATEROLE gerekmez |
| mega_location_history_writer | NOLOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOINHERIT, NOREPLICATION, NOBYPASSRLS; başka role üyelik yok |
| Runtime | DDL/schema ownership, history DML, head UPDATE, owner role membership/SET, trigger değiştirme ve capture/helper EXECUTE yok |

İşletim önkoşulu `ops/postgresql/prepare-location-history-role.sql` dosyasıdır. EF bu script'i çalıştırmaz ve cluster rolü yaratmaz. Script rol yoksa oluşturur; mevcut uygunsuz rolü sessizce düzeltmez. Migration rolü psql identifier değişkeniyle açık seçilir:

```text
psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -f ops/postgresql/prepare-location-history-role.sql
```

Sıra: ayrı yetkili işletim incelemesi → rol önkoşulu → migration hesabıyla incelenmiş Maintenance migration → sahiplik/ACL doğrulaması. Bu görevde production için bu sıra çalıştırılmadı.

Migration, writer rolünün niteliklerini, başka role üyelik taşımadığını, beklenmeyen schema CREATE/Location DML ayrıcalığı olmadığını ve migration hesabının SET ROLE hakkını kontrol eder. Eksik/uygunsuz durumda 42501 ile kapanır. Writer normal runtime bağlantısı değildir.

Yalnız iki capture fonksiyonu SECURITY DEFINER'dır. İç group helper SECURITY INVOKER olarak capture'ın writer kimliğiyle çalışır. Capture/helper writer'a aittir; writer yalnız Locations/history SELECT, history INSERT ve head LastTreeVersion kolon UPDATE yetkisini alır. Locations yazma, history UPDATE/DELETE veya schema ownership verilmez.

Fonksiyon sahipliği devri PostgreSQL'de yeni sahibin schema CREATE yetkisini gerektirdiğinden bu hak migration transaction'ında geçici verilir, ALTER FUNCTION OWNER TO sonrası geri alınır. Migration hesabının SET ROLE üyeliği vardır; mevcut migration açık SET ROLE yapmadan sahipliği devreder. Gelecekte writer-owned fonksiyon değişikliği için yetkili migrator'ın rol geçişi ayrıca yönetilmelidir. Runtime bu üyeliği alamaz.

Fonksiyonlar sabit `search_path=pg_catalog,pg_temp`, şemayla nitelenmiş fiziksel nesneler ve doğrulanmış TG_RELID/TG_OP/TG_LEVEL kullanır. PUBLIC EXECUTE kaldırılır; parametreli group helper runtime'a açık değildir. Yeni tablo/fonksiyonlardaki beklenmeyen default privilege grant'leri postflight ACL kontrolünde 42501 üretir ve bütün migration geri alınır; runtime'a geniş yetki vererek geçilmez.

Runtime'a production Location DML grant'i eklenmedi. Testlerde yalnız açıkça sentetik DB içinde verilen Location DML ile, uygulama atlandığında bile capture'ın zorunlu olduğu kanıtlanır. Bu grant iş yetkisi veya gerçek konum düzenleme akışı değildir.

## Transaction ve zaman semantiği

SERIALIZABLE zorunluluğu korunur. Capture terminal head'ini oluşturur/bulur ve FOR UPDATE kilitler. Aynı terminal/nesil/üst transaction kimliği için grup varsa tekrar kullanır; yoksa transactional sayaç bir artırılır ve yeni grup eklenir. Aynı transaction'ın sonraki revizyonları aynı TreeVersion'a bağlanır. CaptureOrdinal bir trigger yakalama kümesinin grup içi sırasıdır; SQL statement veya fiziksel olay kimliği değildir.

Commit edilmiş aynı terminal yazmaları head kilidi sayesinde sıralanır. Global commit sırası yoktur. Aynı konum bir transaction'da iki kez değişirse iki revizyon korunur; dış okuyucunun kesiti bu grubun son durumudur. Başarı commit'ten önce yayımlanamaz.

DatabaseTransactionId = pg_current_xact_id(), .NET/Npgsql eşlemesi ulong/xid8'dir. Parametreli NpgsqlDbType.Xid8 yazımı, doğrudan okuma ve EF round-trip gerçek 10.0.3 testleriyle sınanır. XID kimlik, aktör veya commit sırası değildir.

CreatedAtUtc mevcut Location oluşturma bilgisidir. RecordedAtUtc DB clock_timestamp kaydı, ChangeSet FirstRecordedAtUtc grubun ilk kaydıdır. Baseline'ın gözlem zamanı statement_timestamp ile ortak alınır. Hiçbiri gerçek olay veya kesin commit zamanı diye sunulmaz. Sequence/wall clock yerine TreeVersion kullanılır.

40001'de bütün transaction ve karar taze snapshot ile yeniden değerlendirilmelidir. 40P01 deadlock da aynı bütünlükle yeniden başlatılmalıdır. Bütün 23505 veya 23514 hataları otomatik retry edilmez. Geçerli farklı terminal yazmaları dahi SSI false positive alabilir; bu global sayaç bulunduğu anlamına gelmez. Genel retry servisi veya gerçek düzenleme kullanım senaryosu eklenmedi.

## Baseline, migration ve geri dönüş

Yeni migration preflight sonrası Locations ve Terminals üzerinde SHARE ROW EXCLUSIVE kilidi alır; normal yazmaları bekletir. Üç tablo, mevcut terminaller için TreeVersion=1 grup/head, mevcut Locations için RevisionNumber=1 baseline gözlemi ve capture trigger'ları aynı transaction'da kurulur.

Ad/parent/kimlik/CreatedAtUtc ve Identity verileri değişmez. Migration öncesi eski ad, parent, aktör veya EffectiveAt uydurulmaz. Boş mevcut terminalin baseline kesiti boştur. Sonradan oluşturulan terminalin ilk Location INSERT'i head/sürüm 1 ve Create revizyonu üretir; sahte baseline üretmez. Eksik eski geçmiş sessizce onarılmaz.

Migration öncesi snapshot açmış bir writer, yeni baseline'ı göremiyorsa güvenli biçimde reddedilebilir (testte 23514 baseline missing). Bu normal işletim hatasını körlemesine retry etme kuralı değildir; migration sınırında eski transaction kapatılıp güncel durumdan yeniden başlanır. Gerçek kilit yarışı migration ve writer'ın aynı anda beklediğini doğrular; sonunda eski gözlem ve yeni değişiklik eksiksiz korunur.

Maliyet mevcut Location sayısı kadar gözlem satırı, indeks/WAL ve yazma beklemesidir. Üretim hacminde süre veya SLA ölçülmedi. Down veri kaybettirecek DROP yerine NotSupportedException verir; geri alma ayrı onaylı veri koruma planı gerektirir.

RecordingGenerationId normal yazmada değişmez. Mantıksal restore sonrası eski XID alanıyla çakışma riski için yeni yazmadan önce kontrollü nesil yenileme gerekir. Gerçek restore/rotasyon prosedürü bu PR'de uygulanmadı veya test edilmedi; tam restore güvenliği iddia edilmez. Normal guard'ı atlamanın DBA/DDL işlemi gerektirdiği saklanmaz.

## Geçmiş ağaç ve erişim sınırı

Test sorguları gerçek PostgreSQL recursive CTE'dir: önce tam TerminalId+TreeVersion grubu doğrulanır, her Location'ın o sürüme kadarki son revizyonu seçilir, bütün parent zinciri bu tarihsel kümeden çözülür. Aynı transaction'ın ara revizyonları yerine son revizyon alınır. Yol bileşenleri Id[], RevisionNumber[] ve DisplayName[] olarak korunur. Her recursive bağlantıda TerminalId kullanılır; CYCLE ve eksik ata sayım kontrolü vardır.

İzleme başlamadan önceki/nonexistent kesit bilinmiyor olarak ayrılır. Kesitte henüz oluşturulmamış konum yoktur. Eksik tarihsel ata güncel Locations ile tamamlanmaz; sorgu hata verir. Terminalin kendi adının geçmişi yoktur. Bu sorgular için yeni API/repository framework'ü eklenmedi.

A1/A2/B1.1 production kodu, default/fallback, BusinessAccess, EmptyOperationCatalog ve UnavailableAuthorizationEvidenceReader değişmedi. Yedi endpoint ve gerçek iş erişiminin kapalılığı regresyon grubunda korunur. ActorUserId; istemci, SET LOCAL app.user_id, current_user/session_user veya sahte sistem hesabından doldurulmaz. C1 sonrasında güvenilir oturum, kaynak yetkisi ve DB'ye aktör iletim modeli ayrıca onaylanmalıdır.

Konum reparent işlemi cihaz taşıması değildir. Sonraki öneri ayrı onaylı cihaz kimliği/yerleşim tasarımıdır; gelecekte iş kaydı LocationId ve kullanılan ağaç sürümüne bağlanabilir. Cihaz hareketi, geçmiş düzeltme, retention, MEGA saha prosedürleri ve gerekçe politikası seçilmedi. DD-01–DD-07 kabul geçmişi korunur; sağlayıcı/kuruluş ilişkileri ertelenmiş kalır.

## Gerçek test ortamı ve kanıtlar

Yerel testler mevcut geliştirme kümesinden ayrı, bu görev için initdb ile oluşturulmuş iki sentetik PostgreSQL 18.7 kümesinde yapıldı. Son temiz bootstrap kümesi loopback 15434 üzerinde `mega_history_b231_tests` veritabanını kullandı. Hiçbir mevcut cluster rolü değiştirilmedi veya rol/DB silinmedi.

CI'da yalnız job'a ait PostgreSQL 18.7 servisi aynı rol ayrımını hazırlar. Test yöneticisi `mega_history_test_admin`, migration hesabı `mega_tests` (NOSUPERUSER/NOCREATEROLE), runtime `mega_history_runtime` ve ayrı NOLOGIN writer kullanılır. Test migration hesabının CREATEDB hakkı yalnız bağımsız sentetik migration-sırası DB'leri içindir; production migration için CREATEDB gereksinimi değildir.

Test fixture'ı açık opt-in gerektirir:

```text
MEGA_TEST_POSTGRES_CONNECTION=<loopback; *_tests; Username=mega_tests>
MEGA_TEST_HISTORY_ADMIN_CONNECTION=<aynı host/port/DB; Username=mega_history_test_admin>
MEGA_TEST_HISTORY_ISOLATED_CLUSTER=location-history-synthetic-only
```

Bunlar yalnız yeni/izole sentetik küme içindir. Fixture ortam/host/DB/ana sürümü ve ayrı rol niteliklerini doğrular; dışarıdaki operator script'ini gerçekten çalıştırır. EF rol oluşturmaz. Gerçek PostgreSQL readiness testi de aynı collection'a alınarak temiz CI'da rol hazırlaması tamamlanmadan bağlantı açma yarışı önlenir. Önceden mevcut PostgresFact skip koşulu değiştirilmedi; son çalışmalarda skip yoktur.

Temiz ilk bootstrap, writer rolü henüz yokken gerçek migration preflight'ının 42501 reddini doğruladı. Başarılı çalışmanın TRX çıktısı:

```text
Isolated bootstrap: missing history owner rejected with 42501.
```

Mevcut SDK 10.0.404, .NET/EF Core 10.0.15, Npgsql/EF sağlayıcısı 10.0.3 korunur; yeni paket veya lock değişikliği yoktur. Son tam yerel kabul komutu:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

Gerçek terminal çıktısından:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   140, Skipped:     0, Total:   140, Duration: 2 s - MegaMaintenance.UnitTests.dll (net10.0)
Passed!  - Failed:     0, Passed:   307, Skipped:     0, Total:   307, Duration: 47 s - MegaMaintenance.IntegrationTests.dll (net10.0)
Domain 100,00% (46/46)
Application 100,00% (70/70)
Infrastructure 99,64% (2482/2491)
Api 97,84% (227/232)
Backend 99,51% (2825/2839), minimum 81%
Coverage gate passed.
```

Önceki 137 unit/245 integration üzerine 3 unit ve 62 integration örneği eklendi. Mevcut testler kaldırılmadı. B2.1/B2.3 migration kapsamı testleri kendi migration kimliklerine sabitlendi; güncel tablo/history toplamı genişletildi. Locations'a yeni FK referansı geldiği için TRUNCATE guard testinde referans veren history tablosu da aynı komuta alındı; FK'nin guard'dan önce verdiği 0A000 güvenlik hatasını yoksayarak geçilmedi, 42501 guard beklentisi korundu.

Son konsol kaydı `artifacts/b231-backend-final.log`, TRX/Cobertura `artifacts/test-runs/751322ac-0308-4b80-bde9-65f11acff91b/` altındadır. İlk temiz bootstrap kanıtı `artifacts/test-runs/505cc70b-cdff-41b9-b1bd-ef473b319cde/` içindedir. .NET coverage yüzdesi PL/pgSQL branch coverage değildir; SQL garantileri gerçek negatif/yariş testleriyle ayrıca sınanır.

Kontrollü gerçek yarış çıktıları:

```text
Concurrent old snapshots: committed/commit, 40001/statement
Natural deadlock: committed/commit, 40P01/statement
Writer overlapping baseline: 23514
Injected COMMIT failure: 40001
```

İlk temiz küme TRX'inde DifferentTerminalsHaveIndependentVersionsAndCanFinishAfterSsiReevaluation testi ayrıca doğal SSI commit hatası gösterdi:

```text
Concurrent old snapshots: committed/commit, 40001/commit
```

Doğal SSI/deadlock yarışları ile ayrı DB'deki deferred trigger COMMIT hata enjeksiyonu birbirinden ayrıdır. Başarısız işlemlerde head/grup/revizyon kalmadığı, yeni snapshot'ta güncel değere göre karar verilerek geçerli sonuca ulaşılması, aynı transaction'da iki terminal, ilk head yarışı ve savepoint geri dönüşü test edildi.

Diğer testler: baseline/veri koruma, Unicode, önceki revizyon FK/CHECK, bulk UPDATE/upsert, no-op, history write failure, döngü ret/rollback, commit öncesi dış okuyucu, eski ad/parent ve beş seviyeli tarihsel recursive yol, sonradan oluşturulan konumun dışlanması, eksik ata için güncel tabloya fallback yapılmaması. Eksik ata testi yalnız ayrı sentetik DB'de ayrıcalıklı INSERT ile bozuk geçmiş simüle eder; runtime bunu yapamaz.

Rol testleri gerçek migration/runtime/writer ayrımını, doğrudan history DML/head değişimi/SET ROLE/DDL/trigger kapatma/helper EXECUTE reddini, TEMP/search_path ve sahte actor GUC'sini doğrular. pg_catalog fonksiyon sahipliği, ACL, VOLATILE/search_path ve INSERT/UPDATE trigger sırası da okunup doğrulanır. Uygunsuz default table/function ACL'leri gerçek EF migration'ını durdurup bütün yeni şemayı geri alır.

Frontend dizininde aşağıdaki komutların hepsi exit 0 verdi:

```powershell
npm.cmd run typecheck
npm.cmd run lint
npm.cmd run build
npm.cmd run test:coverage
npm.cmd run test:e2e
```

```text
Tests  32 passed (32)
Lines        : 97.7% ( 85/87 )
14 passed (25.3s)
```

Loglar `artifacts/b231-frontend-*.log` içindedir; native NO_COLOR/FORCE_COLOR uyarıları gizlenmedi ve test hatası değildir. `git diff --check` exit 0, çıktı boş. Forward delta SQL `artifacts/b231-history-forward.sql` olarak EF CLI 10.0.15 ile üretildi/incelendi: üç tablo, indeks/FK/CHECK, beş yeni fonksiyon, altı yeni trigger, sınırlı grant/ownership ve baseline; CREATE ROLE, eski kolon ALTER veya DROP içermez.

İlk geliştirme derlemelerinde generated migration analyzer ve test sözdizimi hataları düzeltildi. Derleme tamamlanmadan başlatılan iki erken --no-build denemesi eski binary nedeniyle rol hazırlama/eski model beklentisi hataları verdi; doğrulama sayılmadı. İki TRUNCATE testinde FK preflight'ının guard'ı maskelemesi ve EF'nin migration history kilidinin rol preflight'ını maskelemesi hedef kurulumuyla düzeltildi. Default ACL ret testlerinde ilk 55000 kodu Npgsql tarafından geçici hata olarak sarıldığı için kalıcı yetki hatası uygun 42501 ile ifade edildi; ret/rollback beklentileri gevşetilmedi.

Son tam kontrollerde başarısız veya atlanan test yoktur. Production migration/deployment, gerçek restore/nesil rotasyonu, üretim yük ölçümü ve gerçek kullanıcı rename/reparent akışları çalıştırılmadı; onaylanan kapsamda değildir. CI sonuçları Draft PR açıklamasında son commit SHA'sı ve gerçek run bağlantılarıyla ayrıca kaydedilir. Artifacts Git dışında tutulur.

## Resmi teknik dayanaklar

- [PostgreSQL 18 CREATE TRIGGER](https://www.postgresql.org/docs/18/sql-createtrigger.html)
- [Trigger transaction ve upsert davranışı](https://www.postgresql.org/docs/18/trigger-definition.html)
- [SECURITY DEFINER güvenliği](https://www.postgresql.org/docs/18/sql-createfunction.html)
- [Function ownership devri](https://www.postgresql.org/docs/18/sql-alterfunction.html)
- [Rol SET/INHERIT grant'leri](https://www.postgresql.org/docs/18/sql-grant.html)
- [Kilitler ve savepoint](https://www.postgresql.org/docs/18/explicit-locking.html)
- [Serialization retry](https://www.postgresql.org/docs/18/mvcc-serialization-failure-handling.html)
- [EF Core transaction yönetimi](https://learn.microsoft.com/en-us/ef/core/saving/transactions)
- [Npgsql EF 10.0.3 xid8 eşlemesi](https://github.com/npgsql/efcore.pg/blob/v10.0.3/src/EFCore.PG/Storage/Internal/NpgsqlTypeMappingSource.cs)
