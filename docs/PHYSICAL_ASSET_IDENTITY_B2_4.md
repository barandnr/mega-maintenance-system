# B2.4 — Fiziksel cihaz kimliği ve envanter temeli

17 Kasım 2026, PR #19 görevi. Kullanıcı Seçenek A'yı açıkça onayladı: bağımsız fiziksel cihaz kimliği, temel alanlar, additive Maintenance migration, değişmezlik/silme koruması ve gerçek PostgreSQL testleri. Bu belge yeni saha prosedürü veya erişim hakkı onaylamaz.

## Kalıcı kimlik ve alanlar

`PhysicalAsset` fiziksel cihazın kendisidir. `Id`, sunucu tarafında sağlanan kalıcı UUID'dir; boş UUID reddedilir. Seri, model, ad veya konumdan türetilmez. Aynı ad ve seriyle ayrı cihazlar saklanabilir; otomatik birleştirme yoktur.

| Alan | PostgreSQL | Anlam |
| --- | --- | --- |
| Id | uuid NOT NULL, PK | Kalıcı, boş olmayan kimlik |
| DisplayName | text NOT NULL | Boş/yalnız .NET whitespace olamaz; unique değil |
| Manufacturer | text NULL | Bilinmiyorsa NULL; sağlanmışsa boş olamaz |
| Model | text NULL | Bilinmiyorsa NULL; sağlanmışsa boş olamaz |
| SerialNumber | text NULL | Durumla tutarlı; unique değil |
| SerialNumberPresence | smallint NOT NULL | Unknown=0, Provided=1, Absent=2 |
| CreatedAtUtc | timestamp with time zone NOT NULL | Sunucu UTC kayıt anı |

Unknown ve Absent durumlarında seri NULL olmalıdır. Provided durumunda NULL/boş/yalnız whitespace reddedilir. CHECK açık `IS NOT NULL` içerir; SQL UNKNOWN sonucuyla Provided+NULL geçemez. Absent, seri numarasının olmadığının kaydedilmesidir; üretici doğrulama prosedürü oluşturmaz.

`MaintenanceConstraints` içindeki 25 .NET whitespace karakteri metin CHECK'lerinde yeniden kullanılır. Türkçe, Unicode, baştaki/sondaki boşluklar ve seri yazılışı korunur; trim, büyük harf, slug veya tire silme yoktur. Bilinmeyen marka/model/seri için sahte metin üretilmez. Üretici/model kataloğu, uzunluk veya benzersiz ad kısıtı eklenmedi.

Domain factory mevcut `TimeProvider` yaklaşımını izler. UTC anı PostgreSQL mikrosaniye hassasiyetine aşağı yuvarlanır. CreatedAtUtc yalnız envanter kaydının oluşturulma zamanıdır; üretim, satın alma veya fiziksel kurulum tarihi değildir. Doğrudan SQL kullanabilen güvenilir migration/DBA hesabının ilk INSERT'teki tarih iddiası bağımsız fiziksel olay kanıtı değildir.

Seri tekrar uyarısının veri temeli korunur; sorgu/API/uyarı arayüzü yoktur. Yetkisiz terminaldeki cihazın varlığını veya eşleşme sayısını sızdırmayan sorgu sınırı ayrıca tasarlanmalıdır. Kanıtlanmış sorgu olmadığı için seri dahil ek indeks yoktur; yalnız PK vardır.

## Terminal, konum ve erişim sınırı

TerminalId, OrganizationId, LocationId, CurrentLocationId ve PlacementId eklenmedi. Kayıt sorumluluğu, aidiyet ve aktif fiziksel yerleşimin aynı ilişki olduğu kabul edilmedi. Terminal bilinmiyorsa sahte terminal/kuruluş veya wildcard kaynak bağlamı üretilmez. Kapsamsız kimlik, müşterinin okuyabildiği kayıt anlamına gelmez.

InventoryCode, kategori/tür, yaşam döngüsü durumu, kurulum/garanti/bakım zamanı, JSON/EAV, stok/parça/BOM ve yazılım kurulumu kapsam dışıdır.

A1/A2, BusinessAccess, B1.1 boş üretim kataloğu ve varsayılan ret değişmedi. Yeni HTTP endpoint, frontend, kullanıcı/rol ataması, personel genel erişimi veya duplicate-search servisi yoktur. C1 ve güvenilir kaynak kapsamı tamamlanmadan cihaz görünürlüğü açılmaz. Geçmiş bakım/servis erişimi yalnız cihazın güncel terminalinden türetilemez.

## Değişmezlik ve silme koruması

Domain property setter'ları private'tır. EF bütün alanlarda `AfterSaveBehavior.Throw` kullanır; anahtarın değiştirilmesini EF ayrıca reddeder.

`maintenance.physical_assets_reject_mutation()` SECURITY INVOKER fonksiyonu, sabit `search_path=pg_catalog,pg_temp` ile koşulsuz 42501 üretir. BEFORE STATEMENT trigger UPDATE, DELETE ve TRUNCATE'i reddeder. Boş tablo, no-op UPDATE ve sıfır satır etkileyen komutlar da reddedilir. INSERT kısıtlarla korunur; bu tabloya SERIALIZABLE veya terminal kilidi zorunluluğu eklenmedi. UPDATE içeren upsert düzenleme yolu değildir.

Fonksiyonun PUBLIC EXECUTE hakkı kapalıdır; runtime'a tablo veya fonksiyon hakkı verilmez. Geçici bypass, aktör GUC'si veya gizli servis anahtarı yoktur. Gelecekte metadata düzeltmesi için onaylı geçmiş/revizyon mekanizması gerekir; bu aşamanın değişmezliği bilgilerin sonsuza kadar düzeltilemeyeceği iş kuralı değildir.

Güven sınırı: yeterli ayrıcalıktaki tablo/şema sahibi veya DBA DDL ile korumaları değiştirebilir. Kriptografik dış denetim iddiası yoktur. Normal runtime owner, superuser, CREATEROLE veya trigger yöneticisi olmamalıdır.

## Migration ve ayrıcalıklar

`20261117072527_AddPhysicalAssetIdentity` yalnız PhysicalAssets, PK, altı CHECK, bir guard fonksiyonu ve bir trigger ekler. FK, seri unique veya ek indeks yoktur. Eski migration dosyaları ve Identity migration'ları değişmedi. Eski altı Maintenance tablosuna ALTER/DROP, seed veya backfill yoktur. Snapshot yalnız yeni entity'yi ekler.

Yeni tabloda owner dışındaki herhangi bir ACL grant'i migration'ı 42501 ile durdurur. Fonksiyonun varsayılan PUBLIC EXECUTE hakkı kaldırılır; başka principal'a beklenmeyen fonksiyon grant'i reddedilir. Schema/global default privilege üzerinden PUBLIC/runtime erişimi sessizce devralınmaz. DDL ve history kaydı aynı migration transaction'ında geri alınır. Operator hatalı default privilege'i inceleyip düzeltmeden migration devam etmez; default privilege politikası migration tarafından değiştirilmez.

Yeni cluster rolü, history owner üyeliği veya runtime DML grant'i eklenmez. PR #18'in ayrı operator hazırlığı `ops/postgresql/prepare-location-history-role.sql` hâlâ zorunludur; history fonksiyonları/izinleri değiştirilmez. Down, veri kaybettiren DROP yerine NotSupportedException üretir; ayrı onaylı veri koruma planı gerekir. Uygulama başlangıcında migration yoktur. Production migration/deployment yapılmadı.

## Gerçek PostgreSQL test kapsamı

.NET SDK 10.0.404, EF Core/ASP.NET Core 10.0.15 ve Npgsql/sağlayıcı 10.0.3 korunur; paket/lock değişikliği yoktur. Bu göreve ait yeni sentetik PostgreSQL 18.7 cluster'ı, loopback 15435 ve `mega_assets_b24_tests` kullanıldı. Açık izole-cluster opt-in ve mevcut fixture'ın ayrı admin/migration/runtime/NOLOGIN history writer modeli korundu. Yalnız yeni sentetik cluster'da loopback trust kullanılır; production kimlik doğrulama önerisi değildir. Mevcut cluster veya roller değiştirilmez; testler DB/rol silmez.

116 yeni unit örneği: tüm .NET whitespace karakterleri, null/boş alanlar, enum/seri kombinasyonları, Unicode korunması, aynı ad/seriyle bağımsız kimlik ve UTC/mikrosaniye.

154 yeni integration örneği: doğrudan SQL PK/CHECK/NULL/type reddi, EF round-trip ve property mutasyonları, boş/dolu tabloda statement guard'ları, gerçek runtime DML/DDL/EXECUTE/SET ROLE reddi, katalog ACL kontrolleri, tehlikeli schema/global default privilege altında tam rollback, eski altı tablonun verileri/kolonları/constraint/indeks/trigger/fonksiyon koruması, ayrı Identity history ve iki kez idempotent script.

Gerçek paralel bağlantılarda aynı seri/ad ve farklı UUID INSERT'leri iki commit'ten önce birlikte tamamlanır. Aynı UUID yarışında ikinci bağlantının PostgreSQL kilidinde beklediği gözlenir; ilk commit sonrası ikinci 23505 alır ve yalnız bir kayıt kalır. Rollback veya geçersiz ikinci INSERT sonrası transaction kalıntısı olmaz. Yerleşim concurrency garantisi iddia edilmez.

### Çalıştırma kanıtları

Ortam değişkenleri yalnız yeni sentetik cluster'a ayarlandıktan sonra gerçek çalıştırma:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command '. ./artifacts/b24-environment.ps1; & ./scripts/Test-Backend.ps1 *> artifacts/b24-backend.log; exit $LASTEXITCODE'
```

Betik locked restore, Release build, format, dokuz coverage-gate regresyonu ve tüm unit/integration testlerini çalıştırdı. Gerçek logdan:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   256, Skipped:     0, Total:   256, Duration: 2 s - MegaMaintenance.UnitTests.dll (net10.0)
Passed!  - Failed:     0, Passed:   461, Skipped:     0, Total:   461, Duration: 1 m 23 s - MegaMaintenance.IntegrationTests.dll (net10.0)
Domain 100,00% (76/76)
Application 100,00% (70/70)
Infrastructure 99,69% (2872/2881)
Api 97,84% (227/232)
Backend 99,57% (3245/3259), minimum 81%
Coverage gate passed.
```

Yerel TRX/Cobertura: `artifacts/test-runs/d0cf2c89-f006-457d-b714-4bbccc3c3ab7/`. Son tam koşuda başarısız/atlanan test yoktur; A1/A2/B1.1/B2.1/B2.3/B2.3.1 ve güvenilir HTTPS Chromium testleri dahildir. Bu .NET coverage ölçümüdür; PL/pgSQL branch coverage iddiası değildir.

`frontend/` altında `npm.cmd run typecheck`, `npm.cmd run lint`, `npm.cmd run build`, `npm.cmd run test:coverage`, `npm.cmd run test:e2e` sırasıyla exit 0 verdi. Gerçek loglardan:

```text
Test Files  2 passed (2)
Tests  32 passed (32)
Lines        : 97.7% ( 85/87 )
14 passed (27.8s)
```

Loglar `artifacts/b24-frontend-*.log` içindedir. Chromium desktop/mobile çalıştı; başka tarayıcı motorları bu kapsamda değildir. Native NO_COLOR/FORCE_COLOR uyarıları test hatası değildir.

`git diff --check` exit 0, çıktı boş. EF CLI 10.0.15 ile forward delta üretildi/incelendi:

```powershell
.\artifacts\tools\dotnet-ef.exe migrations script 20261117053448_AddLocationHistory 20261117072527_AddPhysicalAssetIdentity --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --no-build --configuration Release --output artifacts/b24-asset-forward.sql
```

Yalnız yeni tablo/guard/ACL ve migration history INSERT'i içerir. Üretim DB bağlantısı kurulmadı. Ham log/TRX/Cobertura ve yalnız yerel sentetik bağlantıları içeren environment betiği Git dışındadır. GitHub CI sonuçları Draft PR açıklamasında gerçek run/loglardan ayrıca kaydedilir; yerel sonuçlar CI yerine sunulmaz.

### Geliştirme sırasında düzeltilen hatalar

Üretilen migration namespace biçimi, test SQL raw-string yazımı ve await sınırındaki collection-expression derleme hataları düzeltildi. İlk integration denemesinde PowerShell policy nedeniyle environment script'i yüklenmedi; fixture bağlantısı eksik olduğundan 153 örnek başarısız oldu. Yalnız test process'i ExecutionPolicy Bypass ile açılarak düzeltildi; kalıcı policy değiştirilmedi. Sonraki 153 örnekte üç test hatası (EF anahtarının property atamasında reddedilmesi beklentisi ve iki guard testinin SQL metni) düzeltildi. Güvenlik assertion'ları gevşetilmedi, test atlanmadı. Düzeltilmiş hedef integration koşusu: Passed 154, Failed 0, Skipped 0.

## Açık kararlar ve sonraki AssetPlacement aşaması

- AssetPlacement ayrı entity olacaktır; aktif konum mutable PhysicalAsset.LocationId üzerinden tutulmaz.
- En fazla bir açık yerleşim DB seviyesinde korunmalıdır; AssetId üzerinde partial unique index adaydır. Bu PR'de uygulanmadı/test edilmedi.
- Sökme cihazı silmez. Location rename/reparent fiziksel cihaz hareketi değildir.
- TreeVersion ileride bütün ataların aynı tarihsel kesitten çözülmesinde kullanılabilir. Server kesiti, aynı transaction Location DML etkileşimi ve kilit sırası ayrıca tasarlanıp test edilmelidir.
- Gerçek terminal aidiyeti, terminali bilinmeyen cihazın erişim sorumluluğu ve transfer prosedürü onaylanmadı.
- Aynı Location'da birden fazla cihaz bulunması sonraki iş kararıdır.
- Gerçek kurulum/sökme zamanları bilinmiyorsa NULL kalmalıdır.
- Metadata düzeltme, Movement, servis ilişkisi ve tarihsel erişim ayrı onaylı aşamalardır.

## Kaynaklar

- [PostgreSQL 18 statement trigger ve sıfır satır davranışı](https://www.postgresql.org/docs/18/sql-createtrigger.html)
- [PostgreSQL 18 default privileges](https://www.postgresql.org/docs/18/sql-alterdefaultprivileges.html)
- [PostgreSQL 18 privileges ve PUBLIC](https://www.postgresql.org/docs/18/ddl-priv.html)
