# MEGA Maintenance System — Sistem Gereksinimleri

## 1. Belge durumu, sürüm ve kapsam

| Alan | Değer |
| --- | --- |
| Sürüm | v0.1 — PR #2 inceleme düzeltmesi 1 |
| Tarih | 12 Kasım 2026 |
| Belge durumu | Gereksinim analizi taslağı; kullanıcı incelemesi ve nihai onayı bekleniyor |
| Amaç | İhtiyaçları izlenebilir gereksinimlere dönüştürmek, doğrulama ölçütlerini ve karar boşluklarını ortaya koymak |
| Kapsam | Müşteri, terminal, konum, fiziksel ekipman, yazılım envanteri, servis, arıza, bakım, devreye alma ve saha operasyonları |
| Onay sınırı | Bu belgenin hazırlanması veya PR'ın birleştirilmesi, gereksinimlerin nihai iş onayı ya da mimari uygulama onayı yerine geçmez |

Bu belge bir uygulama, veritabanı şeması veya mimari tasarım değildir. Kullanıcının belirttiği ihtiyaçlar da nihai kapsam onayına tabidir. Aşağıdaki kabul kriterleri, ihtiyaçların doğrulanması için taslak ölçütlerdir; ayrıntı ekleyen kriterler ayrıca incelenmelidir. Belirsiz iş kuralları için karar verilmeden ilgili geliştirme başlatılmamalıdır.

İstisna: [DOMAIN_DECISIONS.md](DOMAIN_DECISIONS.md) içindeki DD-01–DD-07 kullanıcı tarafından kabul edilmiştir. Aşağıdaki ilgili gereksinimler bu kararlarla birlikte okunur; kalan alanlar, teknik yöntemler ve rol/izin eşleştirmeleri hâlâ onay bekler.

PR #7 kapsam notu: [STAKEHOLDER_MODEL.md](STAKEHOLDER_MODEL.md) terminal işletmesi, sağlayıcı ve uygulama müşterisini ayırır. İşletmecinin temel müşteri adaylığı ön bilgidir; her sağlayıcı müşteri/kullanıcı sayılmaz. F-004/F-005/Q-02 ile F-002/F-025'te DD-01/DD-02/DD-07'ye dayanan ifadelerin sağlayıcı bağlamına uygulanabilirliği SV-01–SV-03 kapsamında yeniden doğrulama bekler. Eski kabul geçmişi korunur; sağlayıcı ilişkisi yeni hesap, güncel veya tarihsel erişim üretmez. DD-03–DD-06 bu bilgiden doğrudan etkilenmez.

### 1.1. Kaynak ve durum gösterimi

- **K01–K17:** Bu görevin kullanıcı mesajındaki, aynı numaralı 17 ihtiyaç maddesi.
- **S:** Aynı mesajdaki kritik sınırlar ve görev kısıtları.
- **A:** Kök dizindeki AGENTS.md geliştirme kuralları.
- **R1–R4:** PR #2 için kullanıcının bu incelemede bildirdiği sırasıyla servis talebi yaşam döngüsü, kapsam adayları, sürüm doğrulama ve nihai tamamlanma düzeltmeleri.
- **Ö:** Bu analizde sunulan ek öneri; kullanıcı tarafından bildirilmiş gereksinim değildir.

Her gereksinim satırında kaynak ve aşağıdaki durumlardan biri bulunur:

| Durum | Anlam |
| --- | --- |
| Kullanıcı tarafından belirtilmiş | İhtiyaç kullanıcı tarafından ifade edilmiştir; ayrıntılar ve nihai kabul henüz onaylanmış sayılmaz |
| Öneri / onay bekliyor | Ek çözüm, kalite ölçütü veya kapsam önerisidir; onaysız uygulanmaz |
| Belirsiz / bilgi gerekli | İlgili beklenti veya sınır bilinmektedir, ancak test veya uygulama için bilgi/karar eksiktir |

F-xxx fonksiyonel, N-xxx fonksiyonel olmayan gereksinimleri; C-xxx kapsam adaylarını, Q-xx açık kararları tanımlar. Mevcut kimlikler korunur; kaldırılan kimlikler başka bir konuya atanmaz. Kriterler yalnızca sentetik verilerle doğrulanmalıdır. Henüz yazılım geliştirilmediğinden bu belgede hiçbir kabul kriterinin geçtiği iddia edilmez.

Bu revizyonda 32 fonksiyonel ve 14 fonksiyonel olmayan gereksinim (toplam 46), bunlardan ayrı 6 kapsam adayı ve 20 açık soru vardır. F-028–F-033 emekliye ayrılmıştır; yeni aday kimlikleriyle eşleştirmeleri bölüm 8.1'dedir ve gereksinim sayısına dahil değildir.

### 1.2. Terimler ve kesinlik sınırları

| Terim | Bu belgede kullanım |
| --- | --- |
| Müşteri | Uygulamanın müşteri bağlamındaki kuruluş; terminalde faaliyet gösteren her sağlayıcı otomatik müşteri değildir. Gerçek taraflar STAKEHOLDER_MODEL.md PA-01 ile doğrulanır; örnekler sentetiktir |
| Terminal | Kullanıcının terminal olarak adlandırdığı operasyon birimi; müşteriyle kesin ilişki kuralları Q-02 kapsamında netleştirilecektir |
| Konum | Terminal içinde hiyerarşik olarak tanımlanan yer; katman adları ve derinliği sabit kabul edilmez |
| Bildiren kişi | Arıza veya servis ihtiyacını ileten kişi; sistem kullanıcısı olması zorunlu kabul edilmez |
| Kaydı oluşturan kişi | Talebi sisteme giren kullanıcı; bildiren kişiden ayrı bilgidir |
| Güncel durum | MEGA iş kayıtlarının son kaydedilmiş durumu; canlı sensör verisi veya ekipmanın anlık fiziksel sağlığı değildir |

## 2. Proje amacı ve başarı ölçütleri

MEGA Maintenance System, endüstriyel tesislerde müşteri, terminal, fiziksel ekipman, yazılım envanteri, teknik servis, arıza, bakım ve saha operasyonlarını tek bir web platformunda yönetmeyi amaçlar. Hedef, güvenli, test edilmiş ve ileride kurumsal sunucuda yayımlanabilir bir sistemdir. Kurumsal sunucuya uygunluk, henüz bir dağıtım yöntemi veya teknoloji seçildiği anlamına gelmez.

Aşağıdaki başarı ölçütleri kullanıcı incelemesine sunulan doğrulama çerçevesidir; ölçüm sonuçları mevcut değildir:

| Ölçüt | İlgili gereksinimler | Başarının doğrulanması |
| --- | --- | --- |
| Veri sınırlarının korunması | F-001–F-003, F-025–F-027, N-001 | Farklı sentetik müşteri ve terminal yetkilerinde izin verilen ve reddedilen erişimlerin otomatik testleri |
| Envanter ve iş kayıtlarının izlenmesi | F-004–F-024 | Kayıttan geçmiş görüntülemeye kadar ilgili kabul senaryolarının doğrulanması |
| Bilinmeyen verinin dürüst gösterimi | F-013, F-014 | Bilinmeyen/doğrulanmamış sürümün gerçek sürümden ayrılması ve sahte değer üretilmemesi |
| Müşteriye uygun görünürlük | F-025–F-027 | Yetki sınırları, iç not gizliliği ve kayıt güncelliği anlamının doğrulanması |
| İşletime hazırlık | N-002–N-012 | Onaylanacak kalite hedefleri ve ortamda güvenlik, yedekleme, erişilebilirlik ve test kanıtları |
| Maliyet sınırına uyum | N-013 | Ek ücret gerektiren servis, API, hosting veya lisans bağımlılığı oluşturulmaması |

Performans, kapasite, yedek kurtarma ve erişilebilirlik hedefleri henüz sayısallaştırılmamıştır; bu alanlar için başarı iddiasından önce Q-13–Q-17 yanıtlanmalıdır.

### 2.1. Nihai teslim ve ürün kabulü

Aşamalı geliştirme, asgari uygulanabilir ürün (MVP) veya ilk sürümün tamamlanması projenin bütünüyle bittiği anlamına gelmez. Nihai teslim/ürün kabulü için kullanıcı tarafından onaylanmış kapsamın tamamı karşılanmalı; otomatik ve uçtan uca testler, müşteri/terminal yetki izolasyonu, güvenlik kontrolleri, yedekten geri yükleme denemesi ve onaylanan ortamda dağıtım doğrulaması başarılı kanıtlarla sunulmalıdır (N-014; kaynak R4). Herhangi birinin eksikliği nihai kabulün tamamlanmadığı şeklinde raporlanmalıdır.

Kabul, yalnızca ilk sürüme alınan alt kümeye göre verilmez. Nihai kapsamın değiştirilmesi veya bir konunun ertelenmesi açık kullanıcı kararıyla kaydedilir. Test hedefleri, güvenlik kontrol kapsamı, kurtarma eşikleri, dağıtım ortamı ve kabul yetkilisi Q-13–Q-16 ve Q-20 ile netleştirilir; burada sayısal hedef veya teknoloji seçimi yapılmaz.

## 3. Paydaşlar ve kullanıcı rolleri

Bu bölümdeki roller bir yetki matrisi değildir. Aynı kişinin birden fazla sorumluluk üstlenmesi veya ayrı rol gerekip gerekmediği henüz kararlaştırılmamıştır.

| Paydaş / rol adayı | İhtiyaç veya sorumluluk | Kaynak / durum |
| --- | --- | --- |
| Gereksinim sahibi kullanıcı | Kapsamı, iş kurallarını ve öncelikleri onaylamak | S, A / Kullanıcı tarafından belirtilmiş |
| MEGA iç personeli | Yetkisi kapsamında envanter ve operasyon kayıtlarıyla çalışmak | K01, K06, K08 / Kullanıcı tarafından belirtilmiş |
| Dış müşteri kullanıcısı | Yetkili terminal ve ilgili iş kayıtlarını görmek, talep iletmek | K01, K06, K11 / Kullanıcı tarafından belirtilmiş |
| Teknik servis / saha personeli | Atanan işler, ziyaretler ve çalışma raporlarıyla ilgili görevler; kesin yetkileri belirlenmeli | K08 / Belirsiz / bilgi gerekli |
| Operasyon / bakım koordinasyon sorumlusu | Atama ve planlama sorumluluklarının ayrı bir rol olarak ele alınması | Ö / Öneri / onay bekliyor |
| Sistem yönetimi sorumlusu | Kullanıcı ve erişim yönetimi görevlerinin ayrı bir rol olarak ele alınması | Ö / Öneri / onay bekliyor |
| Kurumsal altyapı sorumlusu | Yayımlama, yedekleme ve işletim sorumluluğunun belirlenmesi | Ö / Öneri / onay bekliyor |

İç personelin tüm müşterilere erişebildiği veya her müşteri kullanıcısının kendi müşterisindeki tüm terminallere erişebildiği varsayılmamalıdır. Ayrıntılı rol, işlem ve veri kapsamı matrisi Q-01 ile onaylanmalıdır.

## 4. Ana kullanım senaryoları

Senaryolar ihtiyaçların okunmasını kolaylaştırır; ayrıntılı kabul kriterleri bölüm 5 ve 7'deki kimliklerdedir. İşlemler her zaman yetkili kullanıcı ve sentetik kayıtlarla değerlendirilir.

| Senaryo | Akış ve beklenen sonuç | İlgili gereksinimler |
| --- | --- | --- |
| Müşteri ve terminal tanımlama | İç personel müşteri/terminali kaydeder; terminal içinde gereken konum ağacını oluşturur | F-004–F-006 |
| Fiziksel ekipmanı izleme | Cihaz kaydedilir, konumu ve yaşam döngüsü izlenir; taşındığında geçmişten önceki ve yeni konumu okunur | F-007–F-010 |
| Yazılım kurulumunu izleme | Terminaldeki ürün ve kurulum kaydedilir; bilinmeyen sürüm belirtilir, doğrulanan sürüm ve güncelleme geçmişi izlenir | F-011–F-014 |
| Müşterinin talep açması | Yetkili müşteri ilgili terminal için talep iletir; bildiren ve kaydı oluşturan bilgileri ayrı tutulur | F-015, F-017 |
| Talebin yaşam döngüsünü izleme | Talep kendi durumuyla güncellenir; zaman damgalı değişiklikler ve müşteriye izin verilen geçmiş izlenir; iş emri durumu ayrı tutulur | F-035–F-038 |
| Telefon/e-posta sonrası kayıt | MEGA personeli manuel talep açar; asıl bildiren ile kayıt yapan karıştırılmaz; otomatik posta alma varsayılmaz | F-016, F-017 |
| Servis ve saha işini yürütme | İş emri, sorumlu ataması, ziyaret, rapor ve durum geçmişi izlenir; resmî adımlar ayrıca netleştirilir | F-018–F-022 |
| Bakım ve devreye alma takibi | Bakım planı ile gerçekleşen kayıt ayırt edilir; yeni terminal veya cihazın devreye alma kayıtları izlenir | F-023, F-024 |
| Müşterinin durumu izlemesi | Portal yalnızca yetkili kayıtları ve müşteriye açık açıklamaları gösterir; iç notları gizler | F-025–F-027 |

## 5. Modül bazında fonksiyonel gereksinimler

### 5.1. Erişim ve veri kapsamı

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-001 | MEGA iç personeli ve dış müşterilerin erişimi yetkiye göre ayrılmalı | Onaylanan yetki matrisiyle aynı işlem için izinli kullanıcı başarılı olur; yetkisiz kullanıcı arayüzden ve doğrudan arka uç isteğiyle işlem yapamaz. Matris Q-01'e bağlıdır | K01 / Kullanıcı tarafından belirtilmiş |
| F-002 | Müşteri bazında özel kayıtlar arka uçta izole edilmeli | A kullanıcısı B'nin özel kaydını okuyamaz/değiştiremez; listede de göremez. DD-07 koşullarında ortak terminalin gösterilebilir fiziksel envanteri okunabilir; bu, B özel kaydı veya yazma yetkisi sağlamaz. Ayrılan firmanın tarihsel erişimi yalnız DD-02 koşullarıyla mümkündür | K13, A, DD-02/DD-07 / Kullanıcı tarafından belirtilmiş |
| F-003 | Aynı müşteri içindeki terminal yetkileri arka uçta uygulanmalı | Yalnızca Terminal A yetkisi bulunan kullanıcı Terminal B'nin envanter, talep, bakım ve çalışma kayıtlarını doğrudan istekle okuyamaz veya değiştiremez | K11, K13 / Kullanıcı tarafından belirtilmiş |

### 5.2. Müşteri, terminal ve konum

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-004 | Müşteri kayıtları yönetilebilmeli | Yetkili kullanıcı sentetik müşteri oluşturur; kaydedilen, onaylanmış alanları tekrar açıp doğrular. Zorunlu alanlar Q-02 ile belirlenir | K02 / Kullanıcı tarafından belirtilmiş |
| F-005 | Terminal kayıtları ve müşteriyle ilişkileri izlenebilmeli | Aynı terminal birden fazla firmayla eşzamanlı aktif ilişkilendirilebilir; ilişki tek başına kullanıcı yetkisi vermez. Firma ayrılınca güncel erişim kapanır, izinli kendi tarihsel kayıt erişimi ayrı değerlendirilir; özel kayıtlar diğer firmaya açılmaz | K02, DD-01/DD-02/DD-07 / Kullanıcı tarafından belirtilmiş |
| F-006 | Terminal konum ağacı ihtiyaca göre derinleştirilebilmeli | En az beş katmanlı sentetik bir ağaçta yeni alt konum eklenir ve tam üst konum yolu görüntülenir; çözüm sabit sayıda adlandırılmış katmana bağlı olmaz. Döngü ve terminal dışı üst konum engelleri ek öneridir, Q-03 ile değerlendirilir | K02 / Kullanıcı tarafından belirtilmiş |

### 5.3. Fiziksel ekipman envanteri

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-007 | Her fiziksel cihazın ayırt edilebilir kimliği, türü, üreticisi/modeli ve varsa seri numarası kaydedilebilmeli | Kalıcı kimlik seriden bağımsızdır. Seri opsiyoneldir; bilinmiyor/mevcut değil desteklenir. Tekrarda gizlilik koruyan uyarı verilir, sırf tekrardan otomatik engel/birleştirme yapılmaz; başka müşterinin gizli cihaz kimliği/varlığı sızmaz. Diğer alanlar ve katalog Q-04'e bağlıdır | K03, S, DD-03 / Kullanıcı tarafından belirtilmiş |
| F-008 | Cihazın kurulum konumu terminalin konum ağacıyla ilişkilendirilmeli | Aynı cihazda en fazla bir aktif kurulum konumu olabilir; çakışan yerleşim reddedilir. Taşımada kalıcı kimlik/geçmiş korunur. Sökülmüş/depo/bilinmeyen yer desteklenir; terminali bilinmeyen cihazın güvenli prosedürü Q-04/Q-05 ile netleştirilir | K03, DD-04 / Kullanıcı tarafından belirtilmiş |
| F-009 | Cihaz yaşam döngüsü izlenebilmeli | Q-05 ile onaylanan yaşam döngüsü durumlarından birine geçiş yapıldığında cihazın mevcut durumu ve önceki durum kaydı doğrulanabilir; durum adları bu belgede kesinleştirilmez | K03 / Kullanıcı tarafından belirtilmiş |
| F-010 | Cihaz taşıma ve geçmiş kayıtları tutulmalı | Sentetik cihazın yetki kapsamında onaylanan iki konum arasındaki taşınması sonrasında önceki konum, yeni konum ve işlem geçmişi görülebilir. Terminaller/müşteriler arası taşıma Q-05 onayı olmadan varsayılmaz | K03 / Kullanıcı tarafından belirtilmiş |

### 5.4. Yazılım envanteri

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-011 | Terminalde kurulu MEGA yazılımları ürün bazında izlenebilmeli | Sentetik terminale iki farklı ürün kurulumu kaydedilir; her biri doğru terminal ve ürün bilgisiyle listelenir | K04 / Kullanıcı tarafından belirtilmiş |
| F-012 | Ürün ile kurulum kaydı ayrıştırılmalı | Aynı ürün aynı terminalde birden çok bağımsız kurulumla izlenebilir; her kurulumun kalıcı kimliği, sürüm gözlemi ve güncelleme geçmişi ayrıdır. Birini güncellemek diğerini değiştirmez; bilinmeyen hedef bilgisayar/cihaz uydurulmaz | K04, DD-05 / Kullanıcı tarafından belirtilmiş |
| F-013 | Sürüm bilgisi bilinmiyor, doğrulanmadı ve doğrulandı durumlarıyla ayrıştırılabilmeli | Üç durum ayrıdır; müşteri bildirimi teyit edilmedikçe doğrulanmadı kalır. Yalnız ilgili işlem/terminal için açık yetkili MEGA personeli uygun dayanakla doğrulandı yapabilir. Müşteri, yetkisiz personel veya salt güncelleme bunu sağlayamaz; otomatik doğrulama onaylanmamıştır | K05, R3, DD-06 / Kullanıcı tarafından belirtilmiş |
| F-014 | Sürüm, güncelleme ve doğrulama değişikliklerinin geçmişi izlenebilmeli | Önceki değer ve doğrulama durumları korunur; doğrulayan, zaman ve dayanak izlenebilir olmalıdır. Kanıt yeterliliği, yöntem ve diğer ayrıntılar Q-06'da açıktır. Güncelleme tek başına doğrulama değildir; otomatik keşif/uzaktan güncelleme varsayılmaz | K04, K05, R3, DD-05/DD-06 / Kullanıcı tarafından belirtilmiş |

### 5.5. Arıza ve servis talepleri

Servis talebi ile iş emri ayrı kayıtlardır. Talebin kendi durumu ve geçmişi bulunur; iş emri durumunun değişmesi talebin otomatik kapandığı veya yeniden açıldığı anlamına gelmez. Aralarındaki ilişki Q-07, olası etkileşim kuralları Q-09 ile onaylanmalıdır.

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-015 | Müşteri portalından arıza ve servis talebi açılabilmeli | Yetkili müşteri kendi yetkili terminali için talep açar; kayıt tekrar görüntülenir. Yetkisiz terminal seçimi doğrudan arka uç isteğinde de reddedilir | K06 / Kullanıcı tarafından belirtilmiş |
| F-016 | MEGA personeli e-posta veya telefon görüşmesi sonrası manuel talep açabilmeli | İç personel sentetik bir telefon bildirimi ve e-posta bildirimi için ayrı manuel kayıtlar açar; kayıt yapan kişi doğrulanır. E-posta kutusu entegrasyonu bu kriterin parçası değildir | K06 / Kullanıcı tarafından belirtilmiş |
| F-017 | Talebi bildiren kişi ile sistemde kaydı oluşturan kişi ayrı tutulmalı | İç personelin başka kişi adına açtığı talepte iki bilgi farklı olarak saklanır ve yetkili görünümde ayrı etiketlerle gösterilir; müşterinin kendisi açtığında da alanların anlamı korunur | K07 / Kullanıcı tarafından belirtilmiş |
| F-035 | Servis talebinin kendi mevcut durumu izlenebilmeli | Q-09 ile onaylanan durumlar kullanılarak sentetik talebin mevcut durumu kaydedilip tekrar okunur; ilişkili iş emrinin durumu ayrı gösterilir ve talebin yerine kullanılmaz. İş emri oluşturulmadan da talep durumu izlenir | R1; K06, K08 ile ilişkili / Kullanıcı tarafından belirtilmiş |
| F-036 | Servis talebi yalnızca yetkili kullanıcı tarafından onaylanan kurallarla güncellenebilmeli | Q-01 ve Q-09 onayı sonrası yetkili kullanıcının izinli alan/durum değişikliği kaydedilir; yetkisiz kullanıcı veya izin verilmeyen geçiş doğrudan arka uç isteğinde reddedilir ve talep değişmez. Durum adları, kapanış ve yeniden açma kuralları onay öncesi belirlenmez | R1; K01, K13 ile ilişkili / Kullanıcı tarafından belirtilmiş |
| F-037 | Talep değişikliklerinin zaman damgalı geçmişi tutulmalı | İki yetkili güncellemeden sonra talepte değişen alanların önceki/sonraki değerleri, işlemi yapan ve zaman damgaları yetkili görünümde sırayla okunur; bir durum değişikliği de senaryoya dahil edilir. Reddedilen güncelleme başarılı değişiklik gibi görünmez. Alan kapsamı Q-09, hassas bilgi ve saklama Q-17 ile onaylanır | R1 / Kullanıcı tarafından belirtilmiş |
| F-038 | Talebin durumu ve izin verilen geçmişi müşteriye yetki dahilinde gösterilmeli | Q-09 ve Q-12 ile görünürlüğü onaylanan mevcut durum ve zaman damgalı geçmiş yetkili müşteriye gösterilir; iç notlar ve paylaşılmayan değişiklik alanları arka uç yanıtına girmez. Başka müşteri/terminalin talep durumuna ve geçmişine doğrudan istek reddedilir | R1; K11–K13 ile ilişkili / Kullanıcı tarafından belirtilmiş |

### 5.6. İş emirleri ve saha operasyonları

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-018 | İş emirleri izlenebilmeli | Yetkili kullanıcı sentetik iş emri oluşturur ve tekrar görüntüler. Talep–iş emri ilişkisinin zorunluluğu ve çokluğu Q-07 ile onaylandıktan sonra ilgili bağ senaryoları doğrulanır | K08 / Kullanıcı tarafından belirtilmiş |
| F-019 | İş sorumluları atanabilmeli | Onaylanan atama yetkisiyle sorumlu atanır; iş kaydı doğru sorumluyu gösterir; yetkisiz atama reddedilir. Tek/çoklu sorumlu ve yeniden atama kuralları Q-07'ye bağlıdır | K08 / Kullanıcı tarafından belirtilmiş |
| F-020 | Saha ziyaretleri izlenebilmeli | Yetkili kullanıcı sentetik ziyaret kaydı oluşturur ve ilgili terminal/iş bağlamında bulur. Zorunlu alanlar ve planlanan/gerçekleşen ziyaret ayrıntıları Q-08 ile belirlenir | K08 / Kullanıcı tarafından belirtilmiş |
| F-021 | Çalışma raporları kaydedilebilmeli | Yetkili kullanıcı bir çalışmanın raporunu kaydeder ve ilgili iş kaydından okur; iç not ve müşteriye açık içerik ayrımı F-026 ile korunur. Resmî rapor alanları Q-08'e bağlıdır | K08 / Kullanıcı tarafından belirtilmiş |
| F-022 | İşlerin durumu ve geçmişi izlenebilmeli | Q-09 ile onaylanan iki durum arasında değişiklik yapılır; mevcut durum ile önceki durum ve değişiklik sırası doğrulanır. Kapanış/onay adımları varsayılmaz | K08 / Kullanıcı tarafından belirtilmiş |

### 5.7. Bakım ve devreye alma

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-023 | Periyodik/önleyici bakım planları ve gerçekleşen bakım kayıtları izlenebilmeli | Sentetik bir plan ve buna bağlı gerçekleşen bakım kaydı ayrı olarak görüntülenir; yalnızca plan oluşturmak tamamlanmış bakım olarak görünmez. Periyot, erteleme ve kontrol listeleri Q-10 ile onaylanmalıdır | K09 / Kullanıcı tarafından belirtilmiş |
| F-024 | Yeni terminal veya cihazın devreye alma süreci izlenebilmeli | Bir sentetik terminal ve bir cihaz için devreye alma kaydı ilgili varlıkla ilişkilendirilip görüntülenir. Süreç aşamaları ve tamamlanma koşulları Q-11 ile kararlaştırıldıktan sonra sınanır | K10 / Kullanıcı tarafından belirtilmiş |

### 5.8. Müşteri portalı ve görünürlük

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-025 | Portal yalnızca yetkili terminalleri ve kayıt görünürlüğüne uygun verileri göstermeli | Aktif ilişkili firmaların yetkili kullanıcıları DD-07 gösterilebilir fiziksel envanterini görür; özel talep/bakım/çalışma kayıtları kendi yetki/sahiplik sınırındadır. Başka terminal açılmaz. İlişki bitince güncel erişim kapanır; DD-02'nin ayrıca yetkili kendi tarihsel kayıt yolu ayrı kalır | K11, DD-02/DD-07 / Kullanıcı tarafından belirtilmiş |
| F-026 | Müşteriye açık açıklamalar ile yalnızca iç personele görünür notlar kesin ayrılmalı | Aynı işte farklı sentetik içerikler kaydedilir; müşteri açık açıklamayı görür, iç notu arayüzde veya arka uç yanıtında alamaz. İç not yetkisi ayrıca matrisle belirlenir | K12, K13 / Kullanıcı tarafından belirtilmiş |
| F-027 | Portalın güncel durumu MEGA iş kayıtlarının güncelliğini ifade etmeli | Bir iş durumu değiştirildiğinde portal yetki dahilinde son kaydedilen durumu gösterir; ekran bunu canlı sensör durumu olarak sunmaz. Yenileme yöntemi ve azami gecikme Q-12 ile belirlenir | K11, S / Kullanıcı tarafından belirtilmiş |

### 5.9. Ek fonksiyon önerisi

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-034 | Onaylanırsa portalda son iş kaydı güncelleme zamanı gösterilebilmeli | Onaylanırsa sentetik bir durum değişikliğinin kayıt zamanı portalda doğrulanır ve kullanılan saat dilimi anlaşılır biçimde belirtilir; cihazın canlı ölçüm zamanı gibi gösterilmez | Ö; K11 ve S ile ilişkili / Öneri / onay bekliyor |

## 6. Gereksinim izlenebilirliği ve kabul yönetimi

Bölüm 5 ve 7'de her gereksinimin benzersiz kimliği, açıklaması, kabul kriteri, kaynağı ve durumu birlikte verilmiştir. Aşağıdaki eşleştirme kullanıcı ihtiyaçlarının kaybolmadığını denetlemek içindir; gereksinimleri tekrar tanımlamaz.

| Kullanıcı kaynağı | İlgili gereksinimler |
| --- | --- |
| K01 | F-001–F-003 |
| K02 | F-004–F-006 |
| K03 | F-007–F-010 |
| K04 | F-011, F-012, F-014 |
| K05 | F-013, F-014 |
| K06 | F-015, F-016, F-035–F-038 (R1 ile ayrıntılandırıldı) |
| K07 | F-017 |
| K08 | F-018–F-022 |
| K09 | F-023 |
| K10 | F-024 |
| K11 | F-025, F-027 |
| K12 | F-026 |
| K13 | F-002, F-003, F-026, N-001 |
| K14 | C-001–C-005; yalnızca kapsam adayları |
| K15 | C-006; hedef proje alanı, yöntem veri uygunluğuna bağlı |
| K16 | N-002–N-012; ek kalite önerileri ayrıca işaretlidir |
| K17 | N-013 |
| R1 | F-035–F-038; talebin bağımsız yaşam döngüsü |
| R2 | C-001–C-006; eski kimlik eşleştirmesi bölüm 8.1 |
| R3 | F-013, F-014; Q-06 ile doğrulama ayrıntıları |
| R4 | N-014; bölüm 2.1 ve nihai kabul |

Bir gereksinim onaylandığında onaylayan kişi, tarih, ilgili kimlikler ve kabul edilen sürüm kayıt altına alınmalıdır. Bu kayıt yöntemi bir süreç önerisidir; mevcut onay varmış gibi doldurulmamıştır. Kabul kriteri eksik karara bağlıysa ilgili Q-xx çözülene kadar test tamamlandı sayılmamalıdır. Uygulama görevleri ve otomatik testler ilgili F-xxx/N-xxx kimliklerine bağlanmalıdır (A). Mimari, şema ve yetki değişiklikleri ayrıca ön onaya tabidir.

## 7. Fonksiyonel olmayan gereksinimler

Sayısal eşikler ve teknik yöntemler açıkça onaylanmadıkça seçilmiş kabul edilmez. Öneriler, kullanıcının genel kalite beklentisinin kendiliğinden ayrıntılı iş kuralına dönüştürülmesi değildir.

| ID | Alan ve açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| N-001 | Güvenlik: müşteri/terminal ve kayıt görünürlüğü sınırları tüm erişim yollarında korunmalı | Başka firmanın özel verisi ve kapsam dışı terminal reddedilir. DD-07 ortak fiziksel okuma ile DD-02 izinli kendi tarihsel kayıt yolu başka firmanın özel kayıtlarını veya MEGA iç notlarını açmaz; ilişki sonlandırma güncel erişimi kapatır. Liste, detay ve varsa arama/rapor/ek/dışa aktarım aynı sınırları korur | K12, K13, A, DD-02/DD-07 / Kullanıcı tarafından belirtilmiş |
| N-002 | Güvenlik: kimlik doğrulama ve oturum politikası netleştirilmeli | Q-01 ve Q-14 ile yöntem, hesap açma/kapatma, oturum sonu ve kurtarma kuralları onaylanır; her kural için olumlu/olumsuz senaryolar belirlenmeden güvenlik kabulü verilmez | K01, K16, S / Belirsiz / bilgi gerekli |
| N-003 | Güvenlik: aktarım koruması, girdi doğrulama, sır yönetimi ve bağımlılık kontrolü için doğrulanabilir temel önerilmeli | Onaylanacak güvenlik kontrol listesinde korumalı erişim, geçersiz girdinin reddi, kaynak kodunda sır bulunmaması ve kullanılan bileşenlerin değerlendirilmesi kanıtlanır. Araç ve yöntem Q-14'e bağlıdır | Ö; K16 ve A ile ilişkili / Öneri / onay bekliyor |
| N-004 | Erişilebilirlik: klavye kullanımı, görünür odak, alan etiketleri, anlaşılır hatalar ve renk dışı anlam desteği hedeflenmeli | Onaylanan temel kullanıcı akışları fare olmadan tamamlanır; odak görülür, girişlerin etiketleri ve hataları anlaşılır, durum yalnızca renkle aktarılmaz. Hedef seviye ve yardımcı araçlar Q-15 ile seçilir | Ö / Öneri / onay bekliyor |
| N-005 | Performans: kapasite, eşzamanlı kullanım ve yanıt süresi hedefleri belirlenmeli | Q-13 ile veri hacmi, eşzamanlı kullanıcı, ağ koşulları, ölçülecek işlemler, yüzdelik dilim ve süre eşikleri onaylanır; o koşullarda ölçüm yapılır. Bu bilgiler olmadan performans geçti denmez | K16, S / Belirsiz / bilgi gerekli |
| N-006 | Yedekleme: kapsam, sıklık, saklama, erişim ve kurtarma hedefleri belirlenmeli | Q-16 ile veri kaybı toleransı ve geri dönüş süresi dahil hedefler onaylanır; sentetik veriyle yedekten geri yükleme yapılıp süre ve bütünlük ölçülür. Yalnızca yedek dosyası oluşması başarı sayılmaz | Ö / Öneri / onay bekliyor |
| N-007 | Denetlenebilirlik: kritik veri ve yetki değişiklikleri izlenebilir olmalı | Onaylanacak olay listesi için kim, ne zaman, hangi kayıt/işlem ve sonuç bilgisi yetkili incelemede görülebilir; yetkisiz erişim reddedilir. Hassas içerik, kayıt saklama ve düzeltme kuralları Q-17 ile belirlenir | Ö; K03 ve K08 geçmiş ihtiyacını genişletir / Öneri / onay bekliyor |
| N-008 | Test edilebilirlik: uygulanan/değiştirilen iş kuralları otomatik testlerle doğrulanmalı | İlgili gereksinim kimliklerine bağlı normal, sınır ve yetkisiz erişim senaryoları çalıştırılır; gerçek komut, çıktı ve başarısızlıklar raporlanır. Çalıştırılmayan testler nedenleriyle belirtilir | K16, A / Kullanıcı tarafından belirtilmiş |
| N-009 | Veri doğruluğu: bilinmeyen sürüm verisi ve sentetik test verisi sınırları korunmalı | Bilinmeyen/doğrulanmamış sürüm senaryoları gerçek sürüm bilgisine dönüşmez; test ve örneklerde gerçek müşteri/terminal verisi veya şirket sırrı bulunmaz | K05, S, A / Kullanıcı tarafından belirtilmiş |
| N-010 | İşletim: kurumsal sunucuda yayımlama koşulları belirlenmeli | Q-14 ile sunucu, işletim ortamı, ağ, internet/VPN, sertifika ve işletim sorumluluğu doğrulanır; seçilecek yöntem ayrıca mimari onaydan geçer. Bu aşamada çalışır dağıtım iddiası yoktur | K16, S / Belirsiz / bilgi gerekli |
| N-011 | Kullanılabilirlik: hata ve boş durumlar kullanıcıya anlaşılır açıklanmalı | Onaylanacak akışlarda boş liste, eksik zorunlu alan ve başarısız işlem doğru mesajla gösterilir; kaydedilemeyen işlem başarılı gibi görünmez; hata ayrıntıları gizli bilgi açığa çıkarmaz | Ö; K16 ile ilişkili / Öneri / onay bekliyor |
| N-012 | Sürdürülebilirlik: seçilen teknolojiler, sürümleri ve önemli kararlar belgelenmeli | Teknoloji seçimi onaylandıktan sonra sürüm, karar gerekçesi, lisans/maliyet ve işletim etkisi kaydedilir; henüz seçilmemiş bileşenler seçilmiş gibi gösterilmez | A; K16 ile ilişkili / Kullanıcı tarafından belirtilmiş |
| N-013 | Maliyet: mevcut araçlar ve ücretsiz bileşenlerle ilerlenmeli; ek ücretli servis, API, lisans veya hosting kullanılmamalı | Her yeni bağımlılık/servis için kullanım koşulları ve maliyet kontrol edilir; ek ücret gerektiren seçenek uygulanmaz. İstisna önerisi varsa uygulanmadan önce kullanıcıya bildirilip açık onay alınır | K17, A / Kullanıcı tarafından belirtilmiş |
| N-014 | Nihai ürün kabulü onaylanmış kapsamın tamamlanmasına ve teslim kanıtlarına bağlı olmalı | Onaylanan nihai kapsamdaki her gereksinimin kabul kanıtı, başarılı otomatik ve uçtan uca test çıktıları, müşteri/terminal yetki izolasyonu testleri, güvenlik kontrol sonuçları, yedek geri yükleme denemesi ve onaylanan ortamda dağıtım doğrulaması birlikte sunulur; eksik veya başarısız kanıt varsa nihai kabul tamamlandı denmez. Ölçümler ve ortam Q-13–Q-16, nihai kapsam ve kabul kararı Q-20 ile onaylanır | R4; K16 ile ilişkili / Kullanıcı tarafından belirtilmiş |

## 8. Kullanıcı ihtiyaçları ve ek önerilerin ayrımı

Kullanıcı tarafından belirtilen fonksiyonel alanlar F-001–F-027 ve F-035–F-038'dir; F-034 ek öneridir. K14 kapsamındaki C-001–C-005 ayrı kapsam adaylarıdır. Kestirimci bakım hedef alanı C-006'da veri uygunluğu ve yöntem kararıyla ele alınır. Kalite gereksinimleri N-001–N-014 içinde kullanıcı kaynağı, ek öneri ve belirsizlik durumlarına göre ayrıştırılmıştır.

Ek öneriler F-034, N-003, N-004, N-006, N-007 ve N-011 ile bölüm 3'teki ek rol adayları ve bölüm 6'daki onay kayıt yöntemidir. Bunlar nihai onay bekler. Konum döngüsünü engelleme gibi ek ayrıntılar F-006'da açıkça öneri olarak işaretlidir. Bölüm 11'in öncelikleri de öneridir. Hiçbiri resmî MEGA prosedürü veya uygulanmış özellik değildir.

R4 ile yedek geri yükleme denemesi ve güvenlik kontrolleri nihai kabul için gerekli kılınmıştır (N-014). N-006'daki ayrıntılı yedekleme politikası ile N-003'teki kontrol yöntemleri hâlâ onaya bağlıdır; nihai kabul koşulu bu ayrıntıların onaylandığı anlamına gelmez.

### 8.1. Ayrı kapsam adayları ve kimlik geçişleri

C-xxx kayıtları yazılım fonksiyonları veya onaylanmış geliştirme gereksinimleri değildir; değerlendirme ve karar çıktılarıdır. Gereksinim sayısına dahil edilmez. Kestirimci bakım hedeflenen proje alanıdır (K15, R2); geliştirme yöntemi ve uygulama kapsamı veri uygunluğuna bağlıdır. Hedef alanda bulunması algoritma veya gerçek zamanlı entegrasyon seçildiği anlamına gelmez. Veri uygun değilse yöntem/kapsam kullanıcıyla yeniden ele alınır ve geliştirme ertelenebilir.

| Aday ID | Değerlendirilecek konu | Karar çıktısının doğrulama ölçütü | Kaynak / durum |
| --- | --- | --- | --- |
| C-001 | Parça/stok yönetimi | Q-18 kapsamında stok birimi, hareketler, servis ilişkisi, sorumlular ve öncelik için kapsam kararı kullanıcı incelemesine sunulur | K14, R2 / Belirsiz / bilgi gerekli |
| C-002 | Bildirimler | Q-18 kapsamında tetikleyici, alıcı, kanal, gizlilik ve maliyet seçenekleriyle kapsam kararı kaydedilir; ücretli kanal veya otomatik gönderim varsayılmaz | K14, K17, R2 / Belirsiz / bilgi gerekli |
| C-003 | Raporlama | Q-18 kapsamında rapor amacı, alanları, kullanıcı kapsamı ve önceliği belirlenir; seçilen raporlar kullanıcı onayına sunulur | K14, R2 / Belirsiz / bilgi gerekli |
| C-004 | Arama | Q-18 kapsamında aranacak kayıt/alanlar ve erişim sınırlarıyla birlikte örnek senaryolar ve kapsam dışı alanlar yazılır | K14, R2 / Belirsiz / bilgi gerekli |
| C-005 | QR | Q-18 kapsamında etiketlenecek varlık, açılacak ekran ve kimlik doğrulama davranışı belirlenir; yetkisiz erişim sağlanmaması koşulu korunur | K14, K13, R2 / Belirsiz / bilgi gerekli |
| C-006 | Kestirimci bakım hedef alanının yöntem ve veri uygunluğu | Q-19 kapsamında sensör/telemetri, arıza geçmişi, veri kalitesi, erişim ve hedef karar problemi doğrulanır; uygulanabilir yöntem/kapsam veya erteleme kararı kullanıcıya sunulur. Kanıt olmadan algoritma, tahmin doğruluğu veya canlı SCADA entegrasyonu vaat edilmez | K15, S, R2 / Belirsiz / bilgi gerekli |

Eski kimlikler yalnızca tarihsel eşleştirme için aşağıda tutulur; başka gereksinimlere atanmaz.

| Emekli fonksiyonel ID | Yeni kapsam adayı ID | Konu |
| --- | --- | --- |
| F-028 | C-001 | Parça/stok |
| F-029 | C-002 | Bildirim |
| F-030 | C-003 | Raporlama |
| F-031 | C-004 | Arama |
| F-032 | C-005 | QR |
| F-033 | C-006 | Kestirimci bakım |

## 9. Kapsam dışı veya henüz kararlaştırılmamış konular

- Bu çalışma yalnızca gereksinim belgesidir; uygulama kodu, veritabanı, paket kurulumu, mimari değişiklik veya dağıtım içermez.
- Gerçek müşteri/terminal verisi, gizli şirket bilgisi ve kesin üretici/model kataloğu kullanılmaz. Örnek veya test verileri sentetik olmalıdır.
- Daha önce incelenen örnek saha formu, teknik servis ekibinin resmî prosedürü veya zorunlu rapor şablonu değildir.
- Resmî servis akışı, durum geçişleri, onay/kapanış mekanizması, servis süresi taahhütleri, öncelik/önem sınıfları ve bakım kontrol listeleri henüz doğrulanmamıştır.
- Otomatik e-posta işleme, uzaktan yazılım yükleme/güncelleme, otomatik envanter keşfi, ayrı mobil uygulama ve çevrimdışı saha kullanımı ilk taslağın onaylanmış kapsamı değildir.
- Stok, bildirim, rapor, arama ve QR uygulaması ayrıca önceliklendirilir; modüller seçilmiş sayılmaz.
- Sensör, telemetri, veri kalitesi ve arıza geçmişi doğrulanmadan kestirimci algoritma, gerçek zamanlı SCADA entegrasyonu veya canlı ekipman izleme taahhüt edilmez.
- Teknoloji yığını, şirket altyapısı, dağıtım yöntemi, kullanıcı sayısı, internet/VPN erişimi ve barındırma koşulları bilinmiyor. Bu belge bunlara karar vermez.
- Gerçek kayıt silme, arşivleme, saklama süreleri, aktarım ve eski verilerin toplu içe alınması kuralları henüz kararlaştırılmamıştır; yıkıcı işlemler ayrıca ön onay gerektirir.

## 10. Açık sorular ve verilmesi gereken kararlar

Sorulara gerçek müşteri verisi veya gizli bilgi paylaşmadan, süreç ve sentetik örnekler üzerinden yanıt verilmelidir. Aşağıdaki karar mercileri önerilen doğrulama taraflarıdır; resmî sorumluluk dağılımı kabul edilmez.

| ID | Açık soru / gerekli karar | Etkilenen alan ve ilerleme koşulu | Doğrulama tarafı önerisi |
| --- | --- | --- | --- |
| Q-01 | Hangi iç/dış roller hangi müşteri, terminal ve işlemlere erişebilir? Hesaplar kim tarafından açılır/kapatılır? | F-001–F-003, F-019, F-025, F-026, N-002; yetki matrisi olmadan izinler kesinleştirilemez | Kullanıcı ve MEGA yetkilileri |
| Q-02 | Çoklu aktif firma ilişkisi DD-01, ayrılık sonrası güncel/tarihsel erişim DD-02 ve ortak fiziksel okuma DD-07 ile kabul edildi. İlişki türleri, zorunlu alanlar, kayıt sahipliği ve tarihsel erişimin teknik ayrıntıları nedir? | F-004, F-005; kalan tasarım kararları DOMAIN_DECISIONS.md KD-01–KD-03 | Kullanıcı |
| Q-03 | Konum adlandırma ve taşıma kuralları nedir? Döngü/terminal dışı üst konum engeli önerileri kabul ediliyor mu? Pratik derinlik/hacim nedir? | F-006; sabit iş derinliği varsayılmadan ölçek ve bütünlük kararları | Kullanıcı ve saha temsilcileri |
| Q-04 | DD-03 seri opsiyonelliği, bilgi durumları ve gizli bilgi sızdırmayan tekrar uyarısı kabul edildi. Diğer cihaz alanları, güvenli uyarı yöntemi ve terminali bilinmeyen cihaz prosedürü nedir? | F-007, F-008; KD-04/KD-05 açık | Kullanıcı ve envanter sorumlusu |
| Q-05 | Cihaz yaşam döngüsü, taşıma yetkileri, terminal/müşteri değişimi ve geçmiş düzeltme kuralları nelerdir? | F-009, F-010; durum ve taşıma akışı öncesi karar | Kullanıcı ve operasyon temsilcileri |
| Q-06 | DD-05 çoklu bağımsız kurulum ve DD-06 açık yetkili MEGA doğrulaması ile doğrulayan/zaman/dayanak izlenebilirliği kabul edildi. Kurulum ayırt edici alanları, uygun yöntem/kanıt, izin/rol eşleştirmesi, düzeltme ve yeniden teyit nasıl olacak? | F-011–F-014; KD-06/KD-07 açık; otomatik doğrulama onaylanmadı | Kullanıcı ve yazılım ekibi |
| Q-07 | Talep–iş emri ilişkisinin çokluğu nedir? Talep olmadan iş emri açılır mı? Birden fazla sorumlu atanır mı? | F-018, F-019; ilişki ve atama kuralları öncesi karar | Kullanıcı ve teknik servis ekibi |
| Q-08 | Resmî ziyaret/çalışma raporu alanları, bildiren kişinin bilgileri ve gerekli kanıtlar nelerdir? Planlanan/gerçekleşen ayrımı nasıl yapılır? | F-015–F-017, F-020, F-021; örnek saha formu tek başına yeterli kaynak değildir | Teknik servis ekibi ve kullanıcı |
| Q-09 | Servis talebi ve iş emri için ayrı durumlar, geçiş yetkileri, kapanış/yeniden açma ve müşteri onayı kuralları nelerdir? Birinin değişmesi diğerini etkiler mi? Talepte güncellenebilir alanlar ve zaman damgalı geçmiş kapsamı nedir? | F-022, F-027, F-035–F-038; resmî süreç doğrulanmadan durum adları veya otomatik eşleme kurulamaz; saklama Q-17 ile belirlenir | Teknik servis ekibi ve kullanıcı |
| Q-10 | Bakım planının kapsamı, periyotları, tetikleyicileri, erteleme kuralları ve gerçekleşme kanıtı nedir? | F-023; takvim veya ölçüm tetiklemesi varsayılmaz | Bakım/teknik servis temsilcileri |
| Q-11 | Terminal ve cihaz devreye alma aşamaları, sorumluları ve tamamlanma koşulları nelerdir? | F-024; zorunlu kontrol listesi onaylanmadan belirlenemez | Teknik servis ekibi ve kullanıcı |
| Q-12 | Portalda hangi alanlar/durumlar ve talep değişiklik geçmişinin hangi bölümleri paylaşılır? Yenileme yöntemi, kabul edilen gecikme ve güncelleme zamanı gösterimi nedir? | F-025–F-027, F-034, F-038; iç notlar her durumda korunur | Kullanıcı ve müşteri ilişkileri temsilcisi |
| Q-13 | Kullanıcı/eşzamanlı oturum sayısı, kayıt hacmi, büyüme beklentisi ve ölçülebilir yanıt süresi hedefleri nelerdir? | N-005; yük testi koşulları belirlenmeden kapasite taahhüdü verilemez | Kullanıcı ve altyapı sorumlusu |
| Q-14 | Sunucu/ağ ortamı, internet/VPN, kimlik doğrulama yöntemi, güvenlik kontrolleri ve işletim sorumluları nelerdir? Hangi teknolojiler onaylanacak? | N-002, N-003, N-010, N-012; mimari ve yetki tasarımı ayrıca ön onay ister | Kullanıcı ve altyapı sorumlusu |
| Q-15 | Erişilebilirlik hedef seviyesi, desteklenen tarayıcı/ekranlar ve yardımcı araç senaryoları nelerdir? | N-004, N-011; doğrulama kapsamı onaylanmalı | Kullanıcı ve hedef kullanıcı temsilcileri |
| Q-16 | Yedekleme sorumlusu, sıklık, konum, saklama süresi, kabul edilebilir veri kaybı ve kurtarma süresi nedir? | N-006; işletim ve geri yükleme kabulü öncesi karar | Kullanıcı ve altyapı sorumlusu |
| Q-17 | Hangi olaylar denetlenir; log, iş kaydı ve kişisel bilgiler ne kadar saklanır? Kim görebilir/düzeltebilir? Silme/arşivleme nasıl onaylanır? | N-007; geçmiş, saklama ve silme tasarımından önce karar | Kullanıcı ve ilgili şirket sorumluları |
| Q-18 | Stok, bildirim, rapor, arama ve QR için somut kullanım senaryoları, ilk sürüm ihtiyacı ve öncelik nedir? | C-001–C-005; her aday için ayrı kapsam kararı gerekir | Kullanıcı ve operasyon temsilcileri |
| Q-19 | Sensör/telemetri gerçekten var mı? Arıza geçmişi ne kadar güvenilir ve erişilebilir? Veri kalitesi ile hedef karar problemi nedir? Hedeflenen kestirimci bakım alanında hangi yöntem/kapsam uygulanabilir? | C-006; uygun veri ve hedef olmadan geliştirme yöntemi seçilemez | Kullanıcı ve teknik/veri sorumluları |
| Q-20 | İlk sürüm alt kümesi ve nihai onaylı kapsam hangileridir? Nihai kabulü kim, hangi kanıtlarla verecek? Otomatik ve uçtan uca test kapsamı ile N-014 teslim kontrolü nasıl onaylanacak? | Tüm belge, özellikle N-014; ilk sürüm kabulü tüm projenin kabulü sayılmaz | Kullanıcı |

## 11. Önceliklendirme önerisi ve bağımlılıklar

Bu sıralama bir teslimat taahhüdü veya onaylanmış geliştirme planı değildir. İş değeri ve bağımlılıkları görüşmek için önerilir. Her aşama küçük, test edilebilir görevlere ayrılmalı; önemli şema, kimlik doğrulama, yetki ve mimari değişiklikler uygulamadan önce onaylanmalıdır.

| Sıra | Önerilen odak | Ön koşul / bağımlılık | Beklenen inceleme çıktısı |
| --- | --- | --- | --- |
| 0 | Kapsam, rol matrisi, veri sınırları ve temel işletim kararları | Q-01–Q-04, Q-13–Q-17, Q-20; AGENTS.md | Kabul edilen gereksinim kimlikleri, açık engeller ve ayrıca onaylanacak mimari görevleri |
| 1 | Erişim izolasyonu, müşteri/terminal/konum ve temel envanter | F-001–F-014; Q-05, Q-06; güvenlik ve test ölçütleri | Sentetik veriyle envanter akışları ve olumsuz erişim testleri |
| 2 | Talep, iş emri, atama, saha kaydı ve müşteri görünürlüğü | F-015–F-022, F-025–F-027, F-035–F-038; Q-07–Q-09, Q-12; sıra 1'in veri/erişim temeli | Talep ve iş emri durumlarının ayrı doğrulanması; portalda iç not sızmaması |
| 3 | Planlı bakım ve devreye alma ayrıntıları | F-023, F-024; Q-10, Q-11; onaylı envanter ve iş akışları | Plan/gerçekleşme ayrımı ve onaylı devreye alma senaryoları |
| 4 | Ek kapsam adaylarının değerlendirilmesi | C-001–C-005; Q-18; her aday için kapsam ve maliyet değerlendirmesi | Kullanıcı tarafından kabul/erteleme kararı; seçilenler için ayrı gereksinimler |
| 5 | Hedeflenen kestirimci bakım alanının veri/yöntem araştırması | C-006; Q-19; veri varlığı/kalitesi ve erişim izni | Yöntem/kapsam veya erteleme kararı; algoritma veya canlı entegrasyon taahhüdü yok |

Güvenlik, veri izolasyonu ve otomatik testler her aşamanın parçasıdır. Yedekleme, erişilebilirlik ve işletim hedefleri erken kararlaştırılmalı, yayımlama öncesinde onaylanan ortamda doğrulanmalıdır. Bunların doğrulanması yalnızca son aşamaya bırakılmamalıdır.

Bu aşamaların veya bir MVP'nin bitirilmesi nihai ürün kabulü yerine geçmez; tamamlanma kararı bölüm 2.1 ve N-014'teki koşullara göre verilir.

İlk önerilen adım, kullanıcıyla bu taslağın ve Q-01, Q-02, Q-07–Q-11, Q-14, Q-20 kararlarının incelenmesidir. Yanıtlar sonrasında kullanıcı izniyle gereksinim belgesi güncellenebilir; henüz teknoloji seçimi veya uygulama geliştirmesine geçilmemelidir.
