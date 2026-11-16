# Kimlik doğrulama mimarisi — inceleme taslağı

> 16 Kasım 2026 — PR #13 A1 güncellemesi: Kullanıcı Identity + EF Core + PostgreSQL hesap saklama ve sınırlı şemayı açıkça onayladı. Uygulanan kapsam ve güvenlik sınırları [IDENTITY_A1.md](IDENTITY_A1.md) içinde kayıtlıdır. A2/oturum, yönetim ve yetki kararları açık kalır.

Durum: **Açık / Onay bekliyor**. Tarih: 13 Kasım 2026. PR #12 yalnız karar
hazırlığıdır; merge edilmesi uygulama, şema veya güvenlik politikası onayı değildir.
A1 saklama kapsamı artık onaylı ve uygulanmıştır; bu belgedeki kalan oturum/erişim
yaklaşımları öneridir ve uygulanmış değildir.

## Dayanak ve mevcut durum

[Mimari](ARCHITECTURE.md) ASP.NET Core 10, React SPA ve PostgreSQL 18 temelini
belgeler. PR #12 hazırlanırken yalnız sağlık API'leri vardı. PR #13 A1 ile Identity store
ve migration eklendi; login ve yetkilendirme hâlâ bulunmaz. Vite göreli `/api` isteklerini backend'e proxy'ler.
[Gereksinimler](REQUIREMENTS.md) N-002/Q-14 ve [müşteri modeli](AUTHORIZATION_MODEL.md)
AK-09 kimlik doğrulama yöntemini açık bırakır. İç hesap ayrımı
[iç model](INTERNAL_AUTHORIZATION_MODEL.md) IK-09 kapsamındadır.
Inter ve mevcut [kurumsal tasarım](BRANDING.md) korunur.

## Seçenek karşılaştırması

| Aday | Kazanç | Risk / yük | Ücretsiz kullanım ve öneri |
| --- | --- | --- | --- |
| ASP.NET Core Identity + PostgreSQL + cookie | Hesap, parola hash'i, kurtarma ve MFA için framework altyapısı; mevcut backend ile uyum | Hesap yaşam döngüsü, e-posta teslimi ve oturum iptali yine tasarlanmalı; Identity rolü terminal yetkisi değildir | Açık kaynak bileşen adayı; işletim maliyeti ayrı. Bu SPA için önerilen aday |
| Identity olmadan cookie + özel hesap deposu | Dar bir yüzey kurulabilir | Hash, kurtarma, lockout ve güvenlik güncellemelerinin bakım yükü artar | Lisans ücreti zorunlu değil; özel güvenlik kodu nedeniyle önerilmiyor |
| OIDC sağlayıcısı + sunucuda oturum/BFF | Kurumsal SSO ve merkezi MFA ile uyum | Gerçek kurumsal dizin, erişilebilirlik ve işletim sorumlusu bilinmiyor | Ancak mevcut ücretsiz altyapı doğrulanırsa alternatif; ücretli servis seçilmedi |
| OAuth/OIDC erişim token'ı / JWT | Ayrı mobil veya üçüncü taraf istemci gereksiniminde değerlendirilebilir | İhraççı, audience, süre, refresh rotation ve iptal tasarımı gerekir | Bugünkü tarayıcı SPA'sı için gereklilik kanıtı yok; localStorage token varsayılanı önerilmiyor |

Identity bir OAuth/OIDC sunucusu değildir. Identity API'nin yerleşik bearer token
seçeneği de JWT diye varsayılmamalıdır. Örneklerdeki bütün uçları, özellikle açık
kayıt uçlarını, topluca etkinleştirmek bu projenin hesap yönetimi kararı yerine geçmez.

## Önerilen akış ve barındırma koşulları

Production adayı: React ve `/api` tek HTTPS origin arkasında yayımlansın.
Kimlik doğrulama cookie'si `Secure`, `HttpOnly`, host-only ve `Path=/` olsun;
`SameSite=Lax` başlangıç adayıdır. Strict, dış bağlantılardan dönüş deneyimiyle
ayrıca test edilir. Hiçbir cookie ayarı bu PR'da uygulanmaz.
Cross-origin zorunluysa credential CORS yalnız açık origin listesiyle, cookie
SameSite ve TLS koşullarıyla yeniden tasarlanır; wildcard + credentials kullanılmaz.
Same-site ile same-origin aynı değildir; kardeş alt alanlar da tehdit yüzeyidir.

Geliştirmede React aynı göreli `/api` yolunu kullansın; Vite proxy üzerinden
cookie ve CSRF davranışı test edilsin. Güvenli cookie kabul testi için yerel HTTPS
önerilir. Mevcut HTTP health geliştirme ortamı güvenli login ortamı kanıtı sayılmaz;
production cookie ayarlarını gevşeterek çözülmez. Proxy ve TLS termination güven
sınırı, forwarded headers kaynakları Q-14 onayında belirlenmelidir.

Oturum bileti cookie içinde korunsa bile varsayılan cookie authentication,
her istekte iptal sorgulayan sunucu oturumu deposu değildir. Öneri: rastgele bir
oturum tanımıyla sunucuda etkinlik/iptal ve hesap güvenlik sürümü kontrolü;
alternatif korumalı bileti her istekte etkin hesap/oturum kaydıyla doğrulamaktır.
Seçim ve fiziksel saklama ayrıca onaylanır. Identity security stamp periyodik
kontrolü tek başına anında iptal garantisi vermez. Eski cookie içindeki izin
claim'leri güncel yetki kararı yerine kullanılmaz.

## Savunma ve yaşam döngüsü önerileri

| Konu | Önerilen tasarım ve doğrulama hedefi | Açık karar |
| --- | --- | --- |
| CSRF | Framework antiforgery token'ını React'e kontrollü yanıtta ver; bellekte tutup header ile gönder. Sunucu cookie-token çiftini doğrulasın. Login, logout ve diğer durum değiştiren uçlar dahil; GET yan etki üretmesin. SameSite ve CORS tek başına yeterli değil | AK-09, Q-14; token yenileme login/logout ve çoklu sekmede test edilir |
| XSS / çalma | HttpOnly cookie okunmasını sınırlar; XSS yine kullanıcı adına istek yapabilir. Güvenli render, HTML enjeksiyonundan kaçınma, CSP değerlendirmesi ve bağımlılık kontrolü gerekir. Token/parola loglanmaz | N-003, AK-08 |
| Logout / pasifleştirme | Cookie silmeye ek olarak ilgili sunucu oturumunu iptal et. Pasif hesap tüm cihazlardan yeni istekte reddedilsin; yetki kaldırma güncel izin değerlendirmesine yansısın | AK-05/06, IK-08/09; devam eden yazma yarışının kesinleşme kuralı onay bekler |
| Süre ve cihazlar | Boşta kalma ve mutlak süre birlikte; sliding süre mutlak sınırı aşmasın. Cihaz bazlı çıkış ve tüm oturumları kapatma adayı; IP adresi kimlik kanıtı değildir | AK-09/IK-09; süre, kalıcı giriş ve cihaz sınırı belirlenmedi |
| Parola ve kurtarma | Identity hash altyapısı; düz parola veya geri çözülebilir saklama yok. Genel yanıtlarla hesap keşfini azalt; kısa ömürlü, amaca bağlı, yeniden kullanılamayan sıfırlama akışı ve güvenli teslim kanalı. Sıfırlama sonrası otomatik login yerine yeniden giriş, eski oturum iptali önerisi | AK-09; parola parametreleri, token süresi, e-posta doğrulaması ve teslim kanalı onay bekler. SMTP/ücretli servis varsayılmaz |
| Brute-force | Hesap ve ağ/kaynak bazlı rate limiting + kontrollü lockout; hesap kilitlemeyle hizmet engelleme riskini ve dağıtık saldırıyı birlikte test et | Eşikler, geri açma ve destek akışı AK-09; sabit rakam seçilmedi |
| MFA | İlk aday yönetim işlemleri ve MEGA iç hesapları için TOTP veya uygun passkey; kurtarma kodları ve MFA sıfırlama da güçlü doğrulama gerektirir | Zorunlu gruplar, yöntem ve kurtarma onay bekler; SMS/ücretli kanal seçilmedi |
| İlk yönetici | Operatörün kontrollü, tek seferlik bootstrap işlemi; ortak varsayılan parola ve açık HTTP bootstrap ucu yok. Yeniden çalıştırma ikinci yönetici üretmesin, işlem denetlensin, geçici sır depoya/loga girmesin | Yetkili operatör IK-07; ilk hesap müşteri verisine sınırsız erişim anlamına gelmez |

PostgreSQL'de Identity EF store adaydır; Npgsql EF provider ayrıca gerekecektir.
A1 paket/sürüm/şeması IDENTITY_A1.md içinde kayıtlıdır; kalan akışlar seçilmedi. Kimlik adaptörü Infrastructure'da,
HTTP/cookie/antiforgery API'de, iş kapsamı kararları Application'da önerilir;
Domain Identity/EF bağımlılığı almaz. Data Protection anahtarlarının korumalı kalıcı
saklanması, çok instance paylaşımı, yedekleme ve rotasyonu production ön koşuludur;
anahtar kaybı cookie/kurtarma akışlarını etkileyebilir. DB erişimi en az ayrıcalıkla
ve TLS koşullarıyla değerlendirilir. İşletim ve yedekleme bedelsiz kabul edilmez.

## Teknik kaynaklar

13 Kasım 2026'da incelenen birincil kaynaklar; proje önerileri bu kaynaklardan
yapılan tasarım çıkarımlarıdır, ürün onayı değildir:

- [Microsoft Identity](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity?view=aspnetcore-10.0): hesap altyapısı.
- [Microsoft SPA kimlik doğrulama](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-api-authorization?view=aspnetcore-10.0): tarayıcıda cookie seçeneği, bearer token sınırı.
- [Microsoft cookie authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0): cookie bileti ve principal doğrulaması.
- [Microsoft antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0): CSRF koruma altyapısı.
- [Npgsql EF provider](https://www.npgsql.org/efcore/): PostgreSQL EF adaptörü.
- [OWASP oturum rehberi](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html): cookie, süre ve iptal riskleri.

Kaynaklar teknik yetenekleri açıklar; kesin paket lisansları ve uyumlu sürümler
uygulama PR'ı öncesinde tekrar doğrulanmalıdır. Ücretli servis seçilmemiştir.
Devam: [erişim taslağı](SECURITY_ACCESS_DESIGN.md),
[karar sicili](SECURITY_DECISION_REGISTER.md), [uygulama planı](AUTH_IMPLEMENTATION_PLAN.md).
