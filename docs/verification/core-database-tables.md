# Temel Veritabanı Tabloları Doğrulaması

## Kapsam

Migration: `0002_create_core_tables.sql`

Oluşturulan tablolar:

- analytics.customers
- analytics.categories
- analytics.products
- analytics.orders
- analytics.order_items

## Doğrulama Sonuçları

| Kontrol                                     | Sonuç                              |
| ------------------------------------------- | ---------------------------------- |
| Migration uygulama                          | Başarılı; çıkış kodu 0             |
| Beş tablonun oluşması                       | Doğrulandı                         |
| Migration journal kaydı                     | Doğrulandı                         |
| Migration durum kontrolü                    | Bekleyen migration yok; kod 0      |
| Migration'ı tekrar çalıştırma               | Uygulanmış dosyalar atlandı; kod 0 |
| Geçerli ilişkili kayıt oluşturma            | Başarılı                           |
| Yinelenen müşteri kodu                      | Reddedildi                         |
| Yalnızca boşluk içeren müşteri kodu         | Reddedildi                         |
| Negatif ürün fiyatı                         | Reddedildi                         |
| Tamamlanma zamanı olmayan completed sipariş | Reddedildi                         |
| Sıfır adet                                  | Reddedildi                         |
| Kalem tutarını aşan indirim                 | Reddedildi                         |
| Olmayan ürüne foreign key bağlantısı        | Reddedildi                         |
| Siparişte kullanılan ürünü silme            | Engellendi                         |
| Güncel ürün fiyatının geçmiş gelire etkisi  | Gelir 180 TRY olarak korundu       |
| Yerel ortam smoke testi                     | Başarılı; kod 0                    |

## SQL Kontrollerini Tekrar Çalıştırma

Proje kökünde PowerShell ile:

```powershell
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$sqlContent = Get-Content -Raw -Encoding UTF8 `
    database/tests/0002_core_tables_checks.sql -ErrorAction Stop

if ([string]::IsNullOrWhiteSpace($sqlContent)) {
    throw "Test dosyası boş."
}

$sqlContent | docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -P pager=off -U ecommerce_dev -d ecommerce_analytics
$LASTEXITCODE
```

Beklenen: 10 PASS mesajı, ROLLBACK ve çıkış kodu 0.

Kontroller transaction içinde çalışır ve test kayıtları geri alınır.
Identity sayaçları geri alınmadığından kimliklerde boşluk oluşabilir.

## Sınırlamalar

Bu kontroller seçili veri bütünlüğü kurallarını doğrular.
Bütün kısıtların, analitik sorguların veya performansın
kapsamlı testi değildir.
