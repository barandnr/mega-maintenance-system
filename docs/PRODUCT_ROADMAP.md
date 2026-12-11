# Ürün durumu ve yol haritası

11 Aralık 2026 itibarıyla kaynak tabanı `main@27ac66c`. D.3’ün commit edilmemiş pilot çalışması ayrı gösterilir. **8 Ocak 2027** ilk işlevsel teslimat için planlama hedefidir. İçerik, iş kuralları ve kabul sonuçlarına bağlıdır.

| Modül | Durum | Gözlemlenen kapsam |
| --- | --- | --- |
| Kullanıcı girişi ve oturum | Tamamlandı | Yerel HTTPS pilotunda A2 giriş, yenilemede mevcut oturum ve çıkış |
| Terminal yönetimi | Kısmen tamamlandı | Yetkili pilot terminal listesi ve detayı; yönetim yazma ekranı yok |
| Dolum adası yönetimi | Kısmen tamamlandı | Yetkili liste ve detay; genel yönetim yazma ekranı yok |
| Ekipman yönetimi | Kısmen tamamlandı | `main` salt okuma; yerel D.3 dalında ilk kayıt API’si ve dar kapsamlı pilot kayıt |
| Ekipman yaşam döngüsü | Kısmen tamamlandı | Geçmiş ve kurulum altyapısı var; uçtan uca taşıma/kapanış ekranı yok |
| Bakım yönetimi | Kullanıcı kararı gerekli | Gerçek bakım süreci ve öncelikli akış henüz tanımlanmadı |
| Periyodik bakım | Geliştirilmedi | Plan, sıklık ve görev kuralları gerekli |
| Arıza yönetimi | Geliştirilmedi | Uçtan uca akış yok |
| İş emirleri | Geliştirilmedi | Menüde planlı |
| Teknik servis | Kullanıcı kararı gerekli | Gerçek servis prosedürleri ve geçiş koşulları bekleniyor |
| Müşteri portalı | Kısmen tamamlandı | Pilot müşteri okuma yolu var; bağımsız portal modülleri yok |
| Kullanıcı ve yetki yönetimi | Kısmen tamamlandı | A2, kaynak yetkileri ve denetimli pilot SQL var; yönetim UI’si yok |
| Bildirimler | Geliştirilmedi | Kanal ve tetikleyici senaryoları belirlenmedi |
| Dashboard | Demo | Örnek envanter ve bakım göstergeleri; canlı API sağlık kontrolü |
| Raporlama | Geliştirilmedi | Menüde planlı |
| Excel veri aktarımı | Kullanıcı kararı gerekli | Alan eşlemesi, örnek dosya ve kabul kuralları bekleniyor |
| Kurulum ve dağıtım | Kısmen tamamlandı | Yerel pilot ve CI var; üretim dağıtımı ve işletim onayı yok |

## Öncelik sırası

1. **Envanter pilotunu tamamla.** D.3 değişikliklerini bağımsız PR’da incele. Olası ilk teslimat için gerçek HTTPS A2, kaynak izinleri, audit hata izolasyonu, idempotency ve ekipman liste/detay kabul ölçütlerini kaydet. Pilotun geri yükleme ve kurulum yöntemini tekrar edilebilir hale getir.
2. **İlk bakım akışına karar ver.** Kullanıcıyla gerçek ekipman alanlarını, terminal örneğini ve ilk bakım veya teknik servis senaryosunu onayla. Kayıt arayüzü gerekiyorsa bu onaya göre planla.
3. **Teslimat kabulünü kapat.** Görevli kullanıcılar, hangi pilot verisinin örnek olduğu, manuel kabul, arıza halinde geri dönüş, kanıt saklama ve güvenlik onaylarını belgele. Tam üretim erişimi için ayrı karar al.
4. **İlk kapsamın dışında planla.** Toplu Excel aktarımı, bildirim, raporlama ve ek servis modüllerini ihtiyaç, veri ve kabul kuralları netleşince ayrı işlere ayır.
