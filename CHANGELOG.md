# Changelog

## 2.0.0

Çok kiracılı SaaS sürümü: 6 e-ticaret platformu bağlantısı, Resend e-posta altyapısı, plan/kota yönetimi, Paddle faturalandırma webhook'u, esnaf dostu rapor ekranı ve üretim dağıtım paketi eklendi.

### Eklenenler

- **Resend REST API e-posta gönderimi**: MailKit/Mailpit yerine `Idempotency-Key` destekli, HTML + düz metin şablonlu ve kalıcı/geçici hata ayrımlı `ResendEmailTransport`.
- **6 platform entegrasyonu**: Shopify (OAuth + kalıcı geçmiş + webhook + gizlilik talepleri), Trendyol Seller API, WooCommerce REST API v3 (SSRF korumalı HTTPS doğrulaması), ikas GraphQL API, Hepsiburada OMS API ve Etsy Open API v3.
- **Mağaza bazlı platform seçici**: Açılır liste tabanlı entegrasyon merkezi ve mağaza bazında son kullanılan platformun yerel olarak hatırlanması.
- **Herkese açık SaaS kayıt ve hesap silme**: Davet kodu zorunluluğu kaldırıldı; parola doğrulamalı kalıcı hesap silme (`POST /api/account/delete`) eklendi.
- **Abonelik planları ve Paddle Billing v2**: `FORCE RLS` korumalı `account_subscriptions` tablosu (0018), dinamik mağaza kotası (`free` 3 / `pro` 10 / `business` 50), `GET /api/account/subscription` ve HMAC-SHA256 imzalı `POST /api/webhooks/paddle`.
- **Esnaf dostu rapor ekranı**: Renkli iade sağlığı özeti, günlük satış grafiğinde günlük ortalama çizgisi, ürün ciro payı çubukları ve sadeleştirilmiş Türkçe metrik etiketleri.
- **Yasal sayfalar ve fiyatlandırma**: `/#pricing`, `/#privacy`, `/#terms` ve `/#refund` bağlantıları ile alt bilgi menüsü.
- **Üretim dağıtım paketi**: `Dockerfile.api`, `Dockerfile.web`, `deploy/Caddyfile`, `compose.prod.yaml`, `.env.prod.example` ve `docs/operations/production-deployment.md`.

### Düzeltilenler

- Çok platformlu rapor doğrulama ve kaynak etiketleri (`shopify`, `trendyol`, `woocommerce`, `ikas`, `hepsiburada`, `etsy`).
- Yerel Shopify OAuth dönüşünde `*.trycloudflare.com` tünel doğrulaması (canlıda kesin origin kontrolü korunur).
- Windows CRLF satır sonlarında `CsvMappingTests` test tutarlılığı.

## 1.0.0

Initial version of the E-Commerce Analytics Engine portfolio application.

### Added

- ASP.NET Core analytical endpoints for revenue/trends, product/category ranking,
  customer RFM, cohorts and materialized revenue summaries.
- Blazor Interactive Server Dashboard with four reference-data demonstration pages.
- PostgreSQL relational schema/constraints, versioned DbUp migrations and reference seed.
- Deterministic benchmark data generation, SQL plans/statistics and API measurements.
- Explicit summary freshness metadata, shared refresh runner and optional background worker.
- API health/readiness and the same guarded build/SQL/test preparation for local and CI use.
- Setup/demo/architecture/API/performance guides and real Dashboard screenshots.
- Isolated fresh-clone installation/HTTP check and retained verification evidence.

### Fixed

- Cohort breakpoint CSS so desktop uses the table while narrow layouts use cards.

### Scope

Measured medium data contains 100,000 orders and 300,070 items. Billion-row,
production SLA and commercial SaaS capabilities are not claimed.
Authentication, tenant isolation, store integrations and cloud production
deployment remain outside this release.

See [v1.0.0 notes](docs/releases/v1.0.0.md) for verification and known limitations.
Publication and the final tag target are verified in GitHub issue #50.
