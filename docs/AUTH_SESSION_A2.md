# A2 — Güvenli giriş ve oturum yönetimi

16 Kasım 2026 PR #14 göreviyle onaylanan dar kapsamın uygulama kaydıdır.
[Mimari](AUTHENTICATION_ARCHITECTURE.md) API/CSRF ve anahtar koşullarını açıklar.
Bu kayıt production hazırlığının tamamlandığını göstermez.

## Uygulama ve migration

Application IAuthenticationSessions, güvenli sonuçlar ve oturum politikasını;
Infrastructure Identity UserManager hash/lockout, PostgreSQL oturum deposunu;
API cookie/antiforgery/rate limiting/HTTPS ve authorization zincirini içerir.
TimeProvider süreleri test edilebilir tutar. Yeni paket eklenmedi. SDK 10.0.404,
runtime/ASP.NET Core/EF Core 10.0.15, Npgsql/provider 10.0.3, PostgreSQL 18.7 ve
Playwright 1.65.0 ile doğrulandı. Lock dosyaları korunur; ücretli servis yoktur.

20261116074553_AddUserSessions yalnız onaylı tabloyu ekler: Guid Id, AspNetUsers
FK, UTC oluşturma/etkinlik/idle/mutlak/iptal zamanları, issue stamp, sınırlı iptal
nedeni ve concurrency stamp. UserId/RevokedAtUtc ve mutlak süre indeksleri;
zaman sırası/en fazla sekiz saat/iptal alanı eşleşme kısıtları vardır. FK silme
davranışı Restrict. Identity SchemaVersion2 korunur. Ham parola/cookie/bilet DB'de
saklanmaz. Otomatik migration ve session geçmişi temizliği yoktur. Down yalnız
SQL olarak üretilir; veritabanında geri alma/silme yapılmaz.

Idle 30 dakika, mutlak sekiz saat, çoklu cihaz serbest. Her işlem önce hesap
satırını kilitler. Logout-all öncesi sıralanan login iptal, sonrası yeni login
geçerlidir. Koşullu concurrency güncellemesi iptali geri alamaz. Pasifleştirme,
stamp yenileme ve tüm oturum iptali tek transaction'dır; hata tamamını geri alır.
Health ve session polling idle uzatmaz. Gerçek kullanıcı etkinliği için iç
ValidateAsync(..., userActivity:true) sözleşmesi vardır; henüz iş endpoint'i veya
HTTP heartbeat eklenmedi. Gelecekte onaylı iş kullanım senaryosu buna bağlanmalıdır.

## Otomatik testler

| Alan | Test dosyaları |
| --- | --- |
| Başarılı/yanlış/bilinmeyen/pasif/kilitli/MFA login ve normalizasyon | AuthenticationSessionTests, AuthenticationApiTests |
| Cookie bayrakları, minimum özet, fixation/claim bozma/replay | AuthenticationApiTests; Chromium session.spec.ts |
| Eksik/bozuk/yabancı CSRF, token rotasyonu, idempotent logout, logout-all | AuthenticationApiTests; Chromium session.spec.ts |
| Eksik/mismatched oturum, güncel stamp/aktiflik/MFA, DB fail-closed | AuthenticationSessionTests, AuthenticationApiTests |
| Tam idle/mutlak sınır, sınırlı yenileme ve health/polling | AuthenticationSessionTests, AuthenticationBoundaryTests, SessionPolicyTests |
| Beş eşzamanlı yanlış parola, 15 dakika ve ikinci lockout, A1 flag | AuthenticationSessionTests |
| IP 30/dakika, forwarded header, kuyruksuz dört login, chunked/boyut | AuthenticationApiTests, AuthenticationBoundaryTests |
| Login/pasifleştirme, logout/yenileme ve logout-all/login iki sıra; stamp/MFA yarışı | SessionRaceTests: sekiz deterministik bariyer testi |
| Pasifleştirme rollback, tekrar aktivasyonda eski oturum reddi, DB kısıtları | AuthenticationSessionTests |
| Response/log sır minimizasyonu ve altyapı hatasının gizlenmesi | AuthenticationBoundaryTests |
| Eksik/yanlış production ring/ACL teyidi/sertifika; restart ve ortam ayrımı | DataProtectionTests |
| A1 varsayılanları/hesap türü/kapalı roller, health, katmanlar | IdentityStorageTests, HealthEndpointTests, ArchitectureTests ve mevcut regresyonlar |

## Yerel doğrulama kanıtı

Yalnız loopback PostgreSQL 18.7 kümesinde ayrı mega_session_a2_tests kullanıldı.
Fixture açık MEGA_TEST_POSTGRES_CONNECTION, loopback host, `_tests` son eki,
uygulama bağlantısından ayrım ve ana sürüm 18 doğrulaması sonrası MigrateAsync
çağırır. Sentetik hesaplar kullanıldı; gerçek hesap/production migration/veri
silme/şirket sunucusuna dağıtım yoktur.

Son tam backend komutu ve gerçek terminal özeti:

```text
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:    15, Skipped:     0, Total:    15
Passed!  - Failed:     0, Passed:    90, Skipped:     0, Total:    90
Domain 100,00% (1/1)
Application 100,00% (11/11)
Infrastructure 99,35% (1381/1390)
Api 100,00% (194/194)
Backend 99,44% (1587/1596), minimum 81%
Coverage gate passed.
```

TRX/Cobertura: artifacts/test-runs/f860a903-bea9-4124-9339-79bf3a53bf86.
Tam çıktı: artifacts/a2-backend-reviewed.log. Yerel ignored kanıtlar
Git'e eklenmez. CI sonuçları PR açıklamasında gerçek run bağlantısıyla ayrıca
kaydedilir; yerel sonuç CI kanıtının yerine geçmez.

```text
npm.cmd run typecheck
> tsc --noEmit
npm.cmd run lint
> eslint . --max-warnings 0
npm.cmd run build
✓ built in 744ms
npm.cmd run test:coverage
Test Files  2 passed (2)
Tests  32 passed (32)
Lines : 97.7% (85/87)
npm.cmd run test:e2e
14 passed (21.4s)
```

HttpsBrowserTests tam backend testine dahildir: gerçek Kestrel localhost HTTPS
ve varsayılan .NET sertifika doğrulaması sonrası Playwright CLI çalışır:

```text
node node_modules/@playwright/test/cli.js test --config=playwright.auth.config.ts
ok 1 [auth-desktop-chromium] ... trusted HTTPS login, CSRF, session cookie, logout and replay
ok 2 [auth-mobile-chromium] ... trusted HTTPS login, CSRF, session cookie, logout and replay
2 passed
```

Bu özet tarayıcı test adlarını kısaltır. Tam çıktı artifacts/auth-browser-results
altındadır. Tarayıcı aynı origin sayfasından gerçek API'ye fetch yapar; mock
backend ve TLS bypass yoktur. Login UI oluşturulmadı. Sırlar trace/storage-state
artifact'ine girmesin diye auth testinde trace kapalıdır. HTML raporu
artifacts/auth-browser-report altındadır. Backend CI Node/Chromium ve güvenilir
development sertifikasını hazırlar; HTTPS testi zorunludur.

İlk denemelerde düzeltilen hatalar: limiter için yanlış API çağrısı, migration
stil analizleri, anonim hata fixture'ının default retle karşılaşması, test host
DB ayarının erken okunması ve restart sonrası ring çözme hatası. Son tam testte
başarısız/atlanan test yoktur. Coverage daraltılmadı; migration/snapshot dahildir.
Coverage kapısındaki beklenen olumsuz fixture çıkışları ürün testi hatası değildir.

İlk GitHub Backend CI çalışması (43828829931) testlere başlamadan Ubuntu sertifika
güven adımında exit 4 aldı: SSL_CERT_DIR trust komutundan sonra tanımlanıyordu.
Workflow değişkeni komuttan önce export edecek şekilde düzeltildi. Bu ilk run'da
backend testleri çalışmadı; son CI sonuçları PR açıklamasında ayrıca izlenir.

## Riskler ve uygulanmayan alanlar

- Şirketin OS/ağ/TLS/proxy yapısı, DB TLS/ayrıcalıkları ve dağıtımı doğrulanmadı.
- Ring/private-key ACL'si gerçek servis kimliğiyle ölçülmeli. AccessRestricted
  operatör teyididir, ACL kanıtı değildir. Yedek/geri yükleme, sertifika rotasyonu
  ve çok instance ortak ring işletimi ayrıca doğrulanmalı. Test PFX/ring dosyaları
  ignored artifacts altındadır; production örnek sır veya dizin eklenmedi.
- Limiter süreç içidir; çok instance/ortak NAT kapasitesi production kararı ve
  yük testi gerektirir. Dummy hash sabit zaman veya dağıtık DoS garantisi değildir.
- Auth/EF/provider exception logları sır sızmasını önlemek için kapalıdır.
  Üretim denetim/güvenli olay ve ölçüm tasarımı henüz tamamlanmadı.
- Session geçmişi saklama süresi onaylanmadı; birikim izlenmeli. Foreground
  etkinliği ileride onaylı iş endpoint'inden yenileme sözleşmesine bağlanmalıdır.
- İlk admin ve aktivasyon prosedürü bilinmiyor; API/seed yoktur. MFA doğrulama ve
  kurtarma A3, terminal yetkileri B1/B2, React login D1 kapsamındadır.
- Gelecekteki iş yazması/izin kaldırma commit semantiği seçilmedi. A2 oturum
  kontrolü müşteri/terminal izolasyonunun uygulanması yerine geçmez.

Sonraki öneri Draft PR güvenlik incelemesi ve gerçek CI kanıtlarının değerlendirilmesi.
Merge ve sonraki geliştirme kapsamı ayrıca kullanıcı onayı gerektirir.
