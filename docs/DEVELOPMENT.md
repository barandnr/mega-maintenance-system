# Windows geliştirme rehberi

## Gerekli ücretsiz araçlar

- Git for Windows ve VS Code.
- .NET SDK 10.0.404. `global.json` bu sürümü seçer.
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

`dotnet --version` için doğrulanan sürüm `10.0.404`'tür. PostgreSQL kurulumunuzun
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
dotnet run --project src/MegaMaintenance.Api --no-launch-profile --urls http://localhost:5202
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
geliştirme içindir. Üretim TLS ve yayımlama yapılandırması sonraki aşamaya aittir.

## Unit ve integration testleri

```powershell
dotnet test tests/MegaMaintenance.UnitTests --configuration Release
dotnet test tests/MegaMaintenance.IntegrationTests --configuration Release
```

Integration testleri WebApplicationFactory ile kendi test sunucusunu başlatır.
Gerçek PostgreSQL bağlantısı için aşağıdaki ortam ayarı gerekir. Ayar eksikse
yerelde ilgili tek test `Skipped` görünür ve gerekçesi test çıktısına yazılır.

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

```powershell
$apiConnection = Read-Host 'Yerel gelistirme PostgreSQL baglanti dizesi' -AsSecureString
$env:ConnectionStrings__PostgreSql = [Net.NetworkCredential]::new('', $apiConnection).Password
dotnet run --project src/MegaMaintenance.Api --no-launch-profile --urls http://localhost:5202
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
gün tutulur. Özel depodaki Actions kullanımı hesabın dahil edilmiş kotasına tabidir.
Yeni çalıştırmalar öncesinde hesabın güncel kullanımını ve harcama sınırını kontrol
edin. Teknik seçimler ve güvenlik durumu [mimari belgesinde](ARCHITECTURE.md) yer alır.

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
