# B2.6 — Fiziksel cihaz kurulum ve yerleşim geçmişi

17 Kasım 2026. Kullanıcının açık uygulama onayıyla Seçenek B, `PhysicalAsset + Location + FunctionalPosition + AssetInstallation`, uygulanır. Başlangıç main ve origin/main SHA’sı `aa775793cd4370839187cdfce77dbe79823a0808`, merge edilmiş PR #20’dir. Çalışma branch’i `feature/asset-installation-history-b2-6` olarak temiz main’den açıldı.

## Fiziksel kurulum ve mühendislik bağlamı

AssetInstallation bir fiziksel cihazın kaydedilmiş kurulum dönemidir. Açık kayıt henüz kapatılmamış ilişkiyi gösterir. Sahadaki fiziksel mevcudiyet ayrıca kanıt gerektirir. PhysicalAsset UUID’si söküm, taşıma ve cihaz değiştirme boyunca korunur. Cihaz değiştirmede iki cihazın UUID’leri ve geçmişleri ayrı kalır.

Location zorunlu fiziksel konumdur. FunctionalPosition opsiyonel seçilmiş mühendislik bağlamıdır. Aynı Location ve aynı Position birden çok cihaz tarafından kullanılabilir. Position kapasitesi, cihazın bütün işlevleri veya servis olayı için ek kural oluşturulmadı. Location rename/reparent ve Position tag revizyonu mevcut Installation üzerinde hareket üretmez.

## Alanlar ve veritabanı anahtarları

| Alan | Saklama ve anlam |
| --- | --- |
| Id | uuid PK, boş UUID CHECK ile reddedilir, kontrollü açmada DB üretir |
| AssetId | uuid NOT NULL, PhysicalAssets FK |
| TerminalId / LocationId | uuid NOT NULL, Locations(TerminalId,Id) composite FK |
| FunctionalPositionId / PositionRevisionNumber | uuid? / bigint?, birlikte NULL veya birlikte dolu ve pozitif revision CHECK |
| Position referansı | FunctionalPositionRevisions(TerminalId,PositionId,RevisionNumber) composite FK |
| OpenedTreeVersion | bigint NOT NULL, LocationChangeSets(TerminalId,TreeVersion) composite FK |
| InstallationNumber | bigint NOT NULL, pozitif CHECK ve (AssetId,InstallationNumber) unique |
| OpenedRecordedAtUtc | timestamptz NOT NULL, INSERT trigger’ında DB clock_timestamp |
| ClosedRecordedAtUtc | timestamptz?, yalnız bir defa DB tarafından kapanışa geçiş |
| InstalledEffectiveAtUtc / RemovedEffectiveAtUtc | timestamptz?, ilk sürümde NULL-only CHECK |

Bütün FK silme davranışları RESTRICT’tir. Tek açık kayıt indeksi yalnız `AssetId` içerir ve `ClosedRecordedAtUtc IS NULL` filtresi kullanır. Bu kural terminaller arasında da geçerlidir. Location veya Position üzerinde cihaz kapasitesi unique indeksi yoktur. Domain nesnesi kontrollü DB sonuçlarından EF ile okunur. Public constructor/mutation factory sunulmaz ve EF bütün alanlarda after-save Throw uygular.

## Kayıt zamanları ve bilinmeyen saha zamanı

Açılış ve kapanış zamanları DB kayıt eylemlerini gösterir. Gerçek kurulum/söküm zamanı ve kesin commit saati için ayrıca kanıt gerekir. İki effective zaman alanı NULL kalır. Bilinmeyen geçmiş için tarih üretilmez.

PostgreSQL’in mikrosaniye hassasiyeti .NET UTC DateTime ile korunur. Recording time CHECK’i infinity değerlerini reddeder. Kapanış açılıştan önceyse veya yeni açılış önceki kapanıştan önceyse işlem 23514 üretir. Saat gerilemesi clamp edilmez. Testlerde host saati değiştirilmeden, ayrı sentetik DB’ye DDL yetkili hata enjeksiyonuyla gelecekte kaydedilmiş satır konularak iki ret yolu sınanır.

## Ön uygulama kanıtları

Tam B2.6 migration yazılmadan önce `InstallationProtocolProofTests` çalıştırıldı. Testler yalnız önceki beş Maintenance migration’ını uygular ve ayrı `installation_proof` şemasında küçük protokol fonksiyonları kurar. Position marker’ı gerçek FunctionalPositionRevisions BEFORE INSERT trigger’ından üretilir. Kanıt kurulum yolu READ COMMITTED zorunluluğu, header FOR SHARE ve kilit sonrasında ayrı VOLATILE revizyon sorgusu kullanır.

```powershell
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release --filter FullyQualifiedName~InstallationProtocolProofTests --logger 'trx;LogFileName=b26-proof.trx' --results-directory artifacts/b26-proof
```

Gerçek sonuç aşağıdadır.

```text
Passed!  - Failed:     0, Passed:    15, Skipped:     0, Total:    15, Duration: 22 s
```

Kanıt A READ COMMITTED kurulumunu kabul eder. SERIALIZABLE/REPEATABLE READ kurulumunu 25000 ile reddeder. Gerçek Location INSERT’i SERIALIZABLE altında başarılıdır, READ COMMITTED altında 25000 üretir. Location→Installation ve Installation→Location, savepoint dahil, reddedilir. İlk sorgu sonrasında isolation değiştirme girişimi 25001 üretir.

Kanıt B ayrı Npgsql bağlantıları ve transaction’larla iki kilit sırasını çalıştırır. `pg_stat_activity.wait_event_type='Lock'` gerçekten gözlenir. Installation önceyse revision 1 seçilir ve metadata yazıcısı bekler. Metadata yazıcısı önceyse Installation bekler, metadata commit’inden sonra revision 2 okunur. Wall-clock sırasına göre revizyon seçilmez.

Kanıt C gerçek trigger marker’ıyla iki sırayı, session unlock, GUC, başka backend marker’ı, bigint/two-int namespace ayrımı ve savepoint rollback davranışını sınar. Marker kaldırma girişimleri yetkili başarı üretmez. Aynı deneylerin kritik yolları teslim edilen üretim fonksiyonları üzerinde ayrıca sınanır.

Ön kanıt TRX’i `artifacts/b26-proof/b26-proof.trx`, konsol kaydı `artifacts/b26-proof.log` altındadır. Artifact’ler Git dışındadır. Kanıt fonksiyonları B2.6 migration’ına dahil edilmez.

## Isolation ve transaction protokolü

Installation INSERT/UPDATE statement guard’ı READ COMMITTED gerektirir. Kapatma komutu da aynı şartı başta kontrol eder. Mevcut Location SERIALIZABLE protokolü ve bütün history fonksiyonları aynen korunur. PostgreSQL sorgu sonrasında isolation değişimini engeller. Savepoint, geri alınmış işlemin etkisini temizleyebilir. İki tür başarılı yazmayı aynı transaction içinde bırakacak geçiş sağlamaz.

Aynı Position için metadata revision ve Installation açma/kapatma tek transaction’da yasaktır. Farklı Position’lar bu yasaktan bağımsızdır. Bütün transaction hata sonrasında yeniden değerlendirilir. Çağıran savepoint kullanıyorsa geri aldığı bütün iş etkilerini ve marker’ları birlikte geri alır. Genel otomatik retry servisi eklenmedi.

## Advisory marker mekanizması

İki-int shared transaction advisory lock kullanılır. Metadata namespace’i 1602601, Installation namespace’i 1602602, ikinci anahtar `hashtext(Position UUID text)` olur. Her işlem önce karşı namespace’te kendi backend’inin marker’ını arar, sonra kendi marker’ını alır.

`pg_locks` sorgusu locktype, backend PID, database OID, classid, objid, objsubid=2, granted ve ShareLock/ExclusiveLock koşullarını birlikte doğrular. Bigint advisory namespace’i objsubid=1 olduğu için ayrıdır. Shared marker’lar farklı transaction’ların birbirini gereksiz yere bloklamasını önler. Başka backend’in marker’ı aynı-transaction ret kararı üretmez.

Marker yalnız ret kanıtıdır. İzin veya kullanıcı kimliği üretmez. Sahte session lock ve gerçek hash çakışması güvenli ret oluşturabilir. Testler iki farklı sentetik UUID’nin hashtext çakışmasını PostgreSQL üzerinde doğrular ve Installation’ın 25000 ile reddedildiğini kontrol eder. Bu çakışma erişim izni sağlayamaz. Aynı anahtarın önceden session shared/exclusive olarak alınması ve gerçek yazmadan sonra unlock edilmesi de iki yönde sınanır.

`pg_advisory_unlock`, shared unlock ve unlock_all session lock’larını hedefler. Transaction lock’ları sürer. Savepoint’ten sonra alınan marker, ilgili başarılı iş etkisiyle birlikte rollback edilir. Daha önceki marker korunur. GUC değerleri hiçbir yetki kararında kullanılmaz. PostgreSQL davranışının teknik dayanakları resmi kilit ve fonksiyon volatility belgeleridir. [PostgreSQL 18 kilitler](https://www.postgresql.org/docs/18/explicit-locking.html), [VOLATILE snapshot davranışı](https://www.postgresql.org/docs/18/xfunc-volatility.html).

## Güvenilir Location kesiti

Açma trigger’ı gerçek PhysicalAsset ve Terminal/Location çiftini doğrular. TerminalLocationHistoryHeads satırını FOR SHARE kilitler ve commit edilmiş LastTreeVersion’ı seçer. Mevcut Location yazıcısının FOR UPDATE/head artışı bu kilitle çatışır. Kilit beklemesinden sonra seçilen sürüm ve LocationChangeSet gerçek tablodan doğrulanır.

Hedef Location’dan başlayarak bütün atalar aynı terminal ve seçilmiş TreeVersion sınırındaki son LocationRevision üzerinden çözülür. Eksik hedef, eksik ata veya döngü 23514 üretir. Güncel Locations verisinden tarihsel zincir tamamlama yolu yoktur. Location history group fonksiyonu çağrılmaz ve kesit seçimi yeni TreeVersion üretmez.

Client TreeVersion yalnız opsiyonel eşitlik önkoşuludur. Eski veya olmayan sürüm isteği reddedilir. Gerçek Location INSERT/UPDATE ile iki bağlantılı head yarışları ve beş atalı tarihsel yol testi vardır.

## Güvenilir Position kesiti

Position sağlanmışsa gerçek terminal ilişkisi doğrulanır ve header FOR SHARE kilitlenir. B2.5’in değiştirilmemiş revision yazıcısı FOR UPDATE kullanır. Bekleme sonrasında ayrı VOLATILE sorgu en büyük RevisionNumber’ı okur. Eski client revizyonu yalnız önkoşul olarak değerlendirilir ve uyuşmazlık reddedilir.

Kurulum tam composite FK ile bu revizyona bağlanır. Sonraki ad/tag revizyonları eski satırı değiştiremez. Boş Position için iki referans alanı NULL kalır. Metadata ve Installation’ın transaction içindeki sırasını ters çevirmek marker yasağını aşamaz.

## Kontrollü komut sözleşmeleri

| Fonksiyon | Parametreler ve sonuç |
| --- | --- |
| asset_installation_open | asset, terminal, location; opsiyonel position, expected_tree, expected_revision. Yeni AssetInstallation composite satırını döndürür |
| asset_installation_close | asset ve beklenen installation kimliği. Açık satırı kapatır ve sonucu döndürür |
| asset_installation_move | asset, beklenen installation, yeni location; opsiyonel position ve iki kesit önkoşulu. Aynı terminalde eskiyi kapatıp yeniyi açar |
| asset_installation_replace | eski asset, beklenen installation, yeni asset. Eski Location ve opsiyonel Position bağlamında yeni cihaz kurulumunu açar |

Fonksiyonlar dört dar SECURITY DEFINER komuttur ve ayrı NOLOGIN writer’a aittir. Başarısız alt adım hatayı dışarı taşır. Statement atomikliği ve transaction rollback yarım kapanış/açılış bırakmaz. COMMIT öncesi başarı yayımlanamaz.

## Açma ve sıra üretimi

Açma, Asset UUID’sinin `hashtextextended(...,16026)` bigint advisory anahtarını transaction ömrü boyunca kilitler. UUID kimliğinin doğrulanması ve kayıtların değişmezliği birlikte kullanılır. Çakışan hash yalnız gereksiz seri çalışmaya yol açabilir. Son InstallationNumber kilitten sonra okunur ve bir artırılır. Salt MAX()+1 yarışına güvenilmez. Pozitif CHECK, sıra unique indeksi ve tek açık kayıt partial indeksi ek savunmadır. Overflow güvenli hata üretir.

İlk kurulum herhangi bir mevcut terminalde olabilir. Önceki kurulumun terminali farklıysa 23514 üretilir. Bu kural terminal transferini kapalı tutar. Ticari sahiplik veya güncel kayıt sorumluluğu bu geçmişten türetilmez.

## Kapatma, taşıma ve değiştirme

Kapatma aynı Asset transaction kilidini alır. AssetId, beklenen InstallationId ve açık durum tek UPDATE koşuluyla doğrulanır. İkinci kapatma veya eski InstallationId ile yeni kurulumu kapatma 23514 üretir. INVOKER row guard bütün açılış/effective alanlarının değişmezliğini karşılaştırır, kapanışı DB saatinden üretir ve yalnız açık→kapalı geçişine izin verir.

Taşıma tek fonksiyon çağrısında eskiyi kapatır ve aynı terminalde yeniyi açar. Yeni konum geçersizse eski kapanış da geri alınır. Cihaz değiştirme iki ayrı UUID’yi LEAST/GREATEST UUID sırasıyla kilitler ve eski kurulumun bağlamında yeni cihazı kurar. Yeni cihaz zaten kuruluysa iki adım da geri alınır. Servis müdahalesi, iş emri veya fiziksel olay kimliği oluşturulmaz.

## Kilit sırası ve deadlock

Normal açma sırası Asset advisory lock → history head SHARE → opsiyonel Position marker/header SHARE şeklindedir. Kapatma Asset advisory lock → Installation UPDATE → opsiyonel Position marker kullanır. Replacement iki Asset’i önce deterministik UUID sırasıyla kilitler. Marker lock’ları shared’dır.

Çağıranın bir transaction içinde bağımsız çoklu Asset komutlarını ters sırada yürütmesi deadlock üretebilir. Gerçek iki bağlantılı test 40P01 kurbanı ve tek başarılı transaction gözler. Kurbanın ilk kurulumu dahil bütün etkileri rollback olur. Mevcut SERIALIZABLE Location ve B2.5 concurrency regresyonları kendi gerçek 40001/40P01 sonuçlarını ayrıca korur. Testte gözlenmemiş SQLSTATE için başarı kanıtı ileri sürülmez.

## Rol hazırlığı ve ACL

`ops/postgresql/prepare-asset-installation-role.sql` açık operator önkoşuludur. EF cluster rolü oluşturmaz. Rol NOLOGIN, NOSUPERUSER, NOCREATEDB, NOCREATEROLE, NOINHERIT, NOREPLICATION ve NOBYPASSRLS olmalıdır. Başka role üyelik taşıyamaz. Migration preflight yalnız açık migration principal’ının SET üyeliğini kabul eder, beklenmeyen diğer üyelikleri ve grant seçeneklerini reddeder. Schema CREATE/ownership veya mevcut Maintenance tablolarına DML yetkisi varsa işlem kapanır.

Writer yalnız yeni tabloda SELECT/INSERT ve ClosedRecordedAtUtc kolonunda UPDATE alır. Eski tablolarda DML, REFERENCES veya history head UPDATE almaz. Mevcut history writer’ın ACL’si ve fonksiyonları genişletilmez. Fonksiyon sahiplik devri için geçici schema CREATE verilir ve aynı migration içinde geri alınır.

Sahiplik devri eski owner ACL’sini yeniden yazdığı için migration principal’ına dört komutun EXECUTE grant’i devirden sonra, açık SET LOCAL ROLE ile writer olarak verilir. Buradaki dinamik identifier yalnız gerçek current_user’dan alınır ve format %I ile quote edilir. Çağrılabilir komutlar ve trigger’lar dinamik SQL veya client identifier kabul etmez.

PUBLIC EXECUTE bütün yeni fonksiyonlardan kaldırılır. Tabloya beklenmeyen PUBLIC/named-role default grant’i veya fonksiyonlara beklenmeyen named-role grant’i postflight’ta 42501 üretir. Yeni tablo, dokuz fonksiyon, dört trigger ve migration history kaydı birlikte rollback olur. Runtime’a yeni SELECT/DML/EXECUTE veya writer SET ROLE üyeliği verilmez.

## SECURITY DEFINER ve INVOKER güven sınırı

Tablo ve bütün guard fonksiyonları DDL hesabına aittir. Statement guard SECURITY INVOKER çalışır ve etkili current_user’ın writer olmasını zorunlu tutar. INSERT tarihsel kesit trigger’ı DDL hesabının SECURITY DEFINER haklarıyla yalnız sabit tablolardan okur ve satır kilidi alır. Mandatory statement guard bu trigger’dan önce çalışır. Trigger fiziksel TG_RELID, işlem, ROW bağlamı ve pg_trigger_depth=1 koşullarını doğrular. Haricen çağrılabilir genel history yardımcısı bulunmaz.

Kapatma row guard’ı ve Position transaction guard’ı INVOKER’dır. Bütün fonksiyonlar VOLATILE, sabit `search_path=pg_catalog,pg_temp` ve şemayla nitelenmiş nesneler kullanır. Temp tablo/search_path saldırıları ve gerçek ayrı runtime hesabıyla DML/DDL/SET ROLE/EXECUTE retleri test edilir.

DDL sahibi ve DBA trigger/ACL/fonksiyonları değiştirebilir. Yetkili migrator SET ROLE writer yapabilir. Bu güvenilir rol altında ham INSERT/ClosedRecordedAtUtc UPDATE de aynı bütünlük guard’larından geçer. Normal DDL sahibi kimliğiyle ad hoc INSERT/UPDATE, zero-row dahil, reddedilir. Bu model güvenilir DBA’ya karşı kriptografik denetim iddiası taşımaz.

## Migration ve mevcut verilerin korunması

`20261117124406_AddAssetInstallationHistory` yalnız AssetInstallations, onaylı anahtar/indeks/CHECK’ler, dokuz yeni fonksiyon, üç Installation trigger’ı ve bir Position revision transaction trigger’ı ekler. Eski kolonlar ve beş eski Maintenance migration dosyası korunur. Backfill/seed yoktur. Down veri kaybettiren DROP yerine NotSupportedException üretir. Ayrı onaylı veri koruma planı gerekir.

Yeni FK’ların PostgreSQL tarafından referans verilen dört tabloda oluşturduğu toplam sekiz internal action trigger’ı ayrıca sayılır. Eklenen tek Position user trigger’ı adıyla doğrulanır. Eski dokuz tablonun verileri, kolonları, ACL’leri, constraint/indeksleri, önceki trigger’ları ve eski fonksiyon tanımları migration öncesi/sonrası birebir karşılaştırılır. Identity şeması ve history ayrımı korunur. MigrateAsync ve idempotent script ikişer kez çalıştırılır.

B2.5 migration testleri kendi beşinci migration hedefine sabitlendi. Eski mutation testlerinin TRUNCATE listelerine yeni FK referans tablosu eklendi. Böylece PostgreSQL FK preflight’ı asıl 42501 guard assertion’ını maskelemez. Assertion gevşetilmedi. Yeni geçici test DB’lerinde pooling kapatıldı, çünkü ayrı bağlantı dizesi başına tutulan idle havuzlar PostgreSQL bağlantı limitini tüketiyordu.

## Kabul matrisi

| Görev senaryoları | Otomatik kanıt grubu |
| --- | --- |
| 1–10 kimlik, terminal ve nullable Position | AssetInstallationTests, SecurityTests composite FK/CHECK deneyleri |
| 11–24 açık kayıt, kapanış, hareket, tag/yol ve kimlik koruma | AssetInstallationTests, TransactionTests, HistoryTests, mevcut PhysicalAsset regresyonları |
| 25–36 gerçek concurrency, stale ID, deadlock ve rollback | AssetInstallationRaceTests, TransactionTests, mevcut LocationRace/HistoryRace ve PositionRace testleri |
| 37–49 server-selected kesit, bozuk zincir, snapshot, isolation ve marker | InstallationProtocolProofTests, AssetInstallationHistoryTests/RaceTests/TransactionTests |
| 50–57 runtime/ACL/rol ve güven sınırı | AssetInstallationSecurityTests, MigrationTests ve gerçek ayrı roller |
| 58–65 eski migration/veri/Identity/API/zero-row ve idempotency | AssetInstallationMigrationTests, MaintenanceCoreTests ve bütün eski regresyon suite’i |

Negative testler uygulamanın kullanacağı PostgreSQL 18 üzerinde çalışır. Bazı testler ayrı sentetik DB’de açık DDL hata enjeksiyonuyla CHECK/FK/row guard’ı bağımsız sınar. Gerçek DBA bu işlemleri yapabildiği için güven sınırı belgelenir. Bu yetkiler runtime’a açılmaz.

## Ortam, ölçümler ve geliştirme düzeltmeleri

.NET SDK 10.0.404, runtime/EF Core 10.0.15, Npgsql ve EF sağlayıcısı 10.0.3 korunur. Yeni paket veya lock dosyası değişikliği yoktur. Yerel PostgreSQL 18.7, bu görev için oluşturulan loopback 15437 ve temiz son doğrulama 15438 cluster’larında çalışır. Her veritabanı yalnız sentetik veri içerir ve `_tests` son eki taşır. Mevcut uygulama/production cluster’ları kullanılmaz.

İlk bağımsız toplu kurulum koşusunun gerçek sonucu aşağıdadır. Sonradan eklenen ilave ret deneyleri nihai backend koşusunda ayrıca çalıştırılır.

```text
Passed!  - Failed:     0, Passed:    93, Skipped:     0, Total:    93, Duration: 3 m 54 s
```

Frontend typecheck, lint, build, test:coverage ve test:e2e komutlarının her biri exit 0 verdi. Vitest 32/32 geçti.

```text
Lines        : 97.7% ( 85/87 )
14 passed (26.3s)
```

İlk ön kanıt denemesinde PowerShell execution policy ortam dosyasını yüklemedi ve fixture bağlantı eksikliğiyle 15 test başarısız oldu. Süreç kapsamlı Bypass ile ortam yüklemesi düzeltildi. İlk SQL deneyinde reserved `position` parametre adı 42601 verdi ve `p_position` olarak düzeltildi. Üretilen migration’daki IDE0161/CA1861 analyzer hataları dosya kapsamlı namespace ve static kolon dizileriyle giderildi.

İlk komut grant’inin function owner devriyle yeniden yazılması ve NOINHERIT owner’ın grant için açık rol geçişi gerektirmesi iki erken 42501 koşusuyla görüldü. Grant sırası/rol geçişi kaynakta düzeltildi ve yeni DB’lerde doğrulandı. Bir koşuda 46 test geçti, üç test idle pool kaynaklı 53300 aldı. Test DB pooling düzeltmesi sonrasında 93/93 geçti. Döngü hata enjeksiyonunun ilk hali mevcut self-parent CHECK’e takıldı. Gerçek iki düğümlü tarihsel döngüyle düzeltildi ve guard reddi doğrulandı. Hiçbir güvenlik şartı veya assertion azaltılmadı.

## Tam kalite süreci ve gerçek sonuçlar

İlk temiz tam koşu 319 unit ve 720 integration testiyle geçti. İlave altı saldırı/eksik revizyon deneyi sonrasında tam süreç yeniden çalıştırıldı. Gerçek ikinci tam koşu aşağıdadır.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   319, Skipped:     0, Total:   319, Duration: 5 s
Passed!  - Failed:     0, Passed:   726, Skipped:     0, Total:   726, Duration: 9 m 17 s
Domain 100,00% (130/130)
Application 100,00% (70/70)
Infrastructure 99,78% (4145/4154)
Api 97,84% (227/232)
Backend 99,69% (4572/4586), minimum 81%
Coverage gate passed.
```

Bu koşu locked restore, Release build, format, dokuz coverage gate regresyonu ve güvenilir HTTPS Chromium testlerini içerir. Önceki 602 integration testine 124 yeni örnek eklendi. Unit sayısı 319’dur. .NET line coverage, PL/pgSQL branch coverage ölçümü değildir. SQL iddiaları gerçek PostgreSQL davranış testleriyle doğrulanır.

Tam koşudan sonra iki testin hazırlığı güçlendirildi. Stale istemci deneyi gerçek ve FK-geçerli eski TreeVersion/Position revision değerlerini kullanır. Rol deneyi B2.6 öncesi ayrı DB’de önce doğru rol durumunun preflight’ı geçtiğini doğrular, sonra tek rol bozukluğu ekler. Böylece başka bir ret koşulu asıl kontrolü maskeleyemez. İlgili dokuz örnek yeni derlemeyle yeniden çalıştırıldı.

```powershell
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release --filter 'FullyQualifiedName~UnsafeOrMissingRoleIsRejectedBeforeAnyBusinessObjects|FullyQualifiedName~StaleClientCutAndRevisionPreconditionsFail' --logger 'trx;LogFileName=b26-final-probes.trx' --results-directory artifacts/b26-final-probes
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
```

```text
Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 12 s
```

Hedefli koşu kaydı `artifacts/b26-final-probes.log` ve `artifacts/b26-final-probes/b26-final-probes.trx` altındadır. Format kontrolü exit 0 verdi. Son yerel koşularda başarısız veya atlanan test yoktur. Production migration/deployment ve üretim yük ölçümü kapsam gereği çalıştırılmadı.

Konsol `artifacts/b26-backend-final.log`, TRX ve Cobertura `artifacts/test-runs/36a7e915-36a9-4ad8-89d3-5d951042e0ec/` altındadır. İlk temiz bootstrap kanıtı önceki tam koşunun `6893a93f-a98d-4a25-884e-fb112119415c/integration/integration.trx` kaydındadır.

```text
Isolated bootstrap: missing history owner rejected with 42501.
Isolated bootstrap: missing installation writer rejected with 42501.
```

Gerçek iki bağlantılı yarış ve commit çıktılarından örnekler aşağıdadır.

```text
Actual reverse asset lock race: 40P01 / committed
Parallel close/open: actual asset lock wait, committed / committed, numbers 1,2.
Parallel replacement: deterministic UUID lock order, committed / 23514.
Production position race installationFirst=False: actual wait, revision 2.
Actual Location UPDATE / Installation race: waited for head, TreeVersion=2.
Actual Location INSERT / Installation race: waited for head, TreeVersion=2.
Actual deferred constraint COMMIT failure: 23514; close and reopen both rolled back.
Serializable actual competing append: committed / 40001
```

Frontend dizinindeki tam komut listesi aşağıdadır. Her komut exit 0 verdi. Konsollar `artifacts/b26-frontend-*.log` altındadır.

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
14 passed (26.3s)
```

`git diff --check` exit 0 verdi. EF CLI 10.0.15 ile üretilen delta incelendi.

```powershell
.\artifacts\tools\dotnet-ef.exe migrations script 20261117084707_AddFunctionalPositionRevisions 20261117124406_AddAssetInstallationHistory --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --no-build --configuration Release --output artifacts/b26-installation-forward.sql
```

Git blob hash karşılaştırması eski beş Maintenance migration’ının toplam 13 migration/designer/SQL partial dosyasında aynı içeriği doğruladı. AGENTS.md, Identity, API, Application, frontend ve workflow dosyalarında diff yoktur.

## Değişen dosyalar

```text
docs/ARCHITECTURE.md
docs/AUTH_IMPLEMENTATION_PLAN.md
src/MegaMaintenance.Infrastructure/Persistence/MaintenanceContext.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/MaintenanceContextModelSnapshot.cs
tests/MegaMaintenance.IntegrationTests/FunctionalPositionMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/FunctionalPositionSecurityTests.cs
tests/MegaMaintenance.IntegrationTests/HistoryTestEnvironment.cs
tests/MegaMaintenance.IntegrationTests/HistoryTestSupport.cs
tests/MegaMaintenance.IntegrationTests/LocationHistorySecurityTests.cs
tests/MegaMaintenance.IntegrationTests/LocationIntegrityTests.cs
tests/MegaMaintenance.IntegrationTests/MaintenanceCoreTests.cs
tests/MegaMaintenance.IntegrationTests/PhysicalAssetSecurityTests.cs
tests/MegaMaintenance.IntegrationTests/PositionTestSupport.cs
docs/ASSET_INSTALLATION_HISTORY_B2_6.md
ops/postgresql/prepare-asset-installation-role.sql
src/MegaMaintenance.Domain/Assets/AssetInstallation.cs
src/MegaMaintenance.Infrastructure/Persistence/AssetInstallationConfiguration.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261117124406_AddAssetInstallationHistory.Designer.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/20261117124406_AddAssetInstallationHistory.cs
src/MegaMaintenance.Infrastructure/Persistence/Migrations/AddAssetInstallationHistory.Sql.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationHistoryTests.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationMigrationTests.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationRaceTests.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationSecurityTests.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationTests.cs
tests/MegaMaintenance.IntegrationTests/AssetInstallationTransactionTests.cs
tests/MegaMaintenance.IntegrationTests/InstallationProtocolProofTests.cs
tests/MegaMaintenance.IntegrationTests/InstallationTestSupport.cs
```

## Bilinen sınırlar ve sonraki aşama

Gerçek aktör/servis olayı, saha effective zaman politikası, tarihsel düzeltme, terminal transferi, kayıt sorumluluğu, müşteri/personel kaynak kapsamı ve production işletim yükü ayrıca onay gerektirir. Son terminal üzerinden güncel sorumluluk veya tarihsel servis erişimi türetilmez. Runtime/gerçek kullanıcı erişimi C1 tamamlanana kadar varsayılan rettir. Bu aşamadaki kurulum fonksiyonları yalnız teknik altyapıdır. API veya frontend kurulum ekranı eklenmedi.

Uzun veya ters sıralı çoklu transaction’larda deadlock, kaynak tükenmesi ve marker hash çakışması kaynaklı güvenli ret mümkündür. Caller hata sonrasında bütün iş kararını güncel committed durumla yeniden değerlendirmelidir. Production migration/deployment ve üretim yük testi bu teslimin kapsamı dışındadır. Sonraki önerilen aşama kayıt sorumluluğu ve C1 kaynak yetkilendirmesinin ayrı onaylı tasarımıdır.
