# MEGA kurumsal arayüzü

PR #10, `feature/frontend-corporate-branding` branch'inde hazırlanmıştır.
Navigasyon, kartlar, butonlar ve açık/koyu tema ortak tasarım değişkenleriyle
uygulanır. Mevcut API bağlantısı, pasif modüller ve klavye erişimi korunur.

## Renk ve tipografi

| Kullanım | Açık tema | Koyu tema |
| --- | --- | --- |
| Kurumsal başlık değeri | `#0d5f6f` | Sabit marka değeri |
| İkincil vurgu | `#008888` | Sabit marka değeri |
| Görünen başlık metni | `#0d5f6f` | `#b4e3ed` |
| Küçük ikincil metin | `#006c70` | `#77d5d2` |
| Sayfa zemini | `#f1f6f7` | `#0b1a22` |
| Kart zemini | `#ffffff` | `#122730` |

Başlık ve gövdede mevcut yerel Inter paketi kullanılır. Eurostile Next LT Pro
Semibold ve Geo GTQ (dosya metadata'sında Geogrotesque Medium/Bold) henüz
entegre edilmemiştir. Bu ailelerin dosya importları veya `@font-face` yükleme
tanımları bulunmaz. Font entegrasyonu ayrı bir PR'da ele alınacaktır.

`#008888` beyaz üzerinde yaklaşık 4,31:1 kontrast üretir. Küçük ikincil metinlerde
daha koyu teal tonu kullanılır. Koyu temada okunabilir açık tonlar seçilmiştir.
Playwright, başlık, buton, navigasyon ve ikincil metnin iki temadaki kontrastını
4,5:1 alt sınırıyla denetler.

## Kurumsal dosyalar ve izin durumu

Üç font dosyası yalnız staging'den çıkarılmış ve yerelde korunmuştur.
`frontend/src/assets/branding/` altındaki `.ttf` ve `.otf` dosyaları Git ignore
kapsamındadır. Production build yalnız mevcut Inter font varlıklarını içerir.

Kullanıcı mevcut kurumsal PNG logosunun yüklemesini de bekletmiştir. Logo dosyası
yerelde korunur, yalnız staging'den çıkarılır ve adıyla Git ignore kapsamına
alınır. Arayüzde Inter ile yazılmış MEGA adı gösterilir. Kurumsal logo dosyası
uygulamaya import edilmez. Sağlanan logo ve kurumsal renkler gelecekteki izinli
entegrasyon için referans olarak korunur.

Fontların ticari web/uygulama kullanımı ve kaynak deposunda saklama/paylaşma
koşulları uygun lisans belgesiyle doğrulanmalıdır. Logo entegrasyonu için de
uygulamada kullanım ve özel GitHub deposuna yükleme yetkisi doğrulanmalıdır.
Kullanıcının güncel kararı doğrultusunda bu işler ayrı aşamaya bırakılmıştır.

İncelenen yayıncı kaynakları

- [Emtype lisans seçenekleri](https://emtype.net/licenses)
- [Emtype Webfont EULA](https://emtype.net/img/usages/2/EMT-Webfont-License.pdf)
- [Eurostile lisans seçenekleri](https://www.myfonts.com/collections/eurostile-next-font-linotype?tab=licensing)
- [Monotype Web Content EULA](https://www.myfonts.com/pages/license-agreement?id=eula_2277)

## Doğrulama ve teslim

Typecheck, lint, production build, Vitest ve minimum %81 line coverage denetimi
ile gerçek ASP.NET Core sağlık endpoint'ine bağlanan Playwright testleri kullanılır.
Tarayıcı kapsamı masaüstü/mobil Chromium'dur. Ayrı backend unit/integration test
paketleri, frontend görünümüyle sınırlı bu çalışmada çalıştırılmamıştır.

Commit öncesinde staging dosya listesi ve whitespace denetlenir. Font ve logo
ikili dosyaları Git tesliminin dışında tutulur. Bu dosyaların yerelde varlığı ve
ignore kuralları ayrıca kontrol edilir.

PR kullanıcı tarafından merge edildikten sonra temiz çalışma ağacında yerel
`main` güncellenmeli ve `git rev-parse HEAD` ile `git rev-parse origin/main`
çıktılarının eşitliği doğrulanmalıdır.

## Son yerel test sonucu

Typecheck, lint ve production build başarılıdır. Vitest ve tarayıcı çıktıları
aşağıdadır.

```text
Tests  32 passed (32)
Lines        : 97.7% ( 85/87 )
14 passed (35.1s)
```

İlk tarayıcı çalışmasında koyu tema kontrast testi geçişin ara karesini ölçerek
başarısız olmuştur. Test, tema sınıfı ve butonun nihai renklerinin yerleşmesini
bekleyecek şekilde düzeltilmiştir. Kontrast eşiği korunmuştur. Son çalışmada
başarısız veya atlanan frontend testi yoktur.
