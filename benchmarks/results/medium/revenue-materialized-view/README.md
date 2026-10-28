# Günlük Gelir Materialized View Deneyi

Tarih: 28 Ekim 2026

Milestone: M10 — SQL Query & Index Optimization

Issue: #38; ön koşullar: #36, #37

## Amaç ve Karar

Günlük gelir ve sipariş özetini PostgreSQL'de saklayarak aylık/yıllık
rapor okumalarının maliyetini azaltmayı değerlendirmek.

Deneyde dönem sonuçları korundu ve özet üzerinden SQL okumasında belirgin
kazanç görüldü. Teknik, önceden hesaplanmış raporlar için uygun aday olarak
kabul edildi. Görünüm şimdilik benchmark veritabanında tutulur.

Mevcut gelir API'si canlı sorgusunu kullanmaya devam eder. API'ye geçiş;
yenileme sıklığı, son başarılı yenileme zamanı, kabul edilen veri gecikmesi
ve yenileme hatasında davranış tanımlandıktan sonra ayrı görevde ele alınır.
Bu deney uygulama migration'ı, zamanlayıcı veya HTTP değişikliği içermez.

## Sabit Koşullar ve Yöntem

- Veritabanı: `ecommerce_analytics_benchmark`; medium v1, seed 42.
- Veri hacmi: 100.000 sipariş, 300.070 kalem.
- Görünüm: `analytics.mv_daily_revenue`; bir satır İstanbul yerel günü.
- Yalnızca completed siparişler; gelir = quantity * unit_price - discount_amount.
- Çok kalemli sipariş, sipariş sayısına bir kez eklenir.
- `ix_orders_completed_at_completed` her iki okumada da kuruludur.
- Her iki sorguda `work_mem=4MB`; API'nin güncel NOT MATERIALIZED sorgusu canlı temeldir.
- Her SQL çağrısı yeni psql bağlantısında çalışır.
- Bir aylık ve bir yıllık aralıkta varyant başına bir ısınma ve iki ölçüm alınır.
- İkinci ölçümde varyant sırası terslenir; ısınma ve sınır doğrulamaları özete alınmaz.
- Ölçülen değer EXPLAIN ANALYZE içindeki Execution Time'dır.
- Aynı PREPARE tanımının ayrı EXECUTE çağrısı sonuç satırlarını kaydeder; bu çağrı ölçüme dahil değildir.
- Okuma karşılaştırması sırasında REFRESH çalıştırılmaz.

PostgreSQL sürümü, ayarlar, view tanımı ve indeksler okuma çalıştırmasının
`database-context.txt` dosyasındadır. Ortak yerel makine bağlamı
`../machine-context.txt` ve `../README.md` belgelerinde tutulur.

## SQL Okuma Sonuçları

Süreler ms; ortalamalar çalıştırıcının üç ondalık basamaklı özetidir.

| Aralık | Varyant | Ölçüm 1 | Ölçüm 2 | Ortalama |
| --- | --- | ---: | ---: | ---: |
| 2025-01-01–2025-02-01 | Canlı | 88,229 | 96,121 | 92,175 |
| 2025-01-01–2025-02-01 | Materialized view | 0,338 | 0,375 | 0,357 |
| 2025-01-01–2026-01-01 | Canlı | 392,174 | 313,875 | 353,024 |
| 2025-01-01–2026-01-01 | Materialized view | 0,890 | 0,584 | 0,737 |

Canlı sorgu sipariş/kalem verisini istek sırasında toplar. Görünüm sorgusu
önceden oluşturulmuş 366 günlük satırdan ilgili tarihleri okur ve dönemlere
toplar. Bu nedenle okuma işinin önemli bölümü REFRESH aşamasına taşınır.
Sonuçlar uçtan uca HTTP gecikmesi veya API kapasitesi ölçümü değildir.

## Doldurma, Yenileme ve Depolama

| İşlem | Gözlem sayısı | Sunucu içi süre (ms) |
| --- | ---: | ---: |
| İlk doldurma | 1 | 486,352 |
| İkinci REFRESH | 1 | 552,535 |

Bu süreler REFRESH komutunu kapsar; COMMIT, ANALYZE, istemci ve doğrulama
sürelerini içermez. İkinci yenilemenin ilkinden yavaş olması tek başına bir
eğilim göstermez; her işlemden yalnızca bir gözlem alınmıştır.

| Boyut | Bayt | KiB |
| --- | ---: | ---: |
| Görünüm ana verisi | 32.768 | 32 |
| İndeksler | 16.384 | 16 |
| Toplam ilişki boyutu | 65.536 | 64 |

Toplam ilişki boyutu ayrı PostgreSQL sayacıdır; yalnızca ilk iki satırın
toplamı olarak hesaplanmamıştır.

## Doğruluk ve Tarih Sınırları

366 günlük satırın tamamı kaynak tablolar üzerinden bağımsız
SUM / COUNT(DISTINCT order_id) hesabıyla iki yönde karşılaştırıldı.
Okuma deneyi öncesinde ve sonrasında bu karşılaştırma tekrar başarılı oldu.

| Senaryo | Başlangıç dahil / bitiş hariç | Gruplama | Sonuç |
| --- | --- | --- | --- |
| Aylık | 2025-01-01 / 2025-02-01 | month | 1 dönem; 6.624 sipariş, 22.675.606,92 TRY |
| Yıllık | 2025-01-01 / 2026-01-01 | month | 12 dönem; 79.995 sipariş, 271.610.927,93 TRY |
| Günlük ay sınırı | 2025-01-30 / 2025-02-03 | day | 4 dönem; iki sorgu eşit |
| Kısmi ay | 2025-01-15 / 2025-02-10 | month | 2 dönem; iki sorgu eşit |
| Satışsız günler | 2024-12-29 / 2025-01-03 | day | 5 dönem; ilk üç gün sıfır |
| Boş aralık | 2024-11-01 / 2024-11-05 | day | 4 dönem; tamamı sıfır |

Tüm geçmişte 80.114 sipariş ve 272.000.636,41 TRY bulunur. View'daki günler
2025-01-01 ile 2026-01-01 arasındadır; son gün de saklanan satırlara dahildir.
2025 yıllık istek, 2026-01-01 gününü hariç tuttuğu için tüm geçmiş toplamından
farklıdır. Günlük tutarlar gruplamadan önce istek tarihleriyle filtrelenir;
kısmi ay isteği, ayın tamamının gelirini döndürmez.

## Veri Güncelliği ve Sınırlar

Materialized view kaynak değişikliklerini otomatik yansıtmaz; son REFRESH'in
ürettiği özeti taşır. Yeni satışlar ve geçmiş sipariş düzeltmeleri sonraki
başarılı yenilemeye kadar görünümde yer almayabilir. Bu davranış, canlı
hesaplama yapan API sözleşmesiyle aynı değildir.

Deney manuel, normal REFRESH kullandı. Concurrent yenileme ve okuyucularla
eşzamanlı yenileme davranışı ölçülmedi. Kaynakta değişiklik yapılarak ayrı
bir stale-read deneyi gerçekleştirilmedi. Yenileme sıklığı veya bir güncellik
SLA'sı uygulanmış kabul edilmez.

Okuma örnekleri yerel, ısınmış sentetik medium veri üzerinde ikişer ölçümdür.
Alt milisaniye sonuçları ölçüm gürültüsüne açıktır. Üretim kapasitesi, yük
altındaki HTTP gecikmesi, yazma performansı ve milyarlarca kayıtta ölçek
desteği bu deneyle doğrulanmış değildir.

## Tekrarlama ve Kaynak Dosyaları

Çalışma branch'i: `perf/revenue-materialized-view`. SQL hash'leri ve Git
referans commit'i her çalıştırmanın summary/log belgelerinde saklanır.

```powershell
# İlk kurulumda bir kez; görünüm mevcutsa yeniden çalıştırılmaz.
.\benchmarks\scripts\create-revenue-materialized-view.ps1

# REFRESH çalıştırmaları ve tüm günlerin kaynak karşılaştırması.
.\benchmarks\scripts\refresh-revenue-materialized-view.ps1

# Kaynak/görünüm okuma karşılaştırması ve sınır senaryoları.
.\benchmarks\scripts\measure-revenue-materialized-view.ps1
```

| Dosya | Amaç |
| --- | --- |
| 0014_create_daily_revenue_materialized_view.sql | Benchmark guard, view ve unique gün indeksi |
| 0015_refresh_daily_revenue_materialized_view.sql | İlk/tekrar doldurma ve REFRESH süresi |
| 0016_validate_daily_revenue_materialized_view.sql | Tüm günlerin canlı kaynakla karşılaştırılması |
| 0017_revenue_live_read.sql | Güncel canlı sorgu; grouping parametreli |
| 0018_revenue_materialized_view_read.sql | Takvim serisini koruyan özet okuması |
| 0019_revenue_materialized_view_context.sql | Sürüm, ayarlar, indeksler ve boyutlar |
| 0020_drop_daily_revenue_materialized_view.sql | İsteğe bağlı, yalnızca benchmark geri alma |

Bu klasördeki kanıtlar:

- `20261028T131831364Z-setup.txt`: başarılı WITH NO DATA kurulumu.
- `20261028T132423930Z-refresh/`: iki REFRESH, günlük doğrulama ve summary.json.
- `20261028T133959400Z-read/`: bağlam, kaynak kontrolleri, 20 ham sorgu çıktısı ve summary.json.

Geri alma SQL'i yalnızca deney görünümünü hedefler; kaynak tabloları hedeflemez.
Deney sonunda görünüm benchmark'ta bırakılmıştır. Kurulumun ilk Docker
bağlantı hatası başarılı ölçüm olarak değerlendirilmez.

PostgreSQL belgeleri:
[CREATE MATERIALIZED VIEW](https://www.postgresql.org/docs/18/sql-creatematerializedview.html),
[REFRESH MATERIALIZED VIEW](https://www.postgresql.org/docs/18/sql-refreshmaterializedview.html).
