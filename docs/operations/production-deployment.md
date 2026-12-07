# Canlı Sunucu (Production) Kurulum Rehberi

Bu rehber, E-Commerce Analytics Engine SaaS uygulamasını kendi alan adınız ve otomatik HTTPS sertifikası ile canlıya almak için gerekli adımları özetler.

## Mimari

- **Caddy (`compose.prod.yaml`):** 80/443 portlarından trafik alır, Let's Encrypt ile otomatik HTTPS sertifikası yönetir, Expo Web uygulamasını sunar ve `/api/*` ile `/health/*` isteklerini iç ağdaki API'ye yönlendirir.
- **API (`Dockerfile.api`):** Kök olmayan (`app`) kullanıcıyla iç ağda (`:8080`) çalışır; dış dünyaya doğrudan açık değildir. Yalnızca `StoreAccounts__TrustedProxies` ile tanımlı Docker iç ağından gelen `X-Forwarded-Proto` başlığına güvenir.
- **PostgreSQL 18:** Dış dünyaya port açmaz. Migration işlemleri yönetici rolüyle, çalışan API ise kısıtlı `commerce_runtime` rolüyle (`FORCE RLS` aktif) bağlanır.

## 1. Ön Koşullar

- Ubuntu/Debian Linux sunucu (ör. Hetzner, DigitalOcean, AWS EC2 — en az 2 GB RAM) ve Docker + Docker Compose.
- Alan adı DNS ayarlarında `app.alanadin.com` için sunucu IP adresine bakan `A` kaydı.
- [Resend](https://resend.com) üzerinde doğrulanmış alan adı (SPF, DKIM ve DMARC kayıtları) ve API anahtarı.

## 2. Data Protection Sertifikası Üretimi

Üretimde şifrelenen API anahtarları ve oturum verileri için kalıcı bir PKCS#12 sertifikası gerekir:

```bash
sudo mkdir -p /etc/commerce/certs
openssl req -x509 -newkey rsa:4096 -nodes -days 1825 \
  -keyout /tmp/dp.key -out /tmp/dp.crt -subj "/CN=CommerceAnalyticsDataProtection"
openssl pkcs12 -export -out /etc/commerce/certs/dataprotection.pfx \
  -inkey /tmp/dp.key -in /tmp/dp.crt -passout pass:GUCLU_SERTIFIKA_PAROLASI
rm -f /tmp/dp.key /tmp/dp.crt
sudo chmod 644 /etc/commerce/certs/dataprotection.pfx
```

> [!WARNING]
> `/etc/commerce/certs/dataprotection.pfx` dosyasını ve `commerce_keyring` volume'unu veritabanı yedeğiyle birlikte güvenli bir yerde yedekleyin. Bu anahtarlar kaybolursa kayıtlı Trendyol/WooCommerce/Shopify API anahtarları çözülemez.

## 3. Ortam Değişkenleri (`.env.prod`)

```bash
cp .env.prod.example .env.prod
chmod 600 .env.prod
# .env.prod içine gerçek alan adı, parolalar ve Resend API anahtarını yazın
```

`.env.prod` dosyası `.gitignore` ve `.dockerignore` kapsamındadır; asla Git'e eklenmez.

## 4. Veritabanı, Migration ve Kısıtlı Rol Kurulumu

```bash
docker compose -f compose.prod.yaml --env-file .env.prod up -d postgres

# Yönetici hesabıyla tüm migration'ları (0001..0017) uygula
docker compose -f compose.prod.yaml --env-file .env.prod run --rm \
  -e ConnectionStrings__AnalyticsDb="Host=postgres;Port=5432;Database=ecommerce_analytics;Username=commerce_admin;Password=ADMIN_PAROLASI" \
  --entrypoint dotnet api /app/migrations/ECommerceAnalytics.Migrations.dll

# Kısıtlı uygulama rolünü oluştur ve yalnızca gerekli DML yetkilerini ver
docker compose -f compose.prod.yaml --env-file .env.prod exec -T postgres \
  psql -U commerce_admin -d ecommerce_analytics -v ON_ERROR_STOP=1 -v runtime_role=commerce_runtime <<'SQL'
CREATE ROLE commerce_runtime LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD 'RUNTIME_PAROLASI';
SQL

docker compose -f compose.prod.yaml --env-file .env.prod exec -T postgres \
  psql -U commerce_admin -d ecommerce_analytics -v ON_ERROR_STOP=1 -v runtime_role=commerce_runtime \
  < database/setup/0004_store_runtime_permissions.sql
```

## 5. Uygulamayı Başlatma ve Doğrulama

```bash
docker compose -f compose.prod.yaml --env-file .env.prod up -d --build
```

Sağlık kontrolü:

```bash
curl -fsS https://app.alanadin.com/health/live
curl -fsS https://app.alanadin.com/health/ready
```

İki uç nokta da `200 OK` döndüğünde `https://app.alanadin.com` üzerinden kayıt, Resend e-posta doğrulama, Trendyol/WooCommerce/Shopify bağlantısı ve kalıcı hesap silme akışları canlı olarak kullanıma hazırdır.

## 6. Shopify Canlı Aktivasyon (İsteğe Bağlı)

Shopify Partner Dashboard'da uygulamanızın yönlendirme adresini `https://app.alanadin.com/api/integrations/shopify/callback` olarak ayarlayın; `.env.prod` içinde `SHOPIFY_ENABLED=true`, `SHOPIFY_CLIENT_ID`, `SHOPIFY_CLIENT_SECRET` ve `SHOPIFY_PRIVACY_HASH_KEY` alanlarını doldurup `api` konteynerini yeniden başlatın.
