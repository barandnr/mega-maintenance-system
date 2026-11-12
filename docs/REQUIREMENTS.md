# MEGA Maintenance System — Sistem Gereksinimleri

## 1. Belge durumu, sürüm ve kapsam

| Alan | Değer |
| --- | --- |
| Sürüm | v0.1 |
| Tarih | 12 Kasım 2026 |
| Belge durumu | Gereksinim analizi taslağı; kullanıcı incelemesi ve nihai onayı bekleniyor |
| Amaç | İhtiyaçları izlenebilir gereksinimlere dönüştürmek, doğrulama ölçütlerini ve karar boşluklarını ortaya koymak |
| Kapsam | Müşteri, terminal, konum, fiziksel ekipman, yazılım envanteri, servis, arıza, bakım, devreye alma ve saha operasyonları |
| Onay sınırı | Bu belgenin hazırlanması veya PR'ın birleştirilmesi, gereksinimlerin nihai iş onayı ya da mimari uygulama onayı yerine geçmez |

Bu belge bir uygulama, veritabanı şeması veya mimari tasarım değildir. Kullanıcının belirttiği ihtiyaçlar da nihai kapsam onayına tabidir. Aşağıdaki kabul kriterleri, ihtiyaçların doğrulanması için taslak ölçütlerdir; ayrıntı ekleyen kriterler ayrıca incelenmelidir. Belirsiz iş kuralları için karar verilmeden ilgili geliştirme başlatılmamalıdır.

### 1.1. Kaynak ve durum gösterimi

- **K01–K17:** Bu görevin kullanıcı mesajındaki, aynı numaralı 17 ihtiyaç maddesi.
- **S:** Aynı mesajdaki kritik sınırlar ve görev kısıtları.
- **A:** Kök dizindeki AGENTS.md geliştirme kuralları.
- **Ö:** Bu analizde sunulan ek öneri; kullanıcı tarafından bildirilmiş gereksinim değildir.

Her gereksinim satırında kaynak ve aşağıdaki durumlardan biri bulunur:

| Durum | Anlam |
| --- | --- |
| Kullanıcı tarafından belirtilmiş | İhtiyaç kullanıcı tarafından ifade edilmiştir; ayrıntılar ve nihai kabul henüz onaylanmış sayılmaz |
| Öneri / onay bekliyor | Ek çözüm, kalite ölçütü veya kapsam önerisidir; onaysız uygulanmaz |
| Belirsiz / bilgi gerekli | İlgili beklenti veya sınır bilinmektedir, ancak test veya uygulama için bilgi/karar eksiktir |

F-xxx fonksiyonel, N-xxx fonksiyonel olmayan gereksinimleri; Q-xx açık kararları tanımlar. Kimlikler sonraki sürümlerde yeniden kullanılmamalıdır. Kriterler yalnızca sentetik verilerle doğrulanmalıdır. Henüz yazılım geliştirilmediğinden bu belgede hiçbir kabul kriterinin geçtiği iddia edilmez.

### 1.2. Terimler ve kesinlik sınırları

| Terim | Bu belgede kullanım |
| --- | --- |
| Müşteri | Verileri diğer müşterilerden ayrılması gereken kuruluş kaydı; gerçek müşteri adı kullanılmaz |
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
| Telefon/e-posta sonrası kayıt | MEGA personeli manuel talep açar; asıl bildiren ile kayıt yapan karıştırılmaz; otomatik posta alma varsayılmaz | F-016, F-017 |
| Servis ve saha işini yürütme | İş emri, sorumlu ataması, ziyaret, rapor ve durum geçmişi izlenir; resmî adımlar ayrıca netleştirilir | F-018–F-022 |
| Bakım ve devreye alma takibi | Bakım planı ile gerçekleşen kayıt ayırt edilir; yeni terminal veya cihazın devreye alma kayıtları izlenir | F-023, F-024 |
| Müşterinin durumu izlemesi | Portal yalnızca yetkili kayıtları ve müşteriye açık açıklamaları gösterir; iç notları gizler | F-025–F-027 |

## 5. Modül bazında fonksiyonel gereksinimler

### 5.1. Erişim ve veri kapsamı

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-001 | MEGA iç personeli ve dış müşterilerin erişimi yetkiye göre ayrılmalı | Onaylanan yetki matrisiyle aynı işlem için izinli kullanıcı başarılı olur; yetkisiz kullanıcı arayüzden ve doğrudan arka uç isteğiyle işlem yapamaz. Matris Q-01'e bağlıdır | K01 / Kullanıcı tarafından belirtilmiş |
| F-002 | Müşteri bazında veri erişimi arka uçta izole edilmeli | Sentetik Müşteri A kullanıcısı Müşteri B kaydının kimliğini doğrudan gönderdiğinde veriyi okuyamaz veya değiştiremez; listeleme de B verisini döndürmez | K13, A / Kullanıcı tarafından belirtilmiş |
| F-003 | Aynı müşteri içindeki terminal yetkileri arka uçta uygulanmalı | Yalnızca Terminal A yetkisi bulunan kullanıcı Terminal B'nin envanter, talep, bakım ve çalışma kayıtlarını doğrudan istekle okuyamaz veya değiştiremez | K11, K13 / Kullanıcı tarafından belirtilmiş |

### 5.2. Müşteri, terminal ve konum

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-004 | Müşteri kayıtları yönetilebilmeli | Yetkili kullanıcı sentetik müşteri oluşturur; kaydedilen, onaylanmış alanları tekrar açıp doğrular. Zorunlu alanlar Q-02 ile belirlenir | K02 / Kullanıcı tarafından belirtilmiş |
| F-005 | Terminal kayıtları ve müşteriyle ilişkileri izlenebilmeli | İzin verilen ilişki modeli onaylandığında terminal oluşturulur; ilgili müşteri bağlamında bulunur ve yetki dışı müşteri bağlamında görünmez | K02 / Kullanıcı tarafından belirtilmiş |
| F-006 | Terminal konum ağacı ihtiyaca göre derinleştirilebilmeli | En az beş katmanlı sentetik bir ağaçta yeni alt konum eklenir ve tam üst konum yolu görüntülenir; çözüm sabit sayıda adlandırılmış katmana bağlı olmaz. Döngü ve terminal dışı üst konum engelleri ek öneridir, Q-03 ile değerlendirilir | K02 / Kullanıcı tarafından belirtilmiş |

### 5.3. Fiziksel ekipman envanteri

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-007 | Her fiziksel cihazın ayırt edilebilir kimliği, türü, üreticisi/modeli ve varsa seri numarası kaydedilebilmeli | İki sentetik cihaz ayrı kimliklerle geri çağrılır; seri numarası olmayan cihaz da kaydedilebilir. Alanların bilinmeme ve zorunluluk kuralları Q-04 ile netleştirilir; gerçek üretici/model kataloğu varsayılmaz | K03, S / Kullanıcı tarafından belirtilmiş |
| F-008 | Cihazın kurulum konumu terminalin konum ağacıyla ilişkilendirilmeli | Yetkili kullanıcı cihazı bir konuma bağlar; cihazdan konum yolu, konumdan ilgili cihaz bulunur. Konumu bilinmeyen cihazların davranışı Q-04'e bağlıdır | K03 / Kullanıcı tarafından belirtilmiş |
| F-009 | Cihaz yaşam döngüsü izlenebilmeli | Q-05 ile onaylanan yaşam döngüsü durumlarından birine geçiş yapıldığında cihazın mevcut durumu ve önceki durum kaydı doğrulanabilir; durum adları bu belgede kesinleştirilmez | K03 / Kullanıcı tarafından belirtilmiş |
| F-010 | Cihaz taşıma ve geçmiş kayıtları tutulmalı | Sentetik cihazın yetki kapsamında onaylanan iki konum arasındaki taşınması sonrasında önceki konum, yeni konum ve işlem geçmişi görülebilir. Terminaller/müşteriler arası taşıma Q-05 onayı olmadan varsayılmaz | K03 / Kullanıcı tarafından belirtilmiş |

### 5.4. Yazılım envanteri

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-011 | Terminalde kurulu MEGA yazılımları ürün bazında izlenebilmeli | Sentetik terminale iki farklı ürün kurulumu kaydedilir; her biri doğru terminal ve ürün bilgisiyle listelenir | K04 / Kullanıcı tarafından belirtilmiş |
| F-012 | Ürün ile kurulum kaydı ayrıştırılmalı | Aynı ürünün iki terminaldeki kurulumu ayrı kayıtlardan izlenir; bir kurulumdaki sürüm değişimi diğerinin mevcut sürümünü değiştirmez. Aynı terminalde çoklu kurulum kuralları Q-06'ya bağlıdır | K04 / Kullanıcı tarafından belirtilmiş |
| F-013 | Kurulumun sürümü bilinmiyor veya doğrulanmadı olarak ifade edilebilmeli | Eski bir kurulum sürüm değeri uydurulmadan kaydedilir; bilinmiyor/doğrulanmadı durumu açık görünür ve doğrulanmış bir sürümle karıştırılmaz | K05 / Kullanıcı tarafından belirtilmiş |
| F-014 | Sürüm ve güncelleme geçmişi izlenebilmeli | Bilinmeyen sürümlü kurulum için doğrulanmış sürüm girilir, ardından güncelleme kaydedilir; geçmişteki bilinmeme durumu ile sonraki sürümler ayırt edilir. Otomatik keşif veya uzaktan güncelleme yapıldığı iddia edilmez | K04, K05 / Kullanıcı tarafından belirtilmiş |

### 5.5. Arıza ve servis talepleri

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-015 | Müşteri portalından arıza ve servis talebi açılabilmeli | Yetkili müşteri kendi yetkili terminali için talep açar; kayıt tekrar görüntülenir. Yetkisiz terminal seçimi doğrudan arka uç isteğinde de reddedilir | K06 / Kullanıcı tarafından belirtilmiş |
| F-016 | MEGA personeli e-posta veya telefon görüşmesi sonrası manuel talep açabilmeli | İç personel sentetik bir telefon bildirimi ve e-posta bildirimi için ayrı manuel kayıtlar açar; kayıt yapan kişi doğrulanır. E-posta kutusu entegrasyonu bu kriterin parçası değildir | K06 / Kullanıcı tarafından belirtilmiş |
| F-017 | Talebi bildiren kişi ile sistemde kaydı oluşturan kişi ayrı tutulmalı | İç personelin başka kişi adına açtığı talepte iki bilgi farklı olarak saklanır ve yetkili görünümde ayrı etiketlerle gösterilir; müşterinin kendisi açtığında da alanların anlamı korunur | K07 / Kullanıcı tarafından belirtilmiş |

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
| F-025 | Portal yalnızca yetkili terminalleri, ilgili envanteri, talepleri, bakımları ve MEGA çalışmalarının durumunu göstermeli | Sentetik kullanıcıya izin verilen terminalin bu beş kayıt grubu gösterilir; diğer terminalin aynı grupları liste veya doğrudan kayıt erişiminden alınamaz | K11 / Kullanıcı tarafından belirtilmiş |
| F-026 | Müşteriye açık açıklamalar ile yalnızca iç personele görünür notlar kesin ayrılmalı | Aynı işte farklı sentetik içerikler kaydedilir; müşteri açık açıklamayı görür, iç notu arayüzde veya arka uç yanıtında alamaz. İç not yetkisi ayrıca matrisle belirlenir | K12, K13 / Kullanıcı tarafından belirtilmiş |
| F-027 | Portalın güncel durumu MEGA iş kayıtlarının güncelliğini ifade etmeli | Bir iş durumu değiştirildiğinde portal yetki dahilinde son kaydedilen durumu gösterir; ekran bunu canlı sensör durumu olarak sunmaz. Yenileme yöntemi ve azami gecikme Q-12 ile belirlenir | K11, S / Kullanıcı tarafından belirtilmiş |

### 5.9. Ek değerlendirme adayları

K14, aşağıdaki başlıkların değerlendirilmesini ister; modül geliştirmelerini onaylamaz. Bu satırlar uygulama gereksinimi olarak ele alınmamalıdır. Kabul kriterleri değerlendirme çıktısını sınar.

| ID | Açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| F-028 | Parça/stok yönetiminin kapsama alınması değerlendirilmeli | Q-18 kapsamında stok birimi, hareketler, servisle ilişki, sorumlular ve öncelik için kabul/erteleme kararı kullanıcı incelemesine sunulur; karar öncesi stok iş kuralı kesinleştirilmez | K14 / Belirsiz / bilgi gerekli |
| F-029 | Bildirim ihtiyacı ve kanalları değerlendirilmeli | Q-18 kapsamında tetikleyici, alıcı, kanal, gizlilik ve maliyet seçenekleriyle kapsam kararı kaydedilir; ücretli kanal veya otomatik gönderim varsayılmaz | K14, K17 / Belirsiz / bilgi gerekli |
| F-030 | Raporlama ihtiyaçları değerlendirilmeli | Q-18 kapsamında rapor amacı, veri alanı, kullanıcı kapsamı ve önceliği belirlenir; hangi raporların ilk sürüme gireceği kullanıcıya onaylatılır | K14 / Belirsiz / bilgi gerekli |
| F-031 | Arama ihtiyacı değerlendirilmeli | Q-18 kapsamında aranacak kayıtlar ve alanlar ile erişim sınırları belirlenir; kabul edilen arama örnekleri ve kapsam dışı alanlar yazılır | K14 / Belirsiz / bilgi gerekli |
| F-032 | QR kullanımı değerlendirilmeli | Q-18 kapsamında etiketlenecek varlık, açılacak ekran ve kimlik doğrulama davranışı belirlenir; QR üzerinden yetkisiz erişim sağlanmaması koşulu korunur | K14, K13 / Belirsiz / bilgi gerekli |
| F-033 | Kestirimci bakım için veri uygunluğu ve kapsam değerlendirilmeli | Q-19 kapsamında sensör/telemetri varlığı, arıza geçmişi, veri kalitesi ve erişim koşulları doğrulanır; veri yetersizse geliştirme ertelenir. Sonuç olmadan algoritma, tahmin doğruluğu veya canlı SCADA entegrasyonu vaat edilmez | K15, S / Belirsiz / bilgi gerekli |
| F-034 | Portalda son iş kaydı güncelleme zamanının gösterilmesi değerlendirilmeli | Onaylanırsa sentetik bir durum değişikliğinin kayıt zamanı portalda doğrulanır ve kullanılan saat dilimi anlaşılır biçimde belirtilir; cihazın canlı ölçüm zamanı gibi gösterilmez | Ö; K11 ve S ile ilişkili / Öneri / onay bekliyor |

## 6. Gereksinim izlenebilirliği ve kabul yönetimi

Bölüm 5 ve 7'de her gereksinimin benzersiz kimliği, açıklaması, kabul kriteri, kaynağı ve durumu birlikte verilmiştir. Aşağıdaki eşleştirme kullanıcı ihtiyaçlarının kaybolmadığını denetlemek içindir; gereksinimleri tekrar tanımlamaz.

| Kullanıcı kaynağı | İlgili gereksinimler |
| --- | --- |
| K01 | F-001–F-003 |
| K02 | F-004–F-006 |
| K03 | F-007–F-010 |
| K04 | F-011, F-012, F-014 |
| K05 | F-013, F-014 |
| K06 | F-015, F-016 |
| K07 | F-017 |
| K08 | F-018–F-022 |
| K09 | F-023 |
| K10 | F-024 |
| K11 | F-025, F-027 |
| K12 | F-026 |
| K13 | F-002, F-003, F-026, N-001 |
| K14 | F-028–F-032; yalnızca değerlendirme |
| K15 | F-033; veri uygunluğu kararı gerekli |
| K16 | N-002–N-012; ek kalite önerileri ayrıca işaretlidir |
| K17 | N-013 |

Bir gereksinim onaylandığında onaylayan kişi, tarih, ilgili kimlikler ve kabul edilen sürüm kayıt altına alınmalıdır. Bu kayıt yöntemi bir süreç önerisidir; mevcut onay varmış gibi doldurulmamıştır. Kabul kriteri eksik karara bağlıysa ilgili Q-xx çözülene kadar test tamamlandı sayılmamalıdır. Uygulama görevleri ve otomatik testler ilgili F-xxx/N-xxx kimliklerine bağlanmalıdır (A). Mimari, şema ve yetki değişiklikleri ayrıca ön onaya tabidir.

## 7. Fonksiyonel olmayan gereksinimler

Sayısal eşikler ve teknik yöntemler açıkça onaylanmadıkça seçilmiş kabul edilmez. Öneriler, kullanıcının genel kalite beklentisinin kendiliğinden ayrıntılı iş kuralına dönüştürülmesi değildir.

| ID | Alan ve açıklama | Test edilebilir taslak kabul kriteri | Kaynak / durum |
| --- | --- | --- | --- |
| N-001 | Güvenlik: müşteri/terminal sınırları ve iç not gizliliği tüm veri erişim yollarında korunmalı | Liste, ayrıntı ve değişiklik isteklerinde başka müşteri/terminal kimliğiyle erişim reddedilir. Sonradan eklenen arama, rapor, dışa aktarım veya ek dosya yolları da aynı olumsuz yetki testlerine dahil edilir | K12, K13, A / Kullanıcı tarafından belirtilmiş |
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

## 8. Kullanıcı ihtiyaçları ve ek önerilerin ayrımı

Kullanıcı tarafından belirtilen çekirdek alanlar F-001–F-027'dir. K14'te adı geçen F-028–F-032 yalnızca değerlendirme kapsamındadır; kestirimci bakım F-033 için önce veri uygunluğu araştırması gerekir. Kullanıcının kalite ve maliyet sınırları N-001, N-008–N-013 içinde kaynaklarıyla ayrıştırılmıştır; belirsiz olanların durumu ayrıca gösterilmiştir.

Ek öneriler F-034, N-003, N-004, N-006, N-007 ve N-011 ile bölüm 3'teki ek rol adayları ve bölüm 6'daki onay kayıt yöntemidir. Bunlar nihai onay bekler. Konum döngüsünü engelleme gibi ek ayrıntılar F-006'da açıkça öneri olarak işaretlidir. Bölüm 11'in öncelikleri de öneridir. Hiçbiri resmî MEGA prosedürü veya uygulanmış özellik değildir.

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
| Q-02 | Müşteri ve terminal tanımları, zorunlu alanlar, sahiplik ilişkisi ve değişim kuralları nelerdir? | F-004, F-005; kayıt modeli ve doğrulamaları öncesi karar | Kullanıcı |
| Q-03 | Konum adlandırma ve taşıma kuralları nedir? Döngü/terminal dışı üst konum engeli önerileri kabul ediliyor mu? Pratik derinlik/hacim nedir? | F-006; sabit iş derinliği varsayılmadan ölçek ve bütünlük kararları | Kullanıcı ve saha temsilcileri |
| Q-04 | Cihaz kimliği nasıl tanımlanır? Hangi alanlar zorunlu, bilinmeyen veya tekrarlı olabilir? Kurulum konumu bilinmiyorsa ne yapılır? | F-007, F-008; seri numarası varmış veya benzersizmiş gibi varsayım yapılamaz | Kullanıcı ve envanter sorumlusu |
| Q-05 | Cihaz yaşam döngüsü, taşıma yetkileri, terminal/müşteri değişimi ve geçmiş düzeltme kuralları nelerdir? | F-009, F-010; durum ve taşıma akışı öncesi karar | Kullanıcı ve operasyon temsilcileri |
| Q-06 | Ürün ve kurulum kimlikleri, aynı terminalde çoklu kurulum, sürüm doğrulama kaynağı ve güncelleme kayıt alanları nelerdir? | F-011–F-014; sürüm değeri uydurulmadan ayrıntılar belirlenir | Kullanıcı ve yazılım ekibi |
| Q-07 | Talep–iş emri ilişkisinin çokluğu nedir? Talep olmadan iş emri açılır mı? Birden fazla sorumlu atanır mı? | F-018, F-019; ilişki ve atama kuralları öncesi karar | Kullanıcı ve teknik servis ekibi |
| Q-08 | Resmî ziyaret/çalışma raporu alanları, bildiren kişinin bilgileri ve gerekli kanıtlar nelerdir? Planlanan/gerçekleşen ayrımı nasıl yapılır? | F-015–F-017, F-020, F-021; örnek saha formu tek başına yeterli kaynak değildir | Teknik servis ekibi ve kullanıcı |
| Q-09 | Talep ve iş durumları, geçiş yetkileri, yeniden açma, kapanış ve müşteri onayı süreçleri nelerdir? | F-022, F-027; resmî süreç doğrulanmadan sabit akış kurulamaz | Teknik servis ekibi ve kullanıcı |
| Q-10 | Bakım planının kapsamı, periyotları, tetikleyicileri, erteleme kuralları ve gerçekleşme kanıtı nedir? | F-023; takvim veya ölçüm tetiklemesi varsayılmaz | Bakım/teknik servis temsilcileri |
| Q-11 | Terminal ve cihaz devreye alma aşamaları, sorumluları ve tamamlanma koşulları nelerdir? | F-024; zorunlu kontrol listesi onaylanmadan belirlenemez | Teknik servis ekibi ve kullanıcı |
| Q-12 | Portalda hangi alanlar/durumlar paylaşılır? Yenileme yöntemi, kabul edilen gecikme ve güncelleme zamanı gösterimi nedir? | F-025–F-027, F-034; iç notlar her durumda korunur | Kullanıcı ve müşteri ilişkileri temsilcisi |
| Q-13 | Kullanıcı/eşzamanlı oturum sayısı, kayıt hacmi, büyüme beklentisi ve ölçülebilir yanıt süresi hedefleri nelerdir? | N-005; yük testi koşulları belirlenmeden kapasite taahhüdü verilemez | Kullanıcı ve altyapı sorumlusu |
| Q-14 | Sunucu/ağ ortamı, internet/VPN, kimlik doğrulama yöntemi, güvenlik kontrolleri ve işletim sorumluları nelerdir? Hangi teknolojiler onaylanacak? | N-002, N-003, N-010, N-012; mimari ve yetki tasarımı ayrıca ön onay ister | Kullanıcı ve altyapı sorumlusu |
| Q-15 | Erişilebilirlik hedef seviyesi, desteklenen tarayıcı/ekranlar ve yardımcı araç senaryoları nelerdir? | N-004, N-011; doğrulama kapsamı onaylanmalı | Kullanıcı ve hedef kullanıcı temsilcileri |
| Q-16 | Yedekleme sorumlusu, sıklık, konum, saklama süresi, kabul edilebilir veri kaybı ve kurtarma süresi nedir? | N-006; işletim ve geri yükleme kabulü öncesi karar | Kullanıcı ve altyapı sorumlusu |
| Q-17 | Hangi olaylar denetlenir; log, iş kaydı ve kişisel bilgiler ne kadar saklanır? Kim görebilir/düzeltebilir? Silme/arşivleme nasıl onaylanır? | N-007; geçmiş, saklama ve silme tasarımından önce karar | Kullanıcı ve ilgili şirket sorumluları |
| Q-18 | Stok, bildirim, rapor, arama ve QR için somut kullanım senaryoları, ilk sürüm ihtiyacı ve öncelik nedir? | F-028–F-032; her aday için ayrı kapsam kararı gerekir | Kullanıcı ve operasyon temsilcileri |
| Q-19 | Sensör/telemetri gerçekten var mı? Arıza geçmişi ne kadar güvenilir ve erişilebilir? Veri kalitesi ile hedef karar problemi nedir? | F-033; uygun veri ve hedef olmadan kestirimci bakım uygulaması seçilemez | Kullanıcı ve teknik/veri sorumluları |
| Q-20 | İlk sürümde hangi gereksinimler kabul edilecek ve kimin hangi kayıtla nihai onayı alınacak? | Tüm belge; geliştirme kapsamı ve önceliklerin kesinleşmesi | Kullanıcı |

## 11. Önceliklendirme önerisi ve bağımlılıklar

Bu sıralama bir teslimat taahhüdü veya onaylanmış geliştirme planı değildir. İş değeri ve bağımlılıkları görüşmek için önerilir. Her aşama küçük, test edilebilir görevlere ayrılmalı; önemli şema, kimlik doğrulama, yetki ve mimari değişiklikler uygulamadan önce onaylanmalıdır.

| Sıra | Önerilen odak | Ön koşul / bağımlılık | Beklenen inceleme çıktısı |
| --- | --- | --- | --- |
| 0 | Kapsam, rol matrisi, veri sınırları ve temel işletim kararları | Q-01–Q-04, Q-13–Q-17, Q-20; AGENTS.md | Kabul edilen gereksinim kimlikleri, açık engeller ve ayrıca onaylanacak mimari görevleri |
| 1 | Erişim izolasyonu, müşteri/terminal/konum ve temel envanter | F-001–F-014; Q-05, Q-06; güvenlik ve test ölçütleri | Sentetik veriyle envanter akışları ve olumsuz erişim testleri |
| 2 | Talep, iş emri, atama, saha kaydı ve müşteri görünürlüğü | F-015–F-022, F-025–F-027; Q-07–Q-09, Q-12; sıra 1'in veri/erişim temeli | Portal ve iç çalışma akışlarının birlikte doğrulanması; iç not sızmaması |
| 3 | Planlı bakım ve devreye alma ayrıntıları | F-023, F-024; Q-10, Q-11; onaylı envanter ve iş akışları | Plan/gerçekleşme ayrımı ve onaylı devreye alma senaryoları |
| 4 | Seçilen ek ihtiyaçlar | F-028–F-032; Q-18; her aday için kapsam ve maliyet değerlendirmesi | Kullanıcı tarafından kabul/erteleme kararı; seçilenler için ayrı gereksinimler |
| 5 | Kestirimci bakım uygunluk araştırması | F-033; Q-19; veri varlığı/kalitesi ve erişim izni | Devam/erteleme kararı; algoritma veya canlı entegrasyon taahhüdü yok |

Güvenlik, veri izolasyonu ve otomatik testler her aşamanın parçasıdır. Yedekleme, erişilebilirlik ve işletim hedefleri erken kararlaştırılmalı, yayımlama öncesinde onaylanan ortamda doğrulanmalıdır. Bunların doğrulanması yalnızca son aşamaya bırakılmamalıdır.

İlk önerilen adım, kullanıcıyla bu taslağın ve Q-01, Q-02, Q-07–Q-11, Q-14, Q-20 kararlarının incelenmesidir. Yanıtlar sonrasında kullanıcı izniyle gereksinim belgesi güncellenebilir; henüz teknoloji seçimi veya uygulama geliştirmesine geçilmemelidir.
