# Kategori Başına Top-N Ürün

Issue #43. Branch: feat/top-products-per-category.
Kaynak başlangıcı: 19c61b2409d84e3d02e81588e8b0a66a75794903.

## Amaç ve Kurallar

Mevcut ürün sıralama endpoint'i seçilen kapsamın tamamına global LIMIT uygular.
Bu geliştirici SQL sorgusu her kategoride ayrı Top-N üretir. Yeni API veya
Dashboard ekranı eklenmez.

- Yalnızca completed siparişler; completed_at üzerinden İstanbul takvim tarihleri.
- Başlangıç dahil, bitiş hariç. CLI aralığı 1–366 gün.
- CLI metric=revenue/quantity, TopN=1–100; metrik adı küçük harfe normalize edilir.
- Gelir SUM(quantity * unit_price - discount_amount); güncel ürün fiyatı kullanılmaz.
- Pasif ürünlerin tarihsel satışları ve sıfır gelirli geçerli satışlar dahil.
- Satışı olmayan kategori/ürün için yapay sıfır satırı yoktur.
- DENSE_RANK PARTITION BY category_id ile eşit metrikler aynı category_rank alır.
- ROW_NUMBER PARTITION BY category_id ile category_position belirlenir; eşitlikte
  product_id küçük olan önce gelir. category_position <= TopN satır sınırını korur.
- Sonuç sırası category_id, category_position.

## SQL Kaynağı

database/queries/top_products_per_category.sql, oturuma ait
analytics_top_products_per_category PREPARE tanımıdır. Parametreler sırayla:
başlangıç timestamp, bitiş timestamp, metric text, TopN integer.

Girdi doğrulaması scripts/run-top-products-per-category.ps1 içindedir. Doğrudan
PREPARE çağıran SQL istemcisi aynı kuralları uygulamalıdır; PREPARE tanımı kendi
başına HTTP/uygulama parametre doğrulayıcısı değildir. Kaynakta REF- filtresi yoktur.

Kalıcı view/function/table oluşturulmaz; migration gerekmez. Query çalıştırıcısı
oturumluk sonuç tablosundan JSON alır ve transaction'ı ROLLBACK ile kapatır.

## Çalıştırma

Docker/PostgreSQL açık olmalı. Proje kökünde:

```powershell
.\scripts\run-top-products-per-category.ps1 -Verify
```

Varsayılan geliştirme isteği: 2026-01-01/2026-04-01, revenue, kategori başına 1 ürün.

Referans veride beklenen:

| Kategori | SKU | Adet | Gelir | Kategori rank |
| --- | --- | ---: | ---: | ---: |
| REF-CAT01 | REF-P001 | 3 | 280.00 | 1 |
| REF-CAT02 | REF-P003 | 5 | 120.00 | 1 |

2026-11-04 tarihli yerel çalışmada bu iki sonuç gözlendi: REF-P001 için
3 adet / 280.00 TRY; REF-P003 için 5 adet / 120.00 TRY; ikisi de rank 1.
Kimlikler sabit varsayılmaz. Geliştirme DB'sinde ek satışlar varsa sonuçlar değişebilir.

Adet veya başka tarih/hedef için:

```powershell
.\scripts\run-top-products-per-category.ps1 -Metric quantity -TopN 2
.\scripts\run-top-products-per-category.ps1 -Target Benchmark -StartDate 2025-01-01 -EndDate 2026-01-01 -TopN 3
```

Hedefler Development/Test/Benchmark ile sınırlıdır. Docker içindeki mevcut
PostgreSQL kullanıcısı varsayılan ecommerce_dev; farklıysa -DatabaseUser verilir.
Bu çalıştırıcı .NET bağlantı değişkenine ihtiyaç duymaz; mevcut Docker Compose
PostgreSQL servisinde psql kullanır. -X, ON_ERROR_STOP ve pager=off açıkça ayarlanır.

## Beş İzole SQL Senaryosu

-Verify yalnızca ecommerce_analytics_tests üzerinde fixture kontrolü yapar.
SQL dosyasında da tam DB adı kontrol edilir. Fixture 2097 tarihli, UUID kodlu
kendi müşteri/kategori/ürün/sipariş/kalemlerini tek transaction içinde oluşturur.
Referans kayıtlara bağlanmaz; senaryo sonunda ROLLBACK olur. Hata halinde
ON_ERROR_STOP nedeniyle oturum kapanır ve açık transaction geri alınır.
Identity sayaçlarında boşluk kalması normaldir.

| Senaryo | Doğrulanan |
| --- | --- |
| TOPN_01 | İki kategoride ayrı revenue Top-1; tarih/sipariş durumu ve geçmiş tutar |
| TOPN_02 | Quantity Top-1; sıfır gelirli geçerli ürün satışı |
| TOPN_03 | Eşit rank, ürün kimliğine göre kararlı sıra, kesin N ve pasif ürün geçmişi |
| TOPN_04 | Satış olmayan aralıkta fixture ürünü dönmemesi |
| TOPN_05 | Hariç bitiş sınırındaki siparişin sonraki İstanbul gününe ait olması |

Aynı PREPARE kaynağı bütün senaryolarda kullanılır; sorgu mantığı testte kopyalanmaz.

## Kayıtlar ve Durum

docs/verification/top-products-per-category/<UTC>/ altında sorgu JSON'u,
çalıştırılan SQL payload'ları, ham çıktılar ve summary.json saklanır.
Summary query/check exit kodlarını, PASS senaryolarını ve kaynak hash'lerini içerir.

Kullanıcının 2026-11-04 yerel çalışma çıktısında sorgu ve TOPN_01–TOPN_05
kontrollerinin tamamı başarılıdır. Fixture transaction sonunda geri alınmıştır.
Kayıt dizini: `20261104T201044079Z`. Ham sonuçlar, çıkış kodları ve kaynak
hash'leri bu dizindeki dosyalarda saklanır. Commit hazırlık betiği summary.json,
beş PASS kaydı ve üç kaynak dosyasının SHA-256 değerlerini tekrar kontrol eder.

Bu ortamda PostgreSQL/PowerShell çalıştırılmadı; yerel çalışma çıktısı esas alındı.
Bunlar işlevsel kontrollerdir; performans iyileştirmesi iddiası veya benchmark
raporu değildir. Issue #43, değişiklikler main üzerinde doğrulanana kadar açık kalır.

Teknik kaynaklar:
- https://www.postgresql.org/docs/18/functions-window.html
- https://www.postgresql.org/docs/18/sql-createtableas.html

## Satır Sayısı Kaydı Düzeltmesi

İlk çalışma dizinindeki query-results.json iki ürün içerir; ilk summary.json
ReturnedRows=1 kaydı ise PowerShell 5.1 dizi işleme hatasıdır. İlk kayıtlar
değiştirilmeden korunur. SQL sonuçları ve beş PASS kaydı geçerlidir.

Çalıştırıcı, JSON ayrıştırmayı ve diziye dönüştürmeyi ayrı adımlarda yapacak
şekilde düzeltildi. Kaydedilen JSON ayrıca ConvertTo-Json ile biçimlendirilir;
böylece json_agg çıktısının satır sonu boşlukları sonuç JSON'una taşınmaz.
Düzeltme sonrası koşunun summary.json dosyasında ReturnedRows=2 ve beş
başarılı senaryo doğrulanmalıdır. SQL sorgusu ve fixture kaynağı değişmez.
