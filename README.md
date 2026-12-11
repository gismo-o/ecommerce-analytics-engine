# E-Commerce Analytics Engine

Birden fazla e-ticaret kanalındaki siparişleri tek bir panelde toplayıp net satış, iade, ürün performansı ve müşteri davranışlarını gösteren analitik platformu.

**.NET 10**, **PostgreSQL 18** (`FORCE RLS`) ve **Expo (Web / Mobil)** ile geliştirildi. Hem kendi mağazanı bağlayıp canlı rapor alabilirsin hem de kurulumsuz olarak dahil edilen gerçek tarihsel veri setiyle (UCI Online Retail) ekranları inceleyebilirsin.

---

## Ekran Görüntüleri

| Satış Özeti & Hızlı Dönem Geçişi | Satış Eğilimi & En Çok Kazandıranlar | Ürün Performansı & Filtreler |
| :---: | :---: | :---: |
| ![Satış Özeti](docs/demo/screenshots/saas-overview.png) | ![Satış Eğilimi](docs/demo/screenshots/saas-trend.png) | ![Ürün Performansı](docs/demo/screenshots/saas-products.png) |

---

## Neler Var?

- **6 platform entegrasyonu + CSV:** Trendyol, Hepsiburada, ikas, WooCommerce, Shopify ve Etsy mağazalarını tek hesaptan bağlayabilir veya CSV dosyası yükleyebilirsin.
- **Esnaf dostu raporlar:** Kasaya giren net satış, iade oranı sağlık özeti, aylık/haftalık/günlük eğilim grafiği, ürün ciro payı ve müşteri segmentleri.
- **Hesap izolasyonu (`FORCE RLS`):** Her kullanıcının mağaza ve sipariş verisi PostgreSQL satır düzeyi güvenlikle kesin olarak ayrılır; API anahtarları sunucuda şifrelenerek saklanır.
- **Abonelik ve e-posta altyapısı:** Plan bazlı mağaza kotaları (`free`, `pro`, `business`), imzalı Paddle Billing v2 webhook desteği ve Resend REST API ile şifreli outbox üzerinden doğrulama/sıfırlama e-postaları.
- **Üretime hazır dağıtım:** Docker + Caddy ile otomatik HTTPS kurulumu (`compose.prod.yaml`).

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
    User["Kullanıcı (Web / Mobil)"] --> Web["Expo Web & Mobil İstemci"]
    Web --> Proxy["Caddy (Otomatik HTTPS)"]
    Proxy --> Api["ASP.NET Core Minimal API (.NET 10)"]
    Api --> Db[("PostgreSQL 18 (FORCE RLS)")]
    Api --> Platforms["Shopify / Trendyol / Hepsiburada / ikas / WooCommerce / Etsy"]
    Api --> Resend["Resend REST API (E-posta)"]
    Paddle["Paddle Billing v2"] -->|İmzalı Webhook| Api
```

### Mağaza Sipariş Aktarım Akışı

```mermaid
flowchart TD
    A["Mağaza Bağla (API / OAuth / CSV)"] --> B["Anahtarları Şifrele ve Doğrula"]
    B --> C["Siparişleri Çek ve Önizleme Oluştur"]
    C --> D{"Kullanıcı Onayı"}
    D -->|Onaylandı| E["FORCE RLS Korumalı Geçmişe Yaz"]
    E --> F["Net Satış, Ürün ve Müşteri Raporları"]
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
| Liveness / Readiness | http://localhost:5156/health/live · `/health/ready` |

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
| `src/ECommerceAnalytics.Api` | Minimal API endpoint'leri, auth, webhook'lar ve mağaza bağlantıları |
| `src/ECommerceAnalytics.Application` | İş kuralları, servisler ve rapor oluşturma |
| `src/ECommerceAnalytics.Domain` | Bağımsız domain modelleri |
| `src/ECommerceAnalytics.Infrastructure` | Dapper, PostgreSQL sorguları, Resend ve platform istemcileri |
| `src/ECommerceAnalytics.Migrations` | DbUp ile yönetilen SQL migration'ları (`0001`–`0019`) |
| `mobile/ECommerceAnalytics.Mobile` | Expo (React Native + Web) kullanıcı arayüzü |
| `src/ECommerceAnalytics.Dashboard` | Blazor Interactive Server referans analitik arayüzü |
| `tests/` | xUnit birim ve gerçek PostgreSQL entegrasyon testleri |
| `deploy/` | Caddyfile ve üretim yapılandırmaları |
| `docs/` | Kurulum, API sözleşmeleri, mimari ve işletim rehberleri |

---

## Test ve Doğrulama

```powershell
# .NET birim testleri
dotnet test tests/ECommerceAnalytics.UnitTests -c Release

# Mobil / Web tip kontrolü ve testler
cd mobile/ECommerceAnalytics.Mobile
npm run typecheck
npm test

# Tam proje doğrulaması (build + SQL + unit + integration)
.\scripts\verify-project.ps1
```

---

## Dokümantasyon

- **Kurulum & Yayın:** [Yerel geliştirme](docs/operations/local-development.md) · [Üretim dağıtımı (Docker + Caddy)](docs/operations/production-deployment.md) · [Kök neden analizi (RCA) kılavuzu](docs/operations/root-cause-analysis-runbook.md) · [E-posta (Resend)](docs/operations/account-email.md) · [Mağaza & CSV kurulumu](docs/operations/store-onboarding.md)
- **Shopify Detayları:** [Kalıcı geçmiş](docs/operations/shopify-history.md) · [Webhook bildirimleri](docs/operations/shopify-webhooks.md) · [Gizlilik talepleri](docs/operations/shopify-privacy.md)
- **Mimari & Güvenlik:** [Mimari genel bakış](docs/architecture/overview.md) · [Ödünleşim analizi (Trade-offs)](docs/architecture/trade-offs.md) · [Tehdit modeli ve güvenlik sınırları](docs/security/threat-model.md) · [Türkçe mimari rehberi](docs/tr/architecture-guide.md) · [Veri modeli](docs/database/data-model.md) · [Performans raporu](docs/performance/final-performance-report.md)
- **Sürümler:** [Changelog](CHANGELOG.md) · [v1.0.0 sürüm notları](docs/releases/v1.0.0.md)
