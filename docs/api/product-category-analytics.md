# Ürün ve Kategori Analizi API Sözleşmeleri

Durum: Endpoint'ler uygulandı. Temel sıralama, filtreleme,
parametre doğrulaması ve hata yanıtları HTTP testleriyle doğrulandı.
Kapsam ayrıntıları doğrulama raporunda belirtilmiştir.

## 1. Ortak Hesaplama Kuralları

- Yalnızca completed siparişler dahil edilir.
- Tarih filtresi completed_at üzerinden uygulanır.
- Tarihler Europe/Istanbul saat dilimindeki takvim tarihleridir.
- Başlangıç dahil, bitiş hariç tutulur.
- Para birimi TRY olur.
- Gelir, quantity \* unit_price - discount_amount toplamıdır.
- Güncel ürün fiyatı kullanılmaz.
- Pasif ürünlerin geçmiş satışları dahil edilir.
- Sorgular yalnızca referans kodlu kayıtlarla sınırlandırılmaz.
- Ürünün mevcut kategori ilişkisi kullanılır; ilk sürümde satış
  geçmişi oluştuktan sonra ürün kategorisi değiştirilmez.

## 2. Endpoint'ler

### Ürün Sıralaması

GET /api/analytics/products/ranking

### Kategori Performansı

GET /api/analytics/categories/performance

## 3. Sorgu Parametreleri

İki endpoint aynı parametreleri kullanır.

| Parametre    | Tip     | Zorunlu | Varsayılan | Açıklama                           |
| ------------ | ------- | ------- | ---------- | ---------------------------------- |
| startDate    | date    | Evet    | Yok        | Dahil başlangıç; YYYY-MM-DD        |
| endDate      | date    | Evet    | Yok        | Hariç bitiş; YYYY-MM-DD            |
| metric       | string  | Hayır   | revenue    | revenue veya quantity              |
| limit        | integer | Hayır   | 10         | 1–100 arasında sonuç satırı sayısı |
| categoryCode | string  | Hayır   | Yok        | Tek kategoriyle sınırlandırır      |

### Doğrulama

- Tarihler tam YYYY-MM-DD biçiminde olmalıdır.
- Saat veya UTC offset içeren tarih değerleri reddedilir.
- startDate, endDate değerinden küçük olmalıdır.
- Tarih aralığı en fazla 366 takvim günü olabilir.
- metric küçük harfle revenue veya quantity olmalıdır.
- limit yalnızca ASCII rakamlardan oluşmalı ve 1–100 aralığında olmalıdır.
- Aynı tanınan parametrenin birden fazla gönderilmesi reddedilir.
- İsteğe bağlı parametre gönderilmişse boş olamaz.
- categoryCode 1–50 karakter uzunluğunda olmalıdır.
- categoryCode başında veya sonunda boşluk içeremez.
- Değerler otomatik kırpılmaz veya büyük harfe dönüştürülmez.
- categoryCode eşleşmesi büyük/küçük harfe duyarlıdır.
- Tanınmayan sorgu parametreleri yok sayılır.
- Doğrulama hataları HTTP 400 döndürür.
- Tarih aralığı hataları endDate altında gösterilir.

Var olmayan bir categoryCode geçerli bir filtredir;
HTTP 200 ve boş items listesi döndürür.

## 4. Sıralama ve Limit Kuralları

- metric=revenue için gelir azalan sıralanır.
- metric=quantity için satılan adet azalan sıralanır.
- rank, yalnızca seçilen metrik üzerinde DENSE_RANK ile hesaplanır.
- Eşit metrik değerleri aynı rank değerini alır.
- Gösterim sırası ürünlerde metrik azalan, product_id artandır.
- Gösterim sırası kategorilerde metrik azalan, category_id artandır.
- Kimlik alanı sıralamada kararlılık sağlar; DENSE_RANK hesabına katılmaz.
- Kategori filtresi rank hesaplanmadan önce uygulanır.
- Rank hesaplandıktan sonra satır limiti uygulanır.
- Eşitlikler limiti genişletmez.
- Dönemde tamamlanmış satışı olmayan ürünler ve kategoriler listelenmez.
- Geçerli sıfır gelirli satışlar listelenir.

İlk sürümde sayfalama ve sonuç toplamı alanı bulunmaz.

## 5. Ürün Sıralaması Yanıtı

HTTP 200, application/json.

| Alan                 | Açıklama                        |
| -------------------- | ------------------------------- |
| startDate            | Dahil başlangıç tarihi          |
| endDate              | Hariç bitiş tarihi              |
| metric               | Kullanılan sıralama metriği     |
| limit                | Kullanılan satır limiti         |
| categoryCode         | Uygulanan filtre; yoksa null    |
| timeZone             | Europe/Istanbul                 |
| currency             | TRY                             |
| items[].productId    | Ürün kimliği                    |
| items[].sku          | Ürün kodu                       |
| items[].productName  | Güncel ürün adı                 |
| items[].categoryCode | Kategori kodu                   |
| items[].quantitySold | Toplam satılan adet             |
| items[].revenue      | Toplam ürün satış geliri        |
| items[].rank         | Seçilen metriğe göre DENSE_RANK |

C# tarafında kimlik, quantitySold ve rank için long;
revenue için decimal kullanılır.

### Örnek İstek

```text
GET /api/analytics/products/ranking?startDate=2026-01-01&endDate=2026-04-01&metric=revenue&limit=10
```

Yalnızca referans veri bulunan veritabanında beklenen iş değerleri:

| SKU      | Ürün       | Kategori  | Adet |  Gelir | Rank |
| -------- | ---------- | --------- | ---: | -----: | ---: |
| REF-P001 | Klavye     | REF-CAT01 |    3 | 280.00 |    1 |
| REF-P002 | Mouse      | REF-CAT01 |    3 | 150.00 |    2 |
| REF-P003 | Defter     | REF-CAT02 |    5 | 120.00 |    3 |
| REF-P004 | Kalem Seti | REF-CAT02 |    3 | 100.00 |    4 |

productId değerleri veritabanınca üretilir; sabit kabul edilmez.

### Adede Göre Sıralama

```text
GET /api/analytics/products/ranking?startDate=2026-01-01&endDate=2026-04-01&metric=quantity&limit=10
```

- REF-P003: 5 adet, rank 1.
- Diğer üç ürün: 3 adet, rank 2.
- Eşit adetli ürünler product_id artan sırayla gösterilir.

### Kategori Filtresi

```text
GET /api/analytics/products/ranking?startDate=2026-01-01&endDate=2026-04-01&categoryCode=REF-CAT02
```

Varsayılan metric=revenue ve limit=10 kullanılır.

- REF-P003: 120 TRY, rank 1.
- REF-P004: 100 TRY, rank 2.

## 6. Kategori Performansı Yanıtı

HTTP 200, application/json.

Yanıt üst alanları ürün endpoint'iyle aynıdır.

items alanları:

| Alan         | Açıklama                        |
| ------------ | ------------------------------- |
| categoryId   | Kategori kimliği                |
| categoryCode | Kategori kodu                   |
| categoryName | Güncel kategori adı             |
| quantitySold | Toplam satılan adet             |
| revenue      | Toplam ürün satış geliri        |
| rank         | Seçilen metriğe göre DENSE_RANK |

### Örnek İstek

```text
GET /api/analytics/categories/performance?startDate=2026-01-01&endDate=2026-04-01&metric=revenue
```

Beklenen iş değerleri:

| Kategori  | Adet |  Gelir | Rank |
| --------- | ---: | -----: | ---: |
| REF-CAT01 |    6 | 430.00 |    1 |
| REF-CAT02 |    8 | 220.00 |    2 |

metric=quantity seçildiğinde REF-CAT02 rank 1,
REF-CAT01 rank 2 olur.

Kategori filtresi uygulanırsa yalnızca eşleşen kategori
döner ve rank değeri 1 olur.

## 7. Boş Sonuç

Geçerli fakat satış bulunmayan aralık veya eşleşmeyen kategori
filtresi HTTP 200 döndürür.

```json
{
  "startDate": "2026-04-01",
  "endDate": "2026-05-01",
  "metric": "revenue",
  "limit": 10,
  "categoryCode": null,
  "timeZone": "Europe/Istanbul",
  "currency": "TRY",
  "items": []
}
```

Gelir zaman serisi endpoint'inin aksine bu endpoint'ler
satış olmayan varlıklar için sıfır değerli satır üretmez.

## 8. Hata Yanıtları

### HTTP 400

Content-Type: application/problem+json

```json
{
  "type": "about:blank",
  "title": "İstek parametreleri geçersiz.",
  "status": 400,
  "errors": {
    "limit": ["limit, 1 ile 100 arasında bir tam sayı olmalıdır."]
  }
}
```

errors anahtarları ilgili sorgu parametrelerinin adlarıdır.

### HTTP 500

Content-Type: application/problem+json

```json
{
  "type": "about:blank",
  "title": "İşlem sırasında beklenmeyen bir hata oluştu.",
  "status": 500
}
```

Yanıt SQL, bağlantı bilgisi, parola veya stack trace içermez.

## 9. Test Planı

- Gelir ve adet metrikleriyle ürün/kategori sonuçları.
- DENSE_RANK eşitlikleri ve kararlı gösterim sırası.
- Eşitlik durumunda satır limitinin aşılmaması.
- Filtrenin sıralamadan önce uygulanması.
- Varsayılan parametreler.
- Var olmayan ve harf büyüklüğü farklı kategori kodları.
- Boş dönemler ve sıfır gelirli geçerli satışlar.
- Pasif ürünlerin geçmiş satışları.
- Pending/cancelled siparişlerin dışlanması.
- Başlangıç dahil, bitiş hariç tarih sınırları.
- İstanbul saat dilimindeki ay/gün sınırı.
- Eksik, geçersiz, boş ve yinelenen parametreler.
- 366 günlük sınır.
- Referans kodu taşımayan ek satışlar.
- Güvenli HTTP 500 yanıtı.
- CancellationToken'ın veri erişimine aktarılması.
