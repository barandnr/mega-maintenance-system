# MEGA Maintenance System — Geliştirme ve Codex Çalışma Kuralları

Bu kurallar, bu depoda yapılan tüm geliştirme görevleri için geçerlidir.

1. **Projenin amacı:** MEGA Maintenance System profesyonel bir envanter, bakım ve teknik servis yönetim sistemidir. Çalışmaları bu amaç ve kullanıcı tarafından onaylanan kapsam içinde yürüt.

2. **Onaylanmış gereksinimler:** Onaylanmış gereksinimler dışında özellik geliştirme. Bilinmeyen iş kurallarını uydurma; gerekli bilgileri kullanıcıdan iste ve yanıt gerektiren çalışmayı bilgi gelene kadar beklet.

3. **MEGA prosedürleri:** MEGA'nın gerçek teknik servis prosedürleri henüz bilinmiyor. Bunları varsayım olarak bile kesin gereksinim gibi sunma. Önerileri açıkça öneri olarak belirt; onaylanmadan uygulama gereksinimine dönüştürme.

4. **Görev öncesi açıklama:** Her geliştirme görevinden önce kapsamı ve uygulanacak değişiklikleri açıkla. Ön onay gerektiren işlemlerde onay gelmeden ilgili değişikliği uygulama.

5. **Küçük görevler:** Büyük işleri küçük ve test edilebilir görevlere ayır. Her alt görev için beklenen sonucu ve doğrulama yöntemini belirle.

6. **Önemli teknik değişiklikler:** Veritabanı şeması, kullanıcı yetkileri, kimlik doğrulama ve sistem mimarisindeki önemli değişiklikler için uygulamadan önce kullanıcı onayı iste. Değişikliği, gerekçesini ve etkilerini onay talebinde açıkla.

7. **Gizli bilgiler:** Gerçek müşteri verisi, parola, API anahtarı veya gizli şirket bilgisini hiçbir zaman kaynak koduna ekleme. Bu bilgileri test verilerine, belgelere veya Git geçmişine de dahil etme. Örnekler ve testler için gizli bilgi içermeyen sentetik veriler kullan.

8. **Veri izolasyonu:** Müşteri verilerini müşteri ve terminal bazında izole edecek güvenlik kurallarına uy. Erişim, sorgu ve veri değişikliği işlemlerinde bu sınırları koru; müşteriler veya terminaller arasında yetkisiz veri erişimine izin verme. İzolasyonun bilinmeyen iş ayrıntılarını kullanıcıyla netleştir.

9. **Otomatik testler:** Uygulanan veya değiştirilen her iş kuralı için uygun otomatik testler yaz. Test edilmemiş işlemleri başarılı olarak raporlama; uygulama ile doğrulama durumunu ayrı belirt.

10. **Test kanıtları:** Test sonuçlarını çalıştırılan komutlar ve gerçek terminal çıktılarıyla birlikte bildir. Başarısız testleri, çalıştırılmayan testleri ve çalıştırılmama nedenlerini açıkla. Çıktı uydurma; çıktıda gizli bilgi varsa bu kısmı maskeleyip maskeleme yaptığını belirt.

11. **Branch ve merge:** Değişiklikleri görev için açılmış bir branch üzerinde yap; doğrudan main üzerinde değişiklik yapma. Kullanıcının açık onayı olmadan main branch'e merge yapma.

12. **Yıkıcı işlemler:** Kullanıcının ön onayı olmadan yıkıcı veritabanı işlemleri, veri silme veya Git geçmişini yeniden yazma işlemleri yapma. Onay talebinde hedefi, kapsamı ve veri kaybı etkisini belirt.

13. **Maliyet:** Ücretli servis, API, lisans veya hosting kullanma. Ek maliyet gerektiren bir öneriyi uygulamadan önce kullanıcıya bildir ve açık onayını al. Onay verilene kadar ücretsiz seçenekler içinde kal.

14. **Teknik belgeleme:** Kullanılan teknolojilerin sürümlerini ve önemli teknik kararları belgele. Kararların gerekçesini ve etkilerini belirt; henüz seçilmemiş teknoloji veya sürümleri kesinleşmiş gibi yazma.

15. **Görev sonu raporu:** Her görev tamamlandığında aşağıdakileri Türkçe raporla:
    - Değişen dosyalar
    - Yapılan işlemler
    - Çalıştırılan testler ve gerçek terminal çıktıları
    - Başarısız testler; yoksa bunu açıkça belirt
    - Çalıştırılmayan testler ve nedenleri
    - Bilinen riskler
    - Sonraki önerilen adım

16. **Kuralların korunması:** AGENTS.md dosyasını veya onaylanmış proje kurallarını kullanıcının açık izni olmadan değiştirme. Bir kural değişikliği gerektiğinde gerekçesini ve önerilen değişikliği açıklayıp önce onay iste.

17. **Ürün teslimi:** İş akışlarını kullanıcı sonucu ve doğrulanabilir kabul ölçütleriyle tanımla. Büyük işleri küçük ve bağımsız teslimatlara ayır. Taslak, demo, pilot ve üretim durumlarını raporda ayrı belirt.

18. **Doğrulama ve kanıt:** Değişikliğe uygun hedefli testi seç. Uygulanabilir güncel kanıtı yeniden kullan ve tam paketi yalnız görev gerektiriyorsa çalıştır. Her test koşusunda benzersiz çıktı dizini kullan. Önceki kanıtların üzerine yazma.

19. **İzolasyon ve geçici dosyalar:** Aktif iş dalını, çalışan pilotu, güvenlik sınırlarını ve korunan dosyaları muhafaza et. Yalnız göreve ait geçici veriyi onaylı dizinde tut. Temizlikten önce tam hedef yolu ve süreç sahipliğini doğrula. Başka kümeleri, worktree’leri ve arşivleri kaldırma.

20. **Git ve uzak ayarlar:** Stage, commit, push ve merge işlemlerini kullanıcı yürütür. Codex yalnız kullanıcının açıkça istediği ayrı çalışma alanını hazırlayabilir. Uzak depo ayarları ve erişim politikası için ayrı kullanıcı onayı gerekir.
