# mega-maintenance-system
Industrial Asset, Maintenance and Service Management System

## Backend geliştirme

ASP.NET Core 10 tabanı, dört üretim katmanı ve iki test projesi içerir.
Bu aşamanın kapsamı ilk teknik temeldir. Ürün kabulü için gereksinim ve güvenlik
belgelerinde tanımlanan onaylar ve doğrulamalar ayrıca tamamlanmalıdır.

```powershell
dotnet restore MegaMaintenance.sln --locked-mode
dotnet build MegaMaintenance.sln --no-restore --configuration Release
dotnet run --project src/MegaMaintenance.Api --no-launch-profile --urls http://localhost:5202
```

`GET http://localhost:5202/api/health` başarılı durumda `{"status":"healthy"}` döndürür.

- [Windows geliştirme rehberi](docs/DEVELOPMENT.md)
- [Mimari ve teknik kararlar](docs/ARCHITECTURE.md)
- [Geliştirme kuralları](AGENTS.md)
