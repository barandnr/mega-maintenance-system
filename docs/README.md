# Dokümantasyon indeksi

## Güncel giriş noktaları

| İhtiyaç | Belge |
| --- | --- |
| Proje kapsamı ve hızlı başlangıç | [README](../README.md) |
| Geliştirme ortamı, PostgreSQL, migration ve test | [Windows geliştirme rehberi](DEVELOPMENT.md) |
| Yerel HTTPS, A2 ve terminal/ada/ekipman okuma | [Pilot rehberi](PILOT.md) |
| Ürün kapsamı ve teslimat sırası | [Ürün yol haritası](PRODUCT_ROADMAP.md) |
| Bakım denetiminin bulguları ve doğrulaması | [11 Aralık 2026 depo denetimi](REPOSITORY_AUDIT_2026-12-11.md) |
| Katkı ve güvenlik bildirimi | [Katkı](../CONTRIBUTING.md) · [Güvenlik](../SECURITY.md) |
| Marka varlıkları | [Marka rehberi](BRANDING.md) |

## Mimari ve karar kayıtları

Belge başındaki tarih, PR veya SHA, o çalışmanın doğrulama kapsamını gösterir. Bu kayıtlar bugünkü pilot kurulumunun yerine geçmez.

- Ürün ve domain temeli: [Gereksinimler](REQUIREMENTS.md), [Paydaşlar](STAKEHOLDER_MODEL.md), [Domain modeli](DOMAIN_MODEL.md), [Domain kararları](DOMAIN_DECISIONS.md), [Mimari](ARCHITECTURE.md).
- Güvenlik ve erişim: [Tehdit modeli](SECURITY_THREAT_MODEL.md), [Erişim tasarımı](SECURITY_ACCESS_DESIGN.md), [Karar kaydı](SECURITY_DECISION_REGISTER.md), [Yetkilendirme modeli](AUTHORIZATION_MODEL.md), [İç yetki modeli](INTERNAL_AUTHORIZATION_MODEL.md).
- A1 ve A2: [Identity](IDENTITY_A1.md), [Kimlik doğrulama mimarisi](AUTHENTICATION_ARCHITECTURE.md), [Plan](AUTH_IMPLEMENTATION_PLAN.md), [A2 oturumu](AUTH_SESSION_A2.md).
- Maintenance temeli: [Çekirdek](MAINTENANCE_CORE_B2_1.md), [Terminal konumu](TERMINAL_LOCATION_TREE_B2_3.md), [Konum geçmişi](LOCATION_HISTORY_B2_3_1.md), [Fiziksel varlık](PHYSICAL_ASSET_IDENTITY_B2_4.md), [Fonksiyonel konum](FUNCTIONAL_POSITION_REVISIONS_B2_5.md), [Kurulum geçmişi](ASSET_INSTALLATION_HISTORY_B2_6.md), [Sorumluluk ve denetim](RECORD_RESPONSIBILITY_AUDIT_B2_7.md), [Rol ayrımı](RECORD_AUDIT_ROLE_SEPARATION_P1.md).
- Yetki kararları ve sorgular: [B1.1](AUTHORIZATION_B1_1.md), [C1 tasarımı](AUTHORIZATION_C1_DESIGN.md), [C1-A](AUTHORIZATION_C1_A_IMPLEMENTATION.md), [B.1](AUTHORIZATION_C1_B1_IMPLEMENTATION.md), [B.2](AUTHORIZATION_C1_B2_IMPLEMENTATION.md), [B.3](AUTHORIZATION_C1_B3_IMPLEMENTATION.md).
- PostgreSQL güven sınırı çalışmaları: [C0](AUTHORIZATION_C1_C0_TRUST_BOUNDARY_DESIGN.md), [C1a](AUTHORIZATION_C1_C1A_SPIKE.md), [C1b](AUTHORIZATION_C1_C1B_SPIKE.md), [C1c](AUTHORIZATION_C1_C1C_REAL_SCHEMA_SPIKE.md), [C1d](AUTHORIZATION_C1_C1D_LOCK_AND_READ_AUDIT_SPIKE.md).
- Kilit ve okuma denetimi: C2a [tasarım](AUTHORIZATION_C1_C2A_LOCK_MIGRATION_DESIGN.md) ve [uygulama](AUTHORIZATION_C1_C2A_LOCK_MIGRATION_IMPLEMENTATION.md); C2b [tasarım](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_DESIGN.md) ve [uygulama](AUTHORIZATION_C1_C2B_INVENTORY_READ_AUDIT_IMPLEMENTATION.md).
- Güvenilir A2 kanıtı: [C3 tasarımı](AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md), [Zarf](AUTHORIZATION_C1_C3A1_TRUSTED_BOUNDARY_CANONICAL_ENVELOPE_IMPLEMENTATION.md), [HMAC](AUTHORIZATION_C1_C3A2A_POSTGRES_HMAC_FEASIBILITY.md), [Yerel doğrulayıcı](AUTHORIZATION_C1_C3A2B_ISOLATED_NATIVE_VERIFIER.md), [HTTPS işlem sınırı](AUTHORIZATION_C1_C3A3B_HTTPS_A2_NATIVE_UOW.md), [Commit sonrası yayın](AUTHORIZATION_C1_C3A3C_COMMIT_GATED_HTTPS.md).
