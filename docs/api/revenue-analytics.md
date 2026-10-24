# Gelir Analizi API Sözleşmesi

Durum: Endpoint uygulandı. Günlük ve aylık yanıtlar, parametre
doğrulamaları ve güvenli HTTP 500 yanıtı integration testleriyle doğrulandı.

## 1. Endpoint

GET /api/analytics/revenue

Günlük veya aylık ürün satış gelirini ve tamamlanmış sipariş
sayısını döndürür.

## 2. Sorgu Parametreleri

| Parametre | Tip    | Zorunlu | Açıklama                           |
| --------- | ------ | ------- | ---------------------------------- |
| startDate | date   | Evet    | Dahil başlangıç tarihi; YYYY-MM-DD |
| endDate   | date   | Evet    | Hariç bitiş tarihi; YYYY-MM-DD     |
| interval  | string | Evet    | Küçük harfle daily veya monthly    |

Tarihler Europe/Istanbul saat dilimindeki takvim tarihleridir.
Saat veya UTC offset içeren değerler kabul edilmez.

Örnek:

```text
GET /api/analytics/revenue?startDate=2026-01-01&endDate=2026-04-01&interval=monthly
```

Bu istek 1 Ocak 2026 00.00 dahil, 1 Nisan 2026 00.00 hariç
İstanbul yerel zaman aralığını kapsar.

## 3. Doğrulama Kuralları

- Bütün parametreler zorunludur.
- Tarihler geçerli YYYY-MM-DD biçiminde olmalıdır.
- startDate, endDate değerinden küçük olmalıdır.
- endDate - startDate en fazla 366 takvim günü olabilir.
- interval yalnızca daily veya monthly olabilir.
- Aynı parametrenin birden fazla gönderilmesi reddedilir.
- Tanınmayan sorgu parametreleri yok sayılır.
- Geçersiz istek HTTP 400 döndürür.

366 günlük sınır ilk sürümün yanıt boyutunu sınırlayan
ürün kararıdır; ölçülmüş bir performans garantisi değildir.

## 4. Hesaplama Kuralları

- Yalnızca status = completed siparişler dahil edilir.
- Tarih filtresi completed_at üzerinden uygulanır.
- Filtre başlangıç dahil, bitiş hariç çalışır.
- Gruplama Europe/Istanbul saat dilimine göre yapılır.
- Gelir, kalemlerin aşağıdaki değerlerinin toplamıdır:

```text
quantity * unit_price - discount_amount
```

- Güncel ürün fiyatı kullanılmaz.
- Sipariş sayısı farklı order_id değerlerinin sayısıdır.
- Çok kalemli sipariş bir kez sayılır.
- Para birimi TRY olur.
- Veri olmayan dönemler sıfır gelir ve sıfır siparişle döndürülür.
- Sonuçlar periodStart alanına göre artan sıralanır.
- Endpoint, tarih aralığındaki bütün uygun siparişleri kapsar.
- REF- kodları yalnızca test verisidir; endpoint bunlara özel filtre uygulamaz.

## 5. Aylık Gruplama ve Kısmi Aylar

monthly seçildiğinde her dönem takvim ayının ilk günüyle etiketlenir.

Tarih aralığı ayın ortasında başlıyorsa veya bitiyorsa yalnızca
istenen aralıkta kalan satışlar hesaplanır.

Örnek:

```text
startDate=2026-01-15
endDate=2026-02-10
interval=monthly
```

Dönem etiketleri 2026-01-01 ve 2026-02-01 olur.

Ocak dönemi yalnızca 15 Ocak ve sonrasını, şubat dönemi
yalnızca 10 Şubat öncesini kapsar. periodStart, filtre
başlangıcını değil takvim döneminin başlangıcını gösterir.

## 6. Başarılı Yanıt

HTTP 200, application/json.

| Alan                  | Tip     | Açıklama                          |
| --------------------- | ------- | --------------------------------- |
| startDate             | string  | Dahil başlangıç tarihi            |
| endDate               | string  | Hariç bitiş tarihi                |
| interval              | string  | daily veya monthly                |
| timeZone              | string  | Europe/Istanbul                   |
| currency              | string  | TRY                               |
| periods               | array   | Sıralı dönem sonuçları            |
| periods[].periodStart | string  | Dönemin başlangıç tarihi          |
| periods[].revenue     | number  | Ondalıklı ürün satış geliri       |
| periods[].orderCount  | integer | Farklı tamamlanmış sipariş sayısı |

C# tarafında revenue için decimal, orderCount için long kullanılır.
JSON sayılarında sondaki sıfırların korunması garanti edilmez;
255 ve 255.00 aynı sayısal değeri ifade eder.

### Aylık Örnek

Yalnızca referans veri kümesinin bulunduğu veritabanında:

```text
GET /api/analytics/revenue?startDate=2026-01-01&endDate=2026-04-01&interval=monthly
```

```json
{
  "startDate": "2026-01-01",
  "endDate": "2026-04-01",
  "interval": "monthly",
  "timeZone": "Europe/Istanbul",
  "currency": "TRY",
  "periods": [
    {
      "periodStart": "2026-01-01",
      "revenue": 255.0,
      "orderCount": 2
    },
    {
      "periodStart": "2026-02-01",
      "revenue": 265.0,
      "orderCount": 2
    },
    {
      "periodStart": "2026-03-01",
      "revenue": 130.0,
      "orderCount": 1
    }
  ]
}
```

### Günlük ve Sıfır Satışlı Gün Örneği

```text
GET /api/analytics/revenue?startDate=2026-01-30&endDate=2026-02-03&interval=daily
```

```json
{
  "startDate": "2026-01-30",
  "endDate": "2026-02-03",
  "interval": "daily",
  "timeZone": "Europe/Istanbul",
  "currency": "TRY",
  "periods": [
    {
      "periodStart": "2026-01-30",
      "revenue": 0,
      "orderCount": 0
    },
    {
      "periodStart": "2026-01-31",
      "revenue": 50.0,
      "orderCount": 1
    },
    {
      "periodStart": "2026-02-01",
      "revenue": 170.0,
      "orderCount": 1
    },
    {
      "periodStart": "2026-02-02",
      "revenue": 0,
      "orderCount": 0
    }
  ]
}
```

## 7. Hata Yanıtları

### Geçersiz İstek

HTTP 400, application/problem+json.

Yanıt alanları:

- type
- title
- status
- errors

errors nesnesi parametre adlarını hata mesajı listelerine eşler.
Parametreler arası tarih aralığı hataları endDate altında gösterilir.

Örnek:

```json
{
  "type": "about:blank",
  "title": "İstek parametreleri geçersiz.",
  "status": 400,
  "errors": {
    "endDate": ["endDate, startDate değerinden sonra olmalıdır."]
  }
}
```

### Beklenmeyen Sunucu Hatası

HTTP 500, application/problem+json.

Yanıt SQL metni, bağlantı dizesi, parola veya stack trace içermez.
Teknik hata ayrıntıları sunucu loglarında tutulur.

Örnek:

```json
{
  "type": "about:blank",
  "title": "İşlem sırasında beklenmeyen bir hata oluştu.",
  "status": 500
}
```

## 8. Uygulama ve Test Planı

- SQL, Dapper üzerinden parametreli çalıştırılacak.
- Tarih sınırları İstanbul yerel gece yarısından gerçek zaman
  sınırlarına dönüştürülecek.
- completed_at filtresinde ham kolon üzerinde aralık karşılaştırması
  kullanılacak; gruplama için saat dilimi dönüşümü yapılacak.
- İstek iptali veri erişim katmanına aktarılacak.
- Günlük, aylık, kısmi ay ve sıfır satışlı dönemler test edilecek.
- Geçersiz, eksik ve yinelenen parametreler test edilecek.
- 366 günlük sınır ve sınırın aşılması test edilecek.
- Referans kodu taşımayan ek siparişin sonuçlara dahil olduğu HTTP integration testiyle doğrulandı.
- API sonuçları izole test veritabanında referans değerlerle karşılaştırılacak.

Bu sözleşme performans optimizasyonu veya önbellekleme uygulandığı
anlamına gelmez. Bunlar ölçüm sonrası ayrı görevlerde ele alınacaktır.
