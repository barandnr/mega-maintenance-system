# Güvenlik erişim tasarımı

Durum: **Açık / Onay bekliyor**, 13 Kasım 2026. Bu belge şema veya uygulanmış
politika değildir. [Müşteri modeli](AUTHORIZATION_MODEL.md) AM-01–AM-07,
[iç model](INTERNAL_AUTHORIZATION_MODEL.md) ve [paydaş modeli](STAKEHOLDER_MODEL.md)
korunan sınırların kaynağıdır; katalog hücreleri hâlâ öneridir.

## Kavramların ayrılması

| Kavram | Anlam / güvenlik sınırı |
| --- | --- |
| Kimlik / hesap | İşlemi yapan etkin hesap; kuruluş veya istemci rol beyanı kimlik kanıtı değildir |
| Kuruluş | Genel paydaş kimliği; müşteri olma ve kullanıcı hesabı ayrı değerlendirilir |
| Terminal işletmesi | Temel müşteri adaylığı ön bilgidir; sözleşme ve kesin ilişki PA-01/02'de açık |
| Sağlayıcı firma | Terminal ilişkisi hesap, müşteri, yazılım kurulumu veya erişim oluşturmaz |
| MEGA personeli | Ayrı iç personel uygunluğu gerekir; bütün müşterilere erişim vermez |
| Rol | Sorumluluk; tek başına terminal veya işlem hakkı değildir |
| İşlem izni | Belirli eylem için onaylı hak; okuma/yazma/yönetim birbirinden türemez |
| Firma/terminal kapsamı | İlgili iznin geçerli olduğu sınır; her izni her kapsama yaymaz |
| Devir | Kullanma izninden ayrı, izin kümesi ve hedef çalışanla sınırlı yetki |
| Pasifleştirme | Hesap, rol, kapsam veya iznin etkisini bitirme; veri/geçmiş silme değildir |
| İç not | Müşteriye kapalı veri sınıfı; iç personele de ayrı izin ve kapsam gerekir |

Müdür ve çalışan kendi terminaliyle sınırlıdır. Müdür yalnız kendi firma ve
terminalindeki çalışana, kendisine açıkça devretme yetkisi verilmiş güvenli müşteri
işlemlerini verebilir. Rol, başka terminal, MEGA izni ve yönetim yetkisi devredemez;
çalışan kendisine veya başkasına izin veremez (AM-01–03, AK-01/03).

Müşteri hesabına iç rol/IP izni atanamaz; bu, iç modelin T8 sınırıdır. Aynı gerçek
kişinin farklı sorumlulukları için hesap/kimlik ayrımı AK-02/IK-09'da açık kalır.
Bu belirsizlik müşteri oturumuna iç yetki ekleme gerekçesi yapılamaz.

## Önerilen karar zinciri ve katmanlar

API etkin kimliği/oturumu doğrular; tanımsız veya koruması unutulmuş iş ucu varsayılan
retle kapanır. Sağlık uçlarının açık erişimi ayrıca açık istisna olarak incelenir.
Application, onaylı işlem iznini **kendi kapsamı ve atama kaynağıyla birlikte**
değerlendirir. Infrastructure sorgusu kaynağın gerçek kuruluş/terminal ilişkisini
ve üst-alt kayıt uyumunu doğrular. İstemcinin TerminalId'si sadece girdidir.
Son olarak kaynak/alan görünürlüğü ve onaylı iş koşulları denetlenir.
Politika veya güncel yetki okunamıyorsa erişim verilmez.

Örnek: rol X'in A terminalindeki atama izni ile rol Y'nin B terminalindeki okuma
kapsamı birleştirilip B'de atama yapılamaz (IK-05, IT-14). Kaynaklar bağımsız
doğrulanır; ret önceliği ve çoklu kaynak kaldırma politikası onay bekler.

Liste, detay, arama, toplam, sayfalama, geçmiş ve ileride varsa rapor/dışa aktarım,
ek ve QR aynı sınırı kullanmalıdır. Filtre sayım ve sayfalama öncesinde uygulanmalı;
istek içindeki sahiplik/rol/internalNote alanları güvenilir modele doğrudan
bağlanmamalıdır. İzinli DTO alanları seçilmesi önerilir; yetkisiz alanı reddetme
veya yok sayma AK-12/IK-12'de açık kalır. Hata varlık bilgisini sızdırmamalıdır.
React kontrolü yalnız deneyim içindir, API reddinin yerine geçmez.

## Ortak, özel ve tarihsel kayıt

[DD-01–DD-07](DOMAIN_DECISIONS.md) kabul geçmişi değişmez. DD-07 yalnız müşteriye
gösterilebilir ortak **fiziksel** envanter okumasıdır; özel servis, yazılım, gizli
kanıt, iç not veya düzenleme hakkı vermez. İlişki bitince güncel erişim kapanır;
DD-02 geçmişte kendi firmasına ait kayıt + ayrıca tarihsel okuma yetkisiyle
sınırlıdır. Sahiplik/dönem/alan ayrımı KD-02/03/08/09'da açıktır.

Sağlayıcı bağlamına uygulanabilirlik SV-01–SV-03'te yeniden doğrulama bekler;
geçmiş karar metni sağlayıcıya hiç verilmemiş güncel/tarihsel hak üretmez.
PA-01–PA-07 kapanmadı. [Domain modeli](DOMAIN_MODEL.md) kuruluş ilişkisini erişim
atamasından ayırır; konum ağacı bir yetki ağacı değildir.

İç not müşteri DTO'suna, geçmişine veya hata yanıtına girmez (AM-06, F-026).
İç personelde de IP-12 okuma/IP-13 yazma adayları ayrıca onaylanmalı; genel kayıt
okuma veya hesap yönetme yetkisi iç not açmaz (IK-03/06).

## İptal ve denetim önerisi

Yeni istek güncel etkili yetkiyi değerlendirsin; cookie'deki eski rol izin kaynağı
olmasın. Yetki kaldırma tamamlandıktan sonra başlayan istek kaldırılmış hakkı
kullanamasın. Devam eden yazma için işlem kesinleşmesine bağlı sürüm/tutarlılık
kontrolü adayı incelensin; kontrol ile commit arasındaki yarış da test edilsin.
Yalnız başlangıçta ikinci sorgu yapmak atomiklik garantisi değildir (AK-05–07,
IK-08/09). Mekanizma ve süre henüz onaylanmadı.

Başka geçerli kaynak erişimi sürdürüyorsa tek atamayı kaldırmak tüm erişimi kaldırdı
diye raporlanmaz. Devir kaynağının iptali ve bağlı haklar AK-07/IK-07 kararıdır.
Denetim önerisi: yapan, hedef, kapsam, işlem ve sonuç; parola, token, cookie ve
iç not metni yok. Okuyucu, saklama ve denetim arızası AK-08/IK-10 kapsamında açıktır.
Doğrulama hedefleri [tehdit modeli](SECURITY_THREAT_MODEL.md) içinde; hiçbiri
bu PR'da çalıştırılmış güvenlik testi değildir.
