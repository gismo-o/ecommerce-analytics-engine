# Katmanlar Arası Kök Neden Analizi (RCA) Kılavuzu

Canlı sistemde yavaşlama, `5xx` artışı veya zaman aşımı yaşandığında sorunun **PostgreSQL bağlantı havuzu**, **rapor ETag/önbellek katmanı** ya da **3. parti mağaza/e-posta API'si** kaynaklı olup olmadığını 3 adımda izole etme rehberi.

## 1. Hızlı Teşhis: `GET /health/diagnostics`

Geliştirme ortamında doğrudan, üretimde ise `Diagnostics:ApiKey` ile tanımlanan gizli anahtarı `X-Diagnostics-Key` başlığıyla göndererek anlık katman özetini al:

```bash
curl -H "X-Diagnostics-Key: $DIAGNOSTICS_API_KEY" https://api.example.com/health/diagnostics
```

Dönen `signals` dizisi ilk şüpheli katmanı otomatik işaretler:

| Sinyal | Anlamı | İlk Müdahale |
| :--- | :--- | :--- |
| `outbound_api_degraded:<provider>` | İlgili 3. parti API (örn. `trendyol`, `shopify`, `resend`) p95 ≥ 2000 ms, timeout veya ≥ %20 hata veriyor | Dış sağlayıcı durum sayfasını kontrol et; ilgili bağlantının senkronizasyonunu geçici duraklat |
| `db_lock_wait_detected` | PostgreSQL'de kilit bekleyen sorgu var (`wait_event_type = 'Lock'`) | Aşağıdaki `pg_stat_activity` kilit sorgusuyla engelleyen PID'yi bul |
| `db_pool_high_usage` | Toplam bağlantı sayısı `max_connections` değerinin %80'ine ulaştı | Uzun süren transaction'ları ve `idle_in_transaction` sayısını kontrol et |
| `db_idle_in_transaction_elevated` | Açık kalmış ama commit/rollback olmamış transaction birikiyor | Dış API çağrısı bir DB transaction'ı içinden yapılıyor mu kontrol et |
| `http_p95_elevated` / `http_5xx_rate_high` | İstemci yanıt süresi > 500 ms veya 5xx ≥ %5 | `X-Correlation-ID` / `traceId` ile uygulama logunda yavaş/hatalı uç noktayı filtrele |

## 2. Katman Ayrıştırma Karar Ağacı

```mermaid
flowchart TD
    Start["Yavaşlama / 5xx Alarmı"] --> Diag["GET /health/diagnostics"]
    Diag --> Out{"outbound_api_degraded var mı?"}
    Out -->|Evet| OutCheck["İlgili 3. parti API yavaş/hata veriyor. DB idle_in_transaction artmış mı?"]
    OutCheck -->|Hayır| ThirdParty["Kök Neden: 3. Parti API (DB sağlıklı)"]
    OutCheck -->|Evet| Cascade["Zincirleme Etki: Transaction içinde dış çağrı / bekleyen işçi var"]
    Out -->|Hayır| Db{"db_lock_wait veya db_pool_high_usage var mı?"}
    Db -->|Evet| DbCheck["pg_stat_activity ile kilitleyen sorguyu ve EXPLAIN ANALYZE'ı incele"]
    Db -->|Hayır| Etag{"reportEtagHitRatePercent düştü mü?"}
    Etag -->|Evet| CacheCheck["İstemci If-None-Match göndermiyor veya sık yeni snapshot yayımlanıyor"]
    Etag -->|Hayır| AppLog["traceId / X-Correlation-ID ile yavaş endpoint logunu incele"]
```

## 3. PostgreSQL Canlı Kilit ve Bağlantı Sorguları

```sql
-- Kilit bekleyen ve 5 saniyeden uzun süren aktif sorgular
SELECT pid, state, wait_event_type, wait_event,
       now() - query_start AS duration,
       left(query, 120) AS query_preview
FROM pg_stat_activity
WHERE datname = current_database()
  AND state <> 'idle'
ORDER BY duration DESC;
```

## 4. `dotnet-counters` ile Canlı Metrik Akışı

```powershell
dotnet-counters monitor --name ECommerceAnalytics.Api --counters ECommerceAnalytics.Observability
```

İzlenen sayaçlar: `http_requests_total`, `http_errors_5xx_total`, `http_request_duration_ms`, `report_etag_hits_total`, `report_etag_misses_total`, `outbound_api_requests_total`, `outbound_api_failures_total`, `outbound_api_duration_ms`.
