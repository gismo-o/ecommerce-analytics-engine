# Müşteri RFM Analizi Doğrulaması

## Kapsam

GET /api/analytics/customers/rfm

RFM ham metrikleri PostgreSQL üzerinde Dapper ile hesaplanır.
Skorlar ve segmentler Application katmanında fixed-v1 kurallarıyla üretilir.

## Test Ortamı

- PostgreSQL, `ecommerce_analytics_tests` veritabanı
- Uygulanmış migration'lar ve yüklenmiş referans veri
- `ConnectionStrings__AnalyticsTestDb` ortam değişkeni
- xUnit ve WebApplicationFactory

## Çalıştırma

Test bağlantısı aynı terminalde tanımlı olmalıdır.
Proje kökünde PowerShell üzerinden çalıştır:

```powershell
dotnet test --filter "FullyQualifiedName~RfmScorerTests|FullyQualifiedName~RfmAnalyticsTests|FullyQualifiedName~RfmEdgeCaseTests"
$LASTEXITCODE
```

## Sonuçlar

| Test grubu        | Test vakası | Sonuç        |
| ----------------- | ----------: | ------------ |
| RfmScorerTests    |          37 | Başarılı     |
| RfmAnalyticsTests |          26 | Başarılı     |
| RfmEdgeCaseTests  |           1 | Başarılı     |
| Toplam            |          64 | Çıkış kodu 0 |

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
- Sıfır gelirli tamamlanmış siparişin RFM hesabına dahil edilmesi.
- Referans kodu taşımayan müşterilerin sonuçlara alınması.
- Eşit metriklerde müşteri kimliğine göre kararlı sıralama ve limit.
- 366 günden uzun gözlem aralığının kabul edilmesi.

## Referans Sonuçlar

`analysisDate=2026-04-01`, başlangıç tarihi filtresi olmadan:

| Müşteri  | Recency | Frequency | Monetary | Kod | Segment   |
| -------- | ------: | --------: | -------: | --- | --------- |
| REF-C001 |      59 |         2 |   375.00 | 422 | promising |
| REF-C002 |      27 |         2 |   180.00 | 522 | promising |
| REF-C003 |      45 |         1 |    95.00 | 411 | promising |

Monetary değerleri TRY cinsindedir.
Uygun siparişi olmayan REF-C004 sonuçlara dahil edilmez.

## Test Verisi ve Temizlik

Temel skor, repository ve HTTP testleri veri değiştirmez.

Edge-case testi, 2048 yılında oluşturulmuş geçici müşteriler ile
2050 yılına ait siparişler ve bunların kategori, ürün ve kalem
kayıtlarını oluşturur.

Kurulum transaction içinde gerçekleştirilir. API'nin kayıtları
görebilmesi için kurulum transaction'ı isteklerden önce commit edilir.

Normal tamamlanmada veya assertion hatasında geçici kayıtlar
`finally` bloğunda, ayrı bir transaction içinde temizlenir.

Süreç zorla sonlandırılırsa veya temizlik sırasında bağlantı
hatası oluşursa temizlik tamamlanmayabilir.
Identity sayaçlarında boşluk oluşabilir.

## Kapsam Sınırları

- HTTP üzerinden istemci iptali ayrıca doğrulanmadı.
- İptal testi, işlem başlamadan iptal edilmiş token'ı kapsar;
  çalışan uzun SQL sorgusunun iptalini doğrulamaz.
- Yük ve performans ölçümü yapılmadı.
- Test veritabanı hazırlığı manuel migration ve seed adımlarına bağlıdır.
