# B1.1 — Güvenli yetkilendirme karar motoru

16 Kasım 2026 PR #15 görevi, migration gerektirmeyen ve üretimde bütün iş izinlerini kapalı tutan teknik karar altyapısını açıkça onayladı. Bu kayıt B1 tasarım önerileri ile uygulanmış B1.1 kapsamını ayırır. Gerçek MEGA servis prosedürü, rol ataması, terminal erişimi veya müşteri portalı uygulanmadı.

## Bileşenler ve güven sınırı

| Katman | Uygulama / sorumluluk |
| --- | --- |
| Domain | Mevcut `AccountKind` ve hesap geçerliliği; yeni rol veya iş modeli yok |
| Application | `OperationKey`, istek/hesap/kaynak/kapsam/tek yetki yolu/sonuç sözleşmeleri; `OperationAuthorizer` |
| Infrastructure | `EmptyOperationCatalog` ve `UnavailableAuthorizationEvidenceReader`; boş ve kapalı sabit adaptörler |
| API | `BusinessOperationMetadata`, `BusinessAccessRequirement`, `BusinessAccess` named policy ve ince handler |
| Testler | Sentetik katalog/kanıt kaynağı ve endpoint'ler yalnız test assembly'sindeki izole host'larda |

Domain/Application ASP.NET Core, EF veya HTTP türü kullanmaz. Yeni paket veya runtime internet bağımlılığı yoktur. Mevcut SDK 10.0.404, ASP.NET Core/EF Core 10.0.15, Npgsql 10.0.3 ve PostgreSQL 18 korunur; frontend sürümleri değişmez. Veritabanı şeması Identity SchemaVersion2 olarak kalır; yeni migration, seed, rol/izin ataması ve yönetim API'si yoktur.

API kimliği A2 cookie doğrulaması ve PostgreSQL oturum denetiminin koyduğu `SessionUser` üzerinden alır. GUID kimlikler eşleşmelidir. Hesap sınıfı ve aktiflik her kararda mevcut `IAccountStorage` üzerinden sunucudan okunur; public `SessionUser` DTO'su ve cookie değişmez. Route GUID'si yalnız kaynak arama anahtarıdır. İstemcinin UserId/AccountKind/Role/Permission/OrganizationId/TerminalId gövde, query, header veya claim değerleri yetki kanıtı değildir. İşlem kimliği endpoint'in sunucu metadata'sından gelir; eksik, çoğul veya geçersiz metadata reddedilir.

`IAuthorizationEvidenceReader` güvenilir sunucu adaptörü sınırıdır. `TrustedResourceContext` içindeki aidiyet/görünürlük/erişim türü ve doğrulama bayrakları istemci DTO'su değildir. `AccessBasisVerified`, `OwnershipVerified`, `AdditionalConditionsSatisfied` ve `SourceVerified`, gelecekte B2/C1'in gerçek veri ve kurallarla üretmesi gereken kanıtları temsil eder; bu PR bunları veritabanında doğrulayan bir sistem kurmaz. Pozitif örneklerde bunları yalnız test host'u sağlar.

## Karar ve tek yetki yolu

Motor önce etkin kimlik, geçerli oturum ve hesap sınıfını; ardından katalogdaki aynı işlem ve hesap sınıfını doğrular. Kaynağın aynı ID, boş olmayan kuruluş/terminal, doğrulanmış erişim temeli, görünürlük, güncel/tarihsel tür ve ek koşulları gerekir. Müşteri MEGA iç görünümüne erişemez; özel müşteri bağlamında sahiplik kanıtı gerekir. Tarihsel örnekler ayrıca sahiplik ve ayrı tarihsel yetki yolu ister; ortak fiziksel tarihsel görünüm açık kararlar nedeniyle kapalı tutulur. Bunlar gerçek kaynak sorgusu veya tarihsel portal hakkı değildir.

Her `AuthorizationGrant` kendi başına aynı kullanıcı, işlem, hesap sınıfı, kuruluş, terminal, doğrulanmış kaynak kimliği, iptal edilmemiş durum, erişim türü ve `[başlangıç, bitiş)` zaman aralığının tamamını karşılamalıdır. Bir satırın izni diğerinin kapsamı/geçerliliği/kaynağıyla birleştirilmez. Null/boş kapsam global değildir; wildcard işlem yoktur. Rol, yönetici unvanı, personel hesabı, firma/sağlayıcı ilişkisi veya bir işleme sahip olmak kendi başına erişim/devir yetkisi üretmez.

Sonuç `Allow`, `Deny` veya `Unavailable` olur; yalnız `Allow` ve geçerli başarı gerekçesi erişim sağlar. Eksik/arızalı güvenlik kaynağı kapalı kalır; exception metni ve kanıt HTTP'ye/loga taşınmaz. Çağıranın iptali korunur. Pozitif karar cache'i yoktur; her değerlendirmede güncel kanıt yeniden okunur. Sentetik kaldırma sonraki isteği reddederken A2 oturumu devam eder. Bu test gerçek PostgreSQL yetki iptali veya devam eden yazmayla tutarlılık garantisi değildir.

## Üretimin kapalı kalması ve A2

Üretim DI kaydı her ortamda aynı sabit boş kataloğu ve kanıt vermeyen adaptörü kullanır. Configuration/environment/client için izin etkinleştirme dalı yoktur. Sentetik kayıtlar production kaynaklarında bulunmaz. Gerçek Production host'u sahte etkinleştirme ayarlarıyla da katalog/kanıt/karar ve yalnız yedi onaylı endpoint bakımından test edilir.

Named policy default/fallback'i otomatik miras almaz. Bu nedenle `BusinessAccess` açıkça `MegaSession` authentication, authenticated-user ve Application kararını zorunlu tutar. Gerçek A2 oturum işareti, HTTPS ve kimlik eşleşmesi olmadan handler `Fail` çağırır. Ret/belirsizlikte de açık `Fail`, başka handler'ın rol/claim veya koşulsuz `Succeed` sonucunu veto eder; iki kayıt sırası test edilir. Anonim HTTP isteği 401, doğrulanmış fakat izinsiz/belirsiz istek 403 alır. İç gerekçe açıklanmaz; gelecekteki görünmez kaynak 404 politikası seçilmedi.

DefaultPolicy/FallbackPolicy, `SessionOnly`, A2'nin beş auth ve iki health ucu değiştirilmedi. Mevcut anonim logout CSRF korumalı kalır; session/logout-all `SessionOnly` kullanır. Yeni iş endpoint'i veya anonim istisna yoktur. Cookie, CSRF, lockout, limiter, session iptali, MFA etkin hesaba tam oturum vermeme ve production anahtar korumaları aynı zincirdedir. MFA/TOTP/passkey/kurtarma geliştirmesi kullanıcının kararıyla ertelendi.

ASP.NET Core davranışının dayanağı: [policy ve handler belgeleri](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0), [10.0.15 AuthorizationHandlerContext kaynağı](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/Security/Authorization/Core/src/AuthorizationHandlerContext.cs). Açık `Fail` sonradan `Succeed` ile başarıya dönmez.

## Açık işler ve riskler

B2/C1 için ayrıca onaylı kuruluş/terminal/ilişki, kaynak sahipliği/dönemi/görünürlüğü, işlem kataloğu, atama/devir/kaynak zinciri ve revocation veri modeli gerekir. Liste/detay/toplam/yazma izolasyonu gerçek PostgreSQL verileriyle sınanmalıdır. İzin kaldırma ile iş yazması yarışı, transaction/commit sınırı ve dağıtık cache tutarlılığı bu PR'de çözülmedi. Gelecekte DI adaptörünü değiştirmek tek başına iş erişimini açmak için yeterli kabul değildir; bu kararlar ve testler tamamlanmalıdır.

P-01–P-15, IP-01–IP-28 ve IR adayları taslak kalır. AK/IK/KD/PA/SV kararları; ilk admin/aktivasyon, güvenli devir sınırı, MEGA kapsamını atayan kişi, iç not, sürüm doğrulama için ayrı izin, bildiren/gerçek aktör ayrımı, tarihsel hak ve sağlayıcı portalı ayrıntıları kapanmadı. DD-01/02/07'nin kabul geçmişi korunur; ilişki otomatik hak değildir. Gerçek teknik servis prosedürleri bilinmiyor. Production işletim/TLS/proxy/anahtar ve çok instance riskleri A2 kaydındaki gibi açıktır. Dağıtım veya main merge yapılmaz.

## Doğrulama kanıtı

Yerel doğrulama Windows üzerinde PostgreSQL **18.7** ile ayrı `mega_session_a2_tests` veritabanında yapıldı. Başlangıçta kapalı olan mevcut test kümesi yalnız bu doğrulama için başlatıldı. Üretim bağlantısı kullanılmadı. Backend komutu (yalnız sentetik test bağlantısı environment içinde):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
```

Gerçek terminal çıktısının ilgili satırları:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:    66, Skipped:     0, Total:    66
Passed!  - Failed:     0, Passed:   109, Skipped:     0, Total:   109
Domain 100,00% (1/1)
Application 100,00% (70/70)
Infrastructure 99,36% (1390/1399)
Api 97,84% (226/231)
Backend 99,18% (1687/1701), minimum 81%
Coverage gate passed.
```

Betik locked restore, Release build, `dotnet format --verify-no-changes --no-restore`, dokuz coverage-denetimi regresyonu, bütün unit/integration testleri ve %81 kapılarını çalıştırdı. `HttpsBrowserTests` bu 109 testin içindedir; gerçek Kestrel ve güvenilir HTTPS sertifikasıyla iki masaüstü/mobil Chromium auth senaryosunu çalıştırır, sertifika bypass yoktur. A1/A2 mevcut 15 unit ve 90 integration testi korundu; B1.1 51 unit ve 19 integration örneği ekledi. Test/coverage kapsamı daraltılmadı, skip yoktur.

Frontend `frontend/` altında gerçek komutlar ve sonuçlar:

| Komut | Sonuç |
| --- | --- |
| `npm run typecheck` | Exit 0 |
| `npm run lint` | Exit 0, max-warnings 0 |
| `npm run build` | Exit 0; `built in 499ms` |
| `npm run test:coverage` | `Tests 32 passed (32)`; `Lines : 97.7% (85/87)` |
| `npm run test:e2e` | `14 passed (25.1s)`, masaüstü/mobil Chromium |
| `git diff --check` | Exit 0, çıktı yok |

Yerel ham loglar ignored `artifacts/b1-backend-validation.log`, `artifacts/b1-frontend-*.log` ve TRX/Cobertura raporları `artifacts/test-runs/04f4c6fc-392d-4825-bfac-6b537798efe3/` altındadır. İçerik örnekleri sentetiktir; bu belgeye sır kopyalanmadı. Playwright yalnız NO_COLOR/FORCE_COLOR ortam uyarısı verdi; test başarısızlığı yoktur.

İlk hedefli API çalıştırmasında **18 geçti/1 başarısız** oldu: metadata testi mevcut anonim logout ucunu yanlışlıkla SessionOnly bekliyordu; A2 uygulamasına dokunmadan beklenti düzeltildi. İlk derlemede kullanılmayan catch değişkeni hatası düzeltildi. Frontend test komutlarını dosyaya yönlendiren ilk kabuk denemesinde `:` karakterli log dosya adı Windows tarafından reddedildi; güvenli dosya adıyla coverage ve e2e komutları gerçekten yeniden çalıştırıldı. Son tam çalıştırmada başarısız veya atlanmış test yoktur. Gerçek iş kaynağı/atama/iptal-yazma yarış testleri uygulanmış özellik değildir ve bu kapsamda çalıştırılmış gibi sunulmaz; B2/C1 onayı ve veri modeli gerektirir.

Son kaynak incelemesinde boş production kataloğuna alternatif yapılandırma dalı, değişmiş default/fallback, auth-only named policy, çapraz yetki birleşimi, istemci kanıtına güven, müşteri iç erişimi, cookie permission kanıtı veya yeni migration bulunmadı. Gerçek B2/C1 garantileri ileri sürülmedi. Draft PR ve aynı commit'in GitHub Actions bağlantıları teslim PR'ında kayıtlıdır; main merge ve deployment yapılmaz.
