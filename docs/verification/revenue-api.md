# Gelir Analizi API Doğrulaması

## Kapsam

GET /api/analytics/revenue endpoint'i Application servisi
ve Dapper repository üzerinden çalışır.

HTTP testleri WebApplicationFactory ile, yalnızca referans veri
yüklenmiş ecommerce_analytics_tests veritabanında çalıştırıldı.

## Çalıştırma

Test bağlantısı ConnectionStrings\_\_AnalyticsTestDb ortam
değişkeninde tanımlı olmalıdır.

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests --filter "FullyQualifiedName~RevenueEndpointTests"
$LASTEXITCODE
```

## Sonuçlar

| Kontrol                              | Sonuç                         |
| ------------------------------------ | ----------------------------- |
| Aylık yanıt ve referans toplamları   | Başarılı                      |
| Günlük yanıt ve sıfır satışlı günler | Başarılı                      |
| Eksik, boş ve geçersiz parametreler  | HTTP 400                      |
| Yinelenen parametreler               | HTTP 400                      |
| Geçersiz tarih sırası                | HTTP 400                      |
| 366 günü aşan aralık                 | HTTP 400                      |
| Tam 366 günlük aralık                | HTTP 200; 366 günlük sonuç    |
| Bilinmeyen parametreler              | Yok sayıldı; sonuç değişmedi  |
| Beklenmeyen repository hatası        | Güvenli HTTP 500              |
| Referans kodu taşımayan ek sipariş   | Başarılı; 42 TRY ve 1 sipariş |

Toplam: 21 HTTP test vakası başarılı; çıkış kodu 0.

500 testinde repository, sahte teknik hata üreten bir nesneyle
değiştirildi. Yanıtta hata metni, sahte parola, SQL veya
stack trace bulunmadığı doğrulandı.

## Birlikte Çalışma Kontrolleri

- Solution genelinde dotnet test başarılı; çıkış kodu 0.
- Yerel ortam smoke testi başarılı; çıkış kodu 0.
- Tarayıcıdan aylık gelir yanıtı doğrulandı:
  Ocak 255 TRY, şubat 265 TRY, mart 130 TRY.

## Sınırlamalar

- Ek sipariş testi, 2030 tarihli geçici müşteri ve sipariş kayıtları
  oluşturur. Test sonunda finally bloğunda bu kayıtlar temizlenir.
  Test sürecinin zorla sonlandırılması durumunda temizlik tamamlanmayabilir.
- HTTP üzerinden istemci iptali ayrıca doğrulanmadı.
- Yük ve performans ölçümü yapılmadı.
- Test veritabanı hazırlığı manuel migration ve seed adımlarına bağlı.
