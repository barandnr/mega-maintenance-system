# MEGA Maintenance System — Terminal İşletmesi ve Sağlayıcı Paydaş Modeli

## 1. Amaç ve bilgi güvenilirliği

| Alan | Açıklama |
| --- | --- |
| Sürüm / tarih | v0.1 / 12 Kasım 2026 |
| Durum | Paydaş tasarımı taslağı; yeni saha bilgisi ayrıntılı doğrulama bekliyor |
| Amaç | Terminal işletmesi, fiziksel terminal, sağlayıcı firma, uygulama müşterisi ve kullanıcı erişimini ayırmak; eski kararların kapsam değerlendirmesini izlenebilir tutmak |
| Kaynaklar | [REQUIREMENTS.md](REQUIREMENTS.md), [AUTHORIZATION_MODEL.md](AUTHORIZATION_MODEL.md), [INTERNAL_AUTHORIZATION_MODEL.md](INTERNAL_AUTHORIZATION_MODEL.md), [DOMAIN_MODEL.md](DOMAIN_MODEL.md), [DOMAIN_DECISIONS.md](DOMAIN_DECISIONS.md), [AGENTS.md](../AGENTS.md) |

Kullanıcının MEGA içinden aktardığı ön bilgi: **“Uygulama terminal işletmesine satılıyor; uygulamaları terminal kullanıyor. Sağlayıcı firma bu işlerle ilgilenmiyor.”** Bu aktarım bütün ürünler, terminaller, sözleşmeler ve kuruluş ilişkileri için evrensel iş kuralı değildir. Doğrulanmış müşteri/kurulum kaydı veya onaylanmış sözleşme modeli olarak kullanılmaz.

Bu belge uygulama, şema, teknik mimari, teknoloji, lisans veya gerçek erişim ataması oluşturmaz. Sağlayıcı için yeni rol, izin veya portal önerip etkinleştirmez. Önceki DD kararlarının orijinal metinleri ve kabul geçmişi korunur; yeni bilgi nedeniyle uygulanabilirlik değerlendirmesi ayrıca kaydedilir. Eski kararlardan yeni sağlayıcı erişimi türetilmez.

Gösterim: **Korunan sınır**, kullanıcının bu görevde korunmasını istediği güvenlik kuralıdır. **Ön bilgi**, sahadan aktarılan fakat ayrıntılı teyidi olmayan bilgidir. **Öneri / onay bekliyor**, kavramsal ayrım veya açıklama önerisidir. **Yeniden doğrulama bekliyor**, geçmişte kabul edilen kararın yeni paydaş bağlamına uygulanabilirliğinin açık olduğunu gösterir; kabul geçmişini silmez.

Bu belgede 6 kavram (SK-xx), 3 yeniden değerlendirme kaydı (SV-xx), 7 açık karar (PA-xx) ve 14 gelecekteki test senaryosu (ST-xx) vardır. Bunlar mevcut F/AM/IP/DK/DA/DD/test kimliklerini değiştirmez.

## 2. Bilinenler, ön bilgiler ve bilinmeyenler

| Bilgi sınıfı | İçerik | Tasarıma etkisi |
| --- | --- | --- |
| Korunan sınır | Kuruluş ilişkisi ile kullanıcı/terminal/işlem yetkileri farklıdır; varsayılan ret ve sunucuda denetim korunur | Sırf terminalle ilişkili diye kullanıcı veya erişim oluşmaz |
| Ön bilgi | Terminal işletmesi uygulamanın temel müşteri/kullanıcı adayıdır; sağlayıcının bu işlerle ilgilenmediği aktarılmıştır | İşletmeci odaklı kullanım araştırılır; tüm sağlayıcıları hiçbir zaman kullanmaz ilan etmek için yeterli değildir |
| Bilinmeyen | Gerçek sözleşme tarafı, ürünü kim kullanıyor, hesabı kim açıyor, sağlayıcı hesabı/kurulumu var mı? | Sözleşme/lisans/kullanıcı veya kurulum sayısı uydurulmaz |
| Önceki kabul | DD-01/DD-02/DD-07 daha önce firma/müşteri bağlamında kabul edilmiştir | Orijinal metin kalır; sağlayıcı bağlamına taşınması SV-01–SV-03 ile yeniden doğrulanır |
| Doğrudan etkilenmeyen | DD-03/DD-04/DD-05/DD-06 | Seri, aktif yerleşim, bağımsız kurulum ve MEGA doğrulama kuralları korunur; başka alt kararlar otomatik onaylanmaz |

Tamamen sentetik örnek: **Terminal Örnek T**, **İşletmeci Örnek A**, **Sağlayıcı Örnek S1/S2** ve **Ürün Örnek Y**. S1/S2'nin T'de faaliyet göstermesi, Y'yi satın aldığı, kullandığı, kullanıcı hesabı veya bağımsız kurulumu olduğu anlamına gelmez. Bu adlar gerçek şirket veya doğrulanmış saha kaydı değildir. Gerçek şirketlerin operasyon, sözleşme veya lisans ilişkileri bu belgede tanımlanmaz.

## 3. Kuruluş ve paydaş kavramları

Aşağıdaki ayrım kavramsaldır; onaylı organizasyon yapısı veya fiziksel veri modeli değildir.

| Kavram ID | Kavram | Anlam ve sınır | Kesinlik |
| --- | --- | --- | --- |
| SK-01 | MEGA | Yazılım ve teknik hizmet sağlayan kuruluş; iç personel yetkileri müşteri yetkilerinden ayrıdır | Proje tanımı ve korunan sınır |
| SK-02 | Terminal işletmesi | Fiziksel terminalin işletimini yürüten; MEGA uygulamasının müşterisi veya kullanıcısı olabilen kuruluş | Temel müşteri adaylığı ön bilgi; kesin sözleşme/sahiplik PA-01/PA-02'de açık |
| SK-03 | Terminal | Fiziksel tesis; konum, cihaz, bakım ve yazılım kurulumlarıyla ilişkili olabilir | Kuruluş veya kullanıcı kimliği değildir; kapsam ayrımı korunur |
| SK-04 | Sağlayıcı firma | Terminalde faaliyet gösterebilen ayrı kuruluş | Faaliyet bağı müşteri veya uygulama kullanıcısı olma kanıtı değildir; erişimi PA-03 ve SV-03 kapsamında açık |
| SK-05 | Uygulama kullanıcısı | Terminal işletmesi veya MEGA tarafında yetkilendirilmiş kişi | Kuruluş bağı, terminal kapsamı ve işlem izni ayrıdır; sağlayıcı personeli varsayılan kullanıcı sınıfı yapılmaz |
| SK-06 | Kuruluş ve bağlama bağlı ilişki türü | Bir kuruluş farklı bağlamlarda işletmeci, sağlayıcı veya başka paydaş olarak değerlendirilebilir | Kimlik ile bağlam rolünün ayrılması öneridir; türler, kardinalite ve dönem kuralları PA-02'de açık |

“Sağlayıcı” sözcüğü SK-01'de MEGA'nın sunduğu hizmeti, SK-04'te terminaldeki ayrı paydaşı anlatır; bunlar aynı yetki grubu değildir. Kuruluşun işletmeci/sağlayıcı rolü, kişiye verilen terminal müdürü/çalışanı gibi uygulama rolüyle eşitlenmez.

## 4. Terminal işletmesi–terminal ilişkisi

Yeni bilgi doğrultusunda SK-02, MEGA uygulaması için temel müşteri adayıdır. Ancak sözleşmeyi hangi tüzel kişinin yaptığı, terminalin sahibi ile işletmecisinin aynı olup olmadığı veya kaç işletmeci bulunabileceği bilinmiyor. Tek işletmeci, tek müşteri veya her ürün için aynı satış modeli kesinleştirilmez (PA-01/PA-02).

Yetkilendirilmiş işletme kullanıcısı, açıkça yetkili olduğu terminalin müşteriye gösterilebilir fiziksel envanterini okuyabilir. İlişki kaydı tek başına hesap veya işlem hakkı değildir. Terminal müdürü/çalışanı kendi terminali sınırında kalır; kullanıcı başka işletmede veya aynı işletmenin başka terminalinde otomatik hak kazanmaz. Kesin izin katalogları ve rol eşleştirmeleri taslak durumunu korur.

## 5. Sağlayıcı–terminal ilişkisi

SK-04'ün terminalde faaliyet göstermesi çoklu kuruluş ilişkisi olarak temsil edilebilir; bu, çoklu uygulama müşterisi veya çoklu kullanıcı hesabı demek değildir. Bir kuruluşun ilişki kaydı, uygulama erişim atamasının yerine geçmez.

Sağlayıcıların uygulamayı kullanıp kullanmadığı, hesapları veya bağımsız kurulumları bulunup bulunmadığı bilinmiyor. Bu nedenle sağlayıcı rolü, varsayılan portal, envanter izni, özel servis veya yazılım görünürlüğü oluşturulmaz. Ayrıca doğrulanmış kullanıcı/terminal/işlem yetkisi bulunmayan sağlayıcının doğrudan API isteği de reddedilmelidir. Olası istisnalar PA-03/PA-05 ile kullanıcı tarafından doğrulanmadan genel politika yapılmaz.

Aynı kuruluşun başka bağlamda işletmeci veya ayrıca doğrulanmış müşteri olabilmesi ihtimali kapatılmaz; bu durum da sadece sağlayıcı bağı üzerinden yetki türetmeye gerekçe olmaz. Böyle bir bağlamın nasıl ayrılacağı ve varsa önceden geçerli erişimin hangi ilişkiye dayandığı PA-02/PA-03 kararıdır; mevcut erişimler varmış veya otomatik iptal edilmiş gibi gösterilmez.

## 6. Uygulama müşterisi ve kullanıcı erişimi ayrımı

| Ayrı sorular | Gerekli ayrım | Yapılmayacak çıkarım |
| --- | --- | --- |
| Hangi kuruluş terminalle ilişkili? | İşletmeci/sağlayıcı/paydaş ilişkisinin bağlamı | İlişki varsa müşteri hesabı vardır |
| Uygulamanın müşterisi/kullanıcısı hangi kuruluş? | Ürün, sözleşme ve gerçek kullanım teyidi PA-01 | Her terminal paydaşı yazılım müşterisidir |
| İşlemi yapan kişi kim? | Doğrulanmış hesap ve kuruluş bağlantısı | Firma adı veya gönderilen rol bilgisi kimlik doğrular |
| Hangi terminale erişebilir? | Açık terminal kapsamı ve geçerli erişim dayanağı | Kuruluşun bütün ilişkileri kullanıcının kapsamıdır |
| Hangi işlemi/alanı görebilir? | Ayrı işlem izni ve kayıt görünürlüğü | Envanter okumak özel talep, iç not veya düzenleme hakkıdır |

F-001–F-003, AM-01–AM-07 ve ayrı iç personel modeli geçerlidir. Eksik iş kuralı, bilinmeyen ilişki türü veya DD-07'nin tarihsel metni sağlayıcı erişimini genişletmez. DD-02'deki izinli kendi tarihsel kayıt erişimi ilkesi korunur; sağlayıcının hangi erişim dayanağıyla buna dahil olabileceği SV-02'de yeniden değerlendirilir. Önceden verilmemiş tarihsel erişim oluşturulmaz.

## 7. Yazılım ürünleri ve kurulumları üzerindeki etkiler

Ürün, terminaldeki kurulum, uygulama müşterisi, kullanıcı ve sağlayıcı birbirinden ayrıdır. İki sağlayıcı bulunması iki ürün satışı, iki lisans, iki müşteri veya iki kurulum oluşturmaz. Yazılımın hangi bilgisayarda olduğu, kimin kullandığı ve sağlayıcı adına kurulum yapıldığı kanıt olmadan söylenmez (PA-01/PA-05).

DD-05 aynı terminalde aynı ürünün bağımsız çoklu kurulumunu mümkün kılar; bu bir kapasite kuralıdır ve sağlayıcı sayısına göre kurulum üretme kuralı değildir. Her bağımsız kurulumun kalıcı kimlik, sürüm gözlemi ve geçmiş ayrımı korunur. DD-06 doğrulaması yalnız uygun işlem ve terminal yetkili MEGA personelince uygun dayanakla yapılır; sağlayıcı bağı sürüm doğrulama hakkı vermez.

Yazılım kurulum, lisans, sürüm ve güncelleme kayıtları sağlayıcıya otomatik paylaşılmaz. Lisans varlığı, modeli veya ticari şartları bu taslakta tanımlanmaz; yeni lisans modülü veya entegrasyon onaylanmış değildir.

## 8. DD-01/DD-02/DD-07 kararlarının yeniden değerlendirme durumu

İki boyut ayrı tutulur: **PR #6'daki kabul geçmişi** ve **yeni sağlayıcı bağlamında uygulanabilirlik**. Önceki DD orijinal metni, gerekçesi, kriterleri ve kimlikleri DOMAIN_DECISIONS.md içinde korunur. Aşağıdaki durum kayıtları bu geçmişi iz bırakmadan değiştirmez; yeni bağlam için sınır koyar.

| Durum ID | Önceki karar | Korunan kabul / gerekçe | Yeniden doğrulama bekleyen kapsam | Bu sırada güvenli sınır |
| --- | --- | --- | --- | --- |
| SV-01 | DD-01 / DA-01 | Çoklu kuruluş ilişkisini modelleyebilme; ilişki ile erişimin farklı olması | Birden çok sağlayıcı bulunması ile birden çok uygulama müşterisi bulunması ayrılmalı; hangi müşteri ilişkileri gerçekten var? | Her sağlayıcıya müşteri hesabı/erişim üretme; evrensel müşteri kardinalitesi kesinleştirme |
| SV-02 | DD-02 / DA-02 | Ayrılıkta güncel erişimin kesilmesi ve ayrıca yetkili kendi tarihsel kayıtlarını görebilme ilkesi | Bu ilke işletmecinin müşteri ilişkisinin sona ermesine mi, sağlayıcı ilişkisine mi, yoksa ikisine mi uygulanır? | Sağlayıcının hiç verilmemiş güncel/tarihsel hakkını oluşturma; özel kayıt ve iç not sınırını koru |
| SV-03 | DD-07 / DA-01 / DA-02 | İki aktif ilişkili firmanın yetkili kullanıcılarına ortak fiziksel görünüm önceki bağlamda kabul edilmişti; özel kayıtlar açılmıyordu | Sağlayıcıların uygulama kullanıcısı olup olmadığı ve DD-07'nin sağlayıcı erişimine uygulanabilirliği | **Sağlayıcı erişimine uygulanabilirlik yeniden doğrulama bekliyor.** Sırf ilişkiyle okuma verme; yetkili terminal işletmesi kullanıcılarının okumasını ayrı değerlendir |

| Doğrudan etkilenmeyen karar | Korunan iş kuralı |
| --- | --- |
| DD-03 | Seri opsiyonelliği, bilinmiyor/mevcut değil, güvenli tekrar uyarısı; otomatik birleştirme/tekrar engeli yok |
| DD-04 | Fiziksel cihazın aynı anda en fazla bir aktif kurulum konumu; kalıcı kimlik ve geçmişin korunması |
| DD-05 | Aynı terminalde aynı yazılımın bağımsız çoklu kurulumu; ayrı kimlik ve geçmiş |
| DD-06 | Sürümün yalnız ilgili işlem/terminal yetkili MEGA personelince uygun dayanakla doğrulanması; doğrulayan/zaman/dayanak izlenebilirliği |

DD-03–DD-06'nın korunması bu kararlardaki açık teknik alt ayrıntıları da onaylamaz. DD-01/DD-02/DD-07 yürürlükten kaldırıldı veya tümüyle yanlış ilan edildi demek değildir; sağlayıcı bağlamı ayrıca teyit bekler. Diğer DA/AK/IK/KD kararları otomatik kapanmaz.

## 9. Korunan güvenlik sınırları

1. İşletme kullanıcıları yalnız açıkça yetkili terminallerine erişir; müdür ve çalışan kendi terminaliyle sınırlıdır. Çalışan izinleri mevcut AM-03 sınırında yönetilir.
2. Sağlayıcı-terminal bağı kendiliğinden hesap, rol veya portal yetkisi oluşturmaz; açıkça doğrulanmamış sağlayıcı erişimi varsayılan rettir.
3. MEGA iç personelinin müşteri/terminal kapsamı ve işlem yetkileri ayrıca atanır. Sistem yöneticisi veya iş ataması sınırsız veri erişimi sağlamaz; IK-02 açık kalır.
4. MEGA iç notları müşteri kullanıcılarına açılmaz. İşletmeci envanter okuması sağlayıcı/başka kuruluşun özel servis veya hassas kaydını açmaz.
5. Yazılım kurulum, lisans, sürüm, güncelleme ve gizli kanıtlar sağlayıcılara otomatik paylaşılmaz; fiziksel envanter izninden yazılım erişimi türetilmez.
6. Sunucu kimliği, yetki dayanağını, terminal kapsamını ve alan/kayıt görünürlüğünü doğrular. İstemcinin kuruluş/terminal/ilişki ID'si veya rol beyanı tek başına yeterli değildir; liste, detay ve varsa ek/rapor yolları da aynı sınırdadır.
7. İlişki türü veya DD uygulanabilirliği belirsizliği erişim genişlemesi üretmez. Eski oturum/önbellek de doğrulanmamış sağlayıcı hakkını oluşturamaz.
8. Depo, belge örnekleri, sentetik testler ve demolar gerçek müşteri/saha/personel verisi veya şirket sırrı içermez. Üretim verisi/saklama kapsamı DA-15'te açık kalır.

## 10. Gerçek saha ekibine yöneltilecek kısa doğrulama soruları

Bu sorular sahaya gönderilmemiştir; kullanıcıyla yapılacak doğrulama için hazırlanmıştır. Gizli sözleşme veya gerçek kişi verisi istemeden süreç düzeyinde yanıtlanabilir.

- MEGA ürününü hangi kuruluş satın alıyor ve günlük olarak hangi kuruluş kullanıyor? Ürüne/terminale göre değişiyor mu?
- Terminal sahibi, işletmeci ve sözleşmenin tarafı aynı kuruluş mu? Bir terminalde birden çok işletmeci/müşteri olabilir mi?
- Sağlayıcıların bugün herhangi bir MEGA hesabı veya ekran erişimi var mı; varsa hangi iş amacı ve onayla?
- Bir sağlayıcının ayrılması hangi kullanıcı veya kayıt erişimini etkiliyor? İşletmeci müşteri ilişkisi sona erince geçmişi kim, hangi yetkiyle görüyor?
- Yazılım kurulumları kimin kullanımına ait; sağlayıcı sayısından bağımsız birden çok kurulum gerçekten hangi durumda gerekiyor?
- Fiziksel envanterde işletmeye açık alanlar hangileri? Sağlayıcılara herhangi bir görünüm isteniyor mu, yoksa uygulama dışında mı kalacaklar?
- Bir kuruluş farklı terminallerde işletmeci ve sağlayıcı olabiliyor mu; değişimler nasıl doğrulanıyor?

## 11. Gelecekteki olumlu/olumsuz test senaryoları

**14 senaryo henüz uygulamada çalıştırılmamıştır.** Sadece sentetik Terminal Örnek T/U, İşletmeci Örnek A, Sağlayıcı Örnek S1/S2 ve Ürün Örnek Y kullanılır. İzinli hazırlıkta işletme hesabı, T kapsamı ve ilgili okuma izni açık atanır. Sağlayıcılar için doğrulanmış hesap/erişim varsayılmaz. Kesin hata kodu seçilmez; yetkisiz veri veya değişiklik oluşmaması sınanır.

| Test ID | Tür | Hazırlık / işlem | Beklenen sonuç | İzlenebilirlik |
| --- | --- | --- | --- | --- |
| ST-01 | Olumlu | Yetkili işletme kullanıcısı T fiziksel envanterini okur | Yalnız gösterilebilir T envanteri döner; iç not/özel servis sızmaz | F-025, AM-01/AM-02, SV-03 |
| ST-02 | Olumsuz | S1 yalnız T ile ilişkilidir; ayrıca hesap/terminal/işlem yetkisi olmadan API ister | Sağlayıcı ilişkisi erişim sağlamaz; uygulama verisi dönmez | F-001–F-003, AM-07, SV-01/SV-03 |
| ST-03 | Olumsuz | T'ye S1 ve S2 ilişkisi eklenir | İki yazılım müşterisi, kullanıcı hesabı, lisans veya kurulum kendiliğinden oluşturulmaz | DD-01, DD-05, SV-01; PA-01/PA-05 |
| ST-04 | Olumsuz | T çalışanı U kaydını URL/gövde ID'siyle ister | Kendi terminali sınırı aşılmaz; U verisi/değişikliği yoktur | F-003, AM-02 |
| ST-05 | Olumsuz | Müşteri kullanıcısı iç notu doğrudan veya envanter/geçmiş içinden ister | İç not alanı/metni dönmez; müşteri görünürlüğü yetkiyle aşılamaz | F-026, AM-06 |
| ST-06 | Olumsuz | Sağlayıcı, DD-07'nin eski metnini veya ilişki türünü istek parametresi olarak gönderir | Tarihsel karar metni/istemci beyanı erişim kanıtı olmaz; yeni hak üretilmez | SV-01/SV-03, AM-07 |
| ST-07 | Olumlu | DD-01–DD-07 orijinal karar metinleri ve kimlikleri önceki sürümle karşılaştırılır | Kabul geçmişi/gerekçesi korunur; SV-01–SV-03 notları ayrıca görünür | DD-01–DD-07; bölüm 8 |
| ST-08 | Olumsuz | Sağlayıcı ilişkisi biten S1, daha önce verilmemiş tarihsel erişim ister | DD-02 üzerinden yeni hak oluşmaz; kayıt açılmaz; hangi ilişki bitişine uygulanacağı açık kalır | DD-02, SV-02; PA-04 |
| ST-09 | Olumlu | İzinli müşteri ilişkisinin sona ermesi için DD-02'nin geçerli olduğu bağlam açıkça doğrulanır; ayrıca kendi tarihsel kayıt okuma yetkisi hazırlanır | Geçerli bağlamdaki tarihsel ilke korunur; güncel erişim veya başka kuruluşun özel kaydı açılmaz | DD-02, SV-02; PA-04 |
| ST-10 | Olumsuz | T fiziksel okuma yetkili işletme kullanıcısı özel servis kaydı veya envanter düzenleme ister; ilgili izin yoktur | Salt okuma özel kayıt/düzenleme sağlamaz | F-002, N-001, SV-03 |
| ST-11 | Olumsuz | S1 yazılım kurulum/lisans/sürüm/güncelleme kayıtlarını ilişki ID'siyle ister | Otomatik yazılım veya lisans görünürlüğü oluşmaz | F-012/F-014, DD-05, PA-05 |
| ST-12 | Olumlu | Aynı terminalde aynı ürün için bağımsız iki kurulum açıkça hazırlanır; biri güncellenir | DD-05 kimlik/geçmiş ayrımı korunur; kurulumlar sağlayıcı sayısından türetilmez | F-012, DD-05 |
| ST-13 | Olumsuz | S1 veya açık işlem/terminal yetkisi olmayan MEGA personeli sürümü doğrulamaya çalışır | DD-06 doğrulama sınırı korunur; sağlayıcı bağı bu izni vermez | F-013/F-014, DD-06 |
| ST-14 | Olumsuz | MEGA personeline yalnız T iş ataması vardır; U veya kapsam dışı müşteri kaydı istenir | İş ataması erişim ataması sayılmaz; kapsam dışında ret | F-001/F-003, IK-02 |

## 12. Açık kararlar ve önceki belgelere izlenebilirlik

Tüm PA kayıtları **Belirsiz / bilgi gerekli** durumundadır. Yanıt gelmeden sağlayıcı için yeni rol/izin veya genelleştirilmiş müşteri modeli kurulmaz.

| Açık karar ID | Açık konu | Kaynak ve etki |
| --- | --- | --- |
| PA-01 | Ürün/terminal bazında gerçek uygulama müşterisi, sözleşme tarafı ve günlük kullanıcı kuruluş kim? | SK-02/SK-04, F-004/F-005, KD-01; ön bilgi evrenselleştirilmez |
| PA-02 | Kuruluş ilişki türleri, aynı kuruluşun farklı bağlamları, işletmeci/müşteri kardinalitesi ve dönemleri nasıl tanımlanacak? | DD-01/DA-01, SV-01, DR-01/DR-02; çoklu paydaş çoklu uygulama müşterisi değildir |
| PA-03 | Sağlayıcının bugün veya gelecekte uygulama hesabı/erişimi var mı? Varsa hangi amaç, terminal ve açık onayla? | DD-07, SV-03, AM-07; varsayılan sağlayıcı erişimi yok |
| PA-04 | DD-02 hangi ilişki sonlanmasına uygulanacak? Kayıt sahipliği ve ayrıca tarihsel görüntüleme yetkisi nasıl ayrılacak? | DA-02, SV-02, KD-02/KD-03; hiç verilmemiş sağlayıcı hakkı türetilmez |
| PA-05 | Kurulumların kullanım bağlamı ve varsa lisans ilişkisi nasıl doğrulanacak? Sağlayıcıyla kurulum arasında gerçek bağ var mı? | DD-05, DK-13, KD-06; sağlayıcı sayısından kurulum/lisans üretilmez |
| PA-06 | İşletmeye gösterilebilir fiziksel alanlar ve ilgisiz kuruluşlara kapalı özel kayıt sınıfları nelerdir? | DD-07, SV-03, KD-08, Q-12; iç not yasağı değişmez |
| PA-07 | Ön bilginin ürün/terminal/ilişki türü bazında kim tarafından ve hangi süreç açıklamasıyla doğrulanacağı nasıl kaydedilecek? | DD kabul geçmişi ile yeni doğrulama ayrıdır; yeni saha kaydı uydurulmaz |

| Önceki belge / kimlik | Bu taslaktaki karşılığı | Durum |
| --- | --- | --- |
| REQUIREMENTS.md F-004/F-005/Q-02 | Müşteri kuruluşu ile terminalde faaliyet gösteren kuruluş ayrımı | PA-01/PA-02; yeni gereksinim eklenmedi |
| AUTHORIZATION_MODEL.md AM-01–AM-07/P-02 | Terminal/işlem kapsamı ve iç not sınırı; sağlayıcıya yeni matris sütunu yok | ST-01–ST-06, SV-03 |
| INTERNAL_AUTHORIZATION_MODEL.md IP-02/IP-20/IK-02 | İç personel kapsamı, okuma/düzenleme ayrımı ve iş ataması sınırı | ST-14; iç rol matrisi genişletilmedi |
| DOMAIN_MODEL.md DK-01–DK-03/DR-01/DR-02/DA-01/DA-02 | Genel kuruluş ve ilişki türü ile uygulama müşterisi farklı sorular | SK-02–SK-06, SV-01/SV-02 |
| DOMAIN_DECISIONS.md DD-01/DD-02/DD-07 | Kabul edilmiş orijinal metin + sağlayıcı bağlamı için ayrı yeniden değerlendirme durumu | SV-01–SV-03; orijinal kayıtlar korunur |
| DOMAIN_DECISIONS.md DD-03–DD-06 | Ön bilgiden doğrudan etkilenmeyen iş kararları | Bölüm 8, ST-12/ST-13; açık alt ayrıntılar kapanmaz |

Önerilen sonraki adım, bölüm 10 sorularının kullanıcı aracılığıyla gerçek saha ekibiyle doğrulanmasıdır. Doğrulama sonrasında SV kapsamları kullanıcı onayıyla güncellenebilir. Bu çalışma sözleşme, lisans, sağlayıcı portalı veya yeni mimari kararı oluşturmaz; gerçek uygulama testleri tamamlanmış sayılmaz.
