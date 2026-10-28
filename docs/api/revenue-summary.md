# Gelir Özeti API Sözleşmesi

Durum: Uygulandı; yerel HTTP ve 16 hedefli kontrol doğrulaması tamamlandı.

Karar: `docs/architecture/adr/0006-revenue-summary-freshness.md`; Issue #39.

## İstek

```http
GET /api/analytics/revenue/summary?startDate=2025-01-01&endDate=2025-02-01&interval=monthly
```

| Parametre | Kural |
| --- | --- |
| startDate | Zorunlu; tam yyyy-MM-dd; dahil |
| endDate | Zorunlu; tam yyyy-MM-dd; hariç ve başlangıçtan sonra |
| interval | Zorunlu; daily veya monthly; büyük/küçük harfe duyarlı |

Aralık en fazla 366 gündür. Boş, yinelenen ve geçersiz parametreler mevcut
RevenueRequestParser kurallarıyla HTTP 400 üretir. Bilinmeyen parametreler
mevcut gelir endpoint'inde olduğu gibi yok sayılır. Para birimi TRY ve saat
dilimi Europe/Istanbul sabittir. Günlük özetler tarih filtresinden sonra
dönemlere toplanır; kısmi ay isteği tüm ayın tutarını döndürmez.

## Başarılı Yanıt

Aşağıdaki yanıt planlanan JSON biçimidir; snapshot zamanları ve sürümü
temsili değerlerdir. Dönem tutarı medium referans verisinden alınmıştır.

```json
{
  "startDate": "2025-01-01",
  "endDate": "2025-02-01",
  "interval": "monthly",
  "timeZone": "Europe/Istanbul",
  "currency": "TRY",
  "dataSource": "materialized",
  "snapshot": {
    "version": 1,
    "refreshStartedAtUtc": "2026-10-28T13:24:26Z",
    "refreshedAtUtc": "2026-10-28T13:24:27Z",
    "ageSeconds": 60,
    "isStale": false
  },
  "periods": [
    {
      "periodStart": "2025-01-01",
      "revenue": 22675606.92,
      "orderCount": 6624
    }
  ]
}
```

Bu örnekte API saati 2026-10-28T13:25:26Z kabul edilmiştir.

| Alan | Anlam |
| --- | --- |
| dataSource | materialized; yanıtın önceden hesaplanmış kaynaktan geldiğini belirtir |
| snapshot.version | Başarıyla yayımlanmış özet sürümü; pozitif tam sayı |
| refreshStartedAtUtc | Son başarılı yenileme denemesinin başlangıcı; ISO 8601 UTC |
| refreshedAtUtc | Aynı başarılı yenilemede REFRESH sonrasındaki kayıt zamanı; ISO 8601 UTC |
| ageSeconds | Yenileme başlangıcından bu yana geçen, negatif olmayan tam saniye |
| isStale | Yenileme başlangıcından beri geçen süre yapılandırılan eşiğe ulaştı mı? |

Güncellik metadata'sı tüm özet içindir; istenen dönemin son sipariş zamanını
göstermez. Sonradan eklenen geçmiş sipariş ve düzeltmeler de yenileme gerektirir.
API saati mevcut TimeProvider üzerinden alınır. Saat geri kaymışsa yaş sıfıra
sınırlandırılır; kaynak sistemin zaman doğruluğu bu alanla garanti edilmez.

## Durumlar

| Durum | HTTP | Yanıt |
| --- | ---: | --- |
| Hazır ve eşikten genç snapshot | 200 | periods ve isStale=false |
| Hazır fakat eşiğe ulaşmış snapshot | 200 | Aynı snapshot verisi, isStale=true |
| Başarılı snapshot var; istenen dönemde satış yok | 200 | Takvim dönemleri ve sıfır tutar/sipariş sayıları |
| Hiç başarılı snapshot yok | 503 | application/problem+json; code=revenue_summary_not_ready |
| Geçersiz istek | 400 | Mevcut gelir endpoint'iyle aynı ValidationProblem yapısı |
| Beklenmeyen erişim/işlem hatası | 500 | Mevcut güvenli ProblemDetails biçimi |

Yenileme devam ederken önceki başarılı snapshot okunur. Hazır bir snapshot
hiç oluşmadıysa yenileme sırasında da 503 davranışı geçerlidir.
Başarısız yenileme son başarılı sürümü ve zamanlarını ilerletmez.
HTTP 200 bir yenileme denemesinin başarılı olduğu veya kaynakla anlık eşitlik
olduğu anlamına gelmez; istemci snapshot alanlarını kullanır.

## Hazır Değil Yanıtı

```json
{
  "type": "about:blank",
  "title": "Gelir özeti henüz hazır değil.",
  "status": 503,
  "code": "revenue_summary_not_ready"
}
```

Bu durum başarılı boş sonuç yerine kullanılamaz. Migration eksikliği veya
veritabanı bağlantı hatası normal hazırlık durumu sayılmaz; güvenli 500 yoluna
gider. Geçersiz parametreler snapshot sorgulanmadan önce 400 ile reddedilir.

## İstemci ve İşletim Davranışı

İstemci eskilik bilgisini gösterebilir veya canlı hesaplama için ayrı
`/api/analytics/revenue` isteği yapabilir. Özet endpoint'i bu geçişi otomatik
yapmaz. GET veri yenilemez; yenileme manuel runner veya etkin worker görevidir.
Eskilik eşiği RevenueSummary:MaxSnapshotAge ayarından alınır (varsayılan 00:15:00).
Pozitif süre başlangıçta doğrulanır. Ortam değişkeniyle değiştirmek için
RevenueSummary__MaxSnapshotAge kullanılabilir. Arka plan yenileme #42 kapsamındadır.

Tutarlar JSON sayısı, sipariş sayıları JSON tam sayısıdır. PeriodStart sırası
artan tarihtir. Özet metadata'sı ile periods aynı yayımlanmış sürüme ait olmalıdır.
