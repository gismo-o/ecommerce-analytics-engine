# Gelir Tarih Filtreleri — Partial İndeks Deneyi

- Issue: #35
- Milestone: M10 — SQL Query & Index Optimization
- Tarih: 2026-10-26

## Amaç ve Ortam

Gerçek RevenueRepository sorgusunun dar ve geniş tarih aralıklarında
bir partial covering indeksten nasıl etkilendiği incelendi.

- Veritabanı: ecommerce_analytics_benchmark
- Veri: medium, generator v1, seed 42
- Hacim: 100.000 sipariş ve 300.070 sipariş kalemi
- PostgreSQL: 18.6
- work_mem: her ölçüm transaction'ında 4 MiB
- Gruplama: monthly; saat dilimi: Europe/Istanbul
- Tarih sınırları: başlangıç dahil, bitiş hariç
- Dar aralık: 2025-01-01–2025-02-01
- Geniş aralık: 2025-01-01–2026-01-01

PostgreSQL ve makine bilgileri [database-context.txt](../database-context.txt)
ve [machine-context.txt](../machine-context.txt) dosyalarında kayıtlıdır.

## Sorgu ve Ölçüm Yöntemi

[0009_revenue_api_date_baseline.sql](../../../sql/0009_revenue_api_date_baseline.sql)
dosyası API'nin takvim serisini, sipariş bazında gelir toplamasını ve sıfır
satışlı dönem davranışını korur. SQL tek bir PREPARE tanımıyla kullanılır;
tarih, gruplama, adım ve saat dilimi değerleri EXECUTE ile sağlanır.

Her çağrı yeni bir psql bağlantısında ve salt okunur transaction içinde
çalıştırıldı. work_mem ve plan_cache_mode çıktıları ham dosyalara kaydedildi.
Her koşulda iki tarih aralığı için bir ısınma ve iki ölçüm yapıldı.
İndeks öncesi ve sonrası aynı sorgu dosyası ve parametreler kullanıldı.

EXPLAIN (ANALYZE, BUFFERS) ile çalıştırılan sorgunun Execution Time değeri
ölçüldü. Aynı hazırlanmış sorgu, sonuç satırlarını kaydetmek için ayrıca
çalıştırıldı; bu ikinci çalıştırmanın süresi tabloya dahil edilmedi.
Isınma çalıştırmaları da ortalamalardan çıkarıldı.

## Deneysel İndeks

```sql
CREATE INDEX ix_orders_completed_at_completed
    ON analytics.orders (completed_at)
    INCLUDE (order_id)
    WHERE status = 'completed';
```

- Ölçülen pg_relation_size: 2.547.712 byte = 2.488 KiB ≈ 2,43 MiB
- Tanım ve boyut: [index-created.txt](index-created.txt)
- Önceki envanter: [indexes-before.txt](indexes-before.txt)
- Sonraki envanter: [indexes-after.txt](indexes-after.txt)

order_items üzerindeki mevcut uq_order_items_order_line(order_id,
line_number) indeksi iki koşulda da join için kullanıldı.

## SQL Süreleri

| Aralık | Önce 01 | Önce 02 | Sonra 01 | Sonra 02 |
| --- | ---: | ---: | ---: | ---: |
| Ocak 2025 | 255.227 ms | 123.678 ms | 61.687 ms | 60.602 ms |
| Yıllık | 662.644 ms | 732.176 ms | 716.108 ms | 870.524 ms |

| Aralık | Önce ortalama | Sonra ortalama | Gözlenen değişim |
| --- | ---: | ---: | --- |
| Ocak 2025 | 189.453 ms | 61.145 ms | Süre yaklaşık %67,7 azaldı |
| Yıllık | 697.410 ms | 793.316 ms | Süre yaklaşık %13,8 arttı |

Bu yüzdeler yalnızca kayıtlı iki ölçümün ortalamalarını karşılaştırır.
Özellikle indeks öncesi Ocak ölçümleri değişkendir. Sonuçlar kalıcı bir
hızlanma veya yavaşlama oranının istatistiksel kanıtı değildir.

## Plan Bulguları

- İndeks öncesi orders tablosunda sequential scan kullanıldı. Status
  filtresinden 80.114 sipariş çıktı; tarih aralığı daha sonra daraltıldı.
- İndeks sonrası her iki aralıkta da ix_orders_completed_at_completed
  üzerinde Index Only Scan görüldü. Tarih sınırları Index Cond'a girdi.
- Ocak indeks taraması 6.624, yıllık tarama 79.995 sipariş döndürdü.
- Sonraki planlarda bu tarama için Heap Fetches: 0 görüldü. Bu bulgu
  ölçülen veri ve visibility map durumuna aittir.
- Yıllık toplama aşaması iki koşulda da 5 batch kullandı ve geçici diske
  taştı. Disk Usage önce 11.344 kB, sonra 11.336 kB olarak kaydedildi.
- Buffer değerleri [buffer-comparison.md](buffer-comparison.md) içinde
  run-01 dosyalarının üst plan düğümünden karşılaştırılır. Alt düğümlerin
  buffer sayaçları ayrıca toplanmaz.

## Sonuç Doğruluğu

İndeks öncesi ve sonrası run-01 sonuç satırları karşılaştırıldı:

- Ocak: 1 dönem, 6.624 sipariş, 22.675.606,92 TRY.
- Yıllık: 12 dönemin her birindeki gelir ve sipariş sayısı aynı kaldı.
- Yıllık toplam: 79.995 sipariş, 271.610.927,93 TRY.

## Karar

Bu görev kapsamında indeks uygulama şemasına taşınmadı; benchmark
deneyi olarak saklandı. Yeni uygulama migration'ı eklenmedi.

Dar aralıkta daha verimli tarih erişimi ve daha kısa süreler gözlendi.
Yıllık sorguda genel bir kazanç gösterilemedi; bu koşulda gözlenen
ortalama daha yüksekti. İndeks kullanılması tek başına tüm rapor
aralıklarında daha iyi uçtan uca performans anlamına gelmez.

Yıllık sorgunun join ve toplama planı ayrı bir sorgu optimizasyonu
çalışmasında incelenecek. İndeksin uygulama şemasına alınması,
bu birleşik değerlendirmede yeniden ele alınabilir.

## Maliyetler ve Sınırlar

- Depolama maliyeti ölçüldü. Write throughput veya WAL artışı ölçülmedi.
- Yeni completed kayıtlar ve ilgili sütunların güncellenmesi indeks
  bakımına yol açabilir. Pending/cancelled kayıtların status değişimleri
  indeks üyeliğini değiştirebilir. Sayısal yazma maliyeti iddiası yoktur.
- Veri sentetiktir; her aralıkta iki ölçüm vardır.
- İndeks sonrasındaki yıllık ortalama artışının tek nedeni bu deneyden
  belirlenemez. Kaynak kullanım telemetrisi toplanmadı.
- Bunlar SQL süreleridir. HTTP performansı bu görevde yeniden ölçülmedi;
  API genelinde bir hızlanma iddiası yapılmaz.

## Yeniden Çalıştırma ve Geri Alma

- [0008](../../../sql/0008_revenue_index_inventory.sql): indeks envanteri.
- [0009](../../../sql/0009_revenue_api_date_baseline.sql): ortak sorgu.
  psql parametreleri: -v start_date=2025-01-01 ve
  -v end_date=2025-02-01 veya -v end_date=2026-01-01.
- [0010](../../../sql/0010_create_revenue_date_index.sql): indeks oluşturma.
- [0011](../../../sql/0011_drop_revenue_date_index.sql): yalnızca deney
  indeksini kaldırma. Şema değişiklikleri benchmark veritabanı adıyla korunur.
- [Ölçüm scripti](../../../scripts/measure-revenue-date-index-after.ps1):
  indeksi oluşturur, envanteri ve sonraki ölçümleri kaydeder.
- [Buffer özeti](../../../scripts/summarize-revenue-index-buffers.ps1):
  mevcut sonuç dosyalarını okuyarak buffer karşılaştırmasını üretir.

Tam ham planlar before-month-*, before-year-*, after-month-* ve
after-year-* dosyalarındadır. Ölçüm scripti mevcut sonraki sonuçların
üzerine yazmayı reddeder; tekrarlar ayrı saklanmalıdır.

Bu rapor hazırlanırken deney indeksi benchmark veritabanında kurulu
bırakıldı. Sonraki SQL karşılaştırmaları bu indeksli durumu açıkça
başlangıç koşulu olarak belirtmelidir.
