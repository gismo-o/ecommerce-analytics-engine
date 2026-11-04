# SQL and API Performance Findings

Issue #46 · M12 — SQL & Performance Finalization · Prepared: 2026-11-05.
Evidence snapshot: `eff018dcdb2fb08fbc309ad683992bbc34e355aa`.

Bu rapor mevcut Git kayıtlarını birleştirir. Hazırlık sırasında yeni sorgu, yük
testi veya .NET testi çalıştırılmadı. Ölçüm tarihleri 26/28 Ekim ve 4 Kasım UTC'dir;
partitioning raporlaması İstanbul saatinde 5 Kasım'a denk gelir.
Ham kayıtlar değiştirilmedi; [evidence manifest](evidence-manifest.json) kaynak
commit/blob kimliklerini ve normalize metin SHA-256 değerlerini listeler.

## Decisions

| Area | Evidence-based decision | Current implementation |
| --- | --- | --- |
| Date index | Dar tarih erişimi için faydalı; bütün aralıklar için hızlanma gösterilmedi | Migration 0003 completed_at INCLUDE(order_id) partial indeksini içerir |
| CTE planning | Yıllık kazanç karşılığında aylık yaklaşık 17 ms artış kabul edildi | Gelir sorgusunda NOT MATERIALIZED kullanılır |
| work_mem | Kalıcı 32MB artışını destekleyen tutarlı kazanç yok | Deney ayarı SET LOCAL ile sınırlı kaldı |
| Materialized revenue | Ön hesaplanmış okuma, freshness metadata'sı ile ayrı sözleşme olarak kullanılır | Migration 0004, summary endpoint ve ortak refresher/worker mevcut |
| Query statistics | Çağrı/süre/buffer farklarını görünür kılar | Compose preload; benchmark DB'de extension; DB/rol filtresiyle gözlem |
| Partitioning | Bu veri/örneklemde kararlı hız kazancı gösterilmedi | Uygulama orders şeması korunur; deney kopyaları rollback edildi |

Eski deney README'leri o tarihteki durumu anlatır: #35/#36'da indeks benchmark ile,
#38'de view manuel deney ile sınırlıydı. Sonraki 0003/0004 migration'ları ve #40–#42
çalışmaları aşağıda ayrıca belirtilir; tarihsel raporlar bugünkü durum diye okunmamalı.

## Dataset and Measurement Boundaries

Temel ortam kaydı PostgreSQL 18.6 / Debian x86_64, work_mem=4MB,
shared_buffers=128MiB, hash_mem_multiplier=2, parallel workers per gather=2.
Koşuya özel context dosyaları önceliklidir. HTTP araçları .NET 10.0.13 / Windows
x64 / Release ve aynı makinedeki API'yi kullanır. Makine/Docker ayrıntıları
[machine context](../../benchmarks/results/medium/machine-context.txt) ve
[database context](../../benchmarks/results/medium/database-context.txt) içindedir.

| Profile | Generator/seed | Customers | Categories | Products | Orders | Items | Completed, all dates |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| small | v1 / 42 | 1000 | 10 | 100 | 10000 | 30011 | 7995 |
| medium | v1 / 42 | 10000 | 20 | 1000 | 100000 | 300070 | 80114 |

Medium tüm completed geçmişi: 240421 kalem, 721041 adet, 272000636.41 TRY.
İstanbul [2025-01-01, 2026-01-01) filtresi: 79995 sipariş, 240043 kalem,
271610927.93 TRY. Referans geliştirme DB'sindeki 650 TRY / 5 sipariş ayrı veri setidir.

| Metric | Interpretation |
| --- | --- |
| EXPLAIN Execution Time | SQL yürütme gözlemi; bölümdeki sorgu ve ayarlara özgü |
| HTTP latency | Tam yanıt gövdesi alınıncaya kadar istemci süresi |
| HTTP throughput | Ölçüm evresinin duvar saati süresindeki başarılı istekler |
| REFRESH elapsed | Belirtilen REFRESH işleminin sunucu içi süresi |
| pg_stat_statements delta | Seçili DB/rol/sorgunun önce/sonra kümülatif sayaç farkı |

Başlangıç SQL'i 0002, API'nin takvim/sipariş bazında toplama sorgusuyla aynı değildir.
Farklı bölüm süreleri tek bir optimizasyon zinciri gibi çıkarılıp toplanamaz;
SQL ve HTTP sürelerinin farkı API ek yükü olarak hesaplanamaz.

## Baseline SQL

Kaynak: [small](../../benchmarks/results/small/README.md),
[medium](../../benchmarks/results/medium/README.md). Yıllık monthly gruplama;
iki kayıtlı ölçüm, medium warmup özete dahil değil.

| Profile | Run 1 ms | Run 2 ms | Mean ms |
| --- | ---: | ---: | ---: |
| small | 46.447 | 46.081 | 46.264 |
| medium | 555.098 | 538.971 | 547.035 |

Small: quicksort, 2062kB. Medium: external merge, 10288kB geçici disk;
ilk medium üst düğümünde shared hit=4302, temp read=1286/written=1290.
Profil büyürken başka boyutlar da değişir; bu tek başına sipariş sayısı etkisini
izole etmez ve daha büyük veri ölçeğine doğrusal tahmin sağlamaz.

## work_mem Experiment

Kaynak: [comparison](../../benchmarks/results/medium/work-mem-comparison.md).
Aynı veri/sorgu/indeks, sıra 4MB → 32MB → 32MB → 4MB; ikişer ölçüm.

| Setting | Recorded times ms | Mean ms | Sort |
| --- | --- | ---: | --- |
| 4MB | 520.922 / 455.063 | 487.993 | external merge, Disk 10288kB |
| 32MB | 540.359 / 511.912 | 526.136 | quicksort, Memory 19138kB |

Disk taşması kaldırılmış olsa da tutarlı toplam süre kazancı yoktur. Ayar transaction
sonunda geri döndü. Birden fazla sort/hash, paralel worker ve eşzamanlı sorgu toplam
belleği artırabileceğinden bu sonuç global work_mem artışını gerekçelendirmez.

## Date Index and CTE Planning

Kaynaklar: [date index](../../benchmarks/results/medium/revenue-date-index/README.md),
[buffer comparison](../../benchmarks/results/medium/revenue-date-index/buffer-comparison.md),
[CTE report](../../benchmarks/results/medium/revenue-cte-planning/README.md),
[CTE raw summary](../../benchmarks/results/medium/revenue-cte-planning/20261026T143202706Z/summary.json).
Her koşul/aralıkta bir warmup ve iki ölçüm; work_mem=4MB.

| Experiment | Range | Baseline mean ms | Candidate mean ms |
| --- | --- | ---: | ---: |
| Partial date index, same SQL | January | 189.453 | 61.145 |
| Partial date index, same SQL | Year | 697.410 | 793.316 |
| NOT MATERIALIZED, index held constant | January | 56.954 | 73.682 |
| NOT MATERIALIZED, index held constant | Year | 657.206 | 335.792 |

İndeks: completed_at INCLUDE(order_id) WHERE status='completed'; 2547712 byte.
Deney sonrası Index Only Scan/Heap Fetches=0 gözlendi; visibility map durumu bu
koşuya özgüdür. Dar aralıkta iyileşme görüldü; yıllık ortalama yükseldi. Özellikle
indeks öncesi Ocak ölçümleri değişkendir; iki örnek kalıcı oran kanıtı değildir.

CTE adayı indeksli koşullarda ölçüldü. Yıllık ortalama yaklaşık %48.9 azaldı,
aylık yaklaşık %29.4 / 17 ms arttı. Yıllık run-01 adayında Merge Join/GroupAggregate
ile üst düğüm shared hit 321885'ten 5722'ye indi; önceki temp taşması görülmedi.
Aylık shared hit azalması daha kısa toplam süre sağlamadı. Tüm dönem sonuçları korundu.
Güncel [migration 0003](../../database/migrations/0003_add_completed_orders_date_index.sql)
indeksi uygulama şemasına taşır; bu işlem eski #35 deneyinin sonrasındadır.

## HTTP Revenue Endpoint

Kaynaklar: [baseline method](../../benchmarks/results/medium/api-revenue/README.md)
ve yukarıdaki CTE raporundaki dört results.json bağlantısı.
GET /api/analytics/revenue; yıllık monthly parametreler. Her koşuda 5 warmup,
100 ölçüm isteği; dört koşunun tamamı 100/100 başarılı, hata/timeout=0.

| Recorded state | Concurrency | Mean ms | p95 ms | p99 ms | Successful requests/s |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline | 1 | 655.163 | 804.027 | 845.052 | 1.526 |
| Follow-up | 1 | 418.832 | 551.735 | 658.979 | 2.387 |
| Baseline | 4 | 991.334 | 1263.606 | 1301.349 | 4.012 |
| Follow-up | 4 | 624.203 | 882.360 | 991.431 | 6.369 |

Baseline API commit: e7a2ff3857fb93bb85d871194ed64467c4d1a4a4; follow-up:
fe6ad14b21f6148371217ba9b2931a90efdcfa75. Kod ve indeks durumu birlikte değişti;
HTTP farkı yalnızca CTE'ye atfedilemez. JSON doğrulaması tekil latency dışında,
throughput evresi içindedir. Percentile nearest-rank; 100 örnek p99 için sınırlı
çözünürlük sağlar. Tek koşu/eşzamanlılık, ortak makine ve sabit concurrency;
doygunluk/üretim kapasitesi veya yük geliş hızı ölçülmüş değildir.

## Materialized Revenue and Freshness

Kaynaklar: [experiment](../../benchmarks/results/medium/revenue-materialized-view/README.md),
[read summary](../../benchmarks/results/medium/revenue-materialized-view/20261028T133959400Z-read/summary.json),
[refresh summary](../../benchmarks/results/medium/revenue-materialized-view/20261028T132423930Z-refresh/summary.json).
İndeksli/NOT MATERIALIZED canlı temel; varyant/aralık başına iki ölçüm, warmup hariç.

| Range | Live mean ms | Materialized mean ms |
| --- | ---: | ---: |
| January | 92.175 | 0.357 |
| Year | 353.024 | 0.737 |

366 günlük satır üzerinden okuma, toplamayı REFRESH aşamasına taşır. Altı aralık/
sınır senaryosunda sonuçlar eşleşti. Normal REFRESH ilk dolum 486.352 ms, tekrar
552.535 ms; her faz tek gözlemdir, COMMIT/ANALYZE/istemci süresi kapsam dışıdır.
View ana verisi 32768, indeksler 16384, total relation size 65536 byte.

Güncel [migration 0004](../../database/migrations/0004_create_revenue_summary.sql),
[summary API](../api/revenue-summary.md) ve [operations guide](../operations/revenue-summary-refresh.md)
deney sonrası uygulama katmanını tanımlar: ayrı /revenue/summary endpoint'i,
snapshot version/timestamps/age/isStale; hazır değilse 503, eski snapshot için 200
ve isStale=true. Ortak refresher ilk normal, sonraki concurrent refresh'i metadata
ile atomik yayımlar. GET yenileme yapmaz; canlı endpoint ayrı sözleşmedir.

Worker varsayılan kapalı; interval=5 dakika, timeout=2 dakika, stale eşiği=15 dakika.
Bunlar SLA değildir; yaş refresh başlangıcından hesaplanır. #38 deneyindeki normal
REFRESH süresi concurrent worker'ın yük altında maliyeti olarak sunulamaz. Summary
HTTP yük ölçümü ve eşzamanlı okuyucu/refresh p95 ölçümü bu raporda bulunmaz.

## Query Statistics and Partitioning Closure

Kaynak: [pg_stat_statements deltas](../../benchmarks/results/medium/pg-stat-statements/20261104T204356464Z-observation/counter-deltas.json).
Preload aktif, benchmark extension 1.12, track=top, track_planning=off.
İlk çağrı dahil beşer SELECT; öncesi/sonrası DB+rol+sorgu sayaç farkları:

| Variant | Calls | Result rows | Mean execution ms | Shared hit/read | Temp read/write |
| --- | ---: | ---: | ---: | --- | --- |
| live | 5 | 60 | 388.191609 | 27189 / 1421 | 0 / 0 |
| materialized | 5 | 60 | 0.807741 | 33 / 2 | 0 / 0 |

Sayaç resetlenmedi. Bu ayrı sabit-literal sorgu gözlemidir; önceki EXPLAIN veya HTTP
ortalamalarıyla birleştirilmez. Mean, total execution farkı / calls farkıdır.
Buffer erişimleri benzersiz sayfa sayısı değildir; shared read fiziksel disk kanıtı
değildir. Planning/I/O timing kapalı alanlardan süre sonucu çıkarılmaz.

Partition kaynağı: [reviewed run](../../benchmarks/results/medium/completed-orders-partitioning/20261104T210148066Z/summary.json)
ve [method/decision](../../benchmarks/results/medium/completed-orders-partitioning/README.md).
80114 completed-order ID/timestamp kopyası; eş indeksler; ortak kaynak items.
Her case bir warmup/iki ölçüm, force_custom_plan, 4MB work_mem:

| Range | Heap mean ms | Partitioned mean ms | Recorded min/max ranges ms |
| --- | ---: | ---: | --- |
| January | 115.607 | 110.087 | heap 95.533–135.681; partitioned 94.269–125.905 |
| Year | 314.265 | 313.006 | heap 303.291–325.239; partitioned 294.324–331.688 |

Ocak yalnızca bir, yıl 12 aylık leaf taradı; DEFAULT taranmadı. Buna rağmen
ortalamadaki yaklaşık %4.8 / %0.4 fark, örtüşen aralıklar ve iki örnekle kararlı
kazanç göstermez. İki kopyanın toplam setup'ı 947.393 ms; heap toplam boyutu
6127616 byte, 13 leaf toplamı 6676480 byte. Bu setup iki yapıyı birlikte içerir;
tekil migration veya yazma maliyeti karşılaştırması değildir.

Dar kopyalar PK/FK/unique/yazma/retention davranışını temsil etmez; VACUUM yapılmadı.
Pruning kanıtlandı, application orders partition migration kararı verilmedi.
Deney şeması rollback ile kaldırıldı; 100000 orders / 300070 items korundu.

## Scope of the Conclusion

Bu sonuçlar sentetik small/medium ve kayıtlı yerel koşullarla sınırlıdır.
Milyarlarca kayıt, production kapasitesi, bütün sorguların hızlanması veya
istatistiksel anlamlılık iddiası yoktur. Çoğu SQL case yalnızca iki ölçümdür;
sub-ms süreler gürültüye açıktır. Eşzamanlı yazma ve kaynak kullanım telemetrisi
çoğu deneyde ölçülmedi. Ham loglar, kaynak commit ve per-run ayarlar yorumun parçasıdır.

Kategori başına Top-N (#43) işlevsel SQL kapsamını tamamlar; performans kazancı diye
sunulmaz. #44 gözlemlenebilirlik ve #45 pruning deneyi kapanmıştır. Bu rapor #46 ile
main'e alındığında M12 iş kapsamı tamamlanır. Sonraki adımlar
[v1 completion plan](../roadmap/v1-completion-plan.md) içindeki health, CI, docs/demo ve yayındır.
