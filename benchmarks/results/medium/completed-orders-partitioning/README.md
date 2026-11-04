# Completed-Order Range Partitioning Experiment

Issue #45, M12 — SQL & Performance Finalization.
Branch: perf/completed-orders-partitioning.
Base: main 6ec81fa035075aeb1ff183ce01d0ba4ccf87b569.

## Goal

Mevcut medium veri üzerinde aylık RANGE partitioning'in sorgu planını ve maliyetini
sınırlı bir deneyle gözlemlemek. Mevcut analytics.orders tablosu dönüştürülmez.
Bu bir production migration veya daha büyük veri ölçeği için performans kanıtı değildir.

## Scope and Data

- Hedef yalnızca ecommerce_analytics_benchmark; SQL içinde tam DB adı kontrol edilir.
- Beklenen kaynak veri: 100000 orders, 300070 order_items, 80114 completed orders.
- İki deney kopyası yalnızca order_id ve completed_at kolonlarını içerir.
- Her iki kopyaya aynı 80114 completed kaydı, order_id sırasında yüklenir.
- orders_heap normal tablo; orders_monthly completed_at üzerinden RANGE partitioned.
- 2025 için 12 aylık partition ve diğer tarihleri karşılayan DEFAULT partition vardır.
- Ay sınırları Europe/Istanbul yerel gece yarısından timestamptz'e dönüştürülür.
- Her iki yapıda completed_at INCLUDE(order_id) B-tree indeksi bulunur.
- Her iki sorgu aynı, değiştirilmeyen analytics.order_items tablosuna bağlanır.

Partitioned tablo kendisi veri depolamaz. Boyut raporu 13 leaf'in tablo/indeks/toplam
boyutlarını toplayarak heap ile karşılaştırır; metadata/işletim maliyetlerini tam ölçmez.
Kurulum süresi kopyaları oluşturma/yükleme, indeksleme ve ANALYZE adımlarını içerir.
Doğrulama ve okuma ölçümleri bu kurulum süresine dahil değildir.

## Execution

Docker/PostgreSQL açık; API, Dashboard ve veri üreticisi durdurulmuş olmalı.
Proje kökünde:

```powershell
.\benchmarks\scripts\measure-completed-orders-partitioning.ps1
```

Betik aynı psql oturumunda benchmarks/sql/0026_completed_orders_partitioning_experiment.sql
dosyasını çalıştırır. REPEATABLE READ, kaynak verinin deney boyunca aynı snapshot'tan
okunmasını sağlar. Deney tabloları normal benchmark tablolarıdır; TEMP veri kopyaları
kullanılmaz. pg_temp içinde yalnızca bir zaman kaydı tablosu tutulur.

Önceden benchmark_partitioning_45 şeması varsa betik mevcut nesneleri silmek yerine
durur. Eşzamanlı aynı deney için transaction advisory lock kontrolü vardır.
Her statement için 30 saniye timeout, kilit beklemeleri için 5 saniye timeout uygulanır.
work_mem=4MB; enable_partition_pruning=on; iki PREPARE için force_custom_plan kullanılır.

## Validation

İki kopyanın 80114 satırı EXCEPT ALL ile iki yönde karşılaştırılır.
Her yapı için iki aralığın COUNT(DISTINCT order_id) ve geçmiş kalem gelirleri doğrulanır:

| Range | Istanbul dates, end exclusive | Orders | Revenue (TRY) |
| --- | --- | ---: | ---: |
| month | 2025-01-01 / 2025-02-01 | 6624 | 22675606.92 |
| year | 2025-01-01 / 2026-01-01 | 79995 | 271610927.93 |

Gelir SUM(quantity * unit_price - discount_amount) olarak hesaplanır.
Güncel ürün fiyatı kullanılmaz. Sadece completed kayıtlar kopyalandığı için
ek bir status filtresi kopya sorgularında gerekli değildir.

## Measurements

Her range/variant için bir warmup ve iki ölçüm alınır: toplam 12 EXPLAIN ANALYZE.
İkinci ölçüm turunda heap/partitioned sırası ters çevrilir. Warmup'lar ham planlarda
saklanır; measured-summary ortalamalarına dahil edilmez. Sonuç doğrulaması warmup
öncesinde dört ek aggregate sorgusu çalıştırır; bu deney cold-cache ölçümü değildir.

EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) gerçek okuma sorgusunu yürütür.
JSON'daki Planning Time, Execution Time ve üst düğümün shared/temp buffer sayaçları
kaydedilir. Alt düğüm sayaçları üst düğüme tekrar eklenmez.

Çalışmış scan düğümlerindeki Relation Name ve Actual Loops alanlarıyla leaf kontrolü:

- month/partitioned: yalnızca orders_monthly_202501.
- year/partitioned: orders_monthly_202501 … orders_monthly_202512.
- DEFAULT partition iki aralıkta da taranmamalı.
- heap varyantı orders_heap tablosunu taramalı.

Beklenmeyen isim, eksik/çoklu plan veya farklı partition sayısında başarı raporlanmaz.
Partition pruning plan ve ölçümle değerlendirilir; otomatik hızlanma varsayılmaz.

## Cleanup and Evidence

Ölçüm sonunda PREPARE tanımları deallocate edilir; transaction ROLLBACK olur.
Kopyalar, indeksler, partition'lar ve deney şeması bu rollback ile kaldırılır.
Son sorgu şemanın yokluğunu ve kaynak orders/order_items sayılarının korunmasını
kontrol eder. Kaynak tablolarına INSERT/UPDATE/DELETE veya ALTER uygulanmaz.

SQL hatasında ON_ERROR_STOP psql oturumunu kapatır; açık transaction geri alınır.
Zorla sonlandırılan/bağlantısı kesilen koşuda cleanup doğrulama çıktısı alınamayabilir.
Başarılı sayılmak için CLEANUP kaydı ve betiğin son PASS mesajı gerekir.

Her UTC dizini executed.sql, console.txt, context/validation/cleanup JSON'ları,
12 ayrı JSON plan, plan-metrics.json, measured-summary.json ve summary.json içerir.
Summary SQL/betik SHA-256, kaynak commit, çıkış kodu ve kontrol sonuçlarını saklar.
Ham konsol çıktısı korunur. Kaynak/çıktılar incelenip main'e alınmadan issue kapatılmaz.

## Limitations and Decision

İki yapı dar completed-order analitik kopyalarıdır; gerçek orders şemasının bütün
kolonlarını, PK/FK/unique constraint'lerini veya yazma trafiğini temsil etmez.
Partitioned PK/unique tasarımında partition key'in dahil edilmesi gerekir; mevcut
order_id tabanlı ilişkilerin production dönüşümü ayrı tasarım ve migration ister.

Kopyalar yenidir; VACUUM bu transaction içinde yapılmaz. Visibility map/index-only
scan davranışı yerleşik production tablolarından farklı olabilir. Kaynak items
tablosundaki indeksler ve cache iki varyantta ortaktır. Yalnızca iki ölçülmüş koşu
vardır; ortam dalgalanması, planlama ek yükü ve 100000 sipariş ölçeği yorumda belirtilir.
Toplam deney/DDL/WAL/yazma/retention işletim maliyetleri kapsamlı olarak ölçülmez.

Kazanç görülmezse bu da geçerli sonuçtur. Production partition migration kararı
bu küçük deneyden otomatik çıkarılmaz. İstatistikler resetlenmez; API veya HTTP
yük testi yapılmaz. Burada PostgreSQL/PowerShell çalıştırılmadı; aşağıdaki sonuçlar
kullanıcının paylaştığı yerel çalışma tablosuna dayanır.

Sources:
- https://www.postgresql.org/docs/18/ddl-partitioning.html
- https://www.postgresql.org/docs/18/sql-explain.html

## Observed Results — 2026-11-05

Kullanıcının paylaştığı yerel ölçüm özeti (milisaniye; warmup hariç):

| Scenario | Variant | Count | Mean | Min | Max |
| --- | --- | ---: | ---: | ---: | ---: |
| month | heap | 2 | 115.607 | 95.533 | 135.681 |
| month | partitioned | 2 | 110.087 | 94.269 | 125.905 |
| year | heap | 2 | 314.265 | 303.291 | 325.239 |
| year | partitioned | 2 | 313.006 | 294.324 | 331.688 |

Bu iki ölçümde partitioned ortalaması aylık aralıkta yaklaşık %4.8, yıllıkta %0.4
azalmıştır. Ancak iki varyantın min/max aralıkları örtüşür ve örneklem yalnızca
iki koşudur. Bu değerler kalıcı/tekrarlanabilir hızlanma veya istatistiksel anlamlılık
kanıtı değildir. Hızlanma oranı, setup/storage veya yazma maliyetlerini içermez.

Decision: Mevcut uygulama orders şeması için partition migration yapılmayacak.
Bu ölçekte belirgin ve kararlı okuma kazancı gösterilmedi. Deney partition pruning
kanıtını ve maliyet kayıtlarını belgeleyecek; daha büyük veri veya retention ihtiyacı
ortaya çıkarsa üretim tasarımı ayrı ölçüm ve PK/FK analizi gerektirir.

Tablo tek başına cleanup kanıtı olarak kullanılmaz. Commit hazırlık betiği gerçek
summary.json/cleanup.json/validation.json içindeki başarı, şema kaldırma, kaynak
sayımı, dört aralık kontrolü ve source hash alanlarını kontrol eder. Pruning'in ham
plan kanıtı ve storage/setup değerleri log dizininde tutulur; bu konsol tablosunda
paylaşılmayan sayılar burada tahmin edilmez.

## Commit Preparation

```powershell
.\benchmarks\scripts\prepare-completed-orders-partitioning-commit.ps1
```

Betik en yeni UTC çalışma dizinini seçer; başarısız bir koşuyu sessizce atlayıp eski
başarıyı seçmez. Belirli bir koşu için -Run <UTC> verilebilir. Deney/sorgu tekrar
çalıştırılmaz. SQL kaynağı, kaydedilen executed.sql ve çalıştırıcı hash'leri karşılaştırılır.
12 plan artefaktının varlığı, her varyanttaki bir warmup/iki ölçüm ve kayıtlı
ortalamaların tutarlılığı kontrol edilir. Yalnızca #45 kaynak/raporu ve seçili koşu
Git index'e alınır. ZIP'ler ve ilgisiz kayıtlar eklenmez; ham TXT çıktıları korunur.

Commit ve GitHub main doğrulaması tamamlanana kadar issue #45 açık tutulur.
