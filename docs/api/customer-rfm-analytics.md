# Müşteri RFM Analizi API Sözleşmesi

Durum: Endpoint uygulandı. fixed-v1 skor/segment kuralları,
referans metrikler ve temel HTTP davranışları testlerle doğrulandı.
Ayrıntılar doğrulama raporunda belirtilmiştir.

## 1. Amaç

Müşterileri üç alışveriş metriğiyle analiz etmek:

- Recency: Son alışverişten itibaren geçen takvim günü.
- Frequency: Tamamlanmış farklı sipariş sayısı.
- Monetary: Ürün satış gelirlerinin toplamı.

İlk sürüm, sabit eşiklerle skor ve segment üretir.
Bu eşikler projeye ait örnek iş kurallarıdır; evrensel veya
ölçümlerle optimize edilmiş segmentasyon eşikleri değildir.

## 2. Endpoint

GET /api/analytics/customers/rfm

## 3. Sorgu Parametreleri

| Parametre    | Tip     | Zorunlu | Varsayılan | Açıklama                        |
| ------------ | ------- | ------- | ---------- | ------------------------------- |
| analysisDate | date    | Evet    | Yok        | Hariç analiz sınırı; YYYY-MM-DD |
| startDate    | date    | Hayır   | Yok        | Dahil gözlem başlangıcı         |
| limit        | integer | Hayır   | 100        | 1–1000 arasında sonuç satırı    |

Tarihler Europe/Istanbul saat dilimindeki takvim tarihleridir.

Örnek:

```text
GET /api/analytics/customers/rfm?analysisDate=2026-04-01
```

Bu istek 1 Nisan 2026 00.00 İstanbul saatinden önce tamamlanan
bütün uygun siparişleri kapsar.

startDate verilmezse analiz tarihinden önceki tüm geçmiş kullanılır.

## 4. Doğrulama Kuralları

- analysisDate zorunludur.
- Tarihler tam YYYY-MM-DD biçiminde olmalıdır.
- Saat veya UTC offset içeren tarihler reddedilir.
- startDate verilirse analysisDate değerinden küçük olmalıdır.
- Bu endpoint'te 366 günlük gözlem aralığı sınırı yoktur.
- limit yalnızca ASCII rakamlardan oluşmalı ve 1–1000 aralığında olmalıdır.
- Gönderilen isteğe bağlı parametreler boş olamaz.
- Aynı tanınan parametrenin tekrar gönderilmesi reddedilir.
- Tanınmayan sorgu parametreleri yok sayılır.
- Parametre değerleri otomatik kırpılmaz.
- Parametreler arası tarih sırası hatası analysisDate altında gösterilir.
- Geçersiz istek HTTP 400 döndürür.

Sonuç limiti, taranan verinin büyüklüğünü sınırlamaz.
İlk sürüm için performans garantisi verilmez.

## 5. Hesaplama Kuralları

### Sipariş Kapsamı

- Yalnızca status = completed siparişler dahil edilir.
- Tarih filtresi completed_at üzerinden uygulanır.
- analysisDate yerel gece yarısı hariç sınırdır.
- startDate verilmişse yerel gece yarısı dahil sınırdır.
- Üç metrik de aynı gözlem aralığından hesaplanır.
- Gözlem aralığında tamamlanmış siparişi olmayan müşteriler dışlanır.
- Pending ve cancelled siparişler hesaba katılmaz.
- REF- kodlarına özel filtre uygulanmaz.

### Recency

```text
analysisDate - son uygun siparişin İstanbul yerel tarihi
```

İki takvim tarihi arasındaki gün farkıdır; geçen saatlerin
24'e bölünüp yuvarlanması değildir.

Analiz sınırı hariç olduğu için uygun siparişin yerel tarihi
analysisDate değerinden önce olur; recency en az 1'dir.

### Frequency

Müşterinin gözlem aralığındaki farklı tamamlanmış sipariş sayısıdır.

Çok kalemli sipariş yalnızca bir kez sayılır.

### Monetary

Uygun sipariş kalemlerinin aşağıdaki değerlerinin toplamıdır:

```text
quantity * unit_price - discount_amount
```

- Satış anındaki fiyat kullanılır.
- Güncel ürün fiyatı kullanılmaz.
- Sıfır gelirli tamamlanmış sipariş frequency ve recency'ye dahil edilir.
- Monetary sıfır olabilir.
- Para birimi TRY olur.

## 6. Skor Eşikleri

Her metrik 1–5 arasında skor alır.

### Recency Skoru

Daha yakın tarihli alışveriş daha yüksek skor alır.

| Recency (gün) | Skor |
| ------------- | ---: |
| 1–30          |    5 |
| 31–60         |    4 |
| 61–90         |    3 |
| 91–180        |    2 |
| 181 ve üzeri  |    1 |

### Frequency Skoru

| Sipariş sayısı | Skor |
| -------------- | ---: |
| 1              |    1 |
| 2–3            |    2 |
| 4–5            |    3 |
| 6–9            |    4 |
| 10 ve üzeri    |    5 |

### Monetary Skoru

Gelir aralıkları TRY cinsindedir.
Alt sınır dahil, üst sınır hariçtir.

| Monetary      | Skor |
| ------------- | ---: |
| 0–100         |    1 |
| 100–500       |    2 |
| 500–1000      |    3 |
| 1000–5000     |    4 |
| 5000 ve üzeri |    5 |

Örneğin 100 TRY skor 2, 500 TRY skor 3 alır.

### Birleşik RFM Kodu

R, F ve M skorları sırasıyla birleştirilir.

Örnek: R=4, F=2, M=2 → "422".

Bu alan string'dir; sayısal büyüklüğüne göre sıralama yapılmaz.

## 7. Segment Kuralları

Kurallar aşağıdaki sırayla değerlendirilir.
İlk eşleşen segment kullanılır.

| Öncelik | Segment         | Koşul                    |
| ------- | --------------- | ------------------------ |
| 1       | champions       | R >= 4, F >= 4 ve M >= 4 |
| 2       | loyal           | R >= 3 ve F >= 3         |
| 3       | new_customers   | R = 5 ve F = 1           |
| 4       | promising       | R >= 4 ve F <= 2         |
| 5       | at_risk         | R <= 2 ve F >= 3         |
| 6       | hibernating     | R <= 2                   |
| 7       | needs_attention | Diğer bütün müşteriler   |

R, F ve M ham değerleri değil ilgili skorları ifade eder.

Sabit eşikler nedeniyle aynı metrikler aynı skor ve segmenti üretir.
Diğer müşterilerin eklenmesi mevcut müşterinin skorunu değiştirmez.
Küçük veri kümeleri için de aynı kurallar uygulanır.

Skorlama ve segmentasyon sürümü: fixed-v1.

Eşik veya segment kuralları değiştirildiğinde sürüm bilgisi de
güncellenmeli ve dokümantasyon/testler birlikte değiştirilmelidir.

## 8. Sıralama ve Limit

- Monetary azalan sıralanır.
- Eşit monetary değerlerinde frequency azalan sıralanır.
- Eşitlik devam ederse recency artan sıralanır.
- Son eşitlik müşteri kimliği artan sıralanarak çözülür.
- limit sıralamadan sonra uygulanır.
- Segmentler yalnızca dönen müşteri listesi için değil,
  uygun müşterilerin her biri için aynı kuralla hesaplanır.
- İlk sürümde sayfalama ve toplam müşteri sayısı alanı bulunmaz.

## 9. Başarılı Yanıt

HTTP 200, application/json.

| Alan                   | Tip              | Açıklama                         |
| ---------------------- | ---------------- | -------------------------------- |
| analysisDate           | string           | Hariç analiz tarihi              |
| startDate              | string veya null | Dahil gözlem başlangıcı          |
| limit                  | integer          | Kullanılan satır limiti          |
| timeZone               | string           | Europe/Istanbul                  |
| currency               | string           | TRY                              |
| scoringVersion         | string           | fixed-v1                         |
| items                  | array            | Sıralı müşteri sonuçları         |
| items[].customerId     | integer          | Müşteri kimliği                  |
| items[].customerCode   | string           | Müşteri kodu                     |
| items[].recencyDays    | integer          | Son uygun alışverişten geçen gün |
| items[].frequency      | integer          | Uygun sipariş sayısı             |
| items[].monetary       | number           | Toplam ürün satış geliri         |
| items[].recencyScore   | integer          | R skoru                          |
| items[].frequencyScore | integer          | F skoru                          |
| items[].monetaryScore  | integer          | M skoru                          |
| items[].rfmCode        | string           | Birleşik skor                    |
| items[].segment        | string           | Segment kodu                     |

C# tarafında customerId ve frequency için long,
monetary için decimal; gün ve skor alanları için int kullanılır.

JSON'da 375 ve 375.00 aynı sayısal değeri ifade eder.

### Referans Veriyle Beklenen Sonuç

İstek:

```text
GET /api/analytics/customers/rfm?analysisDate=2026-04-01
```

Yalnızca referans veri bulunan veritabanında:

| Müşteri  | Recency | Frequency | Monetary |   R |   F |   M | Kod | Segment   |
| -------- | ------: | --------: | -------: | --: | --: | --: | --- | --------- |
| REF-C001 |      59 |         2 |   375.00 |   4 |   2 |   2 | 422 | promising |
| REF-C002 |      27 |         2 |   180.00 |   5 |   2 |   2 | 522 | promising |
| REF-C003 |      45 |         1 |    95.00 |   4 |   1 |   1 | 411 | promising |

REF-C004 siparişi olmadığı için listelenmez.
customerId değerleri sabit kabul edilmez.

### Gözlem Aralığı Örneği

```text
GET /api/analytics/customers/rfm?analysisDate=2026-04-01&startDate=2026-02-01
```

| Müşteri  | Recency | Frequency | Monetary | Kod | Segment       |
| -------- | ------: | --------: | -------: | --- | ------------- |
| REF-C001 |      59 |         1 |   170.00 | 412 | promising     |
| REF-C002 |      27 |         1 |   130.00 | 512 | new_customers |
| REF-C003 |      45 |         1 |    95.00 | 411 | promising     |

## 10. Boş Sonuç

Gözlem aralığında uygun sipariş yoksa HTTP 200 döner.

```json
{
  "analysisDate": "2026-01-01",
  "startDate": null,
  "limit": 100,
  "timeZone": "Europe/Istanbul",
  "currency": "TRY",
  "scoringVersion": "fixed-v1",
  "items": []
}
```

## 11. Hata Yanıtları

### HTTP 400

Content-Type: application/problem+json

```json
{
  "type": "about:blank",
  "title": "İstek parametreleri geçersiz.",
  "status": 400,
  "errors": {
    "analysisDate": ["analysisDate, startDate değerinden sonra olmalıdır."]
  }
}
```

### HTTP 500

Content-Type: application/problem+json

```json
{
  "type": "about:blank",
  "title": "İşlem sırasında beklenmeyen bir hata oluştu.",
  "status": 500
}
```

SQL, bağlantı bilgileri, parola ve stack trace yanıtta bulunmaz.

## 12. Uygulama ve Toplu Test Planı

- Parametreli RFM sorgusunu Dapper ile uygula.
- Ham metrikleri repository'den getir.
- Skor ve segmentleri Application katmanında hesapla.
- Sonuç limitini ham metriklerin kararlı sıralamasından sonra uygula.
- CancellationToken bilgisini veri erişimine aktar.
- Referans verinin tüm geçmiş ve filtreli sonuçlarını doğrula.
- Başlangıç dahil, analiz tarihi hariç sınırlarını doğrula.
- İstanbul saat diliminde tarih farkını doğrula.
- Çok kalemli siparişlerin frequency değerini artırmadığını doğrula.
- Sıfır gelirli siparişleri ve alışveriş yapmayan müşterileri doğrula.
- Skor eşiklerinin sınır değerlerini unit testlerle doğrula.
- Segment önceliklerini unit testlerle doğrula.
- Limit, sıralama, boş sonuç ve referans dışı müşterileri doğrula.
- HTTP parametre ve güvenli hata yanıtlarını doğrula.

Testler kod tamamlandıktan sonra toplu olarak hazırlanacaktır.
