# MEGA Maintenance System

MEGA Maintenance System, endüstriyel envanter, bakım ve teknik servis süreçlerini tek sistemde toplamak için geliştiriliyor. İlk işlevsel pilot, yetkili kullanıcının terminalden dolum adası ve kurulu ekipmana kadar ilerleyebildiği envanter akışını kapsıyor.

## Uygulama durumu

| Kapsam | Durum |
| --- | --- |
| A2 giriş, oturum ve çıkış | `main` üzerindeki arayüz yerel HTTPS pilotunda gerçek A2 oturumunu kullanır. |
| Terminal, dolum adası ve ekipman | `main` üzerindeki pilot liste ve detay ekranları PostgreSQL verisini okur. Yetkili kapsam dışında veri dönmez. |
| Ekipman oluşturma ve ilk kurulum | `main` üzerinde D.2.2 command ledger şeması bulunur. D.3 yürütücüsü ve kayıt API’si yerel pilotta doğrulanmış, henüz commit edilmemiş ayrı geliştirmedir. |
| Genel Bakış | Örnek veriyle çalışan prototip. Bağlantı kartı API çalışma durumunu gösterir. |
| Bakım, arıza, iş emri, teknik servis ve raporlama | Ürün akışları henüz teslim edilmedi. |

Pilot müşteri, kendisine açıkça tanımlanmış terminal ve envanter kayıtlarını okur. Personel ve yönetim yetkileri ayrı iş kurallarına bağlıdır. D.3’teki yerel sentetik personel hesabının kayıt izni tek pilot konumuyla sınırlıdır. Rol modeli, çalışma ekranı durumundan ayrı belgelenir. [Yetki modeli](docs/AUTHORIZATION_MODEL.md) · [Ürün yol haritası](docs/PRODUCT_ROADMAP.md)

## Mimari ve araçlar

- **API ve arayüz:** ASP.NET Core 10, React 19, TypeScript 6, Vite 8.
- **Veri:** EF Core 10, Npgsql ve PostgreSQL 18. Identity ve Maintenance migration geçmişleri ayrıdır.
- **Katmanlar:** Domain iş kurallarını, Application kullanım ve yetki sözleşmelerini, Infrastructure veri erişimi ve Identity’yi, API HTTP ve oturum sınırını içerir.
- **Geliştirme:** Git, PowerShell, `global.json` ile seçilen .NET SDK 10.0.404 sürüm ailesi ve `frontend/.node-version` ile seçilen Node.js 26.13.1. Ayrıntılar ve onaylı araç kurulumu [Windows geliştirme rehberinde](docs/DEVELOPMENT.md).

| Dizin | İçerik |
| --- | --- |
| `src/` | Domain, Application, Infrastructure ve API |
| `frontend/` | Web arayüzü, bileşen testleri ve Playwright |
| `tests/` | .NET birim, entegrasyon ve ayrı deneysel doğrulamalar |
| `ops/postgresql/` | Yöneticinin çalıştırdığı rol, migration önkoşulu ve pilot SQL işlemleri |
| `scripts/`, `.github/workflows/` | Test, coverage ve CI |
| `docs/` | Güncel rehberler, ürün yol haritası ve tarihsel teknik kayıtlar |

## Yerel geliştirme

Depo kökünde paketleri kilitli modda geri yükleyin. İş istasyonunda ortak veya üretim veritabanına bağlanmadan önce [PostgreSQL ve migration rehberini](docs/DEVELOPMENT.md#postgresql-bağlantısı) izleyin.

```powershell
dotnet restore MegaMaintenance.sln --locked-mode
dotnet run --project src/MegaMaintenance.Api --launch-profile http
```

API’nin çalışma kontrolü `http://localhost:5202/api/health`, veritabanı hazırlık kontrolü `http://localhost:5202/api/health/ready` adresindedir. Hazırlık için ayrı geliştirme veritabanı ve kısıtlı çalışma hesabı gerekir.

İkinci terminali depo kökünden açın.

```powershell
Set-Location frontend
npm.cmd ci
npm.cmd run dev
```

Varsayılan arayüz `http://localhost:5173` adresindedir. **Gerçek A2 oturumu ve pilot envanter için** güvenilir yerel HTTPS, ayrı `mega_mvp_pilot` veritabanı ve açık pilot ayarı gerekir. Normal HTTP geliştirme adresi, pilot giriş adresinden ayrıdır. [Yerel HTTPS pilot rehberi](docs/PILOT.md)

## Doğrulama

```powershell
dotnet test tests/MegaMaintenance.UnitTests --configuration Release
npm.cmd --prefix frontend run typecheck
npm.cmd --prefix frontend test
```

PostgreSQL entegrasyon testleri için ayrı sentetik küme kullanın. Playwright genel UI paketi oturum ve pilot envanter yanıtlarını taklit eder, sağlık kontrolünde ASP.NET Core sürecini kullanır. Gerçek HTTPS A2 testleri ayrı yapılandırmadadır. [Test ve CI rehberi](docs/DEVELOPMENT.md)

Güvenlik kuralları için [SECURITY.md](SECURITY.md), katkı akışı için [CONTRIBUTING.md](CONTRIBUTING.md), tüm teknik belgeler için [dokümantasyon indeksi](docs/README.md).
