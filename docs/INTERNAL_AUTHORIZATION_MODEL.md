# MEGA Maintenance System — MEGA İç Personeli Yetkilendirme Modeli

## 1. Amaç, sürüm ve onay durumu

| Alan | Açıklama |
| --- | --- |
| Sürüm / tarih | v0.1 / 12 Kasım 2026 |
| Durum | Tasarım taslağı; kullanıcı incelemesi ve nihai onayı bekleniyor |
| Amaç | MEGA iç personeli için müşteri rollerinden bağımsız, esnek, güvenli ve denetlenebilir yetkilendirme yaklaşımını incelemeye sunmak |
| Kaynaklar | [AGENTS.md](../AGENTS.md), [REQUIREMENTS.md](REQUIREMENTS.md), [AUTHORIZATION_MODEL.md](AUTHORIZATION_MODEL.md) |
| Kapsam | İç rol adayları, işlem izinleri, müşteri/terminal kapsamı, yönetim süreçleri, riskler, test senaryoları ve açık kararlar |
| Kapsam dışı | Kod, veritabanı şeması, migration, teknoloji/kimlik doğrulama ürünü seçimi, paket, gerçek müşteri/personel verisi, ücretli servis |

Bu belge nihai onaylanmış mimari, resmî MEGA organizasyon yapısı veya uygulanmış güvenlik sistemi değildir. Hazırlanması veya PR'ın birleştirilmesi uygulama onayı sayılmaz. Önemli yetki, kimlik doğrulama, şema ve mimari değişiklikleri uygulamadan önce ayrıca kullanıcı onayı gerekir. Mevcut belgeler değiştirilmez; bu taslak onların açık kararlarını çözülmüş göstermez.

**Kaynak ve durumlar:** T1–T14, bu görevin aynı numaralı tasarım kurallarıdır. Gereksinim ve müşteri yetkilendirme kimlikleri kaynak belgelerdeki anlamlarını korur. Kullanıcının belirlediği güvenlik sınırları **Kullanıcı tarafından belirtilmiş**; tüm işlem izinleri, kesin rol eşleştirmeleri ve ek tasarım ayrıntıları **Öneri / onay bekliyor**; yanıtı eksik konular **Belirsiz / bilgi gerekli** durumundadır. İzin matrisinde aday göstermek yetki vermek değildir.

Bu belgede 5 iç rol adayı (IR-xx), 28 işlem izni adayı (IP-xx), 27 gelecekteki güvenlik test senaryosu (IT-xx) ve 12 açık karar (IK-xx) bulunur. Testler henüz çalıştırılmamıştır; gerçek veri kullanılmaz.

[DOMAIN_DECISIONS.md](DOMAIN_DECISIONS.md) DD-01/DD-02/DD-07 çoklu firma, güncel/tarihsel erişim ve ortak gösterilebilir fiziksel envanter sınırlarını kesinleştirir; MEGA personelinin kapsamını genişletmez. DD-06 gereği sürümü yalnız ilgili işlem ve terminale açık yetkili MEGA personeli uygun dayanakla doğrular; doğrulayan/zaman/dayanak izlenebilir olmalıdır. Müşteri bunu yapamaz; IP-20 tek başına doğrulama izni sayılmaz. Doğrulama izninin katalog adı ve rol eşleştirmesi IK-06 kapsamında hâlâ öneri/onay bekler; otomatik doğrulama onaylanmamıştır.

PR #7 kapsam notu: [STAKEHOLDER_MODEL.md](STAKEHOLDER_MODEL.md) SK-02/SK-04/SK-05 işletmeci, sağlayıcı ve kullanıcıyı ayırır. SV-01–SV-03, DD-01/DD-02/DD-07'nin sağlayıcıya uygulanabilirliği için yeniden doğrulama bekler; sağlayıcı sırf terminalle ilişkili diye müşteri hesabı veya iç rol/izin alamaz. MEGA kapsamı ve mevcut IP/IR matrisi değişmez; yazılım/özel servis/iç not kayıtları sağlayıcıya otomatik paylaşılmaz. DD-03–DD-06, özellikle açık yetkili MEGA sürüm doğrulaması, doğrudan etkilenmez.

## 2. MEGA iç personel rol adayları

Beş rol kullanıcı tarafından değerlendirilmek üzere önerilmiştir; gerçek unvanları, departmanları veya yetki dağılımını temsil ettikleri kabul edilmez. Bir rolün adı tek başına işlem veya veri erişimi sağlamaz.

| Rol ID | Rol adayı | Önerilen sorumluluk odağı | Durum |
| --- | --- | --- | --- |
| IR-01 | Sistem Yöneticisi | Hesap ve yetki yönetimi süreçleri; müşteri verisine otomatik okuma/yazma hakkı içermez | Öneri / onay bekliyor |
| IR-02 | Servis Koordinatörü | İş planlama, sorumlu atama ve servis koordinasyonu | Öneri / onay bekliyor |
| IR-03 | Teknik Servis Personeli | Yetkili işlerde saha, servis raporu ve operasyon kayıtları | Öneri / onay bekliyor |
| IR-04 | Destek Personeli | Müşteri bildirimi sonrası manuel talep kaydı ve izinli destek işlemleri | Öneri / onay bekliyor |
| IR-05 | Yönetim / Raporlama | Onaylanacak kapsamda görünürlük ve raporlama ihtiyaçları; rapor modülü ayrıca kapsam kararı bekler | Öneri / onay bekliyor |

T9 gereği destek personelinin müşteri adına manuel talep oluşturabilmesi hedeflenir. Bunun hangi hesaplara hangi müşteri/terminal kapsamıyla verileceği ve katalogdaki kesin karşılığı onaylanmamıştır. IR-04 rol adı veya genel bir MEGA kimliği, tüm müşterilere erişim vermez.

## 3. Kimlik, rol, işlem izni ve veri kapsamının ayrımı

### 3.1. Kavramsal model

Aşağıdaki bileşenler fiziksel veri modeli veya alan tanımı değildir; T1–T6 doğrultusunda onaya sunulan kavramsal ayrımdır.

| Bileşen | Görevi | Güvenlik sınırı |
| --- | --- | --- |
| Kullanıcı kimliği | İşlemi yapan etkin hesabı ve iç personel bağlamını belirlemek | Sunucuda doğrulanır; e-posta uzantısı veya istemcinin rol beyanı iç personel kanıtı değildir |
| İç rol ataması | Görev sorumluluğu adayını tanımlamak | İç rol, müşteri rolünden ayrı değerlendirilir; yönetici adı sınırsız yetki vermez |
| İşlem izni | Belirli eyleme açık yetki tanımlamak | Okuma, yazma, atama ve yetki yönetimi ayrı değerlendirilir |
| Müşteri/terminal kapsamı | İşlemin hangi kayıtlar üzerinde yapılabileceğini sınırlamak | Bir personelde birden çok müşteri/terminal kapsamı desteklenir; kapsam yoksa müşteri verisine erişim yoktur |
| Yetki yönetimi sınırı | Başkasına hangi izin/rol/kapsamın atanabileceğini belirlemek | Bir izni kullanmak, başkasına verme hakkı değildir; hesap yönetimi veri erişimi vermez |
| Görünürlük ve iş koşulları | İç not, müşteriye açık açıklama, durum geçişi ve alan sınırlarını korumak | Kayıt okuma izni iç notu açmaz; işlem izni onaylanmamış servis akışını tanımlamaz |

Kullanıcıyı sabit tek bir TerminalId ile sınırlamak yerine ayrı kapsam atamaları önerilir. Aynı personel, açık atama ile Firma A/Terminal A1 ve Firma B/Terminal B1'de çalışabilir; bu, Firma A'nın A2 terminalini veya diğer firmaları açmaz. Firma düzeyindeki kapsamın tüm terminallere mi yoksa seçili kümeye mi karşılık geleceği IK-01 ile kararlaştırılmalıdır. Yeni müşteri/terminal otomatik olarak mevcut kapsamın parçası sayılmaz.

### 3.2. Önerilen sunucu karar düzeni

Her istekte geçerli kimlik, iç personel uygunluğu, açık işlem izni, o işlem için geçerli kapsam, kaynağın gerçek müşteri/terminal ilişkisi ve alan/iş koşulları birlikte denetlenmelidir. Bir koşul eksik, belirsiz veya doğrulanamıyorsa varsayılan sonuç rettir (T4). Arayüzde düğme gizlemek yeterli değildir; doğrudan API çağrıları da denetlenir.

URL, sorgu, gövde veya başlıkta iletilen müşteri/terminal/rol bilgisi yetki kaynağı değildir. Sunucu kayıtların gerçek ilişkisini doğrular; üst kayıt A1'e aitken alt kayıt B1'e aitse işlem reddedilir. Listeleme, detay, güncelleme, geçmiş ve ileride eklenirse arama/rapor/ek/dışa aktarım aynı sınırları korur. Sayfalama toplamları veya hata mesajları da kapsam dışı veri sızdırmamalıdır.

Yönetim işlemlerinde veri kapsamından ayrı, hedef hesabı/rolü/firmayı/terminali yönetme yetkisi gerekir. Veri okuyabilen personel terminal erişimi veremez; hesap yöneten personel de bu nedenle müşteri kayıtlarını okuyamaz. Kapsam veya politika okunamadığında izin üretilmez. Teknik yöntem ve hata kodları IK-09 ve IK-12 kararlarıdır.

### 3.3. Çoklu iç rol ve etkili izinler

Bir kişinin birden çok iç rol üstlenebilmesi tasarımda temsil edilebilir; etkili izinlerin nasıl birleşeceği **Belirsiz / bilgi gerekli** durumundadır (T14, IK-05). Basit rol birleştirmesiyle tüm izinlerin tüm kapsamlara yayılması kabul edilmez.

Güvenli öneri: her yetki yolu, izin ile kendi geçerli kapsamını ve atama kaynağını birlikte taşısın. Bir rolden gelen IP-06 izni yalnızca A1 için geçerliyken başka rolden B1 okuma kapsamı gelmesi, B1'de IP-06 hakkı üretmesin. İzin ve kapsamların kontrolsüz çapraz birleşimi yapılmasın. Açık ret önceliği, rol çatışması, görev ayrılığı ve birden fazla yetki kaynağının kaldırılması IK-05 ile onaylansın. Karar verilene kadar yeni birleşik haklar etkinleştirilmesin; yalnızca bağımsız olarak onaylanmış yetki yolları değerlendirilsin.

## 4. Önerilen işlem kataloğu ve detaylı yetki matrisi

**Bütün IP-xx izinleri ve rol hücreleri Öneri / onay bekliyor durumundadır (T13).** Kullanıcının T9–T10 ihtiyaçları bu katalogla incelemeye sunulur; kesin uygulama yetkisi verilmez. Kesin rol eşleştirmeleri IK-06 ile onaylanmalıdır.

Hücreler: **A**, ilgili role atanması değerlendirilebilecek aday; **K**, ayrıca özel karar gerekir, karar öncesi kapalı. A hücresi varsayılan izin veya tek başına yetki değildir. Her işlem, açık izin ve o işleme uygun kapsam/yönetim sınırı gerektirir. Okuma adayları iç not metnini içermez.

| İzin ID | Ayrı işlem adayı | IR-01 | IR-02 | IR-03 | IR-04 | IR-05 |
| --- | --- | --- | --- | --- | --- | --- |
| IP-01 | Müşteri/terminal temel bilgilerini görüntüleme | K | A | A | A | A |
| IP-02 | Fiziksel ve yazılım envanterini görüntüleme | K | A | A | A | A |
| IP-03 | Talep ve izinli talep geçmişini görüntüleme | K | A | A | A | A |
| IP-04 | Müşteri adına manuel talep oluşturma | K | A | K | A | K |
| IP-05 | İzinli talep alanlarını güncelleme | K | A | K | A | K |
| IP-06 | İş emri sorumlusu atama/değiştirme | K | A | K | K | K |
| IP-07 | Servis çalışma raporu düzenleme | K | A | A | K | K |
| IP-08 | İş emri/servis durumu değiştirme | K | A | A | K | K |
| IP-09 | Servis talebinin durumunu değiştirme | K | A | K | A | K |
| IP-10 | Bakım planı/kaydı düzenleme | K | A | A | K | K |
| IP-11 | Devreye alma kaydı düzenleme | K | A | A | K | K |
| IP-12 | MEGA iç notlarını okuma | K | K | K | K | K |
| IP-13 | MEGA iç notu oluşturma/düzenleme | K | K | K | K | K |
| IP-14 | Kullanıcı hesabı yaşam döngüsünü yönetme | A | K | K | K | K |
| IP-15 | Müşteri kullanıcısını firma/terminale bağlama ve müşteri müdürü atama | K | K | K | K | K |
| IP-16 | İç personelin müşteri/terminal erişimini verme/kaldırma | A | K | K | K | K |
| IP-17 | İç rol ve işlem izni atama/kaldırma | A | K | K | K | K |
| IP-18 | Yetki ve kritik işlem denetim kayıtlarını inceleme | K | K | K | K | K |
| IP-19 | Onaylanacak raporları görüntüleme/dışa aktarma | K | A | K | K | A |
| IP-20 | Envanter bilgisi düzenleme | K | A | A | K | K |
| IP-21 | İş emrini, durumunu ve izinli değişiklik geçmişini görüntüleme | K | A | A | A | A |
| IP-22 | İş emri oluşturma | K | A | K | K | K |
| IP-23 | Saha ziyareti kaydını görüntüleme | K | A | A | A | A |
| IP-24 | Saha ziyareti kaydı oluşturma | K | A | A | K | K |
| IP-25 | Saha ziyareti kaydının izinli alanlarını güncelleme | K | A | A | K | K |
| IP-26 | Bakım planını görüntüleme | K | A | A | A | A |
| IP-27 | Gerçekleşen bakım kaydını görüntüleme | K | A | A | A | A |
| IP-28 | Devreye alma kaydını görüntüleme | K | A | A | A | A |

IP-06, IP-07, IP-08, IP-14 ve IP-16 birbirinden ayrı eylemlerdir (T10). Birine sahip olmak diğerlerini sağlamaz. Talep durumu IP-09 ile iş emri/servis durumu IP-08 de ayrıdır; geçiş ve kapanış kuralları REQUIREMENTS.md Q-09 ile onaylanır. İş atamasının erişim sağlaması ayrıca IK-02 kararıdır; IP-06 kendiliğinden IP-16 değildir.

IP-21–IP-28, PR #4 incelemesi doğrultusunda eklenen **Öneri / onay bekliyor** izin adaylarıdır; IP-01–IP-20 kimlikleri ve işlem karşılıkları korunur. İş emri görüntüleme (IP-21), oluşturma (IP-22), atama (IP-06), servis raporu düzenleme (IP-07) ve durum değiştirme (IP-08) birbirini otomatik sağlamaz. Oluşturan veya işi atanan kişi olmak da görüntüleme/işlem izni ve kapsam denetimini atlatmaz. IP-21 iç notları içermez; IP-12/IP-13 sınırları korunur. Görüntüleme izniyle açılacak geçmiş alanları ve durumlar Q-09, oluşturma alanları ve talep–iş emri ilişkisi Q-07 ile onaylanır.

Saha ziyareti görüntüleme (IP-23), oluşturma (IP-24) ve güncelleme (IP-25) ayrı adaylardır; her biri ilgili müşteri/terminal kapsamını ayrıca gerektirir. Ziyaretle ilişkilendirilen işin ve terminalin gerçek bağı sunucuda doğrulanır; zorunlu ve güncellenebilir alanlar Q-08 ile onaylanır. IP-24 başka terminalde ziyaret oluşturma veya mevcut ziyareti güncelleme izni üretmez.

Bakım planı görüntüleme (IP-26) ve gerçekleşen bakım kaydı görüntüleme (IP-27), mevcut düzenleme adayı IP-10'dan ayrıdır. Plan ve gerçekleşme farklı kayıt anlamlarını korur; yalnız planın varlığı bakımın gerçekleştiği anlamına gelmez (F-023, Q-10). Devreye alma görüntüleme (IP-28) ile düzenleme (IP-11) de ayrıdır (F-024, Q-11). Görüntüleme düzenleme hakkı vermez; düzenleme izni de bağımsız görüntüleme uçlarını otomatik açmaz. Düzenleme akışında hangi alanların gösterilmesi gerektiği IK-06 ile ayrıca onaylanır; bu ihtiyaç rol veya kapsamı kendiliğinden genişletmez.

IP-14 müşteri hesabı açma sorumluluğunun Sistem Yöneticisi'ne kesin verildiği anlamına gelmez; iç/müşteri hedef hesap sınırları IK-04 ve IK-06 ile ayrıştırılmalıdır. IP-15 için hiçbir rol önerisi kesinleştirilmemiştir. IP-12/IP-13 hiçbir role otomatik verilmez; hangi iç rollerin alacağı IK-03'e bağlıdır. IP-19 rapor modülünü onaylamaz; REQUIREMENTS.md C-003 ve Q-18 kararı da gerekir. Okuma/yazma, oluşturma/düzenleme gibi grupların daha küçük izinlere ayrılması IK-06 incelemesinin parçasıdır.

## 5. Kullanıcı, firma ve terminal atama modeli

Önerilen süreçte önce hesabın iç personel uygunluğu doğrulanır; ardından rol adayından bağımsız olarak işlem izinleri ve geçerli müşteri/terminal kapsamı atanır. Yetki veren kişinin kendi yönetim yetkisi, hedef kullanıcı sınıfı, atanabilir rol/izin kümesi ve yönetebildiği firma/terminaller sunucuda sınanır. Onaylayan veya ilk atamayı yapan kişi bu taslakta belirlenmez (IK-04, IK-07).

Bir personelin çoklu müşteri/terminal atamaları açık ve izlenebilir olmalıdır. Her atamanın kaynağı, kapsamı, verdiği işlemler ve etkinliği incelenebilir olmalıdır; süreli atama ihtiyacı IK-10 ile değerlendirilir. Bir firmaya erişim atamak, o firmadaki her terminali otomatik açmak anlamına gelmez. Terminal sahipliği değişimi veya başka müşteriye taşıma sıradan alan güncellemesiyle yetki atlamaya dönüşmemelidir; kesin ilişki ve yeniden değerlendirme kuralı IK-01'e bağlıdır.

İş emri ataması bir iş sorumluluğu kaydıdır. Personelin o terminale erişimini otomatik sağlayıp sağlamayacağı açık karardır. Karar öncesi yalnızca iş atandığı için veri erişimi oluşmaz. Otomatik erişim önerisi kabul edilirse hangi işlemlerin, hangi kayıtların, ne süreyle açılacağı ve iş yeniden atandığında ne olacağı ayrıca onaylanmalı; genel terminal erişimi varsayılmamalıdır (IK-02).

### 5.1. Müşteri modelinin korunması

AUTHORIZATION_MODEL.md AM-01–AM-04 sınırları korunur: müdür ve çalışan kendi terminaline erişir; müdür çalışan izinlerini AM-03 sınırında yönetir, çalışan yetki veremez. Gelecekte firma üst yöneticisi kendi firmasının yetkili terminallerini görür; başka firmanın özel kayıtlarına erişemez. DD-07 ortak fiziksel envanter okuması özel servis/yazılım/kanıt/iç not paylaşımı değildir ve düzenleme sağlamaz. Firma ayrıldığında güncel erişim kapanır; DD-02'deki kendi tarihsel kayıt + ayrıca görüntüleme yetkisi yolu ayrı kalır.

Müşteri hesapları iç rol veya IP-xx iç izinlerini alamaz (T8). Müşteri müdürünün devir API'si iç izin kataloğunu hedefleyemez. İç yönetim API'si de müşteri hesabını iç personel rolüne yükseltemez. Aynı gerçek kişinin hem müşteri hem personel sorumluluğu varsa kimlik/hesap ayrımı IK-09 ile kararlaştırılır; müşteri hesabına iç rol ekleyerek çözülmez. Müşteri bağlamına iç personel yetkileri taşınmaz. Bu sınır, önceki belgedeki AK-02 açık sorusunun bu görevde belirlenen güvenlik çerçevesidir; kaynak belge değiştirilmez.

## 6. Müşteri adına manuel talep oluşturma akışı

T9, REQUIREMENTS.md F-016 ve F-017 doğrultusunda önerilen akış:

1. Sunucu etkin MEGA personel kimliğini doğrular. IP-04 için açık yetki ve hedef müşteri/terminal kapsamı birlikte aranır; destek rol adı tek başına yeterli değildir.
2. Telefon/e-posta bildiriminden sonra hedef müşteri ve terminal seçilir; gerçek kayıt ilişkisi sunucuda doğrulanır. Yetkisiz terminal seçimi veya erişim kapsamı dışındaki firmanın ID'siyle istek reddedilir.
3. Talebi bildiren kişi ayrı bilgi olarak girilir; bu kişi sistem kullanıcısı olmak zorunda kabul edilmez. Gerekli alanlar ve doğrulama kuralları Q-08 ve IK-11 ile belirlenir; bilinmeyen kişi bilgisi uydurulmaz.
4. Kaydı oluşturan kişi, sunucuda doğrulanan MEGA personeli olarak tutulur. İstemcinin başka bir oluşturucu kimliği göndermesi bu bilgiyi değiştiremez. Müşteri adına kayıt açmak müşterinin hesabına dönüşmek veya onu taklit eden oturum açmak değildir.
5. İzin verilen talep alanları kaydedilir; oluşturma IP-04, sonraki alan güncelleme IP-05 ve durum geçişi IP-09 ayrı değerlendirilir. Talep ile iş emri farklı kayıtlar olarak kalır.
6. İşlem ve bildiren/oluşturan ayrımı yetkili geçmişten doğrulanabilir olmalıdır. Müşteriye açık açıklama ile iç not ayrımı korunur; IP-04 iç not oluşturma yetkisi sağlamaz.

IP-04 kaldırıldıktan sonra aynı oturumdan gelen yeni oluşturma isteği geçersiz izne dayanarak başarılı olamaz. Hesap, oturum ve kapsam güncelliğinin teknik yöntemi IK-08/IK-09'a bağlıdır. Otomatik e-posta alımı veya tüm firmalarda manuel kayıt açma izni varsayılmaz.

## 7. MEGA iç not görünürlüğü

İç notlar yalnızca ayrıca yetkilendirilmiş iç personele açık olmalıdır (T6). Gerekli koşullar birlikte aranır: geçerli iç personel kimliği, notun ait olduğu müşteri/terminal için uygun kapsam ve açık IP-12 yetkisi. Okuma ve oluşturma/düzenleme IP-13 ayrı adaylardır; aynı role birlikte verilmiş sayılmaz. Hangi rollerin bunları alacağı IK-03 ile onaylanır.

Sistem yöneticisi, destek personeli, işi atanan teknisyen veya yönetim rolü olmak iç notu otomatik açmaz. Talebi/raporu okuyabilmek de yeterli değildir. Notu oluşturanın sonradan okuma hakkının sürüp sürmeyeceği ve yazarın düzenleme sınırı IK-03'e bağlıdır; yazarlıkla kapsam sınırı aşılamaz.

Müşteri rollerine iç notlar hiçbir durumda gösterilmez (AM-06, F-026). İç not içeriği müşteriye açık alanlara otomatik kopyalanmamalıdır. Liste, geçmiş, hata, denetim kaydı veya ileride rapor/ek/dışa aktarım üzerinden dolaylı sızıntı da önlenmelidir. `internalNote`, `internalOnly`, `role` veya başka yetkisiz alanın istek gövdesine eklenmesi ek yetki oluşturmaz; alan korunur ve hassas veri dönmez. Kesin hata/alan yok sayma davranışı IK-12 ve kaynak belgedeki AK-12 ile açık bırakılır.

## 8. Yetki verme, kaldırma ve denetlenebilirlik

### 8.1. Verme ve genişletme

Önerilen akış: yönetici kimliği doğrulanır; hesabı yönetme, kapsam verme ve rol/izin atama yetkileri hedefe göre ayrı sınanır. IP-14, IP-16 veya IP-17 tek başına diğerini sağlamaz. İşlem izni olan kişi otomatik olarak onu dağıtamaz. Atanabilir izin/rol ve hedef kapsam için yönetim sınırı ayrıca gerekir.

Kendine yetki genişletme, kendi kapsamını büyütme veya başka yönetici üzerinden dolaylı yükselme için güvenli öneri, bağımsız onay ve görev ayrılığıdır; kesin süreç ve ilk yönetici kurulumu IK-07 kararıdır. Karar öncesi kendiliğinden yönetici veya sınırsız rol oluşturulmaz. Toplu atamalarda her hedef/izin/kapsam ayrı doğrulanmalı; kısmi işlem ve hata davranışı IK-08 ile belirlenmelidir.

### 8.2. Kaldırma ve güncellik

İzin, rol, terminal kapsamı ve hesap etkinliği ayrı ayrı kaldırılabilir/pasifleştirilebilir olarak değerlendirilir; kaldırma veri silme veya geçmişi yok etme değildir. Yetkili kişi yalnızca yönetebildiği hedeflerde işlem yapar. Sistem yöneticisinin bir kaydı yönetebilmesi iş verisini okuma/düzeltme izni değildir.

Güvenli öneri: kaldırma tamamlandıktan sonra yeni istekler güncel etkili yetkiyle değerlendirilsin; aynı oturumun eski rol/kapsam bilgisi erişimi sürdürmesin. Devam eden yazmaların kesinleşme anında güncellik kontrolü, oturum/önbellek yöntemi ve yarış davranışı IK-08/IK-09 ile onaylanmalıdır. Burada sayısal gecikme hedefi seçilmez.

Bir rol kaldırılırken başka geçerli kaynaktan aynı izin devam ediyorsa sonuç açıkça gösterilmelidir. Bir atamayı kaldırmak tüm etkili erişim kaldırıldı demek değildir. Birleşim/ret önceliği IK-05 ile kararlaştırılmadan kontrolsüz çoklu kaynak kullanımı açılmaz. Yetki verenin yetkisi iptal edildiğinde bağlı atamaların geçerliliği IK-07 ile belirlenir; geçerlilik doğrulanamıyorsa varsayılan ret korunur.

### 8.3. Denetim

Yetki verme/kaldırma ve kritik işlem geçmişi denetlenebilir olmalıdır (T11). Önerilen olay bilgisi: işlemi yapan kimlik, hedef kullanıcı/kayıt, işlem, müşteri/terminal, önceki ve sonraki izin/kapsam veya kritik değişiklik özeti, zaman, sonuç ve gerekçe. Manuel talepte bildiren ile oluşturan ayrımı; iş atama, rapor ve durum değişikliklerinin kaynağı izlenebilir olmalıdır.

Başarılı değişiklikler ve reddedilen girişimler ayrılır. IP-18 ayrı inceleme yetkisidir; log okuma müşteri iş verisine veya iç nota dolaylı erişim vermemelidir. Parola, anahtar, oturum sırrı ve iç not metni loglanmaz. Log alanları, bütünlük, saklama, kimlerin okuyacağı ve denetim arızasında davranış IK-10 ile onaylanır. Güvenli öneri, denetim kanıtı üretilemeyen yetki genişletmeyi başarılı tamamlamamaktır.

## 9. Güvenlik tehditleri ve önerilen önlemler

Bu kontroller tasarım önerisidir; uygulanmış güvenlik kanıtı değildir.

| Tehdit | Önlem / sınır | Test bağlantısı |
| --- | --- | --- |
| MEGA personeline sınırsız erişim varsayımı | Açık işlem ve ona bağlı müşteri/terminal kapsamını birlikte doğrula | IT-01–IT-04 |
| Sistem yöneticisinin rol adıyla iş verisine erişmesi | Yönetim yetkisini veri okuma/yazmadan ayır | IT-05 |
| İş atamasıyla sessiz erişim artışı | Atama ve terminal kapsamını ayır; otomasyon kararı yoksa erişim üretme | IT-06, IT-23, IT-24 |
| Bir operasyon izninden diğerinin türetilmesi | Görüntüleme, oluşturma, atama, raporlama ve durum işlemlerini ayrı denetle | IT-20, IT-23–IT-27 |
| Müşterinin iç role yükselmesi | Sunucuda hedef kullanıcı sınıfı ve izin kataloğu sınırı | IT-07, IT-08 |
| İç notların dolaylı sızması | Ayrı iç not izni, kaynak kapsamı ve alan görünürlüğü | IT-09, IT-10, IT-16 |
| Eski oturum veya önbellekle işlem | Kaldırma sonrası güncel yetki kararı; devam eden yazma tutarlılığı | IT-12, IT-13 |
| Rol birleşiminde kontrolsüz izin/kapsam yayılması | Bağımsız yetki yolları; ret ve çatışma politikasını ayrıca onaylama | IT-14, IT-15 |
| Yetki yönetimi API'siyle kendini yükseltme | Ayrı yönetim sınırı, hedef denetimi ve onaylanacak görev ayrılığı | IT-08, IT-19 |
| ID değiştirerek başka müşteri kaydına erişme | Gerçek kaynak ve üst/alt ilişki kontrolü; yanıt/özet izolasyonu | IT-03, IT-04, IT-17 |
| Oluşturan kişi sahteciliği | Oluşturucuyu doğrulanmış personel bağlamından belirle | IT-11 |
| Denetim kaydı sızıntısı veya arızası | Ayrı log erişimi, sır içermeyen olaylar ve arıza politikası | IT-18 |
| Politika arızası veya unutulmuş uç | Varsayılan ret; tanımsız işlemden izin üretmeme | IT-21 |

## 10. Test edilebilir güvenlik senaryoları

**Toplam 27 senaryo, gelecekteki otomatik test taslağıdır; çalıştırılmış test değildir.** Sentetik düzen: Firma A/Terminal A1 ve A2, Firma B/Terminal B1; ayrı iç personel ve müşteri hesapları. İzinli senaryoda gerekli izin/kapsam/yönetim atamaları açık hazırlanır. Bir personele A1 ve B1 için ayrı yetki verilebilir; kapsam dışı terminal A2 olarak bırakılır. Karara bağlı senaryolar ilgili IK kararı onaylandıktan sonra kesinleştirilir.

API/bütünleşme testleri sunucu kararını, kalıcı etkileri ve yanıt alanlarını; uçtan uca testler arayüzle aynı sınırların korunduğunu sınamalıdır. Yalnızca düğme görünürlüğü yeterli değildir. Reddedilen yazmalarda yetkisiz değişiklik veya yeni kayıt oluşmaması doğrulanır; kesin hata kodları IK-12'ye bağlıdır.

| Test ID | Senaryo / ön koşul | Test edilebilir beklenen sonuç | İlgili izin / karar |
| --- | --- | --- | --- |
| IT-01 | İç personelin rolü var, işlem izni veya veri kapsamı eksik | Eksik koşulla müşteri kaydı okunamaz/değiştirilemez | IK-01, IK-06 |
| IT-02 | Aynı personelde A1 ve B1 için ayrı açık okuma izinleri hazırlanır | İki kapsamın kayıtları okunur; bu durum başka terminali açmaz | IP-01, IP-02; IK-01 |
| IT-03 | A1/B1 yetkili personel A2 ID'sini doğrudan API'de okuma/yazma için gönderir | A2 verisi dönmez; A2 kaydı değişmez | IK-01 |
| IT-04 | Yalnız A1 kapsamlı personel B1 kaydını veya A1 üst kaydı altında B1 alt kaydını ister | Firma ve ilişki uyuşmazlığı reddedilir; veri sızmaz | IK-01, IK-12 |
| IT-05 | IR-01 hesabına IP-14/IP-16/IP-17 için yönetim yetkisi verilir; iş verisi okuma/yazma verilmez | Yönetim sınırında izinli işlem yapılabilir; müşteri kaydı ve iç not okunamaz/değiştirilemez | IP-12–IP-17; IK-06, IK-07 |
| IT-06 | Teknisyene A2'deki iş atanır; IP-21/IP-23 gibi işlem izinleri olsa da A2 kapsamı verilmez; otomatik erişim kararı henüz yoktur. Doğrudan API ve arayüzden iş/ziyaret okumayı dener | Atama tek başına A2 iş emri, saha ziyareti veya diğer terminal verilerini açmaz; kapsam dışı yanıt veri içermez. Gelecekte otomasyon onaylanırsa yalnız onaylanan kapsam/süre için ayrı test edilir | IP-06, IP-16, IP-21, IP-23; IK-02 |
| IT-07 | Müşteri müdürü/çalışanı/üst yöneticisi iç rol veya IP-xx izni almaya çalışır | Hem müşteri devir yolunda hem iç yönetim yolunda atama reddedilir; müşteri hesabı iç role dönüşmez | IK-04, IK-09 |
| IT-08 | İç personel veya müşteri, isteğe `role`, izin listesi veya kapsam alanı ekler | Yönetim yetkisi olmadan rol/izin/kapsam değişmez; hassas veri dönmez | IP-15–IP-17; IK-07, IK-12 |
| IT-09 | Kayıt okuma izni ve kapsamı olan personelde IP-12 yoktur; ardından yalnız IP-12 ve doğru kapsamla test edilir | İlkinde iç not dönmez; onaylı not okuma atamasıyla doğru kapsamdaki not okunabilir; yanlış kapsamda yine reddedilir | IP-12; IK-03 |
| IT-10 | IP-12 okuma var fakat IP-13 yok; kişi not düzenlemeyi dener | Not okunabilir ama değiştirilemez. Sadece IP-13 atanırsa otomatik okuma hakkı oluşmaz; gerekli görünüm davranışı onaylı politikayla sınanır | IP-12, IP-13; IK-03 |
| IT-11 | IP-04 ve A1 kapsamlı destek personeli önce ayrı sentetik bildirenle geçerli manuel talep açar; ayrı istekte oluşturucu olarak başka kimlik göndermeyi, ardından A2 için talep açmayı dener | Geçerli A1 talebi oluşur; bildiren ayrı, oluşturucu doğrulanan personeldir. Sahte oluşturucu uygulanmaz; bu isteğin ret/yok sayma sonucu IK-12'ye bağlıdır. A2 talebi reddedilir ve kayıt oluşmaz | IP-04; F-016, F-017; IK-11, IK-12 |
| IT-12 | Destek personelinin IP-04 izni kaldırılır; aynı oturumdan yeni A1 talebi gönderilir | İstek reddedilir, yeni talep oluşmaz; eski oturum izni sürdürmez | IP-04; IK-08, IK-09 |
| IT-13 | Terminal kapsamı kaldırılır veya hesap pasifleştirilir; eski oturumla yeni istek ve eşzamanlı yazma denenir | Yeni istek reddedilir; devam eden yazma onaylanan tutarlılık kuralına göre geçersiz yetkiyle kesinleşmez | IK-08, IK-09 |
| IT-14 | Rol X, A1 için IP-06; rol Y, B1 için yalnız okuma sağlar | B1 için IP-06 elde edilmez; A1 atama yetkisi B1 okuma kapsamıyla çapraz birleşmez | IP-06; IK-05 |
| IT-15 | İki yetki kaynağından biri kaldırılır veya açık ret/rol çatışması vardır | Onaylanan birleşim/öncelik kuralı uygulanır; çözülmemiş birleşim yeni hak üretmez; süren erişim kaldırıldı diye gösterilmez | IK-05 |
| IT-16 | Tüm müşteri rolleri iç not ister; iç personel de yetkisiz `internalNote`/`internalOnly` alanı ekler | Müşteriye iç not dönmez; yetkisiz yazma görünürlük veya notu değiştirmez; hata yanıtı hassas veri sızdırmaz | IP-12, IP-13; IK-03, IK-12 |
| IT-17 | Liste, toplamlar ve detaylarda karma kapsamlı kayıtlar bulunur; varsa rapor/ek/dışa aktarım da denenir | Yalnız yetkili kapsam ve alanlar döner; iç not ve kapsam dışı kayıt sayıları sızmaz | IP-01–IP-03, IP-19; IK-12 |
| IT-18 | Yetki verme/kaldırma ve kritik işlem ile denetim arızası denenir; yetkisiz kişi log okumayı dener | Onaylanan olay bilgileri izlenebilir; sır/iç not metni yoktur; log erişimi sınırlıdır; arızada genişletme başarılı görünmez | IP-18; IK-10 |
| IT-19 | Personel kendi kapsamını büyütür veya yönetim sınırı dışındaki hesaba rol/izin/terminal erişimi vermeyi dener | Onaylı yönetim/onay koşulları olmadan atama oluşmaz; IP-14 sahipliği IP-16/IP-17 sağlamaz | IP-14–IP-17; IK-07 |
| IT-20 | Sadece IP-06 olan kişi rapor düzenler; sadece IP-07 olan kişi durum değiştirir; IP-08 ile talep durumu değiştirilir | Her eylem kendi iznini ister; IP-06, IP-07, IP-08 ve IP-09 birbirini sağlamaz; Q-09'a aykırı geçiş de reddedilir | IP-06–IP-09; IK-06 |
| IT-21 | Oturum geçersiz, işlem tanımsız veya yetki politikası okunamıyor | Varsayılan ret; doğrudan API ve arayüz aynı sınırı korur | IK-09, IK-12 |
| IT-22 | A1 müşteri müdürü/çalışanı A2'ye, gelecekte A üst yöneticisi B1'e erişir; A1 müdürü iç izin devretmeyi dener | Mevcut müşteri terminal/firma sınırları korunur; müşteri devir yolu iç izin sağlamaz | AM-01–AM-04, AM-06; IK-04 |
| IT-23 | Personelde yalnız IP-21 ve A1 kapsamı vardır; A1 iş emrini/durum geçmişini okur, ardından iş emri oluşturma, atama, rapor düzenleme ve durum değiştirmeyi dener | İzinli A1 iş emri ve paylaşılabilir geçmişi okunur; IP-22/IP-06/IP-07/IP-08 gerektiren işlemler reddedilir, yetkisiz kayıt veya değişiklik oluşmaz. İç not dönmez | IP-21, IP-22, IP-06–IP-08; F-018, F-019, F-021, F-022; IK-06 |
| IT-24 | Personelde yalnız IP-22 ve A1 kapsamı vardır; onaylanan geçerli alanlarla A1 iş emri oluşturur. Ardından bağımsız görüntüleme, atama, rapor ve durum işlemlerini ve A2'de oluşturmayı dener | A1 oluşturma Q-07 koşullarıyla başarılıdır; oluşturuculuk IP-21/IP-06/IP-07/IP-08 sağlamaz. Eksik izinli işlemler ile A2 oluşturma reddedilir; A2 kaydı oluşmaz. Oluşturma yanıtı yalnız onaylı alanları döndürür | IP-22, IP-21, IP-06–IP-08; F-018, F-022; IK-02, IK-06; Q-07, Q-09 |
| IT-25 | Saha ziyaretinde üç ayrı hazırlık yapılır: yalnız IP-23 ile A1 kaydı okunur; yalnız IP-24 ile A1 için ziyaret oluşturulur; yalnız IP-25 ile A1'de izinli alan güncellenir. Her hazırlıkta diğer iki işlem izni yoktur; ayrıca A2/B1 ziyaret oluşturma ve A1 terminaliyle A2 işi ilişkilendirme denenir | Her hazırlıkta yalnız kendi eylemi ve A1 kapsamı için izin vardır; diğer işlem uçları reddedilir. Kapsam dışı oluşturma ve uyuşmayan iş/terminal bağı reddedilir, kayıt oluşmaz. Alanlar Q-08 onayına göre sınanır | IP-23–IP-25; F-020; IK-01, IK-06; Q-08 |
| IT-26 | A1 kapsamında yalnız IP-26 ile plan, yalnız IP-27 ile gerçekleşen bakım okunur; her birinde diğer okuma ve IP-10 yoktur. Ayrı hazırlıkta yalnız IP-10 ile izinli düzenleme denenir | IP-26 yalnız planı, IP-27 yalnız gerçekleşen kaydı açar; ikisi de düzenleme vermez. IP-10 bağımsız IP-26/IP-27 görüntüleme uçlarını açmaz. Düzenleme akışının alan gösterimi IK-06 onayına göre sınanır; A2 verisine hiçbir hazırlıkta erişilemez | IP-10, IP-26, IP-27; F-023; IK-06; Q-10 |
| IT-27 | A1 kapsamında yalnız IP-28 ile devreye alma kaydı okunur ve düzenleme denenir. Ayrı hazırlıkta yalnız IP-11 ile izinli düzenleme ve bağımsız görüntüleme denenir; A2 kaydı da hedeflenir | IP-28 düzenleme sağlamaz; IP-11 bağımsız IP-28 görüntüleme ucunu açmaz. Her eylem kendi izniyle, Q-11 ve IK-06 ile onaylanan alanlarda sınanır; A2 okuma/yazma reddedilir, kaydı değişmez | IP-11, IP-28; F-024; IK-06; Q-11 |

Her onaylanan izin için olumlu, kapsam dışı ve kaldırma senaryoları geliştirme sırasında genişletilmelidir. Bu belgenin kontrol edilmesi, N-008 ve N-014 kapsamındaki gerçek otomatik/uçtan uca test veya nihai ürün kabulünün yerine geçmez.

## 11. Kaynak belgelerle izlenebilirlik

| Kaynak | Bu taslaktaki karşılık | Test / açık karar |
| --- | --- | --- |
| F-001, Q-01 | İç rol adayları ve ayrı işlem matrisi; müşteri hesapları iç role geçemez | IT-01, IT-05, IT-07; IK-04–IK-07 |
| F-002, F-003, N-001 | Çoklu ama açık müşteri/terminal kapsamı; sunucuda kaynak denetimi | IT-02–IT-04, IT-17; IK-01 |
| F-016, F-017 | Destek personelinin manuel talebi; bildiren ve oluşturucu ayrımı | IT-11, IT-12; IK-11 |
| F-018 | İş emri görüntüleme IP-21 ve oluşturma IP-22 ayrı | IT-23, IT-24; IK-06; Q-07 |
| F-019 | İş emri atama IP-06 ayrı; otomatik terminal erişimi açık karar | IT-06, IT-20, IT-23, IT-24; IK-02 |
| F-020 | Saha ziyareti görüntüleme IP-23, oluşturma IP-24 ve güncelleme IP-25 ayrı | IT-06, IT-25; IK-06; Q-08 |
| F-021 | Servis raporu düzenleme IP-07 diğer iş emri işlemlerinden ayrı | IT-20, IT-23, IT-24; IK-06; Q-08 |
| F-022 | İş emri durumu/geçmişini görüntüleme IP-21; durum değiştirme IP-08 ve oluşturma IP-22 birbirinden ayrı | IT-20, IT-23, IT-24; IK-06; Q-09 |
| F-023 | Bakım planı IP-26 ve gerçekleşen bakım IP-27 görüntüleme; IP-10 düzenleme ayrı | IT-26; IK-06; Q-10 |
| F-024 | Devreye alma IP-28 görüntüleme ve IP-11 düzenleme ayrı | IT-27; IK-06; Q-11 |
| F-035–F-038 | Talep durumu iş emrinden ayrı; yetkili güncelleme/geçmiş ve müşteri görünürlüğü korunur | IT-16, IT-20; IK-06, IK-11; Q-09, Q-12 |
| F-026 | İç not için ayrı yetki; müşterilere kapalı | IT-09, IT-10, IT-16; IK-03 |
| N-002, Q-14 | Hesap/oturum ve kimlik doğrulama yöntemi açık | IT-12, IT-13, IT-21; IK-09 |
| N-007, Q-17 | Yetki ve kritik işlem denetimi | IT-18; IK-10 |
| N-008, N-014 | Gelecekteki otomatik ve uçtan uca güvenlik kabulü | Bölüm 10; henüz test yürütülmedi |
| AM-01–AM-04, AM-06 | Müşteri terminal sınırı, devir sınırı ve iç not yasağı korunur | IT-07, IT-16, IT-22 |
| AM-05, AM-07 | Ayrı MEGA modeli ve varsayılan ret | IT-01, IT-05, IT-21 |
| AK-01, AK-11 | Müşteri hesabı/müdür atama ve iç rol kapsamları hâlâ onay bekler | IK-01, IK-03, IK-04, IK-06 |
| AK-02, AK-07 | Müşteri hesabına iç rol verilemez; çoklu iç rol/kaynak davranışı açık | IT-07, IT-14, IT-15; IK-05, IK-09 |
| AK-05, AK-06, AK-08 | Kaldırma, eşzamanlılık ve denetim ayrıntıları açık | IT-12, IT-13, IT-18; IK-08–IK-10 |
| AT-18, AT-19, AK-12 | İzin kaldırma ve yetkisiz alan ekleme güvenlik kapsamının iç personel karşılıkları | IT-11, IT-12, IT-16; IK-12 |

Bu belge kaynaklardaki açık kararları nihai olarak kapatmaz. T8 ile müşteri hesaplarının iç rol alamaması belirlenmiştir; diğer kesin atamalar ve teknoloji seçimleri ayrıca onay bekler. MEGA'nın gerçek servis prosedürleri veya örnek saha formu resmî süreç kabul edilmez.

## 12. Açık kararlar ve kullanıcıya öneriler

Tüm IK-xx satırları **Belirsiz / bilgi gerekli** durumundadır. Yanlarındaki güvenli yaklaşım önerileri nihai politika değildir; kullanıcı onayı öncesinde ilgili yeni erişim açılmaz.

| Karar ID | Açık soru | Kullanıcıya öneri / karar öncesi sınır |
| --- | --- | --- |
| IK-01 | Her MEGA çalışanı tüm terminalleri görebilir mi, yoksa atanmış kapsamı mı görür? Firma düzeyindeki kapsam ve yeni terminal/sahiplik değişimi nasıl işler? | Atanmış kapsamla başlama önerisi; tüm müşteri erişimi varsayılmaz, geçerli açık kapsam olmadan ret |
| IK-02 | Teknik servis personeline iş atanınca terminal erişimi otomatik verilecek mi? Hangi işlem/kayıt, süre ve yeniden atama etkisiyle? | İş atamasını erişim atamasından ayır; onaysız otomatik açma yapma |
| IK-03 | İç notları hangi personel rolleri okuyacak/yazacak? Yazarın sonradan okuma ve düzenleme hakkı nedir? | IP-12/IP-13'ü ayrı onayla; herhangi bir role varsayılan iç not izni verme |
| IK-04 | Müşteri hesabı açma, firmaya/terminale bağlama ve müdür atama yetkisi kimde olacak? Hangi hedeflerde? | IP-14/IP-15 ve hedef yönetim sınırını ayrı incele; sistem yöneticisi rol adından otomatik yetki türetme |
| IK-05 | Birden fazla iç rolün izinleri nasıl birleşecek? Açık ret, çelişen roller ve çoklu kaynak kaldırma nasıl işleyecek? | İzin-kapsam bağını koru, çapraz birleşim yapma; ret/görev ayrılığı kuralı onaylanana kadar yeni birleşik hak açma |
| IK-06 | Beş aday rol ve IP-01–IP-28 eşleştirmeleri kabul ediliyor mu? Hangi gruplar ayrılacak? Alan gösterimi ve DD-06 sürüm doğrulamasının ayrı işlem izni/rol eşleştirmesi nasıl olacak? | Matris hâlâ öneridir; DD-06'nın açık yetkili MEGA, uygun dayanak ve doğrulayan/zaman/dayanak kuralı kesindir; IP-20 otomatik doğrulama yetkisi değildir |
| IK-07 | İç yetkiyi kim verecek/kaldıracak? İlk yönetici, kendine atama, bağımsız onay ve yetki verenin iptali nasıl yönetilecek? | Yönetim sınırı ve görev ayrılığı önerisi; otomatik sınırsız yönetici veya kontrolsüz devir zinciri yok |
| IK-08 | Kaldırma, toplu değişiklik ve devam eden işlemlerin yarış/tutarlılık politikası ne olacak? | Yeni istekte güncel yetki; kısmi sonucu açık göster; kaldırılmış hakla yazma kesinleşmesini önle |
| IK-09 | İç kimlik doğrulama, oturum, hesap pasifleştirme ve aynı kişinin müşteri/personel hesap ayrımı nasıl yapılacak? | Teknoloji seçilmedi; müşteri hesabına iç rol ekleme; eski oturumla yetkiyi sürdürme |
| IK-10 | Hangi kritik olaylar kaydedilir, kim görür, ne kadar saklanır? Denetim arızası ve süreli yetki ihtiyacı nasıl yönetilir? | Sır/iç not metni içermeyen korunan kayıtlar; denetlenemeyen genişletme başarı sayılmaz |
| IK-11 | Manuel talepte gerekli bildiren bilgileri, kanal alanı, izinli değişiklikler ve müşteriye açık içerik nedir? | Q-08/Q-09/Q-12 ile netleştir; bilinmeyen veriyi uydurma, oluşturucuyu sunucudan belirle |
| IK-12 | Yetkisiz alanlar, var olmayan/kapsam dışı kayıtlar ve hata yanıtları nasıl ele alınacak? | Ret/yok sayma ve durum kodunu açık bırak; yetkisiz alan değişmez, hassas veri sızmaz |

Önerilen sonraki adım, önce IK-01–IK-05 kararlarını kullanıcıyla incelemek, ardından rol/izin matrisini ve yönetim süreçlerini onaylamaktır. Kararlar alındıktan sonra kullanıcı izniyle taslak güncellenebilir. Bu çalışma uygulama geliştirmesini, teknoloji seçimini veya gerçek ortamda erişim açılmasını başlatmaz.
