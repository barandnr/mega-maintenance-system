# Windows geliştirme rehberi

## Gerekli ücretsiz araçlar

- Git for Windows ve VS Code.
- Başlangıç .NET SDK’sı 10.0.404. `global.json` aynı SDK ailesindeki son kurulu yamayı seçer.
- Windows PowerShell 5.1 veya PowerShell 7.
- Gerçek bağlantı testi için ayrı PostgreSQL 18 test veritabanı. CI kendi test
  servisini hazırlar. Yerel kurulum kullanıcı tarafından ayrıca hazırlanabilir.

İndirme kaynakları

- [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- [Git for Windows](https://git-scm.com/downloads/win)
- [VS Code](https://code.visualstudio.com/)
- [PostgreSQL Windows paketleri](https://www.postgresql.org/download/windows/)

PowerShell terminalinde depo klasörüne geçin.

```powershell
Set-Location C:\MegaKB\mega-maintenance-system
git --version
dotnet --version
dotnet --list-sdks
$PSVersionTable.PSVersion
```

`dotnet --version` kurulu ve seçilen SDK yamasını gösterir. PostgreSQL kurulumunuzun
`bin` klasörü PATH içindeyse `psql --version` ile istemci sürümünü görebilirsiniz.
Sunucu ana sürümü gerçek integration testinde ayrıca denetlenir.

## Restore ve build

```powershell
dotnet restore MegaMaintenance.sln --locked-mode
dotnet build MegaMaintenance.sln --no-restore --configuration Release
```

Restore internetten ücretsiz NuGet paketlerini indirir. Kilit dosyaları,
bağımlılıkların onaylı sürümlerini tekrar kullanmayı sağlar.

## API'yi başlatma

```powershell
dotnet run --project src/MegaMaintenance.Api --launch-profile http
```

Terminali açık bırakın. İkinci bir PowerShell terminalinde kontrol edin.

```powershell
$health = Invoke-WebRequest http://localhost:5202/api/health -UseBasicParsing
$health.StatusCode
$health.Content
```

Beklenen çıktı aşağıdadır.

```text
200
{"status":"healthy"}
```

API'yi ilk terminalde `Ctrl+C` ile durdurabilirsiniz. Bu HTTP adresi yerel
geliştirme içindir. Gerçek A2 oturumu ve envanter okumaları için [yerel HTTPS pilot rehberini](PILOT.md) izleyin.

## Unit ve integration testleri

```powershell
dotnet test tests/MegaMaintenance.UnitTests --configuration Release
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release
```

Birim testleri için PostgreSQL gerekmez. Entegrasyon testleri ayrı test
sunucuları ve sentetik PostgreSQL fixture’ları kullanır. Bağlantı smoke testi,
ortam ayarı yoksa atlanabilir. Identity ve katalog fixture’ları eksik bağlantı
veya rol ayarında hata verir. Tam koşuda backend CI’nin PostgreSQL 18 ve
üç ayrı test ortamı ayarını izleyin.

## PostgreSQL bağlantısı

Testler için yalnız sentetik veri içeren ayrı bir PostgreSQL 18 veritabanı
kullanın. Test veritabanının adı `_tests` ile bitmelidir. Yerel PostgreSQL
yöneticisi bu veritabanını ve test hesabını hazırladıktan sonra bağlantı dizesini
terminalde güvenli girişle tanımlayabilirsiniz.

Parola içermeyen bağlantı biçimi örneği `Host=localhost;Port=5432;Database=mega_foundation_tests;Username=mega_tests`.
Kendi yerel kurulumunuzun gerektirdiği parolayı giriş sırasında ekleyin.

```powershell
$testConnection = Read-Host 'Test PostgreSQL baglanti dizesi' -AsSecureString
$env:MEGA_TEST_POSTGRES_CONNECTION = [Net.NetworkCredential]::new('', $testConnection).Password
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release --filter Category=PostgreSQL
```

Test doğrudan PostgreSQL 18 bağlantısını, `SELECT 1` sonucunu ve API readiness
yanıtını doğrular. Şema hazırlama ve temizleme işlemleri testin sorumluluğu dışındadır.

API'nin yerel geliştirme bağlantısını ayrı olarak tanımlayın. Test ve geliştirme
veritabanları farklı olmalıdır.

B2.7 rol ayrımı: `ConnectionStrings:PostgreSql` yalnız ayrı uygulama runtime
LOGIN hesabını taşımalıdır. Migration hesabını API'ye, User Secrets'a veya API
process environment'ına vermeyin. `MEGA_TEST_POSTGRES_CONNECTION` içindeki
`mega_tests` yalnız migration/sentetik fixture işlemlerinde kullanılır; gerçek
HTTP testleri `mega_app_runtime` ile bağlanır. Operator önkoşulu
[prepare-record-audit-role.sql](../ops/postgresql/prepare-record-audit-role.sql)
ayrı `migration_role` ve `runtime_role` parametreleri ister. Runtime yalnız
`mega_record_audit_runtime` capability üyeliği alır; writer/migration üyeliği almaz.
Membership P1 sözleşmesinde `runtime_role=mega_app_runtime` zorunludur; başka
LOGIN adı `42501` ile reddedilir. Capability için tek doğrudan/dolaylı üye bu
hesaptır: ADMIN FALSE / INHERIT TRUE / SET FALSE. Writer'ın tek üyesi onaylı
migration hesabıdır: ADMIN FALSE / INHERIT FALSE / SET TRUE. Hatalı mevcut
üyelikler script tarafından onarılmaz; operator incelemesi gerekir.
İlgili ACL ve test ayrıntıları [B2.7 P1 raporundadır](RECORD_AUDIT_ROLE_SEPARATION_P1.md).

```powershell
$apiConnection = Read-Host 'Yerel gelistirme PostgreSQL baglanti dizesi' -AsSecureString
$env:ConnectionStrings__PostgreSql = [Net.NetworkCredential]::new('', $apiConnection).Password
dotnet run --project src/MegaMaintenance.Api --launch-profile http
```

Kalıcı yerel ayar için ASP.NET Core User Secrets desteği proje dosyasında
hazırdır. VS Code User Secrets aracı veya güvenli yerel yönetim yöntemiyle
`ConnectionStrings:PostgreSql` anahtarını kullanıcı profilinde saklayabilirsiniz.
User Secrets dosyası kullanıcı profilinde düz metin saklanır. Yerel hesap
erişimi korunmalıdır. Ortam değişkenleri bu ayarı geçersiz kılar.

User Secrets ayarını yükleyen Development profiliyle başlatmak için aşağıdaki
komutu kullanın. `http` profili `Development` ortamını ve 5202 portunu seçer.

```powershell
dotnet run --project src/MegaMaintenance.Api --launch-profile http
```

API çalışırken ikinci terminalde readiness kontrolünü çağırın.

```powershell
Invoke-WebRequest http://localhost:5202/api/health/ready -UseBasicParsing
```

Başarılı bağlantıda HTTP 200 ve `{"status":"healthy"}` beklenir. Ayar eksik veya
bağlantı başarısızsa HTTP 503 döner. Windows PowerShell bu durumda bir HTTP hata
kaydı gösterir. Yanıt gövdesi `{"status":"unhealthy"}` biçimindedir.

İşiniz bittiğinde ortam değerlerini mevcut terminalden kaldırabilirsiniz.

```powershell
Remove-Item Env:MEGA_TEST_POSTGRES_CONNECTION -ErrorAction SilentlyContinue
Remove-Item Env:ConnectionStrings__PostgreSql -ErrorAction SilentlyContinue
```

### Veritabanı ve migration sınırları

- Yerel geliştirmede ayrı veritabanı ve kısıtlı çalışma hesabı kullanın.
  Identity geçmişini `public`, Maintenance geçmişini `maintenance`
  şemasında tutun. Migration hesabını API’ye vermeyin.
- [Rol ayrımı](RECORD_AUDIT_ROLE_SEPARATION_P1.md), [C2a kilitleri](AUTHORIZATION_C1_C2A_LOCK_MIGRATION_IMPLEMENTATION.md)
  ve [C2b denetimi](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_IMPLEMENTATION.md)
  belgelerindeki önkoşul ve doğrulayıcıları hedef yapıya göre izleyin.
  Maintenance tasarım fabrikası, betik ve model üretiminde bağlantısız hedef
  kullanır. Hedef veritabanı, yedek ve operatör prosedürü ayrıca doğrulanır.
- `main` üzerindeki pilot okuma kurulumu tam C1-A sınırına ve onaylı küme
  kimliğine bağlıdır. C2a/C2b’nin işaretli test hedefini taklit etmeyin ve
  EF geçmişine elle kayıt eklemeyin. [Pilot kurulum sırası](PILOT.md#operatör-hazırlığı)

## Coverage ve bütün kontroller

Depo kökünde aşağıdaki komut restore, Release build, biçim kontrolü, coverage
denetiminin regresyon testleri, unit/integration testleri ve %81 eşik denetimini
çalıştırır.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

`ExecutionPolicy Bypass` burada açılan PowerShell işlemi boyunca betik
çalıştırılmasına izin verir. PowerShell 7 kullanıyorsanız aynı betiği
`pwsh -NoProfile -File scripts/Test-Backend.ps1` ile çalıştırabilirsiniz.

Her çalıştırma `artifacts/test-runs/<benzersiz-kimlik>/` altında yeni bir dizin
oluşturur. `unit/unit.trx`, `integration/integration.trx`, her suite için
`coverage.cobertura.xml` ve birleşik `coverage-summary.txt` bu dizindedir.
Cobertura XML dosyaları VS Code coverage görüntüleyicilerinde veya XML okuyucuda
incelenebilir. Terminal çıktısı her raporun covered/total satır sayısını ve
birleşik katman yüzdelerini gösterir.

Mevcut raporları yeniden denetlemek için gerçek çalışma dizinini aşağıdaki
`$results` değişkenine yazın.

```powershell
$results = Get-ChildItem artifacts/test-runs -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Assert-Coverage.ps1 -ResultsDirectory $results.FullName
```

Domain/Application boşken `N/A — henüz ölçülebilir kod yok` raporlanır. Ölçülebilir
kod eklendiğinde bu iki katmanda ayrı ayrı ve backend toplamında minimum %81
line coverage gerekir. Unit ve integration raporları birlikte değerlendirilir.

## Biçim ve bağımlılık kontrolleri

```powershell
dotnet format MegaMaintenance.sln --verify-no-changes --no-restore
git diff --check
dotnet list MegaMaintenance.sln package --vulnerable --include-transitive
```

Biçimi düzeltmek için `dotnet format MegaMaintenance.sln --no-restore` kullanın.
Paket güvenlik sorgusu çalıştırıldığı andaki NuGet verilerine dayanır.

## Yaygın hata durumları

| Durum | Kontrol |
| --- | --- |
| SDK bulunamıyor | `dotnet --list-sdks`, SDK indirme sürümü ve yeni açılan terminalin PATH değeri |
| Restore kilit hatası | Paket/proje değişikliğinin görev kapsamında olup olmadığı, kilit dosyalarının durumu |
| NuGet'e ulaşılamıyor | İnternet, kurumsal proxy ve NuGet kaynak ayarları |
| Port kullanılıyor | Çalışan eski API süreci ve `--urls` adresi |
| Health başarılı, readiness 503 | API ortam ayarı, PostgreSQL servisi, port, kullanıcı ve veritabanı erişimi |
| PostgreSQL testi skipped | `MEGA_TEST_POSTGRES_CONNECTION` aynı terminalde tanımlı mı? |
| PostgreSQL testinde sürüm/ad hatası | Sunucu ana sürümü 18 ve ayrı veritabanı adı `_tests` ile bitiyor mu? |
| Coverage eşiği başarısız | Birleşik özette eksik satırlar ve gerçek PostgreSQL testinin çalışıp çalışmadığı |
| Betik çalıştırma engelleniyor | Yukarıdaki işlem kapsamlı PowerShell komutu ve varsa kurumun betik politikası |

## CI sonuçları

Draft PR'ın Checks bölümünde `Backend CI` işini inceleyin. PostgreSQL 18.7 testi
CI'da zorunludur. Test/coverage kanıtları `backend-test-results` artifact'inde bir
gün tutulur. Teknik seçimler ve güvenlik durumu [mimari belgesinde](ARCHITECTURE.md)
yer alır. Kanıt saklama ve katkı akışı için [katkı kurallarını](../CONTRIBUTING.md) izleyin.

## PR #8 yerel doğrulama kaydı

13 Kasım 2026 tarihinde Windows PowerShell 5.1 ve .NET SDK 10.0.404 ile
`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1`
çalıştırıldı. Gerçek terminal çıktısından sonuç satırları aşağıdadır.

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:    14, Skipped:     0, Total:    14
Passed!  - Failed:     0, Passed:    11, Skipped:     0, Total:    11
Domain N/A - no measurable source code yet
Application N/A - no measurable source code yet
Infrastructure 86,21% (25/29)
Api 100,00% (22/22)
Backend 92,16% (47/51), minimum 81%
Coverage gate passed.
```

Unit raporunda 20/29, integration raporunda 46/51 üretim satırı covered ölçüldü.
Birleşik sonuç, aynı satırları tek kez sayar. Son çalıştırmada başarısız veya
atlanan test sayısı sıfırdır. Testlere dahil zaman aşımı yakalama dallarının
tamamı ayrıca tetiklenmiş değildir. Bu satırlar coverage hesabına dahildir.

Yerel Docker motoru 500 hatası verdiği için PostgreSQL Windows sayfasının
yönlendirdiği EDB taşınabilir PostgreSQL 18.7 ikilileri kullanıldı. Kullanıcı
geçici dizininde yeni, bağımsız bir test cluster'ı ve `mega_foundation_tests`
veritabanı hazırlandı. Sunucu yalnız `127.0.0.1` üzerinde dinledi. SCRAM kimlik
doğrulamasında çalışma sırasında üretilen rastgele test parolası kullanıldı.

Gerçek sunucunun sürüm sorgusu çıktısı aşağıdadır.

```text
PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
```

`dotnet run` ile normal API başlangıcı ayrıca kontrol edildi. Gerçek HTTP
isteklerinin terminal çıktısı aşağıdadır.

```text
/api/health HTTP 200 {"status":"healthy"}
/api/health/ready HTTP 200 {"status":"healthy"}
```

`dotnet format MegaMaintenance.sln --verify-no-changes --no-restore` ve
`git diff --check` sıfır çıkış koduyla tamamlandı. `actionlint 1.7.12` workflow
doğrulaması geçti. NuGet güvenlik sorgusu altı projede bilinen savunmasız paket
bildirmedi. Bu kayıt yerel sonuçları içerir. PR'ın güncel CI sonucu GitHub Checks
bölümünden izlenir.

## Frontend geliştirme

React arayüzü `frontend/` klasöründedir. Doğrulanan araçlar Node.js 26.13.1,
npm 11.20.0 ve .NET SDK 10.0.404'tür. Node sürümü `frontend/.node-version`
dosyasında, paket sürümleri `package.json` ve `package-lock.json` içinde tutulur.
Yeni bağımlılıklar ücretsiz ve kararlı sürümlerden seçilmiştir.

### Node ve npm kontrolü

Yeni bir PowerShell terminalinde kontrol edin.

```powershell
node --version
npm.cmd --version
```

Bu görev sırasında Node kurulumu `C:\Program Files\nodejs` altında bulundu.
Komut bulunamadı hatasında yeni terminal açın. Gerekirse mevcut kurulumu doğrudan
kontrol edebilirsiniz.

```powershell
& 'C:\Program Files\nodejs\node.exe' --version
& 'C:\Program Files\nodejs\npm.cmd' --version
```

Kurulum bu dizindeyse yalnız açık terminalin PATH değerine eklemek için aşağıdaki
komut kullanılabilir.

```powershell
$env:Path = 'C:\Program Files\nodejs;' + $env:Path
```

Windows örneklerinde `npm.cmd`, npm'nin PowerShell betik çalıştırma politikasından
etkilenmeyen Windows komut girişidir.

### Backend ve frontend birlikte

İlk terminalde backend'i başlatın.

```powershell
Set-Location C:\MegaKB\mega-maintenance-system
dotnet run --project src/MegaMaintenance.Api --launch-profile http
```

İkinci terminalde frontend'i hazırlayıp başlatın.

```powershell
Set-Location C:\MegaKB\mega-maintenance-system\frontend
npm.cmd ci
npm.cmd run dev
```

`npm ci` kilit dosyasındaki bağımlılıkları temiz kurar. Tarayıcıda
`http://localhost:5173` adresini açın. Genel Bakış ekranında önce “Kontrol
ediliyor”, ardından backend yanıtına göre bağlantı sonucu görünür.
“Yeniden kontrol et” düğmesi yeni bir sağlık isteği gönderir.

| Adres | Görev |
| --- | --- |
| `http://localhost:5173` | Vite geliştirme arayüzü |
| `http://localhost:5202/api/health` | Backend liveness yanıtı |
| `http://localhost:5173/api/health` | Vite proxy üzerinden aynı backend yanıtı |

Proxy bağlantısını ayrıca kontrol edebilirsiniz.

```powershell
Invoke-WebRequest http://localhost:5173/api/health -UseBasicParsing
```

Beklenen sonuç HTTP 200 ve `{"status":"healthy"}` yanıtıdır. Backend bağlantısı
kurulamazsa arayüz “Backend'e ulaşılamıyor” gösterir. Yanıtın içerik türü veya
JSON yapısı beklenenden farklıysa “Beklenmeyen yanıt” görünür. Her kontrolün
sekiz saniyelik zaman aşımı vardır. Sayfadan çıkıldığında açık istek iptal edilir.

Geliştirme sunucusunun hedefini değiştirmek gerektiğinde tek ayarı kullanın.

```powershell
$env:MEGA_BACKEND_URL = 'http://localhost:5202'
npm.cmd run dev
```

Bu ayar Vite yapılandırmasında okunur ve `/api` isteklerini backend'e yönlendirir.
Vite varsayılan hedefi aynı adrestir. Hedef değişikliğinden sonra Vite yeniden
başlatılır. Tarayıcı API istemcisi `/api/health` göreli yolunu kullanır.
Yerel ayar dosyası tercih edilirse `frontend/.env.local` içinde aynı anahtar
kullanılabilir. Bu dosya Git ignore kapsamındadır. Frontend ayarlarına gizli bilgi
konulmamalıdır. Üretimde `/api` yönlendirmesi ve barındırma tasarımı ayrıca
kararlaştırılacaktır.

### Frontend kontrolleri

`frontend/` terminalinde çalıştırın.

```powershell
npm.cmd run typecheck
npm.cmd run lint
npm.cmd run build
npm.cmd run test
npm.cmd run test:coverage
```

`build`, TypeScript denetimiyle birlikte üretim dosyalarını `frontend/dist/`
altına yazar. `test` tek seferlik Vitest davranış testlerini çalıştırır.
`test:coverage` aynı testleri V8 coverage ile çalıştırır ve minimum %81 line
coverage eşiğini denetler. Uygulama başlangıcı ve shadcn/ui kaynakları dahil
`src/` altındaki TypeScript uygulama dosyaları ölçülür. Test dosyaları ve test
kurulum dosyası ölçüm dışındadır.

HTML raporunu açmak için aşağıdaki komutu kullanın.

```powershell
Start-Process .\coverage\index.html
```

Terminal özeti, `coverage/coverage-summary.json` ve `coverage/lcov.info` dosyaları
da üretilir. Rapor ve build dizinleri Git ignore kapsamındadır.

### Gerçek tarayıcı smoke testleri

Playwright'ın Chromium tarayıcısını bir kez hazırlayıp testleri çalıştırın.

```powershell
npm.cmd exec -- playwright install chromium
npm.cmd run test:e2e
```

Testler frontend ve ASP.NET Core süreçlerini `e2e` ve `Testing` ayarlarıyla
başlatır. 15173 ve 15202 test portları boş olmalıdır. Pilot ayarları ve
veritabanı bağlantısı test süreci için yalıtılır. Gerçek sağlık ucu Vite
proxy üzerinden çağrılır. Oturum, terminal, dolum adası ve ekipman yanıtları
fixture üzerinden sağlanır. Gerçek HTTPS A2 doğrulaması, backend entegrasyon
sürecinin ayrı Playwright yapılandırmasını kullanır.

Genel Playwright raporları `artifacts/frontend-e2e/<koşu-kimliği>/report`
altındadır. Doğru dizini seçip `frontend` terminalinde açın.

```powershell
npm.cmd exec -- playwright show-report '../artifacts/frontend-e2e/<kosu-kimligi>/report'
```

Bu doğrulamalar Chromium ile çalıştırılır. Diğer tarayıcı motorları ve üretim
barındırma ortamı ayrıca doğrulanacaktır.

### Frontend CI ve yaygın hatalar

PR’ın Checks bölümündeki `Frontend CI` temiz npm kurulumu, lint, TypeScript
denetimini içeren üretim derlemesi, bileşen testleri ve coverage eşiğini çalıştırır.
Chromium paketi gerçek backend sağlık ucunu da denetler. Workflow raporları
bir gün saklar. Teşhis gerektiğinde kanıtı süre dolmadan arşivleyin.

| Belirti | Kontrol |
| --- | --- |
| `node` veya `npm.cmd` bulunamıyor | Kurulum dizini, yeni terminal ve terminalin PATH değeri |
| 5173 portu dolu | Daha önce açılmış Vite terminali ve kullanılan port |
| Bağlantı hatası | Backend terminali açık mı, 5202 sağlık yanıtı başarılı mı? |
| Beklenmeyen yanıt | `/api/health` HTTP durumu, JSON içerik türü ve `status` alanı |
| npm kilit dosyası hatası | `package.json` ve `package-lock.json` aynı değişikliğe ait mi? |
| Playwright tarayıcısı bulunamıyor | Chromium hazırlama komutu tamamlandı mı? |
| Smoke test başlangıcı başarısız | .NET SDK ve 15173/15202 test portlarının durumu |
| Windows .NET biçim kontrolü başarısız | `.gitattributes` dosyasının LF checkout kuralı ve `dotnet format` çıktısı |

Depodaki `.gitattributes`, mevcut `.editorconfig` LF kuralını Windows checkout
işlemlerinde de uygular. Bu görevdeki ilk backend doğrulaması CRLF nedeniyle
biçim aşamasında durdu. Satır sonları mevcut standarda getirildikten sonra
backend doğrulaması tekrar çalıştırıldı.

### PR #9 yerel doğrulama kaydı

13 Kasım 2026 tarihinde Node.js 26.13.1 ve npm 11.20.0 ile temiz kurulumdan
başlanarak `npm.cmd ci`, `npm.cmd run typecheck`, `npm.cmd run lint`,
`npm.cmd run build`, `npm.cmd run test:coverage`, `npm.cmd run test:e2e` ve
`npm.cmd audit` çalıştırıldı. Gerçek terminal çıktısından sonuç satırları aşağıdadır.

```text
added 276 packages, and audited 283 packages in 19s
found 0 vulnerabilities
Test Files  2 passed (2)
Tests  32 passed (32)
Lines        : 97.67% ( 84/86 )
12 passed (28.6s)
found 0 vulnerabilities
```

TypeScript, lint ve production build sıfır çıkış koduyla tamamlandı. Minimum
%81 line coverage eşiği geçti. Başlangıç dosyasının bir satırı ve mobil menünün
bir callback satırı component coverage raporunda açık kaldı. Normal uygulama
başlangıcı ve mobil menüden ana sayfaya dönüş Playwright ile ayrıca sınandı.

Aynı görevde backend doğrulama betiği gerçek PostgreSQL 18.7 test veritabanıyla
çalıştırıldı. Sonuçları aşağıdadır.

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:    14, Skipped:     0, Total:    14
Passed!  - Failed:     0, Passed:    11, Skipped:     0, Total:    11
Backend 92,16% (47/51), minimum 81%
Coverage gate passed.
```

Son çalıştırmalarda başarısız veya atlanan test sayısı sıfırdır. Playwright'ın
masaüstü ve mobil Chromium projeleri çalıştı. Diğer tarayıcı motorları bu
doğrulama kapsamına alınmadı. Masaüstü açık/koyu tema ve mobil menü görüntüleri
yerelde incelendi. Konsolda JavaScript hatası ve yatay taşma görülmedi.

### PR #9 merge sonrası senkronizasyon

Kullanıcı PR'ı inceleyip GitHub'da merge ettikten sonra, temiz çalışma ağacında
yerel `main` güncellenir.

```powershell
git switch main
git fetch origin
git pull --ff-only origin main
git status -sb
git rev-parse HEAD
git rev-parse origin/main
```

Son iki SHA aynı olmalıdır. Yerel değişiklik veya Git hatası durumunda durum
incelenmeli ve kullanıcıya bildirilmelidir. Bu adımın koşulu PR'ın kullanıcı
tarafından merge edilmiş olmasıdır.
