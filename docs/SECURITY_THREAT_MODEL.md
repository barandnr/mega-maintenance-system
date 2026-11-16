# Güvenlik tehdit modeli

> PR #15 güncellemesi: B1.1'in uygulanmış savunmaları [B1.1 kaydında](AUTHORIZATION_B1_1.md) yer alır. Tek eksiksiz izin/kapsam/kaynak/geçerlilik yolu, sunucudan hesap sınıfı, açık handler veto'su, boş üretim kataloğu ve her kararda yeniden kanıt okuma test edildi. Gerçek kaynak sorguları, liste/toplam izolasyonu, kalıcı yetki iptali ve iş yazması yarışı henüz uygulanmadı. Aşağıdaki tarihsel tehditler bu ayrımla okunmalıdır; MFA geliştirmesi ertelendi.

16 Kasım 2026: A2 onaylandı; uygulanmış savunma/test kanıtları son bölümde
kaydedildi. İlk tablo 13 Kasım tehdit taslağıdır; A2 dışındaki iş yetkilendirme,
kurtarma ve yönetim testleri gelecekteki kapsamlardır. Örnek A/B verileri sentetiktir.

Güven sınırları: tarayıcı → HTTPS/proxy → API kimlik doğrulama → Application
yetki kararı → Infrastructure/PostgreSQL → müşteri/iç yanıt ve denetim deposu.
Tarayıcı, istek ID'leri, rol beyanları ve terminal ilişkileri güvenilir yetki
kaynağı değildir. DB/proxy yöneticisi ve ilk hesap operatörünün ayrıcalıkları
ayrıca sınırlandırılmalıdır; production ortamı henüz seçilmemiştir.

Kaynaklar: [gereksinimler](REQUIREMENTS.md), [müşteri modeli](AUTHORIZATION_MODEL.md),
[iç model](INTERNAL_AUTHORIZATION_MODEL.md), [paydaş modeli](STAKEHOLDER_MODEL.md),
[DD kayıtları](DOMAIN_DECISIONS.md). Kaynak ID'leri yeniden numaralandırılmaz.

| Tehdit / senaryo | Etkilenen veri veya işlem | Önerilen savunma | Katman | Gelecekteki otomatik test | Kaynak ID |
| --- | --- | --- | --- | --- | --- |
| A kullanıcısı B kaydını ister | B'nin özel müşteri/terminal verisi | İşlemle bağlı kapsamı ve kaynağın gerçek aidiyetini doğrula; ortak fiziksel görünümü ayrı değerlendir | Application + Infrastructure | Aynı firmadaki ikinci terminal ve başka firma için okuma/yazma reddi; DB değişmemeli. İzinli A olumlu kontrolü | F-002/003, AM-01/02, AT-02/03 |
| URL/gövde/query TerminalId ve alt kayıt ID'si değiştirilir | Detay, oluşturma veya üst-alt ilişkisi | Sunucuda gerçek ilişki; izinli üst kayıt altına yabancı alt kayıt bağlanamaz | API + Application + Infrastructure | ID'leri ayrı ve birlikte değiştir; toplu istekte bir yetkisiz hedef; hiçbir yetkisiz kayıt oluşmasın | AM-07, AK-06/12, IT-04 |
| Yönetici olmayan kişi role/izin alanı gönderir | Hesap, rol ve kapsam yönetimi | Ayrı yönetim izni, hedef hesap sınıfı ve yönetim sınırı; DTO allowlist | API + Application | Müşteri ve yetkisiz iç personel kendini yükseltmeyi dener; rol/kapsam değişmez | AM-03, AK-01/03, IK-04/07/12, AT-19 |
| Kaldırılmış izin eski cookie/önbellekten sürer | Yetkisiz okuma/yazma | Güncel etkili izin ve iptal kontrolü; yazma kesinleşmesiyle tutarlı kontrol | Application + Infrastructure | Aynı oturumdan kaldırma sonrası ret; kaldırma/yazma yarışını kontrollü bariyerlerle dene; kaynağı iptal edilen devir de sınansın | AK-05–07, IK-08/09, AT-07/08, IT-12/13 |
| Sağlayıcı bağı müşteri hakkına dönüşür | Hesap, portal ve tarihsel kayıt | İlişki ile hesap/izin ayrımı; SV kapsamı doğrulanmadan hak türetme | Application | Sadece sağlayıcı ilişkisi ekle; hesap/kurulum/izin oluşmasın; API ve tarihsel istek reddedilsin | PA-01/03/04/05, SV-01–03, ST-02/03/08 |
| İç not DTO, geçmiş, ek veya hataya karışır | MEGA iç notu ve gizli kanıt | Müşteri alanlarını sunucuda seç; iç personele ayrı not izni + kapsam | Application + API | Her müşteri rolünde yanıtın tüm gövdesinde sentetik iç not/alan yok; yetkisiz alan gönderimi etkisiz; yanlış kapsamlı iç personel de reddedilir | F-026/038, AM-06, IK-03, AT-09/19, IT-16 |
| Liste/arama/toplam başka firmayı ifşa eder | Kayıt varlığı, sayı, metadata | Filtreyi sayım/sıralama/sayfalama öncesi uygula; cache anahtarını kapsam ve görünürlükle ayır | Infrastructure + API | Karma A/B veri kümesinde liste, detay ve toplam yalnız izinli kayıtları içerir; varsa export/ek/cache yolları da sınanır | N-001, AK-12/IK-12, AT-10, IT-17 |
| CSRF ile logout veya yetki değişikliği | Oturum, hesap ve iş değişiklikleri | Antiforgery çift doğrulaması; SameSite ek savunma; güvenli metotlarda yan etki yok | API | Eksik/yanlış/başka oturum token'ıyla login/logout/yazma reddi; geçerli token olumlu testi; yabancı origin isteği | N-002/003, AK-09, Q-14 |
| XSS ve çalınan oturum | Kullanıcının kapsamındaki tüm işlemler | HttpOnly/Secure cookie, güvenli render/CSP; iptal, yeniden doğrulama ve sınırlı oturum süresi | React + API + işletim | Sentetik script metni çalışmadan görünür; cookie bayrakları HTTPS tarayıcıda doğrulanır; iptal edilen cookie tekrar oynatılınca ret | N-002/003, AK-09, IK-09 |
| Brute-force / credential stuffing | Hesap girişleri, kullanılabilirlik | Hesap ve ağ boyutunda limit, lockout, genel hatalar; kilitleme DoS riskini dengele | API + kimlik adaptörü | Limit sınırı ve zaman penceresi; dağıtık deneme; var/yok hesap yanıtlarında ifşa olmaması; kilit kurtarma | N-002, AK-09, Q-14 |
| Rol X izni, rol Y kapsamıyla birleşir | Kapsam dışı işlem / iç not | Her onaylı izin yolunu kendi kapsamıyla değerlendir; belirsiz çatışmayı kapalı tut | Application | X:A atama + Y:B okuma ile B atama reddi; tek kaynak kaldırılınca gerçek etkili sonuç | AK-02/07, IK-05, IT-14/15 |
| İlk yönetici açık uçtan veya tekrar oluşturulur | Tüm hesap/yetki yönetimi | Kontrollü tek seferlik bootstrap, operatör yetkisi, tekrar çalıştırma koruması; varsayılan sır yok | İşletim + Infrastructure | Yetkisiz bootstrap ve eşzamanlı tekrar ret; sır log/çıktıda yok; ilk yönetici otomatik müşteri okuyamaz | IK-07, AK-01, N-003 |
| Loga parola/token/iç not yazılır | Kimlik sırları ve müşteri gizliliği | Yapılandırılmış minimum olaylar, hassas header/body hariç; log okuyucu yetkisi | API + Infrastructure | Hata, login, reset ve yetki değişimi loglarını sentetik işaretlerle tara; yetkisiz log okuma reddi | AK-08, IK-10, Q-17, DA-15 |
| Reset token yeniden kullanılır / hesap keşfi | Hesap ele geçirme | Amaca bağlı süreli token, başarılı kullanım sonrası geçersizlik, genel yanıt ve limit; güvenli teslim | Kimlik adaptörü + API | Kullanılmış/süresi dolmuş/başka hesaba ait token ret; sıfırlama sonrası eski oturum ret | AK-09, IK-09, N-002 |
| İlişki bitişi tüm geçmişi açar veya kaydırır | Eski firmanın özel kayıtları | Güncel ve ayrıca izinli kendi tarihsel yolunu ayır; kayıt dönemi/sahipliği onaylanmadan açma | Application + Infrastructure | Güncel ret, izinli kendi geçmişine olumlu kontrol, diğer firmanın geçmişine ret; sağlayıcıya hiç verilmemiş hak oluşmasın | DD-02/07, KD-02/03/09, SV-02 |

Öncelik önerisi: hesap ele geçirme, çapraz müşteri erişimi, iç not sızıntısı ve
yetki yükseltme uygulama öncesi engelleyici kabul testleri olsun. Olasılık veya
etki için ölçülmemiş sayısal puan verilmez. Çoklu instance cache/iptal tutarlılığı,
DB/anahtar yedeği, proxy yapılandırması ve kurtarma operatörü hâlâ risk alanlarıdır.
Detaylar [mimari](AUTHENTICATION_ARCHITECTURE.md) ve
[uygulama planı](AUTH_IMPLEMENTATION_PLAN.md) içinde; bu belge penetrasyon testi
veya üretim güvenlik kabul raporu değildir.

## A2 — uygulanmış savunmalar ve doğrulanmış testler

16 Kasım 2026 PR #14 göreviyle A2 açıkça onaylandı; bu bölüm yukarıdaki auth önerilerinin güncel durumudur. Çapraz terminal/iş verisi, devir, iç not, ilk admin ve reset/MFA kurtarma satırları hâlâ gelecekteki aşamalardır.

| Tehdit | Uygulanan A2 savunması | Gerçek otomatik kanıt |
| --- | --- | --- |
| CSRF/login CSRF | Framework cookie-token doğrulaması; login/logout sonrası bağlam yenileme | AuthenticationApiTests ve masaüstü/mobil Chromium |
| Çalıntı/fixation/eski cookie | Güvenli host-only cookie; yeni bilet; her istekte DB/stamp/aktiflik/MFA/süre kontrolü | AuthenticationApiTests, AuthenticationSessionTests, gerçek HTTPS browser replay |
| İptal/yenileme yarışı | Hesap satırı kilidi + transaction + koşullu concurrency güncellemesi | SessionRaceTests iki sıralı logout/yenileme ve logout-all/login |
| Pasif hesap/yarım iptal | Pasifleştirme/stamp/tüm session iptali atomik | Login/pasifleştirme yarışı, rollback ve sentetik yeniden aktivasyon testi |
| MFA bypass | TwoFactorEnabled login reddi; açık session'da güncel MFA denetimi | Login/MFA ve bekleyen validator/MFA yarış testleri |
| Brute-force | 5/15 dk Identity lockout, legacy flag, 30/IP/dk ve en fazla 4 pahalı login | Eşzamanlı sayaç ve ikinci lockout; IP/forwarded header/concurrency/boyut testleri |
| DB arızasında açık erişim | Genel 500/fail-closed; session cache yok | AuthenticationApiTests ve AuthenticationBoundaryTests |
| Anahtar kaybı/ortam karışması | Kalıcı şifreli ring yapılandırması, başlangıç kapısı, ortam discriminator | DataProtectionTests restart/ortam ve eksik ayar/sertifika retleri |
| Log/yanıt sızıntısı | Minimum DTO, no-store, auth/EF/provider hata loglarının kapatılması | AuthenticationBoundaryTests sentetik parola/stamp/session/DB detay taraması |

Kanıtların komut/sayı/coverage özeti ve kalan riskler [A2 kaydında](AUTH_SESSION_A2.md). Gerçek şirket ortamı, XSS/CSP denetimi, production ACL/yedek/rotasyon ve çok instance limiter doğrulanmadı. Session doğrulaması gelecekteki iş izinlerini kendiliğinden sağlamaz.
