# MEGA Maintenance System — Envanter ve Konum Kavramsal Veri Modeli

## 1. Amaç, sürüm ve onay durumu

| Alan | Açıklama |
| --- | --- |
| Sürüm / tarih | v0.1 / 12 Kasım 2026 |
| Durum | Kavramsal tasarım taslağı; kullanıcı incelemesi ve nihai onayı bekleniyor |
| Amaç | Müşteri, terminal, konum, fiziksel cihaz ve yazılım envanterinin kimlik, ilişki, geçmiş, doğrulama ve güvenlik sınırlarını tanımlamak |
| Kaynaklar | [AGENTS.md](../AGENTS.md), [REQUIREMENTS.md](REQUIREMENTS.md), [AUTHORIZATION_MODEL.md](AUTHORIZATION_MODEL.md), [INTERNAL_AUTHORIZATION_MODEL.md](INTERNAL_AUTHORIZATION_MODEL.md) |
| Sınır | SQL şeması, migration veya uygulama kodu değildir; veritabanı, ORM, backend ya da frontend teknolojisi seçmez |

Belge ve PR onayı, bütün iş kurallarının veya gelecekteki fiziksel şemanın onayı yerine geçmez. Mevcut gereksinim kimlikleri değiştirilmez. Kaynak belgelerdeki Q-02–Q-06, Q-17 ile yetkilendirme belgelerindeki açık kararlar korunur. Önemli mimari, yetki ve şema değişiklikleri uygulamadan önce ayrıca kullanıcı onayı ister. Resmî MEGA saha prosedürü, gerçek cihaz kataloğu veya gerçek müşteri/personel verisi varsayılmaz.

[DOMAIN_DECISIONS.md](DOMAIN_DECISIONS.md) DD-01–DD-07 bu modelin ilgili iş kararlarını kesinleştirir. DA-01/DA-02/DA-06/DA-08/DA-11/DA-12'nin kabul edilen kısmı aşağıda güncellenmiştir; kalan teknik alt sorular açıktır. Ortak gösterilebilir fiziksel envanter ile firmaya özel kayıtlar ayrı erişim sınıflarıdır (DD-07); güncel ve izinli tarihsel erişim birbirinin yerine geçmez (DD-02).

PR #7 kapsam notu: [STAKEHOLDER_MODEL.md](STAKEHOLDER_MODEL.md) SV-01–SV-03, DD-01/DA-01, DD-02/DA-02 ve DD-07'nin sağlayıcı bağlamına uygulanabilirliğinin yeniden doğrulama beklediğini kaydeder; önceki kabul metinleri silinmez. Çoklu kuruluş ilişkisi ihtiyacı korunur fakat her bağ uygulama müşterisi/erişimi değildir. DK-01 müşteri bağlamını, DK-02 fiziksel terminali, DK-03 kuruluş ilişkisini anlatır; sağlayıcı bu kavramlardan otomatik müşteri/kullanıcı yapılamaz. İşletmeci/sağlayıcı türleri ve kesin kardinaliteler PA-01/PA-02'de açıktır. İki sağlayıcı DK-13'te iki kurulum üretmez. DD-03–DD-06 doğrudan etkilenmez; diyagram erişim ataması veya kesin müşteri çoğulluğu olarak okunmaz.

Kesinlik gösterimi:

| Gösterim | Anlam |
| --- | --- |
| K — Kullanıcı tarafından belirtilmiş | Kaynak gereksinimler veya bu görevin açık kuralı; uygulanmış özellik ya da tamamlanmış test değildir |
| Ö — Öneri / onay bekliyor | Kavram ayrımı, alan, ilişki, kardinalite veya bütünlük çözümü için taslak öneri |
| B — Belirsiz / bilgi gerekli | Karar için kullanıcı bilgisi gerekir; varsayımla kesinleştirilmez |

Kullanıcı tarafından bildirilen bilgi burada K olarak işaretlenir; önceki taslakların bütünü nihai onaylanmış sayılmaz. Bu görevin A–F başlıkları ek kaynak olarak **Görev A–F** şeklinde anılır. Yeni belge kimlikleri: DK-xx kavram, DR-xx ilişki, DT-xx gelecekteki test, DA-xx açık tasarım kararı. Toplam 17 kavram, 20 ilişki, 24 test senaryosu ve 15 açık karar vardır.

## 2. Domain sınırları ve terimler

Bu taslak envanter ve konum alanını kapsar. Servis talebi, iş emri, ziyaret, bakım, devreye alma ve kullanıcı yetkilendirmesi komşu alanlardır; bunlar için yeni iş akışı veya tam varlık modeli kurulmaz. İleride envantere bağlanmaları ayrı onayla ele alınır. Fiziksel konum ağacı bir erişim rol ağacı değildir.

| Terim | Bu belgedeki anlam |
| --- | --- |
| Firma / kuruluş | Genel kuruluş kimliği ile uygulama müşterisi bağlamı ayrıdır. İşletmeci/sağlayıcı ilişki türü, kullanıcı rolü veya erişim ataması değildir; DD-01 kabul geçmişi ve SV-01 kapsam değerlendirmesi birlikte okunur |
| Terminal | Fiziksel tesis; konum ve kurulumlarla ilişkili olabilir. Çoklu kuruluş bağı birden çok uygulama müşterisi demek değildir; sağlayıcı uygulanabilirliği SV-01/SV-03 kapsamında açık, kullanıcı erişimi ayrıdır |
| Konum | Terminal içinde değişken derinlikte yer tanımı; adres etiketi cihaz kimliği değildir |
| Cihaz kimliği | Fiziksel nesnenin sistem içindeki kalıcı benzersiz tanımı; seri numarası veya konum değildir |
| Yerleşim | Cihazın belirli bir zaman aralığındaki terminal/konum ilişkisi; cihaz kaydından ayrıdır |
| Hareket | Yerleşimdeki değişimin olayı; yaşam döngüsü durum geçişiyle aynı kavram değildir |
| Yazılım ürünü | Kurulabilen MEGA yazılımının katalog kimliği; terminaldeki kopyası değildir |
| Yazılım kurulumu | Bir terminaldeki ürün kurulumunun kimliği; hedef bilgisayar/cihaz henüz bilinmiyor |
| Sürüm gözlemi | Kuruluma ilişkin bildirilen sürüm değeri, bilgi durumu ve dayanağının belirli kaydı |
| Güncelleme | Kurulumla ilgili yazılım değişikliği kaydı; doğrulandığı veya uzaktan yapıldığı anlamına gelmez |
| Geçerlilik zamanı / kayıt zamanı | Olayın sahada etkili olduğu zaman ile sistemde kayda alındığı zaman; birbirinin yerine kullanılmaz |

Konum derinliği, sürüm metni biçimi, üretici/model listesi, cihaz yaşam döngüsü adları ve toplu veri aktarım davranışları kesinleştirilmez. Portalda güncellik MEGA iş kayıtlarının güncelliğidir; sensör, telemetri veya canlı SCADA izlemesi anlamına gelmez.

## 3. Kavram/varlık kataloğu

### 3.1. Alan gösterimi ve ortak yaklaşım

Alanlar kavramsaldır; veri tipi, sütun, anahtar veya saklama teknolojisi tanımlanmaz. **Z**, önerilen modelde zorunlu; **O**, opsiyonel; **B**, bilinmeyen/doğrulanmamış bilgiye izin verilmesi veya zorunluluğu için karar gerektiren alan anlamındadır. Z işareti, kullanıcı açıkça zorunlu demedikçe Ö statüsündedir. Özellikle kalıcı ve benzersiz cihaz kimliği K'dır (Görev D). Diğer kavramların sistem kimliğiyle ayırt edilmesi Ö'dür.

Gerçek değer yokken uydurma metin, sahte seri numarası veya tahmini tarih kullanılmaz. Seri için bilinmiyor/mevcut değil ayrımı DD-03 ile kabul edilmiştir; diğer alanlarda değer/bilgi durumu ayrımı ve zorunluluklar DA-03/DA-06'da açık kalır. Yazılımın üç doğrulama durumu ve DD-06 doğrulama koşulları bölüm 9'dadır.

### 3.2. Katalog

Katalogdaki alanlar/temsil biçimleri aksi belirtilmedikçe Ö'dür; DD kararına bağlı kabul edilmiş K sınırları ayrıca işaretlidir. Kalan açık ayrıntılar B'dir. Müşteri/terminal izolasyonu, DD-07 ortak fiziksel görünüm ve iç not yasağı birlikte uygulanır.

| Kavram ID / ad | Amaç ve ilişkiler | Önerilen temel alanlar ve bilgi durumu | Kaynak / onay bekleyen kural | Veri güvenliği sınırı |
| --- | --- | --- | --- | --- |
| DK-01 — Müşteri firma / kuruluş | Müşteri kimliğini taşır; DK-03 üzerinden terminallerle ilişkilendirilir | Sistem kimliği Z; görünen ad Z önerisi; ticari kod O/B; ilişki etkinliği B | F-004, Q-02; zorunlu alanlar ve ad/kod benzersizliği DA-03 | Firma kaydı fiziksel terminal ilişkisi nedeniyle tüm kullanıcılara açılmaz; müşteri kullanıcıları başka firmayı göremez |
| DK-02 — Terminal | Konumların ve kurulumların bağlamıdır; firma ilişkisi DK-03'ten ayrıdır | Sistem kimliği Z; ad Z önerisi; operasyon kodu O/B; ilişki geçmişi DK-03 | F-005, DD-01; aynı anda çoklu firma kabul; diğer alanlar DA-03 | Terminal kimliği erişim kanıtı değildir; DD-07 ortak fiziksel görünüm özel kayıtları açmaz |
| DK-03 — Firma–terminal ilişkisi | Çoklu aktif firma bağı ve dönemleri; kullanıcı ataması değildir | İlişki kimliği, firma ve terminal Z önerisi; ilişki niteliği B; dönem alanlarının yöntemi B | DD-01/DD-02; ilişki türü ve tarihsel sahiplik teknik ayrıntıları DA-01/DA-02 | Ayrılık güncel erişimi kapatır; yalnız kendi izinli tarihsel kaydı okunabilir; diğer firmanın özel kaydı açılmaz |
| DK-04 — Konum | Terminal içindeki yer ağacı; aynı kavrama üst konum bağı | Kimlik, terminal ve ad Z önerisi; üst konum kökte yok O; konum kodu O/B; ad/üst konum değişiklik geçmişi önerisi | F-006, Q-03; döngü/taşıma, yeniden adlandırma ve arşivleme DA-04/DA-05 | Üst ve alt aynı terminal bağlamında olmalı; yol çıktısı kapsam dışı konumları sızdırmamalı |
| DK-05 — Fiziksel cihaz kimliği | Aynı fiziksel nesneyi yer değişse de tanımlar; DK-09/DK-10/DK-11 geçmişleri ayrıdır | Kalıcı benzersiz cihaz kimliği Z/K; seri O, bilinmiyor/mevcut değil desteklenir K; diğer alanlar B | F-007, DD-03; tekrarda uyarı, otomatik birleştirme/engel yok; güvenli yöntem DA-06 | Uyarı gizli müşterinin cihaz kimliğini/varlığını sızdıramaz; DD-07 okuma bütün geçmişi açmaz |
| DK-06 — Cihaz türü | Cihaz sınıflaması; bir tür farklı cihazlarda kullanılabilir | Tür kimliği/adı Z önerisi; açıklama O; sınıflama dayanağı O/B | F-007; gerçek tür kataloğu ve katalog yönetimi DA-07 | Katalog paylaşımı onaylanmadan başka müşterinin cihaz sayısı/varlığı çıkarılamaz |
| DK-07 — Üretici | Üretici bilgisini cihazdan ve modelden ayrı tanımlar | Kimlik/ad Z önerisi; kaynak O/B; doğrulama bilgisi O/B | F-007; üretici listesi ve ad eşleştirmeleri DA-07 | Gerçek şirket listesi uydurulmaz; referans kayıtları müşteri envanterini açmaz |
| DK-08 — Cihaz modeli | Üreticinin model tanımı; DK-05 için isteğe bağlı referans | Kimlik/model adı Z önerisi; üretici bağı B; kaynak/doğrulama O/B | F-007; üretici–model uyumu ve bilinmeyen üretici DA-07 | Kullanıcı gönderdiği model/üretici ID'siyle yetkisiz kataloğa veya cihaza erişemez |
| DK-09 — Cihaz yerleşimi | Cihazın dönemlerini tutar; aynı anda en fazla bir aktif kurulum konumu K | Kimlik ve cihaz Z önerisi; terminal/konum B; başlangıç/bitiş O/B; bilgi durumu ve kayıt zamanı Z önerisi; kayıt yapan O/B | F-008/F-010, DD-04; söküm/depo/bilinmeyen yer kabul; süreç ve güvenli kayıt DA-08/DA-09/DA-10 | Bilinen konum kendi terminaline uymalı; terminal bilinmiyorsa müşteriye varsayılan kapsam atanmaz |
| DK-10 — Cihaz hareketi | Yerleşim değişikliğini açıklayan olay; cihaz kimliği korunur | Kimlik/cihaz Z önerisi; önceki ve sonraki yerleşim O/B; olay zamanı O/B; kayıt zamanı Z önerisi; işlemi yapan ve kaynak O/B | F-010, Görev D; tarih/yapan zorunluluğu ve geçmiş veri kaydı DA-09/DA-12 | Kaynak ve hedef kapsamı ayrı denetlenir; önceki müşterinin ayrıntıları hedefe otomatik aktarılmaz |
| DK-11 — Cihaz durum geçmişi | Yaşam döngüsü durum değişikliklerini konumdan ayrı korur | Kimlik/cihaz Z önerisi; önceki/yeni durum B; geçerlilik zamanı O/B; kayıt zamanı Z önerisi; yapan/dayanak O/B | F-009, Q-05; durum adları, hurda ve geçiş kuralları DA-09 | Durum bilgisi ve geçmiş alanları kayıt kapsamına göre açılır; taşıma yetkisi durum değiştirme yetkisi değildir |
| DK-12 — Yazılım ürün kataloğu | MEGA yazılım ürününün kalıcı katalog tanımı; DK-13 kurulumu değildir | Kimlik/ad Z önerisi; ürün kodu O/B; açıklama O | F-011, F-012; katalog yönetimi ve ürün kimliği DA-11 | Ürün katalog erişimi hangi terminalde kurulduğunu açıklamaz; paylaşım kapsamı DA-07 |
| DK-13 — Terminal yazılım kurulumu | Aynı terminal/üründeki her bağımsız kurulum DK-14/DK-15 geçmişinin sahibidir | Kalıcı kurulum kimliği Z/K; ürün/terminal Z önerisi; tarih/etiket O/B; bilinmeyen hedef bilgisayar/cihaz uydurulmaz | F-011/F-012, DD-05; çoklu kurulum kabul; ayırt edici alanlar DA-11 | Bir kurulumdaki değişiklik diğerini değiştirmez; terminal kapsamı ayrıca denetlenir |
| DK-14 — Sürüm gözlemi ve doğrulama durumu | Kuruluma ait sürüm değeri ve kesinlik bilgisini geçmişte korur | Kimlik/kurulum Z önerisi; sürüm O/B; üç bilgi durumu Z; gözlem zamanı O/B; kayıt zamanı Z önerisi; doğrulandı işleminde doğrulayan/zaman/dayanak izlenebilirliği Z/K | F-013/F-014, DD-06; uygun yöntem/kanıt ve izin adı DA-12'de açık | Yalnız açık işlem/terminal yetkili MEGA personeli doğrular; müşteri bildirimi doğrulanmadı kalır |
| DK-15 — Yazılım güncelleme / sürüm değişikliği olayı | Kurulumdaki değişimi, önceki ve sonraki sürüm gözlemleriyle ilişkilendirir | Kimlik/kurulum Z önerisi; önceki/sonraki gözlem O/B; olay tarihi O/B; kayıt zamanı Z önerisi; yapan ve dayanak O/B | F-014; bilinmeyen eski sürüm ve başarısız güncelleme alanları DA-12 | Güncelleme kaydı doğrulama kanıtı değildir; tüm referanslar aynı kuruluma ait olmalı |
| DK-16 — Veri kaynağı | Bir bilginin nereden geldiğini tanımlar; doğruluğu tek başına kanıtlamaz | Kimlik/kaynak açıklaması Z önerisi; kaynak türü O/B; bildiren/kaydeden referansı O/B | Görev A/E; kaynak sınıfları ve katalog/olay ayrıntısı DA-12/DA-15 | Kaynakta parola, gizli şirket bilgisi veya gereksiz kişisel veri tutulmaz; erişim ayrıca sınırlanır |
| DK-17 — Doğrulama kanıtı | İddianın dayanağı; DK-16 ve gözlemle ilişkilendirilebilir | Kimlik/dayanak açıklaması Z önerisi; kaynak/referans O/B; görünürlük Z önerisi; sürüm doğrulamasının yapan/zaman/dayanağı DK-14'te Z/K | DD-06; uygun kanıt türü, dosya/referans ve saklama DA-12/DA-15 | Kanıt varlığı otomatik doğrulama değildir; gizli kanıt DD-07 ortak fiziksel görünüme katılmaz |

Geçmiş, kaynak ve kanıt bağlantıları yalnız sürüm için değil cihaz ve ilişki iddiaları için de kullanılabilir (Ö). Bu taslak bunları her kayıt için zorunlu yapmaz. Konum ad/üst bağ değişiklikleri DK-04'ün tarihçesi, firma bağları DK-03 dönemleri içinde ele alınır; ayrı fiziksel geçmiş tabloları seçilmez.

## 4. Varlıklar arası ilişkiler ve önerilen kardinaliteler

**Bütün sayılar kavramsal Ö'dür; iş gereksiniminde açıkça bildirilen çoğulluk dışında nihai kardinalite değildir.** 0..N yok veya çok; 0..1 yok veya bir; 1 kayıtlı bir ilişkinin ilgili ucunu ifade eder. Taslak/eksik kayıt kabulü ve etkin dönem sınırları DA kararlarına bağlıdır. Bir dönem için üst sınır ile tüm tarih boyunca kayıt sayısı farklıdır.

| İlişki ID | İlişki | Önerilen uç sayıları / kısıt | Kesinlik ve açık karar |
| --- | --- | --- | --- |
| DR-01 | Firma → firma–terminal bağı | Firma başına tarihsel 0..N bağ; her kayıtlı bağda 1 firma | Bir firmanın çok terminali olabilir K; taslak firmanın alt sınırı Ö, DA-01 |
| DR-02 | Terminal → firma–terminal bağı | Terminal başına tarihsel 0..N bağ; her kayıtlı bağda 1 terminal | Aynı anda çoklu firma DD-01 ile kabul; dönem/sahiplik yöntemi DA-01/DA-02 açık |
| DR-03 | Terminal → konum | Terminal başına 0..N konum; kayıtlı her konumda 1 terminal önerisi | F-006; kök konum sayısı ve taslak kayıt DA-04 |
| DR-04 | Üst konum → alt konum | Üst başına 0..N alt; alt başına kökte 0, diğerinde 1 üst | Aynı terminal içinde değişken derinlik; ağaç önerisi DA-04 |
| DR-05 | Tür → cihaz | Tür başına 0..N cihaz; cihaz başına 0..1 tür | Bilinmeyen tür ve birden çok sınıflama ihtiyacı DA-06/DA-07 |
| DR-06 | Üretici → model | Üretici başına 0..N model; model başına 0..1 üretici | Bilinmeyen üreticili modelin kabulü DA-07 |
| DR-07 | Model → cihaz | Model başına 0..N cihaz; cihaz başına 0..1 model | Kesin model bilinmeyebilir; DA-07 |
| DR-08 | Üretici → cihaz | Üretici başına 0..N cihaz; cihaz başına 0..1 üretici | Model yokken üretici bilinebilir; modelle çelişki çözümü DA-07 |
| DR-09 | Cihaz → yerleşim | Cihaz başına tarihsel 0..N yerleşim; her yerleşimde 1 cihaz | Aynı anda en çok bir aktif kurulum konumu DD-04 ile kabul; dönem yöntemi DA-08 açık |
| DR-10 | Terminal → yerleşim | Terminal başına 0..N yerleşim; yerleşimde 0..1 bilinen terminal | Bilinmeyen terminalin güvenli kayıt bağlamı DA-10 |
| DR-11 | Konum → yerleşim | Konum başına 0..N yerleşim; yerleşimde 0..1 bilinen konum | Konum varsa DR-10 terminaliyle aynı olmalı; DA-08/DA-10 |
| DR-12 | Cihaz → hareket | Cihaz başına 0..N hareket; her harekette 1 cihaz | Önceki ve sonraki yerleşim ayrı ayrı 0..1; ikisi varsa aynı cihaz; DA-09 |
| DR-13 | Cihaz → durum geçmişi | Cihaz başına 0..N durum olayı; her olayda 1 cihaz | Durum ve konum tarihçesi bağımsız; DA-09 |
| DR-14 | Ürün → yazılım kurulumu | Ürün başına 0..N kurulum; kayıtlı her kurulumda 1 ürün | F-011/F-012, DD-05; aynı ürün-terminalde çoklu bağımsız kurulum kabul; diğer alanlar DA-11 açık |
| DR-15 | Terminal → yazılım kurulumu | Terminal başına 0..N kurulum; kayıtlı her kurulumda 1 terminal | Ürünle çift benzersizliği seçilmez; DA-11 |
| DR-16 | Kurulum → sürüm gözlemi | Kurulum başına 0..N gözlem; her gözlemde 1 kurulum | Mevcut gözlemin seçimi ve bilinmeyen ilk kayıt DA-12 |
| DR-17 | Kurulum → güncelleme olayı | Kurulum başına 0..N olay; her olayda 1 kurulum | Eski/yeni gözlem ayrı ayrı 0..1; başka kuruluma bağlanamaz; DA-12 |
| DR-18 | Kaynak → kanıt | Kaynak başına 0..N kanıt; kanıtta 0..1 tanımlı kaynak | Kaynağı eksik eski kanıt ve kaynak zorunluluğu DA-12/DA-15 |
| DR-19 | Sürüm gözlemi ↔ kanıt | Her yönde 0..N bağlantı önerisi | Çoklu kanıt/çoklu iddia ve doğrulama yeterliliği DA-12/DA-15 |
| DR-20 | Kaynak → sürüm gözlemi | Kaynak başına 0..N gözlem; gözlemde 0..1 tanımlı kaynak | İlk beyanın kaynağı kanıtla aynı olmak zorunda varsayılmaz; DA-12 |

DR-12/DR-17 olay uçları bölüm 5'te ayrıca gösterilir. Kaynak/kanıtın başka iddialarda yeniden kullanılması genişletme önerisidir; bu sürümde sayısal ilişki kısıtı belirlenmemiştir. Kullanıcı, rol, izin ve erişim atamaları bu 20 envanter ilişkisinin parçası değildir.

## 5. Kavramsal ilişki diyagramı

Diyagramdaki oklar kavramsal temsil önerisidir; sayılar tarihsel kayıt sayısıdır. Çoklu aktif firma DD-01, tek aktif fiziksel konum DD-04, aynı terminal/üründe çoklu kurulum DD-05 ile kabul edilmiştir. Diğer kardinalite ayrıntıları Ö'dür. DR-12/DR-17 olay uçları ana ilişkinin ayrıntısıdır. Ok yetki vermez; fiziksel tablo seçilmez.

```mermaid
flowchart TB
  firma["DK-01 Firma"] -->|"DR-01: tarihsel 0..N bağ"| bag["DK-03 Firma-terminal bağı"]
  terminal["DK-02 Terminal"] -->|"DR-02: tarihsel 0..N bağ"| bag
  terminal -->|"DR-03: 0..N konum"| konum["DK-04 Konum"]
  konum -->|"DR-04: 0..N alt; 0..1 üst"| konum
  tur["DK-06 Cihaz türü"] -->|"DR-05: 0..N cihaz; cihazda 0..1 tür"| cihaz["DK-05 Cihaz kimliği"]
  uretici["DK-07 Üretici"] -->|"DR-06: 0..N model; modelde 0..1 üretici"| model["DK-08 Model"]
  model -->|"DR-07: 0..N cihaz; cihazda 0..1 model"| cihaz
  uretici -->|"DR-08: 0..N cihaz; cihazda 0..1 üretici"| cihaz
  cihaz -->|"DR-09: tarihsel 0..N"| yerlesim["DK-09 Yerleşim"]
  terminal -->|"DR-10: 0..N; yerleşimde 0..1 terminal"| yerlesim
  konum -->|"DR-11: 0..N; yerleşimde 0..1 konum"| yerlesim
  cihaz -->|"DR-12: 0..N"| hareket["DK-10 Hareket"]
  hareket -->|"DR-12 ayrıntısı: önceki 0..1"| yerlesim
  hareket -->|"DR-12 ayrıntısı: sonraki 0..1"| yerlesim
  cihaz -->|"DR-13: 0..N"| durum["DK-11 Durum geçmişi"]
  urun["DK-12 Yazılım ürünü"] -->|"DR-14: 0..N kurulum"| kurulum["DK-13 Yazılım kurulumu"]
  terminal -->|"DR-15: 0..N kurulum"| kurulum
  kurulum -->|"DR-16: 0..N"| gozlem["DK-14 Sürüm gözlemi"]
  kurulum -->|"DR-17: 0..N"| guncelleme["DK-15 Güncelleme olayı"]
  guncelleme -->|"DR-17 ayrıntısı: önceki 0..1"| gozlem
  guncelleme -->|"DR-17 ayrıntısı: sonraki 0..1"| gozlem
  kaynak["DK-16 Veri kaynağı"] -->|"DR-18: 0..N; kanıtta 0..1 kaynak"| kanit["DK-17 Doğrulama kanıtı"]
  gozlem <-->|"DR-19: her yönde 0..N"| kanit
  kaynak -->|"DR-20: 0..N; gözlemde 0..1 kaynak"| gozlem
```

Hedefteki kaydın 1 kaynak kayda bağlanmasının önerildiği DR-01/DR-02/DR-03/DR-09/DR-12–DR-17 ayrıntıları tabloda yazılıdır. DR-04 öz ilişkisi, her düğümün kendini üst seçebileceği anlamına gelmez; bu ilişki farklı konumlar arasında değerlendirilir, döngü engeli bölüm 7'dedir.

## 6. Müşteri–terminal ilişkisi ve yetki kapsamının ayrımı

**K:** Bir firma birden fazla terminalle, bir terminal de aynı anda birden fazla firmayla ilişkili olabilir (DD-01). DK-03 bu iş kuralının kavramsal temsil önerisidir; teknik şema seçimi değildir.

| Alternatif | İlişki yorumu | Model ve güvenlik etkisi |
| --- | --- | --- |
| Çoklu etkin firma — kabul edildi | Terminal aynı anda birden fazla firmayla ilişkili olabilir | DD-07 gösterilebilir fiziksel envanteri ortak okuyabilirler; özel kayıtlar firma sınırında kalır |
| Ayrılma sonrası erişim — kabul edildi | Güncel terminal verisi kapanır; kendi izinli tarihsel kayıtları ayrı okunabilir | DD-02 sahiplik + ayrıca görüntüleme yetkisi gerekir; teknik dönem/sahiplik DA-02'de açık |
| İlişki niteliği — açık | Sahiplik/işletim gibi gerçek türler henüz belirlenmedi | Türlerin teknik temsil/yönetimi DA-01 kapsamında açık; erişim rolüyle eşitlenmez |

Firma–terminal bağı kullanıcı ataması değildir. AM-01/AM-02 müdür/çalışan kendi terminalini, gelecekte AM-04 firma üst yöneticisi kendi firmasının yetkili terminallerini görür. Aktif ilişki ve terminal/görüntüleme yetkisiyle ortak gösterilebilir fiziksel envanter okunur (DD-07); başka firmanın özel talebi, gizli kanıtı veya MEGA iç notu açılmaz. Okuma düzenleme değildir; bütün cihaz geçmişi veya yazılım kayıtları otomatik paylaşılmaz.

MEGA personelinin müşteri/terminal kapsamı ayrıca atanır; IP-01/IP-02 okuma ile IP-20 envanter düzenleme ayrı adaylardır. Sistem yöneticiliği otomatik müşteri veri erişimi değildir. Rol, izin, fiziksel konum ve firma–terminal ilişkisi birbirinin yerine geçmez. İş ataması da erişim ataması değildir; IK-02 açık kalır. İç personelin tüm terminallere erişimi, iç not rolleri ve çoklu rol birleşimi IK-01/IK-03/IK-05 kapsamında onay bekler.

DD-02 gereği firma ayrılınca güncel terminal/envanter erişimi kapanır; geçmişte kendi firmasına ait ve ayrıca görüntülemeye yetkili kayıtlar okunabilir. Başka firmanın özel geçmişi açılmaz. Sahiplik, dönem sınırı ve devam eden işlem yöntemi DA-02/DA-14'te açıktır; eski oturum bu sınırı aşamaz. Tarihsel erişim güncel erişim yerine kullanılamaz.

## 7. Terminal konum hiyerarşisi

**K:** Konumlar sabit katman sayısına veya zorunlu katman adlarına bağlanmaz. Sentetik örnek: **Terminal A > Dolum Sahası > Dolum Adası 1 > Pano 1**. Aynı terminalde **Terminal A > Depo Alanı** gibi daha kısa bir dal bulunabilir. Terminal bir konum düğümüyle aynı kavram değildir; kök konumun üst bağı yoktur.

**Ö:** DK-04 bir üst konum referansı üzerinden ağaç kurar; terminalde birden fazla kök bulunabilmesi değerlendirilir. Her alt konumun en fazla bir üstü olması ve üstünün aynı terminalde olması önerilir. Sabit iş derinliği konmaz; pratik hacim, işlem sınırları ve güvenli görüntüleme ölçütleri DA-04 ile belirlenir.

| Risk | Önerilen koruma ve karar |
| --- | --- |
| Kendisini veya altını üst seçerek döngü | Kendine/altına bağlama ve dolaylı döngü reddi; eşzamanlı yeniden bağlama da doğrulanmalı (DA-04) |
| Başka terminalin konumunu üst seçme | Terminal dışı üst/alt ilişkisi kabul edilmez; ID yerine gerçek bağ kontrol edilir |
| Ad değiştirilince eski yerin yanlış yorumlanması | Kimliği sabit tutma; eski olayda kullanılan ad/yolun tarihsel görünümünü koruma önerisi (DA-05) |
| Bir alt ağacın başka yere bağlanması | Cihazları fiziksel olarak taşımakla ağaç düzenlemesini ayır; geçmiş yolun korunması ve alt kayıt etkileri onaylanmalı (DA-04/DA-05) |
| Konumu silip bağlı cihaz/geçmişi kaybetme | Silme/arşivleme kararı olmadan otomatik silme veya zincirleme geçmiş kaybı yok (DA-13) |

Konum adının benzersizliği terminal genelinde mi, aynı üst altında mı, yoksa kodla mı sağlanacak bilinmiyor. Aynı adlı iki konumun aynı fiziksel yer olduğu varsayılmaz. Ad düzeltme, hiyerarşi düzeltme ve gerçek fiziksel taşımanın hangi tarihçeleri üreteceği DA-05 ile onaylanır.

## 8. Fiziksel cihaz kimliği, yerleşimi ve geçmişi

### 8.1. Kimlik ve referans bilgileri

**K:** DD-03 gereği kalıcı sistem kimliği seriden bağımsızdır. Seri opsiyoneldir; bilinmiyor/mevcut değil desteklenir. Tekrarda uyarı verilir, otomatik birleştirme veya sırf tekrar nedeniyle kayıt engeli olmaz. Uyarı başka müşterinin gizli cihaz kimliğini/varlığını sızdıramaz; güvenli yöntem DA-06'da açıktır. Taşımada kimlik korunur; sahte seri/cihaz üretilmez.

Tür/üretici/model gerçek saha listeleri bilinmiyor. Üretici bilinirken model bilinmeyebilir; model seçildiğinde ayrıca bildirilen üreticiyle çelişki olasılığı kontrol edilmelidir. Serbest metin, kontrollü katalog veya inceleme bekleyen kayıt alternatifleri DA-07'de değerlendirilir. Burada gerçek marka veya model adı verilmez.

### 8.2. Mevcut yerleşim ve hareket

**Ö:** Cihaz bir kimlik olarak kalır; yerleşim dönemleri ayrı tutulur. Mevcut görünüm, onaylanmış zaman ve bilgi durumuna göre geçerli yerleşimi gösterir. Bilinmeyen konum, bilinen terminal içinde konumun eksik olması veya terminalin de bilinmemesi olarak ayrı değerlendirilebilir; güvenli kayıt bağlamı DA-10'a bağlıdır. Terminali bilinmeyen kayda son bilinen terminalden otomatik müşteri erişimi verilmez.

Bilinen bir konum seçilmişse terminali de o konumun gerçek ilişkisinden doğrulanır; farklı terminal ID'si veya belirsiz terminal beyanıyla bu ilişki atlanamaz. Konumun bilinmemesi ise bilinen terminal bilgisini kaybetmeyi gerektirmez.

Taşıma örneğinde aynı cihaz için önceki yerleşim, yeni yerleşim ve hareketin dayanağı korunur. Hareket tarihi ile sistem kayıt zamanı ayrılır. Yeni kaydedilmiş eski bir olayın fiziksel tarihi bilinmiyorsa kayıt zamanı olay tarihi diye gösterilmez. Kullanıcının bildirdiği işlemi yapan ile veriyi sisteme kaydeden gerekirse ayrıştırılır; zorunluluklar DA-09/DA-12 ile onaylanır.

**K:** DD-04 gereği cihazın aynı anda en fazla bir aktif kurulum konumu vardır; çakışan yerleşimler eşzamanlı işlemlerde de kabul edilmez. Tarihsel 0..N yerleşim bu sınırla çelişmez. Etkin dönemlerin teknik hesabı, yarış ve geriye dönük düzeltmeler DA-08'de açıktır.

Sökülmüş, depoda veya konumu bilinmeyen cihaz olasılıkları DD-04 ile kabul edilmiştir; durum kodları, hurda ve resmî işlem adımları DA-09'da açıktır. Terminali bilinmeyen cihazın güvenli prosedürü DA-10, çapraz müşteri taşıması ve geçmiş görünürlüğü DA-14 kararıdır. Taşıma erişim ataması sağlamaz.

### 8.3. Konum, durum ve düzeltme tarihçeleri

DK-10 konum değişikliğini; DK-11 yaşam döngüsü durum değişikliğini anlatır. Cihazın yerinin değişmesi otomatik olarak hurdaya ayrıldığı, kullanım dışı olduğu veya bakıma alındığı anlamına gelmez. Durum adları ve geçişleri Q-05 ile onaylanır.

Yanlış konum kaydını düzeltmek, cihazı gerçekten taşımak değildir. Öneri: önceki bilgiyi ve düzeltme gerekçesini kaybetmeyen revizyon bağlantısı kullanmak; kaydın hem olay zamanını hem kaydedilme zamanını açıklayabilmek. Tam teknik mekanizma, geçmişi kimin düzelteceği, neyin müşteriye görüneceği ve silme/arşivleme DA-13 ile kararlaştırılır. Tüm alanları sessizce üzerine yazmak veya bütün geçmişi herkesle paylaşmak kabul edilmiş yöntem değildir.

## 9. Yazılım ürünleri, kurulumlar, sürüm ve doğrulama geçmişi

DK-12 ürün, DK-13 bağımsız kurulum kimliğidir. DD-05 gereği aynı terminalde aynı ürünün birden fazla kurulumu olabilir; her kurulumun kalıcı kimliği, sürüm gözlemleri ve güncelleme geçmişi ayrıdır. Birini güncellemek diğerini değiştirmez. Kurulum etiketi/ayırt edici alanlar DA-11'de açıktır; bilinmeyen hedef bilgisayar/cihaz uydurulmaz.

### 9.1. Sürüm bilgisinin kesinliği

| Bilgi durumu | Anlam ve örnek | Yanlış çıkarıma karşı sınır |
| --- | --- | --- |
| Bilinmiyor | Kurulum kaydı var, güvenilir biçimde bildirilecek sürüm değeri yok | Sahte sürüm veya boşluğu dolduran “son sürüm” üretilmez |
| Doğrulanmadı | Bir sürüm değeri bildirilmiş, fakat onaylı yöntemle teyit edilmemiş | Bildirim, güncelleme kaydı veya kaynak bulunması tek başına doğrulama değildir |
| Doğrulandı | DD-06 gereği ilgili işlem ve terminale açık yetkili MEGA personelince uygun dayanakla teyit edilmiş | Doğrulayan, zaman ve dayanak izlenebilirliği zorunlu; yöntem/kanıt yeterliliği Q-06/DA-12'de açık; müşteri veya otomatik işlem doğrulama yapamaz |

Bu üç durum K'dır; durumlar arasında izin verilen tüm geçişler veya zorunlu iş akışı bu tabloda belirlenmez. Örneğin bilginin sonradan şüpheli hale gelmesi ve yeniden teyit süreci DA-12 kararıdır. Belirli bir sürüm numarası biçimi veya anlamsal sürümleme zorunluluğu seçilmez.

### 9.2. Geçmişi koruma önerisi

Yeni sürüm değeri veya doğrulama iddiası geldiğinde önceki DK-14 gözlemi kaybolmadan yeni bilgiyle ilişkilendirilsin. Sürüm değeri aynı kalsa bile doğrulama dayanağı veya durumu değişmişse önceki iddia izlenebilir olsun. Güncel gözlemi seçme yöntemi, geriye dönük bildirim, çelişen kaynak ve eşzamanlı kayıt kuralları DA-12 ile onaylansın. Son kaydedilen bilgi her zaman sahadaki en yeni sürüm kabul edilmesin.

DK-15 güncelleme olayı önceki/sonraki gözleme bağlanabilir; bilinmeyen eski sürüm bağlantı zorunluluğuyla uydurulmaz. Güncellemenin kayda alınması sürümü otomatik doğrulamaz. Yazılımın kurulu olduğu bilgisayar, fiziksel cihaz veya sunucu hakkında kanıt yoktur; DK-13 ile DK-05 arasında zorunlu bağ kurulmaz. Otomatik sürüm keşfi, uzaktan güncelleme veya Azure DevOps entegrasyonu varmış gibi davranılmaz.

### 9.3. Kaynak ve kanıt

DK-16 kaynağı, DK-17 dayanağı anlatır; yalnız bir kaynak/kanıt bağlantısı sürümü doğrulamaz. DD-06 doğrulayan/zaman/dayanak izlenebilirliğini zorunlu kılar; uygun yöntem, kanıt yeterliliği ve diğer alanlar Q-06/DA-12'de açıktır. Müşteri bildirimi teyit olmadan doğrulanmadı kalır; güncelleme veya otomatik işlem doğrulama değildir. Dosya saklama, üretim kişisel veri kapsamı ve entegrasyon bu kararla onaylanmaz.

Kanıt farklı iddialara bağlanacaksa her bağlantının kendi müşteri/terminal ve görünürlük denetimi gerekir. Başka firmaya ait kanıtı bağlantı ID'siyle okumak mümkün olmamalıdır. Aynı kaynağa başvurulması iki terminali veya müşteriyi aynı erişim alanına sokmaz (DA-15).

## 10. Veri bütünlüğü ve güvenlik kuralları

| Başlık | Korunacak sınır ve önerilen doğrulama |
| --- | --- |
| Sunucu yetkilendirmesi — K | Kullanıcı, işlem izni, müşteri/terminal kapsamı ve kaynak ilişkisi birlikte denetlenir; istemci ID'leri tek başına güvenilir değildir (F-001–F-003, AM-07) |
| Üst/alt kapsam uyumu — K | Konum-terminal, yerleşim-konum, yazılım kurulum-terminal ve gözlem-kurulum bağları kapsam dışı kaynakla kurulamaz |
| Müşteri görünürlüğü — K | Müşteri rolleri MEGA iç notlarını göremez; kanıt, geçmiş, hata veya katalog bağlantısından dolaylı sızıntı olmaz (F-026, AM-06) |
| İç erişim — K/Ö | MEGA personelinin kapsamı ayrıca atanması ve iç nota ayrıca yetki gerekmesi K'dır; IP-12/IP-13/IP-20 bu ihtiyaçların onay bekleyen izin adaylarıdır, birbirini veya kapsamı sağlamaz |
| Kimlik ve zaman — K/Ö | Cihaz kimliği kalıcıdır K; olay zamanı/kayıt zamanı ve revizyon bağlantılarıyla geçmişi açıklama yaklaşımı Ö, DA-08/DA-12/DA-13 |
| Tutarlılık — K/Ö | Çakışan aktif fiziksel yerleşim DD-04 gereği kabul edilmez K; dönem yöntemi DA-08 açık. Döngü/üretici-model ve başka kurulum gözlemi bağlantısı korumalarının ayrıntıları DA-04/DA-07/DA-12 ile onaylanır Ö |
| Eşzamanlılık — Ö | Taşıma, üst konum değişimi ve sürüm iddialarında sessiz bilgi kaybı yerine çelişki görünür olsun; tutarlılık mekanizması seçilmedi |
| Bilinmeyen veriler — K | Eksik sürüm, seri, konum veya tarih varsayımla kesin bilgiye çevrilmez; alan zorunlulukları DA kararlarıyla netleşir |
| Silme/düzeltme/arşivleme — B | Otomatik zincirleme silme, sessiz tarihçe düzeltme veya arşivlenince yetki değişmesi varsayılmaz; DA-13 ve ön onay gerekir |
| Geçmiş ve devir — K/B | DD-02: ayrılan firma güncel veriyi göremez; kendi izinli tarihsel kaydını görebilir. DD-07 ortak güncel fiziksel okuma özel servis/kanıt/iç not veya bütün geçmişi açmaz; teknik sahiplik/dönem DA-02/DA-14 açık |
| Denetim — K/Ö | Kritik değişiklikler izlenebilir olmalı; yapan, zaman, hedef, önceki/sonraki bilgi ve gerekçe önerisi kaynakların Q-17/IK-10 kararlarıyla uyumlu netleştirilir |
| Depo, örnek, geliştirme ve demo verileri — K | GitHub deposunda, kaynak kodunda, Git geçmişinde, dokümantasyon örneklerinde, geliştirme ortamındaki sentetik testlerde ve demolarda gerçek müşteri/personel verileri veya şirket sırları kullanılmaz; yalnız sentetik veriler kullanılır |
| Gerçek uygulamada iş verileri — K/B | Gelecekteki gerçek uygulamada yetkili iş süreçleri için gerekli müşteri, terminal, cihaz ve kullanıcı bilgileri güvenli şekilde işlenebilir. Bu ifade belirli veri alanlarını, erişim haklarını veya saklama politikasını onaylamaz; üretim kapsamı DA-15 ile kararlaştırılır |
| Denetimde gerekli bilgiler — K/B | Gerekli ve uygun kullanıcı/işlem kimlikleri, zaman ve değişiklik bilgileri denetim kayıtlarında tutulabilir. Kayıtlar erişim yetkisi, veri minimizasyonu, saklama ve gizlilik kurallarına tabidir; kesin alanlar ve kurallar DA-15, Q-17 ve IK-10 kapsamında açık karardır |
| Denetimde tutulmayacak içerik — K | Parolalar, API anahtarları, oturum sırları ve gereksiz hassas içerikler denetim kayıtlarında tutulmaz; gerekli kimlik ve işlem izlenebilirliği bu sırların kaydedilmesini gerektirmez |

Yetkisiz alan ekleme (`internalNote`, `internalOnly`, `role` vb.) kapsam veya görünürlük değiştiremez; ret/yok sayma ve hata biçimi AK-12/IK-12 kararıdır. Geçmişi düzeltme izni, yıkıcı silme yetkisi değildir. Fiziksel kimliğin tüm sistemde benzersiz olması kullanıcıya tüm sistemde arama/erişim yetkisi vermez; kimlik çakışma yanıtları da müşteri verisi sızdırmamalıdır.

## 11. Sentetik örnek kullanım senaryoları

Tüm ad, sürüm ve kimlikler yalnız örnektir; gerçek müşteri, cihaz veya MEGA ürün listesi değildir. Senaryoların izinli adımları için ilgili rol/işlem/kapsam onayı ve test hazırlığı gerektiği varsayılır; bu belge yeni rol ataması yapmaz.

| Örnek | Akış | Korunacak sonuç / açık karar |
| --- | --- | --- |
| Değişken derinlik | Firma Örnek A'nın Terminal A'sında Dolum Sahası > Dolum Adası 1 > Pano 1 ve ayrı Depo Alanı dalı tanımlanır | Dallar farklı derinliktedir; fiziksel konum rol veya erişim ataması değildir |
| Seri bilinmeyen cihaz | Cihaz Örnek-001 kalıcı sistem kimliğiyle kaydedilir; seri, üretici/model bilinmiyor olarak ele alınır | Seri opsiyonelliği ve bilgi durumları DD-03 ile kabul; diğer alanlar DA-06/DA-07 açık; sahte seri/marka üretilmez |
| Aynı terminal içinde taşıma | Cihaz Örnek-001 Pano 1'den Pano 2'ye taşınır | Cihaz kimliği değişmez; önceki ve sonraki yerleşim ve olay kaynağı korunur; durum otomatik değişmez |
| İki terminalde yazılım | Ürün Örnek-Y için Terminal A ve Terminal B'de ayrı kurulum kayıtları vardır | Bir kurulum diğerini değiştirmez; DD-05 aynı terminalde de çoklu bağımsız kurulumu kabul eder; diğer alanlar DA-11 açık |
| Sürümün öğrenilmesi | Terminal A kurulumu bilinmiyor; sonra “sürüm-a” bildirilir, daha sonra onaylı yöntemle teyit edilir | Bilinmiyor/doğrulanmadı/doğrulandı kayıtları ayırt edilir; yöntem onaylanmadan son adım başarılı sayılmaz |
| Firma değişimi talebi | Terminal A'da yeni firma bağı veya mevcut bağın sona ermesi ele alınır | DD-01 çoklu ilişki ve DD-02 güncel kapanma/izinli kendi geçmişi kesindir; teknik aktarım DA-02/DA-14 açık; özel geçmiş otomatik paylaşılmaz |

## 12. Gelecekteki test/kabul senaryoları

**Toplam 24 senaryo taslaktır; bu görevde uygulanmamış ve çalıştırılmamıştır.** Öneri/B içeren senaryolar ilgili DA kararları onaylandıktan sonra kesinleştirilir. Yalnız sentetik veriler kullanılır. Yetkisiz yazmalarda değişiklik oluşmaması, okumalarda kapsam dışı kayıt ve hassas alan dönmemesi beklenir; kesin hata kodu burada seçilmez.

| Test ID | Hazırlık / işlem | Test edilebilir beklenen sonuç | İlgili gereksinim / karar |
| --- | --- | --- | --- |
| DT-01 | Bir firma için iki farklı terminal kaydı oluşturulur | Kayıtlar ayrı terminal kimlikleriyle ilişkilendirilebilir; bu durum başka firma erişimi sağlamaz | F-004, F-005; DA-01/DA-03 |
| DT-02 | Aynı terminale eşzamanlı ikinci firma bağı eklenir | DD-01 çoklu aktif ilişkiye izin verir; DD-07 gösterilebilir fiziksel okuma özel servis verilerini paylaşmaz | F-005; DD-01/DD-07, DA-01 |
| DT-03 | Firma ayrılığı eski/yeni müşteri kullanıcılarıyla sınanır | DD-02 gereği ayrılanın güncel erişimi kapanır; kendi tarihsel kaydı yalnız ayrıca görüntüleme yetkisiyle okunur. Diğer firmanın özel kaydı açılmaz; teknik sahiplik/dönem DA-02/DA-14 açık | F-005, F-002, F-003; DD-02, DA-02/DA-14 |
| DT-04 | Aynı terminalde beş katmanlı ve iki katmanlı konum dalları kurulur | Her iki dal ve üst konum yolları okunabilir; sabit katman şablonu zorunlu olmaz | F-006; DA-04 |
| DT-05 | Konum kendisine, altına veya dolaylı döngüye bağlanır; eşzamanlı iki bağ değişimi de denenir | Onaylanan ağaç bütünlüğü politikasında döngü oluşmaz; çelişki sessizce kaydedilmez | F-006; DA-04 |
| DT-06 | Terminal A konumu Terminal B konumunun altına veya B yerleşimine bağlanır | Terminal dışı üst/alt ilişki reddedilir; A/B kayıtları değişmez | F-006, F-008, F-003; DA-04 |
| DT-07 | Konum adı/üst bağı değiştirilir; eski taşıma kaydı açılır | DA-05'in onaylı tarihsel ad/yol kuralıyla eski konum anlamı korunur; geçmiş yeni adla yanıltılmaz | F-006, F-010; DA-05 |
| DT-08 | Serisi bulunmayan/bilinmeyen cihazlar ve aynı seriyle iki ayrı cihaz kaydedilir | DD-03 gereği seri opsiyoneldir; tekrarda gizlilik koruyan uyarı verilir, sırf tekrardan engel/birleştirme olmaz; gizli müşterinin kimliği/varlığı sızmaz | F-007; DD-03, DA-06 |
| DT-09 | Modelin üreticisiyle cihazda bildirilen üretici uyuşmaz | DA-07 onaylı çelişki politikası uygulanır; çelişki gerçek doğrulanmış bilgi gibi sunulmaz; liste uydurulmaz | F-007; DA-07 |
| DT-10 | Aynı cihaz terminal içindeki iki konum arasında taşınır | Kalıcı kimlik korunur; sahte yeni cihaz oluşturulmaz; önceki/yeni yerleşim ve geçmiş okunabilir | F-008, F-010; DA-08/DA-09 |
| DT-11 | Aynı cihaz için çakışan iki etkin yerleşim ve eşzamanlı iki taşıma denenir | DD-04 gereği iki aktif kurulum konumu kabul edilmez; kimlik/geçmiş korunur; dönem mekanizması DA-08 açık | F-008, F-010; DD-04, DA-08 |
| DT-12 | Bilinen terminalde konumu bilinmeyen ve terminali de bilinmeyen cihaz kaydedilmek istenir | DA-10 kayıt koşulları uygulanır; sahte konum türetilmez ve eski terminal üzerinden müşteri erişimi açılmaz | F-007, F-008, F-003; DA-10 |
| DT-13 | Cihaz konumu değişir; sonra ayrı onaylı yaşam döngüsü geçişi yapılır | Konum ve durum geçmişi ayrı okunur; taşıma tek başına durum geçişi üretmez | F-009, F-010; DA-09 |
| DT-14 | Geçmişi yanlış kayıt için düzeltme ve bağlı konumu silme/arşivleme istenir | DA-13 onayı olmadan yıkıcı işlem uygulanmaz; onaylı düzeltmede önceki iddia/gerekçe izlenebilir; geçmiş sessizce kaybolmaz | F-006, F-010, N-007; DA-13 |
| DT-15 | Aynı ürün A ve B terminallerine ayrı kurulur; A'nın sürümü değiştirilir | Ayrı kurulum kimlikleri ve geçmişleri vardır; B'nin sürümü değişmez | F-011, F-012, F-014; DA-11 |
| DT-16 | Aynı terminalde aynı ürün için ikinci bağımsız kurulum oluşturulur | DD-05 gereği ayrı kalıcı kimlik/gözlem/güncelleme geçmişi vardır; birinin güncellemesi diğerini değiştirmez; bilinmeyen cihaz bağı uydurulmaz | F-012; DD-05, DA-11 |
| DT-17 | Üç bilgi durumu ve müşteri/yetkisiz MEGA/açık yetkili MEGA doğrulama denemeleri hazırlanır | DD-06 gereği yalnız ilgili işlem/terminal yetkili MEGA uygun dayanakla doğrular; yapan/zaman/dayanak izlenir. Müşteri bildirimi doğrulanmadı kalır; güncelleme/otomatik işlem doğrulama değildir | F-013; DD-06, DA-12 |
| DT-18 | Güncelleme kaydı eklenir; eski sürüm bilinmiyor ve doğrulama yapılmamıştır | Önceki bilinmeme kaydı korunur; güncelleme tek başına doğrulandı durumu üretmez | F-013, F-014; DA-12 |
| DT-19 | Aynı sürüm değerine yeni doğrulama kanıtı ve daha eski olaya ait geç bildirim eklenir | Önceki değer/durum/dayanak izlenebilir; kayıt zamanı olay zamanı diye gösterilmez; güncel gözlem onaylı seçim kuralıyla belirlenir | F-014; DA-12 |
| DT-20 | A kurulumu güncellemesine B kurulumunun gözlemi veya başka müşterinin kanıtı bağlanır | Kurulum/kapsam uyuşmazlığı reddedilir; kanıt ve gözlem içeriği sızmaz | F-012, F-014, N-001; DA-12/DA-15 |
| DT-21 | Müşteri kapsam dışı terminal veya başka firmanın özel kaydını ister; ayrı hazırlıkta ortak T fiziksel envanteri DD-07 koşullarıyla okunur | Özel/kapsam dışı veri reddedilir; yalnız DD-07 gösterilebilir fiziksel okuma mümkündür. Ayrılık sonrası DD-02 güncel kapanma ve izinli kendi tarihsel yolu ayrı sınanır | F-002, F-003, N-001; DD-02/DD-07, AM-01–AM-04 |
| DT-22 | Müşteri ve iç personel, iç not içeren kaynak/kanıt veya yetkisiz görünürlük alanıyla istek gönderir | Müşteriye iç not dönmez; iç personelde ayrı izin/kapsam yoksa kanıtın hassas kısmı açılmaz; yetkisiz alan görünürlüğü değiştirmez | F-026, N-001; AM-06, IP-12/IP-13; DA-15 |
| DT-23 | Terminal/katalog okuma izni olan kullanıcı envanter düzenler; işi atanan ama kapsamı olmayan personel cihaz okur | Okuma düzenleme vermez; iş ataması kapsam açmaz; her iki yetkisiz işlem reddedilir | F-001, F-003, F-007; IP-01/IP-02/IP-20, IK-02 |
| DT-24 | Cihaz müşteri/terminal arasında taşınmak istenir; yetkili kaynak/hedef hazırlıkları ayrı denenir | DA-14 kararı yokken işlem açılmaz; onay sonrası yalnız geçerli kaynak/hedef kapsamıyla çalışır, eski firma geçmişi yeni firmaya otomatik açılmaz | F-008, F-010, F-002, F-003; DA-14 |

## 13. Gereksinimler ve yetkilendirme belgeleriyle izlenebilirlik

| Kaynak | Bu modelde karşılığı | Gelecekteki doğrulama / açık karar |
| --- | --- | --- |
| F-004 | DK-01 firma; alan zorunluluğu ve kimlik | DT-01; DA-03, Q-02 |
| F-005 | DK-02/DK-03; DD-01 çoklu firma, DD-02 tarihsel erişim, DD-07 ortak fiziksel görünüm | DT-01–DT-03; DA-01/DA-02 kalan ayrıntılar |
| F-006 | DK-04; değişken derinlik, ad/yol ve üst bağ tarihçesi | DT-04–DT-07, DT-14; DA-04/DA-05 |
| F-007 | DK-05–DK-08; cihaz kimliği ve bilinmeyen referanslar | DT-08/DT-09; DA-06/DA-07 |
| F-008 | DK-09; cihazdan ayrı yerleşim ve terminal/konum | DT-06, DT-10–DT-12, DT-24; DA-08/DA-10 |
| F-009 | DK-11; konumdan ayrı durum geçmişi | DT-13; DA-09, Q-05 |
| F-010 | DK-09/DK-10; kimliği koruyan hareket ve dönem geçmişi | DT-07, DT-10/DT-11, DT-14, DT-24; DA-08/DA-09/DA-13/DA-14 |
| F-011 | DK-12/DK-13; ürün ve terminal kurulumu | DT-15; DA-11 |
| F-012 | DK-13; DD-05 aynı terminalde çoklu bağımsız kurulum | DT-15/DT-16/DT-20; DA-11 kalan ayrıntılar |
| F-013 | DK-14; üç bilgi/doğrulama durumu | DT-17/DT-18; DA-12, Q-06 |
| F-014 | DK-14–DK-17; gözlem, güncelleme, kaynak ve kanıt | DT-18–DT-20; DA-12/DA-15 |
| F-001–F-003, N-001 | İlişki ve geçmişin sunucuda kapsam denetimi | DT-03, DT-06, DT-20–DT-24; DA-02/DA-14 |
| F-026, AM-06, AT-19 | İç not ve yetkisiz alan sınırının kanıt/geçmişte korunması | DT-22; DA-15; AK-12/IK-12 |
| AM-01–AM-05, AM-07 | Müşteri terminal sınırı, firma üst yöneticisi ve ayrı MEGA kapsamı | DT-21/DT-23; AK-02/AK-10/AK-11 |
| IP-01/IP-02/IP-20 | Terminal ve envanter okuma ile düzenleme ayrımı | DT-23; IK-01/IK-06 |
| IP-12/IP-13, IK-03 | İç not için ayrıca izin ve kapsam | DT-22; DA-15 |
| IK-02, IK-05, IT-06 | İş ataması kapsam değildir; rol/izin birleşimi açık | DT-23; bölüm 6 |
| N-007/N-008/N-014, Q-17 | Geçmiş/denetim ve gerçek test kanıtları | DT-14/DT-19; DA-13; bu belge uygulama kabulü değildir |

Kaynak belgeler DD-01–DD-07 kabul edilmiş kararlarıyla birlikte okunur; bu kararlar dışındaki katalog, rol eşleştirmesi ve açık ayrıntılar korunur. Kavram alanı eklemek erişim izni tanımlamaz.

## 14. Açık tasarım kararları ve alternatifleri

DA-01/DA-02/DA-06/DA-08/DA-11/DA-12 kısmen DD kararlarıyla kabul edilmiştir; aşağıda yalnız kalan teknik alt sorular B'dir. Diğer DA satırları B olmaya devam eder. Hiçbir satır bütün alt konuların tamamlandığını göstermez.

| Karar ID | Açık konu / alternatifler | Karar etkisi ve kaynak bağlantısı |
| --- | --- | --- |
| DA-01 | DD-01 çoklu aktif firma ve DD-07 ortak fiziksel okuma kabul edildi. İlişki türleri ve teknik temsili nedir? | DR-01/DR-02; KD-01/KD-08, Q-02; bağ kullanıcı ataması değildir |
| DA-02 | DD-02 ayrılınca güncel kapanma ve ayrıca yetkili kendi tarihsel kayıt erişimi kabul edildi. Sahiplik, dönem sınırı ve tarihsel erişim teknik olarak nasıl uygulanır? | DD-07 ortak görünüm özel geçmişi açmaz; KD-02/KD-03/KD-09, Q-17 |
| DA-03 | Firma/terminal zorunlu alanları, görünen ad/kod benzersizliği ve eksik taslak kayıt kabulü nedir? | DK-01/DK-02 alanları ve 0 alt sınırları; F-004/F-005, Q-02 |
| DA-04 | Tek/çoklu kök, en fazla bir üst, döngü ve alt ağaç taşıma önerileri kabul ediliyor mu? Pratik hacim sınırı nedir? | Konum ağacı ve eşzamanlı bütünlük; F-006, Q-03; sabit katman sayısı seçilmez |
| DA-05 | Konum yeniden adlandırma/üst değişimi ve gerçek fiziksel taşıma nasıl ayrılır? Eski yol anlık kopya mı, dönemli revizyon mu olacak? | Geçmişin eski ad/yeri açıklaması; F-006/F-010, Q-03; fiziksel saklama yöntemi seçilmez |
| DA-06 | DD-03 opsiyonel seri, bilgi durumları ve tekrarda uyarı/otomatik engel-birleştirme olmaması kabul edildi. Gizli müşteri varlığını sızdırmayan uyarı, diğer alanlar ve mükerrer kimlik düzeltmesi nasıl işler? | KD-04; kalıcı kimlik seriden bağımsız; F-007, Q-04 |
| DA-07 | Tür/üretici/model serbest metin mi, kontrollü katalog mu, inceleme bekleyen referans mı? Üretici-model uyumu ve katalog görünürlüğü nasıl doğrulanır? | DR-05–DR-08, ürün kataloğu yönetimi ve alan kesinliği; F-007, Q-04; gerçek liste bilinmiyor |
| DA-08 | DD-04 aynı anda en fazla bir aktif konumu kesinleştirdi. Etkin dönem hesabı, yarış ve geriye dönük kayıt teknik olarak nasıl yönetilir? | DR-09–DR-11; KD-05, F-008/F-010; DA-10 bilinmeyen terminal prosedürü açık |
| DA-09 | Söküm, taşıma, depolama, hurda ve yaşam döngüsü geçişleri nedir? Hareket tarihi ve yapan bilgisi hangi kayıtlar için zorunlu? | DK-10/DK-11 ve durum–konum ayrımı; F-009/F-010, Q-05; resmî servis süreci uydurulmaz |
| DA-10 | Konum bilinmeyip terminal biliniyorsa ne olur? Terminal de bilinmiyorsa hangi güvenli bağlamda kim kaydedip okuyabilir? | Eksik yerleşim ve erişim izolasyonu; F-007/F-008, Q-04/Q-05; son bilinen kapsamdan izin türetilmez |
| DA-11 | DD-05 çoklu bağımsız kurulum ve ayrı kalıcı kimlik/geçmişi kabul etti. Ayırt edici kurulum/ürün alanları ve ilk gözlem nasıl olacak? | DR-14–DR-16; KD-06, F-011/F-012; hedef cihaz bilinmiyorsa uydurulmaz |
| DA-12 | DD-06 açık yetkili MEGA doğrulaması ve yapan/zaman/dayanak izlenebilirliğini kabul etti. Uygun yöntem/kanıt, izin/rol eşleştirmesi, çelişen/geç gözlemler ve yeniden teyit nasıl olacak? | DK-14–DK-17; KD-07, F-013/F-014, Q-06; otomatik doğrulama onaylanmadı |
| DA-13 | Silme, arşivleme, yanlış geçmiş düzeltme ve saklama kuralları nelerdir? Revizyon/yerine geçen kayıt yaklaşımı kabul ediliyor mu? | İzlenebilirlik, bağlı kayıtlar ve yıkıcı işlem ön onayı; Q-05/Q-17, IK-10 |
| DA-14 | Terminal/müşteri arasında cihaz veya kurulum bağlamı aktarılabilir mi? Kaynak/hedef yetkisi ve geçmiş görünürlüğü nasıl onaylanır? | F-008/F-010/F-012, Q-02/Q-05/Q-06; kalıcı kimlik yeni müşteriye tüm geçmişi açmaz |
| DA-15 | Kaynak ve kanıt referans/dosya mı olacak? Birden çok iddiaya bağlanma ve görünürlük nasıl yönetilecek? Üretimde kaynak, kanıt ve denetim dahil tutulacak kişisel verilerin kapsamı, işleme amacı, veri minimizasyonu, saklama süresi, erişim hakları, gizlilik ve ilgili mevzuata uyum gereksinimleri nelerdir? | DR-18–DR-20; F-014/F-026, Q-06/Q-17, IK-10; veri kapsamı, süreler, erişim ve uyum gereksinimleri kullanıcı incelemesi/onayı bekler; dosya saklama/entegrasyon veya kesin mevzuat yükümlülüğü seçilmez |

## 15. Bir sonraki mimari aşama için ön koşullar

1. DD-01/DD-02/DD-07 kabul edilmiş sınırları içinde ilişki temsili, eksik kayıt, tarihsel sahiplik ve güvenli devir ayrıntıları DA-01–DA-03/DA-10/DA-14 kapsamında incelenmelidir.
2. Konum, cihaz kimliği, yerleşim dönemleri, durum ve düzeltme kuralları DA-04–DA-09/DA-13 kapsamında onaylanmalıdır.
3. DD-05 çoklu kurulum ve DD-06 doğrulayan/zaman/dayanak zorunluluğu korunarak ayırt edici alanlar, uygun doğrulama yöntemi/kanıt ve saklama DA-11/DA-12/DA-15 kapsamında netleştirilmelidir.
4. Müşteri/iç personel kapsamları, iç not izinleri ve çoklu rol davranışı ilgili AK/IK kararlarıyla onaylanmalıdır. Bu belge bu yetki kararlarını tamamlamaz.
5. Onaylanan kavram, ilişki ve senaryoların hangi kimliklerle kabul edildiği kaydedilmeli; diyagram, katalog ve testler aynı sürümde tutarlı kalmalıdır. Çözülmeyen konular geliştirmeye gizli varsayım olarak taşınmamalıdır.
6. Ancak bu kararlar sonrasında ayrı onaylı görevde mantıksal/fiziksel veri tasarımı, tutarlılık ve geçmiş saklama mekanizmaları değerlendirilebilir. Teknoloji/ORM seçimi ve şema uygulaması bu görevin sonucu olarak otomatik başlamaz; ayrıca onay gerekir.

Önerilen ilk inceleme, bu altı DA kararında DD-01–DD-07 sonrasında açık kalan teknik ayrıntılardır. Nihai ürün kabulü için N-014 koşulları geçerlidir; belge kontrolü gerçek otomatik/uçtan uca test, yedek geri yükleme veya dağıtım doğrulaması değildir.
