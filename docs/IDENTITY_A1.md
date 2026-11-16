# Identity A1 — onaylı saklama altyapısı

> Bu belge A1'in tarihsel kapsam kaydıdır. 16 Kasım 2026 PR #14 görevi A2'yi ayrıca
> onayladı; güncel oturum/pasifleştirme davranışı ve kanıtlar [AUTH_SESSION_A2.md](AUTH_SESSION_A2.md)
> içindedir. Aşağıdaki A2'nin henüz bulunmadığı ifadeler A1 teslim tarihini anlatır.

16 Kasım 2026 tarihli PR #13 görevi yalnız bu belgede belirtilen hesap saklama
modelini, paketleri ve ilk migration kapsamını onaylar. A2, B1 ve yönetim süreçleri
onaylanmış veya uygulanmış değildir. [Önceki mimari taslak](AUTHENTICATION_ARCHITECTURE.md),
[plan](AUTH_IMPLEMENTATION_PLAN.md) ve [karar sicili](SECURITY_DECISION_REGISTER.md)
bu kapsam notuyla birlikte okunur.

## Uygulanan sınır

Tek Identity deposu, kullanıcı ve rol anahtarları Guid/UUID. Hesap sınıfları
MegaPersonnel=1 ve Customer=2; aynı kişinin iki ayrı güvenlik hesabı olabilir.
Hesapta tek TerminalId, kuruluş ilişkisi veya otomatik işlem izni yoktur.
IAccountStorage oluşturma, güvenli özet okuma, pasifleştirme ve parola hash
doğrulaması için framework bağımsız iç Application sözleşmesidir. Bu sözleşme bir
yetkilendirme veya login servisi değildir; dış kullanıma açılmamıştır.

Yeni hesaplar uygulamada ve DB varsayılanında pasiftir (IsActive=false).
Bu, bilinmeyen aktivasyon prosedürünü otomatik kabul etmemek içindir. İlk oluşturma
anında DeactivatedAtUtc boştur; açık pasifleştirme işlemi zamanı doldurur ve tekrar
çağrıda ilk pasifleştirme zamanını korur. Aktivasyon akışı bulunmaz. CreatedAtUtc
ve DeactivatedAtUtc UTC tutulur; PostgreSQL mikrosaniye hassasiyetiyle eşleştirilir.
IsActive saklanması oturum iptalinin uygulanmış olduğu anlamına gelmez.

AccountKind ve CreatedAtUtc sıradan EF güncellemelerinde değiştirilemez; hesap türü
için private setter, uygulama doğrulaması ve DB IN (1,2) kısıtı vardır. Doğrudan DB
yazabilen ayrıcalıklı operatör, uygulamanın güncelleme sınırını aşabilir; üretim DB
erişim yetkileri ayrı işletim konusu olarak korunmalıdır.

Kullanıcı adı zorunlu; Identity normalizer + DB unique UserNameIndex eşzamanlı ve
büyük/küçük harf varyasyonlu kayıtları sınırlar. DB yarışındaki unique violation
güvenli DuplicateUserName sonucuna çevrilir; başarısız ekleme context'ten ayrılır.
Özet ve sonuçlarda parola/hash/Identity hata açıklamaları yoktur. Parola Identity
UserManager/PasswordHasher ile saklanır ve doğrulanır; özel hash algoritması yoktur.
Framework parola doğrulama varsayılanları değiştirilmedi; nihai parola/lockout
politikası A2 kararıdır. VerifyPasswordAsync yalnız hash doğrular; hesap etkinliği,
MFA, giriş limiti veya oturum yetkisi hakkında olumlu karar üretmez.

E-posta opsiyoneldir; benzersiz e-posta politikası eklenmedi. Bu, ortak e-posta
kullanımı hakkında nihai iş kararı değildir. Hesap/rol seed'i ve rol atama akışı yok.
EF saklama sınırı yeni/değişen UserRole atamalarını kapalı tutar; müşterinin iç rol
kazanması da bu yoldan mümkün değildir. AspNetUserRoles tablosunun varlığı terminal
erişimi vermez. Rol/claim tabloları izin-kapsam politikasının yerine geçmez.

## Paket ve store seçimi

| Bileşen | Sabit sürüm | Lisans / amaç |
| --- | --- | --- |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 10.0.15 | MIT; rol destekli Identity EF store |
| Microsoft.EntityFrameworkCore.Design | 10.0.15 | MIT; PrivateAssets=all, migration tasarım araçları |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.3 | PostgreSQL; EF Core 10.0.4 dahil, 11.0.0 hariç aralıkla uyumlu |
| dotnet-ef (yalnız geliştirme aracı) | 10.0.15 | Görev sırasında artifacts/tools altında kullanıldı |

NuGet kararlı 10.0 sürüm listeleri ve indirilen paketlerin nuspec lisans/bağımlılık
metadatası 16 Kasım 2026'da kontrol edildi. Restore edilen EF Core 10.0.15,
provider aralığını karşılar. Transitif grafik packages.lock.json ile sabitlenir.
Lisanslar bileşen kullanımını kapsar; sunucu işletimi ve bakım maliyeti hakkında
ücretsiz taahhüt verilmez. Yeni ücretli servis yoktur.

Store SchemaVersion açıkça Version2'dir. .NET 10 Version3 passkey tablosu ekler;
A1 passkey/MFA akışı içermediğinden bu model seçilmedi. Yedi standart tablo:
AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetUserClaims, AspNetRoleClaims,
AspNetUserLogins, AspNetUserTokens. EF ayrıca __EFMigrationsHistory tutar.
UserTokens bir cihaz/oturum tablosu değildir. Harici sağlayıcı yapılandırılmadı.

Birincil kaynaklar:
- [Identity EF store kaynak kodu](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Identity/EntityFrameworkCore/src/IdentityUserContext.cs)
- [Identity EF paketi](https://www.nuget.org/packages/Microsoft.AspNetCore.Identity.EntityFrameworkCore/10.0.15)
- [EF Design paketi](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Design/10.0.15)
- [Npgsql EF paketi](https://www.nuget.org/packages/Npgsql.EntityFrameworkCore.PostgreSQL/10.0.3)

## Katmanlar ve migration

Domain yalnız hesap sınıfı ve geçerlilik kuralını taşır. Application sonuç/özet ve
IAccountStorage sözleşmesini içerir. IdentityUser, UserManager, DbContext ve provider
Infrastructure içindedir. API yalnız DI kaydı ekler; AddIdentityCore kullanılır,
cookie, JWT, SignInManager ve kullanıcı/login/registration endpoint'i eklenmez.
Mevcut iki health yolu değişmez. Migration başlangıçta otomatik çalıştırılmaz.

InitialIdentityStorage migration ve snapshot Infrastructure/Identity/Migrations
altındadır. SQL incelemesi şu komutla yeniden üretilebilir:

```powershell
dotnet-ef migrations script --project src/MegaMaintenance.Infrastructure --configuration Release --output artifacts/pr13-identity.sql
```

Design factory yalnız model üretiminde bağlantı kurulmayacak yerel bir tasarım
adresi kullanır. Production migration uygulama yetkisi vermez. Testler yalnız açık
MEGA_TEST_POSTGRES_CONNECTION, loopback host, _tests son eki, uygulama bağlantısından
ayrım ve PostgreSQL 18 doğrulaması sonrası MigrateAsync çağırır. DB silme, truncate
veya EnsureDeleted yoktur. Test verileri yalnız sentetiktir.

## Özel ağ ve sonraki aşama

Runtime için internet/Entra/Google/harici API/bulut bağımlılığı eklenmedi. Geliştirme
NuGet indirmesi runtime bağımlılığı değildir. Şirketin işletim sistemi, sunucu,
VPN/hat, DNS ve ağ topolojisi doğrulanmadı; test kümesi şirket ortamını temsil etmez.
Sağlayıcı ilişkisi hiçbir hesap veya erişim üretmez; DD kabul geçmişi ve PA/SV açık
kararları korunur. Hesabı kimin açacağı/aktive edeceği, ilk yönetici, rol/terminal
kapsamı, yetki devri ve denetim politikası AK/IK kararlarıyla hâlâ açıktır.

A2'de ayrıca onaylanacaklar: login/logout, güvenli cookie, HTTPS/sertifika,
CSRF, rate limiting, etkin hesap ve oturum iptali, Data Protection anahtarlarının
saklanması. MFA/kurtarma ve React giriş ekranı da henüz yoktur. A1 gerçek kullanıcı
girişine hazır veya üretim güvenliği tamamlanmış olarak sunulmaz.

## Yerel doğrulama kanıtı

16 Kasım 2026: PostgreSQL 18.7, yalnız göreve ait loopback test kümesi ve
mega_identity_tests veritabanı kullanıldı. Migration bu test DB'sinde uygulandı;
Down yalnız SQL olarak üretildi, DB'de çalıştırılmadı. SQL çıktısı yerelde
artifacts/pr13-identity.sql, test kanıtları artifacts/test-runs altındadır.

```text
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
Build succeeded. 0 Warning(s), 0 Error(s)
Coverage gate regression tests passed: 9
Unit:        Passed 14, Failed 0, Skipped 0
Integration: Passed 27, Failed 0, Skipped 0
Domain 100.00% (1/1)
Application 100.00% (5/5)
Infrastructure 99.52% (832/836)
Api 100.00% (23/23)
Backend 99.54% (861/865), minimum 81%
Coverage gate passed.

npm.cmd run typecheck / lint / build: successful
npm.cmd run test:coverage: Tests 32 passed; Lines 97.7% (85/87)
npm.cmd run test:e2e: 14 passed (36.7s)
```

İlk entegrasyon çalışmasındaki dört başarısızlık giderildi: iki hesap türünde
timestamp hassasiyeti farkı, geçersiz ad testindeki yetersiz parola hazırlığı ve
Down SQL testinin başlangıç sürümü. Son tam çalışmada başarısız/atlanan test yoktur.
Coverage kapsamı daraltılmadı; migration ve snapshot dahil ölçülür. Şirket ağı,
production migration/dağıtım ve A2 giriş güvenliği bu testlerle doğrulanmış sayılmaz.
