# MEGA Maintenance System — Müşteri Erişim ve Yetkilendirme Modeli

## 1. Belge durumu ve sınırlar

| Alan | Açıklama |
| --- | --- |
| Sürüm / tarih | v0.1 / 12 Kasım 2026 |
| Durum | Tasarım taslağı; kullanıcı incelemesi ve nihai onayı bekleniyor |
| Kaynak belgeler | [AGENTS.md](../AGENTS.md), [REQUIREMENTS.md](REQUIREMENTS.md) v0.1 — PR #2 inceleme düzeltmesi 1 |
| Çalışmanın kapsamı | Müşteri erişim sınırları, kavramsal yetki kararı, izin kataloğu önerisi, yetki devri ve kaldırma, güvenlik ve test senaryoları |
| Kapsam dışı | Uygulama kodu, veritabanı şeması, migration, kimlik doğrulama ürünü/teknolojisi seçimi, gerçek kullanıcı veya müşteri verisi |

Bu belge nihai onaylanmış mimari değildir ve uygulanmış güvenlik kontrolü iddiası taşımaz. Taslağın hazırlanması ya da PR'ın birleştirilmesi, uygulama veya yetki politikası için nihai onay yerine geçmez. Önemli yetki, kimlik doğrulama, şema ve mimari değişiklikleri uygulamadan önce ayrıca kullanıcı onayı alınır. Ücretli servis veya lisans önerilmez; teknik bileşen seçilmemiştir.

Kaynak gösterimi: **K1–K8**, bu görevin aynı numaralı kullanıcı kurallarıdır; **İ**, kullanıcının tasarım ilkeleridir; **G**, REQUIREMENTS.md içindeki kimliği belirtilen gereksinimdir; **Ö**, bu belgede sunulan öneridir. **Kullanıcı tarafından belirtilmiş** kurallar korunur. **Öneri / onay bekliyor** ayrıntılar uygulanmış veya onaylanmış sayılmaz. **Belirsiz / bilgi gerekli** konular bölüm 11'de karar bekler. Yeni model kimlikleri AM-xx, izin adayları P-xx, test senaryoları AT-xx, açık kararlar AK-xx biçimindedir.

## 2. Kullanıcı rolleri ve erişim kapsamları

Bu taslakta firma, müşteri kuruluşunu ifade eder. [DOMAIN_DECISIONS.md](DOMAIN_DECISIONS.md) DD-01 çoklu aktif firma ilişkisini, DD-02 ayrılık sonrası güncel erişim kapanması ve izinli kendi tarihsel kayıt erişimini, DD-07 ortak gösterilebilir fiziksel envanter okumasını kesinleştirir. Kayıt sahipliğinin teknik ayrıntıları Q-02'de açıktır. Rol adı tek başına işlem izni veya veri kapsamı vermez.

PR #7 kapsam notu: Buradaki müşteri kuruluşu terminalle ilişkili her sağlayıcıyı kapsamaz. [STAKEHOLDER_MODEL.md](STAKEHOLDER_MODEL.md) SV-01–SV-03, DD-01/DD-02/DD-07'nin sağlayıcı bağlamına uygulanabilirliğini yeniden doğrulama bekliyor olarak kaydeder; orijinal kabul geçmişi korunur. Yetkili terminal işletmesi kullanıcılarının fiziksel okuması ayrı değerlendirilir. Sağlayıcı-terminal ilişkisi müşteri hesabı, P-02 veya başka bir izin vermez; sağlayıcı için yeni rol/matris sütunu oluşturulmaz. DD-02 ilkesi korunur fakat sağlayıcıya hiç verilmemiş tarihsel hak üretmez. DD-03–DD-06 doğrudan etkilenmez.

| Model ID | Rol / ilke | Erişim sınırı | Kaynak / durum |
| --- | --- | --- | --- |
| AM-01 | Terminal müdürü | Yalnızca kendi terminali; aynı firmadaki başka terminale erişim de reddedilir | K1 / Kullanıcı tarafından belirtilmiş |
| AM-02 | Terminal çalışanı | Yalnızca kendi terminali; kendine veya başkasına yetki veremez | K2, İ / Kullanıcı tarafından belirtilmiş |
| AM-03 | Müdürün çalışan izinlerini yönetmesi | Yalnızca kendi terminalindeki çalışanlar ve kendisine devretme izni verilmiş, müşteri için güvenli işlem izinleri | K3, İ / Kullanıcı tarafından belirtilmiş |
| AM-04 | Gelecekte firma üst yöneticisi | Tanımlanırsa kendi firmasının bütün yetkili terminallerini görebilir; başka firmaların özel kayıtlarına erişemez. DD-07 ortak fiziksel envanteri bu özel kayıtlardan ayrıdır. Bugün etkin bir rol olduğu varsayılmaz | K4, K5, DD-07 / Kullanıcı tarafından belirtilmiş |
| AM-05 | MEGA iç personeli | Ayrı politika gerekir; iç personel olmak tüm müşteri/terminal veya iç notlara otomatik erişim sağlamaz | K6; G F-001 / Kullanıcı tarafından belirtilmiş; ayrıntılar Belirsiz / bilgi gerekli |
| AM-06 | Müşteriye kapalı iç bilgiler | Müdür, çalışan ve gelecekteki firma üst yöneticisi dahil tüm müşteri rollerine MEGA iç notları kapalıdır | K7; G F-026 / Kullanıcı tarafından belirtilmiş |
| AM-07 | Sunucuda varsayılan ret | Tanımlı ve geçerli yetki yoksa erişim reddedilir. Arayüz kontrolü tek başına yetkilendirme değildir | K8, İ; G F-001–F-003 / Kullanıcı tarafından belirtilmiş |

Terminal müdürü ve çalışanı için mevcut iş kuralı tek terminal sınırıdır. Bununla birlikte kullanıcı kimliği, sabit ve tek bir TerminalId alanıyla erişime mahkûm edilmez. Kavramsal model kullanıcıdan ayrı kapsam atamalarını destekler; mevcut rollerde tek terminal kısıtı politika olarak uygulanır. Böylece gelecekte firma kapsamı eklemek, mevcut rollere sessizce çoklu terminal yetkisi vermez. Birden fazla rolün aynı kişide birleşmesi ve kapsam birleşimi AK-02 kararı olmadan etkinleştirilmez.

Güncel ortak fiziksel envanter için aktif firma–terminal ilişkisi ve kullanıcının ilgili terminal/görüntüleme yetkisi gerekir (DD-07). Aynı terminalde başka firmaya ait özel servis/talep, gizli kanıt, kimlik bilgisi veya iç not açılmaz; görüntüleme düzenleme değildir. Firma ayrılınca eski oturum dahil güncel erişim kapanır; yalnız geçmişte kendi firmasına ait ve ayrıca tarihsel görüntülemeye yetkili kayıtlar DD-02 yoluyla okunabilir. Tarihsel yol güncel terminal erişimi veya yeni terminal yetkisi üretmez; kayıt sahipliği/alan ayrımı teknik tasarım bekler.

## 3. Rol (RBAC), terminal erişimi ve işlem izninin ayrılması

### 3.1. Kavramsal bileşenler

Aşağıdaki ayrım tasarım önerisidir; fiziksel tablo, alan veya veri tipi tanımlamaz.

| Bileşen | Yanıtladığı soru | Sınır / örnek |
| --- | --- | --- |
| Kullanıcı kimliği | İşlemi yapan kim? | Kimlik ve hesap etkinliği güvenilir sunucu bağlamından alınır; istemci beyanı yeterli değildir |
| Rol ataması | Hangi sorumlulukla hareket ediyor? | Terminal müdürü olmak firma üst yöneticisi veya MEGA personeli olmak değildir |
| Erişim kapsamı | Hangi firmanın hangi terminal kayıtlarına ulaşabilir? | Müdür/çalışan için kendi terminali; gelecekte üst yönetici için kendi firmasının yetkili terminal kümesi |
| İşlem izni | Kapsam içindeki hangi eylemi yapabilir? | Envanter okuma ile talep oluşturma ayrı izin adaylarıdır |
| Devretme yetkisi | Başkasına hangi işlemi verebilir/kaldırabilir? | Bir izni kullanmak, o izni başkasına devretme yetkisi vermez |
| Kaynak ilişkisi ve görünürlük | İstenen kayıt gerçekte nereye ait ve hangi alanlar paylaşılabilir? | Kaydın sunucuda bulunan firma/terminal bağı ile iç not sınıfı denetlenir |

Kapsam ataması erişimin üst sınırıdır; kapsam içinde her işlemi yapma hakkı değildir. Rol şablonu kabul edilse bile yalnızca onaylanan izinleri sağlar; belirsiz izinler ve yeni eklenen işlemler kendiliğinden açık olmaz. Devredilebilir izin listesi, rol/terminal atamalarından ve etkili işlem izinlerinden ayrı değerlendirilir.

### 3.2. Önerilen karar sırası

1. Sunucu kullanıcı kimliğini ve hesap/oturum geçerliliğini doğrular. Kimlik doğrulama yöntemi AK-09 kararıdır.
2. İstenen işlem bilinen ve onaylı bir izinle eşleştirilir. Eşleşmeyen işlem reddedilir.
3. Kullanıcının rolü ve işlem izni denetlenir. Güncel erişimde aktif firma bağı/terminal yetkisi, DD-02 tarihsel erişiminde ise geçmişte kendi firmasına ait kayıt ve ayrıca tarihsel görüntüleme yetkisi aranır; bu yollar karıştırılmaz.
4. İstenen kaydın gerçek firma/terminal ilişkisi sunucuda doğrulanır. URL, sorgu, başlık veya gövdedeki firma/terminal ID'si yetki kanıtı sayılmaz; üst ve alt kayıtlar da aynı kapsamda olmalıdır.
5. Firma/terminal kapsamı, kayıt sınıfı ve işlem izni birlikte aranır: DD-07 ortak gösterilebilir fiziksel envanter okuması başka firmanın özel kaydını açmaz. Müşteri politikası iç notları her durumda dışlar; rol veya izin birleşimi bu yasağı aşamaz.
6. Durum geçişi ve alan değişikliği gibi onaylı iş kuralları ayrıca uygulanır. Bir yetki, kapanış veya yeniden açma kuralı icat etmez (G Q-09).
7. Sonuç ve gerekçe denetlenebilir biçimde kaydedilir; yalnızca izin verilen alanlar döndürülür veya değişiklik uygulanır.

Özet karar: **geçerli kimlik ve rol + uygun firma/terminal kapsamı + açık işlem izni + kaynak/alan görünürlüğü + onaylı iş koşulları** birlikte sağlanırsa izin verilir. Eksik, bilinmeyen veya doğrulanamayan koşul retle sonuçlanır. Yetki politikası okunamadığında varsayılan izin verilmez. Bu karar düzeni, ürün veya kütüphane seçimi değildir.

Liste, detay ve değişiklik uçlarının tamamı aynı sınırları uygulamalıdır. Liste toplamları, sayfalama, arama, rapor, dışa aktarım, ek dosya veya QR erişimi ileride eklenirse aynı denetimlere tabi tutulur; bu yolların varlığı burada onaylanmaz. Firma/terminal değiştiren işlemler sıradan alan güncellemesiyle yapılamaz; kaynak ve hedef kapsamı için ayrı onaylı politika gerekir.

## 4. Önerilen izin kataloğu ve detaylı yetki matrisi

**Bu bölümdeki izin adları, gruplama ve rol eşleştirmeleri Öneri / onay bekliyor durumundadır.** Kullanıcının görme, izolasyon ve sınırlandırılmış yetki devri kuralları kesindir; aşağıdaki katalog bu kuralların uygulama ayrıntılarını incelemek içindir. Matris mevcut kullanıcılara yetki vermez.

Gösterim: **O**, kendi kapsamı içinde açık izinle kullanım önerisi; **D**, ayrıca açık devretme yetkisiyle yalnızca kendi terminalindeki çalışana verilip kaldırılabilecek izin adayı; **Y**, kullanıcı sınırı nedeniyle yasak; **B**, karar verilene kadar kapalı. O/D hücresi varsayılan izin değildir. Müdürün kendi işlem izni ile D yetkisi ayrı onaylanır; önerilen güvenli politika devretme sırasında ikisini de arar (AK-03). Her satırdaki kapsam ve AM-06 yasağı tüm hücrelere uygulanır.

| İzin ID | İşlem adayı | Terminal müdürü | Terminal çalışanı | Gelecekte firma üst yöneticisi | Müdürce çalışana devredilmesi |
| --- | --- | --- | --- | --- | --- |
| P-01 | Terminal ve konumları görüntüleme | O | O | O, yalnızca kendi firmasının yetkili terminalleri | D |
| P-02 | DD-07 gösterilebilir fiziksel envanter; geçmiş yalnız DD-02 ve ayrı kayıt görünürlüğü sınırında | O | O | O | D |
| P-03 | Yazılım kurulum/sürüm geçmişini görüntüleme | O | O | O | D |
| P-04 | Yalnız kendi yetkili özel talep ve müşteriye açık geçmişi görüntüleme; DD-07 başka firmanın talebini açmaz | O | O | O | D |
| P-05 | Servis talebi oluşturma | O | O | B | D |
| P-06 | İzin verilen talep alanlarını güncelleme | B, Q-09 ve AK-04 gerekli | B, Q-09 ve AK-04 gerekli | B | Onay sonrası D adayı |
| P-07 | Talep durumu değiştirme / kapanış / yeniden açma | B | B | B | B; ayrı süreç onayı gerekli |
| P-08 | Müşteriye açık iş emri/çalışma durumunu görüntüleme | O | O | O | D |
| P-09 | Müşteriye açık bakım plan/kayıtlarını görüntüleme | O | O | O | D |
| P-10 | Müşteriye açık devreye alma bilgisini görüntüleme | B, alan görünürlüğü gerekli | B | B | B |
| P-11 | Envanter, bakım veya iş emri üzerinde operasyonel değişiklik | B | B | B | B; ayrı ayrıntılı izinlere bölünmesi değerlendirilecek |
| P-12 | Çalışanın işlem izinlerini verme/kaldırma | O, AM-03 sınırında | Y | B; firma kapsamı bunu sağlamaz | Y; yönetim yetkisi çalışana devredilemez |
| P-13 | Firma/terminal erişimi veya rol ataması yapma | B; P-12 kapsamına girmez | Y | B | Y |
| P-14 | MEGA iç notlarını görüntüleme/değiştirme | Y | Y | Y | Y |
| P-15 | Yetki değişikliği denetim kayıtlarını görüntüleme | B, AK-08 gerekli | B | B | B |

MEGA iç personeli bu müşteri matrisine eklenerek otomatik yetkilendirilmez; bölüm 7'de ayrı değerlendirilir. P-11 bir toplu uygulama izni değildir; operasyonel değişiklik ihtiyaçlarını ayırmak için yer tutucudur ve onay öncesinde kapalıdır. Stok, bildirim, rapor, arama ve QR gibi kapsam adayları için şimdiden izin üretilmez (G C-001–C-005).

DD-07'nin ortak fiziksel okuma ve DD-02'nin koşullu tarihsel erişim iş kuralları kabul edilmiştir; P-xx katalog adları ve kesin rol eşleştirmeleri hâlâ öneridir. DD-07, P-03 yazılım envanteri veya P-08/P-09 özel çalışma/bakım kayıtları için firmalar arası otomatik paylaşım sağlamaz. Çalışan izinleri kendi terminali ve AM-03 yönetim sınırında kalır.

Rol ve kapsam yöneten P-13 ile çalışan işlem izni yöneten P-12 ayrı tutulur. Müdür P-12 üzerinden kullanıcıyı müdür/üst yönetici yapamaz, yeni terminal bağlayamaz, kendi izinlerini genişletemez veya MEGA izni veremez. Kullanıcı hesabı açma/kapatma ve terminale çalışan dahil etme P-12'nin otomatik parçası değildir (AK-01).

## 5. Terminal müdürünün yetki verme ve kaldırma akışı

### 5.1. Yetki verme

1. Müdür kimliği doğrulanır; kendi terminalindeki P-12 işlem yetkisi güncel politikadan denetlenir.
2. Hedefin aynı firma ve aynı terminaldeki bir çalışan olduğu sunucuda doğrulanır. İstek içindeki hedef kullanıcı veya terminal kimliği tek başına yeterli değildir. Müdürün kendisi, başka müdür, üst yönetici veya MEGA personeli bu akışın hedefi olamaz.
3. İstenen izin, onaylı müşteri güvenli kataloğun ve bu müdüre bu terminal için tanımlanmış devredilebilir izin kümesinin içinde olmalıdır. İşlem iznine sahip olmak tek başına yeterli değildir. Öneri olarak müdürün ilgili işlemi kullanma yetkisi de aranır; AK-03 ile onaylanır.
4. Müşteri/terminal kapsamı genişletme, rol değiştirme, iç not erişimi, yönetim yetkisi devri ve kataloğa tanımsız izin ekleme reddedilir. Toplu istekte her hedef ve izin ayrı kontrol edilir; kısmen uygulama davranışı AK-06 ile belirlenir.
5. Onaylanan değişiklik, kaynağı olan müdür/terminal/devretme yetkisiyle ilişkilendirilebilir biçimde uygulanır. Denetim kaydı ile yetki değişikliğinin tutarlı tamamlanması önerilir; tam yöntem onay ve uygulama tasarımına bağlıdır.
6. Hedef kullanıcının etkili izinleri yeniden değerlendirilir. Başarı, ancak geçerli değişiklik ve denetim kaydı doğrulandıktan sonra bildirilir; teknik hata başarı gibi sunulmaz.

Bu akış bir çalışanın kendisine veya başka kişiye yetki vermesine izin vermez. Çalışan, gövdeye müdür rolü veya devretme bayrağı ekleyerek bu sınırı aşamaz. İzinler geçerli terminalde değerlendirilir; aynı isimli iznin başka terminalde bulunması yetki kanıtı değildir.

### 5.2. Yetki kaldırma ve etkili izin kontrolü

Müdür aynı hedef/kapsam/yönetim denetimlerinden geçerek yalnızca yönetmesine izin verilen çalışan işlem izinlerini kaldırabilir. Kaldırma talebi rol, firma veya terminal ilişkisini sessizce değiştirmez. İşlemin gerçek sonucu, önceki ve sonraki etkili izinlerle birlikte denetlenebilir olmalıdır.

Önerilen güvenli davranış: kaldırma tamamlandıktan sonra başlayan istekler, eski oturum veya önbellek nedeniyle kaldırılmış izni kullanamamalıdır. Devam eden değişikliklerde, yetki kaldırmayla yarış oluşuyorsa değişiklik kesinleşmeden güncel yetki yeniden kontrol edilmelidir. Oturum/önbellek yöntemi ve devam eden işlemin ele alınması AK-05 ve AK-06 ile onaylanır; burada süre veya teknoloji belirlenmez.

Birden fazla müdür, rol şablonu veya başka kaynak aynı işlem iznini sağlayabiliyorsa yalnızca tek atamayı silmek, çalışanın etkili iznini kaldırmış sayılmaz. Kullanıcıya etkili sonuç gösterilmelidir. Çakışan kaynaklarda açık ret/öncelik veya tek yetkili kaynak yaklaşımı AK-07 ile seçilene kadar bu birleşimler etkinleştirilmemelidir; kaldırılamayan erişim kaldırıldı diye raporlanmamalıdır.

Müdürün terminal bağı veya devretme yetkisi kaldırıldığında bu kaynağa bağlı izinlerin nasıl ele alınacağı açık karardır. Güvenli öneri, bağlı izinleri tekrar geçerli yetki kaynağı doğrulanana kadar etkisiz kılmaktır. Başka müdüre otomatik aktarma veya zincirleme yetki devri varsayılmaz (AK-07).

### 5.3. Denetlenebilirlik

Yetki genişletme, kaldırma ve erişim kontrol sonuçları izlenebilir olmalıdır (İ). Önerilen olay içeriği: işlemi yapan, hedef kullanıcı/kaynak, firma ve terminal bağlamı, işlem/izin, önceki ve sonraki etkili durum, zaman, karar ve gerekçe, ilişkilendirilebilir işlem kimliği. Parola, erişim anahtarı, oturum sırrı veya iç not metni kayda yazılmaz.

Başarılı yönetim değişiklikleri ile reddedilen girişimler ayrılır. Log okuma da ayrıca yetkilendirilir; müşteri rollerine diğer firma/terminalin kimlikleri veya MEGA içeriği sızdırılmaz. Kayıt bütünlüğü, saklama, hacim, erişim denetimlerinin ne ayrıntıda kaydedileceği ve denetim altyapısı arızasında davranış AK-08 ile netleştirilir. Güvenli öneri, denetlenemeyen yetki genişletmeyi başarılı tamamlamamaktır.

## 6. Firma üst yöneticisinin gelecekteki erişim modeli

AM-04 geleceğe yönelik koşullu ihtiyaçtır. Bu rolün bugün oluşturulduğu, tüm kullanıcılara verildiği veya operasyonel işlem izinlerinin onaylandığı kabul edilmez.

Önerilen modelde firma üst yöneticisinin firma bağı ve firma kapsamlı rol ataması terminal rolünden ayrıdır. Güncel terminal kümesi kendi firmasıyla aktif ilişkili ve bu rol için yetkilendirilmiş terminallerden oluşur; ilişki DD-01 gereği çok firmalı olabilir. DD-07 fiziksel ortak görünüm dışında başka firmaya özel erişim yoktur. Ayrılık sonrası DD-02 tarihsel yol ayrıca değerlendirilir. Yeni terminalin otomatik kümeye girmesi AK-10 kararıdır; otomatik kapsam genişletilmez.

Firma genelinde görüntüleme, çalışan izinlerini yönetme veya müdür atama hakkı değildir. Üst yöneticinin yönetim yetkileri, işlem izinleri ve rolünü kimin atayacağı ayrı onay bekler. MEGA iç not yasağı, firma genelinde görüntüleme rolü için de geçerlidir. Müdür veya çalışanın firmadaki diğer terminallere erişimi bu gelecekteki modelden türetilmez.

## 7. MEGA iç personeli için ayrı model

İç personelin görev, müşteri/terminal kapsamı, işlem izni, iç not yetkisi ve yetki yönetimi sorumlulukları ayrıca tasarlanmalıdır. Müşteri rolünden farklı olmak sınırsız erişim anlamına gelmez. Bu taslakta belirlenmemiş iç personel izinleri kapalıdır; bu ifade onaylı bir iç iş akışı tasarımı değildir.

Onaya sunulan ayrım önerileri: operasyonel servis işlemleri, müşteri erişim yönetimi, iç not erişimi ve denetim kaydı inceleme birbirinden ayrı yetkiler olarak değerlendirilsin. Her personelin tüm firmalara mı yoksa atanmış firma/terminallere mi erişeceği, kimlerin müdür atayabileceği, görev ayrılığı ve olası istisnai erişim mekanizması AK-11 ile belirlenmelidir. Böyle bir istisna veya tüm veriye erişen yönetici rolü mevcutmuş gibi sunulmaz.

Müşteri ve iç personel rollerinin aynı hesapta birleşimi AK-02 kararıdır. Müşteri bağlamında MEGA iç notu açan bir rol birleşimi tasarlanmaz; belirsiz birleşimler kapalı kalır. İç personel politikası onaylanmadan şirketler arası operasyonel erişim senaryosu başarılı kabul edilmez.

## 8. Güvenlik tehditleri ve önlemler

Aşağıdaki önlemler kullanıcı sınırlarını korumaya yönelik tasarım önerileridir; uygulanmış veya test edilmiş değildir.

| Tehdit | Önerilen kontrol / sınır | Doğrulama senaryoları |
| --- | --- | --- |
| Başka firma/terminal ID'si göndererek yatay erişim | Kaynağın gerçek firma/terminal bağını sunucuda doğrula; liste ve yazma dahil bütün yolları filtrele/engelle | AT-02, AT-03, AT-10 |
| Rol veya izin alanlarını isteğe ekleyerek yükselme | İstemcinin rol/izin beyanına güvenme; rol ve yönetim işlemlerini ayrı onaylı denetimden geçir | AT-04, AT-06, AT-19 |
| Başka terminaldeki çalışanı hedefleme | Hedef çalışanın terminalini ve müdürün devretme kapsamını birlikte denetle | AT-05 |
| İç notların alan, geçmiş, hata veya ek dosya üzerinden sızması | İzinli müşteri alanlarını seç; iç içerik sunucu yanıtına girmesin; dolaylı yolları da kontrol et | AT-09, AT-10, AT-19 |
| Eski oturum/önbellekle kaldırılan izni kullanma | Yetki kaldırma sonrası güncel karar ve devam eden yazma için tutarlılık kontrolü | AT-07, AT-08, AT-18 |
| Müdür yetkisi kaldırıldıktan sonra geçersiz devirlerin yaşaması | Yetki kaynağı bağı ve güncelliğini kontrol et; çözülmemiş birleşimleri kapalı tut | AT-08, AT-15 |
| Toplu istek veya üst/alt kayıt uyuşmazlığı | Her hedefin gerçek kapsamını ve ilişkisini doğrula; kısmi başarıyı açıkça yönet | AT-10, AT-14 |
| Denetim kayıtlarının değiştirilmesi ya da aşırı veri sızdırması | Korunan denetim erişimi, sır içermeyen olaylar, bütünlük ve arıza davranışı | AT-12 |
| Politika arızası veya yeni uçta unutulan kontrol | Varsayılan ret; tanımsız işlem veya karar alınamayan durumda izin üretme | AT-11 |
| Başka firmaya ait kaydın varlığının hata mesajından öğrenilmesi | Veri sızdırmayan tutarlı hata politikası; kesin durum kodları AK-12 ile seçilir | AT-02, AT-03 |

## 9. Otomatik yetki test senaryoları

**Bunlar gelecekte uygulanacak otomatik test taslaklarıdır; bu görevde çalıştırılmamıştır.** API ve bütünleşme testleri arka uç reddini ve yanıt alanlarını doğrulamalı; uçtan uca testler arayüz ile sunucunun aynı sınırda çalıştığını göstermelidir. Veri reddi testlerinde yalnızca gizlenen düğmeye bakmak yeterli değildir. Durum kodu seçimi AK-12 kararıdır; temel beklenti veri verilmemesi ve yetkisiz değişiklik olmamasıdır.

Bu bölümde AT-01–AT-19 arasında toplam 19 test senaryosu bulunur.

Sentetik test düzeni: Firma A'nın Terminal A1 ve A2'si, Firma B'nin Terminal B1'i; A1 müdürü ve çalışanı, A2 çalışanı, B1 kullanıcısı. Gelecekteki üst yönetici ve ayrı MEGA personeli rolleri yalnızca ilgili politika onaylandığında eklenir. Gerçek kişi veya şirket verisi kullanılmaz. Her izinli testte gerekli kapsam, işlem ve devretme atamaları açıkça hazırlanır; rollerden otomatik izin türetilmez.

Bu mevcut ret senaryolarında B1, A firmasıyla aktif ilişkili değildir; A1 kullanıcısının A2 için tarihsel okuma yetkisi de yoktur. DD-07 ortak terminal olumlu testi ve DD-02 izinli tarihsel erişim testleri DOMAIN_DECISIONS.md KT-04/KT-19'da ayrıca tanımlanmıştır; mevcut retler bu izinli yolları yasaklamaz.

| Test ID | Senaryo / ön koşul | Beklenen sonuç | İlgili model / karar |
| --- | --- | --- | --- |
| AT-01 | A1 müdürü ve çalışanı, ayrı ayrı onaylı okuma izniyle A1 kaydını okur | Yalnızca paylaşılabilir alanlar döner; işlem izni kaldırıldığında okuma reddedilir | AM-01, AM-02, AM-07 |
| AT-02 | A1 kullanıcısı A2 ID'sini URL, sorgu veya gövdeyle gönderir | Aynı firmada olsa da okuma/değiştirme reddedilir, kayıt değişmez | AM-01, AM-02, AM-07 |
| AT-03 | A1 kullanıcısı veya gelecekte A üst yöneticisi B1 kaydını ister | Firma sınırı nedeniyle ret; B verisi ve hassas varlık bilgisi dönmez | AM-04, AM-07 |
| AT-04 | Çalışan kendisine veya başka çalışana P-12/rol ataması göndermeyi dener | İzin ataması, kapsam veya rol değişikliği oluşmaz | AM-02, AM-03 |
| AT-05 | A1 müdürü A1 çalışanına onaylı devredilebilir izni verir; ardından A2 çalışanına dener | İlk işlem açık atamalarla başarılı ve denetlenebilir; ikinci reddedilir | AM-03; AK-03 |
| AT-06 | Müdür yalnızca kullanabildiği fakat devredemediği izni veya P-14/P-12 yönetim yetkisini çalışana vermeyi dener | Tüm girişimler reddedilir; kendi iznini ya da kapsamını da genişletemez | AM-03, AM-06 |
| AT-07 | Çalışanın etkin işlem izni kaldırılır; aynı oturumla yeni istek yapar | Kaldırılmış izne dayanan işlem reddedilir; başarı gibi raporlanmaz | AM-03; AK-05 |
| AT-08 | Yetki kaldırma ile yazma yarıştırılır; devreden müdürün yetkisi de iptal edilir | Onaylanan yarış politikasına uygun sonuç; geçersiz yetkiyle yazma kesinleşmez; bağlı izinler seçilen kurala göre etkisizleşir | AM-03; AK-06, AK-07 |
| AT-09 | Tüm müşteri rolleri iç notu doğrudan veya talep geçmişi içinde ister | İç not metni/alanı hiçbir müşteri yanıtında dönmez; yetki devri bu yasağı aşamaz | AM-06 |
| AT-10 | Liste, sayfalama toplamı ve detay test edilir; gelecekte varsa arama/rapor/ek/QR yollarında başka kapsam denenir | Yalnızca yetkili kayıtlar/alanlar; üst-alt kayıt uyuşmazlığında ve yetkisiz yazmada ret | AM-07; AK-12 |
| AT-11 | Rol/kapsam/izin eksik, kullanıcı pasif, işlem tanımsız veya politika kararı alınamıyor | Varsayılan ret; arayüz atlanarak yapılan API çağrısı da izin almaz | AM-07; AK-09 |
| AT-12 | Başarılı devir, kaldırma ve reddedilen erişim ile denetim arızası sınanır | Kim/ne/zaman/sonuç izlenebilir; sır veya iç not loglanmaz; log okuma izole; genişletme arızada başarılı görünmez | AM-03; AK-08 |
| AT-13 | Gelecekte A üst yöneticisi yetkili A1/A2 terminallerini ve henüz yetkilendirilmemiş yeni terminali ister | İlk iki terminal kapsam ve okuma izniyle görülebilir; yeni terminal kararsızken kendiliğinden açılmaz; yönetim yetkisi türemez | AM-04; AK-10 |
| AT-14 | Toplu devirde bir izin/çalışan kapsam dışında, bir diğeri uygundur | Onaylanacak bütünlük politikası izlenir; yetkisiz hiçbir öğe uygulanmaz; gerçek sonuç denetlenir | AM-03; AK-06 |
| AT-15 | Aynı iznin iki kaynağı ve bir kaynağın kaldırılması denenir | Etkili erişim doğru gösterilir; çözülmemiş kaynak birleşimi etkinleşmez; erişim sürüyorsa kaldırıldı denmez | AM-03; AK-07 |
| AT-16 | Müşteri ve MEGA rolü birleşimi veya iç personele kapsam dışı erişim denenir | Onaysız birleşim erişim sağlamaz; müşteri bağlamında iç not açılmaz; MEGA yetkisi ayrıca onaylı politikayla sınanır | AM-05, AM-06; AK-02, AK-11 |
| AT-17 | Talep alan/durum güncelleme izni var fakat geçiş Q-09 kapsamında izinli değil | Geçiş reddedilir; işlem izni iş kuralını atlamaz; iş emri ile talep durumu karıştırılmaz | AM-07; AK-04 |
| AT-18 | Terminal A1 müdürü, kendi terminalindeki çalışana P-05 iznini onaylı devretme yetkisiyle verir. Çalışan A1 için, bildiren kişi olarak başka bir sentetik kişiyi belirterek talep açar; P-05 etkinken A2 için de talep açmayı dener. Müdür P-05'i kaldırdıktan sonra çalışan aynı oturumdan A1 için yeni oluşturma isteği gönderir. Çalışana P-05 sağlayan başka bir yetki kaynağı bulunmaz | İzinli A1 talebi oluşur; bildiren kişi belirtilen sentetik kişi, kaydı oluşturan kişi ise sunucuda doğrulanan çalışan olarak ayrı tutulur. A2 isteği reddedilir ve talep oluşmaz. İzin kaldırıldıktan sonraki aynı oturumdan gelen yeni A1 isteği de reddedilir ve talep oluşmaz | F-015, F-017, AM-03; P-05, AK-03, AK-05 |
| AT-19 | Müşteri kullanıcısı, normalde izinli olduğu talep oluşturma ve izinli alan güncelleme API isteklerine ayrı ayrı ve birlikte `internalNote`, `internalOnly`, `role` veya başka iç personele özel/yetkisiz alanlar ekler. Güncelleme senaryosu ilgili işlem ve alan kuralları onaylandıktan sonra hazırlanır | Sunucu eklenen yetkisiz alanları oluşturmaz/değiştirmez; iç not, görünürlük sınıfı veya kullanıcı rolü üzerinde yetkisiz etki oluşmaz. Yanıt ve hata içeriğinde hassas veri sızmaz. İsteğin bütünüyle reddedilmesi veya yetkisiz alanların yok sayılması, durum kodu ve hata biçimi AK-12 kapsamında uygulama tasarımı için açık karardır | F-026, N-001, AM-06; AK-04, AK-12 |

Onaylanan her izin için kendi kapsamındaki olumlu ve kapsam dışındaki olumsuz testler genişletilmelidir. Nihai ürün kabulünde gerçek otomatik ve uçtan uca test çıktıları gereklidir (G N-008, N-014). Bu belge kontrollerinin başarılı olması yetkilendirmenin uygulamada çalıştığını kanıtlamaz.

## 10. Gereksinimlerle izlenebilirlik

Bu belge REQUIREMENTS.md'yi değiştirmez ve Q-01'in tümünü çözülmüş saymaz. Kullanıcının bu görevde belirlediği kapsam sınırlarını tasarıma taşır; işlem katalogları ve MEGA politikası açık kalır.

| Gereksinim / açık soru | Bu taslaktaki karşılığı | Doğrulama bağlantısı |
| --- | --- | --- |
| F-001 | AM-01–AM-07, rol/kapsam/işlem ayrımı ve bölüm 4 matrisi | AT-01, AT-04, AT-11, AT-16 |
| F-002 | Firma sınırı; AM-04 ve sunucuda kaynak ilişkisi doğrulaması | AT-03, AT-10 |
| F-003 | Müdür/çalışan için kendi terminali; kapsamlı devir | AT-02, AT-05, AT-18 |
| F-015, F-017 | P-05 kapsamındaki talep oluşturma; bildiren kişi kaydı yapanın kimliği/yetkisi yerine geçmez; AM-03 kapsamında devir ve kaldırma | AT-01–AT-03, AT-11, AT-18 |
| F-025, F-027 | Portalın yetkili kayıtları göstermesi; görünür durum MEGA kayıt güncelliğidir | AT-01–AT-03, AT-10 |
| F-026, F-038 | Müşteri açıklaması/geçmişi ile MEGA iç notlarının ayrılması; AM-06 kapsamında yetkisiz alan değişikliğinin engellenmesi | AT-09, AT-10; F-026 için ayrıca AT-19 |
| F-035–F-037 | Talep durum/geçmişi ve yetkili güncelleme; Q-09'a bağlı işlem sınırları | AT-17; bölüm 4 P-06/P-07 |
| N-001, N-003 | Arka uç izolasyonu, alan görünürlüğü ve güvenlik kontrol önerileri | AT-02, AT-03, AT-06, AT-09–AT-11; N-001 için ayrıca AT-19 |
| N-002 | Kimlik ve oturum geçerliliği; yöntem kararı açık | AT-07, AT-11; AK-09 |
| N-007, Q-17 | Yetki değişiklikleri ve kontrol sonuçlarının denetimi | AT-12; AK-08 |
| N-008, N-014 | Otomatik, bütünleşme ve uçtan uca yetki doğrulaması | Bölüm 9; senaryolar henüz çalıştırılmadı |
| Q-01, Q-02 | Rol matrisi ve firma/terminal ilişkileri | AK-01–AK-04, AK-10, AK-11 |
| Q-09, Q-12 | Talep geçişleri ve müşteriye açık alanlar | AK-04; AT-09, AT-17 |
| Q-14 | Kimlik doğrulama/oturum ve işletim yöntemi | AK-05, AK-09 |

## 11. Henüz kararlaştırılmayan konular

| Karar ID | Açık konu | Karar öncesi sınır |
| --- | --- | --- |
| AK-01 | İlk müdür/çalışan hesabını, firma/terminal bağını ve devretme listesini kim oluşturur? Müdür ayrılırsa yerine kim atanır? | Müdürün P-12 yetkisi hesap/rol/kapsam yönetimini içermez |
| AK-02 | Bir kullanıcı birden fazla rol alabilir mi? Müşteri/MEGA kimlikleri ayrılacak mı? Terminal değişimi nasıl onaylanır? | Müdür/çalışanın tek terminal sınırı korunur; belirsiz rol/kapsam birleşimleri açılmaz |
| AK-03 | Hangi izinler müşteri için güvenli ve müdürce devredilebilir? Müdürde hem kullanma hem devretme şartı kabul ediliyor mu? Müdürün temel izinleri neler? | Katalog ve O/D atamaları onaylanana kadar varsayılan izin yok |
| AK-04 | Müşterinin talep alan/durum değişikliği ve kapanış/yeniden açma yetkisi var mı? Portalda hangi alanlar/geçmiş görünür? | REQUIREMENTS.md Q-09 ve Q-12 kararı olmadan işlem/geçiş açılmaz |
| AK-05 | Kaldırma oturumlara ve önbelleklere nasıl yansır? Rol/hesap pasifleştirme sonrası güncellik nasıl sağlanır? | Yeni istekte kaldırılmış yetkiye izin verilmemesi hedeflenir; yöntem/süre uydurulmaz |
| AK-06 | Eşzamanlı işlem, devam eden yazma ve toplu değişikliklerde tutarlılık/geri dönüş politikası nedir? | Yetkisiz öğe uygulanmaz; kısmi sonuç başarı diye gizlenmez |
| AK-07 | Bir terminalde kaç müdür olabilir? Çoklu yetki kaynağı, ret önceliği ve müdür yetkisi kalkınca bağlı izinler nasıl yönetilir? | Belirsiz kaynak birleşimleri açılmaz; bağı geçersiz izinler için etkisizleştirme önerisi onay bekler |
| AK-08 | Hangi kontroller hangi ayrıntıda loglanır? Kim okur, ne kadar saklanır, bütünlük/arıza nasıl yönetilir? | Sırlar ve iç not metni loglanmaz; denetim erişimi ayrıca sınırlıdır |
| AK-09 | Kimlik doğrulama, oturum, hesap kurtarma ve pasifleştirme yöntemi nedir? | Herhangi bir teknoloji veya güvenlik ürünü seçilmiş değildir |
| AK-10 | Firma üst yöneticisi ne zaman tanımlanacak, kim atayacak? Yetkili terminal kümesi ve yeni terminal politikası nedir? | Başka firmaya erişim yok; otomatik terminal veya yönetim yetkisi genişlemesi yok |
| AK-11 | MEGA iç rolleri, kapsamları, yönetim ve iç not yetkileri, görev ayrılığı ve istisnai erişim kuralları nelerdir? | İç personele sınırsız veya varsayılan müşteri erişimi verilmez |
| AK-12 | Yetkisiz/var olmayan kayıt yanıtları, firma düzeyindeki terminal dışı kayıtlar ve ilerideki veri erişim yolları nasıl ele alınacak? AT-19'daki yetkisiz alan ekleme girişiminde tüm istek mi reddedilecek, yoksa alanlar mı yok sayılacak; durum kodu ve hata biçimi ne olacak? | Veri ve varlık bilgisi sızdırmayan, varsayılan ret yaklaşımı korunur |

Önerilen sonraki adım: müşteri işlem kataloğu ve devredilebilir izinlerin AK-01–AK-04 kapsamında kullanıcıyla incelenmesi; yetki kaldırma ve çoklu kaynak davranışının AK-05–AK-08 ile netleştirilmesi. Bu kararlar ve ayrı MEGA politikası onaylanmadan uygulamaya geçilmemelidir. Gerçek teknik servis prosedürleri, teknoloji yığını veya ücretli bileşen varsayılmaz.
