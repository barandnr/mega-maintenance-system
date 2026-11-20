# C1-B.3 — Yetkili envanter sorguları ve projeksiyon izolasyonu

Başlangıç commit’i `146dee650a6f74ef682878268e91d869371c6b57`. GitHub PR #26’nın merge commit’i, yerel `main` ve `origin/main` aynı SHA’yı gösterdi. Bu çalışma `feature/scoped-authorization-queries-c1-b3` dalındadır.

## Application sözleşmesi

`IInventoryQueries.ReadAsync` sunucu tarafından oluşturulan `InventoryQueryRequest` alır. İstek hesap, session ID, katalog operation, okuma biçimi, allowlist filtreleri, isteğe bağlı hedef terminal ve tarihsel kesit içerir. Dönüş `Success`, `NotFound`, `Denied`, `InvalidRequest` veya `Unavailable` sonucudur. Boş bir yetkili count sonucu sıfırdır. Deny ve Unavailable satır, toplam, distinct değer veya cursor taşımaz. Çağıran iptali exception olarak yayılır.

`OperationAuthorizer`, `IInventoryQueryPlanner` sözleşmesi üzerinden request, operation, policy, projection ve DB gözlem zamanına göre plan oluşturur. Tekil typed kararlarla aynı path değerlendirmesi hesap/kind, rol, membership, association, ilişki kanıtı, terminal grant, aynı grant’e bağlı operation permission, geçerlilik ve source doğrulama durumunu kontrol eder. Bir path bütün kontrollerden geçtiğinde SQL’e terminal ile varsa tam `PhysicalAsset` UUID’si aktarılır. `TerminalAll` o path’in terminaliyle sınırlıdır. `SingleRecord` aynı terminalde yalnız kendi kaydını kapsar.

`IAuthorizationEvidenceReader.ReadInventoryAsync` varsayılan olarak kanıt döndürmez. Pozitif testler gerçek `OperationAuthorizer` ile test process’ine özel sentetik typed evidence kullanır. C1-A `SourceEvidenceReference` ilişki oluşturma audit’idir. Canlı `RelationshipVerificationEvidence` sağlayıcısı, onaylı bootstrap ve PostgreSQL’den gerçek account/session ve canlı, döngüsüz source zincirini toplayan okuyucu açık bağımlılıklardır. Önceki C1-B.2 `Found` sonucu sorgu girdisi değildir. Bu aşamadaki SQL testleri gerçek DB authority path kabulünü kapsamaz.

## PostgreSQL sorgusu

Ortak `ScopedInventorySql.Rows` tanımı `PhysicalAssets` ile uygun `AssetInstallations` satırlarını birleştirir. Aday satırın kurulum terminali ve varsa asset selector’ı parametreli `EXISTS` ile aynı tamamlanmış path’e bağlanır. `EXISTS` birden çok yolun aynı kaydı çoğaltmasını engeller. SharedPhysical satırlarında kuruluş sahipliği üretilmez. Business filtreleri yetkili küme ile kesişir. Detail, list, count, search, distinct, sort ve keyset page bu tanımı paylaşır. Sorgu parçaları sabit enum seçeneklerinden seçilir. Search metni, terminal ve child UUID’leri, as-of, path’ler ve keyset değerleri parametre olarak bağlanır.

Current sorgu yalnız açık kurulumu kullanır. Yetkili terminal installation satırından gelir. Location yolu current `Locations`, Position alanları aynı terminaldeki en son `FunctionalPositionRevision` üzerinden çözülür. Historical sorgu terminal ve gelecekte olmayan `asOfUtc` gerektirir. Installation seçimi `[OpenedRecordedAtUtc, ClosedRecordedAtUtc)` aralığına dayanır. Kurulum açılışındaki Location yolu `OpenedTreeVersion`, Position adı ve tag’i `PositionRevisionNumber` ile sabitlenir. Mevcut PhysicalAssets trigger’ı varlık adını kayıt sonrası değişmez kılar. Yetki değerlendirmesi as-of anını association ve historical grant penceresiyle eşleştirir. Olay zamanı, sonradan kaydedilen kapanış ve sonraki kurulum alanları historical projection’a girmez.

Filtrelenmiş kümede bozuk zorunlu bağ bulunduğunda okuyucu `Unavailable` döner. İzole read-only `REPEATABLE READ` snapshot içinde bütünlük kontrolü ve projection aynı veriyi görür. Aktif EF transaction’a katılma ertelenmiştir. Scope/path bilgisi sonraki isteklerde önbellekten kabul edilmez. Query sonucu yalnız allowlist DTO’larına materialize edilir.

| Görünüm | SQL ve DTO alanları |
| --- | --- |
| Current | Asset ID, PhysicalAsset DisplayName, current Location ID, kökten konuma Location ID/ad yolu, opsiyonel current Position DisplayName ve TagNumber |
| Historical | Installation ID, Asset ID ve DisplayName, açılış Location ID/yolu, opsiyonel açılış Position DisplayName ve TagNumber |

Serial ve varlık durumu, recording timestamp’leri, InstallationNumber, B2.7 actor/correlation, kaynak grant bilgileri, private servis kayıtları ve internal notlar bu projection’ların dışında kalır. Private servis modüllerinin sabit kuruluş, terminal, association ve revision bağları henüz bulunmadığı için yalnız SharedPhysical okuma mevcut. `RecordResponsibilities`, yaratıcı hesap ve terminalin güncel müşterisi sorgu yetkisi için kullanılmaz.

## IDOR, sayfalama ve cursor

Global terminal filtresi yetkili satır kümesiyle kesişir. Yetkisiz veya bulunmayan terminal, yetkili operation yolu bulunan bir hesap için boş liste ve authorized count 0 verir. Hedefli parent isteği gerekli terminal kapsamı ve gerçek terminal satırı doğrulandıktan sonra inventory sorgusuna ulaşır. Yetkisiz ve bulunmayan parent için `NotFound` sonucu aynıdır. Detail için global varlık sorgusu yoktur. Location, Position ve asset filtreleri yalnız yetkili installation bağlamında eşleşir.

Count filtrelenmiş yetkili satırları sayar. Distinct, allowlist projeksiyon alanlarında filtreye uyan tüm yetkili benzersiz değerleri döndürür. Keyset page boyutu 1–100 aralığındadır ve yalnız satır sayfalarını sınırlar. DisplayName sıralaması sabit `C` collation ve UUID tie-breaker kullanır. AssetId de iki yönde sıralanabilir. Sorgu cursor üretmek için en fazla bir ilave yetkili satır alır. İç cursor account, session, operation, filter hash, as-of, sort ve static policy sürümüne bağlıdır. Her sayfa planı yeniden üretir. HTTP token, Data Protection ve transaction içinde canlı revoke kontrolü ileride ayrı iş olarak uygulanır.

## Production sınırı ve C1-C

`ClosedAuthorizationRegistration`, route’lar, migration’lar ve ACL’ler bu görevde değişmedi. `IInventoryQueries`, `IInventoryQueryPlanner` ve PostgreSQL query adapter’ı Production DI’de kayıtlı değildir. Production host testi static katalogdaki 16 operation’ı ve kapalı kanıt sağlayıcısını denetler. PostgreSQL runtime ACL testi gerçek runtime principal ile erişimin reddedildiğini kontrol eder.

C1-C için aynı connection/UOW içinde A2 account ve session, kanıtlar, grant ve source zinciri, ilişkiler ve kaynak kilit altında yeniden doğrulanmalı. Karar ve okuma ile audit ve commit bu akışta birleştirilmeli. Revoke yarışı ve commit öncesi başarı cevabı bu aşamada kanıtlanmaz. Runtime tarafında ayrı onaylı, allowlist alanları ve gerekli join’lerle sınırlı, en az ayrıcalıklı bir read facade tasarlanmalı. Böyle bir facade için şema, ACL, kaynak kanıtı ve işletim kararı bu görev kapsamında uygulanmadı.

Sorgu maliyeti production hacminde ölçülmedi. Bütünlük kontrolü ile projeksiyon aynı snapshot içinde ayrı SQL komutlarıdır. Büyük yetkili kümelerde Location yolu çözümü ve tam DISTINCT kümesi için facade tasarımında sorgu planı, süre ve bellek ölçümü gerekir.

| Tasarım senaryosu | C1-B.3 kapsamı | Açık kalan doğrulama |
| --- | --- | --- |
| C1-T29 | Inventory SQL/DTO allowlist, private ve internal metadata operation’larının plan alamaması | Gerçek private domain, endpoint, attachment ve snippet erişimleri |
| C1-T30 | Global yetkisiz terminal filtresinde boş liste ve sıfır authorized count | HTTP 200 sözleşmesi |
| C1-T31 | Hedefli parent ve detail için eşdeğer `NotFound`, yetkisiz parent için inventory sorgusu yok | Genel HTTP 404 gövdesi |
| C1-T32 | PostgreSQL’de count, search, distinct, sort, keyset ve yetkisiz eklemelere karşı sonuç değişmezliği | Production sorgu planı ve yük kabulü |
| C1-T33 | İç cursor bağlarının doğrulanması ve her sayfada sentetik authority’nin yeniden okunması | Data Protection ve transaction içinde canlı revoke yarışı |
| C1-T34 | Gerçek SQL sonuç kolonları, Customer DTO ve historical açılış projection sınırı | HTTP serialization, nested projection ve body binding |

## Doğrulama ortamı

.NET SDK 10.0.404, .NET/EF Core 10.0.15, Npgsql 10.0.3, xUnit 2.9.3 ve loopback PostgreSQL 18.7 kullanıldı. Yeni paket eklenmedi. PostgreSQL testleri sentetik `*_tests` veritabanlarına bağlıdır. Pozitif sorgu senaryolarında DB constraint’leri, trigger’lar ve audit denetimi etkin kalır.

```text
PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
```

```powershell
dotnet test tests/MegaMaintenance.UnitTests -c Release --filter 'FullyQualifiedName~InventoryQueryPlanTests|FullyQualifiedName~TypedAuthorizationDecisionTests'
dotnet test tests/MegaMaintenance.IntegrationTests -c Release --no-restore --filter 'FullyQualifiedName~ScopedInventoryQueryTests|FullyQualifiedName~BusinessAuthorizationTests'
```

Hedefli unit koşusu `Passed: 198, Failed: 0, Skipped: 0`. İlk integration tekrarında duran izole küme bağlantıyı reddetti ve 36 test fixture kurulumunda durdu. Küme otomatik kurtarma sonrası bağlantı kabul etti ve aynı filtre `Passed: 36, Failed: 0, Skipped: 0` verdi. Bu tekrar bağımsız inceleme eklerinden önceki sürümdür.

İnceleme turunda DISTINCT’in satır sayfa limitini kullandığı testle görüldü. Paylaşılan terminal testinin ilk fixture girişini DB `28000: Validated transaction actor required` kuralıyla reddetti. Test verisi mevcut audited transaction helper’ı üzerinden oluşturuldu. X/Y için iki gerçek association ve membership kaydı, ayrı sentetik grant/evidence yollarıyla denendi. Geçersiz grant ve ilişki karışımlarının parent kapsamı oluşturamadığı denetlenir. DISTINCT testi sayfa boyutu 1 iken birden fazla izinli değerin korunduğunu ve yetkisiz değerin dışarıda kaldığını denetler.

Önceki geliştirme koşularındaki RED kanıtı `artifacts/c1-b3-*.log` ve TRX’lerde saklanır. Bunlar eksik sözleşme/stub, PostgreSQL DISTINCT alias/collation hatası ve bozuk en son tarihsel revision’ın daha eski revision’a düşmesi senaryolarını içerir. Bu sonuçlar kabul koşusu sayılmaz. İnceleme ve fixture RED kanıtı `artifacts/c1-b3-integration-review-red.log` dosyasındadır.

İnceleme düzeltmelerinden sonraki hedefli koşu 19 scoped inventory örneğini ve 19 BusinessAuthorization regresyonunu çalıştırdı. Ham çıktı ve TRX `artifacts/c1-b3-integration-final-targeted.log` ve `artifacts/c1-b3-validation/c1-b3-final-targeted.trx` dosyalarındadır.

```text
Passed!  - Failed:     0, Passed:    38, Skipped:     0, Total:    38, Duration: 2 m 53 s
```

### Tam yerel backend kapısı

Process kapsamındaki test ortamı `artifacts/c1-b3-run-backend.ps1` üzerinden repository kapısını çağırdı.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/c1-b3-run-backend.ps1
# Wrapper tarafından çağrılan proje komutu
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
git diff --check
git diff --cached --check
```

Locked restore, Release build, solution format kontrolü, dokuz coverage regresyonu, tüm unit/integration testleri ve birleşik Coverlet kapısı exit 0 ile tamamlandı. Whitespace kontrolleri çıkış kodu 0 ve boş çıktı verdi.

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   584, Skipped:     0, Total:   584, Duration: 3 s
Passed!  - Failed:     0, Passed:   954, Skipped:     0, Total:   954, Duration: 33 m 40 s
Domain 99,37% (314/316)
Application 99,45% (360/362)
Infrastructure 99,78% (9914/9936)
Api 97,94% (238/243)
Backend 99,71% (10826/10857), minimum 81%
Coverage gate passed.
```

Ham log `artifacts/c1-b3-backend.log`, TRX, Cobertura ve coverage özeti `artifacts/test-runs/ca29c55c-f59d-4846-b8db-9c66ed4271ed/` altındadır. Bu koşu önceki A2/B1.1/C1-A/B2.7/C1-B.1/B.2 testlerini içerir. Yerel Coverlet .NET satır ölçümüdür. SonarCloud new-code ölçümü ve uzak Backend/Frontend CI sonuçları draft PR’da güncel commit’e bağlı olarak tutulur. Frontend yerel paketi bu görevde ayrıca çalıştırılmadı. Canlı müşteri, HTTP başlıkları/gövdeleri, gerçek authority kabulü ve C1-C revoke/UOW testleri bu aşamada etkinleştirilemedi.
