# Backend mimarisi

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
| MegaMaintenance.Domain | Onaylanacak iş davranışları için alan katmanı | Yok |
| MegaMaintenance.Application | Onaylanacak kullanım senaryoları | Domain |
| MegaMaintenance.Infrastructure | PostgreSQL readiness adaptörü | Application, Domain |
| MegaMaintenance.Api | HTTP, DI ve uygulama başlangıcı | Application, Infrastructure |

Domain ve Application proje dosyaları gelecekteki davranışlar için hazırdır.
Henüz bu katmanlarda ölçülebilir kaynak kod bulunmuyor. Framework ve depolama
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
iş davranışları belirlendikçe yapılacaktır. Bu PR'ın üretim kodu teknik sağlık
kontrollerinden oluşur.

PR #7'nin terminal işletmesi, sağlayıcı ve uygulama müşterisi ayrımı gelecekteki
model tasarımına taşınmalıdır. Sağlayıcı-terminal ilişkisi üzerinden kullanıcı,
erişim veya bağımsız kurulum üretilemez. SV-01–SV-03 ve PA-01–PA-07 açık kararları
korunur. İlgili kaynaklar [paydaş modeli](STAKEHOLDER_MODEL.md) ve
[domain kararları](DOMAIN_DECISIONS.md) belgeleridir.

## PostgreSQL ve sağlık kontrolleri

PostgreSQL 18, kullanıcı tarafından seçilen ilişkisel veritabanıdır. Açık kaynak
lisansı ve ilişkisel tutarlılık olanakları, ileride onaylanacak envanter ve geçmiş
kayıtlarının saklanmasına uygundur. Bu PR'da Npgsql ile salt okunur `SELECT 1`
bağlantı kontrolü uygulanmıştır. EF Core, entity mapping, DbContext ve migration
çalışmaları ayrı şema tasarımı aşamasına bağlıdır.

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

Kimlik doğrulama, oturum yönetimi, rol/izin denetimi, müşteri/terminal veri
izolasyonunun uygulaması ve denetim kayıtları sonraki onaylı aşamalara aittir.
API'nin mevcut HTTP yüzeyi iki sağlık yolundan oluşur. Gelecekte iş verisi sunan
uçlar eklenmeden önce ilgili erişim kuralları uygulanmalı ve olumsuz erişim
testleri tamamlanmalıdır.

Müşteri ve iç personel izin katalogları ile MEGA'nın gerçek saha prosedürleri
onay bekleyen ayrıntılar içerir. Servis durumları, kayıt sahipliği, tarihsel
erişim, sağlayıcı erişimi ve kanıt görünürlüğü ilgili AK/IK/KD/PA kararlarıyla
netleştirilmelidir. Mevcut gereksinim ve yetki belgelerinin durumları korunur.

## Test ve coverage stratejisi

- Unit testler mimari sınırları, yapılandırma doğrulamasını ve iptal davranışını sınar.
- WebApplicationFactory testleri API başlangıcını, HTTP durumlarını, kesin JSON
  alanlarını, önbellek başlıklarını ve Development/Production hata yanıtlarını sınar.
- Gerçek PostgreSQL testi ayrı `MEGA_TEST_POSTGRES_CONNECTION` ayarı kullanır.
  Test veritabanı adı `_tests` ile biter. PostgreSQL ana sürümü 18 olarak doğrulanır.
  Testte `SELECT 1` ve gerçek API readiness çağrısı çalışır.
- Yerelde bağlantı ayarı eksikse yalnız PostgreSQL testi gerekçesiyle atlanır.
  CI ortamında aynı eksiklik testi başarısız yapar.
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
eklenmesi şema aşamasına bağlıdır. O aşamada güncel sürümler yeniden doğrulanacaktır.

Sürüm ve uyumluluk kaynakları

- [.NET 10 indirme ve SDK sürümleri](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- [Npgsql 10.0.3](https://www.nuget.org/packages/Npgsql/10.0.3)
- [Npgsql bağlantı kullanımı](https://www.npgsql.org/doc/basic-usage.html)
- [xUnit VSTest adaptörü](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.1)
- [Coverlet VSTest uyumluluğu](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md)
- [PostgreSQL 18 belgeleri](https://www.postgresql.org/docs/18/)
- [Npgsql EF Core sağlayıcısı bağımlılıkları](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.3)
