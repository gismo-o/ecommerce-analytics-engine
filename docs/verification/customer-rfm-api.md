# Müşteri RFM Analizi Doğrulaması

## Kapsam

GET /api/analytics/customers/rfm

RFM ham metrikleri PostgreSQL üzerinde Dapper ile hesaplanır.
Skorlar ve segmentler Application katmanında fixed-v1 kurallarıyla üretilir.

## Test Ortamı

- PostgreSQL, ecommerce_analytics_tests veritabanı
- Uygulanmış migration'lar ve yüklenmiş referans veri
- ConnectionStrings\_\_AnalyticsTestDb ortam değişkeni
- xUnit ve WebApplicationFactory

## Çalıştırma

```powershell
dotnet test --filter "FullyQualifiedName~RfmScorerTests|FullyQualifiedName~RfmAnalyticsTests"
$LASTEXITCODE
```

## Sonuçlar

| Test grubu        | Test vakası | Sonuç        |
| ----------------- | ----------: | ------------ |
| RfmScorerTests    |          37 | Başarılı     |
| RfmAnalyticsTests |          26 | Başarılı     |
| Toplam            |          63 | Çıkış kodu 0 |

## Doğrulanan Davranışlar

- Recency, Frequency ve Monetary skor eşikleri.
- Segment kuralları ve öncelikleri.
- Birleşik RFM kodu.
- Geçersiz ham metriklerin reddedilmesi.
- Referans verinin tüm geçmiş ve başlangıç tarihli RFM sonuçları.
- HTTP yanıtındaki skorlar, segmentler ve üst alanlar.
- İstanbul saat dilimi ve analiz tarihinin hariç tutulması.
- Çok kalemli siparişlerin frequency değerini artırmaması.
- Uygun siparişi olmayan müşterilerin dışlanması.
- Sonuç limiti ve bilinmeyen parametrenin kabul edilmesi.
- Boş sonuç.
- Eksik, boş, geçersiz ve yinelenen parametrelerde HTTP 400.
- Sahte repository hatasında güvenli HTTP 500.
- Önceden iptal edilmiş token ile repository çağrısının iptali.

## Referans Sonuçlar

analysisDate=2026-04-01, başlangıç tarihi filtresi olmadan:

| Müşteri  | Recency | Frequency | Monetary | Kod | Segment   |
| -------- | ------: | --------: | -------: | --- | --------- |
| REF-C001 |      59 |         2 |   375.00 | 422 | promising |
| REF-C002 |      27 |         2 |   180.00 | 522 | promising |
| REF-C003 |      45 |         1 |    95.00 | 411 | promising |

## Sınırlamalar

Aşağıdaki senaryolar ayrıca doğrulanmadı:

- Sıfır gelirli tamamlanmış siparişin SQL metriklerine etkisi.
- Eşit metriklerde müşteri kimliğine göre sıralama.
- Referans kodu taşımayan müşteriler.
- 366 günden uzun gözlem aralığı.
- HTTP üzerinden istemci iptali.
- Yük ve performans.

Testler veri eklemez veya değiştirmez.
Test veritabanı hazırlığı manuel migration ve seed adımlarına bağlıdır.
