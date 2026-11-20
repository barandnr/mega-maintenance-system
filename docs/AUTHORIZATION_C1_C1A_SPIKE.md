# C1-C.1a — İzole PostgreSQL güven sınırı deneyi

**Sonuç: CONDITIONAL.** PostgreSQL 18.7 üzerinde dar `SECURITY DEFINER` çağrıları, doğrulanmış transaction bağı, en az ayrıcalıklı satır kilidi, paylaşılan terminal izolasyonu ve commit sonrasında uygulama cevabı üretimi sentetik fixture ile gösterildi. Üretim için güvenilir A2 signer sınırı, audit/commit öncesi yayın kontrolü ve gerçek şema üzerindeki kilit ayrıcalıkları ayrıca onay ve kanıt gerektirir.

İnceleme başlangıcı `da7147c213a38e9680f84bcec5201675d63a705f`. PR #28 açık ve draft idi. Deney dalı yerel ve GitHub main ile aynı `dd1bd0d55657463ea0aa03c5084467ed04e5d87b` üzerinden açıldı. Böylece bu değişiklikte yalnız deney ve rapor var. [C1-C.0 tasarımı, Draft PR #28](https://github.com/barandnr/mega-maintenance-system/pull/28)

## Ortam ve tekrarlama

Windows üzerinde PostgreSQL 18.7, .NET SDK 10.0.404, Npgsql 10.0.3 ve PostgreSQL ile gelen `pgcrypto` kullanıldı. Runner her çağrıda yeni bir data directory, rastgele loopback port, ayrı SCRAM admin/runtime logini ve `mega_c1_c1a_spike_tests` veritabanı oluşturur. C# runner ve SQL fixture veritabanı adı, loopback, major sürüm, admin principal ve sentetik işareti kontrol eder. Fixture production migration veya EF migration history kullanmaz. Kümeyi testten sonra durdurur, yerel log ve sentetik data directory inceleme için kalır.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/PostgresTrustBoundarySpike/Run-Spike.ps1
git diff --check
git diff --cached --check
```

İlk komut `initdb`, `pg_ctl`, `createdb` ve `psql -X -v ON_ERROR_STOP=1` ile ayrı kümeyi kurar. SQL fixture’ını `dotnet run --file tests/PostgresTrustBoundarySpike/Run.cs` içindeki Npgsql komutları uygular. Bağlantı parolaları ve HMAC anahtarı her koşu için yerel üretilir. Terminal özeti ve Git bunları içermez. [Runner](../tests/PostgresTrustBoundarySpike/Run-Spike.ps1), [SQL fixture](../tests/PostgresTrustBoundarySpike/Fixture.sql), [kabul kontrolleri](../tests/PostgresTrustBoundarySpike/Run.cs).

## Principal ve ACL

| Principal | Deneyde verilen erişim | Ölçülen sınır |
| --- | --- | --- |
| `spike_runtime` | SCRAM LOGIN, test DB CONNECT, `spike_access` USAGE, yalnız `open_read()` ve `read_current(uuid,uuid,uuid,uuid,text,text,bigint,bytea)` EXECUTE | Authority ve inventory SELECT/DML, schema CREATE, TEMPORARY, özel yardımcı imzalar ve `SET ROLE spike_read_owner` kapalı. Rol üyeliği yok. |
| `spike_state_owner` | NOLOGIN. Challenge kaydı için dar INSERT/SELECT ve yalnız consumed UPDATE. Doğrulama anahtarı için SELECT ve yalnız ilgili `pgcrypto` imzalarına EXECUTE. | Inventory SELECT yok. Anahtar yalnız korumalı iç doğrulamada kullanılır. |
| `spike_read_owner` | NOLOGIN. Account/session/membership/association/sentetik proof/grant için allowlist SELECT ve her tabloda yalnız `UPDATE(lock_slot)`. Asset için ID, terminal ve display adı SELECT. İç consume ve audit append EXECUTE. | İş sütunlarında UPDATE, anahtar okuma, private asset sütunu ve audit tablosu erişimi kapalı. Test trigger’ı lock sütununa no-op dahil doğrudan UPDATE’i reddeder. |
| `spike_audit_owner` | NOLOGIN. Sentetik audit fault durumuna dar SELECT ve read event sütunlarına INSERT. | Inventory SELECT ve genel raw audit sorgulama hakkı yok. |
| `spike_reader_without_lock` | NOLOGIN. Yalnız account ID SELECT. | `FOR SHARE` SQLSTATE `42501` ile reddedildi. Bu principal karşılaştırma fixture’ıdır. |
| `spike_test_admin` | Yalnız yeni cluster’da kurulum, ACL gözlemi ve fixture revoke/fault değişiklikleri. | Gerçek uygulama kullanıcısı, Admin hesabı veya operator bootstrap oluşturmaz. |

İki dış fonksiyon ve iç ayrıcalıklı yardımcılar sabit `search_path=pg_catalog, pg_temp`, tam nitelikli tablo ve extension isimleri ile oluşturuldu. `PUBLIC` EXECUTE ve test admin’inin varsayılan fonksiyon EXECUTE ACL’i kapalı. Runtime görünüm ve tablo sahibine üye değil. Metadata denetimi ile runtime SQL çağrıları birlikte ölçüldü. PostgreSQL, `SELECT ... FOR SHARE` için en az bir sütunda UPDATE ister. Bu deneyde dar izin lock almaya yetti ve statement guard o sütunda gerçek yazmayı engelledi. [PostgreSQL 18 CREATE FUNCTION](https://www.postgresql.org/docs/18/sql-createfunction.html), [SELECT ayrıcalığı](https://www.postgresql.org/docs/18/sql-select.html), [satır kilitleri](https://www.postgresql.org/docs/18/explicit-locking.html).

## Bağlama ve yayın sözleşmesi

- Sunucu challenge’ı `pg_current_xact_id()`, backend PID ve DB deadline ile kaydeder. Testte güvenilir signer rolünü C# harness temsil eder. Sürüm/audience, challenge, account, session, exact association, operation, projection ve kısa son geçerlilik aynı HMAC kapsamındadır. Scope bağı DB’de association ve aynı terminalin sentetik proof satırından türetilir. API JSON/GUC veya caller listesi izin kanıtı oluşturmaz. Anahtar iç owner dışında runtime’a verilmez.
- `read_current` HMAC ve transaction bağını doğrulayıp challenge’ı aynı transaction’da tüketir. Ardından gerçek PostgreSQL satırlarında account kind/aktiflik/MFA, session FK/stamp, revoke, idle ve mutlak süre doğrulanır. Account → session → membership → association → sentetik proof → grant sırası ile `FOR SHARE` alınır. Tam scope içinde tek izinli asset predicate ve iki sütunlu sonuç kullanılır. Test tabloları kimlik ve kanıt davranışının küçültülmüş fixture’ıdır. C1-A source graph ve gerçek A2/MEGA iş kaynağına bağlanmaz.
- `READ COMMITTED` altında ayrı reader ve revoker bağlantıları kullanıldı. Gözlemci `pg_blocking_pids` sorgusu iki beklemeyi de kanıtladı. Revoke önce commit edince okuma `42501` döndü. Okuma kilitleri önce alınmışsa revoke, okuyucu commit edene kadar bekledi. Bu sonuç yalnız ölçülen fixture grant satırı için geçerlidir.
- Okuma fonksiyonu dönmeden önce dar audit yordamını çağırır. Anında audit arızası statement ve transaction’ı kapatır. Ertelenmiş audit FK arızasında SQL sonucu önce güvenilir istemcinin belleğine geçer. Commit başarısız olduğunda harness veriyi uygulama cevabına yayımlamaz. PostgreSQL tek başına geçerli imzalı kanıtı taşıyan bir SQL istemcisinin commit öncesi sonucu görmesini engellemez. İmzalı kanıtın ve sonuç kanalının yalnız güvenilir sunucuda kalması şarttır.

## Kabul kanıtı

| Kontrol | Deneyde ölçülen davranış |
| --- | --- |
| Privilege ve owner sınırı | Gerçek runtime login’inde base-table okuma/yazma ve owner rolüne geçiş `42501`. NOLOGIN owner ve iç/özel sütun sınırları katalogdan doğrulandı. |
| Dar lock privilege | SELECT-only owner `FOR SHARE` alamadı. Dar lock sütunu verilen owner aldı. Aynı principal iş sütunlarını ve lock sütununu değiştiremedi. |
| X/Y tenant izolasyonu | Aynı terminalde her hesap kendi exact association ve asset sonucunu aldı. Ters association ve geçersiz sentetik proof reddedildi. Projection yalnız `asset_id` ve `display_name`. |
| Session ve sahte plan | Yanlış account/session eşlemesi, boş session, eski stamp, expired idle, pasif account, imzasız ve değiştirilmiş actor/scope/operation/projection girdileri reddedildi. Caller GUC’si imza yerine geçmedi. |
| Replay | Aynı transaction’da tüketim sonrası tekrar reddedildi. Başka bağlantı ve yeni transaction önceki kanıtı kullanamadı. Önceki transaction’da commit edilmiş tüketilmemiş challenge da reddedildi. |
| Search path | `proconfig` sabit yolu doğruladı. Değişen caller `search_path` fonksiyon çözümlemesini değiştirmedi. Runtime TEMPORARY ve CREATE alamadı. Object shadowing yükü çalıştırılmadı. |
| Revoke sırası | İki bağlantı ve gözlemci ile her iki bekleme sırası doğrulandı. Revoke önce commit ettiğinde bekleyen okuma ret verdi. |
| Audit rollback | Anında hata `23514`, ertelenmiş FK hatası commit’te `23503`. İki durumda da audit ve challenge state geri alındı ve uygulama cevabı yoktu. Arıza düzeldikten sonraki okuma audit’iyle commit oldu. |

Öne çıkan gerçek terminal çıktısı:

```text
PostgreSQL: PostgreSQL 18.7 on x86_64-windows, compiled by msvc-19.44.35229, 64-bit
  SQLSTATE 42501 enforced for missing lock privilege, protected columns and guarded lock slot.
  pg_blocking_pids confirmed revoke blocked by reader.
  pg_blocking_pids confirmed read blocked by revoker; post-commit SQLSTATE 42501.
  SQLSTATE 23514; buffered=False; published=false; challenge and audit rolled back.
  SQLSTATE 23503; buffered=True; published=false; challenge and audit rolled back.
Spike total: 11 passed, 0 failed.
server stopped
```

İlk koşu fixture kurulmadan önce test harness’inin C# primary constructor’ına hatalı üye erişimi nedeniyle `CS1061` ile durdu. Harness düzeltildi ve yeniden oluşturulan izole kümelerde kontroller geçti. Ham son çıktı yerelde `artifacts/c1-c1a-final.log` dosyasındadır.

## Sonraki onay ve kanıt gereken sınırlar

1. **Signer ve kanal.** Gerçek A2’den türetilen actor bağlamı, signer/anahtar işletimi, sürüm ve rotasyon, replay ve pool davranışı ayrı onay ve test gerektirir. Aynı transaction’da savepoint ile tüketimin geri alınması veya geçerli imzalı isteğin sızması test edilen sınırların dışındadır. Kısa challenge yaşam süresi, temizleme ve kaynak tüketimi ayrıca tasarlanmalı.
2. **Read audit yayın sahibi.** Güvenilir UOW, protected veriyi commit bitene kadar buffer’da tutmalı. Tüketicinin doğrudan SQL erişimi ile aynı anda geçerli kanıta erişmesi önlenemiyorsa B1’in bu sınırı sağlanamaz ve B3 ayrı güven sınırı olarak değerlendirilmelidir.
3. **Gerçek PG nesneleri.** B2.7, C1-A ve inventory şemasındaki gerçek lock kolonları/guard’ları, çoklu source graph, geniş collection kilitleri, SERIALIZABLE, load, deadlock/timeout ve gerçek audit append entegrasyonu bu deneyde sınanmadı. Production A2/DI, tam backend/frontend regresyonları ve deployment kapsam dışıydı. Production BusinessAccess mevcut kapalı kayıtta kalır.
4. **İş ve aktivasyon.** Gerçek ilişki kaynağı, doğrulayıcı personel, saklama politikası, bootstrap ve production aktivasyonu ayrı kullanıcı kararlarıdır. Sentetik proof kayıtları production `RelationshipVerificationEvidence` değildir.
