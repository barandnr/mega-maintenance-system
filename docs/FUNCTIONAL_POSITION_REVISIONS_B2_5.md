# B2.5 — İşlevsel ekipman noktası ve güvenli tag revizyonları

17 Kasım 2026, PR #20-A. Kullanıcının açık uygulama onayı: cihazdan bağımsız, bilinen terminale bağlı kalıcı mühendislik noktası; zorunlu ad, opsiyonel/nonunique/normalleştirilmeyen tag, atomik ilk revizyon ve geçmiş koruması. Bu aşama Installation, Location bağı, PhysicalAsset bağı, işlevsel hiyerarşi veya servis prosedürü oluşturmaz.

## Domain ve veri modeli

`FunctionalPosition.Create` boş olmayan UUID ve terminal, zorunlu DisplayName, nullable TagNumber ve TimeProvider alır. Header'ın oluşturulma anı UTC/mikrosaniye hassasiyetindedir. Factory ilk revizyonu da aggregate'in salt okunur koleksiyonuna ekler; EF her ikisini tek SaveChanges transaction'ında saklar. `FunctionalPositionRevision.Next` bir sonraki tam durum önerisini oluşturur; güncel önceki revizyon ve gerçek terminal ilişkisi DB'de kanıtlanır. DB tüm alanları oluşturma sonrasında değişmez tutar; EF after-save Throw ve private setter'lar bunu destekler.

| Tablo | Alanlar ve anahtar |
| --- | --- |
| FunctionalPositions | Id uuid PK; TerminalId uuid NOT NULL/FK; CreatedAtUtc timestamptz NOT NULL; (TerminalId,Id) alternate key |
| FunctionalPositionRevisions | (TerminalId,PositionId,RevisionNumber) PK; PreviousRevisionNumber bigint nullable; DisplayName text NOT NULL; TagNumber text nullable; RecordedAtUtc timestamptz NOT NULL |

Header Terminal FK'sı, aynı terminali doğrulayan revision→header FK ve aynı terminal/Position içindeki previous-revision FK RESTRICT'tir. İlk sıra 1/önceki NULL, sonraki sıra önceki+1'dir. Header kimlikleri için boş UUID CHECK; ad ve sağlanmış tag için mevcut 25 .NET Unicode whitespace karakterinin tamamını kapsayan CHECK vardır. NULL ad reddedilir; NULL tag kabul edilir. Aynı ad/tag aynı veya farklı terminalde ayrı UUID'lerle saklanabilir. Trim, büyük harf, regex, tag unique, slug veya katalog kuralı eklenmedi.

Tag UUID değildir. NULL tag, sahada kesinlikle etiket olmadığı iddiası değildir. İsim/tag değişikliği eski satırın üzerine yazılmaz; tam durum revizyonu eklenir. Aynı değerlerin yeni gözlem olarak eklenmesini yasaklayan onaysız bir iş kuralı eklenmedi. Terminal/Position kimliği değiştirilemez. Terminal değiştirme veya mühendislik görevinin değişmesinin yeni kimlik gerektirip gerektirmediği bu aşamada iş akışına çevrilmez.

`RecordedAtUtc` INSERT trigger'ında DB clock_timestamp() ile atanır; istemcinin/ham SQL'in sağladığı değer üzerine yazılır. EF generated-on-add ve before-save Ignore ile DB değerini geri okur. Persist edilmemiş revision'ın kayıt zamanı henüz yoktur. Bu alan fiziksel olay, mühendislik değişikliğinin effective zamanı veya kesin commit saati değildir; sıralama RevisionNumber ile yapılır. Güvenilir aktör iletimi C1'e aittir; sahte kullanıcı/aktör alanı eklenmedi.

## PostgreSQL zorunlu bütünlük

Üç VOLATILE SECURITY INVOKER fonksiyon, sabit `search_path=pg_catalog,pg_temp` ve nitelikli tablo adları kullanır:

- `functional_position_revision_insert`: BEFORE INSERT ROW; doğru trigger bağlamını doğrular, aynı Position header'ını FOR UPDATE kilitler, son revizyona göre sıra/önceki değerini kontrol eder ve DB kayıt anını atar.
- `functional_position_require_initial_revision`: Header AFTER INSERT, DEFERRABLE INITIALLY DEFERRED constraint trigger'ı; her header için gerçek tablodaki revision 1'i transaction tamamlanırken zorunlu tutar.
- `functional_positions_reject_mutation`: Her iki tabloda BEFORE UPDATE OR DELETE OR TRUNCATE STATEMENT; sıfır satır, boş tablo ve no-op dahil 42501 ile reddeder.

İlk revizyon olmadan header INSERT statement'ı açık transaction içinde geçici olarak başarılı olabilir; COMMIT 23514 / CK_FunctionalPositions_InitialRevision ile reddedilir ve transaction bütünüyle geri alınır. Autocommit INSERT de reddedilir. SET CONSTRAINTS ALL IMMEDIATE eksik revision'ı erken reddeder; doğru header+ilk revision sonrasında başarılıdır. Kontrolü erkene almak veri silme veya revizyonu geri yazma yolu açmaz. Savepoint ile header rollback edilirse ona ait ertelenmiş kontrol de kalkar; yalnız ilk revizyon rollback edilirse kalan header commit edilemez.

Revizyon lock'u immutable header'ı UPDATE etmez. Read Committed'da VOLATILE trigger'ın kilit sonrası SPI sorgusu güncel committed predecessor'ı okur. Eski Repeatable Read/Serializable snapshot'ında PK ve aynı-nesne predecessor FK'sı da fork/gap'i engeller; stale snapshot güvenli hata üretebilir. Boşluk/fork hiçbir izolasyonda başarılı geçmişe dönüştürülemez. Birden çok revizyon aynı transaction'da ve sıralı multirow INSERT'te desteklenir; keyfî sırasız importun otomatik düzeltilmesi yoktur.

Stale/nonconsecutive proposal 23514, görünürlük/unique yarışında 23505 veya 40001 görülebilir. Ters çoklu Position kilidi 40P01 deadlock oluşturabilir. 40001/40P01 sonrasında transaction bütünüyle ve güncel durumdan yeniden değerlendirilir; 23514/23505 kör tekrar edilmez. Çoklu Position yazacak gelecek kullanım senaryosu deterministik UUID kilit sırası kullanmalıdır. Terminal head kilidi veya TreeVersion bu mekanizmaya bağlanmadı; ayrı Position'lar terminal bazlı yazma kilidi paylaşmaz.

## Roller, PUBLIC ve default ACL

Yeni application/cluster rolü yoktur. Mevcut NOLOGIN location history writer'ın üyelikleri, izinleri ve fonksiyonları değiştirilmedi. Yeni fonksiyonlar privilege yükseltmez. Runtime'a yeni tablo SELECT/INSERT/UPDATE/DELETE/TRUNCATE/TRIGGER veya fonksiyon EXECUTE verilmez. Fonksiyonların varsayılan PUBLIC EXECUTE hakkı kaldırılır.

İki yeni tablo ve üç fonksiyonda owner dışı beklenmeyen ACL, schema/global default privileges'tan gelse bile migration'ı 42501 ile durdurur. İki tablo, fonksiyonlar, trigger'lar ve migration history aynı transaction'da geri alınır. Migration default privilege politikasını değiştirmez; operator incelemesi gerekir. Existing history rolü genel Position yazıcısı yapılmaz.

İzinli sentetik yazma testi NOSUPERUSER/NOCREATEROLE migration hesabıyla yapılır. Bu rol DDL/owner sınırındadır; normal runtime değildir. Runtime'a kolaylık için header UPDATE/lock yetkisi açılmadı. Gelecekte gerçek iş yazma yolu açılmadan önce C1 ve dar DB çağrı sözleşmesi ayrıca onaylanmalıdır. Route TerminalId, tag, firma ilişkisi veya personel hesabı yetki kanıtı değildir. Production iş kataloğu, kanıt okuyucusu, BusinessAccess ve yedi onaylı endpoint değişmedi.

Güven sınırı: DBA/tablo sahibi DDL ile trigger'ı değiştirebilir; bu kriptografik dış denetim değildir. Runtime owner/schema owner/superuser değildir. Testlerde gerçek ayrı runtime rolüyle DML/DDL/EXECUTE/SET ROLE/trigger kapatma reddi ve temp/search_path/actor GUC sahteciliği sınanır.

## Migration ve mevcut sistemin korunması

`20261117084707_AddFunctionalPositionRevisions`: yalnız iki yeni tablo, PK/alternate key/CHECK/FK, predecessor FK indeksi, üç fonksiyon ve dört trigger ekler. Eski migration'lar ve mevcut tabloların kolonları/verileri/user trigger'ları/fonksiyonları değişmez. Terminal FK'sının PostgreSQL tarafından Terminals üzerinde oluşturduğu iki internal RI action trigger'ı beklenen zorunlu FK etkisidir; yeni migration'da eski tabloya ALTER veya user trigger ekleme yoktur. Test bu iki internal nesneyi ayrıca doğrular ve bütün önceden mevcut nesneleri karşılaştırır.

PhysicalAssets, Locations, Location history/TreeVersion, Organizations, Terminals, Identity ve AGENTS.md korunur. Yeni seed/backfill yoktur. Down veri kaybettiren DROP yerine NotSupportedException üretir; ayrı onaylı veri koruma planı gerekir. Startup migration, production bağlantısı, migration/deployment ve main merge yapılmaz.

Eski PhysicalAsset migration testleri kendi migration kimliğine sabitlendi; böylece PR #19'un bağımsız kabul sınırı korunur. Yeni testler son sürüme kadar yükseltme, dokuz Maintenance tablosu, iki migration sırası ve eski yedi tablonun veri/nesne korumasını ayrıca sınar. Eski assertion'lar veya testler kaldırılmadı.

## Gerçek test ortamı ve doğrulama

SDK 10.0.404, EF Core/ASP.NET Core 10.0.15, Npgsql/sağlayıcı 10.0.3 ve PostgreSQL 18.7 korunur; paket veya lock dosyası değişmez. Yalnız bu göreve ait yeni loopback 15436 sentetik cluster ve *_tests veritabanları kullanılır. Mevcut fixture'ın izole-cluster opt-in, ayrı admin/migration/runtime/NOLOGIN writer ayrımı korunur. Yalnız sentetik cluster loopback trust kullanır; production önerisi değildir. Mevcut cluster veya roller değiştirilmez; DB/rol silinmez.

Unit: atomik aggregate, UUID/terminal, zorunlu ad, nullable tag, tüm Unicode whitespace karakterleri, normalizasyon yapılmaması, aynı tag/ad, readonly koleksiyon, sıra ve UTC/mikrosaniye.

Integration: gerçek SQL PK/FK/CHECK/NULL, EF round-trip/immutable alanlar, DB kayıt anı, ilk revision/commit, SQL autocommit, SET CONSTRAINTS, ordered bulk, savepoint/full rollback/gerçek commit hatası, append-only guards, default ACL tam rollback, rol/katalog kontrolleri, eski veri/şema ve idempotent migration.

Concurrency: aynı Position'a iki açık gerçek bağlantı, önceden kurulmuş snapshot'lar, PostgreSQL pg_stat_activity üzerinde kanıtlanmış lock beklemesi; Read Committed, Repeatable Read ve Serializable. Ayrıca bağımsız Position'ların iki commit'ten önce birlikte yazabilmesi ve doğal ters kilit deadlock'u. Sıralı işlemler concurrency kanıtı olarak sunulmaz.

### Son kalite kapılarının kanıtları

Ortam yalnız yeni sentetik cluster'a ayarlandıktan sonra şu komut çalıştırıldı:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command '. ./artifacts/b25-environment.ps1; powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/Test-Backend.ps1 *> artifacts/b25-backend.log; exit $LASTEXITCODE'
```

Betik locked restore, Release build, format, dokuz coverage-gate regresyonu ve tüm testleri çalıştırdı. Son gerçek terminal özeti:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Coverage gate regression tests passed: 9
Passed!  - Failed:     0, Passed:   319, Skipped:     0, Total:   319, Duration: 2 s
Passed!  - Failed:     0, Passed:   602, Skipped:     0, Total:   602, Duration: 1 m 54 s
Domain 100,00% (117/117)
Application 100,00% (70/70)
Infrastructure 99,74% (3448/3457)
Api 97,84% (227/232)
Backend 99,64% (3862/3876), minimum 81%
Coverage gate passed.
```

63 yeni unit ve 141 yeni integration örneği; eski 256/461 örnek korunur. Son tam koşuda başarısız/atlanan test yoktur. A1/A2/B1.1/B2.1/B2.3/B2.3.1/B2.4 ve güvenilir HTTPS Chromium testleri dahildir. .NET coverage, PL/pgSQL branch coverage iddiası değildir.

TRX'teki gerçek yarış çıktıları:

```text
ReadCommitted actual competing append: committed / 23514
RepeatableRead actual competing append: committed / 23505
Serializable actual competing append: committed / 40001
Actual reverse-lock race: 40P01 / committed
```

Log: `artifacts/b25-backend.log`. TRX/Cobertura: `artifacts/test-runs/3bfe5962-b29d-4f85-b749-21d249424ded/`. Testler backend'de sequential yürütülse bile her race örneğinin içinde iki eşzamanlı gerçek bağlantı ve kanıtlanmış lock beklemesi vardır.

Frontend'de `npm.cmd run typecheck`, `npm.cmd run lint`, `npm.cmd run build`, `npm.cmd run test`, `npm.cmd run test:coverage` ve `npm.cmd run test:e2e` exit 0 verdi. Plain ve coverage koşularının her birinde 32 test geçti; line coverage %97,7 (85/87). Gerçek Chromium desktop/mobile sonucu `14 passed (30.6s)`. Başka browser motorları bu kapsamda çalıştırılmadı. Loglar `artifacts/b25-frontend-*.log`; native renk uyarıları test hatası değildir. Frontend kaynakları/paketleri değişmedi.

Forward migration SQL yalnız model/script generation ile üretildi ve incelendi:

```powershell
.\artifacts\tools\dotnet-ef.exe migrations script 20261117072527_AddPhysicalAssetIdentity 20261117084707_AddFunctionalPositionRevisions --context MaintenanceContext --project src/MegaMaintenance.Infrastructure --startup-project src/MegaMaintenance.Infrastructure --no-build --configuration Release --output artifacts/b25-position-forward.sql
```

`git diff --check` exit 0, çıktı boş. Yerel artifact'ler Git dışındadır. GitHub Actions sonuçları PR açıklamasında gerçek run/loglarla ayrıca bildirilir; yerel sonuçlar CI başarısı olarak sunulmaz.

### Geliştirme sırasında giderilen hatalar

Üretilen migration'ın CA1861 array analyzer hataları static readonly alanlarla giderildi. İlk hedef koşuda NULL revision number 23514 ile reddedilirken test 23502 bekledi; trigger doğrulama sırası NOT NULL kısıtına ulaşacak biçimde düzeltildi ve değişen migration yeni sentetik DB'de sıfırdan uygulandı. Sonraki hedef koşuda yeni Terminal FK'sının iki PostgreSQL internal trigger'ı eski nesne karşılaştırmasına dahil oldu; bunlar için dar ve açık footprint assertion'ı eklendi, bütün eski trigger karşılaştırmaları korundu. Test/assertion silinmedi ve skip eklenmedi.

## Kapsam dışında kalanlar ve sonraki adım

Installation/Placement, tek aktif cihaz kurulumu, Position kapasitesi, terminaller arası transfer, işlev hiyerarşisi, Assembly/SystemMembership, servis sorumluluğu, gerçek aktör, retroactive correction ve gerçek iş API/UI bu PR'de yoktur. Position rename/tag değişikliği cihaz hareketi veya Location revizyonu oluşturmaz. Tag UUID, seri veya envanter kodu yerine kullanılmaz.

Sonraki ayrı onaylı Installation aşaması bu değişmez Position/revision kimliklerini referanslayabilir. O aşamada Location TreeVersion kesiti, aynı transaction etkileşimleri, kayıt sorumluluğu ve erişim kapsamı ayrıca tasarlanmalıdır.

## Teknik kaynaklar

- [PostgreSQL 18 constraint ve statement trigger](https://www.postgresql.org/docs/18/sql-createtrigger.html)
- [PostgreSQL 18 SPI visibility ve VOLATILE](https://www.postgresql.org/docs/18/spi-visibility.html)
- [PostgreSQL 18 SET CONSTRAINTS](https://www.postgresql.org/docs/18/sql-set-constraints.html)
