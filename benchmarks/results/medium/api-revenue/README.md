# Gelir API — Medium Başlangıç Ölçümü

Issue: #34
Tarih: 2026-10-26

## Ortam ve Senaryo

- API: ASP.NET Core / .NET 10, Release, Benchmark ortamı
- İstemci: ECommerceAnalytics.ApiBenchmark, Release
- Adres: http://localhost:5256
- Veritabanı: ecommerce_analytics_benchmark
- Veri: medium, generator v1, seed 42
- Hacim: 100.000 sipariş, 300.070 sipariş kalemi
- Endpoint: GET /api/analytics/revenue
- Parametreler: startDate=2025-01-01, endDate=2026-01-01,
  interval=monthly

Kaynak commit her results.json dosyasının sourceCommit alanındadır.
PostgreSQL ve makine bilgileri üst klasördeki database-context.txt
ve machine-context.txt dosyalarında kayıtlıdır.

## Yöntem

Her senaryoda seçilen eşzamanlılıkla 5 ısınma isteği,
ardından 100 ölçüm isteği çalıştırıldı.

Isınma istekleri süre istatistiklerine dahil edilmedi.
Ortak HttpClient üzerinden bağlantılar yeniden kullanıldı.

İstek süresi, gönderimden yanıt gövdesinin tamamen alınmasına
kadar ölçüldü. JSON doğrulaması bu süreye dahil edilmedi.
Throughput, doğrulama dahil tüm ölçüm evresinin duvar saati
süresinden hesaplandı.

Her yanıtta HTTP 200, JSON içerik türü, yanıt üst alanları,
12 sıralı aylık dönem ve beklenen toplamlar doğrulandı:

- Sipariş: 79.995
- Gelir: 271.610.927,93 TRY

Percentile yöntemi nearest-rank:
sıralı başarılı örneklerde ceil(p × n) - 1 indeksidir.

## Sonuçlar

| Metrik                | Eşzamanlılık 1 | Eşzamanlılık 4 |
| --------------------- | -------------: | -------------: |
| Ölçüm isteği          |            100 |            100 |
| Başarılı              |            100 |            100 |
| Hata                  |              0 |              0 |
| Zaman aşımı           |              0 |              0 |
| Ölçüm süresi          |       65.526 s |       24.926 s |
| Ortalama              |     655.163 ms |     991.334 ms |
| p50                   |     635.950 ms |     959.197 ms |
| p95                   |     804.027 ms |    1263.606 ms |
| p99                   |     845.052 ms |    1301.349 ms |
| Başarılı istek/saniye |          1.526 |          4.012 |

## Değerlendirme

Eşzamanlılık 4 olduğunda gözlenen throughput yaklaşık
2,63 katına çıktı. Ortalama yanıt süresi yaklaşık %51 arttı.

Daha fazla isteğin birlikte işlenmesi toplam tamamlanma
hızını artırdı; tekil isteklerin gecikmesi de yükseldi.
Kaynak kullanım telemetrisi toplanmadığından gecikme
artışının hangi bileşenden kaynaklandığı belirlenmedi.

## Sınırlamalar

- Her eşzamanlılık seviyesi için tek koşu yapıldı.
- 100 örnekle hesaplanan p99 sınırlı çözünürlüğe sahiptir.
- İstemci ve API aynı makinenin kaynaklarını paylaşır.
- Araç sabit eşzamanlılıkla çalışır; sabit istek geliş hızını
  veya sistemin doygunluk noktasını ölçmez.
- Sonuçlar üretim kapasitesi garantisi değildir.
- API'nin kullandığı SQL, 0002_monthly_revenue_baseline.sql
  sorgusundan farklıdır. HTTP ve önceki SQL sürelerinin
  farkı doğrudan API ek yükü olarak yorumlanamaz.

## Tekrar Çalıştırma

Proje kökünde BENCHMARK_SOURCE_COMMIT değişkenine
git rev-parse HEAD çıktısı atanır.

- Eşzamanlılık 1:
  dotnet run --project tools/ECommerceAnalytics.ApiBenchmark -c Release --no-build -- 1 100 5
- Eşzamanlılık 4:
  dotnet run --project tools/ECommerceAnalytics.ApiBenchmark -c Release --no-build -- 4 100 5

API başlatma komutu ve ayrıntılı yöntem,
tools/ECommerceAnalytics.ApiBenchmark/README.md belgesindedir.

## Ham Sonuçlar

- c1-20261026T125726914Z/results.json
- c4-20261026T125840172Z/results.json
