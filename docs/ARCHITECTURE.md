# Backend mimarisi

> 11 Aralık 2026 güncel durum. Yerel HTTPS pilotunda A2 ile yetkili terminal, dolum adası ve ekipman okunur. Depodaki geçmiş tasarım ve doğrulama kayıtları kendi tarihlerini korur. [Pilot sınırı ve kurulum](PILOT.md) · [Güncel ürün kapsamı](PRODUCT_ROADMAP.md)

> 19 Kasım 2026 — C1-A çalışma branch'inde dört authority tablosu ve statik rol/operation politikası eklenir. Typed authority audit, deferred atomiklik ve kapalı runtime ACL sınırı [C1-A uygulama kaydında](AUTHORIZATION_C1_A_IMPLEMENTATION.md) açıklanır. Association audit referansı yalnız kayıt oluşturma kanıtıdır; gerçek iş ilişkisi doğrulaması değildir. Operator bootstrap, C1-B/C/D/E ve pozitif BusinessAccess açılmaz. Aşağıdaki önceki aşama kayıtları tarihsel bağlamlarıyla korunur.

> 18 Kasım 2026 — B2.7-A/B, [kayıt sorumluluğu ve audit temelini](RECORD_RESPONSIBILITY_AUDIT_B2_7.md) ekler: iki append-only sidecar/audit tablosu, Identity A2 önkoşulu, gerçek server session actor'ı ve zorunlu atomik capture. Yeni migration/operator rolü ayrı incelenir. C1 tabloları, pozitif BusinessAccess veya yeni endpoint açılmaz; eski domain kimlikleri ve B2.3–B2.6 SQL protokolleri korunur.

> 18 Kasım 2026 — PR #21'in merge edildiği `1c057810a431eec19cd3fa363a4715c0490c7abd` temelinde [B2.7/C1 tasarımı](AUTHORIZATION_C1_DESIGN.md) hazırlandı. Yalnız tasarım incelemesidir; runtime, şema veya erişim açmaz. Kayıt sorumluluğu fiziksel sahiplikten ayrılır; current cihaz kapsamı açık Installation'dan, historical erişim özgün kayıt/association ve sınırlı kesitten çözülür. Mevcut BusinessAccess/OperationAuthorizer için typed scope, sorgu filtresi ve ortak transaction genişletmeleri gelecekte ayrı uygulama gerektirir. Provider/Supplier kapsam dışıdır. Önceki aşama kayıtları aşağıda tarihsel bağlamıyla korunur.

> 17 Kasım 2026 — B2.6 açık kullanıcı onayıyla Seçenek B’yi uygular. AssetInstallations, tek açık cihaz kurulumu, tarihsel Location/Position kesiti, READ COMMITTED kontrollü açma/kapatma/aynı terminal taşıma/cihaz değiştirme ve zorunlu Position transaction marker’ı ekler. Ayrı NOLOGIN writer yalnız yeni tabloda dar haklar alır. Runtime iş erişimi varsayılan rettir. [B2.6 uygulaması ve test kanıtları](ASSET_INSTALLATION_HISTORY_B2_6.md).

> 17 Kasım 2026 — PR #20-A B2.5, açık kullanıcı onayıyla FunctionalPosition kimliği ve ad/tag revizyonlarını ekler. İki tablo, atomik ilk revizyon için deferred constraint trigger, Position satırı kilidiyle kesintisiz append-only zincir ve kapalı ACL vardır. Location/PhysicalAsset bağı veya yeni iş erişimi yoktur. Mevcut cihaz, konum, history ve yetkilendirme korunur. [B2.5 modeli ve kanıtları](FUNCTIONAL_POSITION_REVISIONS_B2_5.md).

> 17 Kasım 2026 — PR #19 B2.4 göreviyle onaylanan Seçenek A, yalnız bağımsız PhysicalAsset kimliği ve temel tanımlayıcı alanları ekler. PhysicalAssets tablosunda altı CHECK, tüm alanlarda değişmezlik ve UPDATE/DELETE/TRUNCATE guard'ı vardır. Runtime erişimi açılmaz; beklenmeyen default ACL migration'ı tamamen geri alır. Terminal/konum/yerleşim ilişkisi ve API yoktur. [B2.4 modeli ve kanıtları](PHYSICAL_ASSET_IDENTITY_B2_4.md).

> 17 Kasım 2026 — PR #18 B2.3.1 görevi Seçenek A'yı uyguladı: DB'de zorunlu konum revizyonları, terminal transaction grupları ve tutarlı TreeVersion kesitleri. Maintenance modeli üç history tablosuyla genişledi; Locations'ın beş alanı korunur. Ayrı NOLOGIN fonksiyon sahibi, migration önkoşulu ve runtime history DML reddi [B2.3.1 kaydındadır](LOCATION_HISTORY_B2_3_1.md). Gerçek konum yönetimi/C1 erişimi açılmadı.

> 16 Kasım 2026 — PR #17 göreviyle B2.3 terminal konum ağacı onaylandı: Terminal doğal kök, sıfır/çoklu üst konum, aynı adlı kardeşler ve sınırsız model derinliği. Maintenance modeli artık Organizations, Terminals ve Locations içerir. Composite FK, statement trigger'ları ve yalnız Location yazmalarında zorunlu SERIALIZABLE birlikte DB bütünlüğünü korur. Yeni HTTP ucu veya erişim hakkı yoktur. [B2.3 tasarımı ve kanıtı](TERMINAL_LOCATION_TREE_B2_3.md).

> Güncel öncelik Terminal → Konum → Cihaz'dır. B2.2 kuruluş/sağlayıcı/sözleşme/çağrı merkezi ilişkileri ertelendi; DD-01–DD-07 kabul geçmişi korunur. Cihaz geliştirmesi ayrı onay gerektirir. Geçmiş mekanizması gelmeden konum rename/reparent iş akışları açılmaz.

> 16 Kasım 2026 — PR #16 göreviyle B2.1'in B seçeneği onaylandı ve uygulandı: bağımsız kuruluş ve fiziksel terminal kimlikleri, ayrı MaintenanceContext ve maintenance şeması. İki tablo ilişki, kullanıcı veya erişim oluşturmaz. Migration ayrımı ve test kanıtı [B2.1 kaydındadır](MAINTENANCE_CORE_B2_1.md). Önceki aşama kayıtları aşağıda korunur.

> 16 Kasım 2026 — PR #15 görevi B1.1'in migration içermeyen karar motorunu açıkça onayladı. Application kararı ve API `BusinessAccess` policy'si uygulandı; üretim kataloğu sabit boş olduğundan gerçek iş erişimi açılmaz. Güncel kapsam, sözleşmeler ve test kanıtları [B1.1 kaydındadır](AUTHORIZATION_B1_1.md). Aşağıdaki önceki aşama kayıtları tarihsel bağlamlarıyla korunur.

> 16 Kasım 2026 — A1 ve PR #14 görevindeki A2 onaylıdır. [A1](IDENTITY_A1.md) hesap saklama, [A2](AUTH_SESSION_A2.md) güvenli giriş/oturum uygulamasını ve testlerini kaydeder. Aktivasyon, yönetim, MFA/kurtarma ve terminal yetkileri açık kalır.

## Kapsam ve karar dayanağı

13 Kasım 2026 tarihli PR #8 görevi .NET 10, Clean Architecture, DDD ve modüler
monolit temelini uygulamak için kullanıcı onayıdır. Bu aşama sağlık kontrolü,
PostgreSQL bağlantı hazırlığı, otomatik testler ve CI içerir. Envanter, bakım ve
servis modüllerinin iş davranışları sonraki onaylı görevlerde geliştirilecektir.

## Modüler monolit

Tek API süreci ve tek solution, ilk aşamanın geliştirme, test ve işletim yükünü
sınırlı tutar. Katman sınırları ileride envanter, bakım ve servis modüllerinin
onaylı davranışlarla eklenmesini destekler. Modül sorumlulukları kesinleştiğinde
ilgili Domain davranışları, Application kullanım senaryoları, Infrastructure
adaptörleri ve API girişleri birlikte eklenir. Her değişiklik kendi testleriyle
doğrulanır. Modüllerin veri sahipliği ve sınırları ayrıca tasarlanmalıdır.

## Katmanlar ve bağımlılıklar

| Proje | Sorumluluk | Doğrudan proje referansları |
| --- | --- | --- |
| MegaMaintenance.Domain | Hesap sınıfı, bağımsız kuruluş/terminal kimlikleri ve terminal konumu | Yok |
| MegaMaintenance.Application | Onaylanacak kullanım senaryoları | Domain |
| MegaMaintenance.Infrastructure | PostgreSQL readiness, Identity ve ayrı Maintenance EF saklama modelleri | Application, Domain |
| MegaMaintenance.Api | HTTP, DI ve uygulama başlangıcı | Application, Infrastructure |

PR #13 A1 ile Domain hesap sınıfı/geçerlilik kuralını, Application framework bağımsız
hesap saklama sözleşmeleri ve güvenli sonuç modellerini içerir. Framework ve depolama
bağımsızlığı, iş kurallarının HTTP ve veritabanı değişikliklerinden etkilenmesini
azaltır. ASP.NET Core, EF Core ve Npgsql bağımlılıkları bu iki katmanın dışında
tutulur.

`ArchitectureTests`, MSBuild ile değerlendirilmiş proje referanslarını tam
yollarıyla kontrol eder. Domain/Application framework referansları ve restore
sonrası transitif paket grafiği de denetlenir. Ortak MSBuild dosyalarından gelen
referanslar bu kontrole dahildir.

## DDD yaklaşımı

DDD, iş terimlerini ve davranışları onaylı kararlarla aynı anlamda tutmak için
kullanılacaktır. Aggregate, Entity, Value Object ve Domain Event seçimleri gerçek
iş davranışları belirlendikçe yapılacaktır. Sağlık temelinin üzerine A1 hesap
deposu ve A2 giriş/oturum zinciri eklendi; iş modüllerinin prosedürleri uygulanmadı.

PR #7'nin terminal işletmesi, sağlayıcı ve uygulama müşterisi ayrımı gelecekteki
model tasarımına taşınmalıdır. Sağlayıcı-terminal ilişkisi üzerinden kullanıcı,
erişim veya bağımsız kurulum üretilemez. SV-01–SV-03 ve PA-01–PA-07 açık kararları
korunur. İlgili kaynaklar [paydaş modeli](STAKEHOLDER_MODEL.md) ve
[domain kararları](DOMAIN_DECISIONS.md) belgeleridir.

## PostgreSQL ve sağlık kontrolleri

PostgreSQL 18, kullanıcı tarafından seçilen ilişkisel veritabanıdır. Açık kaynak
lisansı ve ilişkisel tutarlılık olanakları, ileride onaylanacak envanter ve geçmiş
kayıtlarının saklanmasına uygundur. Bu PR'da Npgsql ile salt okunur `SELECT 1`
bağlantı kontrolü uygulanmıştır. PR #13 ile yalnız onaylı Identity deposu için EF Core, DbContext ve ilk migration
eklendi. Diğer domain şemaları ayrı onaya bağlıdır.

| HTTP yolu | Davranış |
| --- | --- |
| `/api/health` | PostgreSQL kontrolünü çalıştırmadan HTTP 200 ve `{"status":"healthy"}` |
| `/api/health/ready` | PostgreSQL bağlantısı ve `SELECT 1` başarılıysa HTTP 200 ve `{"status":"healthy"}` |
| `/api/health/ready` hata durumu | HTTP 503 ve `{"status":"unhealthy"}` |

Her sağlık yanıtı yalnız `status` alanını içerir ve önbellekleme engellenir.
Readiness eksik, bozuk veya tamamlanmamış yapılandırmada başarısız olur.
Npgsql bağlantı ve komut zaman aşımı üçer saniyedir. Sağlık kontrolü kaydının
beş saniyelik iptal sinyali ve isteğin iptal sinyali adaptöre iletilir. Bu süreler
iptal tabanlı teknik sınırlardır. Çağıranın iptali korunur.

Bağlantı ayarı DI çözümleme sırasında `ConnectionStrings:PostgreSql` üzerinden
okunur. Değişiklikten sonra API yeniden başlatılır. Npgsql bağlantıları `await using`
ile kapatılır ve sağlayıcının bağlantı havuzu kullanılır. Uygulama ayarı, bağlantı
dizesi ve sağlayıcı exception nesneleri sağlık raporuna/loguna eklenmez. Beklenen
hataların rapor açıklamaları sabit teknik mesajlardır. Beklenmeyen HTTP hataları
genel bir Problem Details yanıtıyla sunulur.

## Güvenlik durumu ve açık saha kararları

Kimlik doğrulama ve oturum yönetimi A2 ile uygulandı; HTTP yüzeyi iki sağlık ve
beş auth yoludur. API'de cookie/CSRF/rate limiting, Infrastructure'da PostgreSQL
oturum/lockout/atomik iptal, Application'da framework bağımsız sözleşmeler vardır.
Default/fallback ret ve açık anonim istisnalar uygulanır. İş verisi erişimi,
müşteri/terminal izolasyonu ve denetim sonraki onaylı aşamalardır; login bu
hakları üretmez. Ayrıntı ve üretim koşulları [kimlik mimarisindedir](AUTHENTICATION_ARCHITECTURE.md).

Müşteri ve iç personel izin katalogları ile MEGA'nın gerçek saha prosedürleri
onay bekleyen ayrıntılar içerir. Servis durumları, kayıt sahipliği, tarihsel
erişim, sağlayıcı erişimi ve kanıt görünürlüğü ilgili AK/IK/KD/PA kararlarıyla
netleştirilmelidir. Mevcut gereksinim ve yetki belgelerinin durumları korunur.

## Test ve coverage stratejisi

- Unit testler mimari sınırları, yapılandırma doğrulamasını ve iptal davranışını sınar.
- WebApplicationFactory testleri API başlangıcını, HTTP durumlarını, kesin JSON
  alanlarını, önbellek başlıklarını ve Development/Testing hata yanıtlarını sınar.
  Production anahtar eksikliği/sertifika reddi ve restart ayrı testlerle doğrulanır.
- Gerçek PostgreSQL testi ayrı `MEGA_TEST_POSTGRES_CONNECTION` ayarı kullanır.
  Test veritabanı adı `_tests` ile biter. PostgreSQL ana sürümü 18 olarak doğrulanır.
  Testte `SELECT 1` ve gerçek API readiness çağrısı çalışır.
- Identity/A2 testleri açık PostgreSQL 18 bağlantısı gerektirir; eksiklikte
  başarısız olur. A2 HTTPS testi Node/Chromium ve güvenilir dev sertifikası ister.
- VSTest, xUnit VSTest adaptörü ve Coverlet collector birlikte kullanılır.
  Test çalıştırıcısı `global.json` içinde açıkça seçilmiştir.

Unit ve integration testlerinin TRX ve Cobertura raporları ayrı dizinlerde tutulur.
`Assert-Coverage.ps1` kaynak kökü ve dosya yolunu çözümleyerek modül/dosya/satır
bazında raporları birleştirir. Aynı satırın herhangi bir testte çalışması o satırı
covered yapar. Tekrarlı sınıf ve rapor kayıtları bir kez sayılır.

Backend toplam line coverage için minimum %81 uygulanır. Domain ve Application
ölçülebilir kod içerdiğinde her biri de minimum %81 sağlamalıdır. API ve
Infrastructure sonuçları ayrı raporlanır ve genel hesaba dahildir. Boş katman
`N/A — henüz ölçülebilir kod yok` olarak raporlanır. Kaynak dosyası eklenen katman
rapordan kaybolursa denetim başarısız olur. Yalnız interface gibi satır ölçümü
üretmeyen kaynaklar eklendiğinde bu fail-closed kontrol ayrıca değerlendirilmelidir.

Coverage kapsamı dört üretim assembly'sidir. Test assembly'leri ve `obj/` altında
SDK tarafından üretilen dosyalar ölçüm dışıdır. Otomatik property'ler ölçüme
dahildir. Kaynak iş mantığına coverage istisnası uygulanmamıştır.

Coverage denetiminin ayrı regresyon betiği %81/%80 sınırını, kayıp raporları,
sonradan eklenen Domain kodunu, Domain/Application katman eşiklerini, birleştirmeyi,
farklı kaynak köklerini ve tekrarlı raporları test eder.

## CI ve maliyet

GitHub Actions, `main` hedefli PR'larda ve manuel başlatmada tek standart Ubuntu
24.04 işi çalıştırır. İşin zaman sınırı 15 dakikadır. PostgreSQL 18.7 servisi
yalnız bu işe ait sentetik test veritabanını hazırlar. Bu servisin `trust` ayarı
yalıtılmış CI test ortamı içindir. Yerel geliştirme bağlantıları kendi güvenli
kimlik bilgileriyle yapılandırılır.

Workflow restore, build, format, unit/integration/PostgreSQL testleri, coverage
eşiği ve Git whitespace kontrolünü çalıştırır. Başarısız komutlar işi başarısız
yapar. Token izni `contents: read` ile sınırlıdır. Test raporları bir gün saklanır.

Özel depoda standart runner ve artifact kullanımı hesabın dahil edilmiş kotasından
düşer. Bu görev sırasında hesap planı Free ve Kasım 2026 Actions kullanım
sorgusunda sıfır kayıt görüldü. Hesabın sonraki kullanım ve harcama sınırları GitHub
hesap ayarlarından izlenmelidir. Bilgi kaynağı
[GitHub Actions kullanım koşulları](https://docs.github.com/en/billing/concepts/product-billing/github-actions).

## Sabitlenen sürümler

13 Kasım 2026 tarihinde NuGet kararlı sürüm listeleri kontrol edildi. Paketler
proje dosyalarında sabitlenir. Transitif sürümler `packages.lock.json` ile tutulur
ve CI restore işlemi `--locked-mode` kullanır.

| Bileşen | Seçim |
| --- | --- |
| .NET SDK | 10.0.404, aynı feature band içinde kararlı patch ilerlemesi |
| ASP.NET Core / .NET runtime | Yerelde doğrulanan 10.0.15, hedef net10.0 |
| C# | .NET 10 SDK varsayılanı C# 14 |
| PostgreSQL | Ana sürüm 18, CI imajı 18.7 |
| Npgsql | 10.0.3 |
| Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions | 10.0.15 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.15 |
| Microsoft.NET.Test.Sdk | 18.12.0 |
| xUnit | 2.9.3 |
| xunit.runner.visualstudio | 4.0.1 |
| coverlet.collector | 10.1.0 |
| actions/checkout | v7.0.1 |
| actions/setup-dotnet | v6.1.0 |
| actions/upload-artifact | v7.0.2 |
| Yerel workflow doğrulaması | actionlint 1.7.12 |

.NET, Microsoft paketleri ve Coverlet MIT, Npgsql PostgreSQL License, xUnit ve
VSTest adaptörü Apache-2.0 lisanslarıyla sunulur. Lisans ifadeleri indirilen
paketlerin NuSpec manifestlerinden doğrulanmıştır. Bu bileşenler ücretsizdir. Gelecek şema aşaması
için EF Core 10.0.15 ve Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3 kararlı
paketleri kontrol edilmiştir. Sağlayıcının ilan ettiği EF Core aralığı
`>= 10.0.4 && < 11.0.0`, Npgsql alt sınırı `10.0.3`'tür. Paketlerin projeye
A1 ile eklendi; A2 yeni paket eklemeden aynı sabit sürümleri kullanır.

Sürüm ve uyumluluk kaynakları

- [.NET 10 indirme ve SDK sürümleri](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- [Npgsql 10.0.3](https://www.nuget.org/packages/Npgsql/10.0.3)
- [Npgsql bağlantı kullanımı](https://www.npgsql.org/doc/basic-usage.html)
- [xUnit VSTest adaptörü](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.1)
- [Coverlet VSTest uyumluluğu](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md)
- [PostgreSQL 18 belgeleri](https://www.postgresql.org/docs/18/)
- [Npgsql EF Core sağlayıcısı bağımlılıkları](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.3)

## PR #9 frontend temeli

Kullanıcının PR #9 görevi React, strict TypeScript, Vite, Tailwind CSS, shadcn/ui,
Lucide, Vitest ve React Testing Library ile ilk arayüz temelini onaylar.
Frontend `frontend/` altında ayrı bir npm projesidir.

| Dizin | Sorumluluk |
| --- | --- |
| `src/app` ve `src/main.tsx` | Başlangıç, kök sayfa ve bilinmeyen yol görünümü |
| `src/layout` | Masaüstü navigasyonu, mobil menü ve ortak sayfa düzeni |
| `src/components/ui` | Uygulamada kullanılan shadcn/ui Button ve Sheet kaynakları |
| `src/api` | Sağlık endpoint'i istemcisi ve yanıt doğrulaması |
| `src/theme` | Açık/koyu tema, başlangıç tercihi ve tarayıcıda kalıcılık |
| `src/health` | Bağlantı isteğinin yaşam döngüsü ve sağlık ekranı |
| `src/test` ve `*.test.*` | Test ortamı ve davranış testleri |
| `e2e` | Gerçek tarayıcıda frontend ve backend birlikte doğrulaması |

İlk etkin sayfa `/` yolundaki Genel Bakış'tır. Bilinmeyen yol, geri dönüş
bağlantılı bir bulunamadı görünümü sunar. Navigasyondaki iş modülleri native
disabled düğmelerdir ve geliştirilme durumu açıkça etiketlenir. Bu aşamanın
yönlendirmesi normal bağlantılarla yapılır. Modül sayfalarının rota tasarımı,
ilgili onaylı görevlerde genişletilecektir.

API istemcisi yalnız göreli `/api/health` yolunu çağırır. Vite geliştirme proxy'si
tek `MEGA_BACKEND_URL` ayarından hedef adresi alır. Varsayılan yerel hedef 5202
portudur. Sağlıklı JSON, bağlantı/HTTP hatası ve beklenmeyen içerik ayrı sonuçlar
olarak ekrana yansır. Sunucunun ham hata içeriği arayüzde gösterilmez. İstekler
önbelleksizdir, sekiz saniye sonra iptal edilir ve ekran kapanırken temizlenir.

Tema için yalnız uygulama düzeyindeki React Context kullanılır. Tarayıcıda
saklanan açık/koyu seçim önceliklidir. Kayıt yoksa sistemin başlangıç tercihi
kullanılır. Depolama engellendiğinde açık sekmede tema değiştirme çalışır.
Mobil Sheet, Radix odak yönetimi ve Escape ile kapanma davranışını kullanır.
İkon düğmelerinin Türkçe erişilebilir adları ve sayfanın başında içerik atlama
bağlantısı vardır. Yazı tipi Inter yerel paket dosyalarından sunulur.

shadcn CLI 4.23.0 ile Button ve Sheet kaynakları alındı. Uygulamada kullanılan
varyantlar ve sol mobil menü davranışı korundu. Kullanılmayan genel bileşen
yardımcıları kaldırıldı. Kaynakların MIT lisansı `src/components/ui/LICENSE`
dosyasında tutulur. İlgili Radix paketleri doğrudan seçildi.

### Frontend sürümleri ve uyumluluk

| Bileşen | Sürüm |
| --- | --- |
| Node.js / npm | Yerelde doğrulanan 26.13.1 / 11.20.0 |
| React / React DOM | 19.3.1 |
| TypeScript | 6.0.3 |
| Vite / React eklentisi | 8.3.8 / 6.3.0 |
| Tailwind CSS / Vite eklentisi | 4.3.5 / 4.3.5 |
| Lucide React | 1.72.0 |
| Radix Dialog / Slot | 1.3.1 / 1.5.0 |
| Vitest / V8 coverage | 5.1.0 / 5.1.0 |
| React Testing Library / user-event | 16.3.3 / 14.6.10 |
| jest-dom / jsdom | 7.0.1 / 31.0.1 |
| ESLint / TypeScript ESLint | 10.14.0 / 8.72.2 |
| Playwright | 1.65.0 |
| Inter font paketi | 5.3.0 |
| Kaynak biçimlendirmede kullanılan Prettier | 3.10.1 |
| actions/setup-node | v7.1.0 |

TypeScript ESLint 8.72.2'nin ilan ettiği TypeScript aralığı `>=4.8.4 <6.1.0`
olduğu için TypeScript 6.0.3 seçildi. Vite, Vitest ve coverage sağlayıcısının
kararlı sürüm/peer bağımlılıkları kontrol edildi. Doğrudan sürümler sabittir ve
transitif grafik npm kilit dosyasındadır.

ESLint araç zincirinin getirdiği `minimatch` sürümü için npm audit uyarısı
alındı. `minimatch` 11.0.8 override'ı uygulandı. Değişiklik TypeScript, lint,
build, component ve tarayıcı testleriyle doğrulanır. Bu bağımlılık geliştirme
araçlarına aittir. Uyarı kaynağı
[minimatch güvenlik bildirimi](https://github.com/advisories/GHSA-g3hv-75wg-m249).

Frontend line coverage eşiği minimum %81'dir. `src/` altındaki ölçülebilir
uygulama kodu, başlangıç dosyası ve UI kaynakları dahildir. Test/kurulum dosyaları
ölçüm dışındadır. Tarayıcı smoke testleri gerçek backend'e proxy üzerinden
bağlanır. Ağ hatası ve bozuk yanıt senaryolarında yalnız testlere ait istek
yanıtları değiştirilir. Standart Chromium masaüstü ve mobil görünüm doğrulanır.

Frontend CI ayrı workflow ve standart Ubuntu işiyle çalışır. Başarısız test veya
coverage eşiği işi başarısız yapar. İşin süre sınırı 15 dakika, artifact saklama
süresi bir gündür. Backend'in kendi workflow'u ve test düzeni devam eder.

İş modüllerinin yetki ve veri kapsamı mevcut AK/IK/KD/PA/SV kararlarına bağlıdır.
Terminal işletmesi ile sağlayıcı ayrımı bu teknik temel aşamasında yeni rol veya
erişim hakkına dönüştürülmez. A2 backend auth zincirini uygular; üretim barındırma,
React giriş arayüzü ve müşteri portalı sonraki onaylı görevlerde ele alınacaktır.

Frontend kaynakları

- [Vite başlangıç ve Node uyumluluğu](https://vite.dev/guide/)
- [shadcn/ui Vite kurulumu](https://ui.shadcn.com/docs/installation/vite)
- [Vitest coverage](https://vitest.dev/guide/coverage.html)
- [Playwright test sunucuları](https://playwright.dev/docs/test-webserver)
