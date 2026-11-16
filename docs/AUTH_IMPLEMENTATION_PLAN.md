# Kimlik ve erişim için uygulama planı

> 16 Kasım 2026 — PR #13 A1 güncellemesi: Kullanıcı Identity + EF Core + PostgreSQL hesap saklama ve sınırlı şemayı açıkça onayladı. Uygulanan kapsam ve güvenlik sınırları [IDENTITY_A1.md](IDENTITY_A1.md) içinde kayıtlıdır. A2/oturum, yönetim ve yetki kararları açık kalır.

Durum: **Açık / Onay bekliyor**, 13 Kasım 2026. Bu sıralama geliştirme yetkisi
değildir. Önce [karar sicili](SECURITY_DECISION_REGISTER.md) üzerinden mimari,
hesap modeli ve ilgili şema ayrıca onaylanmalıdır. Kullanıcı onayı olmadan yeni
paket, migration, login API veya hesap oluşturulmaz. Belge merge'i yeterli değildir.

## Küçük PR önerileri ve kabul kapıları

| Aşama / küçük PR | Bağımlılık / onay | Kabul kriteri | Test kapsamı |
| --- | --- | --- | --- |
| A1 — Kimlik modeli ve saklama | AK-01/02/09, IK-07/09; mimari ve fiziksel şema onayı; uyumlu paket/lisans kontrolü | Onaylı hesap sınıfı ve Identity adaptörü; sır dışarıdan sağlanır; müşteri hesabı iç rol alamaz; bootstrap ayrı onaylı süreç | Gerçek PostgreSQL sentetik hesap yaşam döngüsü, benzersizlik/hesap sınıfı ve hash saklama; Domain bağımlılık testi |
| A2 — Login/logout ve oturum geçerliliği | A1; HTTPS geliştirme yolu; süre, iptal, CSRF ve lockout onayı | Güvenli cookie + sunucuda iptal; login/logout CSRF korumalı; pasif/iptal/süresi dolmuş oturum reddi; açık kayıt otomatik açılmaz | Başarılı/yanlış giriş, cookie bayrakları, session fixation, logout tekrar oynatma, rate limit, çoklu sekme/cihaz; gerçek API ve tarayıcı |
| A3 — Kurtarma ve MFA | A2; ücretsiz güvenli teslim/kurtarma kanalı ve MFA kapsamı kararı | Hesap keşfetmeyen reset; token yeniden kullanılamaz; MFA bypass veya açık MFA sıfırlama yolu yok | Süre/tekrar/yanlış hesap token testleri, eski oturum iptali; MFA başarısızlık/kurtarma; sentetik teslim adaptörü ve onaylı gerçek kanal doğrulaması |
| B1 — Default-deny ve işlem kararı | A2; AK-03, IK-01/05/06; yalnız onaylı izin alt kümesi | Tanımsız işlem ve eksik izin/kapsam ret; izin kendi kapsamıyla bağlı; müşteri/iç sınıf sınırı | Policy birim testleri; IT-01/14/15/21; isimsiz uç/eksik kontrol regresyonu |
| B2 — Kaynak düzeyinde erişim | B1; ilgili kuruluş/terminal ve kaynak şema onayı, PA/SV/KD kararları | Liste/detay/yazma/sayımda aynı izolasyon; sağlayıcı bağı hak vermez; DTO iç notu korur | A/B sentetik veri, ID ve üst-alt ilişki bozma, liste/toplam/varsa arama; AT-02/03/09/10/19, ST-02/08 |
| C1 — Hesap ve izin yönetimi | B2; AK-01/03/06/07, IK-04/07; yönetici ve devir sınırları | Sadece onaylı hedef ve devredilebilir izinler; rol/terminal/iç izin yükseltme ret; pasifleştirme veri silmez | Olumlu devir, başka çalışan/terminal hedefi, kendini yükseltme, toplu istek ve çoklu kaynak kaldırma |
| C2 — İptal tutarlılığı ve denetim | C1; AK-05/08, IK-08/10; saklama/denetim arızası ve yarış kararı | Kaldırma sonrası yeni istek ret; devam eden yazma onaylı atomiklik koşuluyla; gerçek etkili sonuç denetlenir | Eşzamanlı kaldırma/yazma, çok instance/cache arızası, log minimizasyonu, yetkisiz log okuma; AT-07/08/12, IT-12/13/18 |
| D1 — React giriş ve oturum akışı | A2/A3, B1; onaylı API sözleşmesi | Erişilebilir giriş/çıkış; oturum yükleniyor/anonim/hata ayrımı; sır localStorage'a yazılmaz; expired oturum anlaşılır | Vitest form/oturum hataları; HTTPS Playwright giriş/çıkış, reload, CSRF ve çoklu sekme |
| D2 — Korunan rotalar ve ret deneyimi | D1, B2/C; onaylı rol/izin alt kümesi | 401/403 ve gizlilik koruyan kayıt hataları; dönüş URL'si yerel allowlist; UI gizlemesi sunucu kontrolü yerine geçmez | Doğrudan API reddi + tarayıcı korunan rota; klavye/odak ve açık/koyu tema; yetki kaldırıldıktan sonra ekran yenileme |
| E — Güvenlik entegrasyon kapısı | Önceki PR'lar; her ilgili kararın kabul kaydı | Gerçek PostgreSQL + HTTPS tarayıcıda uçtan uca hesap/kapsam/iptal/CSRF/iç not/rol yükseltme kanıtı; kapsam onayı olmadan üretime çıkılmaz | Tehdit modelinin uygulanmış her satırı için olumlu ve olumsuz test; reset/MFA kurtarma, oturum replay ve eşzamanlılık dahil |

Güvenlik testleri E'ye ertelenmez; her A–D PR'ı kendi olumsuz testleriyle gelir.
E bunları birlikte çalıştırır. Henüz iş modülü yoksa kapsam testi sentetik test
düzeneğinde yapılır; test için yeni üretim iş modülü eklenmez. Tarihsel/ortak
görünüm gibi çözülmemiş alanlar uygulanmaz veya başarılı kabul edilmez.

## Her kodlama PR'ında doğrulama

[Mevcut mimari](ARCHITECTURE.md) test ve coverage düzeni korunur: backend toplam
ve ölçülebilir Domain/Application için minimum %81; frontend line coverage minimum
%81. Boş katman N/A'dır, güvenlik kodu ölçüm dışı bırakılmaz. Gereksinim ID'leriyle
test eşleştirmesi ve gerçek terminal çıktıları raporlanır. Hata, atlanan test ve
ortam eksikliği açık yazılır; sentetik veri ve ayrı test DB kullanılır.

Paket sürümleri ve ücretsiz kullanım koşulları kurulumdan önce doğrulanır.
Şema onayı migration çalıştırma veya üretim dağıtım onayı değildir. Veri kaybı
yaratacak geri dönüş uygulanmadan kullanıcı onayı alınır. API/Domain katman
sınırları ve React tasarımı korunur; ilgisiz iş özellikleri eklenmez.

PR #12'de yalnız belge bağlantıları, kaynak ID'leri, kapsam ve whitespace kontrolü
yapılır. Runtime testler yerelde tekrar çalıştırılmaz; CI sonucu ayrıca raporlanır.
Merge sonrasında temiz ağaçta main güncellenip HEAD ve origin/main SHA eşitliği
doğrulanmalıdır. [Tehdit modeli](SECURITY_THREAT_MODEL.md) uygulama/test incelemesinin
kontrol listesi, [erişim taslağı](SECURITY_ACCESS_DESIGN.md) sınırların açıklamasıdır.
