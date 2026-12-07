# E-Commerce Analytics Engine

## Ücretli servis olmadan başlat

Node.js 24, .NET 10 SDK ve yerel Docker hazırken `node scripts/run-local.mjs start` komutunu çalıştır. Mağazam `http://localhost:8081` adresinde açılır; e-posta doğrulama ve parola sıfırlama Resend API ile çalışır. [Yerel kurulum, Resend API ayarı ve ücretsiz Shopify denemesi](docs/operations/local-development.md).

C#/.NET 10, PostgreSQL 18 ve Blazor ile geliştirilen e-ticaret analitik projesi.
Tamamlanmış siparişlerden gelir, ürün/kategori performansı, müşteri RFM segmentleri
ve cohort retention hesaplar. SQL doğruluğunu referans veriyle, optimizasyon
kararlarını kaydedilmiş sorgu planları ve API ölçümleriyle gösterir.

## Uygulanan Özellikler

| Alan | Mevcut davranış |
| --- | --- |
| Gelir | Günlük/aylık gelir ve sipariş sayısı; satış olmayan dönemleri doldurma |
| Eğilim | Günlük gelir, kümülatif gelir ve hareketli ortalama |
| Ürün/kategori | Gelir veya adede göre sıralama, filtre, limit ve kararlı eşitlik sırası |
| Müşteri | RFM ham metrikleri, fixed-v1 skorları ve segmentleri |
| Retention | İlk tamamlanmış alışveriş ayına göre aylık cohort analizi |
| Gelir özeti | Materialized view üzerinden okuma; sürüm, yaş ve bayatlık bilgisi |
| Yenileme | Ortak refresh servisi, CLI ve isteğe bağlı arka plan worker'ı |
| Dashboard | Blazor Interactive Server; genel bakış, ürünler, müşteriler ve cohort ekranları |
| Operasyon | API liveness/PostgreSQL readiness; otomatik test DB hazırlığı ve GitHub Actions |

Kategori başına Top-N ayrıca bağımsız, test edilmiş bir SQL sorgusudur;
ayrı bir Top-N HTTP endpoint'i veya Dashboard ekranı olarak sunulmaz.

## Hızlı Başlangıç

Gereksinimler: Docker Desktop/Linux containers ve Compose, Git, .NET SDK
10.0.402 veya 10.0.4xx bandında daha yeni patch, Windows PowerShell 5.1/PowerShell 7.

1. [Yerel kurulum rehberini](docs/getting-started.md) izleyerek `.env`, PostgreSQL,
   migration ve referans veriyi hazırla.
2. Bir terminalde API'yi, ikinci terminalde Dashboard'u çalıştır.
3. Dashboard'u [http://localhost:5080](http://localhost:5080) üzerinden aç.

| Uygulama | Yerel adres |
| --- | --- |
| Dashboard | http://localhost:5080 |
| API | http://localhost:5156 |
| Liveness | http://localhost:5156/health/live |
| PostgreSQL readiness | http://localhost:5156/health/ready |

Bu portlar mevcut `http` launch profillerine aittir. Dashboard'un
`AnalyticsApi:BaseUrl` ayarı API adresini göstermelidir.

## Demo

Referans dönem **01.01.2026 dahil – 01.04.2026 hariç** için 650 TRY gelir,
5 tamamlanmış sipariş ve 130 TRY ortalama sipariş tutarı beklenir.

[Demo adımları ve beklenen sonuçlar](docs/demo.md), dört Dashboard sayfasını
kısa bir sunum akışında birleştirir. Genel Bakış'ın gerçek uygulama görüntüsü
aşağıdadır. Dört sayfanın görüntüsü [ekran görüntüsü kaydında](docs/demo/screenshots/README.md)
yer alır: [Ürünler/kategoriler](docs/demo/screenshots/products.png),
[Müşteri RFM](docs/demo/screenshots/customers.png),
[Cohort](docs/demo/screenshots/cohorts.png).

![Genel Bakış: 650 TRY gelir, 5 sipariş ve 130 TRY ortalama](docs/demo/screenshots/overview.png)

## Teknolojiler ve Yapı

| Konum | Sorumluluk / teknoloji |
| --- | --- |
| `src/ECommerceAnalytics.Api` | ASP.NET Core Minimal API, parser ve endpoint'ler |
| `src/ECommerceAnalytics.Application` | Kullanım senaryoları, servisler, sözleşmeler |
| `src/ECommerceAnalytics.Domain` | Bağımsız iş/domain katmanı |
| `src/ECommerceAnalytics.Infrastructure` | Dapper, Npgsql bağlantı havuzu ve PostgreSQL sorguları |
| `src/ECommerceAnalytics.Migrations` | DbUp console runner ve gömülü SQL migration'ları |
| `src/ECommerceAnalytics.Dashboard` | Blazor Web App / Interactive Server, API istemcisi |
| `database/` | Migration, referans seed, analitik SQL ve SQL kontrolleri |
| `tests/` | xUnit unit ve HTTP/PostgreSQL integration testleri |
| `tools/` | Benchmark veri üretimi, API ölçümü, summary refresh CLI |
| `benchmarks/` | Deney SQL/script'leri, ham sonuçlar ve karşılaştırmalar |
| `docs/` | Kurulum, API sözleşmeleri, mimari kararlar ve doğrulama kayıtları |

## API

| Endpoint | Açıklama |
| --- | --- |
| `GET /api/analytics/revenue` | Günlük/aylık canlı gelir |
| `GET /api/analytics/revenue/trends` | Kümülatif gelir ve hareketli ortalama |
| `GET /api/analytics/products/ranking` | Ürün sıralaması |
| `GET /api/analytics/categories/performance` | Kategori performansı |
| `GET /api/analytics/customers/rfm` | RFM skorları ve segmentler |
| `GET /api/analytics/customers/cohorts` | Aylık cohort ve retention |
| `GET /api/analytics/revenue/summary` | Snapshot metadata içeren materialized gelir |

Gelir hesabı `SUM(quantity * unit_price - discount_amount)` biçimindedir;
yalnızca `completed` siparişler kullanılır. Tarihler Europe/Istanbul takvimine
göre yorumlanır; bitiş sınırları hariçtir. İlk sürüm TRY kullanır.
Kesin parametreler ve istisnalar ilgili [API sözleşmelerinde](#dokümantasyon) açıklanır.

## Test ve CI

PostgreSQL çalışıyorken proje kökünde:

```powershell
.\scripts\verify-project.ps1
```

Komut Release build, yalnızca `ecommerce_analytics_tests` üzerinde migration/seed
hazırlığı, SQL kontrolleri, summary başlangıcı, unit ve integration testlerini
çalıştırır. Test bağlantısını yerel Compose'dan alır; normal API bağlantısını
işlem sonunda geri yükler. Veritabanını drop/reset etmez; beklenmeyen kayıtları
hata olarak bildirir. API/Dashboard'u derleme öncesinde Ctrl+C ile durdur.

Windows yerel çalışmada ve Ubuntu GitHub Actions'ta **55 unit + 221 integration**
testi geçti; başarısız/atlanan test yoktu. Bu sayılar 5 Kasım 2026 doğrulamasıdır,
sonraki kod sürümleri için sabit test sayısı beklentisi değildir.

- [Test komutu, koşullar ve loglar](docs/operations/test-and-ci.md)
- [Kalıcı CI kanıtları](docs/verification/ci/README.md)
- [Main üzerinde başarılı CI](https://github.com/gismo-o/ecommerce-analytics-engine/actions/runs/42044209199)

## Ölçülmüş Performans ve Sınırlar

Kaydedilmiş medium veri kümesi **100.000 sipariş / 300.070 sipariş kalemi** içerir.
Bu bir milyar satır veya üretim yükü doğrulaması değildir.

| Deney | Gözlem / karar |
| --- | --- |
| Parameters CTE planlaması | Yıllık SQL ortalaması 657,206 → 335,792 ms; aylık örnekte 56,954 → 73,682 ms gerileme |
| Tarih indeksi | Dar tarih aralığı için yarar gözlendi; geniş aralığın tüm maliyetini çözmedi |
| Materialized okuma | Yıllık sorguda 353,024 → 0,737 ms; iki ölçümlük deney, HTTP gecikmesi değil |
| `work_mem` 32 MB | Kararlı hız kazancı gösterilmedi; genel ayar 4 MB bırakıldı |
| Range partitioning | Kararlı kazanç gösterilmedi; uygulama tablosuna partition migration yapılmadı |

Materialized sonuçlar yenileme zamanına bağlıdır. Bayatlık, ilk doldurma,
yenileme maliyeti ve sınırlı örneklem hesaba katılmalıdır. Farklı deneylerin
SQL ve HTTP sonuçları tek bir hızlanma iddiası olarak birleştirilmez.
[Performans raporu](docs/performance/final-performance-report.md) ham kaynakları
ve trade-off'ları birlikte verir.

## v1 Kapsamı ve Sınırlamalar

Bu sürüm sentetik/referans veri kullanan yerel bir portfolyo uygulamasıdır.
Kimlik doğrulama, çok kiracılı SaaS, mağaza entegrasyonu, gerçek ödeme/sipariş
işleme ve production deployment kapsamda değildir. API ve Dashboard'u bu
hâliyle herkese açık üretim servisi olarak değerlendirme.

Revenue summary worker varsayılan olarak kapalıdır. Summary henüz
doldurulmadıysa endpoint 503 döner; bayat bir snapshot 200 yanıtında açıkça
belirtilir. Dashboard'un genel bakışı canlı gelir/trend API'lerini kullanır.

## Dokümantasyon

- [Kurulum ve çalıştırma](docs/getting-started.md)
- [Demo](docs/demo.md)
- [Gereksinimler ve kapsam](docs/requirements.md)
- [Mimari](docs/architecture/overview.md) · [Türkçe mimari rehberi](docs/tr/architecture-guide.md)
- [Mimari kararlar](docs/architecture/adr/) · [Veri modeli](docs/database/data-model.md)
- [Referans veri](docs/database/reference-dataset.md)
- [Gelir sözleşmesi](docs/api/revenue-analytics.md)
- [Ürün/kategori sözleşmesi](docs/api/product-category-analytics.md)
- [RFM sözleşmesi](docs/api/customer-rfm-analytics.md)
- [Cohort sözleşmesi](docs/api/customer-cohort-analytics.md)
- [Summary sözleşmesi](docs/api/revenue-summary.md) · [Yenileme işlemleri](docs/operations/revenue-summary-refresh.md)
- [Health/readiness](docs/operations/api-health.md) · [Test/CI](docs/operations/test-and-ci.md)
- [Performans sonuçları](docs/performance/final-performance-report.md)
- [v1.0.0 sürüm notları](docs/releases/v1.0.0.md) · [Changelog](CHANGELOG.md)
- [Temiz kurulum / sürüm kontrolü](docs/operations/release-check.md)
- [Üretim dağıtımı (Docker + Caddy)](docs/operations/production-deployment.md)
- [v1 tamamlama planı](docs/roadmap/v1-completion-plan.md)

## Gerçek Veri ve Mobil Uygulama Genişlemesi

Issue #51 kapsamında UCI Online Retail'in 541.909 satırlık gerçek tarihsel verisi,
ayrı GBP `retail` şeması ve React Native/Expo mobil istemci eklenir.
[Mobil kurulum ve kapsam](mobile/ECommerceAnalytics.Mobile/README.md),
[veri kaynağı ve hesaplama kuralları](docs/database/online-retail.md).
Mobil istemci dahil edilen gerçek-veri raporlarıyla başlayabilir; .NET API bağlantısı
isteğe bağlıdır. Fiziksel cihaz kontrolü ve imzalı uygulama yayını ayrı adımlardır.

## Çok Kiracılı SaaS ve Mağaza Entegrasyonları (v2.0.0)

Mobil ve web üzerindeki **Mağazam** akışı; herkese açık hesap kaydı, parola doğrulamalı hesap silme, `FORCE RLS` ile hesap izolasyonu, abonelik plan kotaları (`free`, `pro`, `business`), Paddle Billing v2 webhook desteği ve CSV yükleme akışını içerir. UCI demo verisinden tamamen ayrıdır. [Kurulum, CSV sözleşmesi ve barındırma kuralları](docs/operations/store-onboarding.md).

Desteklenen canlı mağaza bağlantıları: **Trendyol**, **Hepsiburada**, **ikas**, **WooCommerce**, **Shopify** ve **Etsy**.

Hesap doğrulama ve parola sıfırlama e-postaları şifreli outbox kuyruğu ve **Resend REST API** ile gönderilir. [E-posta kurulumu ve işletim rehberi](docs/operations/account-email.md).

Üretim sunucusunda Docker + Caddy (otomatik HTTPS) ile yayınlamak için [üretim dağıtım rehberine](docs/operations/production-deployment.md) bak.


## Kalıcı Shopify geçmişi

Shopify siparişleri onaydan sonra ayrı, FORCE RLS korumalı geçmişte biriktirilir. Son 60 günlük kontrol penceresinden çıkan satışlar silinmez; tekrar alınan sipariş ve iadeler çoğaltılmaz. CSV raporları ayrı kalır. [Kurulum, erişim sınırları ve güvenli yükseltme](docs/operations/shopify-history.md).

## Shopify değişiklik bildirimleri

İmzalı webhook bildirimleri kalıcı makbuz ve sıra numarasıyla mevcut kuyruğu uyandırır. Kullanıcı hızlı güncellemeyi ayrıca açar; saatlik kontrol devam eder. Gelen tutar doğrudan satışa yazılmaz. [Kurulum, güvenlik ve kapsam](docs/operations/shopify-webhooks.md).

## Shopify gizlilik talepleri

İmzalı kaldırma, müşteri veri dosyası ve silme bildirimleri kalıcı kuyrukta işlenir. Mağaza sahibi talepleri sade bir ekrandan takip eder; indirme ve kalıcı silme güncel parola ister. Silme engelleri verilerin sonraki aktarımda geri gelmesini önler. [Migration 0016, kurulum ve işletim sorumlulukları](docs/operations/shopify-privacy.md).
