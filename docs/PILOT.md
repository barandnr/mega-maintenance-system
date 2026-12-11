# Yerel HTTPS pilotu

Bu rehber `main` üzerindeki A2 ve pilot envanter okumalarını anlatır. Pilot, onaylı sentetik kullanıcıları ve yerel `mega_mvp_pilot` PostgreSQL veritabanını kullanır. Ekipman kaydı D.3 çalışma alanında ilerleyen ayrı bir geliştirmedir.

## Kullanım

1. Pilot API ve Vite sunucusu için operatörün verdiği **HTTPS giriş adresini** kullanın. Varsayılan HTTP geliştirme portu ile pilot HTTPS portunu karıştırmayın.
2. Yerel kimlik bilgilerine erişim, operatör tarafından kısıtlı bir yerel kanal üzerinden sağlanır. Parolaları, anahtarları ve gerçek bağlantı dizelerini depo, test çıktısı veya PR’a koymayın.
3. Müşteri hesabıyla `Terminaller` ekranına gidin. Terminalden dolum adalarına ve ekipman listesine ulaşılır. Yetkili ama boş kapsam boş liste döndürebilir. Bağlantı hatasında ekran bir hata gösterir.
4. Genel Bakış’taki örnek göstergeler saha kaydı değildir. İşiniz bitince oturumu kapatın.

## Operatör hazırlığı

PostgreSQL 18 kullanın. Veritabanı onaylı izole kümede, loopback adresinde ve standart servis portundan ayrı olmalıdır. API hesabı `mega_app_runtime` ile sınırlandırılır. Identity ve Maintenance geçmişleri sırasıyla `public` ve `maintenance` şemalarında tutulur; migration hesabını API’ye vermeyin. [Rol ayrımı](RECORD_AUDIT_ROLE_SEPARATION_P1.md)

Mevcut pilot önkoşulları, repository script’lerinin hedef kimliği ve katalog kontrollerinden geçmelidir. A2 ve C1-A temeli hazır olan pilotta sıralama şöyledir.

1. Onaylı A2 operatörü, müşteri ve terminal/kuruluş ilişkisi için [terminal okuma yetkisi kurulumu](../ops/postgresql/provision-mvp-pilot-terminal-read.sql).
2. [Terminal okuma yordamı](../ops/postgresql/install-mvp-pilot-terminal-list.sql).
3. [Dolum adası kayıtları ve izinleri](../ops/postgresql/setup-mvp-pilot-filling-islands.sql), ardından [dolum adası okuma yordamı](../ops/postgresql/install-mvp-pilot-filling-island-read.sql).
4. [Ekipman okuma yordamı](../ops/postgresql/install-mvp-pilot-equipment-read.sql).

Bu işlemler bir defalık operatör kurulumudur. Pilot script’leri belirli küme kimliğine ve kurulum durumuna bağlıdır. Yeni bir kopyaya uygulama öncesi hedef, rol ve migration zinciri için ayrıca onaylı kurulum prosedürü gerekir. EF geçmişine elle kayıt eklemeyin. Tarihsel C2a/C2b kontrolleri ve D.2.2 ledger zinciri için [migration ve test sınırları](DEVELOPMENT.md#veritabanı-ve-migration-sınırları) geçerlidir.

## Başlatma

Her işlemin ayarını kendi PowerShell terminalinde tanımlayın. Bağlantı ve sertifika parolalarını güvenli yerel kaynaktan süreç ortamına alın. Aşağıdaki portlar örnektir; çalışan pilot için operatörün bildirdiği adresi kullanın.

API terminali, depo kökünde:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:DOTNET_ENVIRONMENT = 'Development'
$env:Pilot__TerminalListEnabled = 'true'
# ConnectionStrings__PostgreSql ve Kestrel HTTPS sertifika ayarlarını yerel kaynaktan tanımlayın.
dotnet run --project src/MegaMaintenance.Api --no-launch-profile --urls https://localhost:5217
```

Vite terminali, depo kökünde:

```powershell
Set-Location frontend
$env:MEGA_PILOT_BACKEND_URL = 'https://localhost:5217'
# MEGA_DEV_HTTPS_PFX, MEGA_DEV_HTTPS_PASSWORD ve gerekiyorsa MEGA_DEV_BACKEND_CA ayarlarını tanımlayın.
npm.cmd run dev -- --port 5174
```

Tarayıcı ve Vite proxy, ilgili sertifika zincirlerine güvenmelidir. Sertifika doğrulamasını devre dışı bırakmayın. API liveness ve readiness kontrollerini ayrı yapın. Oturumsuz denetimli okuma `401`, kapsam dışı terminal veya kaynak `404` döndürür. Yetkili okumada veri yanıtı ilgili denetim işlemi commit edildikten sonra gönderilir.
