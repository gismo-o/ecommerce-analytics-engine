# Mimari Ödünleşim Analizi (Trade-off Matrisi)

Bu belge, **E-Commerce Analytics Engine** projesinin v1.0.0 ve v2.0.0 mimarisinde alınan temel teknik kararları, reddedilen alternatifleri, kabul edilen maliyetleri ve bu kararların **hangi ölçek eşiğinde yeniden değerlendirilmesi gerektiğini** kayıt altına alır.

## Özet Karar Matrisi

| Konu | Seçilen Tasarım | Reddedilen Alternatif | Kazandığımız | Vazgeçtiğimiz / Risk | Yeniden Değerlendirme Eşiği |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Çok Kiracılı İzolasyon** | Tek PostgreSQL + `FORCE RLS` (`app.user_id`) | Kiracı başına ayrı DB veya ayrı şema | Sıfır şema çoğaltma, tek migration hattı, düşük RAM/maliyet | Sorgu başına `set_config` disiplini şart; tek DB kaynak paylaşımı | Kurumsal müşteri özel izole DB talep ettiğinde veya > 50.000 aktif mağazada |
| **Ödeme & Webhook Eşzamanlılığı** | PostgreSQL `FOR UPDATE` + `SET LOCAL lock_timeout = '3s'` + Stale `in_progress` Lease (2 dk) | Redis Distributed Lock veya saf Optimistic Lock (`WHERE version`) | Ek servis (Redis) olmadan ACID tutarlılık; çökme sonrası yetim anahtar kurtarma; `55P03` ile pool koruması | Aynı hesapta eşzamanlı yüksek yazma trafiğinde kısa kilit beklemesi (`503 Retry-After`) | Aynı hesap altında saniyede > 20 eşzamanlı ödeme/webhook olduğunda |
| **Ödeme Durum Yönetimi** | Saf Domain Durum Makinesi (`PaymentStateMachine`, `SubscriptionStateMachine`) + `occurred_at` sırası | Event Sourcing veya doğrudan `UPSERT` | Sırasız webhook'ların yeni durumu ezmesini engeller; basit, test edilebilir domain kodu | Her geçmiş ara geçiş için tam event replay motoru yok (`billing_webhook_events` denetim tablosu yeterli) | Karmaşık parçalı tahsilat / çoklu taksit defteri gerektiğinde |
| **Rapor Okuma Performansı** | Snapshot `version` bazlı HTTP `ETag` (`304 Not Modified`) + `Cache-Control: private, no-cache` | Redis dağıtık önbellek | **Sıfır cache invalidation hatası**; değişmeyen raporda DB satır okuması ve JSON serileştirme tamamen atlanır | Farklı cihazlardan aynı anda ilk kez açıldığında 1 kez DB okunur | Saniyede > 500 farklı istemciden eşzamanlı rapor okuma geldiğinde |
| **Arka Plan Kuyruğu** | PostgreSQL `SKIP LOCKED` (`AccountEmailWorker`, `ImportJobs`, `ShopifyMaintenanceWorker`) | RabbitMQ / Kafka / Redis Streams | Tek veritabanında atomik Outbox (dual-write riski yok), düşük işletim maliyeti | Boşta periyodik polling yükü; çok yüksek iş hacminde DB IOPS tüketimi | Saniyede > 200 arka plan işi veya çoklu bağımsız tüketici grubu gerektiğinde |
| **Mağaza Veri Aktarımı** | Önizleme (`Preview`) + Kullanıcı Onayı + Kalıcı Geçmiş | Arka planda sessiz otomatik üzerine yazma | Hatalı CSV/API verisinin mevcut çalışan raporu bozmasını önler; esnaf rakamı görüp onaylar | İlk aktarımda ek 1 onay adımı (sonraki güncellemelerde otomatik yenileme açılabilir) | Müşteriler tamamen sıfır-dokunuşlu otomatik senkronizasyon istediğinde |
| **Veri Erişimi (v1)** | Dapper + ham SQL + DbUp migration'ları | EF Core ORM | Kesin `EXPLAIN ANALYZE` kontrolü, sıfır ORM sorgu sürprizi | Basit CRUD'larda biraz daha fazla SQL yazımı (Identity hariç) | — (analitik iş yükü için kalıcı tercih) |

## Ödeme ve Webhook Dayanıklılık Akışı

```mermaid
flowchart TD
    Req["İstemci: POST /api/billing/checkout-intents (Idempotency-Key)"] --> Lock["SET LOCAL lock_timeout = '3s'"]
    Lock --> Insert{"idempotency_keys INSERT ON CONFLICT"}
    Insert -->|Yeni anahtar| Create["PaymentStateMachine: Created -> Pending"]
    Insert -->|Mevcut anahtar| Hash{"request_hash aynı mı?"}
    Hash -->|Hayır| C409["409 Conflict (Payload Mismatch)"]
    Hash -->|Evet| Status{"Durum ne?"}
    Status -->|completed| Replay["200 OK + Idempotency-Replayed: true"]
    Status -->|in_progress < 2 dk| Busy["409 Conflict + Retry-After: 1"]
    Status -->|in_progress >= 2 dk| Recover["Yetim kaydı devral -> Tamamla"]
    Lock -->|55P03 Lock Timeout| Busy
```

## İlgili Belgeler

- [Performans Raporu (v1 ölçümleri ve reddedilen deneyler)](../performance/final-performance-report.md)
- [Mimari Karar Kayıtları (ADR 0001–0006)](adr/)
- [Üretim Dağıtımı (Docker + Caddy)](../operations/production-deployment.md)
