# B2.1 — Kuruluş ve fiziksel terminal kimlikleri

16 Kasım 2026 PR #16 görevi, B2 tasarımının **B seçeneğini** açıkça onayladı: yalnız kalıcı kuruluş ve fiziksel terminal kimlikleri, iki tablo, ayrı DbContext/şema/migration ve gerçek PostgreSQL testleri. Bu onay ilişki türlerini, dönemleri veya kullanıcı yetkilerini kapsamaz.

## Uygulama ve veri modeli

Domain'de bağımsız `Organization` ve `Terminal` vardır. İkisi de yalnız üç alan taşır:

| Alan | C# / PostgreSQL | Kural |
| --- | --- | --- |
| Id | Guid / uuid | Zorunlu PK; boş Guid reddi; ValueGeneratedNever |
| DisplayName | string / text | Zorunlu ve whitespace dışında içerik; unique veya maksimum uzunluk yok |
| CreatedAtUtc | DateTime UTC / timestamptz | Sunucu TimeProvider saatinden; PostgreSQL mikrosaniye hassasiyetine indirilir |

İşlem içi `Create(Guid, string, TimeProvider)` güvenilir sunucu kodu içindir; HTTP DTO'su değildir. Oluşturulma zamanı parametre olarak alınmaz. Saatin offset'i UTC'ye çevrilir; girdi adındaki boşluklar veya Unicode normalizasyonu sessizce değiştirilmez. Aynı adla ayrı kayıtlar mümkündür. Kuruluş ve terminal farklı kimlik alanlarıdır; aynı UUID'nin iki tabloda bulunması ilişki oluşturmaz.

Domain EF/ASP.NET bağımlılığı taşımaz. Entity'lerde OrganizationKind, IsCustomer/IsOperator/IsProvider, Terminal.OrganizationId, adres/kod, kullanıcı veya yetki bağı yoktur. Silme/birleştirme/pasifleştirme/taşıma/güncelleme kullanım senaryosu eklenmedi. Application'a gereksiz CRUD veya generic repository sözleşmesi eklenmedi.

Infrastructure'da `MaintenanceContext`, açık `IEntityTypeConfiguration<T>` sınıfları, design factory ve DI kaydı vardır. API aynı `ConnectionStrings:PostgreSql` yapılandırmasını kullanır; bu kayıt başlangıçta bağlantı/migration/seed çalıştırmaz. Yeni route yoktur.

## Unicode ve DB bütünlüğü

Her tabloda PK, üç NOT NULL ve iki CHECK bulunur: boş UUID ve boş/yalnız whitespace ad reddi. Global unique ad, FK veya ek indeks yoktur.

PostgreSQL'in parametresiz btrim işlemi yalnız normal boşluğu temizlediği için yalnız buna veya locale'e bağlı regex'e güvenilmedi. CHECK, .NET 10 `string.IsNullOrWhiteSpace` ile uyumlu 25 karakterin açık kümesini `btrim` karakter parametresinde kullanır:

U+0009–000D, U+0020, U+0085, U+00A0, U+1680, U+2000–200A, U+2028, U+2029, U+202F, U+205F, U+3000.

Domain ve DB testleri SQL listesini kopyalamaz: BMP'de `char.IsWhiteSpace` olan karakterleri bağımsız türetir. Her biri iki tabloya doğrudan parametreli SQL ile gönderilir ve gerçek CHECK hatası doğrulanır. Türkçe/CJK/emoji, birleşen karakter, kenar boşlukları ve 10.000 karakterlik adlar ayrıca saklanıp okunur. U+200B .NET whitespace değildir; bu PR bunu yeni bir yasak haline getirmez. SQL NULL için ayrıca NOT NULL denetimleri vardır.

UTF-8 PostgreSQL text'in kendi karakter temsil sınırları devam eder; yeni bir ad temizleme veya görsel karakter politikası seçilmedi. İleride kullanıcı arayüzü açıldığında gerekli girdi/hata sınırı ayrıca tasarlanmalıdır.

Teknik kaynaklar: [PostgreSQL string işlemleri](https://www.postgresql.org/docs/18/functions-string.html), [.NET whitespace tanımı](https://learn.microsoft.com/en-us/dotnet/api/system.char.iswhitespace?view=net-10.0), [Npgsql UTC/hassasiyet eşlemesi](https://www.npgsql.org/doc/types/datetime.html).

## Şema ve migration ayrımı

| Context | Tablolar | History |
| --- | --- | --- |
| IdentityStorageContext | Mevcut sekiz Identity/oturum tablosu; değişmedi | Mevcut public.__EFMigrationsHistory |
| MaintenanceContext | maintenance.Organizations, maintenance.Terminals | maintenance.__EFMigrationsHistory |

Yeni migration `20261116115544_InitialMaintenanceCore`, ayrı `Persistence/Migrations/` dizini ve `MaintenanceContextModelSnapshot` içindedir. Mevcut `20261116055710_InitialIdentityStorage` ve `20261116074553_AddUserSessions`, Identity snapshot ve SchemaVersion2 değiştirilmedi.

Up işlemleri yalnız EnsureSchema ve iki CreateTable'dır. SQL, bunlara Maintenance history altyapısını ekler. Identity ALTER/DROP, ilişkiler, yetki tabloları veya seed yoktur. Onaysız veri silmeyi önlemek için yeni migration'ın Down işlemi NotSupportedException ile kapalıdır; geri alma için ayrıca onaylı, veriyi koruyan plan gerekir. Testte Down SQL üretiminin engellendiği doğrulanır; rollback veya veri silme çalıştırılmaz.

Kullanılan EF aracı ignored `artifacts/tools/dotnet-ef.exe` 10.0.15'tir. Yeni paket eklenmedi. Startup projesi Infrastructure seçilir; mevcut Design paketi oradadır:

```powershell
& ./artifacts/tools/dotnet-ef.exe migrations add InitialMaintenanceCore --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --output-dir Persistence/Migrations --configuration Release --no-build
& ./artifacts/tools/dotnet-ef.exe migrations script --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --configuration Release --no-build --output artifacts/b2-maintenance-forward.sql
```

Design factory yalnız model üretir; bağlanılmayan sentetik port 1 adresini kullanır. History ayrımı EF/Npgsql kaydında açıkça yapılandırılır. [EF migration history belgesi](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/history-table)

## A1/A2/B1.1 ve production sınırı

A1 hesap/rol kuralları, A2 auth/session/CSRF/cookie zinciri ve B1.1 motoru/policy/adaptörleri değişmedi. Aynı yedi endpoint korunur. Kuruluş/terminal oluşturma testleri kullanıcı, rol, rol ataması ve session sayılarının değişmediğini ve iş kataloğu/kanıt kaynağının kapalı kaldığını doğrular. Mevcut gerçek Production host testi de tam regresyon grubundadır.

Kuruluş kaydı uygulama müşterisi/işletmeci/sağlayıcı ataması değildir. Terminal kaydı hiçbir hesaba erişim sağlamaz. Production başlangıcında migration veya seed yoktur; production DB'ye migration/deployment yapılmadı.

B1.1'in tek OrganizationId + TerminalId kaynak modeli fiziksel sahiplik, kayıt sahipliği ve birden çok kuruluşun görüntüleme yollarını henüz açıkça ayıramaz. Boolean sentetik kanıtlar gerçek sahiplik/ilişki deposu değildir. Bu PR sözleşmeyi yeniden tasarlamaz; gerçek erişim öncesinde ayrı B1/B2-C1 güvenlik görevi gerekir.

## Test ortamı ve kanıt

PostgreSQL 18.7, açık loopback `*_tests` bağlantısı ve yalnız sentetik kayıtlar kullanılır. Mevcut Identity fixture bağlantı/hedef/ana sürüm kontrollerini korur.

İki migration sırası testi bu doğrulanmış kümede rastgele `mega_maintenance_<guid>_tests` adlarıyla iki yeni boş DB oluşturur. Test rolünün yalnız test kümesinde CREATEDB hakkı gerekir; yerelde bu hak zaten vardı, rol/yetki değiştirilmedi. Mevcut CI PostgreSQL test rolü bu gereksinimi karşılar. Startup'ta tabloların kendiliğinden oluşmadığı doğrulanır. Identity→Maintenance ve Maintenance→Identity sıralarında ilk şemanın kolon/kısıt/indeks tanımları ve history korunur. Kayıtlar eklendikten sonra MigrateAsync ve üretilen idempotent SQL ikişer kez çalıştırılır; kayıt sayıları değişmez.

Yerelde yeni sentetik test DB'leri silinmez; fixture DROP veya destructive cleanup içermez. CI DB'leri yalnız geçici job servisindedir. Test kümesinin başlangıçtaki kapalı durumu teslimde geri sağlanır. Production bağlantısı kullanılmaz.

Hedefli ilk sonuçlar:

```text
Passed!  - Failed:     0, Passed:    34, Skipped:     0, Total:    34
Passed!  - Failed:     0, Passed:    70, Skipped:     0, Total:    70
```

Komutlar: `dotnet test tests/MegaMaintenance.UnitTests --configuration Release --no-build --filter FullyQualifiedName~MaintenanceIdentityTests` ve aynı seçeneklerle integration projesinde `FullyQualifiedName~MaintenanceCoreTests`. Integration bağlantısı yalnız sentetik `MEGA_TEST_POSTGRES_CONNECTION` ortam değişkeniyle verildi.

Son tam backend kabul komutu:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

Betik locked restore, Release build, format doğrulaması, dokuz coverage-kapısı regresyonu, bütün unit/integration testleri ve mevcut %81 kapılarını değiştirmeden çalıştırdı. Gerçek terminal çıktısının ilgili satırları:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   100, Skipped:     0, Total:   100
Passed!  - Failed:     0, Passed:   181, Skipped:     0, Total:   181
Domain 100,00% (27/27)
Application 100,00% (70/70)
Infrastructure 99,42% (1556/1565)
Api 97,84% (227/232)
Backend 99,26% (1880/1894), minimum 81%
Coverage gate passed.
```

B2.1 toplam 34 unit ve 72 integration örneği ekledi; mevcut 66 unit ve 109 integration örneği korundu. İlk hedefli 70 integration örneğine son incelemede iki doğrudan SQL PK-çakışma testi eklendi ve bütün backend tekrar çalıştırıldı. HttpsBrowserTests gerçek Kestrel, güvenilir dev sertifikası ve masaüstü/mobil Chromium auth senaryolarıyla bu grubun içindedir. Sertifika bypass, skip veya coverage daraltma yoktur.

Frontend `frontend/` altında:

| Komut | Gerçek sonuç |
| --- | --- |
| npm run typecheck | Exit 0 |
| npm run lint | Exit 0; max-warnings 0 |
| npm run build | Exit 0; built in 471ms |
| npm run test:coverage | Tests 32 passed (32); Lines 97.7% (85/87) |
| npm run test:e2e | 14 passed (25.0s); masaüstü/mobil Chromium |
| git diff --check | Exit 0; çıktı yok |

Ham loglar ignored `artifacts/b2-backend-validation.log` ve `artifacts/b2-frontend-*.log` içindedir. Son TRX/Cobertura kanıtları `artifacts/test-runs/289b435e-a2d7-4eb3-9dfd-0f49c52d6663/` altındadır. Forward SQL `artifacts/b2-maintenance-forward.sql` olarak üretilip incelendi; iki tablo/kısıt ve ayrı history dışında işlem yoktur.

Çalıştırılan otomatik testlerde başarısız test yoktur. İlk geliştirme derlemesindeki raw-string yazım hatası düzeltildi; EF'in ürettiği blok namespace proje formatına çevrildi. EF CLI PATH'te bulunmadığı için mevcut ignored araç kullanıldı; startup olarak API seçilen ilk migration denemesi Design paketini bulamadı, Infrastructure startup ile yeni paket eklemeden üretim tamamlandı. Son tam çalıştırmada build/format/test hatası yoktur. Playwright yalnız NO_COLOR/FORCE_COLOR ortam uyarısı verdi.

Onaylı kabul kapsamındaki testlerin tamamı çalıştırıldı. Production migration/deployment veya yıkıcı Down uygulanmadı; bunlar bu görevin izinli testleri değildir. B2.2/C1 ilişki, gerçek yetki ve envanter testleri henüz uygulanmış özellik olarak raporlanmaz. Aynı son commit'in GitHub Actions bağlantıları ve gerçek sonuçları teslim PR'ında bulunur.

## Açık kararlar ve riskler

- B2.2'nin ilişki türleri, dönem/kardinalite, kaynağı doğrulayan kişi ve tarihsel erişim ayrıntıları PA-01–PA-07, SV-01–SV-03, KD-01/02/03/08/09 ve ilgili DA kararlarında açık kalır.
- DD-01–DD-07 kabul geçmişi değişmez. SK kavramları ve P/IP/IR katalogları bu PR ile otomatik onaylanmaz.
- Konum, cihaz, yerleşim, yazılım, servis ve bakım tabloları yoktur. Seri uyarısı, envanter izolasyonu, gerçek yetki iptali/yazma yarışı ve dağıtık cache garantileri uygulanmış sayılmaz.
- UTC timestamptz bir saat dilimi adı saklamaz. Oluşturma zamanı iş döneminin başlangıcı değildir. EF yazma koruması doğrudan yetkili DBA SQL'ini engelleyen bir güvenlik sınırı değildir.
- Health/readiness'in mevcut SELECT 1 davranışı korunur; readiness Maintenance tablolarının kurulmuş olduğunun kanıtı değildir. Gelecekte iş erişimi açılırken migration/işletim kabulü ayrıca yapılmalıdır.
- Migration geri alma ve yerelde biriken sentetik test DB'lerinin temizliği ayrıca açık onay gerektirir.
- MFA geliştirmesi ertelendi; A2 MFA etkin hesaba tam session vermeme koruması korunur. Gerçek saha prosedürü veya şirket verisi kullanılmadı.

Sonraki önerilen aşama B2.2 ilişki türü/dönem/kardinalite kararlarının kullanıcıyla netleştirilmesidir. Main merge ve production geçişi ayrı onay gerektirir.
