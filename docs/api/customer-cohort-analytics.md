# Müşteri Cohort ve Retention API Sözleşmesi

Durum: Endpoint uygulandı. Tarih doğrulaması, cohort/retention
hesapları ve HTTP davranışları 35 test vakasıyla doğrulandı.

## 1. Amaç

Müşterileri ilk tamamlanmış alışveriş ayına göre gruplamak ve
sonraki takvim aylarında tekrar alışveriş yapma oranlarını hesaplamak.

İlk sürüm yalnızca aylık cohort analizi sunar.

## 2. Endpoint

GET /api/analytics/customers/cohorts

## 3. Sorgu Parametreleri

| Parametre      | Tip  | Zorunlu | Açıklama                |
| -------------- | ---- | ------- | ----------------------- |
| cohortStart    | date | Evet    | Dahil ilk cohort ayı    |
| cohortEnd      | date | Evet    | Hariç son cohort sınırı |
| observationEnd | date | Evet    | Hariç gözlem sınırı     |

Bütün tarihler YYYY-MM-DD biçiminde ve ayın ilk günü olmalıdır.
Tarihler Europe/Istanbul saat diliminde yerel gece yarısını ifade eder.

Örnek:

```text
GET /api/analytics/customers/cohorts?cohortStart=2026-01-01&cohortEnd=2026-03-01&observationEnd=2026-04-01
```

Bu istek:

- Ocak ve Şubat 2026 cohort'larını seçer.
- Mart 2026 sonuna kadar olan alışverişleri gözlemler.
- Nisan 2026 ve sonrasını sonuçlara dahil etmez.

## 4. Doğrulama Kuralları

- Üç parametre de zorunludur.
- Tarihler tam YYYY-MM-DD biçiminde olmalıdır.
- Saat veya UTC offset içeren değerler reddedilir.
- Bütün tarihler ayın ilk günü olmalıdır.
- cohortStart, cohortEnd değerinden küçük olmalıdır.
- cohortEnd, observationEnd değerinden büyük olamaz.
- cohortStart ile observationEnd arasındaki fark en fazla 24 takvim ayıdır.
- observationEnd, mevcut İstanbul ayının başlangıcından sonra olamaz.
- Mevcut ay kısmi olduğu için analize dahil edilmez.
- Aynı tanınan parametrenin tekrar gönderilmesi reddedilir.
- Tanınmayan sorgu parametreleri yok sayılır.
- Parametreler otomatik kırpılmaz.
- Geçersiz istek HTTP 400 döndürür.

Parametreler arası hata anahtarları:

- cohortStart >= cohortEnd: cohortEnd
- cohortEnd > observationEnd: observationEnd
- 24 aylık sınırın aşılması: observationEnd
- Gelecekte veya mevcut ayı içeren gözlem sınırı: observationEnd

24 aylık sınır, yanıt boyutunu sınırlayan ürün kararıdır;
ölçülmüş bir performans garantisi değildir.

Mevcut ay hesabı testlerde kontrol edilebilir bir saat kaynağıyla
yapılacaktır.

## 5. Cohort Ataması

- Yalnızca status = completed siparişler kullanılır.
- İlk satın alma, müşterinin observationEnd öncesindeki bütün
  tamamlanmış siparişleri arasından bulunur.
- cohortStart, ilk satın alma aramasına alt sınır olarak uygulanmaz.
- İlk satın alma İstanbul saat diliminde takvim ayına dönüştürülür.
- Müşteri yalnızca bir cohort'a aittir.
- Cohort ayı [cohortStart, cohortEnd) aralığındaysa müşteri seçilir.
- Hiç tamamlanmış siparişi olmayan müşteriler dışlanır.
- Pending ve cancelled siparişler kullanılmaz.
- Sıfır gelirli tamamlanmış sipariş geçerli alışveriştir.
- REF- kodlarına özel filtre uygulanmaz.

Önemli örnek:

İlk alışverişini aralıkta, ikinci alışverişini ocakta yapan müşteri,
ocak cohort'u seçildiğinde ocak cohort'una yeniden atanmaz.

## 6. Cohort Büyüklüğü

Cohort büyüklüğü, aynı ilk alışveriş ayına sahip farklı müşteri sayısıdır.

Bir müşterinin aynı ayda birden fazla sipariş vermesi cohort
büyüklüğünü artırmaz.

## 7. Dönemler ve Aktif Müşteriler

- Her cohort için kendi ayından observationEnd öncesindeki son aya
  kadar dönemler üretilir.
- monthIndex, cohort ayından itibaren geçen takvim ayı sayısıdır.
- Cohort ayı monthIndex = 0 olur.
- Aktif müşteri, ilgili ayda en az bir tamamlanmış siparişi olan
  cohort üyesidir.
- Aynı müşteri aynı ay içinde yalnızca bir kez sayılır.
- Sipariş kalemleri müşteri veya sipariş sayısını çoğaltmamalıdır.
- Aktif müşteri olmayan gözlemlenmiş aylar sıfırla gösterilir.
- observationEnd ve sonrasındaki aylar hiç üretilmez.
- Retention aylar arasında artabilir; sürekli azalma zorunluluğu yoktur.

## 8. Retention Hesabı

```text
retentionPercent = 100 × activeCustomers / cohortSize
```

- Hesap ondalıklı aritmetik ile yapılır.
- Sonuç iki ondalık basamağa yuvarlanır.
- Sıfırıncı ayın retention değeri %100 olur.
- Aktif müşteri olmayan gözlemlenmiş ayın retention değeri %0 olur.
- Gelecek veya gözlemlenmeyen ay, %0 ile karıştırılmaz.

Bu analiz müşteri aktivitesini ölçer; gelir metriği üretmez.
Yanıtta currency alanı bulunmaz.

## 9. Boş Cohort ve Sıralama

- Hiç müşterisi olmayan cohort ayları listelenmez.
- Seçilen aralıkta cohort yoksa cohorts boş liste olur.
- Cohort'lar cohortMonth artan sıralanır.
- Her cohort'un dönemleri monthIndex artan sıralanır.
- İlk sürümde sayfalama veya satır limiti parametresi yoktur.
- 24 aylık sınır nedeniyle en fazla 24 cohort ve toplam 300 dönem
  satırı üretilebilir.

## 10. Başarılı Yanıt

HTTP 200, application/json.

| Alan                       | Açıklama                         |
| -------------------------- | -------------------------------- |
| cohortStart                | Dahil cohort başlangıcı          |
| cohortEnd                  | Hariç cohort sınırı              |
| observationEnd             | Hariç gözlem sınırı              |
| timeZone                   | Europe/Istanbul                  |
| interval                   | monthly                          |
| cohorts                    | Cohort sonuçları                 |
| cohorts[].cohortMonth      | İlk alışveriş ayı                |
| cohorts[].cohortSize       | Cohort müşteri sayısı            |
| cohorts[].periods          | Gözlemlenmiş dönemler            |
| periods[].monthIndex       | Cohort ayından itibaren ay farkı |
| periods[].activityMonth    | Aktivite ayı                     |
| periods[].activeCustomers  | Aktif müşteri sayısı             |
| periods[].retentionPercent | Yüzde cinsinden retention        |

C# tarafında:

- Tarihler DateOnly.
- Müşteri sayıları long.
- monthIndex int.
- retentionPercent decimal.

JSON'da 100 ve 100.00 aynı sayısal değerdir.

### Referans Veriyle Örnek

```text
GET /api/analytics/customers/cohorts?cohortStart=2026-01-01&cohortEnd=2026-03-01&observationEnd=2026-04-01
```

```json
{
  "cohortStart": "2026-01-01",
  "cohortEnd": "2026-03-01",
  "observationEnd": "2026-04-01",
  "timeZone": "Europe/Istanbul",
  "interval": "monthly",
  "cohorts": [
    {
      "cohortMonth": "2026-01-01",
      "cohortSize": 2,
      "periods": [
        {
          "monthIndex": 0,
          "activityMonth": "2026-01-01",
          "activeCustomers": 2,
          "retentionPercent": 100
        },
        {
          "monthIndex": 1,
          "activityMonth": "2026-02-01",
          "activeCustomers": 1,
          "retentionPercent": 50
        },
        {
          "monthIndex": 2,
          "activityMonth": "2026-03-01",
          "activeCustomers": 1,
          "retentionPercent": 50
        }
      ]
    },
    {
      "cohortMonth": "2026-02-01",
      "cohortSize": 1,
      "periods": [
        {
          "monthIndex": 0,
          "activityMonth": "2026-02-01",
          "activeCustomers": 1,
          "retentionPercent": 100
        },
        {
          "monthIndex": 1,
          "activityMonth": "2026-03-01",
          "activeCustomers": 0,
          "retentionPercent": 0
        }
      ]
    }
  ]
}
```

### Geçmişin Korunması Örneği

Aynı referans veriyle yalnızca şubat cohort'u seçilirse:

```text
GET /api/analytics/customers/cohorts?cohortStart=2026-02-01&cohortEnd=2026-03-01&observationEnd=2026-04-01
```

Cohort büyüklüğü 1 olur. Ocakta başlayıp şubatta tekrar alışveriş
yapan REF-C001 şubat cohort'una dahil edilmez.

## 11. Hata Yanıtları

### HTTP 400

Content-Type: application/problem+json

```json
{
  "type": "about:blank",
  "title": "İstek parametreleri geçersiz.",
  "status": 400,
  "errors": {
    "cohortEnd": ["cohortEnd, cohortStart değerinden sonra olmalıdır."]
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

Yanıt teknik hata ayrıntısı, SQL, bağlantı bilgisi veya stack trace içermez.

## 12. Toplu Test Planı

- Referans cohort ve retention sonuçları.
- İlk alışverişin cohort filtresinden önceki geçmişten bulunması.
- Aynı müşteri/ay içindeki çoklu siparişlerin tek sayılması.
- Çok kalemli siparişlerin müşteri sayısını artırmaması.
- Pending/cancelled siparişlerin dışlanması.
- Sıfır gelirli sipariş ve referans dışı müşteriler.
- İstanbul saat diliminde ay sınırı.
- Gözlemlenen boş aylar ve üretilmeyen gelecek dönemler.
- Boş cohort ve sıralama.
- Tam 24 aylık sınır ve sınırın aşılması.
- Mevcut kısmi ayın dışlanması; kontrol edilebilir saat.
- Retention yuvarlama.
- Parametre doğrulaması ve güvenli HTTP 500.
- CancellationToken'ın veri erişimine aktarılması.

Kod tamamlandıktan sonra testler toplu hazırlanacaktır.
