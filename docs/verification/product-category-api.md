# Ürün ve Kategori API Doğrulaması

## Kapsam

- GET /api/analytics/products/ranking
- GET /api/analytics/categories/performance

Endpoint'ler ortak parametre parser'ı ve Application servisi
üzerinden Dapper repository'lerini kullanır.

## Test Ortamı ve Çalıştırma

Testler, migration ve referans veri yüklenmiş
ecommerce_analytics_tests veritabanını kullanır.

ConnectionStrings\_\_AnalyticsTestDb aynı terminalde tanımlı olmalıdır.

```powershell
dotnet test tests/ECommerceAnalytics.IntegrationTests --filter "FullyQualifiedName~SalesAnalyticsEndpointTests"
$LASTEXITCODE
```

Sonuç: 54 HTTP test vakası başarılı; çıkış kodu 0.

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

HTTP testleri kalıcı veri değişikliği yapmaz.

## Kapsam Sınırları

Aşağıdaki senaryolar bu HTTP test paketinde ayrıca doğrulanmadı:

- Kategori sıralamasında eşit metrik değerleri.
- Sıfır gelirli geçerli satışlar.
- Referans kodu taşımayan ek satışlar.
- Tam 366 günlük aralığın kabulü.
- Bilinmeyen sorgu parametrelerinin yok sayılması.
- HTTP üzerinden istemci iptali.
- Yük ve performans.

Repository düzeyindeki doğrulamalar için
product-category-data-access.md belgesine bakın.
