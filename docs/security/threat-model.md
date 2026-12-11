# Tehdit Modeli ve Güvenlik Sınırları (STRIDE / OWASP API)

Bu belge, **E-Commerce Analytics Engine** projesinin çok kiracılı SaaS mimarisindeki güven sınırlarını, olası saldırı vektörlerini, savunma katmanlarını ve bu savunmaları kanıtlayan otomatik testleri tanımlar.

## Güven Sınırları (Trust Boundaries)

```mermaid
flowchart LR
    subgraph Untrusted["Güvenilmeyen Bölge"]
        Browser["Web / Mobil İstemci"]
        ExtHook["Dış Webhook (Shopify / Paddle)"]
    end

    subgraph Edge["Kenar & Kimlik Sınırı"]
        Caddy["Caddy (Otomatik HTTPS / TLS)"]
        Auth["ASP.NET Identity + Cookie/CSRF + Rate Limit"]
        Hmac["HMAC-SHA256 + ±5 dk Replay Koruması"]
    end

    subgraph Core["İzole Çekirdek"]
        Api["Minimal API + State Machines"]
        Db[("PostgreSQL 18 (FORCE RLS + app.user_id)")]
    end

    Browser --> Caddy --> Auth --> Api
    ExtHook --> Caddy --> Hmac --> Api
    Api -->|"Non-BYPASSRLS Rol"| Db
```

## Tehdit Matrisi ve Savunma Katmanları

| Tehdit (OWASP / STRIDE) | Saldırı Senaryosu | Projedeki Çift Katmanlı Savunma | Doğrulayan Kanıt / Test |
| :--- | :--- | :--- | :--- |
| **BOLA / IDOR (API1)** | Kullanıcı A'nın URL'deki `storeId`, `importId` veya `intentId` değerini değiştirerek Kullanıcı B'nin verisini okuması veya silmesi | 1) `ownerId` yalnızca doğrulanmış oturum claim'inden (`ClaimTypes.NameIdentifier`) okunur.<br>2) `commerce.*` altındaki tüm kullanıcı tablolarında **PostgreSQL `FORCE ROW LEVEL SECURITY`** (`owner_id = current_setting('app.user_id', true)`) zorunludur. | `StoreSecurityTests`, `CsvMappingEndpointTests`, `BillingIdempotencyTests` |
| **RLS Bypass / Ayrıcalık Yükseltme** | Üretim ortamında API'nin `SUPERUSER` veya `BYPASSRLS` yetkili bir veritabanı rolüyle başlatılması | `StoreRuntimeRoleGuard` başlangıçta veritabanı rolünü denetler; üretimde `BYPASSRLS` / `rolsuper` tespit ederse uygulamayı durdurur. | `StoreRuntimeRoleGuard` (`StorePlatform.cs`) |
| **SSRF (API7)** | Saldırganın mağaza URL alanına `http://127.0.0.1`, `http://169.254.169.254` veya yönlendiren bir adres girmesi | Yalnızca geçerli kamusal `https://` alan adları kabul edilir, yerel/özel IP blokları reddedilir, tüm dış `HttpClient`'larda `AllowAutoRedirect = false` ve `ConnectTimeout = 5s` uygulanır. | `WooCommerceTests`, `ShopifyGateway` |
| **CSRF & Oturum Ele Geçirme** | Başka bir web sitesinin kurbanın tarayıcı çereziyle hesap silme veya mağaza değiştirme isteği atması | `__Host-` `HttpOnly` `SameSite=Strict` oturum çerezi + kimliğe bağlı `X-CSRF-TOKEN` + refresh token replay tespiti (`RefreshTokenReplayStore`). Hesap silme ve gizlilik indirmeleri güncel parola ister. | `mobile/test/*.test.ts`, `AccountEndpoints.cs` |
| **Webhook Sahteciliği & Replay** | Sahte ödeme bildirimi gönderme veya eski bir `subscription.activated` olayını tekrar oynatarak iptal edilen aboneliği açma | Sabit-zamanlı (`FixedTimeEquals`) HMAC-SHA256 imza doğrulaması + ±5 dk zaman penceresi + `commerce.billing_webhook_events (provider, event_id)` kalıcı tekilleştirme + `SubscriptionStateMachine` (`occurred_at` sıra kontrolü). | `PaddleWebhookTests`, `SubscriptionStateMachineTests`, `BillingIdempotencyTests` |
| **Çift Tahsilat / Race Condition** | Ağ kesintisinde kullanıcının "Öde" butonuna iki kez basması veya eşzamanlı istek göndermesi | Zorunlu `Idempotency-Key` + SHA-256 `request_hash` parmak izi (farklı içerikte `409`) + `FOR UPDATE` + `SET LOCAL lock_timeout = '3s'` + 2 dk yetim `in_progress` kurtarma. | `PaymentStateMachineTests`, `BillingIdempotencyTests` |
| **Gizli Anahtar & Bilgi Sızıntısı** | Loglara OAuth kodu, API anahtarı, stack trace veya iç teşhis bilgisinin sızması | Data Protection anahtar halkası ile şifreli anahtar saklama, `RedactLoggedHeaders`, query string loglamama, 500 yanıtlarında yalnızca `traceId` dönme ve `GET /health/diagnostics` ucunun üretimde `X-Diagnostics-Key` olmadan `404` dönmesi. | `CorrelationAndTelemetryMiddleware`, `DiagnosticsEndpoint.cs` |

## Üretim Öncesi Güvenlik Kontrol Listesi

- [ ] PostgreSQL uygulama kullanıcısının `NOSUPERUSER NOBYPASSRLS` olduğundan emin ol.
- [ ] `StoreAccounts:KeyRingPath` ve sertifika parolasını kalıcı, şifreli dizinde sakla; `.env.prod` ve `.store-keys/` asla Git'e girmez.
- [ ] `Diagnostics:ApiKey` için en az 32 karakterlik rastgele anahtar tanımla (tanımlanmazsa `/health/diagnostics` üretimde tamamen kapalı kalır).
- [ ] `Paddle:WebhookSecret`, `Resend:ApiKey` ve mağaza OAuth sırlarını yalnızca ortam değişkenlerinden ver.
