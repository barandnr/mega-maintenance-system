# B2.7-A/B — Kayıt sorumluluğu ve audit temeli

18 Kasım 2026. Uygulama temeli: PR #22 merge commit'i `e0db90a9453f8f42605b97c928a3a2bf23a55d12`. GitHub merged durumu ve temiz `main = origin/main` doğrulandı; `feature/record-responsibility-audit-b2-7` bu main'den açıldı. [Onaylı tasarım](AUTHORIZATION_C1_DESIGN.md), özellikle 15, 17 ve 22. bölümler esas alındı. Tasarım belgesi değiştirilmedi.

> P1 düzeltmesi: İlk teslimde gerçek HTTP factory migration hesabıyla çalışıyordu.
> İlk test kanıtları gerçek API role separation kanıtı sayılmaz. Ayrı runtime
> bağlantısı, yeni ACL migration'ı, legacy correlation incelemesi ve güncel
> doğrulama için [P1 teknik raporuna](RECORD_AUDIT_ROLE_SEPARATION_P1.md) bakın.

## Amaç ve kapsam

İki mantıksal yapı uygulanır: append-only **RecordResponsibilities** ve **AuditEvents**. Kayıt oluşturma sorumluluğu, fiziksel sahiplik, servis sorumluluğu ve authorization farklı kavramlardır. Actor bilgisi erişim hakkı üretmez. Mevcut domain entity'lerine owner/creator/verification alanı eklenmedi.

C1 association/membership/terminal-grant/permission-grant tabloları, gerçek business access, endpoint, kullanıcı/rol/permission ataması, seed, portal, login UI, MFA veya deployment eklenmedi. Provider/Supplier/OwnerOrganization yoktur. Mevcut yedi auth/health endpoint'i ve kapalı BusinessAccess kataloğu korunur.

## Gerçek kod incelemesi

| Mevcut yapı | Tespit ve B2.7 sonucu |
| --- | --- |
| A1 IdentityStorageContext | Pasif hesap varsayılanı, değişmez AccountKind, kapalı iş rolü atama; aynen korundu |
| A2 IdentityAuthenticationSessions | Cookie'deki hesap/session kimliği DB'de doğrulanıyor; hesap önce kilitleniyor; aktiflik, MFA, security stamp, revoke ve idle/absolute expiry birlikte kontrol ediliyor |
| A2 transaction sınırı | İlk cookie doğrulaması transaction'ı bitiriyor; bu nedenle mutation transaction'ında yeniden doğrulama gerekli |
| B1.1 BusinessAccess | EmptyOperationCatalog ve UnavailableAuthorizationEvidenceReader bütün ortamlarda kapalı; değiştirilmedi |
| MaintenanceContext | Önceki 10 entity'ye iki DB-owned entity eklendi; Identity context'e yeni entity/migration eklenmedi |
| B2.3/B2.5/B2.6 | Location SERIALIZABLE; Position append-only revision; Installation READ COMMITTED, Asset → history head → Position sırası ve transaction marker'ları korundu |
| ActorUserId / effective zamanlar | Eski NULL-only kurallar değiştirilmedi; yeni actor kanıtı sidecar/audit'tedir |

SDK 10.0.404, .NET/EF Core/Identity 10.0.15 paketleri, Npgsql/provider 10.0.3 ve gerçek PostgreSQL 18.7 kullanıldı. Yeni paket/teknoloji eklenmedi. Kaynak ve migration incelemesi yalnız model varsayımına dayanmadı.

## Veri modeli

### RecordResponsibilities

UUID Id; TargetKind ve typed nullable target kolonları; WorkTerminalId/WorkOrganizationId; şimdilik NULL-only WorkAssociationId; CreatedByAccountId; CreatedRecordedAtUtc; ObservedAtUtc; OriginKind; zorunlu CreationAuditEventId.

Desteklenen hedefler Organization, Terminal, Location, LocationRevision, FunctionalPosition, PositionRevision, PhysicalAsset ve AssetInstallation'dır. CHECK, her kind için yalnız doğru anahtar bileşenlerini kabul eder. Location/Position composite terminal-ID, revision'larda terminal-ID-revision FK'ları gerçek kaynaklara bağlanır. Diğer hedeflerde gerçek PK FK'sı vardır. Revision numarası eksik veya sıfır olamaz. `UNIQUE NULLS NOT DISTINCT` aynı typed hedefe ikinci responsibility'yi engeller.

CreatedByAccountId, public.AspNetUsers'a **ON DELETE RESTRICT** FK'dır. Kaydın oluşturulma kanıtıdır; ownership veya terminal erişimi değildir. Work bağlamı yalnız gerçek kaynak satırından bilinen veridir. Asset'te terminal/kuruluş bilinmiyorsa NULL kalır; son Installation veya bugünkü müşteri ilişkisiyle doldurulmaz. WorkAssociationId, C1 tablosu olmadığı için NULL-only'dir.

### AuditEvents

EventKind, ActorKind/ActorAccountId, aynı typed target bileşenleri, ScopeTerminalId/ScopeOrganizationId, RelatedResponsibilityId, şimdilik NULL-only RelatedGrantId, sayısal ReasonCode/Outcome, DB RecordedAtUtc, bağımsız CorrelationId ve DB transaction kimliği taşır. Cross-context actor FK'sı RESTRICT'tir. Responsibility–creation audit bağı ve deferred ters FK atomik bütünlüğü destekler.

Serbest string, JSON/JSONB, request dump, müşteri metni, iç not veya diagnostic payload kolonu yoktur. Parola/hash/cookie/token/CSRF/connection string/ham A2 session ID saklanmaz. DB transaction kimliği, A2 session kimliği değildir. CorrelationId sunucuda bağımsız üretilir; session/hesap/istemci header'ından türetilmez.

Static AuditEventKind kataloğu record mutation, responsibility creation, gelecekteki grant/revoke/terminal assignment/role/association, sensitive/inventory read ve denied/IDOR/security ailelerini ifade eder. C1 ailelerinin katalogda bulunması çalışan bir C1 writer veya authorization izni değildir. Mevcut writer yalnız kendi actor başlangıcı ve record capture olaylarını üretir.

## Actor provenance ve transaction

```text
Mevcut HTTPS MegaSession cookie doğrulaması
  → server-side SessionUser + iç session claim eşleşmesi
  → IRecordActorContext
  → RecordAuditTransaction (RC veya Location için SERIALIZABLE)
  → A2 account/session DB yeniden doğrulaması ve SHARE kilitleri
  → korunan transaction actor kanıtı
  → mevcut business writer / EF mutation
  → zorunlu audit + responsibility capture
  → deferred bütünlük ve son actor süre kontrolü
  → COMMIT
```

API adaptörü HTTPS, authentication scheme, server session marker'ı ve hesap ID eşleşmesini gerektirir. Body, role claim, header veya GUC'den actor almaz. Public SessionUser/cookie yapısı değiştirilmedi. Infrastructure-only kullanımda varsayılan actor context kullanılamaz ve işlem reddedilir.

`record_audit_begin_actor` aynı transaction'da A2 AspNetUsers satırını, ardından eşleşen UserSessions satırını SHARE kilitler. Gerçek aktiflik/MFA/stamp/revoke/idle/absolute koşulları tekrar okunur. Önceki cookie kontrolü tek başına yeterli değildir. SQL parametreleri yalnız doğrulanmış server context'ten gelir; DB current_user insan actor olarak kullanılmaz.

İki tablo sınırını korumak için actor başlangıcı, AuditEvents içinde dahili `ActorValidated` olayıdır: yalnız actor, bağımsız correlation, mevcut `xid8` ve son geçerlilik zamanı. Session ID veya stamp kopyalanmaz. Transaction başına bir actor kaydı unique index ile korunur. Yalnız korunan writer bu tabloya INSERT edebilir; runtime actor kanıtı üretemez veya eski transaction kanıtını yeniden kullanamaz. Bu kanıt authentication provenance'ıdır; BusinessAccess Allow veya terminal hakkı değildir.

Her INSERT/UPDATE sonrası capture, sabit hedef eşlemesinden RecordMutation audit'i üretir. INSERT ayrıca ResponsibilityCreation audit'i ve AuthenticatedCreation sidecar üretir. Yeni sidecar'ın zamanı DB tarafından atanır. Yeni kayıt için sidecar ve zorunlu iki audit eksikse deferred constraint/RI kontrolleri commit'i reddeder. Eski kayıt güncellendiğinde creation sidecar'ı değiştirilmez; yeni mutation audit'i eklenir.

RecordAuditTransaction callback, SaveChanges, son actor kontrolü ve commit'i aynı connection/transaction'da tamamlar. Hata halinde transaction disposal tamamlanmamış işi rollback eder, change tracker temizlenir. Başarısız COMMIT zaten transaction'ı tamamlamış olabilir; ikinci rollback ile asıl DB hatası maskelenmez. `40001`/`40P01` gizlenmez veya kısmi otomatik retry yapılmaz. Gelecek C1 caller bütün authorization + mutation işlemini yeni transaction'da değerlendirmelidir.

Hesap/session kilitleri mutation'dan önce alınır. Sonraki B2.6 Asset → head → Position sırası değiştirilmedi. Pasifleştirme önce commit ederse mutation reddedilir; mutation önce kilitlenirse gerçek A2 pasifleştirme onun bitişini bekler. Süre sonu capture ve son komut öncesinde tekrar kontrol edilir; expiry/commit'in fiziksel anını eşitleyen ek garanti iddia edilmez.

## Migration ve legacy capture

Yeni migration: **20261118063039_AddRecordResponsibilityAudit**. Önceki migration dosyaları değiştirilmedi. Model snapshot yalnız iki yeni yapı için genişletildi. Identity ve Maintenance migration history'leri ayrı kalır; B2.7 öncesinde Identity A2 zorunludur. Eksik Identity, unsafe role veya beklenmeyen ACL, bütün migration'ı geri alır. Down geçmişi düşürmek yerine NotSupportedException verir.

Operator önkoşulu [prepare-record-audit-role.sql](../ops/postgresql/prepare-record-audit-role.sql) dosyasıdır. EF/runtime bu script'i çalıştırmaz. Bu görevde yalnız açık opt-in, loopback, PostgreSQL 18, sentetik `*_tests` kümelerinde çalıştırıldı. Production migration/deployment yapılmadı.

Migration sekiz kaynak tabloyu ACCESS EXCLUSIVE kilitleyerek legacy kümesini sabitler. Operatörün yazmaları durdurması gerekir; aktif eski writer ile lock/SSI/deadlock çatışması bütün migration'ı kapatabilir. Actor/verification tahmin edilmez. Her mevcut hedef LegacyObservation, NULL creator ve gerçek ObservedAtUtc ile alınır. Source timestamp eşlemesi:

| Kaynak | Kullanılan mevcut kayıt zamanı |
| --- | --- |
| Organization / Terminal / Location / FunctionalPosition / PhysicalAsset | CreatedAtUtc |
| LocationRevision / PositionRevision | RecordedAtUtc |
| AssetInstallation | OpenedRecordedAtUtc |

Mevcut sekiz normal modelde kaynak zamanı zorunludur. Kaynak gerçekten NULL ise CreatedRecordedAtUtc NULL kalır; gözlem zamanı yaratılma tarihi yapılmaz. Bunun için yalnız izole test DB'de hasarlı legacy veri fault injection'ı kullanıldı; production migration kaynak NOT NULL kurallarını gevşetmez. Sonradan eksik sidecar'a sahip yeni kayıt legacy sayılmaz.

Legacy kimlikleri typed anahtardan deterministik üretilir; çakışma sessizce yutulmaz. Idempotence EF migration history üzerinden sağlanır: MigrateAsync ve üretilen idempotent SQL tekrarlandığında eski veri/kimlik/audit sayısı değişmez. Firma, terminal, eski actor veya doğrulayıcı yeniden atanmaz.

## DB korumaları ve güven sınırı

- Gerçek FK/CHECK/NOT NULL/UNIQUE, server recording zamanı, typed reference ve deferred atomiklik vardır.
- Audit/responsibility UPDATE/DELETE/TRUNCATE statement guard'ları boş DML ve CASCADE dahil reddeder; normal runtime SELECT/INSERT/EXECUTE/SET ROLE yolu yoktur.
- Yeni `mega_record_audit_writer` NOLOGIN/NOSUPERUSER/NOCREATEDB/NOCREATEROLE/NOINHERIT/NOREPLICATION/NOBYPASSRLS'dir. Runtime üye yapılmaz; migration rolünün SET yetkisi açıkça doğrulanır.
- SECURITY DEFINER fonksiyonları sabit search_path ve nitelikli tablo adları kullanır. PUBLIC execute kaldırılır; şema CREATE geçici owner aktarımı sonunda geri alınır. Beklenmeyen default ACL sessizce temizlenmek yerine migration'ı reddettirir.
- A2 satır kilidi için özel rolün yalnız gerekli account/session kolonlarında SELECT ve **ConcurrencyStamp kolonunda UPDATE** hakkı vardır. IsActive, MFA, SecurityStamp, UserId, revoke/expiry veya parola/hash üzerinde yazma hakkı yoktur. Bu stamp hakkı kimlik/yetki genişletmez; yalnız denial/concurrency etkisi olabilir. [PostgreSQL 18 SELECT satır kilidi ayrıcalığı](https://www.postgresql.org/docs/18/sql-select.html).
- Eski history/installation rollerinin ACL'leri, function gövdeleri, marker'lar ve isolation/sequence kuralları değiştirilmedi. Yeni capture yalnız ek korumadır.
- Uygulama süreci, migration operatörü ve DBA trusted sınırdır. Tablo sahibi/superuser DDL ile korumaları kaldırabilir; kriptografik inkâr edilemezlik veya ele geçirilmiş sunucuya karşı insan kimliği garantisi ileri sürülmez.

## Test matrisi

| Kullanıcı kabul maddeleri | Gerçek otomatik test alanı |
| --- | --- |
| 1–2, 18–19 | RecordAuditTests atomik commit; missing responsibility, audit fault ve deferred commit rollback; RecordAuditTransactionTests complete retry |
| 3–6, 26–27 | RecordAuditHttpTests gerçek A2 cookie + geçerli yabancı hesap ID/role/CreatedAt/VerifiedBy spoof; server-only context; RecordAuditTests gerçek actor |
| 7, 29 | RecordAuditSecurityTests gerçek actor RESTRICT FK ve gerçek IAccountStorage soft deactivation sonrası history korunması |
| 8–11, 28 | Sekiz kind legacy capture, aynı source timestamp, NULL actor; izole eksik source zamanı; unknown audit actor |
| 12–15, 20–22 | Owner/runtime INSERT/UPDATE/DELETE/TRUNCATE CASCADE; protected function ve SET ROLE retleri |
| 16–17 | Yanlış kind, eksik revision, gerçek cross-terminal composite FK ve duplicate responsibility |
| 23–25 | String/payload/secret kolonlarının yokluğu, client özel metinleri reddi, bağımsız correlation ve ham session ID'nin bulunmaması |
| 30 | EmptyOperationCatalog/UnavailableAuthorizationEvidenceReader, runtime audit SELECT reddi, yedi gerçek endpoint ve C1 tablosu bulunmaması |
| 31, 34 | İki bağlantıda gerçek unique-index bekleyişi: creator commit/rollback ile competing responsibility'nin duplicate/orphan reddi |
| 32 | Pending mutation bekleyen creator; koşullu audit failure ile ilk transaction'ın tamamı rollback, ikinci complete commit |
| 33 | Gerçek A2 DeactivateAsync ve mutation iki commit sırası, hesap lock bekleyişi |
| Ek güvenlik | Gerçek 40P01, gerçek eski-snapshot 40001, complete-unit retry/no hidden retry, session expiry, unsafe role/default ACL ve idempotent migration |

Önceki testler kaldırılmadı. B2.1–B2.6 stage testleri artık açık B2.6 migration sınırını kullanır; tarihsel bağımsız migration sırası, footprint ve eski SQL protokolleri bu sınırda korunur. B2.7 testleri ayrı gerçek DB'lerde son migration üzerinde çalışır; Identity-first değişikliği, eski fonksiyonların aynılığı ve latest şemadaki B2.6 taşıma/atomiklik kuralları ayrıca doğrulanır. Bu ayrım yeni DB guard'ını test fixture'da kapatmaz veya C1 erişimi açmaz.

## Doğrulama kanıtı

Son tam backend komutu, yalnız izole test bağlantıları process environment'a aktarıldıktan sonra çalıştırıldı:

```text
powershell.exe -NoProfile -ExecutionPolicy Bypass -File artifacts/b27-full-backend.ps1
# Wrapper: scripts/Test-Backend.ps1
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   332, Skipped:     0, Total:   332
Passed!  - Failed:     0, Passed:   808, Skipped:     0, Total:   808
Domain 100,00% (141/141)
Application 100,00% (71/71)
Infrastructure 99,79% (5792/5804)
Api 97,94% (238/243)
Backend 99,73% (6242/6259), minimum 81%
Coverage gate passed.
```

Son tam koşuda başarısız veya skipped test yoktur. Önceki 319 unit/730 integration korunur; 13 unit ve 78 integration senaryosu eklenmiştir. TRX/Cobertura: `artifacts/test-runs/a2fd71ac-c926-4e7e-94ad-05642e1f1e88`; tam log `artifacts/b27-backend-final.log`. Hedefli 62 integration, 13 yeni unit ve düzeltilmiş 7 yarış sonucu tam suite sayısına ayrıca eklenmez.

Frontend komutları:

```text
cd frontend
npm.cmd run typecheck
> tsc --noEmit
npm.cmd run lint
> eslint . --max-warnings 0
npm.cmd run build
> tsc --noEmit && vite build
✓ built in 768ms
npm.cmd run test:coverage
Test Files  2 passed (2)
Tests  32 passed (32)
Lines 97.7% (85/87)
```

```text
npm.cmd run test:e2e
Running 14 tests using 10 workers
14 passed (2.2m)
git diff --check
# exit 0, çıktı yok
```

Frontend typecheck/lint/build, 32 component ve 14 desktop/mobile Chromium testi başarılıdır; çalıştırılmayan kalite kapısı yoktur. Yerel ignored kanıtlar `artifacts/b27-*`, `frontend/playwright-report` ve `frontend/test-results` altındadır. CI sonuçları Draft PR açıklamasında gerçek HEAD ve run bağlantılarıyla ayrı kaydedilir.

İlk koşularda bulunan ve düzeltilen sorunlar: NOINHERIT owner aktarımından sonra execute grant sırası; başarısız commit sonrasında ikinci rollback'in asıl hatayı maskelemesi; PostgreSQL RESTRICT/ TRUNCATE beklentileri; yarış fixture'ının FK yerine unique çatışmasını beklemesi ve DDL ile yapay deadlock yaratması. Başarısız ilk TRX'ler korunur. Test veya güvenlik kontrolü kaldırılarak sonuç gizlenmedi.

## Bilinen sınırlar ve C1'de yapılacaklar

Bu temel gerçek kullanıcıya business mutation veya audit okuma yetkisi vermez. Future use-case, mevcut BusinessAccess üzerinden pozitif kaynak/işlem kararını, parent/record scope'unu ve bu UOW'yi birlikte bağlamalıdır. Modelde gerçek association/membership/grant yoktur. Private iş kaydı bağlamı ve normal/sensitive read/denial audit facade'ları C1/modül uygulamasına aittir; static event katalogları bunları bugün çalıştırmaz.

Generic Verified durumu veya doğrulama prosedürü açılmadı. İlk admin/operator/activation, audit retention/kapasite/backup/restore, migration bakım penceresi, dar production facade ACL'leri ve lock/timeout yük kanıtları production önkoşuludur. Pozitif authorization cache, MFA, kullanıcı UI'ı, mevcut kayda sahte actor atama ve production deployment yapılmadı. Sonraki aşama ayrı onaylı C1-A authority deposudur; B2.7 testleri tasarım belgesindeki bütün 56 C1 senaryosunun tamamlandığı iddiası değildir.
