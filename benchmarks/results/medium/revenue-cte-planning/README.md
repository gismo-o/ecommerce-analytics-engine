# Gelir Sorgusu — CTE Planlama ve HTTP Ölçümü

- Issue: #36
- Milestone: M10 — SQL Query & Index Optimization
- Tarih: 2026-10-26
- Uygulanan API kaynak commit'i: fe6ad14b21f6148371217ba9b2931a90efdcfa75

## Değişiklik

RevenueRepository.RevenueSql içindeki tek kaynak değişikliği:

```sql
WITH parameters AS NOT MATERIALIZED (
```

Tarih parametrelerini tanımlayan, recursive veya volatile işlem içermeyen
CTE'nin ana sorguyla birlikte optimize edilmesine izin verildi.
Gelir formülü, tarih sınırları, takvim serisi, sipariş bazında toplama
ve sıfır satışlı dönem davranışı değiştirilmedi.

## Sabit Koşullu SQL Karşılaştırması

- Veritabanı: ecommerce_analytics_benchmark
- Veri: medium v1, seed 42; 100.000 sipariş, 300.070 kalem
- Her iki sürümde de #35'in ix_orders_completed_at_completed indeksi kurulu
- work_mem: 4 MiB; plan_cache_mode: auto
- Gruplama: monthly; saat dilimi: Europe/Istanbul
- Dar aralık: 2025-01-01 dahil, 2025-02-01 hariç
- Geniş aralık: 2025-01-01 dahil, 2026-01-01 hariç

Her sürüm/aralık çifti için bir ısınma ve iki ölçüm yapıldı.
İkinci ölçüm turunda sürümlerin çalışma sırası ters çevrildi.
Her çağrı yeni psql bağlantısında çalıştı. EXPLAIN (ANALYZE, BUFFERS)
ile ölçülen sorgu ayrıca sonuç satırlarını kaydetmek için çalıştırıldı;
ikinci çalıştırmanın süresi istatistiğe dahil edilmedi.

Ölçüm scripti, aday SQL'in mevcut SQL'den yalnızca NOT MATERIALIZED
ifadesiyle farklı olduğunu kontrol etti. Dönem sırası, bilinen toplamlar
ve sürümler arasındaki dönem satırları her çağrıda doğrulandı.
12 çağrının tamamında doğrulama başarılı oldu.

### SQL Süreleri

| Aralık | Sürüm | Ölçüm 01 | Ölçüm 02 | Ortalama |
| --- | --- | ---: | ---: | ---: |
| Bir ay | Mevcut | 57.613 ms | 56.296 ms | 56.954 ms |
| Bir ay | Aday | 72.479 ms | 74.885 ms | 73.682 ms |
| Bir yıl | Mevcut | 663.687 ms | 650.725 ms | 657.206 ms |
| Bir yıl | Aday | 317.708 ms | 353.876 ms | 335.792 ms |

Ortalamalar ölçüm aracının summary.json çıktısıdır; ısınma hariçtir.
Yıllık süre bu örneklerde yaklaşık %48,9 azaldı. Bir aylık süre yaklaşık
%29,4, mutlak olarak yaklaşık 17 ms arttı. Bu oranlar iki örneğin
ortalamasıdır; bütün aralıklar ve veri dağılımları için garanti değildir.

### Plan Bulguları — run-01

| Aralık | Sürüm | Üst düğüm shared hit | Geçici I/O |
| --- | --- | ---: | --- |
| Bir ay | Mevcut | 26.663 | Görülmedi |
| Bir ay | Aday | 3.112 | Görülmedi |
| Bir yıl | Mevcut | 321.885 | temp read=1165, written=2276 |
| Bir yıl | Aday | 5.722 | Görülmedi |

Sayaçlar erişim sayılarıdır; benzersiz sayfa sayıları değildir.
Alt düğüm sayaçları üst düğüme yeniden eklenmedi.

- Mevcut yıllık planda orders tarih taraması için 8.880 satır tahmin
  edilirken 79.995 satır işlendi.
- Aday yıllık orders taraması tahmini 63.836 satıra yaklaştı;
  gerçek sayı yine 79.995 idi. Tahmin tamamen hatasız hale gelmedi.
- Adayın takvim serisi tahmini yıllıkta 12, bir aylık aralıkta 1 oldu.
  Mevcut sürümün tahmini her iki aralıkta da 1.000 idi.
- Yıllık aday, pk_orders ve uq_order_items_order_line üzerinden
  Merge Join ve sipariş bazında GroupAggregate kullandı.
  Büyük sipariş toplama aşamasındaki 5 batch/disk taşması görülmedi.
- Aylık aday, Hash Join ile order_items tablosunun 300.070 satırını
  taradı. Mevcut aylık plan sipariş başına indeks erişimi kullanıyordu.
  Daha az buffer erişimi bu örnekte daha kısa toplam süre sağlamadı.

### Sonuç Doğruluğu

- Bir ay: 1 dönem, 6.624 sipariş, 22.675.606,92 TRY.
- Bir yıl: 12 dönem, 79.995 sipariş, 271.610.927,93 TRY.
- Tüm çağrılarda dönem satırları mevcut sürümle eşleşti.

SQL ham planları, veri tabanı bağlamı, kaynak SQL hash'leri, referans
satırları ve özet [20261026T143202706Z](20261026T143202706Z/) altındadır.
SQL karşılaştırmasının Git HEAD kaydı 25ef8cd0d074041fb01c9f7e1a17044aafd4575e'dir;
aday SQL daha sonra fe6ad14 commit'inde API koduna uygulanmıştır.

## Uygulama Doğrulaması

RevenueRepositoryTests ve RevenueEndpointTests mevcut sınıfları
Release yapılandırmasında başarıyla çalıştırıldı:

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests -c Release --filter "FullyQualifiedName~RevenueRepositoryTests|FullyQualifiedName~RevenueEndpointTests" --logger "console;verbosity=minimal"
```

Test bağlantısı ecommerce_analytics_tests veritabanını kullandı.
Bu gruplar günlük/aylık sonuçları, sıfır satışlı dönemleri, İstanbul
saat sınırlarını, kısmi ayları ve HTTP yanıt davranışlarını kapsar.

## Güncel HTTP Ölçümü

- API ve istemci: .NET 10, Release; API ortamı Benchmark
- Adres: http://localhost:5256
- Endpoint: /api/analytics/revenue
- Parametreler: startDate=2025-01-01, endDate=2026-01-01, interval=monthly
- Kaynak commit: fe6ad14b21f6148371217ba9b2931a90efdcfa75
- Benchmark veritabanında partial indeks kurulu
- Her senaryoda 5 ısınma, 100 ölçüm isteği
- İki senaryonun tamamında 100/100 başarı; hata ve timeout yok

İstek süresi tam yanıt gövdesine kadar ölçülür. JSON doğrulaması
tekil gecikmeye dahil edilmez. Throughput tüm ölçüm evresinin duvar
saati süresinden hesaplanır. Percentile yöntemi nearest-rank'tir.

| Metrik | Eşzamanlılık 1 | Eşzamanlılık 4 |
| --- | ---: | ---: |
| Ölçüm süresi | 41.893 s | 15.701 s |
| Ortalama | 418.832 ms | 624.203 ms |
| p50 | 405.244 ms | 588.380 ms |
| p95 | 551.735 ms | 882.360 ms |
| p99 | 658.979 ms | 991.431 ms |
| Başarılı istek/saniye | 2.387 | 6.369 |

### Önceki HTTP Kaydıyla Bağlam Karşılaştırması

| Eşzamanlılık | #34 ortalama | Güncel ortalama | #34 başarılı istek/s | Güncel başarılı istek/s |
| --- | ---: | ---: | ---: | ---: |
| 1 | 655.163 ms | 418.832 ms | 1.526 | 2.387 |
| 4 | 991.334 ms | 624.203 ms | 4.012 | 6.369 |

Gözlenen ortalama süreler yaklaşık %36,1 ve %37,0 azaldı;
throughput yaklaşık %56,4 ve %58,8 arttı.

Bu HTTP karşılaştırmasında uygulama kodu ve indeks durumu birlikte
farklıdır: #34 kaydı e7a2ff3857fb93bb85d871194ed64467c4d1a4a4
sürümünde partial indeks olmadan alınmıştı. Güncel kayıt yeni kod ve
kurulu benchmark indeksiyle alındı. HTTP farkı yalnızca CTE değişikliğine
atfedilmez. Aynı indeksli iki SQL sürümünü karşılaştıran üstteki deney,
CTE etkisini değerlendirmek için kullanılır.

### HTTP Ham Kayıtları

- Güncel c1: [results.json](../api-revenue/c1-20261026T145130304Z/results.json)
- Güncel c4: [results.json](../api-revenue/c4-20261026T145220266Z/results.json)
- #34 c1: [results.json](../api-revenue/c1-20261026T125726914Z/results.json)
- #34 c4: [results.json](../api-revenue/c4-20261026T125840172Z/results.json)

## Karar ve Ödünleşim

NOT MATERIALIZED değişikliği gelir sorgusunda kabul edildi.
Yıllık SQL süresindeki yaklaşık yarıya düşüşe karşı bir aylık
aralıkta gözlenen yaklaşık 17 ms artış açık bir ödünleşimdir.
Güncel yıllık HTTP sonuçları da kaydedilmiştir; bütün tarih
aralıklarında veya günlük gruplamada performans artışı iddia edilmez.

Her aralık için ayrı SQL yolu veya ölçülmemiş bir gün sayısı eşiği
eklenmedi. Değişiklik mevcut parametre CTE'sine uygulanır.
Bu karar gözlenen yerel profille sınırlıdır; farklı veri dağılımları
ve sorgu aralıkları farklı planlar üretebilir.

#35'in partial indeksi halen yalnızca benchmark veritabanındadır.
Bu görevde indeks için uygulama migration'ı eklenmedi.

## Sınırlamalar ve Tekrar Çalıştırma

- SQL'de her sürüm/aralık için iki ölçüm, HTTP'de her eşzamanlılık
  için tek koşu vardır. 100 örnek p99 için sınırlı çözünürlüktür.
- İstemci ve API aynı makinenin kaynaklarını paylaşır.
  Anlık CPU/bellek telemetrisi veya doygunluk ölçümü yapılmadı.
- İndeks ve uygulama değişikliği ayrıştırılmadan HTTP kazanımı
  tek bir optimizasyonun etkisi olarak sunulmaz.
- SQL Execution Time ve HTTP gecikmesi ayrı metriklerdir.
- Kaynaklar: benchmarks/sql/0009_revenue_api_date_baseline.sql,
  0012_revenue_parameters_not_materialized.sql,
  0013_revenue_cte_context.sql ve
  benchmarks/scripts/measure-revenue-cte-planning.ps1.
- SQL karşılaştırması, bu son scriptin proje kökünden çalıştırılmasıyla
  yeni zaman damgalı klasörde yeniden üretilebilir; #35 indeksi gerekir.
- HTTP için tools/ECommerceAnalytics.ApiBenchmark/README.md komutları
  kullanılır; BENCHMARK_SOURCE_COMMIT çalışan API sürümünü göstermelidir.
- Ortam bilgileri [machine-context.txt](../machine-context.txt)
  ve SQL koşusunun database-context.txt dosyasında kayıtlıdır.

Teknik kaynak: [PostgreSQL 18 — CTE Materialization](https://www.postgresql.org/docs/18/queries-with.html#QUERIES-WITH-CTE-MATERIALIZATION).
