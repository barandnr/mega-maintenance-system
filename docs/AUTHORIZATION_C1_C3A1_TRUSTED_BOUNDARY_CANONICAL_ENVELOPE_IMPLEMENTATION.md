# C1-C.3a.1 — Güvenilir A2 sınırı ve kanonik zarf temeli

Başlangıç commit’i `cce76b2902532498980a4c8b0a9fd5c6dfe8cd59`. Son uygulama commit’i `17994f4fca3417130eac3e24ad6bf9fad1c97fa3`. Doğrulama kaydını içeren son PR HEAD’i ve SHA’ya bağlı uzak kontroller taslak PR’da izlenir. Ana dalın başlangıç SonarCloud kapısı geçti. [Başlangıç main analizi](https://sonarcloud.io/dashboard?id=barandnr_mega-maintenance-system&branch=main) · [Görev PR’ı ve son HEAD](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a1-trusted-boundary-canonical-envelope)

Bu kayıt, [onaylı tasarımın](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md) §13’teki ilk uygulama dilimini belgeler. Bu dilim A, B ve D onaylarıyla sınırlıdır. Mevcut sürümler .NET SDK 10.0.404, EF Core 10.0.15, Npgsql 10.0.3 ve izole regresyonda PostgreSQL 18.7.

## Katmanlar ve aktör kaynağı

- API’de `SessionCookieEvents`, mevcut HTTPS `MegaSession` çerez doğrulaması ve başarılı `IAuthenticationSessions.ValidateAsync(..., false)` dönüşü üzerine request’e bağlı bir işaret oluşturur. Bu işaret iki nonempty GUID’i ve profil 1’i bağlar. `SessionRecordActorContext.GetCurrent` mevcut HTTPS, scheme, principal ve `SessionUser` kontrollerini paylaşır.
- Aktörün oluşturucusu API’ye ait özel issuer tokenını ister. HTTPS, scheme, `HttpContext`, feature collection, request items, account ve session tekrar eşleştirilir. Başarılı tekrar doğrulama aynı slotu korur. Etkin kanıt silinirse aynı request’te yeni slot açılmaz. Geciken doğrulama callback’lerinin yayınlama ve geçersizleştirme adımları request bazında serileştirilir. Body, route, query, header, RoleCode ve AccountKind aktör kaynağı olamaz.
- Application katmanındaki internal descriptor’lar ve codec’ler ASP.NET, PostgreSQL ve DI’dan bağımsızdır. Descriptor, `StaticAuthorityPolicy.Version=1` ve C2b kod eşlemesini taşır. 1 müşteri current, 2 müşteri historical, 3 personel current, 4 personel historical. Kod 1 ve 3 projection/mode 1’i, kod 2 ve 4 projection/mode 2’yi kullanır. Read kind 2 List, 3 Count. Sonuç iş yetkisi oluşturmaz.
- Scope terminali zorunludur. Müşteri locator’ında organization ve association birlikte ve nonempty olmalıdır. Personel locator’ında ikisi de absent kalır. Bu biçimsel ayrım gerçek account türü, ilişki veya izin kanıtı değildir. C1-C.1b ve C2b’nin sentetik signer’ları kendi test sınırlarında kalır. [Mevcut A2](AUTH_SESSION_A2.md) · [C1-C.1b sınırı](AUTHORIZATION_C1_C1B_SPIKE.md) · [C2b sınırı](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_IMPLEMENTATION.md)

## Envelope v1

| Ofset | Alan ve genişlik |
| --- | --- |
| 0–7, 8–9 | `MEGAA2P\0` ve sürüm u16 |
| 10–25, 26–41, 42–57, 58–73 | Key ID, audience, database epoch ve executor UUID’leri |
| 74–77, 78–85, 86–93 | Backend PID u32, xid8 u64, pozitif nonce i64 |
| 94–109, 110–125, 126–127 | AccountId, SessionId ve A2 profili u16 |
| 128–129, 130–133, 134–135, 136, 137 | Operation u16, policy u32, projection u16, access mode u8 ve read kind u8 |
| 138–153, 154, 155–170, 171–186 | Terminal, presence u8, organization ve association UUID’leri |
| 187–218 | Kanonik payload’ın 32 baytlık SHA-256 digest’i |
| 219–226, 227–234 | Signed Unix epoch mikrosaniyeleri olarak issued ve expiry |
| 235–266 | 32 baytlık opaque authentication tag alanı |

Network byte order ve RFC 9562 UUID sırası kullanılır. Clear presence bitine sıfır UUID slotu eşlik eder. Zarf 267 bayttır ve ilk 235 bayt gövdedir. Mikrosaniye altı hassasiyet, temsil aralığı dışı zaman ve issued + 5.000.000 dışındaki expiry reddedilir. `DecodeBound`, yapısal olarak geçerli gövdeyi bağımsız beklenen alanlara byte-for-byte bağlar. Bu bağ yanlış PID, xid, nonce, audience, epoch, digest veya bilinen UUID’nin mixed-endian temsilini ayırt eder. Bağlamsız decoder, sözdizimsel olarak geçerli farklı bir UUID veya pozitif nonce’un hangi işlemden geldiğini belirleyemez.

Decoder yalnız yapısal alanlar ve opaque tag döndürür. API’nin issuance çıktısı 235 baytlık imzasız gövde ile payload’dan oluşur. Gelecekteki doğrulayıcının kriptografik sonucunu taşıyacak tip bu yapısal tiplerden ayrı olmalıdır. HMAC-SHA-256 hedefi için signer, secret, verifier veya comparator eklenmedi.

## Typed payload v1

En fazla 2.048 bayt. Sıra `version u16`, `presence u16`, isteğe bağlı AssetId, TerminalId, LocationId, PositionId, Search ve AsOfUtc, ardından `Sort u8`, `PageSize u16` ve `DistinctField u8`. Bit 0–5 bu sırayla isteğe bağlı alanları taşır. Cursor biti 6 ile 7–15 reserve bitleri bu dilimde reddedilir. Search, u16 prefiksli en çok 256 bayt, strict UTF-8 ve NFC’dir. NUL ve bozuk Unicode reddedilir. Typed null, clear bit ile absent olarak kodlanır. Present-empty search, set bit ile sıfır içerik uzunluğu taşır. Açık null veya alan adı için wire tokenı yoktur.

List mevcut typed Sort ve 1–100 PageSize değerlerini taşır. Count’un kullanmadığı Sort ve PageSize mevcut sabit varsayılanlara, `DisplayNameAscending=3` ve `100` değerlerine kanonikleştirilir. Her iki tür de kullanmadığı DistinctField slotunda `AssetDisplayName=1` taşır. Decoder etkin olmayan bir slotta alternatif wire değeri reddeder. Enum dışı ve sınır dışı girişler encoder’da da reddedilir. Historical AsOf ister, current AsOf kabul etmez. Presence ile verilen terminal, scope terminaliyle aynı olmalıdır.

## Tek kullanımlık state

`InventoryProofIssuance` yalnız aynı HTTP kapsamından okunan aktör kanıtıyla açılır. Request referansı girişimde sabitlenir. Her actor slotu atomik olarak bir kez alınır. Encode girişimi ilk çağrıda terminal duruma geçer. Yanlış eşleştirme, biçim hatası, yarışın ikinci çağrısı, iptal ve süre aşımı ikinci bir çıktı üretmez. Başlangıç ve güncel request iptal belirteçleri ile ayrı çağrı belirteci kontrol edilir. En çok beş saniyelik monotonic bütçe, kodlama öncesinde ve sonrasında değerlendirilir. Daha kısa iç bütçe modelde kullanılabilir. Bu ölçüm PostgreSQL nonce tüketimi, replay direnci veya COMMIT teyidini temsil etmez.

## Sentetik golden vektörler

| Payload | Sabit hex | SHA-256 |
| --- | --- | --- |
| List | `0001001100112233445566778899AABBCCDDEEFF0002C3A903006401` | `34861E54818562B6A668FA0EF179A5E6645C175E2626A67821D122D0442F69A6` |
| Historical Count | `0001002E0123456789ABCDEF0123456789ABCDEF102132435465768798A9BACBDCEDFE0FFEDCBA9876543210FEDCBA987654321000062A99BA0E424003006401` | `AD32CDA3BB317B24BF9F57BF3DD992845D517AC12A23690DE64EEF06689C3984` |

235 baytlık `GoldenBodyHex`, `2026-02-03T04:05:06.123456Z` UTC zamanı ve List digest’i dahil sabit, bağımsız hex olarak testte tutulur. 267 baytlık wire vektörü gövdeye sentetik opaque `E0…FF` tag’i ekler. Negatif vektörler bozuk sürüm ve uzunluğu kapsar. Payload vektörleri bağımsız binary primitiflerle hesaplandı. Testler beklenen hex’i encoder çağrısından türetmez. Kültür ve saat dilimi değişkenleri baytları değiştirmedi. [Zarf vektörleri](../tests/MegaMaintenance.UnitTests/InventoryProofEnvelopeTests.cs) · [Payload vektörleri](../tests/MegaMaintenance.UnitTests/InventoryProofPayloadTests.cs)

## Doğrulama ve aktivasyon sınırı

- `dotnet test tests/MegaMaintenance.UnitTests -c Release` son uygulama ağacında `Failed: 0, Passed: 728, Skipped: 0` döndürdü. Negatif vakalar eksik/sahte A2 kanıtını, sıfır ID, yanlış profil ve metadata, yanlış scope ve zaman, bozuk wire, digest/nonce/backend/xid uyuşmazlığı, bozuk UTF-8, cursor ve yeniden issuance’ı kapsadı.
- Ayrı PostgreSQL 18.7 loopback kümesinde hedefli `dotnet test ... --filter ...` koşuları geçti. A2 HTTPS/çerez/oturum ve production default-deny grubunda `Passed: 4`, C1-A, B2.7, C2a ve C2b grubunda `Passed: 14`, her iki koşuda `Failed: 0, Skipped: 0`.
- `dotnet format MegaMaintenance.sln --verify-no-changes --no-restore` ve `git diff --check` çıkış kodu `0`.

Tam `scripts/Test-Backend.ps1`, Frontend CI ve SonarCloud PR Quality Gate kayıtları son HEAD ile PR’da eşleştirilir. [Backend ve Frontend CI](https://github.com/barandnr/mega-maintenance-system/actions?query=branch%3Afeature%2Fc1-c3a1-trusted-boundary-canonical-envelope) · [PR ve SonarCloud kontrolü](https://github.com/barandnr/mega-maintenance-system/pulls?q=is%3Apr+head%3Afeature%2Fc1-c3a1-trusted-boundary-canonical-envelope)

Production kompozisyon testi 16 statik işlemi, boş runtime kataloğunu, kapalı proof DI’ını ve mevcut route listesini kapsar. Production BusinessAccess kapalı. C1-C.3a.2 öncesinde C ve E kararları için ayrıca açık onay gerekir. İzole verifier, geçici key ve paketlenmiş karşılaştırıcı, exact rol/katalog manifesti, cross-language eşitlik, replay/savepoint ve fencing kanıtı bekliyor. C1-C.3a.3 gerçek HTTPS provenance ve kesin COMMIT kapısını ayrıca doğrular. C3b gerçek iş ilişkisi ve source-chain kanıtına, C3c aynı transaction içinde A2, C2a, B.2/B.3 ve C2b audit/receipt bileşimine bağlıdır. Production aktivasyonu için F ayrı onaydır.
