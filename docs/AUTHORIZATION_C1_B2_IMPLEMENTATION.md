# C1-B.2 — PostgreSQL kaynak çözümleme ve tarihsel açılış kesiti

## Kapsam ve başlangıç

20 Kasım 2026. Beklenen ve doğrulanan local main, origin/main ve GitHub main:
`4366fc5d46c8d189f0ed31b6f2b5d42b14392e40`. GitHub PR #25 merged durumundadır
ve merge SHA'sı aynıdır. Branch: `feature/postgres-resource-resolution-c1-b2`.

Başlangıç çalışma ağacı temiz değildi: bu göreve ait altı dosyada mevcut çalışma
bulundu. Kullanıcı mevcut C1-B.2 çalışmasının incelenip tamamlanmasını açıkça
seçti. Dosyalar silinmedi veya main'e sıfırlanmadı. Uygulama adımları
[planda](superpowers/plans/2026-11-20-c1-b2-resource-resolution.md) tutulur.

Yalnız C1-B.2 uygulanır. Yeni migration, tablo, index, ACL, paket, production DI,
endpoint, hosted service, müşteri projection'ı, frontend veya yetki yönetimi yoktur.
AGENTS.md ve onaylı proje kuralları değişmez. Production migration/deployment ve
main merge yapılmaz.

## Sözleşme ve güven sınırı

Application `IResourceResolver.ResolveAsync(ResourceResolutionRequest,
CancellationToken)` mevcut C1-B.1 `ResourceResolution` sonuçlarını döndürür.
İstek typed `AuthorizationTarget` ve opsiyonel `ExpectedTerminalId`/
`ExpectedAssetId` tutarlılık önkoşullarını taşır. Bunlar route/body'den gelseler
bile kapsam veya yetki kanıtı değildir; gerçek satırla uyuşmazlarsa ret oluşur.
Collection ve ParentCreate çözümlemesi bu aşamada kapalıdır.

Infrastructure `PostgresResourceResolver` sabit tür eşlemesi ve parametreli
EF Core LINQ kullanır. Dinamik tablo adı/predicate veya istemci SQL'i yoktur.
Yalnız sabit `SET TRANSACTION READ ONLY` ve DB saati SQL'i parametresizdir;
ikisi de kullanıcı girdisi içermez. Tüm okumalar AsNoTracking'dir.

Her çağrı kendi read-only REPEATABLE READ transaction'ında tutarlı bir okuma
kesiti kullanır; mevcut transaction varsa onu değiştirmeden Unavailable döner.
`ObservedAtUtc` bu çağrının PostgreSQL clock_timestamp gözlemidir. `asOfUtc`
istemcinin kayıt-zamanı seçimidir; ikisi de fiziksel olay veya kesin commit zamanı
değildir. Gözlem bir authorization lease'i, cache hakkı veya nihai Allow kanıtı değildir.

`ResolvedAuthorizationResource.RecordContext`, immutable açılış/revision bağlamını
taşır. LocationPath ImmutableArray'dir. Bu tipler Application içinde sunucu
sözleşmeleridir; müşteri DTO'su veya onaylanmış alan projection'ı değildir.
Özellikle current çağrıdan dönen InstallationOpening de açılış kesitidir;
bugünkü inventory adı/tag projection'ı olarak sunulamaz.

## DB kaynağı ve terminal haritası

Değişen dosyalar:

| Dosya | İşlem |
| --- | --- |
| src/MegaMaintenance.Application/Authorization/ResourceResolutionContracts.cs | Dar resolver isteği/arayüzü ve immutable kayıt kesiti |
| src/MegaMaintenance.Application/Authorization/TypedAuthorizationContracts.cs | Mevcut sonuca opsiyonel RecordContext/ObservedAtUtc |
| src/MegaMaintenance.Infrastructure/Authorization/PostgresResourceResolver.cs | Parametreli PostgreSQL kaynak ve açılış kesiti çözümlemesi |
| tests/MegaMaintenance.UnitTests/ResourceResolutionContractTests.cs | Geçersiz hedef, eksik dependency ve cancellation |
| tests/MegaMaintenance.IntegrationTests/PostgresResourceResolverTests.cs | Gerçek PostgreSQL current/historical, integrity, authority-free sonuç ve iptal sınırları |
| tests/MegaMaintenance.IntegrationTests/BusinessAuthorizationTests.cs | Gerçek Production host'ta resolver DI kapalılığı |
| docs/AUTHORIZATION_C1_B2_IMPLEMENTATION.md | Uygulama, sınırlar ve gerçek doğrulama kanıtı |
| docs/superpowers/plans/2026-11-20-c1-b2-resource-resolution.md | Küçük görevler, beklenen sonuçlar ve doğrulama planı |

| Typed kaynak | Doğrulanan kaynak ve bağ |
| --- | --- |
| Terminal | Gerçek Terminals.Id |
| Location current | Locations.Id/TerminalId ve aynı terminalde döngüsüz, eksiksiz parent zinciri |
| FunctionalPosition current | FunctionalPositions.Id/TerminalId ve aynı terminal/position'a ait ilk revision |
| PhysicalAsset current | Gerçek PhysicalAssets.Id; AssetId'ye bağlı tam bir açık AssetInstallation; onun TerminalId'si |
| AssetInstallation | Gerçek Id; immutable AssetId/TerminalId/LocationId/OpenedTreeVersion ve opsiyonel Position/revision bağı |
| LocationRevision historical | Tam TerminalId + LocationId + RevisionNumber; kayıt zamanı, gerçek header, parent ve geçerli tree grubu |
| PositionRevision historical | Tam TerminalId + PositionId + RevisionNumber; kayıt zamanı ve aynı terminalde gerçek header |

Current asset'te açık installation yoksa NoOpenInstallation; birden çok sonuç
gözlenirse MultipleOpenInstallations. Son kapanmış kayıt, CreatedBy,
RecordResponsibilities veya önceki terminal kullanılmaz. Installation kaydının
okunması asset'in current kapsamını oluşturmaz. Aynı UUID'nin başka kaynak
türlerindeki kayıtları birleştirilmez.

## Tarihsel seçim ve açılışa sabit bağlam

Historical asset/installation için kayıt dönemi yarı açıktır:

```text
OpenedRecordedAtUtc <= asOfUtc
AND (ClosedRecordedAtUtc IS NULL OR asOfUtc < ClosedRecordedAtUtc)
```

Açılış dahil, kapanış hariçtir. Önceki/sonraki dönem ve aradaki boşluk birbirinin
yerine geçmez. Bugünkü IsOpen veya InstallationNumber ile tarihsel seçim yapılmaz.
Gelecek as-of PostgreSQL gözlem saatiyle karşılaştırılıp reddedilir.

Installation'ın LocationId ve OpenedTreeVersion'ı kullanılır. Önce aynı terminalin
tree grubu ve history head/generation bağı doğrulanır. Her tarihsel atada yalnız
bu TreeVersion'a kadarki son LocationRevision seçilir; aynı tree grubu içindeki
birden çok revision'da son RevisionNumber kullanılır. Parent bağlantıları bu
tarihsel satırlardan izlenir; eksik ata ve döngü fail-closed'dur. Güncel tablolar
yalnız zorunlu immutable FK/header bütünlüğünü doğrular; eski ad/parent için kaynak
veya fallback değildir.

Tarihsel kurulum çözümlemesi bugünkü parent zincirini dolaşmaz. Dönen açılış
revizyonunun terminal/konum kimliği ve `0 < TreeVersion <= OpenedTreeVersion`
sınırı ayrıca doğrulanır; doğrudan revision hedeflerinde dönen composite üçlü de
istenen kimlikle eşleşmelidir. Hatalı bir reader sonucu başka kaydın kimliğiyle
yeniden etiketlenmez.

Position adı/tag'i tam TerminalId/FunctionalPositionId/PositionRevisionNumber
kimliğinden gelir. Sonraki rename/reparent veya tag revision bu açılış kesitini
değiştirmez. Opsiyonel position yoksa yok kalır; eksik çift tamamlanmaz.
Bu sonuç **asOfUtc anındaki bütün terminal ağacı değildir**; seçilen installation'ın
açılışta sabitlenmiş Location/Position bağlamıdır. Bağımsız Location/Position-as-of
hedefleri bu aşamada reddedilir.

B2.6 cross-terminal transferi zaten 23514 ile reddeder. Resolver bunu etkinleştirmez.
Gerçek ardışık kurulum testleri aynı terminalde farklı konumlardadır; ayrı terminal
iddiaları ret ve DB transfer yasağıyla sınanır. Yasak transfer başarılı bir lifecycle
testi gibi raporlanmaz.

## Authority basis ve Deny / Unavailable

C1-B.1 AssociationSnapshot ve TerminalSnapshot sözleşmeleri korunur. Resolver
hesap/scope almadığından bu authority basis'lerini üretmez; HistoricalBasis null'dır.
Gerçek tarihsel terminal bağı Found.TerminalId ve installation bağlamında bulunur.
Association oluşturma audit'i gerçek ticari ilişki doğrulaması değildir. Resolver
RelationshipVerificationEvidence, grant, permission, source chain, fake Organization
veya Association oluşturmaz. Gerçek ilişki doğrulamasının kaynağı ve prosedürü
hâlâ yoktur. Tek yetkilendirme motoru mevcut OperationAuthorizer'dır.

| Resolver durumu | Mevcut motorun karşılığı |
| --- | --- |
| Missing, ContextMismatch, NoOpenInstallation | Deny |
| MultipleOpenInstallations, BrokenRequiredReference | Unavailable |
| DB/sağlayıcı/transaction kaynağı hatası | Unavailable |
| Caller veya dependency cancellation | OperationCanceledException ile yayılır |
| Found | Yalnız kaynak bağlamı; kullanıcı hakkı veya Allow değildir |

Ham exception, SQL, connection string veya diagnostic veri sonuç içine yazılmaz.
İç sonuçlar yeni bir HTTP veya müşteri log yolu açmaz.

## Production DI / ACL ve kalan bağımlılıklar

ClosedAuthorizationRegistration değişmez: her ortamda EmptyOperationCatalog ve
UnavailableAuthorizationEvidenceReader kayıtlıdır. IResourceResolver veya
PostgresResourceResolver production DI'ye eklenmez. Testler gerçek Production
host'ta iki kaydın da olmadığını ve 16 operation × 2 hesap sınıfı × 5 kaynak türü
için legacy/typed değerlendirmelerin kapalı olduğunu denetler. Mevcut yedi endpoint
ve BusinessAccess açık Fail vetosu korunur.

mega_app_runtime'a yeni SELECT/INSERT/UPDATE/DELETE, writer veya migration üyeliği
verilmez. Runtime hesabıyla resolver çağrısı izin yetersizliği nedeniyle Unavailable
olmalıdır. Gerçek test tablosu ACL'leri ayrıca okunur. Testler yalnız mevcut izole
fixture provisioning'ini ve sentetik *_tests veritabanlarını kullanır; production
connection string'e migration hesabı bağlanmaz, SECURITY DEFINER read bypass yoktur.

C1-B.3: canlı tam authority reader, ortak scoped query/predicate, detail/list/count/
search/pagination, projection, cursor/export ve IDOR kabulü ayrı kapsamdır.
C1-C: ortak operation transaction/UOW, A2/proof yeniden doğrulaması, DB karar anı,
kanonik kilitler, transaction-bağlı kaynak yeniden çözümleme, revoke/write yarışı,
audit/commit ve HTTP eşleme ayrı kapsamdır. Bu resolver sonucu o aşamada yeniden
çözülmeden nihai Allow kanıtı olarak kullanılamaz. Pozitif cache yoktur; mevcut
Location SERIALIZABLE, Position revision ve Installation advisory lock protokolleri
değişmez.

## Doğrulama kaydı

Sürümler değişmedi: SDK 10.0.404, .NET/EF Core 10.0.15, Npgsql 10.0.3,
xUnit 2.9.3. Bu göreve ait yeni loopback PostgreSQL kümesinin gerçek çıktısı:

```text
PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
Prepared isolated loopback PostgreSQL 18, port 58121; fresh roles, synthetic *_tests only.
```

Başlangıç unit koşusu: 11 passed / 0 failed / 0 skipped. İlk integration çağrısında
Windows execution policy ortam betiğini engelledi; 28 test fixture aşamasında
explicit connection bulunamadığı için başarısız oldu. Process-only Bypass kullanan
child PowerShell ile tekrarlandı; kalıcı policy değişmedi. İlk yönlendirilmiş koşu
PowerShell'in native stderr davranışı nedeniyle kesildi; Continue ile tam çıktı alındı.

Mevcut kodun yeniden üretilen başlangıç sonucu:

```text
Failed! - Failed: 2, Passed: 26, Skipped: 0, Total: 28
Expected: BrokenRequiredReference; Actual: Unavailable
Expected: "23514"; Actual: "23505"
```

İlk hata kontrollü reader'ın kolon şemasını kaybetmesinden, ikincisi B2.6 duplicate
installation SQLSTATE beklentisinin yanlış olmasından kaynaklandı. Testler gerçek
reader şeması ve mevcut DB kuralıyla düzeltildi; constraint veya production hata
sınıflaması gevşetilmedi. Ayrı kontrollü bozuk satır koşusunda Npgsql metadata'sının
DataTable kolonlarını read-only yaptığı görüldü; yalnız testin bellek içi kolonları
yazılabilir yapıldı. Genişletilen ilk koşuda 33 passed / 5 failed; reader teşhisinde
0 passed / 1 failed sonucu alındı. Bunlar başarılı kabul koşuları değildir.

Position pinned composite sonucu için test önce Found dönen çelişkiyi gösterdi
(0 passed / 1 failed); dar eşleşme kontrolünden sonra kontrollü grup 10/10 geçti.
İlk tam hedefli grup 39/39 integration; resolver + typed unit grubu 154/154 geçti.
Bu iki sayı aşağıdaki bağımsız inceleme düzeltmelerinden önceki hedefli kanıttır.

Superpowers bağımsız, salt okunur bütün branch incelemesi üç önemli bulgu verdi:
dönen doğrudan/açılış revision kimlikleri, tarihsel açılışın bugünkü parent zincirine
bağımlılığı ve başarıyla tamamlanan dependency/commit sonrası cancellation.
Kritik/küçük bulgu veya değerlendirme dışı bırakılan madde yoktu. Her bulgu gerçek
PostgreSQL üzerinde kontrollü sonuç/iptal interceptor'larıyla yeniden üretildi:

```text
Failed! - Failed: 13, Passed: 0, Skipped: 0, Total: 13
Passed! - Failed: 0, Passed: 13, Skipped: 0, Total: 13
```

İkinci satır aynı tek düzeltme turunun yeşil koşusudur. Ana resolver, read-only
transaction helper'ı dispose olduktan sonra token'ı denetler; clock/future ret,
beklenen terminal uyuşmazlığı ve gerçek commit tamamlanma sınırları ayrı test edilir.
Mevcut reader hataları da caller iptalini Unavailable'a çevirmez.

Hedefli komutlar (yalnız ignored `artifacts/c1-b2-test-env.ps1` process ortamıyla):

```powershell
dotnet test tests/MegaMaintenance.UnitTests --configuration Release --no-restore --filter 'FullyQualifiedName~ResourceResolutionContractTests|FullyQualifiedName~TypedAuthorizationDecisionTests'
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release --no-restore --filter 'FullyQualifiedName~PostgresResourceResolverTests|FullyQualifiedName~BusinessAuthorizationTests'
```

İnceleme red/green seçimi:

```text
FullyQualifiedName~OpeningLocationRejects|FullyQualifiedName~ExactHistoricalRevisionRejects|FullyQualifiedName~HistoricalOpeningDoesNot|FullyQualifiedName~CallerCancellationAfter
```

Ham hedefli log/TRX'ler `artifacts/c1-b2-validation/` ve
`artifacts/c1-b2-integration-*.log` altındadır. PostgreSQL rol/constraint'leri bu
interceptor'larla değişmez. Son bütün kaynak doğrulaması tam backend kapısıdır;
sonuçları ve uzak HEAD kontrolleri aşağıda ayrıca kaydedilir.

### Son tam yerel backend kapısı

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/c1-b2-run-backend.ps1
```

Wrapper yalnız bu görevin sentetik process ortamını yükleyip şu gerçek kapıyı çağırır:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

Son kaynakta gerçek terminal özeti:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed! - Failed: 0, Passed: 529, Skipped: 0, Total: 529, Duration: 2 s
Passed! - Failed: 0, Passed: 935, Skipped: 0, Total: 935, Duration: 29 m 24 s
Domain 99,37% (314/316)
Application 99,25% (263/265)
Infrastructure 99,85% (9700/9715)
Api 97,94% (238/243)
Backend 99,77% (10515/10539), minimum 81%
Coverage gate passed.
```

Locked restore, Release build, solution genelinde format verify, dokuz coverage
gate regresyonu ve bütün unit/integration testleri aynı kapıda çalıştı. 518/902
önceki örneğe eklenen 11 unit + 33 integration örneğiyle toplam 529/935 oldu.
33 resolver integration örneği current/historical kaynak, composite kimlik,
bozuk referans, cancellation, gerçek runtime ACL reddi ve authority-free sonucu
kapsar. Mevcut 19 BusinessAuthorization örneği gerçek Production host DI/katalog
kapalılığını da içerir. A2/B1.1/C1-A/B2.7/B2.6 regresyonları korunur.

Log: `artifacts/c1-b2-backend.log`. Son TRX/Cobertura/coverage özeti:
`artifacts/test-runs/ea72588c-09ef-4e00-88ba-a8810d5fa8eb/`.
Birden çok collector kopyası coverage'ı şişirmez; kapı aynı kaynak satırlarını
birleştirir. .NET line coverage, PL/pgSQL branch coverage değildir.
`git diff --check` ayrıca exit 0 ve boş çıktı ile doğrulanır.

Son tam koşuda başarısız veya atlanan test yoktur. Yukarıdaki development/ortam
başarısızlıkları giderildi; başarılı sonuç gibi raporlanmadı. Yerel frontend kapısı
bu görevde yeniden çalıştırılmadı: frontend değişmedi ve talimat gereği yeni PR
HEAD'inin Frontend CI sonucu doğrulanır. C1-C revoke/write yarışları, gerçek müşteri
HTTP erişimi, production migration/deployment, production yük/restore kabulü
çalıştırılmadı; bu aşamada uygulanan yollar değildir. Gerçek ilişki doğrulaması ve
bootstrap onayı bulunmadan canlı pozitif erişim açılamaz.

Uzak Backend/Frontend CI ve SonarCloud sonuçları commit SHA'sına bağlı gerçek
run bağlantılarıyla Draft PR açıklamasında ve teslim raporunda kaydedilir;
bu yerel sonuç uzak CI başarısı yerine sunulmaz.
