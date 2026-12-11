# E-Commerce Analytics Engine

Birden fazla e-ticaret kanalındaki siparişleri tek bir panelde toplayıp net satış, iade, ürün performansı ve müşteri davranışlarını gösteren çok kiracılı analitik platformu.

**.NET 10**, **PostgreSQL 18** (`FORCE RLS`) ve **Expo (Web / PWA / Mobil)** ile geliştirildi. Kendi mağazanı bağlayıp canlı rapor alabilir ya da kurulumsuz olarak dahil edilen gerçek tarihsel veri setiyle (UCI Online Retail) tüm ekranları anında inceleyebilirsin.

---

## Ekran Görüntüleri

### Analitik Raporlar ve Ürün / Müşteri Takibi

| Satış Özeti & Hızlı Dönem Geçişi | KPI Kartları & İade Sağlığı Özeti | Aylık / Haftalık / Günlük Satış Eğilimi |
| :---: | :---: | :---: |
| ![Satış Özeti](docs/demo/screenshots/saas-overview.jpg) | ![Dönem Özeti](docs/demo/screenshots/saas-insights.png) | ![Satış Eğilimi](docs/demo/screenshots/saas-trend.png) |

| En Çok Kazandıranlar & Coğrafya | Ürün Performansı & Hızlı Filtreler | Müşteri Segmentleri & Arama |
| :---: | :---: | :---: |
| ![En Çok Kazandıranlar](docs/demo/screenshots/saas-top-products-geo.png) | ![Ürün Performansı](docs/demo/screenshots/saas-products.png) | ![Müşteri Segmentleri](docs/demo/screenshots/saas-customers.png) |

| Müşteri Geri Dönüşü (Cohort) | Mağazam Hesap Girişi | Çoklu Mağaza Yönetimi |
| :---: | :---: | :---: |
| ![Müşteri Geri Dönüşü](docs/demo/screenshots/saas-cohorts.png) | ![Mağazam Giriş](docs/demo/screenshots/saas-workspace-auth.png) | ![Mağaza Yönetimi](docs/demo/screenshots/saas-stores.png) |

### Platform Entegrasyonları, Abonelik ve Rapor Çıktısı

| Trendyol Satıcı API Bağlantısı | 6 Platform + CSV Seçim Menüsü | Abonelik, Kota & Hesap Yönetimi |
| :---: | :---: | :---: |
| ![Trendyol Bağlantısı](docs/demo/screenshots/saas-trendyol-connect.png) | ![Platform Menüsü](docs/demo/screenshots/saas-integrations-menu.png) | ![Abonelik ve Kota](docs/demo/screenshots/saas-subscription.png) |

| Tek Tıkla PDF / Yazdır Rapor Çıktısı |
| :---: |
| ![PDF Rapor Çıktısı](docs/demo/screenshots/saas-pdf-export.png) |

---

## Neler Var?

- **6 platform entegrasyonu + CSV:** Trendyol, Hepsiburada, ikas, WooCommerce, Shopify ve Etsy mağazalarını tek hesaptan bağlayabilir veya CSV dosyası yükleyebilirsin.
- **Esnaf dostu raporlar & dışa aktarma:** Kasaya giren net satış, önceki döneme göre % değişim rozeti, iade sağlığı özeti, aylık/haftalık/günlük yumuşak eğilim grafiği, ürün ciro payı çubukları, müşteri segmentleri ve tek tıkla Excel uyumlu CSV / PDF rapor çıktısı.
- **Çok kiracılı güvenlik (`FORCE RLS`):** Her hesabın verisi PostgreSQL satır düzeyi güvenlikle kesin olarak ayrılır; API anahtarları şifrelenerek saklanır (`StoreRuntimeRoleGuard` üretimde `BYPASSRLS` rolünü reddeder).
- **Ödeme dayanıklılığı (Idempotency & State Machines):** Çift tıklama ve ağ kesintisine karşı `Idempotency-Key` + SHA-256 parmak izi, `FOR UPDATE` + `lock_timeout = 3s`, yetim `in_progress` kurtarma, webhook `event_id` tekilleştirme ve sırasız olayları engelleyen `PaymentStateMachine` / `SubscriptionStateMachine`.
- **Hız ve gözlemlenebilirlik:** Snapshot `version` bazlı HTTP `ETag` (`304 Not Modified`), Brotli/Gzip sıkıştırma, `X-Correlation-ID`, `System.Diagnostics.Metrics` (`ObservabilityTracker`), tüm 7 dış API için `OutboundTelemetryHandler` ve korumalı `GET /health/diagnostics`.
- **Üretime hazır dağıtım & PWA:** Docker + Caddy ile otomatik HTTPS (`compose.prod.yaml`), telefonda ana ekrana eklenebilir PWA yapılandırması ve Resend REST API üzerinden şifreli outbox e-posta gönderimi.

### Desteklenen Platformlar

| Platform | Bağlantı Yöntemi | Öne Çıkan Özellikler |
| :--- | :--- | :--- |
| **Shopify** | OAuth 2.0 | Kalıcı sipariş geçmişi, imzalı webhook, gizlilik talepleri |
| **Trendyol** | Seller API | Sipariş/iade aktarımı ve net satış ayrıştırması |
| **Hepsiburada** | OMS API | Sipariş ve ürün bazlı performans aktarımı |
| **ikas** | GraphQL OAuth | `client_credentials` ile otomatik sipariş çekme |
| **WooCommerce** | REST API v3 | SSRF korumalı HTTPS doğrulaması ve kısmi iade desteği |
| **Etsy** | Open API v3 | `x-api-key` + `Bearer` ile mağaza aktarımı |
| **CSV Yükleme** | Dosya aktarımı | Başlık eşleme, önizleme ve onaylı anlık rapor |

---

## Mimari ve Veri Akışı

### Sistem Mimarisi

```mermaid
flowchart LR
    User["Kullanıcı (Web / PWA / Mobil)"] --> Web["Expo Web & Mobil İstemci"]
    Web --> Proxy["Caddy (Otomatik HTTPS)"]
    Proxy --> Api["ASP.NET Core Minimal API (.NET 10)"]
    Api --> Db[("PostgreSQL 18 (FORCE RLS)")]
    Api --> Platforms["Shopify / Trendyol / Hepsiburada / ikas / WooCommerce / Etsy"]
    Api --> Resend["Resend REST API (E-posta)"]
    Paddle["Paddle Billing v2"] -->|İmzalı Webhook + event_id| Api
```

### Mağaza Sipariş Aktarım Akışı

```mermaid
flowchart TD
    A["Mağaza Bağla (API / OAuth / CSV)"] --> B["Anahtarları Şifrele ve Doğrula"]
    B --> C["Siparişleri Çek ve Önizleme Oluştur"]
    C --> D{"Kullanıcı Onayı"}
    D -->|Onaylandı| E["FORCE RLS Korumalı Geçmişe Yaz"]
    E --> F["ETag Korumalı Net Satış, Ürün ve Müşteri Raporları"]
```

---

## Hızlı Başlangıç

### 1. Yerelde Çalıştır (Tek Komut)

Gereksinimler: **Node.js 24**, **.NET 10 SDK** ve **Docker**.

```powershell
node scripts/run-local.mjs start
```

Komut yerel PostgreSQL konteynerini, migration'ları, API'yi ve web arayüzünü başlatır:

| Servis | Yerel Adres |
| :--- | :--- |
| Web Uygulaması (Mağazam + Demo) | http://localhost:8081 |
| API | http://localhost:5156 |
| Liveness / Readiness / Diagnostics | http://localhost:5156/health/live · `/health/ready` · `/health/diagnostics` |

Yerel Resend API anahtarı ve ücretsiz Shopify test mağazası kurulumu için [yerel geliştirme rehberine](docs/operations/local-development.md) bak.

### 2. Üretim Sunucusunda Yayınla (Docker + Caddy)

`.env.prod.example` dosyasını `.env.prod` olarak kopyalayıp alan adı ve anahtarları girdikten sonra:

```bash
docker compose -f compose.prod.yaml up -d --build
```

Adım adım VPS, DNS ve Caddy HTTPS ayarları [üretim dağıtım rehberinde](docs/operations/production-deployment.md) yer alır.

---

## Proje Yapısı

| Klasör | Sorumluluk |
| :--- | :--- |
| `src/ECommerceAnalytics.Api` | Minimal API endpoint'leri, auth, correlation/telemetri middleware, webhook'lar |
| `src/ECommerceAnalytics.Application` | İş kuralları, servisler ve rapor oluşturma |
| `src/ECommerceAnalytics.Domain` | Bağımsız domain modelleri ve ödeme/abonelik durum makineleri |
| `src/ECommerceAnalytics.Infrastructure` | Dapper, PostgreSQL sorguları, idempotency, gözlemlenebilirlik, Resend ve platform istemcileri |
| `src/ECommerceAnalytics.Migrations` | DbUp ile yönetilen SQL migration'ları (`0001`–`0020`) |
| `mobile/ECommerceAnalytics.Mobile` | Expo (React Native + Web/PWA) kullanıcı arayüzü |
| `src/ECommerceAnalytics.Dashboard` | Blazor Interactive Server referans analitik arayüzü |
| `tests/` | xUnit birim (`241+`) ve gerçek PostgreSQL entegrasyon testleri |
| `deploy/` | Caddyfile ve üretim yapılandırmaları |
| `docs/` | Kurulum, mimari, ödünleşim analizi, tehdit modeli ve işletim rehberleri |

---

## Test ve Doğrulama

```powershell
# .NET birim testleri
dotnet test tests/ECommerceAnalytics.UnitTests -c Release

# Mobil / Web tip kontrolü, birim ve tarayıcı testleri
cd mobile/ECommerceAnalytics.Mobile
npm run typecheck
npm test
npm run test:browser

# Tam proje doğrulaması (build + SQL + unit + integration)
.\scripts\verify-project.ps1
```

---

## Dokümantasyon

- **Kurulum & Yayın:** [Yerel geliştirme](docs/operations/local-development.md) · [Üretim dağıtımı (Docker + Caddy)](docs/operations/production-deployment.md) · [Kök neden analizi (RCA) kılavuzu](docs/operations/root-cause-analysis-runbook.md) · [E-posta (Resend)](docs/operations/account-email.md) · [Mağaza & CSV kurulumu](docs/operations/store-onboarding.md)
- **Shopify Detayları:** [Kalıcı geçmiş](docs/operations/shopify-history.md) · [Webhook bildirimleri](docs/operations/shopify-webhooks.md) · [Gizlilik talepleri](docs/operations/shopify-privacy.md)
- **Mimari & Güvenlik:** [Mimari genel bakış](docs/architecture/overview.md) · [Ödünleşim analizi (Trade-offs)](docs/architecture/trade-offs.md) · [Tehdit modeli ve güvenlik sınırları](docs/security/threat-model.md) · [Türkçe mimari rehberi](docs/tr/architecture-guide.md) · [Veri modeli](docs/database/data-model.md) · [Performans raporu](docs/performance/final-performance-report.md)
- **Sürümler:** [Changelog](CHANGELOG.md) · [v1.0.0 sürüm notları](docs/releases/v1.0.0.md)
