# C1-C.1c — Gerçek şema, ortak transaction ve yetki kilitleri deneyi

**Sonuç: CONDITIONAL.** Gerçek Identity ve Maintenance şemaları aynı PostgreSQL connection ve transaction içinde kullanılabilir. Mevcut runtime kimliği için tam C1 read UOW, ayrıcalığı dar authority/resource kilitleri ve korumalı `InventoryRead` audit yolu henüz bulunmuyor. Gerçek ilişki kanıtı, source-chain kabulü ve production yayın sınırı ayrıca onaya ve teste bağlı.

Başlangıç `65d17b77dca3817518fe596a030db9cd8355d5b8`. GitHub’da PR #28, #29 ve #30’un merge edilmiş olduğu doğrulandı. Yerel main, uzak main’e `git pull --ff-only origin main` ile getirildi. Spike `spike/c1-c1c-real-schema-authorization-uow` dalındadır. Önceki yerel, takip edilmeyen plan dosyası korundu. [PR #28](https://github.com/barandnr/mega-maintenance-system/pull/28), [PR #29](https://github.com/barandnr/mega-maintenance-system/pull/29), [PR #30](https://github.com/barandnr/mega-maintenance-system/pull/30).

## Ortam ve gerçek şema

Windows üzerinde PostgreSQL 18.7, SDK 10.0.404, EF Core/Identity 10.0.15 ve Npgsql 10.0.3. Runner yeni, loopback-only PostgreSQL cluster ve sentetik `*_tests` veritabanları oluşturur. Projenin test fixture’ı bu izole cluster’da ayrı DB principal’ları kullanır. Loopback bağlantılarda mevcut fixture’a uygun trust auth kullanılır. Bu seçim production ağ/credential kabulü sağlamaz. Runner cluster’ı durdurur ve TRX/logları ignored `artifacts/` altında saklar. [Spike runner](../tests/RealSchemaAuthorizationSpike/Run-Spike.ps1)

Yeni testler Identity migration’larını ilk adımda gerçek `AddIdentityStorage` kaydıyla, sonrasında Maintenance/B2.6/B2.7 ve C1-A migration’larını mevcut fixture’la uygular. `public.__EFMigrationsHistory` ve `maintenance.__EFMigrationsHistory` ayrı kalır. C1-A için mevcut `btree_gist` operator önkoşulu kullanılır. Seçilen eski regresyonlar kendi migration sınırlarını korur. Deney mevcut CHECK/FK/trigger/exclusion/unique/deferred constraint’leri devreden çıkarmaz ve yeni dar lock sütunu, guard veya rol yetkisi eklemez. [Gerçek şema testleri](../tests/MegaMaintenance.IntegrationTests/RealSchemaAuthorizationSpikeTests.cs), [C1-A](AUTHORIZATION_C1_A_IMPLEMENTATION.md), [A2](AUTH_SESSION_A2.md), [B2.7](RECORD_RESPONSIBILITY_AUDIT_B2_7.md).

## Identity ve audit ile ortak transaction

A2 servis ön doğrulaması gerçek `AspNetUsers` ve `UserSessions` satırlarıyla çalıştı. Yeni scope’ta kayıtlı `IdentityStorageContext` ve `MaintenanceContext`, tek açık `NpgsqlConnection` kullanarak aynı `DbTransaction`’a `UseTransactionAsync` ile katıldı. İki context aynı DB backend PID ve xid8’i gözledi. Fixture Customer AccountKind ve session FK’si Identity üzerinden, açık installation’ın asset/terminal/location bağı Maintenance üzerinden okundu. Bu transport kanıtı veri inceleme yetkisi bulunan `mega_tests` ile alındı. Runtime inventory erişimi sağlamaz. [EF Core cross-context transaction](https://learn.microsoft.com/en-us/ef/core/saving/transactions)

`record_audit_begin_actor` account → session sırasıyla SHARE alır ve aktifliği, MFA’yı, stamp, revoked, idle ve absolute expiry’yi DB saatine göre denetler. Bu yordamın `ActorValidated` kaydı aynı transaction’da görüldü. Farklı bağlantıdan ancak commit sonrası görünür oldu, rollback koşusunda kalmadı. Aktör kaydı A2 ve audit provenance kanıtıdır. C1 business role, operation veya ilişki kanıtı oluşturmaz. AccountKind ayrıca gerçek Identity satırından okunur. Mevcut authenticated session, C1 proof veya read-audit onayı yerine kullanılamaz.

`InventoryRead` (event kind 17), doğrulanmış actor ve mevcut `mega_record_audit_writer` ile denendi. Mevcut guard isteği reddetti ve transaction geri alındı. Sonuç, gerçek schema üzerinde zorunlu read audit sözleşmesinin açık kaldığını gösteriyor. C1-C.1b’nin ayrı sentetik Kestrel deneyi başarılı commit’ten önce HTTP response başlatmama ve deferred audit arızasında buffer’ı atma kontrolüdür. Gerçek A2, gerçek C1 UOW ve aynı şemada korunan HTTP okuması bu deneyde birleşmedi. [C1-C.1b](AUTHORIZATION_C1_C1B_SPIKE.md)

## C1-A authority sınırı ve minimum ayrıcalık

C1-A association audit FK’sı, immutable membership, exact terminal/organization/association, grant parent FK, selector, role/operation, source permission ve delegation authority bağları incelendi. Gerçek ingress testleri eksik/revoked membership, yabancı account kind/terminal/organization ve kapalı association bağlarını reddetti. Eksik source ve bilinmeyen policy anahtarı DB’de pozitif sonuç üretmedi. Sabit gerçek fixture’da terminal ve permission grant tabloları boştur. Gerçek dünya kaynağı kullanılmadı ve herhangi bir bootstrap, grant veya ilişki doğrulaması oluşturulmadı.

Yanlış association, permission-parent, operation, selector, expiry ve source state ile iki yarım path’in birleştirilmemesi typed unit testleri ve B.3 sentetik kanıtlı PostgreSQL regresyonlarıyla ölçülür. Gerçek DB’de var olan canlı source graph veya committed grant revoke bu kanıtın parçası değildir. Bozuk veya döngüsel source FK oluşturmak için guard kapatan önceki corruption testi bu koşuya alınmadı. Sentetik `Cyclic` ve incomplete source testleri gerçek bozuk zincir kabulü olarak raporlanmaz. [C1-B.1](AUTHORIZATION_C1_B1_IMPLEMENTATION.md), [C1-B.3](AUTHORIZATION_C1_B3_IMPLEMENTATION.md).

| Principal ve nesne | Mevcut sonuç | Açık sınır |
| --- | --- | --- |
| `mega_app_runtime` | Authority, head ve Position’da doğrudan `FOR SHARE` reddi. `record_audit_begin_actor` EXECUTE çalışır. Private source helper EXECUTE ve writer/migration `SET ROLE` reddedilir. | Fixture A2 login operasyonları için Identity tablolarında mevcut SELECT/INSERT/UPDATE profili sağlar. Bu profil, yeni business facade için minimum privilege kanıtı sayılmaz. |
| `mega_record_audit_writer`, `AspNetUsers` ve `UserSessions` | Gerçek lock için mevcut dar `ConcurrencyStamp` UPDATE yeterli. `IsActive` ve `RevokedAtUtc` UPDATE reddediliyor. | Stamp’i doğrudan okumaya izin yok. Test yöneticisinin sağladığı değişmemiş değerle no-op her tabloda bir satırı etkiledi ve rollback edildi. Var olan sütun izni salt kilit izni değildir. Ayrı lock-only aday ve guard için onay gerekir. |
| `mega_record_audit_writer`, membership ve association | Mevcut yazma rolü gerçek üyelik satırına SHARE alır. Membership ve association no-op yazmaları trigger tarafından reddedilir. | Bu rol gerçek revoke/close yapabildiği için yeni read facade owner’ı olarak doğrudan kullanımı uygun değildir. |
| `mega_record_audit_writer`, grant/source ve Position | Grant/source tablolarına mevcut C1-A yönetim erişimi var. Position SELECT olmasına rağmen `FOR SHARE` reddedildi. | Boş grant tablolarında canlı grant/source satır yarışları ve salt kilit grant’i kanıtlanmadı. Position için yeni sütun/rol yoktur. |
| `mega_location_history_writer`, head | Mevcut `LastTreeVersion` yetkisiyle gerçek head SHARE alındı ve no-op transition `23514` ile reddedildi. | Bu sütun mevcut sürüm yazıcısına aittir. Yeni read owner için ham UPDATE verilmedi. B2.6’nın korumalı head/Position çağrıları ayrı mevcut protokoldür. |

Actor fonksiyonu SECURITY DEFINER, owner `mega_record_audit_writer` ve owner audit tablosu sahibinden farklı. Sabit `pg_catalog, pg_temp`, PUBLIC EXECUTE yokluğu ve maintenance schema/default ACL kontrol edildi. SQLSTATE `42501` doğrudan erişim/rol reddini, `23514` gerçek transition guard reddini gösterir. PostgreSQL `FOR SHARE` için kullanılan tabloda en az bir sütunda UPDATE gerektirir. Sütun seçimi ve salt kilit sınırı onaya bağlıdır. [PostgreSQL 18 SELECT](https://www.postgresql.org/docs/18/sql-select.html)

## Revoke, resource scope ve isolation

Gerçek `AccountOrganizationMemberships` satırında iki bağlantı, mevcut actor/writer protokolü ve üçüncü gözlemci `pg_blocking_pids` kullandı. Okuyucu önce SHARE alırsa revoke okuma transaction’ının tamamlanmasını bekler. Revoke önce bitince READ COMMITTED yeniden okuması active membership döndürmez. SERIALIZABLE eski snapshot `40001` ile kapanır. Ayrı `lock_timeout` koşusu `55P03` ve actor rollback’ini gözler. Reader/revoker bağlantıları burada aynı yetkili fixture login’iyle açılır ve mevcut writer rolüne geçer. Runtime login’i için sonuç önceki ACL satırındadır. Bu testler membership ve audit state düzeyindedir, protected HTTP okuması veya tamamlanmış C1 grant lifecycle değildir.

Mevcut A2 deactivation ve B2.7 mutation regresyonu iki sıra ve stale actor reddini kapsar. B2.7, Position, Location ve installation yarış regresyonları iki transaction’ın gerçek `40P01` ve `40001` sonuçlarını, rollback sonrası yetim audit/revision olmamasını ölçer. Normal C1 read ve B2.6 write READ COMMITTED ile başlar. Location write mevcut SERIALIZABLE sözleşmesini korur. `40001`, `40P01` veya timeout tüm UOW’yu kapatır. Tekrar yalnız taze transaction, yeni actor/authority ve kaynak çözümlemesi ile yapılabilir. [PostgreSQL 18 isolation](https://www.postgresql.org/docs/18/transaction-iso.html)

B2.6 Asset → head → Position sırasını ve mevcut bigint advisory lock hesaplamasını kullanır. Gerçek yarış regresyonları paralel move/open/close, tek açık installation, stale expected installation ve yeni committed Location/Position açılış kesitlerini kapsar. B.2 postgres testleri installation–asset–terminal/location bileşik eşleşmesi, kapanmış kayda fallback reddi, half-open historical aralık, `OpenedTreeVersion` ve Position revision pinlerini denetler. Terminal taşıması olarak yeni business operasyonu açılmadı. [B2.6](ASSET_INSTALLATION_HISTORY_B2_6.md), [B2.3](TERMINAL_LOCATION_TREE_B2_3.md), [B2.3.1](LOCATION_HISTORY_B2_3_1.md), [B2.5](FUNCTIONAL_POSITION_REVISIONS_B2_5.md), [B.2](AUTHORIZATION_C1_B2_IMPLEMENTATION.md).

## B.2/B.3 ortak UOW taslağı

Mevcut gerçek B.2 ve B.3 adaptörlerine aktif EF transaction verildiğinde ikisi de `Unavailable` döndü. Bağımsız read-only REPEATABLE READ yolları kendi connection/transaction snapshot’larını kullanır. Bu davranış korunur. Sonraki, ayrı onaylı Application/Infrastructure çalışmasında:

1. Infrastructure internal UOW handle’ı tek açık primary connection/transaction’ı, doğrulanmış actor ve operation’ı, DB zamanı, isolation ve kilit durumunu taşır. Participant API connection, tx veya savepoint sahipliğini çağırana vermez.
2. B.2 locator ve query çekirdeği kendi transaction sahibi wrapper’dan ayrılır. UOW içinde account/session → membership/association/proof → terminal/permission/source → Asset advisory → head → Position sırasıyla lock alınır. Locator yeniden çözülür. Eski terminal/installation eşleşmesi ret verir.
3. Typed authority reader kilitli, güncel ve eksiksiz path üretir. `OperationAuthorizer` policy sahibidir. B.3’e yalnız aynı UOW’ya ve exact operation/projection/scope’a bağlı ephemeral plan verilir. Tek `WHERE EXISTS (CompleteAuthorizedPath)` seti detail/list/count/search/pagination için ortak kalır. Locator sonucu ve önceki Allow bir sonraki işlemin kanıtı değildir.
4. Audit append ayrı dar sözleşmeyle aynı UOW’ya katılır. Bounded DTO buffer yalnız başarılı COMMIT sonrasında yayımlanır. Audit veya commit sonucu belirsizse buffer atılır ve önceki karar, request veya proof tekrar gönderilmez. Büyük collection lock kapsamı, yeni aday/predicate değişimi, deterministik UUID sırası ve yük sınırları ayrı kabul gerektirir. [C1 tasarımı §14.2, §18 ve §20](AUTHORIZATION_C1_DESIGN.md)

## Savepoint, signer ve challenge yaşam döngüsü

C1-C.1a’daki challenge tüketimi ve audit, transaction yazmalarıdır. PostgreSQL savepoint rollback sonrası bu yazmaları geri alabilir ve dış transaction sürer. Bu yüzden yalnız transactional consumed bayrağı, aynı transaction içindeki subtransaction sınırında tek kullanım garantisi vermez. Canlı signed proof’u tekrar sunarak başarılı okuma üreten senaryo çalıştırılmadı. C1-C.1b’de bağımsız marker ile rollback semantiği, aynı backend yeni transaction’da stale proof reddi ve güvenilir HTTP commit kapısı ölçüldü. Bu kanıt canlı proof’un savepoint sonrası kabulünün gözlemi değildir. [PostgreSQL 18 ROLLBACK TO SAVEPOINT](https://www.postgresql.org/docs/18/sql-rollback-to.html), [C1-C.1a](AUTHORIZATION_C1_C1A_SPIKE.md), [C1-C.1b](AUTHORIZATION_C1_C1B_SPIKE.md).

Önerilen protokol, transaction/savepoint kontrolünü güvenilir UOW’ya verir. Authorization/read/audit bölümü caller SQL ve savepoint sunmaz. EF implicit savepoint ve retry davranışı da açıkça denetlenmeli. Bu bölümde hata olduğunda tüm işlem kapanır. Güvenilmeyen bir SQL caller geçerli proof ve transaction kontrolünü birlikte edinebiliyorsa B1’in publication ve one-use şartları güvenilir değildir. B3 ayrı process ve kısıtlı login ile bu kontrolü dış çağırandan ayırmak için değerlendirmeye alınır.

| Başlık | Onaya sunulacak tasarım |
| --- | --- |
| Issuance ve TTL | Güvenilir actor/policy doğrulamasından sonra aktif işlem başına bir challenge. Account/session ve process/connection başına kota ile global in-flight sınır. Production değerleri yük ve operasyon onayına bağlı. DB saati deadline’ı belirler. |
| Validity ve replay | Audience, policy/key sürümü, actor/session, operation/projection, exact scope ve DB transaction/backend bağı doğrulanır. Unknown/expired/missing kanıt ret. Pool reuse taze challenge gerektirir. |
| Rollback ve temizlik | Full rollback state ve staged audit’i geri alır. Başarısız UOW yeniden kullanılmaz. Onaylanacak cleanup yalnız deadline’ı geçmiş, aktif olmayan committed satırlarda bounded batch çalışır. Lock’ta olan satır atlanır, bulunmayan state pozitif kabul üretmez. Consumed retention audit saklama politikasından ayrı belirlenir. |
| Uzun işlem ve çoklu instance | Per-instance kotalar ortak sınırla tamamlanmalı. DB statement/lock/idle-in-transaction deadline ve backpressure gerekir. Cleanup backlog, challenge cardinality ve replica gecikmesi gözlenmeli. Authority okumaları primary ve aynı UOW’dadır. |
| Anahtar rotasyonu | Key ID/audience pin, en fazla proof TTL kadar ölçülü overlap ve acil iptalde fail-closed. Key ve signed proof yalnız trusted process/DB doğrulama sınırında kalır. HTTP, cookie, frontend ve logların parçası olmaz. Audit/response yalnız anahtarın doğruladığı transaction bağlamında çalışır. |

ÇMU yalnız aday başlangıç verisi kaynağıdır. ÇMU verisi bu deneye taşınmadı. Association creation audit, eski kayıt veya tahmini tarih/actor pozitif `RelationshipVerificationEvidence` üretmez. İlişki doğrulayıcısı, saklama, policy ve bootstrap ayrı işletim kararıdır. [C1-C.0](AUTHORIZATION_C1_C0_TRUST_BOUNDARY_DESIGN.md), [güvenlik karar sicili](SECURITY_DECISION_REGISTER.md).

## Doğrulama ve sonraki onay

İlk hedefli koşuda sekiz test, elle kurulan Identity options nedeniyle EF `PendingModelChangesWarning` ile fixture aşamasında durdu. Fixture mevcut `AddIdentityStorage` kaydını kullanacak şekilde düzeltildi. İkinci koşuda yedi test geçti. Bir lock probe, no-op ifadesinin sağ tarafında writer’ın okuyamadığı stamp’i referans aldığı için `42501` aldı. Bu ret ayrı assertion olarak korundu. No-op ölçümü için değişmemiş değer, fixture yöneticisinden parametre olarak sağlandı. Migration, warning policy, guard ve grant değiştirilmedi.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/RealSchemaAuthorizationSpike/Run-Spike.ps1
dotnet test tests/MegaMaintenance.UnitTests -c Release --filter 'FullyQualifiedName~InventoryQueryPlanTests|FullyQualifiedName~TypedAuthorizationDecisionTests'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/TrustedCommitSpike/Run-Spike.ps1
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
git diff --check
```

Yeni gerçek şema kontrollerinden terminal kanıtı:

```text
Existing B.2/B.3 returned Unavailable in a shared transaction. InventoryRead append rejected: SQLSTATE 23514.
Runtime/role/business-column denials: 42501. Authority and history-head no-op: 23514. Existing A2 stamp no-op: 1 row each, rolled back.
Actual membership lock timeout: SQLSTATE 55P03; pending actor evidence rolled back.
Shared backend/XID verified, separate migration histories, actor audit visible only after commit: False.
Shared backend/XID verified, separate migration histories, actor audit visible only after commit: True.
```

Reader önceki SERIALIZABLE snapshot üzerinden aktif üyelik döndürmek yerine `40001` verdi. `READ COMMITTED` iki sırada da `pg_blocking_pids` beklemesine girdi ve fresh okuma iptalden sonra üyelik döndürmedi. SQLSTATE’ler assertion ile denetlendi.

Son hedefli koşu ve yeniden çalıştırılan iki ayrı test grubunun özeti:

```text
PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
Concurrent old snapshots: committed/commit, 40001/statement
Natural deadlock: committed/commit, 40P01/statement
Serializable actual competing append: committed / 40001
Actual reverse asset lock race: 40P01 / committed
Test Run Successful.
Total tests: 118
     Passed: 118
Passed!  - Failed:     0, Passed:   198, Skipped:     0, Total:   198
SQLSTATE 23503; buffered=1; HTTP 503; no protected reply.
Spike total: 16 passed, 0 failed.
```

118 PostgreSQL integration testi sekiz yeni real-schema kontrolü içerir. TRX sayaçları 118 executed, 118 passed, 0 failed ve 0 notExecuted. 198 typed unit ve 16 sentetik C1-C.1b HTTP kontrolü ayrı koşulardır. Format doğrulaması ve `git diff --check` exit 0. Ham çıktılar `artifacts/c1-c1c-backend-targeted.log` ve `artifacts/c1-c1c-synthetic-http.log`. Integration TRX `artifacts/c1-c1c-bba7ce24ed3a4bbebf958c4a77696667/results/spike.trx`, unit TRX `artifacts/c1-c1c-unit/c1-c1c-unit.trx`.

118 başarılı testten sonra wrapper exit 1 döndü. PostgreSQL’in checkpoint ve fast shutdown işlemi varsayılan `pg_ctl` bekleme süresini aştı. Sunucu logu kapanışın sonradan tamamlandığını gösterdi. Runner kapanış için 180 saniye bekleyecek şekilde düzeltildi. Test, commit ve PostgreSQL durability ayarları korundu. Düzeltilen runner `-Filter 'FullyQualifiedName~RealSchemaAuthorizationSpikeTests'` ile sekiz testi yeniden geçirdi, `server stopped` yazdı ve exit 0 döndü. Ham tekrar çıktısı `artifacts/c1-c1c-delivery-check.log` altında.

Son hedefli koşularda başarısız veya atlanan senaryo yok. Tam backend ve frontend CI çalıştırılmadı. Canlı source graph/committed grant revoke, gerçek A2-to-signer, tam production UOW/audit/HTTP, doğrulanmış ilişki ve canlı signed-proof savepoint tekrar kabulü bu ölçümlerin dışındadır.

Production host regresyonu mevcut boş operation catalog, kanıt üretmeyen reader ve 16 operation reddini sınar. Frontend, production migration, ACL ve deployment kapsam dışıdır.

**Onaya açık ilk teknik karar.** Aday, ayrı NOLOGIN read owner ve fixed-signature EXECUTE yüzeyiyle aynı gerçek satırlarda lock almayı korumaktır. Doğrudan row-lock için gereken UPDATE ayrıcalığı, ilgili tabloda iş mutasyonu ve no-op dahil SQL UPDATE’i reddeden ayrı bir mekanizma ile sınanmalı. Mevcut writer’ları yeni read owner olarak kullanmak onların revoke, sürüm veya stamp yazma yetkisini de taşır. Alternatif koordinasyon satırı ancak bütün mevcut revoke ve inventory yazıcıları onu aynı sırada kilitlerse geçerlidir. Herhangi bir şema/guard, owner/ACL veya yazıcı protokolü değişikliği ayrı AGENTS.md §2 ve §6 onayı gerektirir.

Sonraki PR sırası, önce salt kilit modelini ve korumalı `InventoryRead` append sözleşmesini izole kanıtlamak, sonra gerçek trusted A2 adapter’ı/verifier ve B.2/B.3 transaction participant’larını tasarlamak, ardından aynı gerçek şemada C1 read UOW, actor/negative ACL, revoke, audit/commit ve HTTP yayın kabulünü birlikte çalıştırmaktır. Üretim kabulü için gerçek ilişki kaynağı, signer/key ve challenge işletimi, audit saklama ve aktivasyon ayrıca onaylanmalıdır. B1 trust koşulu karşılanmazsa B3 ayrı PR/adım olarak değerlendirilir.
