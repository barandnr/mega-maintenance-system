# Güvenlik karar sicili

> Güncel ek: PR #15 göreviyle yalnız B1.1 karar motoru onaylandı ve uygulandı. [B1.1 kaydı](AUTHORIZATION_B1_1.md) teknik kapsamı ve kanıtları açıklar. P-xx/IP-xx/IR-xx taslakları, gerçek atama/devir/kaynak modeli ve aşağıdaki açık iş kararları bu onayla kesinleşmez. MFA geliştirmesi kullanıcının kararıyla ertelendi.

> 16 Kasım 2026 — A1 ve PR #14 görevindeki A2 onaylandı. A2'nin güncel kararı son bölümde, uygulama/test kanıtı [AUTH_SESSION_A2.md](AUTH_SESSION_A2.md) içindedir. Aşağıdaki 13 Kasım tablosu tarihsel karar hazırlığıdır; A2 dışındaki yönetim/yetki kararları açık kalır.

Tarihsel taslak: **Açık / Onay bekliyor**, 13 Kasım 2026. Satırlar mevcut açık kararları
yeniden numaralandırmaz veya kapatmaz. Öneri seçeneği kabul edilmiş politika değildir.
Bu belgenin veya PR'ın merge edilmesi aşağıdaki seçimleri onaylamaz.

Kaynaklar: [müşteri kararları](AUTHORIZATION_MODEL.md),
[iç personel kararları](INTERNAL_AUTHORIZATION_MODEL.md),
[paydaş kararları](STAKEHOLDER_MODEL.md), [gereksinimler](REQUIREMENTS.md),
[kabul geçmişi ve açık alt ayrıntılar](DOMAIN_DECISIONS.md).

Bilinenler: AM-01/02 tek terminal; AM-03 sınırlı devir; AM-06 müşteri iç not yasağı;
AM-07 varsayılan ret. İç model T8 müşteri hesabına iç rolü yasaklar.
DD-01–DD-07 kabul geçmişi korunur; SV-01–SV-03 sağlayıcı bağlamında yeniden
doğrulama bekler. P/IP matrisleri ve IR rol adayları onaylanmış değildir.

| Konu / mevcut ID | Mevcut bilinen karar | Açık bilgi | Önerilen seçenek | Alternatifler | Güvenlik etkisi | Onay / durum |
| --- | --- | --- | --- | --- | --- | --- |
| Kullanıcı oluşturma — AK-01, IK-04/06/07 | Müdürün çalışan izni yönetmesi hesap açma hakkı değildir | Kim, hangi sınıftaki hesapları açar/pasifleştirir? | Açık hedef kapsamlı yönetici; herkese açık kayıt olmaması | Onaylı davet veya mevcut dizin provizyonu | Kendini kaydetmeyle kuruluş/rol yükseltmesini engeller | Gerekli; Açık / Onay bekliyor |
| İlk yönetici — IK-07 | Otomatik sınırsız yönetici onaylanmadı | Bootstrap operatörü ve teslim süreci kimde? | Denetlenen tek seferlik kontrollü araç | Mevcut güvenli dizinden kontrollü atama | Açık bootstrap ve ortak parola riski | Gerekli; Açık / Onay bekliyor |
| Müdür atama — AK-01, IK-04 | Müdür başka rol veya terminal veremez | Müdürü kim atar/değiştirir; kaç müdür olabilir? | Açık yönetim sınırıyla atama | Ayrı onaylayanlı atama | Devir zincirinin kontrolsüz büyümesini önler | Gerekli; Açık / Onay bekliyor |
| MEGA kapsamı — IK-01/02/07 | Personel veya iş ataması sınırsız terminal erişimi değildir | Atayan, süre, yeni terminal ve iş devri etkisi? | Ayrı açık terminal kapsamı | Kararla sınırlı süreli iş kapsamı | İşlem ve kapsamın çapraz birleşmesini engeller | Gerekli; Açık / Onay bekliyor |
| Müşteri/personel hesabı — AK-02, IK-09 | Müşteri hesabı iç rol/IP izni alamaz | Aynı gerçek kişi için kimlik bağı nasıl kurulacak? | Ayrı müşteri ve iç hesap/oturum bağlamı | Ortak kişi kaydı altında ayrı güvenlik hesapları | İç yetkinin müşteri oturumuna taşınması önlenmeli | Gerekli; Açık / Onay bekliyor |
| Çoklu rol — AK-02/07, IK-05 | Rol adı yeterli değil; kontrolsüz birleşim yok | Çatışma, açık ret, kaynak kaldırma nasıl işler? | Bağımsız onaylı izin-kapsam yolları | İlk aşamada tek rol; onaylı görev ayrılığı | A iznini B kapsamına yayma riski | Gerekli; Açık / Onay bekliyor |
| Parola/oturum — AK-09, IK-09, Q-14 | Yöntem ve sayısal politika seçilmedi | Hosting, süre, reset kanalı, lockout, cihaz sayısı? | Identity/PostgreSQL + aynı origin cookie, sunucuda iptal | Ücretsiz doğrulanmış OIDC altyapısı; ayrı istemci gerekirse token | CSRF, hesap keşfi, eski cookie ve kurtarma riski | Gerekli; Açık / Onay bekliyor |
| MFA — AK-09, IK-09 | MFA zorunluluğu seçilmedi | Kimlere ve hangi işlemlerde; kayıp cihaz kurtarması? | İç/yönetici hesaplarda ücretsiz TOTP veya uygun passkey değerlendirmesi | Tüm hesaplar veya onaylı risk bazlı kapsam | MFA sıfırlama zayıfsa ikinci faktör aşılır | Gerekli; Açık / Onay bekliyor |
| Sağlayıcı portalı — PA-01/03, SV-01–03 | İlişki otomatik hesap/erişim değildir | Gerçek kullanım ve özel izin ihtiyacı var mı? | Doğrulama gelene kadar yeni sağlayıcı rolü açmama | Ayrı onaylı sınırlı portal; ayrıca kapsam PR'ı gerekir | DD-07 üzerinden izinsiz veri paylaşımı riski | Gerekli; Açık / Onay bekliyor |
| Yetki kaldırma — AK-05/06/07, IK-08/09, KD-09 | Kaldırılmış hak eski oturumdan sürmemeli | Devam eden yazma, cache, çok kaynak için kesin yöntem? | Yeni istekte güncel kontrol ve commit ile tutarlı iptal | Sunucu session deposu veya her istekte sürüm doğrulama; tek başına periyodik stamp yeterli sayılmaz | Eski claim, yarış ve yanlış başarı bildirimi riski | Gerekli; Açık / Onay bekliyor |
| İç not — AK-11, IK-03/06, PA-06 | Müşteriye kapalı; personele de ayrı izin/kapsam | Hangi iç hesaplar okuyup yazacak; yazar hakkı? | Ayrı onaylı okuma/yazma ataması | İhtiyaca göre dar iç gruplar | Genel kayıt izninden gizli veri sızmamalı | Gerekli; Açık / Onay bekliyor |
| Denetim — AK-08, IK-10, Q-17, DA-15 | Sır ve iç not metni loglanmaz; erişim ayrıdır | Kim inceler, süre/alan/bütünlük ve arıza kuralı? | Dar inceleme izni; minimum olay; denetlenemeyen genişletme tamamlanmasın | Onaylı bağımsız inceleme rolü | Logdan veri çalma ve denetim kaybı riski | Gerekli; Açık / Onay bekliyor |

Diğer bağımlılıklar kapanmaz: AK-03/04 güvenli devir kataloğu ve iş alanları;
AK-10 gelecekte firma üst yöneticisi; AK-12/IK-12 hata ve yetkisiz alan davranışı;
IK-06 izin/rol matrisi ve DD-06 doğrulama izni; IK-11 bildiren/oluşturan ayrımı;
PA-02/04/05/06/07 ilişki, tarihsel hak, kurulum, alan ve saha teyidi;
KD-02/03/08 tarihsel sahiplik ve ortak/özel görünüm. Bu PR bu konulara yeni politika
veya hesap ataması eklemez. Ayrıntılı teknik seçenekler
[kimlik mimarisinde](AUTHENTICATION_ARCHITECTURE.md), bağımlılıklar
[uygulama planında](AUTH_IMPLEMENTATION_PLAN.md) bulunur.

## Öncelikli sekiz karar sorusu

1. Identity + PostgreSQL + aynı HTTPS origin üzerinden cookie adayını kabul ediyor musunuz; hedef hosting tek origin sağlayabilir mi?
2. Hesapları, ilk yöneticiyi ve terminal müdürünü kim oluşturup onaylayacak?
3. MEGA personeline terminal kapsamını kim verecek; iş ataması ayrıca erişim sağlamalı mı?
4. Aynı kişinin müşteri/personel hesapları nasıl ayrılmalı; çoklu iç rol çatışmaları nasıl yönetilmeli?
5. Parola kurtarma kanalı, oturum süreleri, cihaz sayısı ve tüm cihazlardan çıkış politikası ne olmalı?
6. MFA hangi hesap/işlemler için zorunlu olmalı ve kayıp cihazı kim doğrulayarak kurtarmalı?
7. İzin kaldırma ile yarışan yazma nasıl sonuçlanmalı; iç not ve denetim erişimini kim onaylamalı?
8. Sağlayıcıların gerçekten portal erişimi gerekiyor mu; gerekiyorsa hangi açık iş amacı ve veri sınırıyla?

## 16 Kasım 2026 — A2 onay ve uygulama kaydı

PR #14 görevi Identity/PostgreSQL + aynı HTTPS origin cookie mimarisini, UserSessions şemasını, 30 dk idle/8 saat mutlak süreyi, çoklu cihazı, mevcut/tüm oturum iptalini, beş deneme/15 dk lockout ve 30 login/dakika/IP politikasını açıkça onayladı. A1 kapsamının ardından bu konular artık yalnız öneri değildir. Uygulama ve gerçek test kanıtı [AUTH_SESSION_A2.md](AUTH_SESSION_A2.md), ayrıntılı zincir [mimaride](AUTHENTICATION_ARCHITECTURE.md) bulunur.

AK-09/IK-09/Q-14 yalnız A2 alt kapsamı için karara bağlandı. İlk admin/aktivasyon, MFA yöntemi ve kurtarma, terminal/işlem izinleri, üretim OS/ağ/proxy/TLS ve anahtar işletimi hâlâ açıktır. MFA etkin hesaplara parola ile tam session verilmemesi uygulandı. Logout-all/login tutarlılığı hesap satırı kilidiyle test edildi: iptal commit'inden önce sıralanan login iptal, sonraki yeni login geçerlidir. Bu kural iş yazması/izin kaldırma yarışını kapatmaz. Session geçmişi saklama/temizleme süresi seçilmedi. Diğer AK/IK/PA/SV/KD kararları değişmez.

## 18 Kasım 2026 — B2.7/C1 tasarım kararları

Bu görev DA-01/DA-02'yi kesin temel kabul eder: bir terminal birden fazla müşteri kuruluşuyla ilişkili olabilir, ilişki kullanıcı hakkı değildir, ayrılık current erişimi kapatır ve eski private kayıt yeni firmaya taşınmaz. Provider/Supplier entity, rol, izin, portal ve ownership modeli bu görevde açıkça kapsam dışıdır. Önceki sağlayıcı soruları tarihsel kayıt olarak korunur; C1 için açık bir provider uygulama bağımlılığı oluşturmaz.

Yeni numaralı sicilin her kararına ait **Decision / Rationale / Security impact / Future impact**, [B2.7/C1 tasarımı bölüm 23'te](AUTHORIZATION_C1_DESIGN.md#23-explicit-decisions) tek yerde tutulur. DA-C1-01–10 kullanıcı talimatıyla kesin sınırlar; DA-C1-11–28 bu Draft'ın güvenli teknik seçimleridir. Tasarım onayı ve sonraki runtime/migration uygulama onayı ayrı kapılardır.

| Kararlar | Bu aşamadaki sonuç / önceki kayıtla ilişki |
| --- | --- |
| DA-C1-01–05 | Açık account-terminal scope, ownership'ten bağımsız current Installation, özgün historical bağlam; AK-06/07, IK-04/07, KD-02/03/08 ve PA-02/04 kapsamına teknik cevap |
| DA-C1-06–10 | Provider dışarıda, Customer internal ret, default deny, server kararı ve canlı revoke; AK-05, IK-08 ve SV sağlayıcı taslaklarının bu görev sınırı |
| DA-C1-11–14 | Tek kuruluş/current terminal, tek etkin rol, static policy ve kaynak bağlı sınırlı devir; AK-03/04, IK-06 için ilk C1 sözleşmesi |
| DA-C1-15–20 | Sınırlı historical physical snapshot, immutable private bağlam, tek motor, 404/403, query filtresi ve atomik revoke yarışı; PA/KD ve eski C2 uygulama bağımlılıkları |
| DA-C1-21–24 | Gerçek actor/legacy unknown, atomik audit, otomatik Admin override yok ve minimum projection; IK-10/11, AK-08 ve PA alan sınırları |
| DA-C1-25–28 | Bilinmeyen current scope ret, MFA/cache/provider genişletmesi yok, altı tablo/typed FK planı ve ayrı zaman kavramları |

Bu ek eski açık kararları topluca onaylanmış saymaz. İlk operator/admin hesabının teslimi, activation, gerçek servis/bakım doğrulama prosedürü, audit retention/işletimi, MFA ve production ortamı açık kalır. Verification türü ve revision yetkisi bilinmeden genel Verified iş akışı kapalıdır. Mevcut B1.1 Historical + SharedPhysical reddi bugün sürer; önerilen typed association/window yolu ancak ileride aynı motorun açık ve testli genişletmesiyle çalışabilir. IR-04/05 eski rol anlamları değiştirilmez; yeni IT/OT kodu tasarımda ayrı tanımlanır.

## 19 Kasım 2026 — B2.7 legacy correlation baseline kararı

### DA-B27-01 Legacy CorrelationId baseline

**Durum ve kapsam:** Kullanıcı tarafından 19 Kasım 2026'da PR #23 için onaylandı. Yalnız B2.7 kurulumundaki sabit legacy snapshot'ına uygulanır. Mevcut DA-C1-01–28 kararları korunur; bu kayıt yeni bir authorization izni veya runtime davranışı açmaz.

**Karar:** `OriginKind=LegacyObservation` kayıtlarıyla ilişkili legacy snapshot audit olaylarının mevcut deterministik `CorrelationId` değeri tarihsel veri aktarım grubunu temsil eder. Aynı veritabanındaki legacy kayıtların bu tarihsel aktarım için aynı correlation değerini paylaşması kabul edilir. Bu değer tekil HTTP isteği, kullanıcı oturumu, yetkilendirme kanıtı veya benzersiz işlem kimliği olarak kullanılamaz.

**Gerekçe:** İlk B2.7 migration'ının `md5('B27-legacy-observation|' || current_database())::uuid` değeri bir aktarım grubu etiketi olarak korunur. İstisna, rastgelelik iddiası taşımaz ve yalnız bu tarihsel snapshot'ın anlamını kesinleştirir. Eski migration'lar, append-only geçmiş ve mevcut legacy correlation değerleri değiştirilmez veya yeniden üretilmez; yeni migration gerekmez. Bu kabul, boş veritabanı kurulumunda aynı legacy capture kodunun çalışmasını da kapsar; sonradan oluşan runtime kayıtları legacy sayılamaz.

**Güvenlik etkisi:** Gerçek runtime işlemlerinde bağımsız rastgele `CorrelationId` üretimi zorunlu olmaya devam eder. Legacy grup etiketi actor/account/session veya yetki kanıtı yerine geçmez. Eski kayıtların actor, olay tarihi veya doğrulama bilgileri uydurulmaz; bilinmeyen bilgiler bilinmeyen kalır. Varsa kaynak timestamp'i ile gerçek gözlem zamanı birbirine dönüştürülmez.

**Gelecek etkisi:** Gelecekteki audit ve yetkilendirme işlemleri bu legacy istisnasını kullanamaz. Runtime correlation üretimi, veri bütünlüğü ve A1/A2 güvenlik kuralları değişmez. Bu karar C1 uygulaması, yeni endpoint/izin veya production deployment onayı değildir. Runtime kuralı ve legacy sınırı [tasarım bölüm 15.2'de](AUTHORIZATION_C1_DESIGN.md#152-audit-düzeyleri), ilk bulgunun karara bağlanması [P1 teknik raporunda](RECORD_AUDIT_ROLE_SEPARATION_P1.md#legacy-correlationid-incelemesi) yer alır.
