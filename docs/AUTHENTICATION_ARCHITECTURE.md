# Kimlik doğrulama mimarisi

> 11 Aralık 2026 güncel durum. A2 ile gerçek React girişi yerel HTTPS pilotunda etkin. Üretim ve A3 kapsamı ayrı karar gerektirir. Aşağıdaki tarihli kararlar ilk onaylarını anlatır. [Güncel pilot kullanımı](PILOT.md)

16 Kasım 2026: PR #14 görevi A2 mimarisini, UserSessions şemasını ve başlangıç güvenlik politikalarını açıkça onayladı. [A1](IDENTITY_A1.md) korunur. Gerçek aktivasyon, ilk yönetici, MFA/kurtarma, React login, terminal yetkilendirmesi ve production dağıtımı bu onayın dışındadır.

## Uygulanan zincir

ASP.NET Core/Identity/EF Core 10.0.15 + Npgsql 10.0.3 + PostgreSQL 18; React ve API için aynı HTTPS origin. Runtime internet, Entra, Google, OAuth, ücretli bulut veya harici session store gerektirmez. JWT/storage token kullanılmaz.

Application IAuthenticationSessions ve güvenli sonuçları; Infrastructure UserManager hash/lockout ve transaction'ları; API cookie/CSRF/rate limiting/HTTPS ve authorization middleware'ini içerir. Framework türleri Domain/Application'a taşınmadı. Yeni hesaplar pasif, Guid kimlik ve hesap türü değişmezliği korunur; rol atamaları kapalıdır.

Login kullanıcı adını Identity normalizer ile bulur. Aktiflik/lockout/MFA denetiminden sonra Identity parola hash'ini doğrular. Oturum oluşturmadan hemen önce hesap tekrar okunur. TwoFactorEnabled hesap A3 olmadığı için genel 401 alır; tam cookie/session oluşmaz.

Cookie: __Host-MegaSession; HttpOnly, Secure, SameSite=Lax, Path=/, Domain yok. Kalıcı giriş/sliding ticket yok. Her login yeni Guid oturum ve bilet üretir. Cookie yalnız kullanıcı ve oturum kimliğini taşır. Her istekte tek doğrulama zinciri PostgreSQL kaydını, kullanıcı eşleşmesini, iptal/idle/mutlak süreyi, güncel aktiflik/stamp/MFA'yı denetler. Periyodik stamp veya session cache kullanılmaz. DB arızası genel 500 ile erişimi kapatır. Health DB oturum kontrolü yapmaz.

## HTTP sözleşmesi

| Yol | Davranış |
| --- | --- |
| GET /api/auth/antiforgery | Framework cookie'si ve requestToken; anonim |
| POST /api/auth/login | Yalnız userName/password JSON; 200 id/userName özeti veya genel 401 |
| GET /api/auth/session | Geçerli oturumun id/userName özeti; idle uzatmaz |
| POST /api/auth/logout | CSRF ile mevcut oturumu iptal; idempotent 204 |
| POST /api/auth/logout-all | Geçerli oturum ve CSRF; tüm oturumları iptal; 204 |

Auth yolları HTTPS gerektirir; hata/429 dahil Cache-Control: no-store. İstek/CSRF hatası 400, limit 429, altyapı hatası ayrıntısız Problem Details 500. 401/403 yönlenmez. Login gövdesi chunked dahil 4096 byte, ad 256, parola 1024 karakter; bilinmeyen JSON alanları reddedilir.

Request token bellekte tutulup X-CSRF-TOKEN header'ıyla gönderilir. JSON endpoint filter açıkça ValidateRequestAsync çağırır; başarısız CSRF auth yan etkisi üretmez. Login/logout antiforgery cookie'sini siler; istemci GET /antiforgery ile yeni bağlama ait çifti almalıdır. İdempotent logout da güncel anonim token gerektirir. Antiforgery cookie HttpOnly/Secure/host-only, Path=/, SameSite=Strict'tir.

Beş yanlış parola 15 dakika kilit; LockoutEnabled=false olan A1 hesapları da kapsanır. Satır kilidi eşzamanlı sayaç kaybını engeller. Bilinmeyen/pasif/kilitli/MFA hesapta dummy Identity hash yapılır; sabit zaman garantisi değildir. Kaynak IP başına 30 login/dakika, kuyruk 0; aynı süreçte en fazla dört pahalı login. X-Forwarded-For güvenilir kabul edilmez. Süreç içi limiter çok instance için küresel limit sağlamaz.

## Oturum tutarlılığı ve yetki sınırı

Idle 30 dakika, mutlak süre sekiz saat, çoklu cihaz serbest, login başına ayrı session. Her oturum işlemi transaction içinde önce AspNetUsers satırını FOR UPDATE ile kilitler. Logout-all commit'inden önce sıralanan login iptal edilir; kilidi commit'ten sonra alan login yeni oturum açabilir. Yenileme koşullu concurrency stamp güncellemesidir; iptali geri alamaz. Pasifleştirme/stamp yenileme/tüm session iptali aynı transaction'dır; hata tamamını geri alır.

ValidateAsync(..., userActivity:true) gerçek kullanıcı etkinliği için idle süresini mutlak sınıra kadar ilerletir. Mevcut auth/health/polling uçları bu bayrağı kullanmaz. Henüz iş endpoint'i yoktur; HTTP heartbeat ucu eklenmedi. İleride onaylı iş kullanım senaryosu bu sözleşmeyi çağırmalıdır.

Default ve fallback policy iş erişimini reddeder; A2 session/logout-all açık SessionOnly policy kullanır. Health, antiforgery, login ve idempotent logout anonim istisnalardır. Authenticated hesap tanımsız iş yolunda da 403 alır. Hesap sınıfı, terminal veya sağlayıcı bağı yetki üretmez. B1/B2 uygulanmadı. A2 sıralaması gelecekteki iş yazmasının commit anı yetki garantisi değildir.

## Anahtarlar ve üretim ön koşulları

Development framework'ün kalıcı kullanıcı deposunu kullanır. Testing yalnız otomatik in-memory host için ephemeral provider kullanır. Gerçek Kestrel/Chromium testi Development ve güvenilir localhost sertifikası kullanır; TLS bypass yoktur.

Diğer ortamlarda Authentication:KeyRingPath tam/mevcut dizini, KeyEncryptionCertificatePath tam PFX yolunu ve KeyRingAccessRestricted=true operatör teyidini gerektirir. PFX geçerli private key taşımalı; gerekiyorsa KeyEncryptionCertificatePassword dış yapılandırmadan sağlanmalıdır. Sırlar Git'e yazılmaz. Framework ProtectKeysWithCertificate anahtarları dosyada şifreler. Ortam adı application discriminator'a dahildir. Startup Protect çağrısı eksik/bozuk/erişilemeyen anahtar koşulunda uygulamayı durdurur.

AccessRestricted bir operatör teyididir, ACL ölçümü değildir. Gerçek servis kimliğiyle dizin/private-key erişimi ve en az ayrıcalık doğrulanmadan verilmemelidir. Production OS, dizin, TLS/proxy veya dağıtım prosedürü seçilmedi. Ortamlar ayrı fiziksel ring kullanmalıdır. Aynı ortamın çok instance'ı ring, discriminator ve çözme sertifikasını paylaşmalıdır. Ring ve private-key yedekleri erişimi kısıtlı tutulmalı, geri yükleme test edilmelidir. Kayıp cookie'leri çözülemez yapar; çalınma bilet taklidine yol açabilir. Sertifika rotasyonu/eski ring kurtarma operasyon planı hâlâ gereklidir; yalnız yeni sertifika koymak eski ring'i çözmez. Otomatik anahtar/session geçmişi temizleme yoktur.

Gerçek testler ve kalan riskler [AUTH_SESSION_A2.md](AUTH_SESSION_A2.md) içindedir. İlk admin/aktivasyon, MFA/kurtarma, terminal yetkileri ve React giriş akışı sonraki açık kapsamdır.

## Resmi teknik kaynaklar

16 Kasım 2026'da .NET 10 davranışları kontrol edildi:

- [Cookie ve ValidatePrincipal](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0)
- [Antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
- [Rate limiting](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0)
- [Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0)
- [10.0.15 sertifika koruma kaynağı](https://github.com/dotnet/aspnetcore/blob/v10.0.15/src/DataProtection/DataProtection/src/DataProtectionBuilderExtensions.cs)
