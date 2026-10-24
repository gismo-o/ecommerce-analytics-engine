# Ürün ve Kategori API Doğrulaması

## Kapsam

- GET /api/analytics/products/ranking
- GET /api/analytics/categories/performance

Endpoint'ler ortak parametre parser'ı ve Application servisi
üzerinden Dapper repository'lerini kullanır.

## Test Ortamı ve Çalıştırma

Testler, migration ve referans veri yüklenmiş
`ecommerce_analytics_tests` veritabanını kullanır.

`ConnectionStrings__AnalyticsTestDb` ortam değişkeni aynı
terminalde tanımlı olmalıdır.

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests --filter "FullyQualifiedName~SalesAnalyticsEndpointTests|FullyQualifiedName~SalesAnalyticsEdgeCaseTests"
$LASTEXITCODE
```

## Test Sonuçları

| Test grubu                  | Test vakası | Sonuç        |
| --------------------------- | ----------: | ------------ |
| SalesAnalyticsEndpointTests |          54 | Başarılı     |
| SalesAnalyticsEdgeCaseTests |           5 | Başarılı     |
| Toplam                      |          59 | Çıkış kodu 0 |

## Doğrulanan Davranışlar

- Gelir ve adet metrikleriyle ürün/kategori sıralaması.
- Yanıt üst alanları ve varsayılan parametreler.
- Ürünlerde DENSE_RANK eşitlikleri ve kararlı gösterim sırası.
- Sonuç limiti.
- Kategori filtresinin sıralamadan önce uygulanması.
- Satış olmayan dönemlerde boş sonuç.
- Var olmayan ve harf büyüklüğü farklı kategori filtreleri.
- Eksik, boş, geçersiz ve yinelenen parametrelerde HTTP 400.
- 366 günü aşan tarih aralığının reddedilmesi.
- Sahte repository hatasında teknik ayrıntı içermeyen HTTP 500.
- Kategori sıralamasında eşit gelirlerin aynı rank alması.
- Eşitlik halinde kategori kimliğine göre kararlı sıralama.
- Ürün ve kategorilerde eşitliğin satır limitini genişletmemesi.
- Sıfır gelirli geçerli ürün satışının listelenmesi.
- Referans kodu taşımayan ürün ve kategori satışlarının dahil edilmesi.
- Tam 366 günlük aralığın kabul edilmesi.
- Bilinmeyen sorgu parametrelerinin sonucu değiştirmemesi.

## Test Verisi ve Temizlik

Temel HTTP testleri veri değiştirmez.

Edge-case testi, 2040 yılına ait geçici müşteri, kategori, ürün,
sipariş ve sipariş kalemi kayıtları oluşturur.

Kurulum transaction içinde gerçekleştirilir. API'nin kayıtları
görebilmesi için kurulum transaction'ı test isteklerinden önce
commit edilir.

Normal tamamlanmada veya assertion hatasında geçici kayıtlar
`finally` bloğunda, ayrı bir transaction içinde temizlenir.

Identity sayaçlarında boşluk oluşabilir.

Test süreci zorla sonlandırılırsa veya temizlik sırasında bağlantı
hatası oluşursa kayıtların temizlenmesi tamamlanmayabilir.

## Kapsam Sınırları

- HTTP üzerinden istemci iptali ayrıca doğrulanmadı.
- Yük ve performans ölçümü yapılmadı.
- Test veritabanının migration ve referans veri hazırlığı
  otomatik değildir.

Repository düzeyindeki doğrulamalar için
[Ürün ve Kategori Veri Erişimi Doğrulaması](product-category-data-access.md)
belgesine bakın.
