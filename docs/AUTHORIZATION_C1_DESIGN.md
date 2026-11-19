# B2.7 / C1 — Kayıt sorumluluğu ve kaynak yetkilendirme tasarımı

18 Kasım 2026. Durum **tasarım incelemesi için Draft**. Bu belgenin kullanıcı talimatından gelen sınırları kesindir. Yeni veri yapıları ve teknik seçimler bu tasarımın önerilen uygulama sözleşmesidir. Bunların uygulama PR'ları ayrıca AGENTS.md kapsamındaki onayı ve otomatik kabul kanıtlarını gerektirir.

## 1. Executive Summary

Bir hesap bir cihazı ancak geçerli oturumu, açık işlem izni ve kaynağın sunucuda çözülen kapsamı aynı eksiksiz yetki yolunda birleştiğinde okuyabilir. Güncel cihaz kapsamı açık AssetInstallation satırının terminalidir. Tarihsel kayıt kendi terminalini korur. Müşteri için kuruluş üyeliği, kuruluş–terminal ilişkisi ve kullanıcıya verilmiş terminal/işlem hakkı ayrı kanıtlardır.

B2.7, kayıt oluşturma kanıtını ve denetimi hazırlar. C1 bu kanıtları, somut kapsam atamalarını ve sorgu filtrelerini mevcut BusinessAccess / OperationAuthorizer zincirine bağlar. İlk C1 sürümünde bir müşteri hesabı tek kuruluşa ve en fazla bir güncel terminal kapsamına bağlıdır. Ayrı tarihsel okuma atamaları, aynı kuruluşun geçmiş terminal bağlamlarını sınırlı dönemlerle temsil edebilir.

Sağlayıcı/supplier modeli, fiziksel sahiplik, otomatik cihaz transferi ve servis sözleşmesi bu tasarımın veri yapılarında yer almaz. Audit'te oluşturan hesabın tutulması erişim hakkı üretmez. Üretimde bugün hâlâ B1.1'in kapalı adaptörleri vardır.

## 2. Current State

### 2.1 İncelenen temel

Temiz main, HEAD ve origin/main aynı `1c057810a431eec19cd3fa363a4715c0490c7abd` commit'indeydi. GitHub PR #21 **merged** durumunda, merge commit'i aynı SHA ve son kaynak commit'i `7046f40fcb6cbd7740f36a50b749a4f8833f87d2` olarak doğrulandı. Tasarım branch'i `feature/authorization-design-b2-7-c1` bu main'den açıldı.

İncelenen mimari kayıtları [ARCHITECTURE](ARCHITECTURE.md), [authentication](AUTHENTICATION_ARCHITECTURE.md), [uygulama planı](AUTH_IMPLEMENTATION_PLAN.md), [B1.1](AUTHORIZATION_B1_1.md), [erişim tasarımı](SECURITY_ACCESS_DESIGN.md), [karar sicili](SECURITY_DECISION_REGISTER.md), [B2.1](MAINTENANCE_CORE_B2_1.md), [B2.3](TERMINAL_LOCATION_TREE_B2_3.md), [B2.4](PHYSICAL_ASSET_IDENTITY_B2_4.md), [B2.5](FUNCTIONAL_POSITION_REVISIONS_B2_5.md) ve [B2.6](ASSET_INSTALLATION_HISTORY_B2_6.md) belgeleridir. AM-01–07, DD-01–07 ve iç personel sınırları da karşılaştırıldı. Aşağıdaki tespitlerde kod esas alındı.

| Gerçek kod | Bugünkü davranış | C1 sonucu |
| --- | --- | --- |
| [AccountKind](../src/MegaMaintenance.Domain/Identity/AccountKind.cs), [StoredUser](../src/MegaMaintenance.Infrastructure/Identity/StoredUser.cs) | Yalnız MegaPersonnel ve Customer sınıfları, pasif hesap varsayılanı | İş rolü, üyelik ve terminal ataması bugün bulunmuyor |
| [IdentityStorageContext](../src/MegaMaintenance.Infrastructure/Identity/IdentityStorageContext.cs) | Identity rol tabloları fiziksel olarak var, IdentityUserRole ekleme/değiştirme SaveChanges'ta reddediliyor | AspNetRoles varlığından etkin iş rolü çıkarılamaz |
| [A2 session deposu](../src/MegaMaintenance.Infrastructure/Identity/IdentityAuthenticationSessions.cs), [cookie doğrulaması](../src/MegaMaintenance.Api/Authentication/SessionCookieEvents.cs) | Her istekte DB session doğrulaması, hesap satırında FOR UPDATE, 30 dk idle / 8 saat mutlak süre, logout/deactivation iptali | A2 kontrolü bitince transaction biter, sonraki iş yazmasıyla atomik yetki iptali bugün sağlanmıyor |
| A2 LoginAsync / ValidateAsync | TwoFactorEnabled hesaba parola ile tam session vermiyor | Çalışan bir MFA giriş/kurtarma akışı yok, C1 yeni MFA şartı eklemeyecek |
| [BusinessAccess](../src/MegaMaintenance.Api/Authorization/BusinessAccessAuthorization.cs) | HTTPS, MegaSession, SessionUser ve account ID eşleşmesi, tek operation metadata, tek route GUID zorunlu | Liste ve composite tarihsel hedef için binding genişletmesi gerekiyor |
| [OperationAuthorizer](../src/MegaMaintenance.Application/Authorization/OperationAuthorizer.cs), [sözleşmeler](../src/MegaMaintenance.Application/Authorization/AuthorizationContracts.cs) | Kaynakta tek, boş olmayan OrganizationId ve TerminalId, her grant'te tam eşleşme | Paylaşılan fiziksel kaynak için gerçek kuruluş bağlamı yetki yolundan çözülecek |
| Aynı motor | Historical + SharedPhysical her hesap sınıfında reddediliyor, OwnershipVerified teknik bayrağı var | Bölüm 9'daki sınırlı fiziksel geçmiş yolu mevcut kodla açılamaz, gelecekte açık motor/sözleşme değişikliği gerekir |
| [Kapalı DI kaydı](../src/MegaMaintenance.Infrastructure/Authorization/ClosedAuthorizationRegistration.cs) | EmptyOperationCatalog ve UnavailableAuthorizationEvidenceReader bütün ortamlarda sabit | Pozitif production permission veya kaynak adaptörü bugün yok |
| [Program](../src/MegaMaintenance.Api/Program.cs) | Beş auth ve iki health endpoint'i, başlangıçta migration/seed yok | Envanter, arıza, bakım, servis veya kullanıcı yönetim endpoint'i bugün yok |
| [MaintenanceContext](../src/MegaMaintenance.Infrastructure/Persistence/MaintenanceContext.cs) | 10 iş/history DbSet'i, maintenance şeması ve ayrı migration history | İlişki/üyelik/yetki/audit deposu henüz yok |

IdentityStorageContext iki migration ve public history kullanır. MaintenanceContext altı migration ve maintenance history kullanır. Son Maintenance migration `20261117124406_AddAssetInstallationHistory`'dir. .NET SDK 10.0.404, EF Core/Identity paketleri 10.0.15, Npgsql/sağlayıcı 10.0.3, PostgreSQL ana sürümü 18 ve CI imajı 18.7 mevcut seçimlerdir. Yeni teknoloji/paket önerilmez.

### 2.2 Belge, kavramsal çizim ve kod farkları

1. Görevdeki Organization → Terminal → Location → FunctionalPosition → PhysicalAsset çizimi gezinme ve kapsam tartışmasının kavramsal gösterimidir. Kodda Organization ile Terminal bağımsızdır. FunctionalPosition yalnız TerminalId taşır. LocationId veya kalıcı PhysicalAsset bağı taşımaz. AssetInstallation zorunlu Location ve opsiyonel Position revizyonunu bağlar. C1 bu gerçek FK'ları kullanır ve yeni Location–Position FK'sı varsaymaz.
2. AssetInstallations birden çok geçmiş terminali teknik olarak temsil edebilir. Bugünkü kontrollü open yolu önceki terminal farklıysa 23514 verir. Görevdeki A→B transfer örneği gelecekte onaylanmış transferden gelen tutarlı tarih için okuma kuralını açıklar. Bu tasarım bugünkü transfer yasağını kaldırmaz.
3. PR #21'in merge öncesi düzeltmesi move'da aynı Location'ı, Position değişse de 23514 ile reddeder. [Gerçek SQL](../src/MegaMaintenance.Infrastructure/Persistence/Migrations/AddAssetInstallationHistory.Sql.cs) kayıt zamanlarını, Asset kilidini ve bu kontrolü içerir. Eski B2.6 raporundaki ilk test sayıları tarihsel kanıttır.
4. Önceki sağlayıcı ve firma üst yöneticisi bölümleri geçmiş taslaklardır. Bu görevde DA-01/02 müşteri kuruluşları için kesin, provider/supplier dışarıdadır. Eski metinler korunur ve yeni karar sicili bu kapsamı açıkça gösterir.
5. IR-04 destek ve IR-05 raporlama eski rol adaylarıdır. Bu görevde istenen IT/OT rolü için IR-04 kimliği yeniden kullanılmaz. Bölüm 8 dört MEGA rolünü açık kodlarla tanımlar.

## 3. Goals

| Hedef | Kabul ölçütü |
| --- | --- |
| Kaynak başına açıklanabilir karar | Allow sonucunda tek grant yolu, terminal, gerekiyorsa kuruluş/association ve işlem kanıtı gösterilebilir |
| DA-01 / DA-02 | Çoklu firma aynı terminali paylaşabilir, ayrılan firma güncel hakkını kaybeder, tarihsel özel kayıt bağlamı sabit kalır |
| B2.7 | Gerçek actor ve kayıt zamanı atomik kaydedilir, eski kaydın bilinmeyen oluşturanı uydurulmaz |
| IDOR ve veri sınırı | Detay, liste, arama, toplam, cursor, DTO ve yazma aynı kapsamı uygular |
| İptal | İptal commit'inden sonra yeni karar eski cookie ile Allow üretemez, yarışan yazma tanımlı sırada tamamlanır |
| Tek karar zinciri | BusinessAccess / OperationAuthorizer ortak politika değerlendirir, rol/claim-only ikinci Allow yolu kurulmaz |

## 4. Non-goals

Bu teslim yalnız dokümantasyondur. Runtime, endpoint, EF model/migration, SQL trigger, paket, seed veya ekran eklemez. Provider, Supplier, OwnerOrganization, fiziksel mülkiyet ve servis sorumluluğu tabloları önerilmez. Telemetry ve MFA geliştirmesi ertelenmiştir. Gerçek MEGA bakım/arıza/servis durum geçişleri bu belgeyle icat edilmez.

Katalogda henüz domain'i bulunmayan bakım, arıza, iş ilerleme ve servis eylemleri kapalı extension noktalarıdır. İlgili modülün onaylı iş kuralları ve veri bağlamı tamamlanınca aynı C1 sözleşmesine bağlanırlar. C1 envanter aşaması bu modüllerin endpoint'lerini açmaz.

## 5. Domain/Resource Model

| Kavram | Anlamı ve karar kaynağı |
| --- | --- |
| Physical Asset Identity | Kalıcı cihaz UUID'si, seri veya firma bağıyla değişmez |
| Physical Ownership | Ticari/fiziksel mülkiyet, C1 veri modeli için gerekmez |
| Record Creation Responsibility | Hangi doğrulanmış hesabın hangi iş bağlamında kaydı oluşturduğu |
| Service Responsibility | Servis işi/sözleşmesi/görevlendirmesi, ayrıca onaylanacak domain |
| Authorization | Hesabın belirli anda belirli kaynak/alan/işlem üzerindeki geçerli hakkı |

CreatedBy audit kanıtıdır. Aynı hesabın yarattığı kayda daha sonra erişebilmesi de güncel C1 koşullarını gerektirir. Atanmış iş ve role ilişkin etiket de ancak açık kapsam/permission satırının kaynağı olduğunda dikkate alınır. Fiziksel veya servis sahipliği alanından implicit Allow üretilmez.

`ResourceReference` gelecekte typed bir Application value object olacaktır. Tekil kimlikler için kind + UUID, Location/Position revizyonu için terminal + ID + RevisionNumber, Location kesiti için terminal + LocationId + TreeVersion taşır. İstemci bu anahtarları seçebilir. Anahtarın gerçek sınıfı ve bütün bileşenlerinin aynı kayıt bağlamına ait olması DB'den doğrulanır. ResourceKind endpoint kataloğundan gelir.

## 6. Organization/Terminal Model

OrganizationTerminalAssociation müşteri kuruluşunun terminalle iş ilişkisinin bir dönemini temsil eder. Aynı terminalde X/Y/Z dönemleri örtüşebilir. Aynı kuruluş/terminal çiftinin dönemleri örtüşemez. Yeniden ilişki kurulursa yeni association kimliği açılır. Önceki satırdaki kuruluş/terminal veya başlangıç değiştirilmez.

Bütün aralıklar UTC ve **[başlangıç, bitiş)** biçimindedir. NULL bitiş açık uçtur. Kuruluş ayrılığı terminal ilişkisinin kapanışını ve o association'a dayanan current veri erişimlerinin etkisizleşmesini aynı transaction'da kesinleştirir. Historical grant otomatik oluşturulmaz. Firma Y'nin yeni ilişkisi X'in özel kayıtlarını yeniden etiketlemez. Personelin ayrı authorization-manage kontrol düzlemi bölüm 8.2'deki açık sınırla değerlendirilir; müşteri/veri erişimini sürdürmez.

`RecordedAtUtc` DB kayıt anıdır. `ValidFromUtc/ValidUntilUtc` doğrulanmış iş ilişkisi dönemidir. İlk veri hazırlığında yalnız bugünkü ilişki biliniyorsa başlangıç gözlem anıdır. Bilinmeyen geçmiş için Ocak başlangıcı yazılmaz. Geçmiş ilişki tarihleri yalnız yetkili ve denetlenen kayıt, kaynak dayanağı ve açık tarihsel veri kabulüyle kullanılabilir. Eski belirsiz ilişki güncel üyelikten türetilmez.

## 7. Account Scope

İlk C1 sürümü bir Customer hesabını yaşamı boyunca tek Organization'a bağlar. AccountOrganizationMembership ayrı satırdır ve aktiflik/iptal geçmişini taşır. Kuruluş değişikliği için ayrı Customer hesabı açılır. Aynı kişinin Customer ve MegaPersonnel bağlamları ayrı hesap/oturumdur. Kişi birleştirme veya otomatik çoklu kuruluş seçici eklenmez.

TerminalManager ve TerminalEmployee için en fazla bir iptal edilmemiş current AccountTerminalGrant vardır. Süresi bitmiş satır yeni atama öncesi denetimli biçimde kapatılır. Historical grant'ler ayrı mode ile farklı eski terminalleri kapsayabilir. Bir current grant hiçbir historical hakkı otomatik içermez.

MEGA personeli birden çok somut terminale atanabilir. Her atama tek terminal ve tek kapsam türünü taşır. Personelin OrganizationPrivate kaydı okuyabilmesi için atama o kuruluşu da açıkça içerir. Paylaşılan envanter veya MegaInternal veri için `ScopeKind=Terminal` ve OrganizationId NULL kullanılabilir. Bu kombinasyon yalnız MegaPersonnel için tanımlıdır. NULL terminal veya bilinmeyen scope kind reddedilir.

Bir hesapta ilk sürümde tek aktif iş rolü vardır. Bu rol bütün etkin terminal grant'lerinde aynı olmalıdır. Rol değişikliği tüm eski terminal/permission yollarını atomik iptal eder, yeni somut atamalar ayrı ayrı oluşturulur. Rol ve kapsamların farklı satırlardan birleştirilmesi yasaktır.

## 8. Role/Permission Model

Role kodları static enum, Permission kodları sürümlenmiş static katalog, rolün alabileceği azami permission kümesi static policy olur. Role/Permission/RolePermission için yeni katalog tabloları önerilmez. Her etkili işlem ayrıca AccountPermissionGrant satırı gerektirir. Role uygunluk tek başına atama değildir. AspNetUserRoles iş rolü deposu olarak açılmaz.

| Rol kodu | Alabileceği azami kapsam ve eylem ailesi | Devir sınırı |
| --- | --- | --- |
| Customer.TerminalManager | Tek current OrganizationTerminal, açık read izinleri ve onaylı müşteri işlemleri | Aynı kuruluş/terminalde önceden atanmış Employee'ye yalnız delegable güvenli izinler |
| Customer.TerminalEmployee | Aynı tek-terminal sınırı, kendisine atanmış izinler | PermissionGrant, role ve terminal yönetimi kapalı |
| Mega.Admin | Açık somut terminal atamalarında account/scope/permission yönetimi, ayrıca verilmişse veri okuma | Kendi hakkını genişletemez, başka Admin üretmesi runtime'da kapalı |
| Mega.TechnicalCoordinator | Atanmış terminal/kuruluşlarda teknik veri ve ayrı izinle sınırlı görev erişimi yönetimi | Kendi canlı işlem/kapsamının alt kümesi, Admin rolü ve root yetki veremez |
| Mega.FieldTechnicalService | Atanmış terminalde envanter, private iş için ayrıca kuruluş ve gerekirse SingleRecord selector | Kullanıcı/rol/terminal yönetimi kapalı |
| Mega.ItOt | Atanmış terminalde açık teknik işlemler, ayrı permission ile iç teknik görünüm | Müşteri/rol yönetimi ve geniş veri erişimi türemez |

İç not okuma/yazma ayrı permission'lar olur. Yukarıdaki MEGA rolleri için ancak somut atamayla seçilebilir. Customer için role policy bu permission'ları koşulsuz reddeder. Müşteriyle paylaşılan servis açıklaması ayrı kayıt/alan projeksiyonudur. İç not, tanılama, security bilgisi ve bunların count/snippet/attachment ilişkileri müşteri sorgusuna girmez.

### 8.1 Katalog sözleşmesi

| OperationKey adayı | Mode / hedef | Customer yönetici devri |
| --- | --- | --- |
| customer.inventory.read | Current, Terminal/Location/Position/PhysicalAsset güncel projeksiyonu | Açık MayDelegate ile Employee'ye verilebilir |
| customer.inventory.history.read | Historical, association'a bağlı fiziksel as-of kesiti | Kapalı, ayrı MEGA yönetim ataması gerekir |
| customer.records.history.read | Historical, OrganizationPrivate kayıt/revizyon | Kapalı, ilgili modül onayı ve ayrı atama gerekir |
| customer.employee.permissions.manage | Current, aynı kuruluş/terminal Employee hedefi | Bu yönetim izni devredilemez |
| personnel.inventory.read / personnel.inventory.history.read | Current / Historical, somut terminal ve gerekirse kuruluş | Müşteri devri kapalı |
| personnel.inventory.write | Current, onaylı envanter komutu ve parent terminal | Müşteri devri kapalı |
| personnel.authorization.manage | Current, açık hedef terminal/kuruluş ve hedef hesap sınırı | Root Admin verme ve self-escalation kapalı |
| personnel.internal-notes.read / personnel.internal-notes.write | Ayrı MegaInternal işlemleri | Customer daima ret |

Her key için tek AccountKind korunur. Somut operation katalog kaydı action, resource kinds, visibility, mode, projection ve delegable bayrağını birlikte tanımlar. `Inventory.Edit` gibi geniş etiketten otomatik alt işlem türetilmez. Envanter yazması Location rename, Position revision, Installation open/close/move/replace için ayrı sunucu operation tanımlarına ayrılır. Tek `write` ailesi tek başına bütün komutları açmaz.

İlk katalogda `personnel.inventory.write` çalıştırılabilir key değildir. Ayrı current komutları `personnel.location.create`, `personnel.location.rename`, `personnel.location.reparent`, `personnel.position.create`, `personnel.position.revise`, `personnel.asset.create-and-install`, `personnel.installation.open`, `personnel.installation.close`, `personnel.installation.move` ve `personnel.installation.replace` olur. Her biri SharedPhysical hedefte Admin/TechnicalCoordinator/FieldTechnicalService/ItOt için yalnız rol uygunluğu sağlar; açık permission ayrıca zorunludur. Location create ve asset create-and-install ParentCreate, diğer komutlar gerçek terminali çözülen tekil hedef kullanır. Open konumu bilinmeyen mevcut asset için ilk C1'de kapalı kalır; son terminalden izin türetilmez. Delete, cross-terminal transfer ve metadata düzeltme key'i yoktur.

Current/history inventory read bütün ilgili hesap sınıfı rollerinde seçilebilir. `customer.employee.permissions.manage` yalnız Manager'a, `personnel.authorization.manage` yalnız Admin/TechnicalCoordinator'a atanabilir. Internal-notes key'leri yalnız dört personel rolünde seçilebilir ve ilgili modül açılana kadar katalog dışıdır. Customer history key'leri Manager/Employee için seçilebilir fakat Manager tarafından devredilemez. Yönetim izni veri okuma izni değildir. İlk açık müşteri devir allowlist'i yalnız `customer.inventory.read` olur.

Bakım, Fault ve WorkProgress read/create işlemleri aynı desenin kapalı katalog adaylarıdır. Kaydın alanları ve izinli iş geçişleri kendi modül onayından sonra tek tek tanımlanır. Bugün olmayan business kurallarına rol matrisiyle izin verilmez.

### 8.2 Atama ve devir

Manager hesabı hedef Employee hesabını, üyeliğini, current terminal grant'ini, kendi MayDelegate iznini ve canlı source permission'ını aynı transaction'da doğrular. Verilecek permission hem static delegable listede hem Manager'ın kendi kullanım kümesinde olmalıdır. Hedef ve source aynı Organization/Terminal/association'a bağlıdır. Çalışan kendi hesabına veya başkasına atama yapamaz. Manager hesap oluşturmaz, üyelik/rol/current terminal/historical grant atamaz.

Employee izni tek source permission'a bağlanır. Aktif scope + operation + selector başına tek kaynak vardır. Source Manager'ın permission'ı, terminal grant'i, üyeliği veya hesabı etkisizleşince bağlı Employee yolu da canlı değerlendirmede kapanır. Manager çıkışı yalnız session logout ise verilmiş izin sürer. Hesap pasifleştirme veya source yetkisinin iptali bağlı yolu kapatır.

Admin root yetkisi yalnız daha sonra ayrıca onaylanacak kontrollü operator bootstrap kaynağıyla açılabilir. Runtime başka Admin veya kendi root hakkını üretemez. Teknik Coordinator yalnız kendisine açıkça devretme yetkisi verilmiş teknik kapsamda Field/IT-OT alt ataması yapabilir. Authority source zinciri döngüsüzdür. Operator → Admin → hedef grant ve izinli Manager/Coordinator → alt hedef zinciri dışında yeni devir derinliği kabul edilmez.

AdministrativeAssignment kaynağı, issuer'ın aynı hedef kapsamındaki canlı `personnel.authorization.manage` permission'ıdır. Admin bununla Customer Manager/Employee ve Coordinator/Field/ItOt atayabilir; kendisini veya başka Admin'i yetkilendiremez. Coordinator yalnız Field/ItOt alt ataması yapabilir ve verdiği her veri izni için kendi aynı-operation `MayDelegate` kaynağı da gerekir. CustomerDelegation için Manager'ın aynı-operation `MayDelegate` permission'ı ve ayrı employee-manage permission'ı birlikte canlı kalmalıdır. AccountPermissionGrant bu iki dayanağı ayrı FK'larla tutar. Bu kaynaklardan biri iptal edilirse verilmiş yol kapanır. Admin'in veri okuması olmadan kapsam yönetebilmesi yalnız bu açık AdministrativeAssignment kuralından gelir; audit satırı tek başına authority değildir.

Manage operation selector'ı ilk sürümde yalnız somut kapsamdaki TerminalAll'dır. Hedef hesap/üyelik/rol yine komutta ayrıca doğrulanır. Devirde veri selector'ı aynı-operation kaynağın alt kümesi, hedef kapsam ise manage kaynağın kapsamıyla aynıdır; farklı resource kind'lar arasında selector eşitliği aranmaz. Personel manage key'i MegaInternal kontrol işlemidir. OrganizationTerminal manage grant'inde association referansı korunur fakat geçmiş hak atama/iptali için association'ın bugün aktif olması gerekmez. Customer current veri yolu kapanır; açık ve canlı personel yönetim yolu eski association'a yalnız sınırlı Historical grant atayabilir. Bu yol kapalı association'a current veri hakkı üretemez. Yönetim kaynağı ve historical veri penceresi farklı koşullardır; source'un current mode'u hedefin historical mode'unu otomatik reddetmez.

## 9. Current vs Historical Authorization

### 9.1 Güncel yol

`u` hesap, `o` kuruluş, `t` terminal, `a` işlem, `r` kaynak, `n` karar zamanı olsun. Customer için aşağıdaki koşulların tamamı tek authority path'te bulunmalıdır.

```text
AllowCurrent(u,a,r,n) =
  ValidAccountAndSession(u,n)
  AND KnownOperation(a, Customer, Current, Visibility(r))
  AND ActiveMembership(u,o,n)
  AND ActiveAssociation(o,t,n)
  AND ResolveCurrentTerminal(r) = t
  AND LiveTerminalGrant(u,o,t,Current,n)
  AND LivePermissionOnThatGrant(u,a,r,n)
  AND LiveAuthoritySourceChain(u,a,r,n)
  AND AllowedProjection(a,r)
```

MegaPersonnel yolu account kind ve role policy ile ayrı değerlendirilir. TerminalShared/MegaInternal için somut terminal grant yeterli scope türüdür. OrganizationPrivate için gerçek kaydın OrganizationId'siyle eşleşen OrganizationTerminal grant zorunludur. Eşleşen terminal tek başına başka kuruluşun özel kaydını açmaz.

### 9.2 Kuruluşa özel tarihsel kayıt

Private kaydın `BusinessOrganizationId`, `OriginTerminalId`, `AssociationId`, `RecordedAtUtc`, visibility ve revision bağı oluşturulurken sunucuda sabitlenir. Müşterinin mevcut kuruluş üyeliği aktif, ayrı Historical grant'i geçerli ve kaydın özgün kuruluş/association'ı bu grant ile aynı olmalıdır. İzin verilen record/revision zamanları hem association dönemi hem grant'in historical window'u içinde olmalıdır. Eski verinin kendi kaynak bağlamı yoksa erişim kapalıdır.

Geçmiş okuma yeni veya güncel yazma yetkisi vermez. Yeni firmanın current grant'i eski firmanın özel satırını açmaz. Geçmişe tarih verilmiş bir EffectiveAt değeri yetki dönemi kanıtı sayılmaz. İlk sürümde geç giriş ve tarihsel düzeltme yazması kapalıdır.

### 9.3 Paylaşılan fiziksel geçmiş

Bu tasarım **ayrı ve sınırlı bir C1 yolu** önerir. Visibility SharedPhysical olarak kalır. Kaynak uydurma bir OrganizationPrivate sınıfına taşınmaz. Historical grant açıkça bir OrganizationTerminalAssociation kimliği ve historical window içerir. Tarihsel physical read, bu ilişkinin izinli as-of kesitini döndürür. B1.1'in bugünkü blanket ret koşulu ancak bu typed basis, sorgu sınırı ve testlerle birlikte gelecekte genişletilebilir.

Bu association zorunluluğu Customer'ın `AssociationSnapshotBasis` kanıtıdır. MegaPersonnel'in açık Terminal scope Historical grant'i `TerminalSnapshotBasis` kullanır; aynı finite window, permission, canlı source zinciri ve field projection koşulları geçerlidir, müşteri association'ı uydurulmaz. Personelin OrganizationTerminal private history yolu ise özgün association'ı bölüm 9.2 gibi eşleştirir. İki basis de aynı OperationAuthorizer içinde tagged veri türüdür.

`h=asOfUtc` istemcinin istediği kesittir. Sunucu `h <= n` ve Customer için `h ∈ grantWindow ∩ associationPeriod`, Personnel TerminalSnapshotBasis için `h ∈ grantWindow` koşullarını doğrular. Snapshot'ta Installation, `OpenedRecordedAtUtc <= h` ve `(ClosedRecordedAtUtc IS NULL veya h < ClosedRecordedAtUtc)` şartıyla o terminalde kaydedilmiş ilişkidir. Böylece cihazın güncel terminali ayrıca kullanılmadan eski konumu çözülebilir.

Her tarihsel event alanı ayrıca window'a bağlıdır. X'in hakkı Haziran sonunda bitmişse Ağustos kapanışı gösterilmez. Gerçek current IsOpen, sonraki terminal, sonraki InstallationNumber, toplam cihaz ömrü ve gelecekteki Position tag'i yanıta eklenmez. Snapshot yalnız `h` anına göre kaydedilmiş durum verir. Açılış window öncesiyse açılış zamanı da gizlenir. Fiziksel olay tarihleri bilinmiyorsa bu tarihlerin yerine recording zamanı konmaz.

İlk tarihsel inventory listesi terminal + as-of snapshot listesi olur. Serbest bütün-cihaz yaşam döngüsü/timeline uçları kapalıdır. Özel kayıtlar bölüm 9.2 yolunu kullanır. Bir grant'in physical snapshot hakkı private servis geçmişi açmaz.

İlk historical inventory projection'ı, `h` anında kayıt zamanına göre mevcut Installation kimliklerini ve bu Installation'ın **açılışta sabitlenmiş** Location/Position kesitini gösterir. Location yolu OpenedTreeVersion'dan, Position adı/tag'i PositionRevisionNumber'dan çözülür. Bu alanlar "kurulum açılış kesiti" olarak adlandırılır; `h` anındaki bütün terminal ağacı veya sonradan değişmiş tag görüntüsü olarak sunulmaz. Window öncesinden süren bir kurulumun bu sabit bağlamı okunabilir, window dışı olay tarihleri/actor/revizyon sırası gösterilmez. `h`, kayıt zamanına göre tarihsel seçimdir; gerçek fiziksel olay zamanı veya o tarihte HTTP isteğine görünmüş commit snapshot'ı olduğu iddia edilmez. Bağımsız as-of terminal ağacı ayrı katalog/projection tasarımı olmadan açılmaz.

## 10. AssetInstallation Authorization

| Resource | Sunucuda terminal ve kayıt bağlamı çözümü |
| --- | --- |
| Organization | Aktif üyelik kendi kuruluşu belirtir, bunun üstüne ilgili terminal/association ve operation yolu gerekir. İlk C1'de bağımsız kuruluş CRUD/global dizin kapalı, kuruluş özeti yalnız yetkili terminal bağlamında okunur |
| Terminal | Gerçek Terminal.Id, Customer için server membership'ten seçilen kuruluşun association'ı, Personnel için somut terminal grant |
| Location | Locations.TerminalId ve parent zincirindeki bütün düğümlerin aynı terminalde olması |
| FunctionalPosition | FunctionalPositions.TerminalId. Location veya tag metninden kapsam çıkarılmaz |
| PhysicalAsset Current | AssetId için tek açık AssetInstallation, onun TerminalId'si. Sıfır açıksa güncel müşteri/personel terminal yolu ret. Son bilinen terminal ve CreatedBy fallback değildir |
| AssetInstallation / tarihsel asset görünümü | Satırdaki değişmez TerminalId + AssetId + kendi tarihi ve historical basis. Header'ın güncel kurulumu kullanılmaz |
| Location/Position revizyonu | Tam composite anahtar, gerçek kaynak terminali ve izinli historical kesit |
| Maintenance / Fault / Service / WorkProgress | İlgili domain satırının değişmez OriginTerminalId + BusinessOrganizationId/visibility + association/revision bağlamı. Bu alanlar olmayan modülün adaptörü kapalı kalır |

Güncel inventory okuması current Location yolu ve current Position revizyonunu kullanır. Tarihsel Installation görünümü kendi OpenedTreeVersion ve PositionRevisionNumber değerlerine bağlıdır. Yeni tag ve rename/reparent eski kayıt referansını değiştirmez. Kaynak bir terminalden diğerine geçtiğinde yeni terminale ait ayrı grant gerekir.

Mevcut B2.6 kuralları ayrıca uygulanır. Move aynı terminalde farklı Location gerektirir, cross-terminal transfer reddedilir, replacement iki ayrı Asset kimliğini korur. C1 izin kararı bu DB invariant'larını aşmaz. İlk C1'de konumu bilinmeyen bağımsız cihaz için named/global grant workflow'u açılmaz. Terminal altında yeni cihaz oluşturma ve ilk kurulum, önceden yetkilendirilmiş parent Terminal bağlamında tek işlem olarak ayrıca uygulanabilir. Yarım kayıt veya sahte kurulum üretilemez.

## 11. BusinessAccess Integration

### 11.1 Tek motor ve gerekli gelecekteki değişiklikler

API BusinessAccess named policy ve açık `context.Fail()` veto semantiği korunur. C1 aynı OperationAuthorizer'ı genişletir. Yeni bir Allow middleware'i veya rol-only bypass kurulmaz. Aşağıdaki değişiklikler gelecekteki C1 implementation PR'ına aittir. Bu design PR'ında uygulanmazlar.

| Mevcut sınır | Planlanan sözleşme |
| --- | --- |
| AuthorizationRequest tek ResourceId taşır | Trusted metadata'dan türü belirlenen SingleResource / ParentCreate / Collection / HistoricalSnapshot hedefi |
| ReadAsync(userId,resourceId) | Operation, typed target, doğrulanmış session ve aynı transaction'ı alan evidence isteği |
| Kaynakta zorunlu tek OrganizationId | ResourceScope tagged türü. Shared physical kaynağın gerçek terminali ve her yetki yolunun kendi kuruluşu ayrı alanlar |
| OwnershipVerified bool | Fiziksel ownership çağrışımı taşımayan typed RecordContext / AssociationSnapshot / TerminalSnapshot basis. Gerçek FK/dönem sorgusundan oluşturulur |
| Historical SharedPhysical blanket ret | Yalnız bölüm 9.3 koşullarına sahip belirli operation/projection için izinli branch. Eksik/forged basis yine ret |
| Handler tek route GUID bekler | Metadata'ya göre typed hedef çözümü, liste için parent veya collection binding |
| BusinessAccess retleri bugünkü 403 | Kaynak retlerinde genel 404, action-neutral yönetim retlerinde 403, bağımlılık arızasında 503 eşlemesi |

Public SessionUser(Id,UserName) ve cookie'ye permission eklenmez. API, mevcut iç SessionClaim'den session ID'yi A2 doğrulamasından sonra alır. C1 transaction'ında tekrar DB session kontrolü yapar. EvidenceReader, HTTP'den OwnershipVerified, AccessBasisVerified, actor veya SourceVerified kabul etmez. Operation ve projection istemci girdisi değildir.

### 11.2 Katmanlar

| Katman | Gelecekteki sorumluluk |
| --- | --- |
| Domain | ScopeKind, ResourceReference, role/permission kavramları, dönem ve immutable kayıt bağlamı. HTTP/EF bağımlılığı yok |
| Application | Aynı OperationAuthorizer, policy katalog sözleşmesi, tam authority path, use-case transaction sözleşmesi, grant/delegation ve query scope kararı |
| Infrastructure | EF/PostgreSQL joins, aynı connection/transaction'a bağlı iki context, A2 session yeniden kontrolü, kilitler, DB zamanı, audit ve dar mutation facade'ları |
| API | Mevcut authentication → BusinessAccess entegrasyonu, metadata/route binding, CSRF, cevap projection ve 401/403/404/503 eşlemesi |

Authentication A2'nin kendi transaction'ını bitirir. Gelecekte BusinessAccess çalışmadan önce başlayan operation unit of work, authorization ve endpoint'in DB işini aynı transaction'a almalıdır. Başarı cevabı commit'ten önce başlatılmaz. Bunun için API transaction/result entegrasyonu gerekir. Bu katman yalnız işlem ömrünü yönetir, ikinci izin motoru oluşturmaz.

## 12. IDOR Protection

Opaque UUID yetki değildir. Route, query, body ve ilişkili bütün foreign key'ler sunucuda gerçek scope ile eşleştirilir. `/terminals/A/locations/B` içinde B başka terminale aitse kayıt dönmez. AssetId ile InstallationId aynı cihaza ait olmalıdır. Yeni parent/Location/Position ve create hedefi de ayrı doğrulanır.

| Durum | Gelecekteki HTTP sonucu |
| --- | --- |
| Eksik/geçersiz/iptal session | 401, redirect yok |
| Kimliği doğrulanmış, kaynak yok veya kaynağa/eyleme erişim yok | Aynı genel 404 gövdesi |
| Kaynak araması yapmayan yetki yönetimi komutunda action yetkisi yok | Genel 403 |
| GUID/timestamp/sayfa parametresi biçimsel olarak geçersiz | Kaynak sorgusundan bağımsız 400 |
| Authorization deposu/transaction/audit kullanılamıyor | Genel 503, Allow yok |
| Yetkili kapsamda, geçerli iş önkoşulu yarışta değişmiş | 409, yalnız görülebilir hedef için genel stale sonucu |

Kaynak sorgusu authorized predicate ile yapılır. Önce var mı sorgusu ve sonra ayrı yetki ret mesajı üretilmez. Müşteri yanıtında iç reason, gizli scope, başka terminal adı veya unauthorized ID bulunmaz. Başarılı ve hatalı iş yanıtları `Cache-Control: no-store` kullanır. Mutlak sabit süre garantisi verilmez, aynı cevap şekli ve sınırlı sorgu yolu kullanılır. 404 seçimi HTTP standardının gizleme seçeneğidir. [RFC 9110 §15.5.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-15.5.4).

## 13. List/Query Authorization

Infrastructure yetkili satır kümesini predicate ile kurar. `WHERE authorized-path EXISTS` ve business filter aynı sorgudadır. Projection, COUNT, DISTINCT, ORDER BY ve pagination bu kümeye uygulanır. Önce bütün satırları materialize edip Application/React'te eleme kabul edilmez.

```text
CurrentCustomerAssets(u, filter, n) =
  PhysicalAssets JOIN open AssetInstallations
  WHERE EXISTS complete live membership/association/terminal/permission path for u
    AND target asset matches that permission's selector
    AND filter is satisfied
  SELECT approved current inventory fields
```

OrganizationPrivate sorgu, gerçek kaydın BusinessOrganizationId/AssociationId/OriginTerminalId alanlarını aynı path ile eşleştirir. SharedPhysical kaynağa OrganizationId yazıp ownership üretmez. Bir grant'in operation'ı başka grant'in terminaliyle birleştirilmez. Birden fazla somut grant varsa sonuç bağımsız tam yolların birleşimidir.

Global listede `?terminalId=B` yalnız filtre olarak yetkili kümeyle kesişir. B yetkisiz veya yoksa 200 ve boş liste/0 authorized total döner. `/terminals/B/assets` gibi hedefli parent rotası önce B kapsamını doğrular ve yetkisiz/yok parent için 404 verir. Hiçbir canlı operation yolu olmayan hesap collection isteğinde kaynak sorgulamadan 403 alır.

Sayfa boyutu 1–100, sort allowlist ve keyset cursor uygulanır. Cursor mevcut Data Protection altyapısıyla account, operation, filter hash, historical as-of, son sort key ve policy sürümüne bağlanır. Cursor yeni istekte DB haklarını tekrar kontrol ettirir. Authority token olarak kabul edilmez. Count ve cursor üretimi unauthorized alanları veya global sıra numaralarını kullanmaz.

İlk müşteri current projection'ı AssetId/DisplayName, current Location ID/yolu ve varsa current Position adı/tag'i ile sınırlıdır. SerialNumber, oluşturma/kapanış zamanları, InstallationNumber, audit actor ve iç metadata başlangıç projeksiyonunda yer almaz. Bu en az veri seçimi genişletilecekse katalog/projection kararı ayrıca incelenir. Historical projection bölüm 9.3'ün as-of alanlarını kullanır. Private/internal tablolar müşteri query graph'ına alınmaz. Endpoint'ler dar DTO alanlarını kabul eder, `internalNote`, role, permission veya context overposting isteğin tamamını 400 ile reddeder.

## 14. Revocation

### 14.1 Görünürlük ve session

Session oturum kanıtıdır. Permission cache veya yetki snapshot'ı cookie'ye yazılmaz. Her karar primary PostgreSQL'den güncel üyelik, association, grant ve source zincirini okur. Session süresi devam ederken tek permission iptal edilirse kullanıcı oturumda kalabilir, o işlem reddedilir. Account deactivation ve logout mevcut A2 session etkilerini korur. MFA eklenmez.

İlk C1'de pozitif authorization cache, replica üzerinden authority okuma veya TTL ile iptal geciktirme yoktur. Multi-instance aynı primary DB ve aynı policy sürümünü kullanır. İleride cache ayrı tasarım ve revoke/sürüm testleri gerektirir. Policy/katalog değişiminde eski instance'lar drain edilir, kaldırılan grant'ler DB'de iptal edilir ve karışık policy sürümüyle yetki yazması açılmaz.

### 14.2 Transaction ve kilit sözleşmesi

İlk A2 kontrolünden sonra Application operation unit of work açılır. İzinli karar ve iş sorgusu/yazması aynı DB connection/transaction'ındadır. İki DbContext'in aynı connection ve transaction'ı paylaşması Infrastructure'da uygulanacaktır. Normal sorgu/installation READ COMMITTED kullanır. Location yazması mevcut SERIALIZABLE zorunluluğunu kullanır. Ortada isolation değiştirilmez.

Kilit sırası aşağıdadır. İlk locator okumaları yalnız hangi satırların kilitleneceğini bulur, Allow üretmez. Kaynak ve path bütün kilitlerden sonra tekrar doğrulanır.

1. Etkilenen actor, hedef ve source issuer AspNetUsers satırları UUID sırasıyla. Veri işleminde SHARE, hesap/yetki değişiminde ilgili hedefte UPDATE. Mevcut A2 hesap-önce sırasına uyulur.
2. Gerçek actor UserSession, üyelik satırları, association satırları, AccountTerminalGrant ve AccountPermissionGrant/source satırları kendi gruplarında deterministik ID sırasıyla SHARE. İptal eden komut ilgili satırı UPDATE kilitler.
3. Gereken Asset advisory lock'ları UUID sırasıyla, aynı B2.6 bigint anahtar hesabıyla. Current asset okuması shared, mutation mevcut exclusive kilidi kullanır.
4. Mevcut history head ve Position kilitleri B2.6'nın Asset → head → Position sırasını korur. Location writer kendi SERIALIZABLE protokolünü korur.
5. Scope, source zinciri, gerçek güncel Installation ve validity tekrar okunur. Locator'ın terminali değişmişse stale bilgiyle devam edilmez. Yetkili yeniden çözüm mümkün değilse ret, retry yeni transaction/karar gerektirir.

Yeni grant/üyelik oluşturma da hedef hesabı UPDATE kilitlediğinden mevcut satırın yokluğu yetki yaratma yarışını açmaz. Binding alanları immutable, grant revoke/association end UPDATE'dir. SERIALIZABLE eski snapshot güncellenmiş proof satırını kilitlerken 40001 alabilir. Bu hata ret/rollback'tir. Eski görünümden Allow için devam edilmez. Çoklu ters kilitler 40P01 üretebilir, bütün işlem yeniden değerlendirilir.

Revoke önce kilidi alıp commit ederse bekleyen karar iptali görür veya serialization hatasıyla kapanır. İşlem önce gerekli SHARE kilitlerini alırsa revoke onun commit/rollback'ini bekler. Revoke tamamlandı diye raporlandıktan sonra o eski yazma ayrıca commit edemez. Bütün kaynakları birleştirerek gecikmiş yeniden Allow üretilemez.

Validity/expiry DB karar zamanında ve son iş komutundan hemen önce kontrol edilir. Saat temelli süre sonu ile DB commit'in fiziksel anını eşitleyen bir garanti ileri sürülmez. Son komutu süre bitmeden yetkili tamamlanmış bir transaction kısa süre sonra commit edebilir. Yeni karar süresi bitmiş hakla başlayamaz. Uzun/askıda transaction'lar server deadline ve DB timeout ile iptal edilir, süreleri yük testinde belirlenir.

Read cevabı transaction içinde materialize edilip audit edildikten sonra commit edilir. Commit'ten sonra revoke olmuşsa ağdaki daha önce yetkili buffer geri alınamaz. Yeni istek tekrar doğrulanır. İlk C1'de uzun stream/export yoktur. Sonraki chunk bazlı akış ayrı iptal tasarımı gerektirir.

## 15. Audit and B2.7 Record Responsibility

### 15.1 Oluşturma ve doğrulama kanıtı

RecordResponsibilities ayrı append-only sidecar'dır. Mevcut PhysicalAsset/Location/Position kimliklerine owner alanı eklenmez. Yeni kayıt için CreatedByAccountId, gerçek A2 session'dan sunucuda elde edilir ve aynı transaction'da account/session ile tekrar doğrulanır. Request body actor/role/CreatedAt/VerifiedBy alanları kabul edilmez. DB current_user yalnız teknik rolü belirtir. Teknik SQL hesabı insan actor yerine yazılmaz.

CreatedRecordedAtUtc DB kayıt zamanıdır. Gerçek saha zamanı ayrı kavramdır. Fault modülü geldiğinde bildirilen kişi ile kaydı giren account ayrı tutulacaktır. CreatedBy başka kuruluşa geçirilmez. Account/organization/terminal iptali audit'i silmez. Actor FK silme davranışı RESTRICT, hesap lifecycle'ı soft deactivation'dır.

Eski kayıtlar B2.7 kurulumunda yazmalar durdurulup sabit legacy kümesi olarak gözlenir. Bunlar `OriginKind=LegacyObservation`, CreatedByAccountId NULL ve gerçek ObservedAtUtc ile kaydedilir. Varsa eski kayıt timestamp'i kaynak kayıt zamanı olarak aynen tutulur. Actor/verification/olay tarihi tahmin edilmez. Sonradan sidecar'ı eksik yeni kayıt legacy sayılmaz, integrity hatasıdır. LocationRevisions.ActorUserId NULL-only kuralı eski kullanıcıyla doldurulmaz, yeni kanıt sidecar'da kalır.

VerifiedBy/VerifiedAt yalnız belirli bir VerificationKind, tam subject revision ve onaylı doğrulama yetkisi olduğunda anlam kazanabilir. İlk B2.7/C1, genel bir Verified=true veya doğrulama butonu açmaz. Bu metadata için yeni tablo henüz gerekmez. Gelecekte onaylı modül doğrulaması append-only AuditEvent/typed verification record ile bağlanır. Şu anda bütün kayıtlar otomatik doğrulanmış olarak sunulamaz.

### 15.2 Audit düzeyleri

| Olay ailesi | Kaydedilen asgari kanıt | Arıza davranışı |
| --- | --- | --- |
| Grant/revoke, terminal atama, role change, association değişimi | Actor, hedef, tam scope, operation, kaynak grant/audit ID, reason code, eski/yeni grant kimlikleri, DB zamanı, sonuç | İş değişikliği ve audit aynı transaction, audit yoksa rollback |
| Envanter veya iş kaydı mutation | Actor, typed resource reference/revision, scope ve immutable responsibility bağı | Aynı transaction, eksik provenance/audit varsa commit yok |
| Hassas bakım/iç not okuma ve audit inceleme | Actor, operation, tekil kayıt anahtarı, scope, amaç/reason code, karar | Kayıt içeriği loglanmaz, audit başarısızsa cevap verilmez |
| Normal fiziksel inventory detay/liste | İstek başına actor, operation, scope özeti/hash, yetkili sonuç sayısı ve correlation ID | İlk C1'de audit zorunlu, başarısızsa 503. Liste başına olay, bütün ID'ler veya içerik dump'ı yok |
| Red/IDOR/override girişimi | Güvenilir actor varsa ID, güvenli reason code, operation ve hassas olmayan hedef hash'i | Ret sürer. Başarısız business transaction geri alındıktan sonra ayrı kısıtlı denial sink'i denenir |

Audit, parola, cookie, CSRF değeri, ham session ID, token, connection string, müşteri özel metni veya internal note/diagnostic içeriğini saklamaz. Gerçek runtime işlemlerinin correlation değeri için bağımsız rastgele `CorrelationId` üretimi zorunludur; aynı işlem içindeki ilişkili audit olayları bu değeri paylaşabilir. Runtime üretimi değişmez.

Yalnız B2.7 kurulumundaki sabit legacy snapshot için [19 Kasım 2026 tarihli DA-B27-01](SECURITY_DECISION_REGISTER.md#da-b27-01-legacy-correlationid-baseline) istisnası geçerlidir. `OriginKind=LegacyObservation` kayıtlarıyla ilişkili snapshot audit olaylarının mevcut deterministik `CorrelationId` değeri tarihsel veri aktarım grubunu temsil eder; aynı veritabanındaki legacy kayıtların bunu paylaşması kabul edilir. Bu değer tekil HTTP isteği, kullanıcı oturumu, yetkilendirme kanıtı veya benzersiz işlem kimliği değildir. Gelecekteki audit ve yetkilendirme işlemleri bu istisnayı kullanamaz; sonradan oluşan runtime kayıtları legacy sayılamaz. Mevcut legacy değerleri ve append-only geçmiş yeniden yazılmaz; eski kayıtların actor, tarih veya doğrulama bilgileri uydurulmaz.

Audit okuma ayrı somut kapsamlı permission gerektirir. Müşteri portalı audit deposuna erişmez. Otomatik purge bu ilk tasarımda kapalıdır, saklama süresi ve işletim kapasitesi production önkoşuludur. [OWASP Logging](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html).

Admin override/break-glass ilk C1'de kapalıdır. Geniş Admin ihtiyacı somut terminal grant'lerinin açık listesi ve audit ile karşılanır. Override ileride açılacaksa ayrı operation, neden/dayanak, süre ve her erişimin zorunlu audit'i gerekir. Genel IsAdmin dalı eklenmez.

## 16. Threat Model

| Tehdit | Kontrol | Sınır / test |
| --- | --- | --- |
| Route/child ID değiştirme | Gerçek FK yolu ve aynı complete path | Parent-child mismatch, cross-terminal matris |
| Aynı terminalde başka firmanın private kaydı | RecordContext ve OrganizationTerminal eşleşmesi | X/Y ortak terminal özel kayıt testleri |
| Fiziksel cihazla yeni terminale sıçrama | Current resolver açık Installation'ı kilit altında tekrar okur | Eski terminal grant'i yeni terminale taşınmaz |
| Eski cookie/cursor/cache | Güncel primary authority, session kontrolü, cache yok | Revoke sonrası yeni istek reddi |
| Permission-scope parçalarını birleştirme | Tek AccountPermissionGrant parent'ı ve canlı source zinciri | A operation + B scope saldırısı |
| İç not overposting veya join sızıntısı | Static input/projection allowlist, Customer internal kesin ret | Count, DTO, attachment, geçmiş ve hata testleri |
| Historical zamanla sonraki olayı öğrenme | As-of ve field-level window filtresi | Haziran hakkıyla Ağustos kapanışı gizli |
| Sahte actor/GUC/current_user | Session kaynaklı server actor, aynı transaction doğrulaması | Body actor ve SQL actor spoof denemeleri |
| Çok instance revoke yarışı | Primary DB satır kilitleri ve tek unit of work | Ayrı bağlantılarla iki commit sırası |
| Uygulama DB kimliğinin ele geçirilmesi / DBA | Dar DB roller, protected facade'lar, audit | Uygulama süreci ve DBA trusted computing base'dir, kriptografik nonrepudiation iddiası yok |

Her istekte kontrol, varsayılan ret ve least privilege seçimi OWASP ilkeleriyle uyumludur. Bu kaynak proje rol atamalarını veya özel iş kurallarını belirlemez. [OWASP Authorization](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html).

## 17. Data Model Proposal

İlk uygulama için altı yeni mantıksal tablo önerilir. Bunlar bu PR'da EF entity/migration veya SQL nesnesi olarak oluşturulmaz. İlk dört tablo C1 authority, son iki tablo B2.7 provenance/audit içindir. İsimler gelecekteki migration tasarımının açık sözleşmesidir.

| Yapı | Temsil | Asgari alanlar ve invariant |
| --- | --- | --- |
| OrganizationTerminalAssociation | Tablo | Id, OrganizationId FK, TerminalId FK, ValidFromUtc, ValidUntilUtc?, RecordedAtUtc, SourceEvidenceReference. Kimlik/binding immutable, aynı çiftin dönemleri örtüşemez, başka kuruluşlarla örtüşme mümkündür |
| AccountOrganizationMembership | Tablo | AccountId PK/FK AspNetUsers, OrganizationId FK, RecordedAtUtc, RevokedAtUtc?. Customer için tek yaşam boyu Organization binding, MegaPersonnel satırı yok |
| AccountTerminalGrant | Tablo | Id, AccountId FK, AccountKind, RoleCode, ScopeKind, TerminalId FK, OrganizationId?, AssociationId?, AccessMode, ValidFromUtc, ValidUntilUtc?, RevokedAtUtc?, HistoryFromUtc?, HistoryUntilUtc?, SourceKind, AuthoritySourcePermissionGrantId?, SourceAuditEventId |
| AccountPermissionGrant | Tablo | Id, TerminalGrantId FK, OperationKey, ResourceSelectorKind, ResourceKind?, ResourceId?, MayDelegate, AssignmentKind, SourcePermissionGrantId?, DelegationAuthorityPermissionGrantId?, GrantedAtUtc, ValidUntilUtc?, RevokedAtUtc?, GrantAuditEventId |
| RecordResponsibilities | Append-only tablo | Id, typed target FK bileşenleri, WorkTerminalId?, WorkOrganizationId?, WorkAssociationId?, CreatedByAccountId?, CreatedRecordedAtUtc?, ObservedAtUtc, OriginKind, CreationAuditEventId? |
| AuditEvents | Append-only tablo | Id, EventKind, ActorKind, ActorAccountId?, typed hedef referansı, scope referansları, ilgili grant/record IDs, safe reason code, RecordedAtUtc, Outcome, CorrelationId |

Role enum, OperationKey value object ve Permission/RolePermission static policy olarak kalır. Yeni business role tabloları veya AspNetRoles seed'i gerekmez. UserSessions tekrar yaratılmaz. Service responsibility, provider ve ownership yapısı eklenmez.

### 17.1 Authority tablo kuralları

- UUID kimlikler boş olamaz, bütün FK'lar RESTRICT'tir. Zamanlar timestamptz/mikrosaniye, son > başlangıçtır. Yeni runtime grant başlangıcı DB anıdır, istemci geçmiş/future schedule veremez. Historical window ayrı, doğrulanmış association döneminin alt kümesidir.
- Current grant'te HistoryFromUtc/HistoryUntilUtc NULL'dır. Historical grant'te ikisi de zorunlu, sonlu ve başlangıç < bitiştir; yeni atamada bitiş DB karar zamanını aşamaz. Customer için bu pencere aynı association döneminin alt kümesidir. Personnel Terminal scope history'si association gerektirmez fakat aynı sonlu pencere şartını korur. OrganizationTerminal private history gerçek kayıt kuruluş/association'ını eşleştirir. Personnel current private erişimi de canlı association gerektirir; kapanan dönemin kayıtları ayrı Historical yoluna geçer.
- Customer scope `OrganizationTerminal` olmalı, membership kuruluşu ile association'ın kuruluş/terminali eşleşmelidir. Customer Current association canlı, Historical association ve historical window birbiriyle uyumlu olmalıdır. Personnel `Terminal` scope'ta Organization/Association NULL, private müşteri bağlamında `OrganizationTerminal` ve tam eşleşme gerekir. Personel veri hakkı ile bölüm 8.2 kontrol düzlemi ayrımı korunur. NULL terminal/wildcard yasaktır.
- AccountKind DB hesabından doğrulanır. RoleCode o sınıfın static listesinde ve hesapta tek etkin role uygun olmalıdır. Customer için `RevokedAtUtc IS NULL AND AccessMode=Current` satırına account başına partial unique uygulanır. Expired satır kontrollü kapatılmadan ikinci current atama açılmaz.
- Diğer canlı scope tekilliği account + terminal + scope kind + organization + mode + historical association üzerinden, NULLS NOT DISTINCT semantiğiyle korunur. Historical aynı association için tek canlı window grant'i yeterlidir. Window değişikliği revoke + yeni satırdır.
- Permission parent'ı ve binding alanları immutable'dır. Canlı parent + operation + selector başına tek permission kaynağı vardır. Selector yalnız `TerminalAll` veya `SingleRecord` olabilir. SingleRecord için kind+ID zorunludur. Her iki selector parent terminal/organization/mode sınırını korur. Subtree/global/custom SQL selector yoktur.
- Delegasyon SourcePermissionGrantId ile kaydedilir. Role, kaynak, kapsam, expiry ve MayDelegate üst sınırı DB/account kilidi altında tekrar doğrulanır. Birden fazla grant parçasıyla yeni yetki üretilmez. Revoke/audit aynı transaction'dadır. Yeniden verme yeni kimliktir.
- AccountPermissionGrant ayrıca `AssignmentKind` (OperatorBootstrap / AdministrativeAssignment / CustomerDelegation / PersonnelDelegation) ve `DelegationAuthorityPermissionGrantId?` taşır. AdministrativeAssignment için SourcePermissionGrantId manage iznine bağlıdır. Customer/PersonnelDelegation için SourcePermissionGrantId aynı-operation MayDelegate iznine, DelegationAuthorityPermissionGrantId ilgili canlı manage iznine bağlıdır; issuer hesabı ve kapsam ikisinde aynıdır. Çocuk selector ve expiry iki kaynağın da alt kümesidir. OperatorBootstrap yalnız ayrı operator yolunda, diğer kaynaklar NULL ve zorunlu audit referansıyla mümkündür. Bu tagged kurallar CHECK/guard ve Application kontrolüyle birlikte uygulanır; source türleri birbirinin yerine kullanılamaz.
- Operator bootstrap SourceKind yalnız ayrı yetkili operator yolunda oluşturulabilir. Runtime bu değeri veya SourceVerified bayrağını göndererek root üretemez. İlk operatörün kimliği/teslim prosedürü eski açık işletim önkoşuludur, otomatik seed ile doldurulmaz.
- AccountTerminalGrant SourceKind yalnız OperatorBootstrap / AdministrativeAssignment / PersonnelDelegation'dır. Son ikisinde AuthoritySourcePermissionGrantId, hedef kapsamı yönetebilen canlı personel manage iznine FK'dır; CustomerDelegation terminal ataması oluşturamaz. Terminal grant ve onun her permission kaynağı birlikte kontrol edilir. Her kaynak kenarı aynı issuer/target kapsamı ve izinli rol geçişini korur; source role değişimi eski zinciri canlandırmaz.

### 17.2 Resource FK ve provenance bütünlüğü

RecordResponsibilities ilk aşamada Organization, Terminal, Location, LocationRevision, FunctionalPosition, PositionRevision, PhysicalAsset ve AssetInstallation için typed hedef destekler. Mantıksal ResourceReference API sözleşmesidir. Depoda doğrulanmamış serbest `(type,id)` string'i bırakılmaz.

Tabloda TargetOrganizationId, TargetTerminalId, TargetLocationId, TargetPositionId, TargetAssetId, TargetInstallationId ve TargetRevisionNumber nullable kolonları önerilir. TargetKind CHECK'i her kind için yalnız ilgili alanları doldurur. Location/Position için TerminalId+Id, revision için TerminalId+Id+RevisionNumber gerçek composite FK olur. Organization, Terminal, Asset ve Installation kendi PK'sına FK olur. Installation'ın hedef terminali varsa gerçek satırdan türetilir ve guard ile eşleştirilir. Her typed hedef için unique anahtar aynı kayda iki creation responsibility satırını engeller. Kullanılmayan hedef kolonları NULL'dır.

WorkTerminal/Organization/Association alanları kaydın oluşturulma bağlamıdır. PhysicalAsset'ın current authorization kapsamı bunlardan okunmaz. OrganizationPrivate gelecekteki domain kayıtları kendi immutable RecordContext alanlarını taşımak zorundadır. Somut modül FK'sı ve bağlamı tasarlanmadan generic AuditEvent hedef referansı izin kanıtı yapılamaz.

Yeni kayıt ve creation responsibility/audit aynı transaction'da zorunlu olacaktır. B2.7 legacy snapshot'ı old/new ayrımını kapalı bir küme olarak sabitler. Protected writer ve deferred bütünlük kontrolleri yeni satırın sidecar'sız commit'ini reddeder. Eski Location/Position/Asset/Installation kolonları ve kayıt zamanları geriye dönük değiştirilmez.

Yeni actor/account FK'ları nedeniyle B2.7/C1 gelecekte Identity şeması önkoşulu getirir. Bugünkü iki bağımsız migration sırası testi geçmiş B2.1 sınırının kanıtıdır. Yeni aşamada Identity A2 önce, sonra Maintenance B2.7/C1 uygulanır ve eksik önkoşul fail-closed olur. İki migration history ayrı kalır, eski migration dosyaları düzenlenmez. Yeni migration'lar ve operator ACL'leri ayrı uygulama PR'larında incelenir.

### 17.3 DB ve actor güven sınırı

Runtime'a mevcut history/installation writer rolü veya geniş tablo DML'si verilmez. Gelecekte dar işlem facade'ları ve gerekli sınırlı read/audit yetkileri ayrıca tasarlanıp test edilir. Actor kimliği doğrulanmış server session'dan gelir. DB facade account/session eşleşmesi ve aktifliğini aynı transaction'da doğrular. İstemci actor parametresi/GUC'si kullanılmaz. Uygulama sunucusunun orijinal HTTPS/cookie doğrulaması trusted sınırdır. DB teknik hesabının adı insan kimliği olarak kaydedilmez.

## 18. Authorization Decision Algorithm

```text
Evaluate(request, unitOfWork)
  Validate A2 HTTPS session marker and account/session ID match
  Find exactly one static operation definition from endpoint metadata
  Validate AccountKind, role eligibility, target kind, mode and projection
  Discover locator resource and candidate complete authority paths on primary DB
  Acquire canonical account/session/proof/resource locks in the operation transaction
  Reload actual account/session, membership, association, grants, source chain and resource
  Check all validity ranges at DB evaluation time
  Resolve current terminal from open Installation OR historical terminal from record/snapshot
  For each candidate path independently
    Require exact terminal and required organization/association match
    Require permission on that path and selector coverage
    Require live, noncyclic delegation/authority source chain
    For Historical require permitted window/as-of and event-field projection
    Reject Customer MegaInternal and any unknown visibility/context
    If all conditions hold, produce internal scoped query/mutation plan
  If no path, Deny
  Execute only that scoped plan, revalidate time/preconditions before mutation
  Append required responsibility/audit, commit, then return approved projection
```

Scoped plan yalnız Application/Infrastructure içinde request/account/operation/transaction'a bağlıdır. HTTP, cookie, cache veya sonraki istekten alınmaz. Scope planı, liste/detail query predicate'ini taşıyan aynı policy'nin sonucudur. Query adaptörü ikinci bir izin algoritması icat etmez. Sonuçlar Allow / Deny / Unavailable olarak kalır. Yalnız Allow veri ve mutation döndürebilir.

Authorization management komutunda actor'ın kendi complete manage yolu ile hedef membership/terminal/role/delegation üst sınırı ayrıca denetlenir. Hedef kullanıcı ID'si actor'ın kimliği yerine geçmez. Account/Terminal/Role grant verme ile aynı kapsamdaki iş verisini okuma ayrı operasyonlardır.

## 19. Example Scenarios

Örneklerdeki kimlikler ve zamanlar sentetiktir. Dönemlerin gerçek/verified association kayıtları olduğu ve açık grant bulunduğu belirtilen satırlarda varsayılır. Mevcut depoda bu iş ilişkisi verileri bugün bulunmaz.

Terminal A için X dönemi `[2026-01-01T00:00Z, 2026-07-01T00:00Z)`, Y dönemi `[2026-07-01T00:00Z, açık)` olsun. X'e ait özel R kaydı Mart'ta oluşturulsun. Cihaz P'nin A kurulumunun açılış kaydı Mart, B'ye yeni kurulum kaydı Ağustos olsun. Ağustos transferi bugünkü B2.6 tarafından henüz desteklenmeyen gelecekteki yetkili iş akışının tutarlı veri örneğidir.

| Soru / istek | Kesin sonuç ve gerekçe |
| --- | --- |
| X kullanıcısı bugün Terminal A Current okur mu | Hayır. X association'ı kapalıdır, eski cookie/current grant yeterli değildir |
| X kullanıcısı Mart'taki X-private R'yi okur mu | Aktif X membership, açık historical permission ve R'yi kapsayan X association/window varsa evet. Bu kanıtlar eksikse ret |
| Y kullanıcısı X-private R'yi okur mu | Hayır. Y current association'ı R'nin BusinessOrganizationId/AssociationId bağını değiştirmez |
| X kullanıcısı P'nin A'daki Mart snapshot'ını okur mu | Ayrı physical historical permission ve Mart'ı kapsayan X association/window varsa evet. A'nın o kesitteki Location/Position görünümü döner |
| X Haziran kesitinde P'nin Ağustos kapanışını öğrenir mi | Hayır. Haziran cevabında future closure, current IsOpen ve B terminali bulunmaz |
| P artık B'deyken X'in A history kaydı ne olur | Aynı Installation UUID/Terminal A/TreeVersion/Position revision ile korunur. X'in açık history yolu varsa kendi kesitini okur |
| X aynı AssetId ile güncel P'yi isterse | Güncel resolver Terminal B bulur. B için ayrı geçerli path yoksa 404 |
| Y Temmuz'da A envanterini okursa | O anda P hâlâ A'da ve Y'nin açık current yolu varsa minimum current görünüm okunabilir. X'in Mart açılış/audit/private alanları verilmez |
| P sökülmüş, açık kurulum yoksa | Current terminal üzerinden okuma 404. Geçerli historical A snapshot'ı ayrı değerlendirilir |
| Kaydı oluşturan X çalışanının yetkisi iptal edilirse | CreatedBy kanıtı korunur, yeni okuma için Allow oluşmaz |
| FieldService sadece A/SingleRecord F'ye atanmışsa | İlgili permission ile A/F okunabilir. A'nın başka private kaydı veya B/F benzeri ID isteği reddedilir |

## 20. Test Matrix

Aşağıdaki testler **gelecek implementation kabul hedefleridir**, bu design PR'ında çalıştırılmış runtime testleri değildir. Bir testin beklenen sonucu uygulanmadan başarılı sayılmaz. DB yarışları ayrı Npgsql bağlantıları/transaction'lar ve gerçek kilit gözlemiyle sınanacaktır.

| ID | Senaryo | Beklenen kanıt |
| --- | --- | --- |
| C1-T01 | Aktif Customer X + A association + A grant + read permission | A minimum inventory 200, tam path audit'te açıklanabilir |
| C1-T02 | Aynı Customer yalnız A yetkisiyle B detail/child ID ister | Genel 404, B ID/isim/count sızmaz |
| C1-T03 | Aynı terminal X/Y, X kullanıcısı Y-private kayıt ister | 404, paylaşılan fiziksel görünüm bunu açmaz |
| C1-T04 | Y current kullanıcı X dönemindeki private R'yi ister | 404, association veya yeni müşteriyle geçmiş yeniden etiketlenmez |
| C1-T05 | X ayrılır, session açık kalır | Revoke commit sonrası A current ret |
| C1-T06 | X current grant var, association/üyelik eksik | Ret, tek ilişki veya tek grant yeterli olmaz |
| C1-T07 | X geçerli history window ve kendi private R | İzinli revision 200, future revision yok |
| C1-T08 | X başka organization history grant'i veya window dışı kayıt | 404 |
| C1-T09 | Current grant ile Historical, Historical ile current write | Ret |
| C1-T10 | X physical history as-of Mart, P artık B'de | Yalnız A kesiti, B bilgisi yok |
| C1-T11 | X history Haziran, closure Ağustos | Closure/current IsOpen/future count veya sequence sızmaz |
| C1-T12 | As-of gelecekte veya grant/association window dışında | Genel ret, sınırsız cihaz geçmişine dönüşmez |
| C1-T13 | Açılış association başlangıcından önce, P izinli snapshot'ta mevcut | Snapshot görünür, window dışı açılış zamanı gizli |
| C1-T14 | Kaynak/context veya tarihsel ata/revision eksik | Ret/Unavailable, güncel veriden fallback yok |
| C1-T15 | Açık Installation yok | Current asset ret, son terminal/CreatedBy fallback yok |
| C1-T16 | Aynı asset current scope okunurken taşıma commit/rollback | Kilit sonrası gerçek terminal/Installation tekrar okunur, yanlış scope Allow yok |
| C1-T17 | Parent A, child B, Position başka terminalde | Her mutator ve detayda ret |
| C1-T18 | UserId/role/permission/actor/ownership bool body/claim/GUC ile değiştirilir | Yetki veya actor değişmez, overposting 400 |
| C1-T19 | Employee kendi/başka hesabına grant atar | Ret, grant/audit başarı kaydı yok |
| C1-T20 | Manager aynı firma/terminal Employee'ye açık delegable izni verir | Kaynak bağlı grant ve audit atomik |
| C1-T21 | Manager başka terminal/kuruluş/rol veya undelegable izin verir | Ret, sıfır kısmi değişiklik |
| C1-T22 | Manager izni var, MayDelegate veya canlı source eksik | Ret |
| C1-T23 | Manager source permission/üyelik/account iptal edilir | Bağlı Employee yolu aynı session ile kapanır |
| C1-T24 | Manager sadece logout olur | Geçerli grant sürer, kendi session'ı A2 tarafından reddedilir |
| C1-T25 | Admin adı/claim'i var, somut manage grant yok | Ret, root/global scope oluşmaz |
| C1-T26 | Admin self-escalation/başka Admin yaratma/override ister | İlk C1'de ret, denetim kaydı |
| C1-T27 | FieldService A ve SingleRecord F, B veya başka private record ister | Ret, kaynak selector'ı terminal grant'ini genişletmez |
| C1-T28 | Permission A'dan, scope B'den birleştirilir | Ret, yalnız tam path Allow |
| C1-T29 | Customer tüm iç not/detail/count/snippet/ek yollarını dener | Veri yok, hiçbir müşteri rolü override edemez |
| C1-T30 | Global asset listesinde unauthorized terminal filtresi | 200 boş authorized küme, unfiltered total yok |
| C1-T31 | Targeted B listesi/detail, olmayan ve yetkisiz B | Aynı genel 404 biçimi |
| C1-T32 | Arama/sort/pagination/distinct/count/next cursor | Predicate pagination öncesi, unauthorized satır eklemek sonucu değiştirmez |
| C1-T33 | Cursor başka hesap/operation/filter/as-of için veya revoke sonrası kullanılır | Ret/yeniden değerlendirme, eski hak sürmez |
| C1-T34 | DTO projection ve nested navigation/internal table join | Yalnız katalog allowlist alanları sorgulanır ve döner |
| C1-T35 | Permission revoke ile business write, iki kilit sırası | Revoke önceyse write ret, write önceyse revoke onun bitişini bekler |
| C1-T36 | Association kapanışı, üyelik iptali, role change ile write yarışı | Aynı atomik iptal davranışı, grant kaynağı geçersizken commit yok |
| C1-T37 | Logout/deactivation ile C1 write yarışı | Aynı account/session lease üzerinden sıralama, eski A2 kontrolüne güvenilmez |
| C1-T38 | İki instance aynı primary DB'de revoke/cursor/detail | İptal TTL beklemeden etkili, replica/cache fallback yok |
| C1-T39 | SERIALIZABLE eski snapshot proof satırını bekler | 40001 rollback ve yeni karar, stale Allow yok |
| C1-T40 | Çoklu ters lock sırası / timeout | 40P01 veya timeout, bütün mutation/audit rollback |
| C1-T41 | Grant expiry işlem öncesi ve son komut öncesi | DB karar zamanı dışında işlem ret, belgelenmiş expiry linearization sınırı test edilir |
| C1-T42 | Legacy snapshot eski kaydı alır | Unknown actor ve gerçek gözlem zamanı, sahte CreatedBy/VerifiedBy yok |
| C1-T43 | Yeni kayıtta responsibility/audit eksik veya başka target FK | Commit ret, sidecar ile kayıt atomik |
| C1-T44 | Responsibility hedef composite terminal/revision yanlış veya duplicate | FK/CHECK/unique ret |
| C1-T45 | Grant/revoke ile audit arızası | Değişiklik rollback, başarı cevabı yok |
| C1-T46 | Sensitive veya normal inventory read audit arızası | 503, protected veri dönmez |
| C1-T47 | Denied işlem rollback olduktan sonra audit | Ret olayı ayrı güvenli sink'te, olmayan başarı olayı yok |
| C1-T48 | Audit/cookie/log exception ve payload incelemesi | Ham session, parola/token veya iç metin yok |
| C1-T49 | Identity rol tablosu/seed veya Customer'a Personnel role denemesi | Ret, yeni implicit role yolu yok |
| C1-T50 | Eksik/sahte bootstrap veya source zincirinde döngü | Ret, admin/root üretilemez |
| C1-T51 | MFA özelliği ertelenmiş ve TwoFactorEnabled hesap | Mevcut A2 ret davranışı korunur, C1 MFA bypass üretmez |
| C1-T52 | Metadata eksik/çoğul, yanlış ResourceKind, ikinci handler Succeed | BusinessAccess açık Fail, endpoint yetkisiz açılmaz |
| C1-T53 | Bilinmeyen operation/provider alanı veya servis modülü yok | Default deny, provider role/entity/policy yolu yok |
| C1-T54 | Doğrudan installation/history DML/EXECUTE/SET ROLE | Runtime ret, eski PostgreSQL bütünlük regresyonları korunur |
| C1-T55 | Yeni migration öncesi Identity yok, uygunsuz ACL veya legacy capture yarışı | Fail-closed migration, eski veri/şema/history korunur |
| C1-T56 | Yetkili current işlem kurallarını ihlal eden move/transfer/sequence | B2.6 aynı-konum/terminal/sıra/atomiklik retleri korunur |

## 21. Open Risks

| Risk / sınır | Güvenli durum ve production önkoşulu |
| --- | --- |
| Gerçek association/record private bağlamının kaynağı | Eksik veri ret. Tarihsel bağ/context migration planı onaylanmalı, current kullanıcıdan geçmiş üretilmemeli |
| İlk Admin, activation ve operator kimliği | Eski açık işletim kararı. Bootstrap yokken C1 grant yönetimi kapalı, otomatik hesap/seed yok |
| Servis/bakım/fault verification prosedürü | Modül işlemleri ve generic Verified durumu kapalı, gerçek iş kuralları ayrıca onaylanmalı |
| MFA ertelenmesi | Mevcut A2 koruması uygulanır, yeni ikinci faktör sağlandığı iddia edilmez |
| Satır kilidi maliyeti, uzun işlem, audit yükü | PostgreSQL yarış/yük testleri ve operasyon timeout kapasitesi ölçülmeli |
| Denetim retention ve DBA trust | Otomatik silme kapalı, erişim/saklama/backup/restore politikası production'dan önce belirlenmeli |
| Actor güveninin uygulama sürecine dayanması | Doğrulanmış A2 session ve dar DB çağrısı zorunlu. DB/app compromise'a karşı dış kanıt sistemi kurulmadı |
| Tarihsel bilginin daha önce indirilmesi/ağdaki buffer | İptal yeni erişimi kapatır, önceki yetkili kopyaları geri alamaz |
| Mevcut B1.1 sözleşmesi dar | Typed scope ve query/transaction entegrasyonu tamamlanmadan catalogue/adaptör açılmaz |

Bu riskler authorization algoritmasına belirsiz Allow eklemez. Her eksik alan için güvenli sonuç tanımlıdır. Üretime geçiş bu tabloda belirtilen işletim ve uygulama kanıtlarına bağlıdır.

## 22. Implementation Plan

| Küçük görev | Beklenen sonuç | Doğrulama / etkinleşme koşulu |
| --- | --- | --- |
| B2.7-A — provenance/audit şema tasarımı | RecordResponsibilities ve AuditEvents için typed FK, legacy/new ayrımı ve immutable DB kuralı | Ayrı onaylı migration PR, eski veri/kolon/history ve bilinmeyen actor koruma testleri |
| B2.7-B — atomik kayıt altyapısı | Yeni kayıt/revision + sidecar + audit aynı transaction. Şimdilik production BusinessAccess kapalı | C1-T42–48/54–55, DB roller/ACL/rollback, gerçek aktör yalnız doğrulanmış session'dan |
| C1-A — authority deposu | Association, membership, terminal grant ve permission grant, static role/operation policy | C1-T01–08/19–28/49–50/55, privilege ve devir yarışları, henüz endpoint yok |
| C1-B — mevcut motor/sözleşme genişletmesi | Typed current/historical target ve complete path, scoped query planı | C1-T09–18/29–34/52–53. Eski deny sınırları ve yalnız yeni tam kanıtla pozitif karar |
| C1-C — transaction, revoke ve API eşlemesi | Ortak connection/UOW, account/proof/resource kilitleri, 401/403/404/503 | C1-T35–41/51–52, çok instance ve SERIALIZABLE yarışları |
| C1-D — envanter okuması ve dar yönetim | Önce current minimum inventory, ardından açık tarihsel snapshot ve kapsamlı grant yönetimi | Tam matris ve bütün mevcut backend/frontend kalite kapıları. Root bootstrap ayrıca denetlenir |
| C1-E — kontrollü envanter yazması | Her komut için ayrı catalog entry, resource/parent ve actor/audit doğrulaması | B2.3/B2.5/B2.6 regresyonları, C1-T16–18/35–44/54–56. Aynı Location move veya terminal transferi açılamaz |
| Sonraki modül entegrasyonları | Fault/Maintenance/WorkProgress/Service bağlam ve alanları | Ayrı iş akışı onayı, private/internal ayrımı ve aynı C1 algoritması |

Sıra B2.7 kanıt altyapısı → C1 authority verisi → aynı motorun typed/query/transaction entegrasyonu → dar okuma/yönetim → izinli yazmalar şeklindedir. B2.7 tek başına kullanıcı erişimi açmaz. C1 source adapter/catalog, bütün bağımlılıkları birlikte tamamlanmadan production'a pozitif veri yolu vermez. Ayrı kısmi rollout altında eksik koşullar fail-closed kalır.

Gelecekte runtime değişikliği gerekiyorsa kendi uygulama PR'ında onay, migration/operator planı ve gerçek test kanıtı alınır. Bu tasarım PR'ının doğrulaması Markdown bağları, karar/test referansları ve yalnız docs diff kontrolüdür. Bu belgedeki 56 hedef gerçek runtime testi olarak raporlanmaz.

## 23. Explicit Decisions

İlk on karar ve belirtilen kullanıcı sınırları görev talimatıyla kesindir. Sonraki satırlar bu Draft'ta seçilen güvenli teknik tasarımdır. Önceki AK/IK/PA/SV/KD kayıtlarının yalnız burada açıkça karşılanan kısmı yeni kapsamla ilişkilendirilir. Gerçek saha prosedürü veya production ataması kesinleşmiş sayılmaz.

| ID | Decision | Rationale | Security impact | Future impact |
| --- | --- | --- | --- | --- |
| DA-C1-01 | Organization–Terminal ilişkisi erişim yetkisi değildir | DA-01 çoklu firma modeli | Her hesap için ayrı tam yol | Yeni ilişki mevcut kullanıcılara hak üretmez |
| DA-C1-02 | Account–Terminal explicit scope gerekir | AM-01/02 ve görev talimatı | Parent ve gerçek kaynak terminali eşleşir | Kapsam ataması kendi lifecycle'ını taşır |
| DA-C1-03 | PhysicalAsset ownership authorization kaynağı değildir | Ticari sahiplik gerekmiyor | Asset içine owner/provider eklenmez | Sonraki mülkiyet domain'i ayrı kalır |
| DA-C1-04 | Current cihaz kapsamı açık Installation'dan çözülür | Cihaz kimliği sabit, konumu zamanla değişir | Son terminal/CreatedBy fallback yok | Transfer sonrası yeni terminal grant'i gerekir |
| DA-C1-05 | Historical kayıt özgün terminal/kuruluş bağını korur | DA-02 | Yeni firma eski private kaydı alamaz | Eski bağ değişmez, yeni dönem yeni association |
| DA-C1-06 | Provider/Supplier C1 kapsamı dışındadır | Bu görevin kesin kapsamı | Provider role/permission/portal yok | Gelecekte ayrı gereksinim ve tasarım |
| DA-C1-07 | Customer bütün MEGA internal içeriğinde reddedilir | AM-06 ve portal sınırı | Projection ve sorgu graph'ında ayrı veri sınırı | Yeni alanlar default kapalı |
| DA-C1-08 | Authorization default-deny'dir | Görev ve B1.1 | Eksik/arızalı kanıt Allow olamaz | Katalog ve adapter rollout kapılı |
| DA-C1-09 | Frontend karar kaynağı değildir | IDOR ve doğrudan API tehdidi | Server her operation/resource/field'i denetler | UI yalnız sunucu sonucunu yansıtır |
| DA-C1-10 | Revoke eski session'ın eski hakkını sürdürmesini engeller | DA-02 ve mevcut oturum talebi | Primary DB güncel kanıt + transaction lease | Cache ancak ayrı iptal tasarımıyla |
| DA-C1-11 | Customer tek kuruluş ve tek current terminal taşır | Gereksiz çoklu tenant esnekliğini önler | Kuruluş/rol context confusion daralır | Değişiklik ayrı hesap/model kararı gerektirir |
| DA-C1-12 | İlk sürümde tek aktif iş rolü, somut grant'ler | Kontrolsüz rol birleşimini önler | Yetki parçaları çapraz birleşmez | Çoklu rol için ayrı onay/test gerekir |
| DA-C1-13 | Role/Permission katalogları static, atamalar DB'de | Basit ve sürümlenebilir model | Identity role claim'i authority olmaz | Dinamik policy editörü eklenmez |
| DA-C1-14 | Manager devir yetkisi kullanım izninden ayrı | AM-03 | Tek kaynaklı, aynı kuruluş/terminal, delegable alt küme | İptal source zincirinde hemen etkili |
| DA-C1-15 | Customer physical history ayrı as-of snapshot yoludur | Eski kaydı korurken sonraki olayı gizler | Typed association/window, field filtresi | B1.1 blanket ret yalnız bu dar yolla genişletilir |
| DA-C1-16 | Özel kayıt kendi immutable RecordContext'ini taşır | Cihaz/şirket değişimi private kaydı taşımamalı | Yeni kuruluş veya current Installation ile yeniden sahiplik yok | Her gelecek modül bağlamı zorunlu sağlar |
| DA-C1-17 | Tek BusinessAccess/OperationAuthorizer zinciri | B1.1 yatırımını ve veto semantiğini korur | İkinci rol-only Allow yolu yok | Typed API/query sözleşmeleri birlikte uygulanır |
| DA-C1-18 | Kaynak retleri 404, action-neutral yönetim 403 | Enumeration bilgisini azaltır | Ortak gövde ve authorized query | Mevcut API eşlemesi gelecekte genişletilir |
| DA-C1-19 | Query filtresi count/pagination/projection öncesidir | Liste sızıntıları detail kadar önemlidir | Unauthorized ID/count/snippet yok | Search/export aynı policy'ye bağlanır |
| DA-C1-20 | İptal ve iş aynı UOW/primary DB kilit düzenini kullanır | TOCTOU ve çok instance yarışı | Revoke commit sırası açıklanabilir | SSI/deadlock ve yük kanıtı şart |
| DA-C1-21 | Oluşturan/actor sidecar ve audit'te gerçek session'dan gelir | Fiziksel kimlik ile audit ayrıdır | Sahte client actor/GUC ve implicit owner yok | Legacy unknown korunur, typed verification sonra |
| DA-C1-22 | Mutation/scope değişimi ve audit atomiktir | Audit kaybında yetki genişlemesi olmamalı | Eksik kanıtta rollback, korunan read audit arızasında 503 | Retention/kapasite production önkoşulu |
| DA-C1-23 | Admin root/override otomatik açılmaz | Personel unvanı sınırsız erişim değildir | Self-escalation, wildcard ve sessiz break-glass yok | Kontrollü bootstrap ve override ayrı işletim onayı |
| DA-C1-24 | Minimum current/historical projection katalogda sabittir | İlk kullanıcı yüzeyi az veriyle açılır | Seri/audit/future event veya iç alan sızmaz | Yeni alan bilinçli katalog kararı gerektirir |
| DA-C1-25 | Bilinmeyen konum ve eksik geçmişte güvenli ret | Son terminal veya yaratıcı erişim kanıtı olamaz | Yetkisiz orphan/global asset görünümü yok | Named unlocated workflow ayrı tasarlanır |
| DA-C1-26 | C1'e MFA/cache/provider eklenmez | Görevde ertelenen kapsamlar | A2 koruması ve canlı DB yetki kararı | Ayrı task olmadan genişletme yok |
| DA-C1-27 | Altı tablo, typed FK ve ayrı migration history planı | Asgari kalıcı kanıt ve gerçek referans bütünlüğü | Generic type/id ve booleana güvenilmez | Yeni migration/ACL ayrı onayla uygulanır |
| DA-C1-28 | As-of, event zamanı ve karar zamanı ayrı değerlendirilir | Bilinmeyen saha zamanı ve iptal sınırları | Backdate ile yetki kazanma yok | Gecikmiş kayıt/düzeltme iş akışı ayrıca tasarlanır |
