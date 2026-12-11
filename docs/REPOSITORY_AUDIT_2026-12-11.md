# MEGA Maintenance System — Depo denetimi

**Tarih** 11 Aralık 2026
**Referans** Yerel ve GitHub `main` · `27ac66cc1a7b0915a061726ab5a306c9a9a70400`
**Bakım dalı** `maintenance/repository-audit-20261211`

## 1. Genel proje değerlendirmesi

Katmanlı .NET backend, React arayüzü, ayrı Identity/Maintenance migration geçmişleri ve test altyapısı mevcut. İlk gerçek ürün akışı yerel HTTPS pilotunda A2 oturumu ve yetkili envanter okumalarıdır. İş emirleri, bakım ve servis akışları henüz ürün kabulüne hazır değildir. Main tabanında 432 izlenen dosya vardı. Denetim, kaynak katmanları, SQL ve migration, web arayüzü, test, script, yapılandırma ve 48 Markdown belgesini kapsadı. [Güncel kapsam](../README.md)

## 2. GitHub repository durumu

| Alan | Doğrulanabilen durum |
| --- | --- |
| Ana sayfa, About, topics, varsayılan dal | Depo açık, İngilizce kısa açıklama var, topics boş, varsayılan dal `main`. |
| Dal organizasyonu ve kurallar | 59 uzak dal. `main` kamuya açık API’de `protected=false` döndü. Açık rulesets ve main’e uygulanan kurallar listesi boş. Ayrıntılı koruma ayarları için yönetici erişimi gerekiyor. |
| PR, issue, etiket, milestone | 0 açık PR, 1 açık issue (#48), 10 etiket, 0 milestone. PR #59 birleştirilmiş. |
| Projeler, releases, tags | Projects etkin görünüyor, pano içeriği anonim erişimle doğrulanamadı. Release ve tag listeleri boş. |
| Actions ve artifact | Backend CI ve Frontend CI etkin. PR #59 için ikisi de geçti. İki workflow artifact’leri bir gün saklıyor. Depo düzeyindeki varsayılan süre, workflow izinleri ve kapsamlı artifact ayarları yönetici erişimi olmadan doğrulanamadı. |
| Dependabot, scanning, advisories, izinler | Ana dalda Dependabot yapılandırma dosyası bulunmadı. Dependabot, code scanning, secret scanning uyarıları ve collaborator yetki listesi anonim API’de kimlik doğrulama gerektirdi. Yayımlanmış depo advisory listesi boş. |
| SonarCloud | GitHub App kontrolü PR #59 ve `main` için başarılı. İthal edilmiş coverage ve yönetici ayarları ayrı konudur. |

Kaynaklar: [Depo](https://github.com/barandnr/mega-maintenance-system) · [Main API](https://api.github.com/repos/barandnr/mega-maintenance-system/branches/main) · [Actions](https://github.com/barandnr/mega-maintenance-system/actions) · [PR #59](https://github.com/barandnr/mega-maintenance-system/pull/59) · [Issue #48](https://github.com/barandnr/mega-maintenance-system/issues/48).

## 3. Tespit edilen eksikler

- README ve geliştirme rehberi, A2 girişini ve gerçek pilot okumalarını kapsamıyordu. HTTP açılış komutu Development profili olmadan çalıştırıldığında üretim anahtar gereksinimlerine takılabiliyordu.
- Standart Playwright koşusu pilot URL’sini ve HTTPS yapılandırmasını kalıtabiliyordu. Yerel bir pilot ayarıyla smoke sunucusunun başlamadığı yeniden üretildi.
- Onaylı mevcut küme dışında tekrar üretilebilir bir pilot okuma entegrasyon fixture’ı ve bu fixture ile gerçek uçtan uca UI paketi bulunamadı.
- Geçen tarayıcı sonuçları gerçek HTTPS envanter güven sınırını tek başına ölçmez. Pilot envanter yanıtları fixture, backend liveness ise gerçek süreçtir.
- Lisans kararı, sürümleme ve dağıtım işletimi ayrıca belirlenmelidir.

## 4. Yapılan güncellemeler

- README, geliştirici başlangıcı, pilot operatör sırası, aktarılabilir dokümantasyon indeksi, katkı ve güvenlik bildirim yolu eklendi veya güncellendi.
- Standart UI tarayıcı koşusu ayrı Vite modu ve ASP.NET `Testing` kullanır. Pilot HTTPS değerleri devralınmaz. Pilot API kapalı, veritabanı hedefi ayrılmış test yer tutucusudur. HTML ve sonuçlar her koşu için benzersiz dizine yazılır.
- Frontend CI, üretim derlemesinde zaten bulunan TypeScript kontrolünü ikinci kez çalıştırmaz. Artifact yolu yeni e2e dizinine uyarlanırken coverage eşikleri ve bir günlük saklama korunmuştur.
- npm kilidinde yalnız `cross-spawn` ve `minimatch` yamaları uygulandı. Yerel özel TLS dosyaları ignore kapsamına alındı.

## 5. Kritik güvenlik ve işlevsel sorunlar

| Öncelik | Bulgu ve durumu |
| --- | --- |
| Kritik bildirim, düzeltildi | npm denetimi Windows’ta kullanılan geliştirme zincirindeki `cross-spawn 7.0.6` için kritik ve yüksek bildirimler döndürdü. ESLint’in geçişli paketi `7.1.1` yapıldı; uygulama çalışma bağımlılıkları değişmedi. [Kritik bildirim](https://github.com/advisories/GHSA-ghv9-86vm-4v8m) · [Ek yama](https://github.com/advisories/GHSA-w3gc-668g-rf8f) |
| Düşük bildirim, düzeltildi | `minimatch 11.0.8` → `11.0.10`. [Bildirim](https://github.com/advisories/GHSA-3924-r96c-gp9w) |
| Yüksek öncelikli repo yönetişimi, açık | `main` için açık koruma yok görünüyor. Onay sonrası PR zorunluluğu ve Backend/Frontend CI durum kontrolleriyle doğrulanmalı. |
| Yüksek öncelikli test açığı, açık | A2, gerçek kaynak izni, denetim hatası ve pilot ekipman okumasının tam birleşimi için otomatik gerçek pilot fixture eksik. |
| Orta, açık | Salt okunur kaynak incelemesi hesap pasifleştirme ile pilot okumanın kilit sıralarının ters olduğunu gösterdi. Pilot okuma önce advisory kilidi, pasifleştirme önce hesap satırını alıyor. Zaman aşımı veya deadlock olasılığı için hedefli sentetik test ve ortak kilit sırası tasarımı gerekli. Bu denetimde olay üretilmedi. [Pilot kilidi](../ops/postgresql/install-mvp-pilot-terminal-list.sql) · [Hesap pasifleştirme](../src/MegaMaintenance.Infrastructure/Identity/IdentityAccountStorage.cs) |

Canlı çalışma hesabı normal iş erişimini varsayılan olarak reddeder. Pilot okumaları açık Development ayarı, loopback, `mega_mvp_pilot`, çalışma hesabı, güvenilir A2 izi ve denetim commit’i ile sınırlıdır. Denetimde Git’in izlediği içerikte yaygın anahtar ve token desenleriyle eşleşme bulunmadı. Bu sınırlı desen taraması GitHub secret scanning veya tüm tarih taraması yerine geçmez. Yerel pilot kimlik bilgileri okunmadı.

## 6. Teknik borçlar

- 401 sonrasında envanter arayüzü eski oturum durumundan genel yükleme hatasına düşebiliyor. Giriş dönüş rotası ve boşta kalma politikasının hangi kullanıcı eylemlerini saydığı ayrı kabul kararı olmalı.
- Canlı terminal API’si ad ve kimlik döndürürken bazı arayüz filtreleri demo durumlarını sunuyor. Demo terminal detayındaki kimi sayım bağlantıları pilotta bulunamadı ekranına gidiyor. Gerçek iş durumları kararlaştırılana kadar kullanıcıya gösterilen anlamı netleştirin.
- A2/pilot hatalarının aşama bazlı işletim sinyali ve geri yükleme talimatı eksik. `/api/health/ready` bağlantı kontrolüdür, pilot SQL şema doğrulaması değildir.
- Faz 3 otomatik temizlik planı runner sahipliği, başarılı test sonucu, kanıt özeti, temiz kapanış ve dry-run sonrası onaylı temizliği öngörüyor. Bazı spike runner’ları PostgreSQL’i durduruyor, sahiplik ve imha yaklaşımı ortak değil. `artifacts`, build, kanıt ve runner verisini ayrı yaşam döngülerinde tutun. Bu denetimde önceki worktree, PostgreSQL kümesi, arşiv veya kanıt silinmedi.

## 7. Dokümantasyon durumu

Mevcut 48 Markdown belge kapsam ve tarih açısından incelendi. Tarihsel kanıt kayıtları korundu. Eski ve güncel durumun karıştığı mimari ve A2 belgelerine güncel pilot bağlantısı eklendi. Kurulum ve pilot prosedürleri tek indeks altında toplandı. [Dokümantasyon indeksi](README.md)

## 8. CI/CD optimizasyon önerileri

- API ve frontend işlerini bağımsız tutun. İki işte de npm kurulmasının sebebi backend’de gerçek HTTPS Chromium A2 testi, frontend’de ayrı UI smoke paketidir. Kilitli npm/NuGet indirme önbelleğini performans ölçümüyle değerlendirin. Testleri kaldırmayın.
- PR-only workflow’ları ve manuel tetikleyicileri koruyun. Release/merge sonrası kontrol istenirse ayrı onay ve ölçümle karar verin. Bir günlük evidence süresi kısa olduğundan kullanıcıya gerekli kanıtı erken arşivleme yolu tanımlayın.
- SonarCloud PR #59 kontrolü 10 bakım bildirimi ve 0 security hotspot gösterdi. Altı frontend bildirimi okunabilirlik, props ve semantik erişilebilirlik, dört SQL bildirimi yinelenen literal ile ilgili. SQL anotasyonlarının GitHub seviyesi `failure` olsa da Sonar proje API’si 0 bug, 0 vulnerability ve 10 code smell raporladı. Semantik erişilebilirlik önce, kozmetik SQL konuları sonra ele alınmalı. [PR #59 Sonar analizi](https://sonarcloud.io/dashboard?id=barandnr_mega-maintenance-system&pullRequest=59)
- **%0 yeni kod kapsamı:** PR #59 ve main’de API `new_lines_to_cover=0`, `new_uncovered_lines=0` döndürdü ve `new_coverage` ölçüsü yoktu. PR #59 kalite kapısı koşullarında coverage eşiği listelenmedi. Yerel CI raporları artifact olarak yükleniyor, repodaki iki workflow SonarScanner’a rapor aktarmıyor. Bu, görünen yüzdeyi testlerin yokluğu olarak yorumlamayı desteklemiyor. Sonar’daki analiz modu veya yapılandırma ayrıntısı doğrulanamadı. #48 için aynı SHA’da TypeScript LCOV ve .NET’in scanner uyumlu raporunu mevcut raporlara ekleyip import günlükleri, dosya yolları ve ölçülebilir yeni satırları doğrulayın. Otomatik analiz kullanılıyorsa rapor içeri alma için CI analizi gerekir. Eşik değişikliği yapılmadı. [Issue #48](https://github.com/barandnr/mega-maintenance-system/issues/48) · [Sonar coverage belgeleri](https://docs.sonarsource.com/sonarqube-cloud/analyzing-source-code/test-coverage/overview/)

## 9. Gerçek ürün geliştirme durumu

A2 ve pilot envanter okumaları `main` üzerinde. D.2.2 kayıt ledger’ı `main` üzerinde var. D.3 yetki, yürütücü ve ilk ekipman kaydı ayrı yerel geliştirme olarak kalıyor. Dashboard örnek, bakım ve servis modülleri teslim edilmedi. Tüm 16 modül [yol haritasında](PRODUCT_ROADMAP.md) sınıflandırıldı.

## 10. İlk final için kalan işler

D.3 kaydını ayrı PR incelemesine hazırla. Kabul kapsamında gerçek HTTPS A2 ve müşteri sınırı, pilot kurulum tekrarlanabilirliği, denetim hatasında veri sızdırmama ve geri yükleme provası yer almalı. Ardından kullanıcıyla ilk bakım veya servis senaryosunu ve gerçek ekipman alanlarını netleştir. Bu bilgiler olmadan kategori ya da teknik özellikleri sabitleme.

## 11. Güncellenmiş geliştirme yol haritası

8 Ocak 2027 planlama hedefidir. Önce çalışan envanter ve doğrulama, ardından onaylı ilk iş akışı, son olarak operasyonel kabul planlanır. Excel aktarımı, raporlama, bildirimler ve geniş servis modülleri ayrı kapsamlar olarak ele alınır. [Yol haritası](PRODUCT_ROADMAP.md)

## 12. Değişen dosyalar ve doğrulama

- Kök: `README.md`, `AGENTS.md`, `.gitignore`, `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`.
- Belgeler: `docs/README.md`, `docs/PILOT.md`, `docs/PRODUCT_ROADMAP.md`, `docs/DEVELOPMENT.md`, `docs/ARCHITECTURE.md`, `docs/AUTHENTICATION_ARCHITECTURE.md`, `docs/AUTH_IMPLEMENTATION_PLAN.md` ve bu rapor.
- CI ve frontend: `.github/workflows/frontend-ci.yml`, `.github/pull_request_template.md`, `frontend/playwright.config.ts`, `frontend/package.json`, `frontend/package-lock.json`.

| Komut | Gerçek sonuç |
| --- | --- |
| `dotnet restore MegaMaintenance.sln --locked-mode -p:NuGetAudit=true -p:NuGetAuditMode=all` | 6 proje geri yüklendi. |
| `dotnet list MegaMaintenance.sln package --vulnerable --include-transitive` | Sorgulanan NuGet kaynağı 6 projede bildirim döndürmedi. |
| `npm audit --json --package-lock-only` | Önce 1 kritik ve 1 düşük paket bulgusu. Yamadan sonra 0. |
| `npm run lint` ve `npm run build` | İkisi de geçti. Üretim derlemesi TypeScript denetimini içerdi. |
| `npm run test:e2e -- --project=desktop-chromium --grep 'checks real ASP.NET backend health'` | Sentetik pilot URL’siyle önce HTTPS yapılandırma hatası yeniden üretildi. Düzeltmeden sonra kalıtılmış pilot/TLS/ortam ayarlarıyla **1 test geçti**. |

56 Markdown dosyasında 484 göreli bağlantı ve başlık hedefi doğrulandı, kırık hedef bulunmadı. D.3 çalışma ağacındaki değişikliklerin SHA-256 özetleri denetim öncesiyle aynı. Pilot HTTPS sağlık ucu HTTP 200 döndürdü.

Tam backend, coverage ve Playwright paketleri tekrarlanmadı. Yeni uygulama davranışı veya migration değiştirilmedi. Test ve derleme çıktıları ayrı bakım alanında üretildi.

## 13. Kullanıcı onayı gerektiren işlemler

- GitHub About ve topics, branch protection, rulesets, zorunlu kontroller, repository görünürlüğü ve erişimler, Dependabot ve scanning politikaları.
- SonarCloud analiz modunu değiştirmek, scanner kimlik bilgisi ve LCOV/.NET rapor aktarımı kurmak. Quality Gate eşikleri korunmalı.
- Lisans türü, sürüm/release politikası, ilk ürün kapsamı ve dağıtım hedefi.
- Eski dal/worktree ve kanıt saklama kararı, PostgreSQL lifecycle temizlik uygulaması, pilot/üretim veritabanı değişiklikleri. Mevcut veriler ve tarihsel kayıtlar korunur.

## 14. Önerilen commit ve PR bilgileri

- Commit `chore(repo): modernize documentation and isolate browser smoke tests`
- PR `Modernize repository documentation and harden frontend verification`
- PR özeti `Refresh pilot and developer documentation, patch two frontend tooling advisories, and isolate browser smoke tests from local pilot settings while preserving run evidence.`
- Taban `main`. Bakım dalını yerel D.3 dalıyla karıştırmayın. Stage, commit, push ve merge kullanıcıya aittir.
