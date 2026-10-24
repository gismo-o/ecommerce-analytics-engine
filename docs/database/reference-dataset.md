# Referans Veri Kümesi

## Amaç

Analitik sorguları küçük ve beklenen sonuçları bilinen verilerle
doğrulamak. Bu veri kümesi performans ölçümü için kullanılmaz.

Bütün örnek kayıtların kodları REF- öneki kullanır.
Kimlik değerleri sabit kabul edilmez; ilişkiler kodlar üzerinden kurulur.

## Müşteriler

| Kod      | Açıklama                                           |
| -------- | -------------------------------------------------- |
| REF-C001 | Ocak ve şubatta alışveriş yapan müşteri            |
| REF-C002 | Ocak ve martta alışveriş yapan müşteri             |
| REF-C003 | İlk tamamlanmış alışverişini şubatta yapan müşteri |
| REF-C004 | Siparişi olmayan müşteri                           |

Müşteri, kategori ve ürün oluşturulma zamanı:
2025-12-01 00:00:00+03.

## Kategoriler ve Ürünler

| Kategori kodu | Kategori adı |
| ------------- | ------------ |
| REF-CAT01     | Elektronik   |
| REF-CAT02     | Kırtasiye    |

| SKU      | Ürün       | Kategori  | Güncel fiyat | Aktif |
| -------- | ---------- | --------- | -----------: | ----- |
| REF-P001 | Klavye     | REF-CAT01 |       120.00 | Evet  |
| REF-P002 | Mouse      | REF-CAT01 |        60.00 | Evet  |
| REF-P003 | Defter     | REF-CAT02 |        30.00 | Evet  |
| REF-P004 | Kalem Seti | REF-CAT02 |        40.00 | Hayır |

Güncel fiyatlar geçmiş satış fiyatlarından farklı olabilir.
Pasif ürünün geçmiş satışları analize dahil edilir.

## Siparişler

Aşağıdaki zamanlar Europe/Istanbul yerel saatidir (+03:00).
Tamamlanmış siparişlerin ordered_at zamanı, completed_at
zamanından bir saat öncesidir.

| Sipariş  | Müşteri  | Durum     | completed_at           |
| -------- | -------- | --------- | ---------------------- |
| REF-O001 | REF-C001 | completed | 2026-01-10 12:00:00+03 |
| REF-O002 | REF-C002 | completed | 2026-01-31 23:30:00+03 |
| REF-O003 | REF-C001 | completed | 2026-02-01 00:30:00+03 |
| REF-O004 | REF-C003 | completed | 2026-02-15 14:00:00+03 |
| REF-O005 | REF-C002 | completed | 2026-03-05 16:00:00+03 |
| REF-O006 | REF-C001 | pending   | NULL                   |
| REF-O007 | REF-C003 | cancelled | NULL                   |

REF-O006 ordered_at: 2026-02-20 10:00:00+03.
REF-O007 ordered_at: 2026-03-10 10:00:00+03.

REF-O003 UTC olarak 31 Ocak'a denk gelir; İstanbul saatinde
şubat gelirine dahil edilmelidir.

## Sipariş Kalemleri

İndirim, kalemin tamamına uygulanan tutardır.

| Sipariş  | Kalem | SKU      | Adet | Birim fiyat | İndirim | Kalem geliri |
| -------- | ----: | -------- | ---: | ----------: | ------: | -----------: |
| REF-O001 |     1 | REF-P001 |    2 |      100.00 |   20.00 |       180.00 |
| REF-O001 |     2 | REF-P003 |    1 |       25.00 |    0.00 |        25.00 |
| REF-O002 |     1 | REF-P002 |    1 |       50.00 |    0.00 |        50.00 |
| REF-O003 |     1 | REF-P001 |    1 |      110.00 |   10.00 |       100.00 |
| REF-O003 |     2 | REF-P004 |    2 |       35.00 |    0.00 |        70.00 |
| REF-O004 |     1 | REF-P003 |    3 |       25.00 |    5.00 |        70.00 |
| REF-O004 |     2 | REF-P003 |    1 |       25.00 |    0.00 |        25.00 |
| REF-O005 |     1 | REF-P002 |    2 |       50.00 |    0.00 |       100.00 |
| REF-O005 |     2 | REF-P004 |    1 |       35.00 |    5.00 |        30.00 |
| REF-O006 |     1 | REF-P001 |    1 |      120.00 |    0.00 |       120.00 |
| REF-O007 |     1 | REF-P003 |    2 |       30.00 |    0.00 |        60.00 |

Pending ve cancelled siparişlerin kalemleri gelir analizlerine
dahil edilmez.

## Beklenen Sonuçlar

Bu sonuçlar yalnızca referans veri kümesine aittir.

### Kayıt Sayıları

- 4 müşteri
- 2 kategori
- 4 ürün
- 7 sipariş
- 11 sipariş kalemi
- 5 tamamlanmış sipariş

### Aylık Gelir

| Ay      | Gelir (TRY) | Sipariş sayısı |
| ------- | ----------: | -------------: |
| 2026-01 |      255.00 |              2 |
| 2026-02 |      265.00 |              2 |
| 2026-03 |      130.00 |              1 |
| Toplam  |      650.00 |              5 |

Toplam satılan adet: 14.

### Ürün Performansı

| SKU      | Satılan adet | Gelir (TRY) |
| -------- | -----------: | ----------: |
| REF-P001 |            3 |      280.00 |
| REF-P002 |            3 |      150.00 |
| REF-P003 |            5 |      120.00 |
| REF-P004 |            3 |      100.00 |

Adede göre DENSE_RANK:
REF-P003 = 1; diğer ürünler = 2.

### Kategori Performansı

| Kategori  | Satılan adet | Gelir (TRY) |
| --------- | -----------: | ----------: |
| REF-CAT01 |            6 |      430.00 |
| REF-CAT02 |            8 |      220.00 |

### RFM Ham Metrikleri

Analiz anı: 2026-04-01 00:00:00+03.
Başlangıç tarihi filtresi yoktur.

| Müşteri  | Recency (gün) | Frequency | Monetary (TRY) |
| -------- | ------------: | --------: | -------------: |
| REF-C001 |            59 |         2 |         375.00 |
| REF-C002 |            27 |         2 |         180.00 |
| REF-C003 |            45 |         1 |          95.00 |

REF-C004 sonuca dahil edilmez.
Bu aşamada segment veya skor ataması yapılmaz.

### Aylık Cohort

Rapor, Mart 2026 sonuna kadar tamamlanan ayları kapsar.

| Cohort  | Müşteri sayısı | Ay 0 | Ay 1 |          Ay 2 |
| ------- | -------------: | ---: | ---: | ------------: |
| 2026-01 |              2 | %100 |  %50 |           %50 |
| 2026-02 |              1 | %100 |   %0 | Gözlemlenmedi |

Şubat cohort'u için Ay 2, Nisan 2026 olduğundan raporda
gözlemlenmiş sıfır olarak değerlendirilmez.

### Gelir Eğilimi Örneği

Aralık: 2026-01-30 dahil, 2026-02-03 hariç.
Hareketli ortalama penceresi: 3 gün.

| Gün        |  Gelir | Kümülatif gelir | Hareketli ortalama |
| ---------- | -----: | --------------: | -----------------: |
| 2026-01-30 |   0.00 |            0.00 |               0.00 |
| 2026-01-31 |  50.00 |           50.00 |              25.00 |
| 2026-02-01 | 170.00 |          220.00 |              73.33 |
| 2026-02-02 |   0.00 |          220.00 |              73.33 |

Ortalamalar tabloda iki ondalık basamağa yuvarlanmıştır.

## Seed Çalıştırma Politikası

- Seed, migration dosyalarından ayrı tutulur.
- Yükleme tek transaction içinde yapılır.
- Yeniden çalıştırıldığında yalnızca bu belgede tanımlanan
  referans kayıtları bağımlılık sırasıyla silinip yeniden oluşturulur.
- Diğer geliştirme kayıtları silinmez.
- Referans kayıtlarına dışarıdan ilişkiler eklenmişse yükleme
  kısıt hatasıyla durmalı ve transaction geri alınmalıdır.
- Yeniden yükleme sonrası kimlikler değişebilir; kodlar ve
  beklenen analitik sonuçlar değişmez.
- Referans veriler benchmark veri kümeleriyle karıştırılmaz.

## Referans Veriyi Yükleme

Ön koşullar:

- PostgreSQL çalışıyor olmalı.
- `0001` ve `0002` migration'ları uygulanmış olmalı.
- Komutlar proje kökünde PowerShell üzerinden çalıştırılmalı.

Aşağıdaki işlem belgede tanımlanan referans kayıtlarını silip
yeniden oluşturur. Identity değerleri değişebilir.

```powershell
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$seedSql = Get-Content -Raw -Encoding UTF8 `
    database/seeds/0001_reference_dataset.sql -ErrorAction Stop

if ([string]::IsNullOrWhiteSpace($seedSql)) {
    throw "Seed dosyası boş."
}

$seedSql | docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -P pager=off -U ecommerce_dev -d ecommerce_analytics
$LASTEXITCODE
```

Beklenen son çıktı: PASS mesajı, COMMIT ve çıkış kodu 0.

Referans kayıtları başka geliştirme kayıtlarıyla ilişkilendirmeyin.
Dış bağlantılar nedeniyle kısıt hatası oluşursa yükleme geri alınır.

## Gerçekleştirilen Doğrulamalar

| Kontrol                 | Gözlenen sonuç                                     |
| ----------------------- | -------------------------------------------------- |
| İlk yükleme             | COMMIT, çıkış kodu 0                               |
| İkinci yükleme          | Kayıtlar yenilendi; çoğalma olmadı, kod 0          |
| Referans kayıt sayıları | 4 müşteri, 2 kategori, 4 ürün, 7 sipariş, 11 kalem |
| Tamamlanmış siparişler  | 5 sipariş, 14 adet, 650.00 TRY                     |
| Ocak 2026               | 2 sipariş, 4 adet, 255.00 TRY                      |
| Şubat 2026              | 2 sipariş, 7 adet, 265.00 TRY                      |
| Mart 2026               | 1 sipariş, 3 adet, 130.00 TRY                      |
| Yerel ortam smoke testi | Başarılı, kod 0                                    |

Aylık gelir sorgusu yalnızca referans siparişlerini ve completed
durumunu filtreleyerek çalıştırıldı. Europe/Istanbul saat dilimi
kullanıldı.

Ürün, kategori, RFM, cohort ve hareketli ortalama tablolarındaki
değerler beklenen sonuçlardır; bu aşamada ayrı sorgularla
doğrulanmış sonuçlar olarak değerlendirilmez.
