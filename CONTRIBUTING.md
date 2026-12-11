# Katkı akışı

[AGENTS.md](AGENTS.md) depo çalışma kurallarını tanımlar. Bir değişikliği güncel `main` tabanlı görev dalında, devam eden çalışmalardan ayrı inceleyin. İş kuralı, kullanıcı yetkisi ve veritabanı değişiklikleri için ilgili onayları uygulama öncesinde alın.

1. Değişiklik kapsamını ve doğrulama yöntemini belirleyin. [Geliştirme rehberine](docs/DEVELOPMENT.md) göre yalnız ilgili testleri çalıştırın.
2. Yerel çıktıları her koşu için ayrı dizinde saklayın. Test veya PR içeriğinde kimlik bilgilerine ve korunan pilot kanıtlarına yer vermeyin.
3. PR’da davranış değişikliğini, doğrulanan senaryoları ve kalan açıkları belirtin. PostgreSQL kontrollerinde yalnız ayrı sentetik test ortamı kullanın.
4. Stage, commit, push ve merge işlemlerini depo sahibi yürütür. GitHub güvenlik veya yayın ayarları için ayrı onay gerekir.

Güvenlik bulgularını [güvenlik bildirim sürecine](SECURITY.md) göre iletin.
