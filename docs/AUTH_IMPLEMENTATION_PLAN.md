# Kimlik ve erişim uygulama planı

> 11 Aralık 2026 güncel durum. Gerçek A2 girişli yerel pilot ve yetkili envanter okumaları kullanımdadır. Aşağıdaki aşama kayıtları tarihsel kararlar olarak korunur. [Güncel ürün durumu](PRODUCT_ROADMAP.md)

16 Kasım 2026: A1 ve PR #14 görevindeki A2 giriş/oturum kapsamı açıkça onaylandı. Bu kayıt sonraki aşamaları onaylamaz. [A1](IDENTITY_A1.md), [A2 kanıtı](AUTH_SESSION_A2.md), [mimari](AUTHENTICATION_ARCHITECTURE.md) ve [karar sicili](SECURITY_DECISION_REGISTER.md) birlikte okunur.

| Aşama | Durum / beklenen sonuç | Doğrulama ve kabul kapısı |
| --- | --- | --- |
| A1 — Hesap saklama | Uygulandı: Guid Identity, pasif varsayılan, değişmez hesap türü, kapalı rol atama | PostgreSQL ve katman regresyonları |
| A2.1 — Sunucu oturumları | Uygulandı: UserSessions migration, 30 dk/8 saat, atomik iptal/pasifleştirme | PostgreSQL 18, süre/stamp/MFA/rollback ve iki sıralı yarışlar |
| A2.2 — HTTP sınırı | Uygulandı: beş auth ucu, HTTPS cookie, CSRF, lockout, limiter | Cookie replay/fixation, token yenileme, boyut ve concurrency testleri |
| A2.3 — Anahtar ve tarayıcı | Uygulandı: eksik production ayarında başlangıç reddi, sertifikalı kalıcı ring | Restart/ortam ayrımı; güvenilir gerçek HTTPS üzerinde masaüstü/mobil Chromium |
| A2.4 — Teslim | Yerel kabul kapıları geçti; Draft PR/CI ayrıca teslimde kaydedilir | Backend/Domain/Application %81, frontend typecheck/lint/build, Vitest %81, Playwright ve diff incelemesi |
| A3 — Kurtarma/MFA | Kullanıcı kararıyla ertelendi; A2 MFA etkin hesaba parola ile session vermez | Yeniden onay gerektirir; ücretsiz güvenli teslim/kurtarma kanalı, yöntem ve bypass/replay/iptal testleri |
| B1.1 — İşlem kararı | PR #15 göreviyle onaylandı ve uygulandı; üretim kataloğu sabit boş, gerçek hak yok | [B1.1](AUTHORIZATION_B1_1.md): tek eksiksiz yetki yolu, güncel sentetik kanıt, named policy ve claim/metadata ret testleri |
| B2.1 — Kuruluş/terminal kimliği | PR #16 göreviyle onaylandı ve uygulandı; ayrı MaintenanceContext/şema; gerçek erişim kapalı | [B2.1 kanıtı](MAINTENANCE_CORE_B2_1.md): gerçek PostgreSQL bütünlük, iki migration sırası ve ayrı history |
| B2.2 — Kuruluş ilişkileri | Ertelendi; sağlayıcı/sözleşme/çağrı merkezi veya dönemli ilişki uygulanmadı | DD-01–DD-07 kabul geçmişi korunur; uygulama ayrıca onay gerektirir |
| B2.3 — Terminal konum ağacı | PR #17 göreviyle onaylandı ve uygulandı; doğal kök, composite FK, DB döngü/kimlik/silme korumaları | [B2.3 kanıtı](TERMINAL_LOCATION_TREE_B2_3.md): PostgreSQL 18, çok satırlı/gerçek eşzamanlı işlemler, SERIALIZABLE zorunluluğu, recursive sorgular |
| B2.3.1 — Konum geçmişi | PR #18 göreviyle Seçenek A uygulandı; üç tablo, zorunlu atomik capture, terminal ağaç sürümü, baseline | [B2.3.1 kanıtı](LOCATION_HISTORY_B2_3_1.md): ayrı DB rolleri, SQL bütünlük, gerçek SSI/deadlock ve tarihsel recursive sorgular; yeni iş erişimi yok |
| B2.4 — Fiziksel cihaz kimliği | PR #19 göreviyle onaylanan Seçenek A uygulandı; bağımsız kimlik, seri bilgi durumu, değişmez kayıt; terminal/yerleşim yok | [B2.4 kanıtı](PHYSICAL_ASSET_IDENTITY_B2_4.md): gerçek PostgreSQL CHECK/guard/ACL, paralel INSERT ve migration koruması; runtime ve kullanıcı iş erişimi kapalı |
| B2.5 — İşlevsel nokta/tag revizyonları | PR #20-A açık onayıyla iki tablo; terminale bağlı UUID, atomik ilk revizyon ve append-only ad/tag geçmişi | [B2.5 kanıtı](FUNCTIONAL_POSITION_REVISIONS_B2_5.md): PostgreSQL deferred commit kontrolü, gerçek lock/SSI/deadlock, ACL ve migration koruması; runtime ve iş erişimi kapalı |
| B2.6 — Fiziksel kurulum geçmişi | Açık kullanıcı onayıyla Seçenek B; AssetInstallation, tarihsel Location/Position kesiti, kontrollü açma/kapatma/aynı terminal taşıma/cihaz değiştirme | [B2.6 kanıtı](ASSET_INSTALLATION_HISTORY_B2_6.md), PostgreSQL isolation/marker ön deneyleri, gerçek yarışlar ve dar NOLOGIN writer. Gerçek kullanıcı erişimi C1’e bağlı |
| B2 sonrası kaynak erişimi | Onay bekler; gerçek müşteri/terminal erişimi kapalı | Terminal → Konum → Cihaz önceliği; sorgu/iptal entegrasyonu ve B1.1 kaynak sözleşmesi ayrı tasarlanacak |
| C1 — Hesap/izin yönetimi | Onay bekler; registration/aktivasyon/admin yok | AK-01/03/06/07, IK-04/07; kim, kimi, hangi kapsamda yönetebilir? |
| C2 — Yetki iptali/denetim | Onay bekler; A2 iş yazması semantiğini seçmez | AK-05/08, IK-08/10; devam eden yazma, devir, saklama ve denetim arızası |
| D1 — React login | Onay bekler; A2 yalnız API ve test tarayıcısı içerir | A2/A3/B1, erişilebilir form, bellek CSRF, hata/anonim/yükleniyor ayrımı |
| D2 — Korunan rotalar | Onay bekler | B2/C, UI'ya ek gerçek sunucu reddi, yerel dönüş URL'si ve erişilebilirlik |
| E — Üretim kapısı | Tamamlanmadı; şirket ortamı bilinmiyor | OS/TLS/proxy, DB ayrıcalıkları, ring ACL/yedek/rotasyon, çok instance limiter ve saha doğrulaması |

Her yeni iş kuralı otomatik test ve gerçek terminal kanıtı gerektirir. Testler E'ye ertelenmez; skip/coverage daraltma veya hata gizleme yoktur. Sentetik veri ve ayrı test DB kullanılır. Production migration/dağıtım, main merge ve AGENTS.md değişikliği yapılmaz.

A2 işlemleri hesap satırında sıralanır: logout-all commit'inden önce sıralanan login iptal, sonra sıralanan yeni login geçerlidir. Ek şema olmadan iki sıra test edildi. Gelecek iş yazması/izin kaldırma yarışı ayrıca onaylanmalıdır.

İlk yönetici/aktivasyon prosedürü bilinmediği için gerçek hesap açma yolu yoktur. MFA/kurtarma A3 ertelendi; gerçek terminal yetkileri B2/C1, frontend login D1 olarak açıktır. B1.1 yalnız teknik karar altyapısıdır; P/IP/IR kataloglarını onaylamaz. Session geçmişi saklama süresi seçilmedi; temizlik görevi yoktur.

B2.1 yalnız iki bağımsız kimliği saklar; B2.3 bu kimlikleri değiştirmeden terminale ait Locations tablosunu ekler. B1.1'in tek OrganizationId + TerminalId bağlamı, fiziksel sahiplik ile çoklu kuruluş görünürlüğünü henüz açıkça ayıramaz. Gerçek kaynak adaptörü açılmadan önce ayrı sözleşme/sorgu güvenliği tasarımı ve C1 onayı gerekir; B2.3.1 bu motoru değiştirmez ve sahte OrganizationId eklemez. B2.2 kuruluş ilişkileri ertelendi. B2.3.1 geçmiş altyapısını ekledi; gerçek rename/reparent kullanım senaryosu, güvenilir aktör iletimi ve tarihsel erişim C1 onayı bekler. B2.4 yalnız cihaz kimliğini ekler; terminal aidiyeti, AssetPlacement, metadata düzeltmesi, yazılım tabloları ve gerçek erişim sonraki ayrı onaylı görevlere aittir.

## 18 Kasım 2026 — B2.7/C1 tasarım aşaması

[AUTHORIZATION_C1_DESIGN](AUTHORIZATION_C1_DESIGN.md) design-only Draft incelemesidir. Yukarıdaki aşama tablosunun önceki durumu korunur; bu ek runtime onayı veya production erişimi değildir. C1'in yeni tasarım kapsamı kaynak/işlem yetkilendirmesi, dar kapsam yönetimi ve bunların zorunlu iptal/audit entegrasyonudur. Eski C2 satırı iptal yarışlarını C1 erişimi açıldıktan sonraya erteleme gerekçesi olarak kullanılamaz. Retention, operator bootstrap, MFA ve production işletimi ayrıca açık kalır.

| Sıra | Sonuç | Kabul kapısı |
| --- | --- | --- |
| B2.7-A/B | Typed RecordResponsibilities + AuditEvents, gerçek actor, legacy unknown ayrımı ve atomik provenance | Ayrı onaylı migration/ACL planı, Identity A2 önkoşulu, FK/rollback/legacy testleri |
| C1-A | OrganizationTerminalAssociation, AccountOrganizationMembership, AccountTerminalGrant, AccountPermissionGrant; static role/permission katalogları | Tek tam yetki yolu, sınırlı devir, kaynak zinciri ve bütünlük testleri |
| C1-B/C | Aynı B1.1 motorunda typed hedef/kapsam, authorized query, ortak UOW ve canlı iptal | IDOR/count/projection, iki gerçek PostgreSQL commit sırası ve API ret eşlemesi |
| C1-D/E | Minimum current inventory, açık historical snapshot, dar yönetim; ardından komut başına izinli yazmalar | Tasarımın 56 gelecek kabul senaryosu ve bütün mevcut regresyon kapıları |

Altı yeni tablo yalnız öneridir; bu PR'da entity, migration, SQL, endpoint, seed veya frontend değişmez. Customer tek kuruluş/tek current terminal, personel somut terminal atamaları, tarihsel özel kayıtların özgün bağlamı ve müşteri iç veri yasağı tasarımda açıklanır. Provider/Supplier, fiziksel owner alanları ve cross-terminal transfer bu plana eklenmez. Gelecekteki Identity-first migration bağımlılığı iki ayrı history'yi birleştirmez; geçmiş migration'lar düzenlenmez. Katalog/adaptör yalnız bütün kaynak, sorgu, iptal ve audit bağımlılıkları tamamlandıktan sonra açılabilir.

## 19 Kasım 2026 — C1-A uygulama kapsamı

Kullanıcı C1-A authority storage/static policy çalışmasını, dar typed audit genişletmesini
ve SourceEvidenceReference için aynı association'ın oluşturma audit'ini ayrıca onayladı.
[Uygulama ve doğrulama kaydı](AUTHORIZATION_C1_A_IMPLEMENTATION.md), dört tabloyu, yeni
forward-only migration'ı ve PostgreSQL/ACL sınırlarını açıklar. Bu onay C1-B/C/D/E,
gerçek grant yönetim komutları veya operator/Admin bootstrap teslimini kapsamaz.

Association audit'i gerçek kuruluş–terminal iş ilişkisi doğrulaması değildir. Bu
doğrulamanın belge/sözleşme kaynağı, yetkili kişi ve onay prosedürü açık bağımlılıktır;
gelecekte ayrı typed kaynak modeli gerekebilir. Backdating ve geçmiş ilişki kabulü
kapalıdır. Gerçek ilişki doğrulaması ve tam authority path tamamlanmadan production
BusinessAccess açılamaz. EmptyOperationCatalog ve kapalı evidence adaptörü korunur.
