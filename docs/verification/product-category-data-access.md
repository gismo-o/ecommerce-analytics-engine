# Ürün ve Kategori Veri Erişimi Doğrulaması

## Kapsam

Application sorgu/sonuç modelleri, repository arayüzleri ve ortak
sorgu doğrulaması oluşturuldu.

Infrastructure katmanında ürün ve kategori analizleri Dapper
ile parametreli SQL üzerinden uygulandı.

HTTP endpoint'leri bu aşamada henüz eklenmedi.

## Test Ortamı

- PostgreSQL, ecommerce_analytics_tests veritabanı
- Uygulanmış migration'lar ve yüklenmiş referans veri
- ConnectionStrings\_\_AnalyticsTestDb ortam değişkeni
- xUnit integration testleri

## Çalıştırma

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests --filter "FullyQualifiedName~ProductAnalyticsRepositoryTests|FullyQualifiedName~CategoryAnalyticsRepositoryTests"
$LASTEXITCODE
```

## Sonuçlar

| Test grubu          | Test sayısı | Sonuç        |
| ------------------- | ----------: | ------------ |
| Ürün repository     |          10 | Başarılı     |
| Kategori repository |          10 | Başarılı     |
| Toplam              |          20 | Çıkış kodu 0 |

Doğrulanan davranışlar:

- Gelir ve adede göre sıralama.
- Ürün sıralamasında eşit değerlere aynı DENSE_RANK verilmesi.
- Ürünlerde eşitlik halinde kimliğe göre kararlı gösterim sırası.
- Satır limiti.
- Kategori filtresinin rank hesaplanmadan önce uygulanması.
- Eşleşmeyen ve harf büyüklüğü farklı kategori filtreleri.
- Satış olmayan dönemlerde boş sonuç.
- Pending/cancelled siparişlerin dışlanması.
- İstanbul saat diliminde başlangıç dahil, bitiş hariç filtre.
- Önceden iptal edilmiş token.

Ürün sonuçları pasif REF-P004 ürününün geçmiş satışlarını da içerir.

## Sınırlamalar

- Kategori sıralamasında eşit metrik senaryosu ayrıca test edilmedi.
- Sıfır gelirli satış ve referans dışı satış senaryoları henüz test edilmedi.
- Ortak doğrulayıcının bütün hata dalları bu testlerin kapsamında değildir.
- HTTP davranışı ve performans henüz doğrulanmadı.
- İptal testi çalışan uzun SQL sorgusunun iptalini kapsamaz.

Testler veri eklemez veya değiştirmez.
