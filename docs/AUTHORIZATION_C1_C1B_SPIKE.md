# C1-C.1b — Güvenilir signer ve commit sonrası HTTP cevabı deneyi

**Sonuç: CONDITIONAL.** Gerçek PostgreSQL 18.7 ve loopback ASP.NET Core Kestrel üzerinde, oluşmuş audit ve korunan SQL satırı aynı transaction’da tutuldu. Test sunucusu başarılı commit’ten önce HTTP header veya protected payload göndermedi. Production kabulü için gerçek A2 actor adapter’ı, ayrıcalığı dar UOW, gerçek şema kilitleri, signer/anahtar işletimi ve challenge yaşam döngüsü ayrıca onay ve kanıt gerektirir.

PR #28 ve #29 başlangıçta açık ve draft idi. Yeni dal, güncel yerel ve uzak main `dd1bd0d55657463ea0aa03c5084467ed04e5d87b` üzerinden açıldı. SQL fixture, C1-C.1a’nın sabit `388d1be490629d6e76730dc18c540698c7291ec2` commit’inden çalışma anında okunur. Ürün migration’ı, tablo/rol/ACL değişikliği, DI veya production endpoint kaydı yok. [C1-C.0 tasarımı](https://github.com/barandnr/mega-maintenance-system/pull/28), [C1-C.1a raporu](https://github.com/barandnr/mega-maintenance-system/pull/29).

## Tekrarlama ve izolasyon

PostgreSQL 18.7, .NET SDK 10.0.404, ASP.NET Core 10.0.15, Npgsql 10.0.3 ve C1-C.1a fixture’ındaki `pgcrypto` kullanıldı. Windows runner yeni loopback PostgreSQL kümesi başlatır, rastgele SCRAM test kimlikleri kullanır, isolated DB marker’ını doğrular ve sunucuyu sonunda durdurur. Test uygulaması loopback üzerinden rastgele portta dinler. Gerçek HTTP bağlantısı vardır. TLS, gerçek cookie girişi, gerçek A2 ve production network/host sınırı bu fixture’da yoktur. Sentetik DB ve loglar ignored `artifacts/` altında saklanır.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/TrustedCommitSpike/Run-Spike.ps1
dotnet format tests/TrustedCommitSpike/TrustedCommitSpike.csproj --verify-no-changes --no-restore
git diff --check
git diff --cached --check
```

Runner `initdb`, `pg_ctl`, `createdb` ve `psql` kullanır. Fixture commit’i yerelde yoksa PR #29’un uzak dalını fetch eder ve yine sabit SHA’dan okur. C# suite, DB adı, loopback, major sürüm, test principal’ı ve marker eşleşmeden SQL fixture’ı uygulamaz. [Runner](../tests/TrustedCommitSpike/Run-Spike.ps1), [kabul senaryoları](../tests/TrustedCommitSpike/Program.cs), [signer ve sunucu akışı](../tests/TrustedCommitSpike/TrustedRead.cs).

## Güven sınırı ve yürütme

1. `IServerActorSource.GetAsync` account, session ve exact association’dan oluşan sunucu bağlamını verir. Sentetik adapter’ı yalnız test driver’ı ayarlar. Request body, header, query, cookie veya caller SQL GUC değeri actor kaynağına bağlanmaz. Gelecekte gerçek A2 adapter’ı bu interface’i doğrulanmış sunucu principal’ı, A2 işareti, account/session bağı ve güvenilir scope çözümünden beslemeli.
2. `TrustedReader` pooled connection üzerinde kendi READ COMMITTED transaction’ını açar. `spike_access.open_read()` gerçek PostgreSQL backend ve transaction’a bağlı challenge üretir. `ServerSigner` yalnız bellekte HMAC üretir. Account, session, exact association, sabit operation, projection, kısa expiry, sürüm/audience ve challenge imzaya bağlanır. PG aynı connection ve transaction’da HMAC, challenge, account/session, kapsam ve sentetik proof satırlarını denetler.
3. Dar `SECURITY DEFINER` çağrısında audit append, protected read ile aynı transaction’da yapılır. Sunucuda en fazla 4 satır, alan başına 128 UTF-8 byte ve seri sonuçta 1024 byte kabul edilir. DB’ye giden wrapper en fazla 5 sonucunu kontrol eder ve uzun alanı NULL ile işaretler. Fixture exact-asset sorgusu en çok bir asset üretir. Deneyde alan sınırı çalıştırıldı, genel B.3 collection maliyeti ve satır üst sınırı canlı veriyle ölçülmedi.
4. Buffer hazır olduğunda HTTP response body veya header yazımı başlamaz. Transaction commit edilir, ardından son cancellation kontrolü geçilirse payload yazılır. İstek iptali ve 5 saniyelik deadline DB okuması ve commit’e aktarılır. Hata response başlamadan oluşursa sabit gövde, uygun status ve `Cache-Control: no-store` kullanılır. Başlamış response hata durumunda abort edilir. Daha önce yazılmış bir HTTP cevabının geri alınması veya status’ünün değiştirilmesi mümkün değildir. [ASP.NET Core RequestAborted](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/use-http-context?view=aspnetcore-10.0), [başlamış cevapta hata işleme](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/error-handling?view=aspnetcore-10.0).

Ham runtime SQL kimliği yalnız dar fixture imzalarını çağırabilir. Anahtarı okuyamaz veya signer isteyemez. Ertelenmiş FK kontrolünde buffer dolduktan sonra commit reddedildi. Bu gözlem, geçerli kanıta sahip trusted SQL istemcisinin SQL satırını commit öncesinde alabileceğini gösterir. **HTTP commit kapısı, SQL protokolünün değil, güvenilir uygulama işleminin garantisidir.** HTTP’ye, dış istemciye veya proxy’ye imzalı kanıt verilmemesi gerekir. Olağan ters bağlantılar, pool reuse ve stale proof reddi bu hosting koşulunun yerine geçmez.

## Negatif testler ve sınırlar

| Kontrol | Ölçülen sonuç |
| --- | --- |
| HTTP bağlamı | Body/header/query ve sentetik actor cookie’si gönderildi. Sunucu X’in bağlamını ve sabit operation’ını korudu. Signer route’u bulunmadı. Sunucu actor yokken 401. |
| Account/session ve iş kanıtı | Trusted test adapter’ına yanlış account/session, yanlış veya boş association verildiğinde 404. Disabled association, invalid proof ve ayrı proof satırı olmayan sentetik association da 404. |
| İmza ve replay | İmzasız, süresi dolmuş ve değiştirilmiş account, scope, operation, projection reddedildi. Testin kendi eski kanıtı farklı fiziksel bağlantıda ve aynı backend PID’si yeniden lease edildiğinde `42501` döndü. Ham SQL rolü anahtar okuyamadı ve caller GUC imza yerine geçmedi. |
| Commit öncesi/sonrası | Buffer hazırlanmış ve pre-commit bariyer tutulmuşken HTTP headers task tamamlanmadı, başka DB bağlantısı audit’i görmedi. Commit sonrası gözlemci audit’i gördü ve client yalnız izinli projection aldı. |
| Audit hatası ve DB state | Anında `23514` buffer oluşmadan 503. Ertelenmiş FK `23503` bir satır buffer’a alındıktan sonra commit’te 503. Her iki durumda challenge ve audit satır sayısı değişmedi. |
| Deadline ve bağlantı kesilmesi | 5 saniyelik server deadline ve pre-commit istemci disconnect, buffer’ı yayımlamadan işlemi kapattı. Ayrı DB bağlantısı audit FK kilidini tutarken `pg_blocking_pids` commit beklemesini doğruladı. İstemci disconnect sonrası audit kalmadı. Bu deterministik koşu, commit sonucu belirsiz tüm ağ arızalarını kapsamaz. |
| HTTP hata sınıflandırması | Başarıyla commit edilmiş okumanın header öncesi yapay yanıt hatası sabit 503 oldu. Başlamış response’ta durum kodu yeniden yazılmadı, bağlantı abort edildi. İki durumda commit edilmiş audit kaldı. |
| Sınır ve loglar | 129 byte sentetik alanla protected response oluşturulmadı. Gözlenen HTTP body/header ve ASP.NET/PostgreSQL loglarında signer anahtarı ve imzaların hex/Base64 biçimleri yoktu. Loglarda protected display içeriği ve ASP.NET hata ayrıntısı yoktu. Admin/runtime parolaları bu karşılaştırmanın kapsamına girmedi. |
| Savepoint | Bağımsız, erişimle ilgisiz bir DB marker’ı savepoint rollback’inde önceki değerine döndü. Transactional challenge tüketimi aynı DB rollback semantiğine tabidir. Trusted HTTP akışı savepoint veya açık transaction yüzeyi sunmaz. Canlı kanıtla rollback sonrası başarılı yeniden kullanım deneyi çalıştırılmadı. [PostgreSQL 18 ROLLBACK TO SAVEPOINT](https://www.postgresql.org/docs/18/sql-rollback-to.html) |
| Challenge ömrü | Sekiz ayrı kısa test çağrısının tüketilmemiş challenge’ları TTL’den sonra da tabloda kaldı. Ayrı bir aktif transaction’da süresi dolmuş challenge, yeni ve henüz geçerli test proof’u ile reddedildi. TTL, ret sağlar. Temizleme, issuance quota ve yük kabulü ayrıca tasarlanmalı. |

Çalınmış canlı kanıtın elde edilmesi veya geçerli kanıtın dış SQL istemcisine verilmesi çalıştırılmadı. Deney, testin kendi stale kanıtının reddini ve güvenilir sunucunun commit’ten önce SQL buffer görebildiğini ölçtü. Rate-limit yük testi, canlı proxy/TLS ve prod logger yapılandırması, gerçek A2 adapter’ı ve gerçek şema lock/UOW kabul testleri çalıştırılmadı. Bu bağımsız spike, tam backend/frontend workflow’larına bağlanmadı.

## Test kanıtı

İlk build `CA1848` ile durdu. Test sunucusunun güvenli log çağrıları `LoggerMessage` ile düzeltildi ve taze sentetik veritabanlarında deney yeniden çalıştı.

```text
PostgreSQL: PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
  SQLSTATE 42501 on distinct connection and same pooled backend, new transaction.
  SQLSTATE 23514; buffered=0; HTTP 503; no protected reply.
  SQLSTATE 23503; buffered=1; HTTP 503; no protected reply.
  pg_blocking_pids observed deferred FK lock at commit; HTTP disconnect cancelled it.
  Eight bounded challenge calls persisted after expiry; fresh proof for expired challenge refused.
Spike total: 16 passed, 0 failed.
server stopped
```

Ham son çıktı `artifacts/c1-c1b-delivery.log` altında. Test adı, SQLSTATE ve sabit sınıflandırmalar kaydedilir. Key, tag veya sentetik müşteri alanı çıktıya eklenmez.

## Production’a geçiş koşulları

- Gerçek A2 actor adapter’ı, signer anahtarı/rotasyonu, güvenilir process ve DB kanalının işletim sahibi onaylanmalı. Geçerli imzalı kanıt ile doğrudan DB bağlantısı aynı güvenilmeyen tarafın eline geçebiliyorsa B1 commit öncesi yayını engelleyemez. Bu durumda B3’te ayrı authorization süreci ve DB login’i, ortak UOW’yu ve buffer’ı dış sürece kapatmak için somut ikinci adaydır.
- Gerçek C1-A ve B2.7/B2.6 nesneleri üzerinde lock ayrıcalığı, C1-C UOW, audit, commit sonucu belirsiz ağ hataları, çoklu instance ve production kabulü izole ayrı aşamada sınanmalı.
- Gerçek iş kaynağı, doğrulayıcı personel, saklama politikası, operator bootstrap ve activation onayı açıktır. ÇMU geçmişi yalnız olası başlangıç verisidir. ÇMU veya association oluşturma audit’inden pozitif `RelationshipVerificationEvidence` türetilmez. Production BusinessAccess kapalı kalır.
