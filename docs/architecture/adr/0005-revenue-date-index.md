# ADR 0005: Tamamlanmış Siparişler İçin Tarih İndeksi

Tarih: 26 Ekim 2026
Durum: Kabul edildi
Milestone: M10 — SQL Query & Index Optimization
İlgili görevler: #35, #36, #37

## Bağlam

Gelir sorgusu, tamamlanmış siparişleri İstanbul yerel tarih sınırlarından
üretilen zaman aralığıyla filtreler. Siparişin kimliği, kalemlerle birleştirme
için gereklidir. Bu erişimi destekleyen indeks #35 kapsamında önce yalnızca
benchmark veritabanında denendi.

100.000 siparişli medium veride, eski sorgunun bir aylık ölçümleri indeks
öncesinde 255,227 ve 123,678 ms; sonrasında 61,687 ve 60,602 ms oldu.
İndeks yaklaşık 2,43 MiB yer kapladı. Aynı deneyde yıllık sorgu hızlanmadı.
Bu sonuç, indeksin her aralıkta yarar sağlayacağı anlamına gelmez.

#36 kapsamındaki ayrı CTE deneyinde indeks her iki varyantta da mevcuttu.
`NOT MATERIALIZED` değişikliği yıllık ortalamayı 657,206 ms'den 335,792 ms'ye
indirdi; aylık ortalama 56,954 ms'den 73,682 ms'ye çıktı. Yıllık planın
iyileşmesi CTE değişikliğine ait kontrollü ölçümdür; indeksin tek başına
aynı kazancı sağladığı sonucuna varılmaz.

## Karar

Aşağıdaki indeks, `0003_add_completed_orders_date_index.sql` ile uygulamanın
sürümlü şemasına alınır:

```sql
CREATE INDEX ix_orders_completed_at_completed
    ON analytics.orders (completed_at)
    INCLUDE (order_id)
    WHERE status = 'completed';
```

`completed_at` arama anahtarıdır. `order_id`, indeksin taşıdığı ek sütundur.
Sorgu planlayıcısı uygun gördüğünde indeksi kullanır; belirli bir plan zorlanmaz.
Mevcut `NOT MATERIALIZED` kararı korunur.

Eski migration'lar değiştirilmez. Yeni script kendi transaction bloğunu
içermez; DbUp'ın script başına transaction yönetimini kullanır.
`IF NOT EXISTS` eklenmez: aynı isimli beklenmeyen bir nesne sessizce kabul edilmez.

## Uygulama ve Mevcut Deney İndeksi

Geliştirme ve test veritabanları yeni migration'ı normal runner ile uygular.
Benchmark'taki elle oluşturulmuş indeks, önce yalnızca o veritabanına izin
veren `benchmarks/sql/0011_drop_revenue_date_index.sql` ile kaldırılır.
Ardından aynı `0003` migration'ı indeksi oluşturur ve DbUp journal'ına kaydeder.
Bu geçiş, deney indeksinin migration geçmişine alınması içindir.

Migration uygulanmış bir veritabanında `0011` bakım veya rutin geri alma
amacıyla kullanılmaz; aksi halde fiziksel şema ile journal ayrışır.
Kararı geri almak gerekirse eski dosya ve journal satırları değiştirilmeden
yeni bir ileri migration hazırlanır.

## Sonuçlar ve Sınırlar

Üç yerel hedefin şeması aynı indeks tanımını sürümlü olarak taşıyacaktır.
Ek depolama ve indeks bakımı maliyeti kabul edilir. Yazma hızı üzerindeki
etki sayısal olarak ölçülmemiştir. Ölçümler yerel medium veri ve sınırlı
tekrarlarla yapılmıştır; üretim kapasitesi garantisi vermez.

Standart `CREATE INDEX`, oluşturma sırasında tabloya yazmaları bekletebilir.
Bu karar mevcut yerel geliştirme, test ve benchmark hedefleri içindir.
Canlı büyük tabloda kesintisiz kurulum ayrıca planlanmalıdır;
`CREATE INDEX CONCURRENTLY` mevcut transaction içine doğrudan eklenemez.

## Doğrulama ve Kaynaklar

- `docs/verification/revenue-date-index-migration/`: runner çıktıları ve katalog raporu.
- `database/verification/0003_completed_orders_date_index.sql`: indeks ve journal incelemesi.
- `benchmarks/results/medium/revenue-date-index/README.md`: indeks deneyi.
- `benchmarks/results/medium/revenue-cte-planning/README.md`: CTE ve HTTP ölçümleri.
- [PostgreSQL 18: CREATE INDEX](https://www.postgresql.org/docs/18/sql-createindex.html).

Önceki benchmark raporlarında belirtilen yalnızca-benchmark durumu ölçüm
tarihindeki durumu anlatır. Bu migration sonraki şema kararını kaydeder;
ham ölçüm dosyaları değiştirilmez.
