# MEGA Maintenance System — Kabul Edilmiş İş ve Veri Modeli Kararları

## 1. Amaç, tarih, sürüm ve karar durumu

| Alan | Değer |
| --- | --- |
| Sürüm / tarih | v0.1 / 12 Kasım 2026 |
| Durum | Aşağıdaki yedi iş kararı kullanıcı tarafından kabul edilmiştir; teknik tasarım ayrıntıları ayrıca onay bekler |
| Kaynak | Kullanıcının PR #6 için bildirdiği yedi karar |
| Kaynak belgeler | [REQUIREMENTS.md](REQUIREMENTS.md), [AUTHORIZATION_MODEL.md](AUTHORIZATION_MODEL.md), [INTERNAL_AUTHORIZATION_MODEL.md](INTERNAL_AUTHORIZATION_MODEL.md), [DOMAIN_MODEL.md](DOMAIN_MODEL.md), [AGENTS.md](../AGENTS.md) |
| Kapsam | Çoklu firma ilişkisi, ayrılma sonrası tarihsel erişim, seri numarası, tek aktif yerleşim, çoklu yazılım kurulumu, sürüm doğrulama ve ortak fiziksel envanter görünürlüğü |

Bu belge yeni SQL şeması, teknik mimari, uygulama veya üretim erişim ataması oluşturmaz. Yalnızca burada açıkça kabul edilen kararlar kesinleşmiştir. Diğer belgelerdeki taslak izin katalogları, rol eşleştirmeleri ve açık kararların tamamı onaylanmış sayılmaz. Mevcut kimlikler korunmuştur.

DD-01–DD-07 kabul edilmiş kararların kalıcı kimlikleridir. DD-07, DA-01 ve DA-02 ile ilişkili ortak envanter görünürlüğü alt kararıdır; mevcut DA kimliklerinin yerine geçmez. KT-01–KT-21 gelecekteki testler, KD-01–KD-09 hâlâ açık ayrıntılardır. Bu belgeyle açıkça çözülen kısımda eski taslak ifadesi yerine ilgili DD kararı esas alınır; kalan teknik ayrıntılar açık kalır.

### 1.1. PR #7 — Yeni saha bilgisiyle kapsam değerlendirmesi

Terminal işletmesinin uygulamanın müşterisi/kullanıcısı olduğu ve sağlayıcının bu işle ilgilenmediği yönündeki aktarım **ön bilgidir**, evrensel kural değildir. [STAKEHOLDER_MODEL.md](STAKEHOLDER_MODEL.md) bunu ayrıntılı olarak ayırır. Aşağıdaki DD orijinal metinleri, gerekçeleri, kabul kriterleri ve KT senaryoları PR #6'daki kabulün kaydı olarak aynen korunmuştur. Bu yeni not, sonraki metinlerdeki “firma” ifadesinin sağlayıcıya koşulsuz uygulanmamasını sağlar; yeni erişim ataması değildir.

| Önceki karar | Kabul geçmişi | Yeni kapsam durumu ve izlenebilirlik |
| --- | --- | --- |
| DD-01 / DA-01 | Orijinal kabul ve çoklu ilişkiyi temsil etme gerekçesi korunur | SV-01: çoklu sağlayıcı ilişkisi çoklu uygulama müşterisi değildir; müşteri bağlamına genelleme yeniden doğrulama bekler |
| DD-02 / DA-02 | İzinli kendi tarihsel kayıt erişimi ilkesi ve kabul geçmişi korunur | SV-02: işletmeci müşteri ilişkisinin mi, sağlayıcı ilişkisinin mi, her ikisinin mi sonlanması olduğu yeniden doğrulama bekler; hiç verilmemiş sağlayıcı hakkı oluşmaz |
| DD-07 | Ortak fiziksel görünümün orijinal kabulü ve özel kayıtları ayırma gerekçesi korunur | SV-03: sağlayıcı erişimine uygulanabilirlik **yeniden doğrulama bekliyor**; sırf ilişkiyle uygulama/portal hakkı yok; yetkili işletme kullanıcısının okuması ayrı |
| DD-03–DD-06 | Orijinal kararlar korunur | Yeni ön bilgiden doğrudan etkilenmez; açık teknik alt kararlar otomatik onaylanmaz |

Sağlayıcı için yeni varsayılan rol, izin, müşteri hesabı veya bağımsız yazılım kurulumu oluşturulmaz. MEGA iç notları ve firmaya özel servis/yazılım/kanıt verileri otomatik açılmaz. Yeni kapsam teyidi eski karar metinlerini sessizce yeniden yazmakla değil kullanıcı onaylı ayrı değerlendirmeyle yapılmalıdır; açık sorular STAKEHOLDER_MODEL.md PA-01–PA-07'dedir.

## 2. Yedi kabul edilmiş kararın gerekçesi ve kapsamı

Gerekçeler kullanıcının bildirdiği ihtiyaçların tasarımdaki etkisini açıklar; bilinmeyen MEGA prosedürleri veya organizasyon sorumlulukları eklenmez.

Karar gerekçeleri: DD-01 ortak terminali tek firmaya zorlamamayı, DD-02 güncel erişimin kesilmesiyle meşru kendi tarihsel kayıt erişimini birlikte korumayı sağlar. DD-03 eksik/tekrarlı seri nedeniyle cihaz kimliğinin karışmasını, DD-04 aynı fiziksel cihazın çelişen iki aktif yerde görünmesini önler. DD-05 bağımsız kurulum geçmişlerinin birbirini etkilemesini, DD-06 bildirimin veya güncellemenin kanıtsız doğrulanmış bilgiye dönüşmesini engeller. DD-07 ortak fiziksel envanteri görünür tutarken firmaya özel servis ve gizli içerik sınırını korur.

| Karar ID | Önceki karar bağlantısı | Kabul edilmiş karar ve gerekçesi | Kapsam sınırı |
| --- | --- | --- | --- |
| DD-01 | DA-01 | Bir terminal aynı anda birden fazla müşteri firmayla ilişkili olabilir. Firma–terminal ilişkisi ve kullanıcı erişimi ayrı kavramlardır; ilişki tek başına sınırsız işlem yetkisi vermez | İlişki türleri ve teknik temsil açık; müşteriye başka firmanın özel kayıtları açılmaz |
| DD-02 | DA-02 | Firma terminalden ayrılınca güncel terminal verilerine erişimi kapanır. Geçmişte kendisine ait olan ve ayrıca görüntüleme yetkisi bulunan tarihsel kayıtları görebilir | Diğer firmaların özel kayıtları görünmez; kayıt sahipliği ve tarihsel erişimin teknik ayrıntıları açık |
| DD-03 | DA-06 | Seri numarası opsiyoneldir; bilinmiyor/mevcut değil desteklenir. Tekrarda uyarı verilir; otomatik birleştirme veya sırf tekrar nedeniyle kayıt engeli olmaz. Kalıcı kimlik seriden bağımsızdır | Uyarı başka müşterinin gizli cihaz kimliğini veya varlığını sızdıramaz; güvenli uyarı yöntemi açık |
| DD-04 | DA-08 | Bir fiziksel cihazın aynı anda en fazla bir aktif kurulum konumu olabilir; çakışan aktif yerleşimler kabul edilmez. Cihaz sökülmüş, depoda veya konumu bilinmeyen olabilir | Kimlik ve geçmiş korunur; terminali bilinmeyen cihazın güvenli kayıt/erişim prosedürü ve kesin zaman modeli açık |
| DD-05 | DA-11 | Aynı terminalde aynı yazılım ürününün birden fazla bağımsız kurulumu olabilir; her kurulumun kalıcı kimliği, sürüm gözlemi ve güncelleme geçmişi ayrıdır | Bir kurulumun güncellemesi diğerini değiştirmez; bilinmeyen bilgisayar/cihaz bağı uydurulmaz |
| DD-06 | DA-12 | Sürümü yalnız ilgili işlem ve terminal için açık yetkili MEGA personeli, uygun dayanakla doğrulandı durumuna geçirebilir. Doğrulayan, zaman ve dayanak izlenebilir olmalıdır | Müşteri bildirimi doğrulanmadı kalır; bilinmiyor/doğrulanmadı/doğrulandı ayrıdır. Güncelleme doğrulama değildir; otomatik doğrulama onaylanmamıştır |
| DD-07 | DA-01, DA-02 | Aynı terminalle aktif ilişkili firmaların o terminale erişim yetkili kullanıcıları müşteriye gösterilebilir fiziksel envanteri görüntüleyebilir | Özel servis kayıtları, hassas firma verisi, gizli kanıt ve MEGA iç notları paylaşılmaz. Okuma düzenleme sağlamaz; ilişki bitince güncel envanter kapanır |

## 3. İş kuralları ve kabul kriterleri

Her satırın durumu **Kullanıcı tarafından kabul edilmiş iş kuralı**dır. Kabul kriterleri gelecekteki doğrulama hedefleridir; uygulamada geçtiği iddia edilmez.

| Karar ID | Test edilebilir kabul kriterleri | Açık kalan ayrıntı |
| --- | --- | --- |
| DD-01 | Aynı terminalde Firma A ve B'nin eşzamanlı aktif ilişkisi temsil edilebilir. Firma ilişkisinin varlığı, kullanıcının terminal/işlem yetkisi yokken okuma veya yazma sağlamaz | KD-01; ilişki tipi ve yönetim süreci |
| DD-02 | Ayrılan A firması kullanıcısının güncel terminal/envanter isteği reddedilir. A'ya geçmişte ait bir tarihsel kayıt yalnız ayrıca geçerli tarihsel görüntüleme yetkisiyle okunur. B'nin özel kaydı her iki durumda da açılmaz | KD-02/KD-03; sahiplik ve zaman sınırı |
| DD-03 | Seri boş/bilinmiyor/mevcut değil iken cihaz kalıcı kimlikle kaydedilebilir. Yetki dahilinde tekrarlı seri uyarı verir, ikinci fiziksel cihaz ayrı kimlikle kaydedilir; yalnız seri tekrarı nedeniyle otomatik engelleme veya birleştirme olmaz. Uyarı yetkisiz müşterinin varlığını/kimliğini açıklamaz | KD-04; uyarının gizliliği koruyan sunumu |
| DD-04 | Aynı cihaz için iki çakışan aktif konum kesinleşemez; eşzamanlı taşıma senaryosu da sınanır. İzinli taşıma aynı kimliği ve önceki yerleşimleri korur. Sökülmüş/depo/bilinmeyen yer, ikinci aktif konum yaratmayı gerektirmez | KD-05; dönem ve terminali bilinmeyen kayıt prosedürü |
| DD-05 | Aynı terminal ve ürün için iki kurulum ayrı kalıcı kimlikle oluşturulabilir. Birinin sürüm/güncelleme geçmişi değiştiğinde diğeri aynen kalır. Hedef bilgisayar bilinmiyorsa sahte cihaz bağı üretilmez | KD-06; kurulum ayırt edici alanları |
| DD-06 | Müşterinin sürüm bildirimi teyit olmadan doğrulanmadı kalır. Yalnız ilgili işlem ve terminale açık yetkili MEGA personeli uygun dayanakla doğrular; doğrulayan, zaman ve dayanak izlenir. Eksik izin/kapsam/dayanakla, müşteri rolüyle, salt güncelleme veya otomasyonla doğrulandı üretilemez | KD-07; yöntem, kanıt yeterliliği, izin adayının adı/rol eşleştirmesi |
| DD-07 | A/B aktif ilişkili ve terminal okumasına yetkiliyken ortak terminalin yalnız gösterilebilir fiziksel envanterini okuyabilir. B'nin özel talepleri, gizli kanıtı, kimlik bilgisi ve iç notları A yanıtına girmez. Salt envanter okuması yazma sağlamaz; ilişki bitince güncel envanter erişimi kesilir | KD-03/KD-08; gösterilebilir alanlar ve kayıt sınıflaması |

## 4. Müşteri, iç personel, envanter ve yazılım üzerindeki etkiler

- **Müşteri:** AM-01/AM-02'nin müdür/çalışan için kendi terminali sınırı korunur. Müdür çalışan izinlerini mevcut AM-03 sınırlarıyla yönetir; DD-07 başka firmadaki çalışanları yönetme yetkisi vermez. Gelecekteki firma üst yöneticisi yalnız kendi firmasının yetkili terminallerine erişir; ortak fiziksel envanter okumak diğer firmanın özel verilerini okumak değildir.
- **İç personel:** Kapsam ve işlem izni ayrıca gerekir. Sistem yöneticisi adıyla tüm müşterilere erişim verilmez. DD-06'daki yetkili MEGA doğrulaması kesindir; bu işlemin hangi aday izne/role atanacağı kesinleşmemiştir. IP-20 tek başına sürüm doğrulama izni kabul edilmez. IK-01–IK-10 kapsamındaki diğer iç kararlar açık kalır.
- **Fiziksel envanter:** Cihaz kimliği seriden bağımsızdır; tekrar uyarısı gizlilik sınırına tabidir. DD-07 müşteriye gösterilebilir güncel fiziksel envanter okumasını kapsar; cihazın bütün geçmişi, özel servis içeriği veya tüm kanıtları aynı kapsama sokulmaz.
- **Yazılım kurulumu:** Ürün-terminal çiftine tek kurulum zorunluluğu konmaz. Her kurulum ve doğrulama geçmişi ayrı izlenir. DD-07 yazılım envanterini veya yazılım kanıtlarını firmalar arasında otomatik paylaşma kararı değildir.

## 5. Ortak envanter okuması ve özel servis kayıtlarının ayrılması

Aşağıdaki erişimler sunucuda kayıt ve alan düzeyinde değerlendirilir; istemcinin firma/terminal ID'si veya yalnız ilişki kaydı yetki kanıtı değildir. Mevcut işlem izinleri, iç not yasağı ve varsayılan ret korunur.

| Durum / veri | İzin verilen sınır | Verilmeyen hak |
| --- | --- | --- |
| Aktif firma ilişkisi + o terminal için yetkili kullanıcı | DD-07 kapsamındaki müşteriye gösterilebilir fiziksel envanter okuması | Başka terminal, sınırsız işlem veya envanter düzenleme |
| Aynı terminalde Firma A'nın özel servis talebi | Yalnız uygun kayıt sahipliği ve görüntüleme yetkisi bulunan taraf | Firma B'ye salt ortak terminal ilişkisiyle erişim |
| Gizli kanıt, kimlik bilgisi, özel servis metni ve MEGA iç notu | İlgili özel erişim/görünürlük kuralları; iç not müşteriye hiçbir durumda açılmaz | Genel fiziksel envanter yanıtına karışması |
| A firmasının ilişkisi sona ermiş | A'ya geçmişte ait ve ayrıca görüntülemeye yetkili olduğu tarihsel kayıt | Güncel envanter/terminal görünümü; geçmiş yetkisinden yazma veya başka firmanın kaydına erişim |
| Aktif ilişki var, kullanıcının gerekli terminal/işlem yetkisi yok | Varsayılan ret | İlişkiyi kullanıcı ataması yerine kullanma |

Güncel envanterde paylaşılan fiziksel bir cihaz ile firmaya özel bir iş kaydının aynı cihaz kimliğini taşıması, iş kaydını paylaşılabilir yapmaz. Paylaşılan cihazın varlığı bu karar kapsamında görünür olsa da gizli servis, eski firma kaydı ve kanıtın varlığı/ayrıntısı dolaylı olarak sızdırılmamalıdır. Liste, toplam, arama, geçmiş veya varsa dışa aktarım da aynı sınırlara tabidir. Görünür alanların kesin listesi ve teknik ayırma yöntemi KD-03/KD-08'de açıktır.

İlişki sona erdikten sonra eski oturum, önbellek veya güncel terminal izni kalıntısı güncel erişimi sürdürmemelidir. Tarihsel erişim bağımsız yetkiyle sınırlıdır; firmanın bütün geçmişini veya cihazın tüm yaşamını otomatik açmaz. Kesin zaman ve devam eden istek davranışı KD-02/KD-09 kararıdır.

## 6. Cihaz ve yazılım geçmişine etkiler

DD-04 yerleşim sayısının tarihsel olarak çok olmasını engellemez; aynı anda en fazla bir aktif fiziksel konum bulunur. Cihazın durumu ve konum geçmişi ayrıdır. Söküm, depoda olma veya bilinmeyen yer olasılıkları kabul edilmiştir; bunların durum kodları ve ayrıntılı süreçleri icat edilmez. Terminali bilinmeyen cihazın güvenli prosedürü DA-10/KD-05 kapsamında açıktır.

DD-05 her kuruluma ayrı kimlik, sürüm gözlemi ve güncelleme geçmişi gerektirir. DD-06 doğrulama sırasında doğrulayan, zaman ve dayanak izlenebilirliğini gerektirir; önceki gözlemler kaybolmaz. Uygun kanıt türü, yeniden doğrulama, çelişen/geç bildirim, kayıt düzeltme ve veri saklama hâlâ tasarım gerektirir. Güncelleme, onaylı doğrulama işleminin yerine geçmez.

DD-02 cihaz veya yazılım kaydının fiziksel geçmişini herkese açmaz. İlişki ayrılığı sonrası erişimde “geçmişte kendi firmasına ait kayıt” ve “ayrıca görüntüleme yetkisi” birlikte aranır. Tarihsel ortak envanterin sahipliği ve zaman kesitleri KD-02/KD-03'te açık bırakılır; bu belirsizlik başka firmanın özel geçmişine erişim sağlamaz.

## 7. Olumlu ve olumsuz gelecekteki test senaryoları

**21 senaryonun hiçbiri bu görevde gerçek API/uygulama testi olarak çalıştırılmamıştır.** Firma A/B/C, ortak Terminal T ve ayrı Terminal U, örnek cihazlar ve kurulumlar sentetiktir. İzinli testte gerekli terminal, işlem ve tarihsel erişim yetkileri açık hazırlanır. Karara bağlı teknik ayrıntılar ilgili KD/DA kararı sonrası kesinleştirilir. Retlerde yetkisiz veri/değişiklik oluşmaması ve yanıtların hassas bilgi sızdırmaması sınanır.

| Test ID | Karar / tür | Senaryo | Beklenen sonuç | Kaynak gereksinim |
| --- | --- | --- | --- | --- |
| KT-01 | DD-01 / olumlu | A ve B aynı T terminaliyle eşzamanlı aktif ilişkilendirilir | İki ilişki birlikte temsil edilir; tek firma zorunluluğu nedeniyle reddedilmez | F-005 |
| KT-02 | DD-01 / olumsuz | Aktif ilişkili A'nın terminal/işlem yetkisi olmayan kullanıcısı T'yi okur/değiştirir | İlişki tek başına yetki sağlamaz; istek reddedilir | F-001, F-003 |
| KT-03 | DD-01 / olumsuz | T yetkili A kullanıcısı B'nin T'deki özel kaydını ister | Ortak ilişkiye rağmen özel kayıt ve hassas varlık bilgisi dönmez | F-002, N-001 |
| KT-04 | DD-02 / olumlu | T'den ayrılmış A için geçmişte A'ya ait kayıt ve açık tarihsel görüntüleme yetkisi hazırlanır | Yalnız izinli tarihsel kayıt okunur; güncel T envanteri açılmaz | F-005, F-025 |
| KT-05 | DD-02 / olumsuz | Ayrılmış A kullanıcısı aynı oturumdan güncel envanter veya B'nin özel tarihçesini ister | Her ikisi reddedilir; eski ilişki veya oturum erişimi sürdürmez | F-002, F-003, F-025 |
| KT-06 | DD-02 / olumsuz | Geçmiş kayıt A'ya aittir fakat kullanıcıya tarihsel okuma yetkisi verilmemiştir | Sahiplik tek başına yetmez; kayıt açılmaz | F-001, N-001 |
| KT-07 | DD-03 / olumlu | Serisi bilinmiyor ve mevcut değil olan cihazlar ayrı kaydedilir | Seri zorunlu tutulmaz; cihazlar ayrı kalıcı sistem kimliği alır | F-007 |
| KT-08 | DD-03 / olumlu | Yetki dahilinde aynı seriyle ikinci fiziksel cihaz kaydedilir | Uyarı verilir; sırf tekrar nedeniyle engellenmez veya otomatik birleştirilmez | F-007 |
| KT-09 | DD-03 / olumsuz | Seri tekrarı yalnız başka müşterinin gizli envanterindedir | Uyarı/yanıt gizli cihazın kimliğini veya varlığını doğrulatmaz; güvenli yöntem KD-04 ile sınanır | F-007, F-002, N-001 |
| KT-10 | DD-04 / olumlu | Cihazın izinli konum taşıması ve söküm/depo/bilinmeyen yer hazırlıkları yapılır | Aynı kimlik ve geçmiş korunur; iki aktif konum oluşmaz; ayrıntılı süreç KD-05'e bağlıdır | F-008, F-010 |
| KT-11 | DD-04 / olumsuz | Aynı cihaz için iki çakışan aktif konum veya eşzamanlı iki taşıma kesinleştirilir | Çelişen iki aktif yerleşim kabul edilmez; geçmiş kaybolmaz | F-008, F-010 |
| KT-12 | DD-04 / olumsuz | Terminali bilinmeyen cihazın son bilinen terminalinden müşteri erişimi türetilir | Onaylı güvenli prosedür olmadan erişim açılmaz, terminal uydurulmaz | F-008, F-003 |
| KT-13 | DD-05 / olumlu | T'de aynı ürün için iki bağımsız kurulum oluşturulur | Kalıcı kimlikleri, sürüm gözlemleri ve geçmişleri ayrıdır | F-011, F-012 |
| KT-14 | DD-05 / olumsuz | Birinci kurulum güncellenirken ikinciyi etkileme veya onun gözlemini bağlama denenir | İkinci kurulum değişmez; kurulumlar arası yanlış geçmiş bağı kabul edilmez | F-012, F-014 |
| KT-15 | DD-05 / olumsuz | Hedef bilgisayar bilinmeyen kurulum için kayıt açılır | Kaydetmek için bilgisayar/cihaz ilişkisi uydurulmaz | F-012 |
| KT-16 | DD-06 / olumlu | Açık işlem ve T kapsamı olan MEGA personeli uygun dayanakla sürümü doğrular | Doğrulandı durumu ile doğrulayan, zaman ve dayanak izlenebilir; önceki gözlem korunur | F-013, F-014 |
| KT-17 | DD-06 / olumsuz | Müşteri sürüm bildirir; yetkisiz MEGA personeli veya yanlış terminal yetkilisi doğrulamayı dener | Müşteri bildirimi doğrulanmadı kalır; yetkisiz doğrulandı geçişi reddedilir | F-001, F-013 |
| KT-18 | DD-06 / olumsuz | Dayanaksız işlem, salt güncelleme veya otomatik işlemle doğrulandı üretilmek istenir | Doğrulama oluşmaz; bilinmiyor/doğrulanmadı/doğrulandı karıştırılmaz | F-013, F-014 |
| KT-19 | DD-07 / olumlu | A ve B T ile aktif ilişkili; kullanıcıları T envanterini okumaya yetkilidir | Aynı gösterilebilir fiziksel envanter okunabilir; satırlar özel servis/kanıt/iç not içermez | F-007, F-025, F-026 |
| KT-20 | DD-07 / olumsuz | A kullanıcısı ortak cihaz üzerinden B özel talebi, gizli kanıtı, kimlik bilgisi veya iç not ister; envanteri değiştirmeyi dener | Salt ortak envanter okuması hiçbirini sağlamaz; veri sızmaz, yetkisiz yazma olmaz | F-002, F-026, N-001 |
| KT-21 | DD-07 / olumsuz | A'nın aktif ilişkisi biter; güncel envanter istenir. Ayrıca T müdürü/çalışanı U'yu veya diğer firmanın çalışan izinlerini yönetmeyi dener | Güncel erişim kapanır; kendi terminali ve AM-03 yönetim sınırı korunur; DD-02 tarihsel yolu ayrı değerlendirilir | F-001, F-003, F-025 |

## 8. Önceki belgelerle izlenebilirlik ve küçük düzeltmeler

| Karar | REQUIREMENTS.md | DOMAIN_MODEL.md | Yetkilendirme etkisi |
| --- | --- | --- | --- |
| DD-01 | F-005, Q-02 | DK-02/DK-03, DR-01/DR-02, DA-01, DT-02 | AM-04, kapsam değerlendirmesi; firma bağı erişim ataması değildir |
| DD-02 | F-002/F-025/N-001, Q-02 | DA-02/DA-14, DT-03, bölüm 6 | Güncel aktif ilişki ile izinli tarihsel kayıt yolu ayrılır |
| DD-03 | F-007, Q-04 | DK-05, DA-06, DT-08 | Seri uyarısı müşteri izolasyonunu aşamaz |
| DD-04 | F-008, Q-05 | DK-09, DR-09, DA-08, DT-11 | Kaynak/hedef kapsamı gerekir; DA-10 açık |
| DD-05 | F-012, Q-06 | DK-13, DR-14/DR-15, DA-11, DT-16 | Bağımsız kurulum kapsamı; ortak fiziksel okuma yazılım paylaşımı değildir |
| DD-06 | F-013/F-014, Q-06 | DK-14/DK-17, DA-12, DT-17 | İç personelde doğrulama için ayrıca işlem/terminal yetkisi; kesin izin/rol adı hâlâ öneri |
| DD-07 | F-002/F-025/N-001/F-026 | DA-01/DA-02, DT-21, bölüm 6/10 | P-02 ortak gösterilebilir fiziksel okuma ile sınırlandırılır; P-04 özel kayıtları açmaz; IP-02 iç kapsamı genişlemez |

Çelişki düzeltmeleri: terminalin firma sayısının, seri davranışının, aktif yerleşim sınırının ve çoklu yazılım kurulumunun tamamen belirsiz olduğu ifadeler güncellendi. Doğrulayan/zaman/dayanağın tutulup tutulmayacağı artık açık soru değildir. Başka müşterinin bütün verisini koşulsuz reddeden ifadeler, DD-07 ortak fiziksel görünümü ile özel kayıt izolasyonunu ayıracak şekilde daraltıldı. Firma ayrılığının tüm geçmişi de kapattığı yorumu yerine DD-02 koşullu tarihsel erişimi belirtildi.

Bu düzenleme yeni teknik mimari, tablo, rol veya izin kataloğu oluşturmaz. Eski F/N/Q/AM/P/IP/IK/DK/DR/DT/DA kimlikleri korunur. İlgili test metinleri kabul edilmiş iş kararlarına uyarlanır; eski test sayıları değişmez. Yeni kararların olumlu/olumsuz kapsamı bu belgedeki 21 KT senaryosundadır.

## 9. Hâlâ açık ve onay bekleyen ayrıntılar

| Açık ayrıntı ID | Kesinleşmemiş konu | İlgili kaynak ve sınır |
| --- | --- | --- |
| KD-01 | Firma–terminal ilişki tipleri, alanları, bağ kurma/sonlandırma sorumlusu ve teknik temsil | DA-01/DA-03, Q-02; çoklu aktif firma kararı artık açık değildir |
| KD-02 | Kayıt sahipliğinin tanımı, olay dönemi, tarihsel kayıtların nasıl seçileceği ve ayrıca okuma yetkisinin nasıl atanacağı | DA-02/DA-14, Q-17; kendi geçmiş kaydı + açık görüntüleme birlikte gerekir |
| KD-03 | Tarihsel ortak envanterin sahipliği, terminalden ayrılma/devir sırasında özel ve ortak kayıtların ayrımı | DD-02/DD-07; güncel ortak görünüm bütün cihaz geçmişi demek değildir |
| KD-04 | Gizli müşteri cihazının varlığını doğrulatmayan tekrar uyarısı, kontrol kapsamı ve yanıt biçimi | DA-06, AK-12/IK-12; gizliliği aşan global tekrar bilgisi sunulmaz |
| KD-05 | Etkin dönem/zaman çakışması, söküm/depo süreçleri, geçmiş düzeltme ve terminali bilinmeyen cihazın güvenli prosedürü | DA-08/DA-09/DA-10/DA-13; en fazla bir aktif konum kesindir |
| KD-06 | Kurulum etiketi/ayırt edici alanları ve varsa hedef bilgisayar ilişkisinin kanıtı | DA-11, Q-06; çoklu kurulum kesindir, sahte cihaz bağı kurulmaz |
| KD-07 | Uygun doğrulama yöntemi/kanıt yeterliliği, doğrulama izninin adı/rolü, yeniden teyit ve çelişen gözlem yönetimi | DA-12, Q-06, IK-06; doğrulayan/zaman/dayanak izlenebilirliği kesindir |
| KD-08 | Müşteriye gösterilebilir fiziksel alan listesi; özel kayıt, gizli kanıt ve hassas alan sınıflaması; yazılım görünürlüğü | Q-12, DA-15; DD-07 sadece fiziksel envanterdir, özel kayıtlar ve iç notlar açılmaz |
| KD-09 | Aktif ilişki sonlandırmanın devam eden isteklere, eski oturum/önbelleğe ve denetim kayıtlarına teknik yansıması | AK-05/AK-06, IK-08/IK-10; yeni güncel erişimin kapanması kesindir |

Önerilen sonraki adım, ortak/özel kayıt ayrımını ve tarihsel sahipliği KD-02/KD-03/KD-08 kapsamında, güvenli seri uyarısını KD-04 kapsamında ve sürüm doğrulama dayanağını KD-07 kapsamında incelemektir. Diğer DA/AK/IK kararları, teknoloji ve üretim kişisel veri kapsamı bu yedi kararla kendiliğinden onaylanmaz.
