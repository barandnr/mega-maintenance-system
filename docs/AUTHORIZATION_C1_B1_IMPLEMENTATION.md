# C1-B.1 — Typed Authorization Contracts and Decision Foundation

## Kapsam ve başlangıç

Başlangıç `main`/`origin/main`: `c2b00fc66c04ea6815af14b55d54f48895db8e7d`
(merge edilmiş PR #24). Uygulama branch'i:
`feature/typed-authorization-contracts-c1-b1`.

Bu aşama kullanıcının onayladığı typed sözleşme geçişi ve Deny/Unavailable
sınıflandırmasını uygular. Mevcut OperationAuthorizer aynı sınıfın partial dosyasıyla
genişletilir; ikinci bir motor, rol-only Allow veya production adapter eklenmez.
Eski B1.1 GUID girişi ve testleri korunur. Typed giriş `AuthorizeTypedAsync` adını
kullanır; mevcut target-typed `new(...)` çağrılarıyla overload belirsizliği oluşmaz.

PostgreSQL resolver, authority SQL, migration, tablo/index/ACL, endpoint, frontend,
bootstrap, seed, transaction/kilit/revoke/audit yürütmesi ve deployment kapsam dışıdır.
AGENTS.md ve onaylanmış proje kuralları değiştirilmez.

## Kimlik, hedef ve güven sınırı

Domain `ResourceReference` kapalı immutable record ailesidir: Terminal, Location,
FunctionalPosition, PhysicalAsset, AssetInstallation, LocationRevision ve
PositionRevision. Türler aynı UUID ile eşit olmaz. Revision kimlikleri terminal +
kaynak + pozitif `long` revision numarası gerektirir; mevcut DB bigint alanlarıyla
aynı genişlik korunur. Boş/eksik kimlikler güvenilir kanıt değildir ve değerlendirmede
reddedilir. Kimlik bir satırın varlığını veya gerçek terminalini doğrulamaz.

Application `AuthorizationTarget` ailesi Current, HistoricalSnapshot(as-of),
CollectionTarget ve ParentCreate biçimlerini ayırır. Revision kimliği current veya
parent-create yerine kullanılamaz. CollectionTarget bu aşamada current koleksiyon
sözleşmesidir; ilk historical inventory listesi tasarımdaki terminal
HistoricalSnapshot hedefidir. Bağımsız as-of terminal ağacı veya cihaz timeline'ı
açılmaz. Collection parent terminali bir binding iddiasıdır; query filtresi yetki
kanıtı değildir.

OperationDefinition'ın opsiyonel TypedMetadata'sı yalnız güvenilir katalog/operation
metadata'sından gelir. Motor tür, hedef biçimi, mode, visibility, projection ve
mevcut StaticAuthorityPolicy üst sınırlarını birlikte karşılaştırır. İstemciden
operation/resource kind, OrganizationId, TerminalId, AccountKind, rol veya doğrulama
bool'u almak bu kanıtı sağlamaz. API typed binding bu görevde uygulanmaz.
Bir operation'ın farklı kaynak endpoint'leri için güvenilir metadata bağlamının
oluşturulması da sonraki entegrasyona aittir; katalog burada HTTP/request girdisinden
metadata üretmez ve production'da pozitif bir katalog implementasyonu bulunmaz.

TypedAuthorizationRequest; server account/session bağlamı, SessionId, operation ve
typed hedefi taşır. Typed evidence aynı isteğe bağlanır. IAuthorizationEvidenceReader
varsayılan ReadTypedAsync metodu null döndürür; eski ReadAsync(userId, Guid) çağrısına
fallback yapmaz. Eski GUID'den tür tahmini yoktur.

## Tam authority path ve kanıt sınırı

CompleteAuthorityPath her aday için ayrı terminal grant, ona bağlı permission grant,
membership/association, gerçek ilişki doğrulama kanıtı ve source-chain kanıtını taşır.
Koleksiyon ImmutableArray'dir; mutable bir grant listesi kanıt olarak saklanmaz.
Her yol ayrı değerlendirilir; eksik yollar birleştirilemez.

Kontroller: aynı account/account kind, role eligibility, gerçek çözülmüş terminal,
geçerli scope, aynı TerminalGrantId'ye bağlı permission, aynı operation, selector,
revoke ve yarı açık validity aralıkları. Source kanıtı iki grant kimliğine, operation'a
ve tam scope'a bağlıdır. Role eligibility tek başına hak değildir. TerminalAll yalnız
kendi yolunun kapsamındadır. SingleRecord exact typed kimliği kapsar; revision veya
alt kayda otomatik genişlemez. Collection için SingleRecord bu aşamada reddedilir;
satırla sınırlı collection planı sonraki sorgu aşamasına bağlıdır.

SharedPhysical kaynak kuruluş sahibiyle etiketlenmez. OrganizationTerminal yolunun
kuruluş/association'ı her path'e aittir. Customer için aynı account/kuruluşa bağlı
güncel membership gerekir. Personnel Terminal scope'u sahte customer association
üretmez. OrganizationPrivate Terminal scope ile açılmaz. Private servis/bakım
modülleri mevcut değildir; CreatedBy veya RecordResponsibilities private context'e
dönüştürülmez.

RelationshipVerificationEvidence, kapsam ve kapsanan döneme bağlı **opak server
kanıt sözleşmesidir**. Gerçek sözleşme/belge kaynağı, yetkili kişi, doğrulama ve iptal
prosedürü seçilmiş değildir. Bu tipe production'da kanıt üreten sağlayıcı yoktur;
sentetik testlerde kurulması gerçek ilişki doğrulaması sayılmaz. Terminal-scope
personnel yolu da eksik ilişki kanıtıyla Allow alamaz; bunun gelecekte nasıl
sağlanacağına dair iş kuralı oluşturulmaz.

AuthoritySourceEvidence, gelecekteki güvenilir okuyucunun bildireceği source-chain
sonucunu modeller. Live durumu bu kodun DB zincirini, bootstrap'ı veya delegation
kenarlarını doğruladığı anlamına gelmez. Eksik/unverified/revoked/cyclic kaynak ret,
tamamlanamayan güvenlik bağımlılığı Unavailable'dır. Bağımsız başka bir eksiksiz yol
varsa o yol ayrıca değerlendirilebilir. Bu görevde gerçek bir pozitif grant lifecycle
veya source resolver uygulanmaz.

## Current ve historical

ResolvedAuthorizationResource ve ResourceResolution, gelecekteki DB resolver'ın
rapor sözleşmesidir. Found bir DB doğrulama implementasyonu değildir. Current
PhysicalAsset için tek açık installation kanıtının installation/asset/terminal bağı
zorunludur. Son terminal veya CreatedBy fallback'i yoktur.

HistoricalSnapshot gelecekteki as-of'u reddeder. Grant/permission/source karar anında,
membership bugün geçerli olmalıdır. Finite historical window ve snapshot zamanını
kapsayan association/ilişki kanıtı gerekir. AssociationSnapshot basis'i tam
organization/association/terminal/as-of ile, Personnel TerminalSnapshot basis'i tam
terminal/as-of ile eşleşir. Bugün kapanmış association yalnız izinli geçmiş kesiti
için değerlendirilebilir; bu, geçmiş ilişkinin kabul edildiği anlamına gelmez.

Gerçek installation seçimi, OpenedTreeVersion/PositionRevisionNumber sorguları,
snapshot projection ve window dışı olay alanlarını gizleme sonraki resolver/query
aşamasına bağlıdır. Bunlar C1-B.1 tarafından yapılmış gibi sunulmaz. EffectiveAt'ten
yetki dönemi üretilmez; backdating ve doğrulanmış geçmiş ilişki kabulü kapalıdır.

## Deny / Unavailable ve production kapanışı

| Durum | Sonuç |
| --- | --- |
| Geçersiz hedef/revision/mode/as-of, kaynak yok veya bağlam yanlış | Deny |
| Current asset için açık installation yok | Deny |
| Hesap/rol/kapsam/permission/selector veya tam path eksik/uyumsuz | Deny |
| Çoklu açık installation veya doğrulanan kaynağın zorunlu referansı bozuk | Unavailable |
| Güvenilir çözümleme/dependency/evidence sağlanamıyor | Unavailable |

İki sonuç da fail-closed'dur. İç reason/scope/exception HTTP'ye veya istemci loguna
eklenmez; API davranışı değiştirilmez. Caller/dependency cancellation typed girişte
yutulmaz. Yalnız Allow + None IsAllowed'dır.

ClosedAuthorizationRegistration değişmez: her ortamda EmptyOperationCatalog ve
UnavailableAuthorizationEvidenceReader. StaticAuthorityPolicy production katalog
olarak kaydedilmez, config ile enable yolu yoktur. BusinessAccess handler ve açık
Fail vetosu, A2 cookie, session ve MFA sınırları değişmez. Yeni endpoint yoktur.
Legacy ve typed girişler production'da bütün gerçek business operation'ları reddeder.

Sentetik Allow bir yürütme yetkisi/token'ı veya DB atomiklik garantisi değildir.
C1-C ortak UOW, DB karar zamanı, A2 yeniden doğrulama, kilit/reload, audit ve commit
protokolü olmadan production'a pozitif adapter bağlanamaz. C1-A SourceEvidenceReference
yalnız aynı association'ın AssociationChange oluşturma audit'idir; gerçek iş ilişkisi
kanıtı değildir ve RelationshipVerificationEvidence üretemez. Ayrı typed gerçek ilişki
kaynağı/prosedürü, bootstrap ve production etkinleştirme ayrı onay bağımlılığıdır.

## Değişen dosyalar

| Katman | Dosyalar |
| --- | --- |
| Domain/Authorization | ResourceReference.cs, AuthorityValueObjects.cs |
| Application/Authorization | AuthorizationContracts.cs, TypedAuthorizationContracts.cs, OperationAuthorizer.cs, OperationAuthorizer.Typed.cs |
| Tests | TypedAuthorizationDecisionTests.cs, BusinessAuthorizationTests.cs |
| Docs | AUTHORIZATION_C1_B1_IMPLEMENTATION.md |

## Doğrulama ve sonraki bağımlılıklar

Teknoloji sürümleri değişmez: SDK 10.0.404, .NET/EF Core 10.0.15, Npgsql 10.0.3,
test/CI PostgreSQL 18.7, xUnit 2.9.3.

Hedefli testler typed kimlik, aynı UUID/farklı tür, bigint composite revision,
mode/as-of, tam path, selector, rol/ilişki eksikliği, dependency/bütünlük ve cancellation
senaryolarını kapsar. Pozitifler yalnız izole sentetik evidence'dır.
BusinessAuthorizationTests gerçek Production host DI'sında 16 operation × 2 account
kind × 5 kaynak türü için legacy/typed kapanışı ve unavailable typed reader'ı sınar;
mevcut route/policy güvenlik kontrolleri korunur.

Yerel komutlar ve gerçek terminal özetleri (19 Kasım 2026):

```text
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
Build succeeded. 0 Warning(s), 0 Error(s)
Coverage gate regression tests passed: 9
Passed! - Failed: 0, Passed: 518, Skipped: 0, Total: 518
Passed! - Failed: 0, Passed: 902, Skipped: 0, Total: 902
Domain 99,37% (314/316)
Application 99,21% (251/253)
Infrastructure 99,85% (9562/9576)
Api 97,94% (238/243)
Backend 99,78% (10365/10388), minimum 81%
Coverage gate passed.
```

Tam koşu kanıtı yerelde
`artifacts/test-runs/8c2c12bb-5092-4c80-8a8b-160656d72b55/` altındadır.
Yalnız loopback'te yeni, sentetik PostgreSQL 18.7 kümesi ve açık test opt-in'i
kullanıldı. Test bağlantıları sadece process environment'ından sağlandı.

Bu tam koşudan sonra Found + boş zorunlu TerminalId sınıflaması onaylanan
Unavailable sonucuna düzeltildi. Son kodda tekrar çalıştırılan hedefli testler:

```text
dotnet test tests/MegaMaintenance.UnitTests --configuration Release --no-restore --filter FullyQualifiedName~TypedAuthorizationDecisionTests
Passed! - Failed: 0, Passed: 143, Skipped: 0, Total: 143
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release --no-restore --filter FullyQualifiedName~BusinessAuthorizationTests
Passed! - Failed: 0, Passed: 19, Skipped: 0, Total: 19
```

Format verify ve `git diff --check` ayrıca doğrulanır. Son HEAD için tam backend
kapısı CI'da yeniden çalıştırılır; uzak sonuçlar PR'ın commit'e bağlı kontrolleri ve
teslim raporuyla bildirilir. Yukarıdaki yerel tam koşu, bu son tek sınıflama
düzeltmesinden önceki kanıttır; yeni HEAD CI sonucu yerine sunulmaz.

A2/B1.1/C1-A/B2.7 regresyonları tam kapıda 0 failed/0 skipped geçti. Başlangıçta
CA1711 sınıf adı ve CS1513 test derleme hataları giderildi. Windows script policy
başlatma engeli yalnız child process ExecutionPolicy seçeneğiyle aşıldı; kalıcı policy
değişmedi. Başarısız runtime test vakası yoktur. Gerçek ilişki doğrulaması, canlı
pozitif grant/bootstrap, DB resolver/query ve C1-C yarış/audit kabulü uygulanmadığından
bu yeni yetki yolları test edilmiş veya production'a hazır kabul edilmez.

Önerilen sonraki ayrım (ayrı kapsam/onay gerektirir): C1-B.2 gerçek PostgreSQL kaynak/
historical basis resolver; C1-B.3 ortak yetkili query predicate, projection,
detail/list/count/search/pagination ve IDOR kanıtları. C1-C transaction, revoke,
canonical locks, read/mutation audit ve HTTP eşlemesidir. Gerçek ilişki doğrulaması
ve bootstrap çözülmeden canlı pozitif uçtan uca kabul tamamlanmış sayılamaz.
