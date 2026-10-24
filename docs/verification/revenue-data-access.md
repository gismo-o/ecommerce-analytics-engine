# Gelir Veri Erişimi Doğrulaması

## Kapsam

Application katmanında gelir sorgusu modelleri ve
IRevenueRepository arayüzü oluşturuldu.

Infrastructure katmanında RevenueRepository, Dapper ve Npgsql
ile parametreli gelir sorgusunu uyguluyor.

Bu aşamada HTTP endpoint'i henüz eklenmedi.

## Test Ortamı

- PostgreSQL
- Ayrı ecommerce_analytics_tests veritabanı
- Uygulanmış SQL migration'ları
- Yüklenmiş referans veri kümesi
- xUnit integration testleri

Test bağlantısı ConnectionStrings\_\_AnalyticsTestDb ortam
değişkeninden okunur. Testler veritabanını otomatik hazırlamaz.

Beklenen sonuçlar yalnızca referans verinin bulunduğu
test veritabanı içindir.

## Çalıştırma

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests --filter "FullyQualifiedName~RevenueRepositoryTests"
$LASTEXITCODE
```

## Sonuçlar

| Senaryo                                         | Sonuç    |
| ----------------------------------------------- | -------- |
| Aylık referans gelirleri                        | Başarılı |
| Günlük seri, boş günler ve İstanbul saat dilimi | Başarılı |
| Kısmi ayların filtrelenmesi                     | Başarılı |
| Bitiş tarihinin hariç tutulması                 | Başarılı |
| Pending siparişin dışlanması ve boş günler      | Başarılı |
| Boş ayın sıfır değerlerle döndürülmesi          | Başarılı |
| Cancelled siparişin dışlanması                  | Başarılı |
| Önceden iptal edilmiş token                     | Başarılı |

Toplam: 8 test başarılı; çıkış kodu 0.

## Uygulama Özellikleri

- SQL girdileri parametreli gönderilir.
- Her sipariş, kalemlerinden bağımsız olarak bir kez sayılır.
- Satış olmayan dönemler sıfırlarla tamamlanır.
- Gelir satış anındaki kalem fiyatı ve indirimiyle hesaplanır.
- Tarih filtresi başlangıç dahil, bitiş hariç çalışır.
- Raporlama saat dilimi Europe/Istanbul olur.
- Bağlantılar işlem sonunda serbest bırakılır.

## Sınırlamalar

- HTTP davranışı henüz test edilmedi.
- Yük ve performans ölçümü yapılmadı.
- İptal testi, işlem başlamadan iptal edilmiş token'ı kapsar;
  çalışan uzun bir SQL sorgusunun iptalini doğrulamaz.
- Testler veri eklemez veya değiştirmez.
