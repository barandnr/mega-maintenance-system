# B2.3 — Güvenli terminal konum ağacı

16 Kasım 2026, PR #17 görevi. Kullanıcı bu dar kapsamın iş ve teknik kararlarını devretti ve Domain, EF migration, gerçek PostgreSQL testleri, belgeleme, push ve Draft PR teslimini onayladı. Production migration/deployment ve main merge yetkisi verilmedi.

## Kararlar ve kapsam

Terminal doğal köktür; ayrı bir kök Location oluşturulmaz. Bir terminalin sıfır veya birden fazla doğrudan alt konumu olabilir. Aynı parent altında aynı adlı farklı kimlikler geçerlidir. Derinlik için modelde sabit sınır yoktur. Ad, kod, tür veya birleştirilmiş yol kimlik değildir. Zorunlu ada/pano/enstrüman tür kataloğu eklenmedi.

Öncelik Terminal → Konum → Cihaz'dır. B2.2 kuruluş/sağlayıcı/sözleşme/çağrı merkezi ilişkileri ertelendi; DD-01–DD-07 kabul geçmişi değiştirilmedi. Bu PR cihaz veya ilişki tablosu oluşturmaz. MEGA saha prosedürleri varsayılmadı.

Rename, reparent, pasifleştirme, silme, revizyon ve hareket geçmişi iş akışları uygulanmadı. ParentId değiştiren test SQL'i yalnız DB bütünlüğünü sınar; gerçek taşıma süreci değildir. Geçmiş korunmadan kullanıcıya rename/reparent imkânı açılmayacak.

## Domain ve saklama

`Location.Create` sunucu TimeProvider'ından UTC alır, PostgreSQL mikrosaniye hassasiyetine indirger. Boş Id/TerminalId, boş veya kendine eşit ParentId ve null/boş/yalnız Unicode whitespace ad reddedilir. Ad trim/normalize edilmez, maksimum uzunluk veya unique kuralı yoktur. 25 .NET whitespace karakterinin tamamı bağımsız test oracle'ı ile sınanır; DB CHECK, B2.1 ile aynı karakter kümesini kullanır.

| Kolon | PostgreSQL türü | Kural |
| --- | --- | --- |
| Id | uuid NOT NULL | PK, boş olamaz, kalıcı kimlik |
| TerminalId | uuid NOT NULL | Mevcut Terminal, boş olamaz, değişmez |
| ParentId | uuid NULL | Null: terminalin doğrudan altı; varsa boş/kendisi olamaz |
| DisplayName | text NOT NULL | En az bir whitespace dışı karakter |
| CreatedAtUtc | timestamptz NOT NULL | Sunucu UTC, değişmez |

`MaintenanceContext`, `maintenance."Locations"` tablosunu açık LocationConfiguration ile eşler. Alternate key `(TerminalId, Id)`, terminal FK'sı ve `(TerminalId, ParentId) → Locations(TerminalId, Id)` composite FK bulunur. Nullable parent için MATCH SIMPLE korunur; iki FK da RESTRICT'tir. Çocuk indeksi `(TerminalId, ParentId)`'dir. Cascade/SET NULL ve ad unique indeksi yoktur.

EF anahtar değişimini reddeder; TerminalId/CreatedAtUtc için after-save Throw davranışı vardır. DB row trigger'ı Id/TerminalId/CreatedAtUtc değişimini doğrudan SQL'de de `23514 / CK_Locations_Immutable` ile reddeder. Oluşturma zamanının güvenilir kaynağı uygulamadaki sunucu saatidir; doğrudan INSERT yetkisi olan işletim aktörü zaman değeri sağlayabilir. Tablo tek başına müşteri görünürlüğü veya erişim hakkı üretmez.

## Döngü ve transaction garantisi

Adjacency List tek nullable ParentId ile saklamayı basit tutar; atalar, alt ağaç ve yol recursive CTE ile hesaplanır. Path kalıcı kimlik değildir. Testler, slash içeren adlar dahil sıralı Id[] ve DisplayName[] bileşenlerini birlikte doğrular. TerminalId başlangıçta ve her recursive bağlantıda korunur.

Migration dört PL/pgSQL fonksiyonu ve beş trigger ekler:

1. BEFORE INSERT/UPDATE statement guard: isolation SERIALIZABLE değilse `25000`.
2. BEFORE UPDATE row guard: değişmez üç alanı korur.
3. AFTER INSERT ve AFTER UPDATE statement trigger'ları: NEW transition table'daki değişen satırlardan tüm ataları, statement'ın son hali üzerinden kontrol eder. Döngü `23514 / CK_Locations_Acyclic` üretir.
4. BEFORE DELETE/TRUNCATE statement guard: ayrı onaylı kaldırma süreci olmadığından `42501` üretir; yaprak silme dahil reddedilir.

UPDATE trigger'ında transition table ile yasak olan UPDATE OF sütun listesi kullanılmaz. Recursive kontrol `CYCLE` ile sonlanır; önceden bozuk veri olsa da sonsuz dolaşma oluşturmaz. Fiziksel tablo şemayla nitelenir. Fonksiyonlar VOLATILE, SECURITY INVOKER ve sabit `search_path = pg_catalog, pg_temp` ile çalışır. Geçici aynı adlı tablolar ve saldırgan session search_path kontrolü aşamaz; gerçek DB testi vardır.

Sadece satır kontrolü eşzamanlı yazmalara yetmez. Zorunlu SERIALIZABLE, trigger'ın ata okumalarıyla birlikte uyumsuz yazmaların ikisinin de commit etmesini engeller. Bu zorunluluk yalnız Location INSERT/UPDATE içindir; A2 veya genel sistem isolation ayarı değiştirilmedi. Transaction commit edilmeden başarı yayımlanmamalıdır.

`40001` tüm transaction'ın yeni snapshot ve güncel karar ile yeniden değerlendirilmesini gerektirir. Sadece SaveChanges'i tekrar çağırmak veya eski nesne/kararı kullanmak güvenli retry değildir. Bu PR production düzenleme API'si/genel retry servisi eklemez.

PostgreSQL 18 dayanakları: [CREATE TRIGGER](https://www.postgresql.org/docs/18/sql-createtrigger.html), [recursive CTE ve CYCLE](https://www.postgresql.org/docs/18/queries-with.html), [transaction isolation](https://www.postgresql.org/docs/18/transaction-iso.html), [uygulama tutarlılığı ve retry](https://www.postgresql.org/docs/18/applevel-consistency.html).

## Migration ve mevcut sınırların korunması

Yeni migration `20261116132335_AddTerminalLocations` yalnız Locations, anahtar/CHECK/FK, çocuk indeksi ve gerekli fonksiyon/trigger'ları ekler. Önceki InitialMaintenanceCore ve Identity migration dosyaları değişmedi. Maintenance history `maintenance.__EFMigrationsHistory`, Identity history `public.__EFMigrationsHistory` olarak ayrıdır. Startup migration çalıştırmaz.

İki migration sırası, tekrar MigrateAsync ve idempotent script'in iki çalışması gerçek boş sentetik DB'lerde sınanır. Mevcut Organizations/Terminals üçer alanlı bağımsız kimlik olarak kalır; eski migration'ın yalnız iki tablo kurduğu test korunur. Yeni Down veri kaybı yaratacak DROP yapmaz; B2.1 gibi açıkça NotSupportedException verir. Geri dönüş ayrı onaylı, veri koruyan işletim planı gerektirir.

EmptyOperationCatalog, UnavailableAuthorizationEvidenceReader, BusinessAccess, default/fallback policy, A2 cookie/session/CSRF, Identity ve hesap/rol atama kodu değiştirilmedi. Yeni API veya frontend yoktur. Gerçek Production host testinde uç sayısı hâlâ yedidir; Location yolları anonim için 401, gerçek A2 session sahibi için 403 döner. Catalog/evidence boş kalır; Location INSERT kullanıcı, rol, atama veya session oluşturmaz. B1.1'in tek kuruluşlu kaynak sözleşmesi sahte OrganizationId ile genişletilmedi.

## Doğrulama kapsamı

Testler yalnız loopback üzerindeki açıkça seçilmiş, adı _tests ile biten sentetik PostgreSQL 18 veritabanında çalışır. Yerel sunucu 18.7; .NET SDK 10.0.404, runtime/EF Core 10.0.15, Npgsql/EF sağlayıcısı 10.0.3. Yeni paket veya sürüm değişikliği yoktur. HTTPS regresyonları güvenilir geliştirme sertifikasıyla gerçek Chromium kullanır.

Unit testler kimlik, parent, ad, Unicode, UTC/mikrosaniye ve bağımsız aynı adlı konumları sınar. Integration testleri EF ve doğrudan SQL ile FK/CHECK/NULL/PK, çoklu kök, kardeş adları, beş katman, değişmezlik, isolation, kaldırma guard'ı ve recursive terminal izolasyonunu sınar. Gerçek pg_catalog kontrolleri FK MATCH SIMPLE/RESTRICT ve fonksiyon güvenlik ayarlarını doğrular.

İki gerçek bağlantı kontrollü barrier ile eski snapshot'larını alır. Snapshot hazırlığı Locations okumaz; diğer parent bağına ilişkin SSI okuma bağımlılığını trigger oluşturmalıdır. Karşılıklı parent değişikliğinde yalnız biri commit eder, diğeri 40001 alır. Kazanan bağ yeni transaction'da okunur; kaybeden niyet tekrar denendiğinde döngü olarak reddedilir ve ağaç değişmez. Alternatif geçerli hedefle yeni işlem başarılıdır. Bağımsız iki niyet de varsa SSI çatışmasından sonra taze transaction'la geçerli sonuca ulaşır.

Tek transaction'da birden çok statement, tek statement'da çoklu INSERT/UPDATE ve doğrudan/dolaylı döngüler ayrıca reddedilir; hata öncesi sağlam durum korunur. İlk geliştirme denemelerinde yarış testi temizleme kodunun tamamlanmış transaction'a ikinci rollback çağrısı SQLSTATE'i maskelemişti. Transaction yaşam döngüsü await using ile düzeltildi; güvenlik beklentileri gevşetilmedi.

## Çalıştırılan komutlar ve gerçek sonuçlar

Son yerel tam kontrol, 16 Kasım 2026:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

Fixture için önceden doğrulanmış MEGA_TEST_POSTGRES_CONNECTION kullanıldı. Locked restore, Release build, format verify, dokuz coverage gate regresyonu, unit/integration ve coverage bu betiğin içindedir. Son terminal çıktısından:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   137, Skipped:     0, Total:   137, Duration: 2 s - MegaMaintenance.UnitTests.dll (net10.0)
Passed!  - Failed:     0, Passed:   245, Skipped:     0, Total:   245, Duration: 33 s - MegaMaintenance.IntegrationTests.dll (net10.0)
Domain 100,00% (46/46)
Application 100,00% (70/70)
Infrastructure 99,51% (1837/1846)
Api 97,84% (227/232)
Backend 99,36% (2180/2194), minimum 81%
Coverage gate passed.
```

Önceki 100 unit / 181 integration üzerine 37 unit ve 64 integration örneği eklendi; mevcut doğrulamalar kaldırılmadı veya skip edilmedi. Dokuz gate regresyonundaki kasıtlı düşük coverage senaryolarının exit 1 üretmesi beklenen başarılı doğrulamadır. Son TRX/Cobertura: `artifacts/test-runs/8d03b4c3-ab74-42be-b459-50c5b8575c4d/`. Tam konsol kaydı `artifacts/b23-backend.log` içindedir; artifacts Git dışında kalır.

Frontend dizininde aşağıdaki komutlar exit 0 verdi:

```powershell
npm.cmd run typecheck
npm.cmd run lint
npm.cmd run build
npm.cmd run test:coverage
npm.cmd run test:e2e
```

Windows'ta npm.ps1 yürütme politikası nedeniyle npm.cmd kullanıldı. İlk frontend toplu komutunda ErrorActionPreference=Stop, native stderr'deki NO_COLOR/FORCE_COLOR uyarısını hata saydı; test:e2e daha sonra uyarıyı gizlemeden, gerçek exit kodu korunarak çalıştırıldı. Son sonuç:

```text
Test Files  2 passed (2)
     Tests  32 passed (32)
Lines        : 97.7% ( 85/87 )
14 passed (20.1s)
```

Typecheck/lint sessiz başarı, Vite build `built in 587ms` verdi. Loglar `artifacts/b23-frontend-*.log` dosyalarındadır. Renk ortamı uyarıları son E2E kaydında durur; test hatası değildir. Son tam kontrollerde başarısız/atlanan test yoktur. Geliştirme sırasındaki test yardımcısı ve komut başlatma hataları yukarıda ayrı kaydedildi.

`git diff --check` exit 0, çıktı boş. Migration delta SQL'i şu komutla üretildi ve incelendi:

```powershell
./artifacts/tools/dotnet-ef.exe migrations script 20261116115544_InitialMaintenanceCore --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --configuration Release --no-build --output artifacts/b23-maintenance-forward.sql
```

EF CLI 10.0.15 kullanıldı. Delta yalnız Locations CREATE TABLE, bir CREATE INDEX, dört CREATE FUNCTION, beş CREATE TRIGGER ve yeni migration history kaydı içerir. Eski tabloları ALTER/DROP etmez. Migration uygulaması yalnız sentetik test DB'lerindedir; production migration, deployment, main merge ve production yük testleri çalıştırılmadı. Bunlar onaylanan teslim kapsamında değildir. CI'nin gerçek sonucu Draft PR açıklamasında son commit SHA'sıyla ayrıca kaydedilir.

## Riskler ve sonraki aşama

- Derinlik için iş sınırı yoktur; büyük ağaç/batch performansı ve SSI tekrar oranları için üretim yük kapasitesi bu PR'de ölçülmedi. Geçerli bağımsız işlemler de 40001 alabilir.
- Guard'lar normal DML sınırıdır. DDL sahibi/yetkili DBA trigger'ları devre dışı bırakabilir veya şemayı değiştirebilir. Production runtime rolünün DDL/trigger kapatma yetkileri olmamalı; gerçek rol/ACL dağıtımı bu PR'de yapılmadı.
- SECURITY INVOKER kontrolü tüm ilgili ataları okuyabilmelidir. Mevcut model RLS eklemez. Gelecekte satır gizleyen RLS/ayrıcalık düzeni eklenirse döngü kontrolünün tam görünürlüğü ayrıca incelenmeli; mevcut garantiler körlemesine taşınmamalıdır.
- Ayrıcalıklı doğrudan DisplayName/ParentId UPDATE, bütünlüğü bozmasa da geçmişi kaybettirebilir. Geçmiş/revizyon modeli henüz yoktur; kullanıcıya düzenleme yolu açılmaz.
- DB'deki terminal izolasyonu parent bağlarını korur; gerçek kullanıcı sorgu yetkilendirmesinin yerini almaz. Gerçek kaynak erişimi B1/C1 tasarımı ve onayı bekler.

Sonraki öneri ayrı onayla konum revizyon/geçmiş modelini tasarlamak; ardından gerçek rename/reparent akışları için tarihsel kimlik, yetki, transaction ve denetim sözleşmelerini belirlemektir. Cihaz aşaması ayrı kapsamdadır.
