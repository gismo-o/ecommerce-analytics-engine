# Gelir Özeti Yenilemesini İşletme

M11 / Issue #42. API sözleşmesi: docs/api/revenue-summary.md.
Ortak yenileme servisi ve manuel runner #40; summary endpoint'i #41 kapsamındadır.

## Çalışma Biçimi

Worker API sürecinde BackgroundService olarak çalışır. RefreshEnabled varsayılan
false. Etkinse ilk denemeyi başlangıçta yapar; her deneme ve scope temizliği
tamamlandıktan sonra RefreshInterval kadar bekler. Aynı worker bir önceki deneme
bitmeden yenisini başlatmaz. Başarı, kilit nedeniyle atlama, timeout veya beklenmeyen
hata sonrasında bekleme uygulanır; arka arkaya hızlı retry yapılmaz.

API başlangıcı ilk yenilemenin tamamlanmasını beklemez. Hazır snapshot varsa
yenileme sürerken önceki snapshot sunulur. Hiç başarılı snapshot yoksa summary
endpoint'i 503 döndürür; worker başarısından sonra hazır hale gelir.

Manuel runner ve worker aynı IRevenueSummaryRefresher/RevenueSummaryRefresher
servisini kullanır. Aynı DB'de try-advisory transaction lock anahtarı
(0x45415253, 1) ile yalnızca bir yenileyici çalışır. Kilidi alamayan deneme
SkippedAlreadyRunning döner ve normal aralığını bekler.

Testing ortamında RefreshEnabled=true gönderilmiş olsa da worker çalışmaz.
Test factory'nin ortamı Testing olmalıdır. Üretim/geliştirme ayarları çalışma
başlangıcında okunur; bu sürümde ayar değişikliği uygulamayı yeniden başlatmayı gerektirir.

## Ayarlar

| Ayar | Varsayılan | Anlam |
| --- | --- | --- |
| RevenueSummary:RefreshEnabled | false | Worker'ı açıkça etkinleştirir |
| RevenueSummary:RefreshInterval | 00:05:00 | Tamamlanan denemeden sonraki bekleme |
| RevenueSummary:MaxSnapshotAge | 00:15:00 | API'nin eskilik eşiği |
| RevenueSummary:RefreshTimeout | 00:02:00 | Ortak servise verilen deneme süresi sınırı |

Tüm süreler pozitif olmalıdır. Interval ve timeout, kullanılan .NET timer
aralığına uygun olarak en fazla 4294967294 milisaniye olabilir. Geçersiz ayarlar
başlangıç doğrulamasında reddedilir. Bu başlangıç değerleri bir üretim SLA'sı değildir.
Worker devre dışı olsa da yapılandırılan süreler doğrulanır.

## Manuel İlk Doldurma

Migration 0004 uygulanmış ve bağlantı değişkeni tanımlı olmalıdır. Worker kapalıyken
ilk snapshot manuel runner ile üretilebilir. API'yi durdurduktan sonra proje kökünde:

```powershell
dotnet build tools/ECommerceAnalytics.RevenueSummaryRefresh -c Release

dotnet run --project tools/ECommerceAnalytics.RevenueSummaryRefresh -c Release --no-build -- --database ecommerce_analytics --timeout-seconds 120
```

Hedef açıkça seçilir. Başarı çıkış kodu 0, başka yenileyici nedeniyle atlama 2,
hata/timeout 1 ve kullanıcı iptali 130'dur. Runner yalnızca üç belgelenmiş yerel
hedef adını kabul eder. Bağlantı değişkenini veya parolayı rapora kopyalamayın.

İlk doldurma normal REFRESH, sonraki başarılar CONCURRENTLY kullanır.
REFRESH ve metadata tek transaction'da yayımlanır. Normal işletimde doğrudan
SQL REFRESH çalıştırmayın; böyle bir işlem metadata'yı birlikte ilerletmez.

## Worker'ı Yerel Ortamda Etkinleştirme

API çalışıyorsa önce Ctrl+C ile durdurun. Daha önce çalışan
ConnectionStrings__AnalyticsDb değişkeninin tanımlı olduğu terminalde:

```powershell
$env:RevenueSummary__RefreshEnabled = "true"
$env:RevenueSummary__RefreshInterval = "00:00:10"
$env:RevenueSummary__MaxSnapshotAge = "00:00:30"
$env:RevenueSummary__RefreshTimeout = "00:00:20"

dotnet run --project src/ECommerceAnalytics.Api -c Release --no-build --launch-profile http
```

Bu kısa değerler yalnızca yerel gözlem içindir; appsettings.json varsayılanları
değişmez. API terminali açık kalır. Başka terminalden:

```powershell
Invoke-RestMethod -Uri "http://localhost:5156/api/analytics/revenue/summary?startDate=2026-01-01&endDate=2026-04-01&interval=monthly" |
    ConvertTo-Json -Depth 6
```

Başarılı yenilemelerde snapshot.version ve zamanlar ilerler; referans veriler
değişmediyse aylık tutarlar yine 255/265/130 ve sipariş sayıları 2/2/1 olur.
Bu beklenti geliştirme referans veritabanına aittir; benchmark için geçerli değildir.
isStale yaş ve eşik üzerinden hesaplanır; worker'ın etkin olması tek başına
isStale=false olacağını garanti etmez.

Gözlemden sonra Ctrl+C ile durdurun. Aynı terminalde yerel deneme ayarlarını kaldırın:

```powershell
Remove-Item Env:\RevenueSummary__RefreshEnabled -ErrorAction SilentlyContinue
Remove-Item Env:\RevenueSummary__RefreshInterval -ErrorAction SilentlyContinue
Remove-Item Env:\RevenueSummary__MaxSnapshotAge -ErrorAction SilentlyContinue
Remove-Item Env:\RevenueSummary__RefreshTimeout -ErrorAction SilentlyContinue
```

Worker artık appsettings.json içindeki kapalı varsayılana döner.

## Loglar ve Sorun Giderme

Kategori: ECommerceAnalytics.Api.Background.RevenueSummaryRefreshWorker.

| Event ID | Durum | Anlam |
| --- | --- | --- |
| 6200 | Disabled | Ayar kapalı veya ortam Testing |
| 6201 | Enabled | Worker denemelere başlayacak |
| 6202 | Succeeded | Başarılı sürüm, mod, zamanlar ve süre |
| 6203 | SkippedAlreadyRunning | Başka yenileyici aynı DB kilidini tutuyor |
| 6204 | TimedOut | Ortak servisin süre sınırı doldu; sonraki aralıkta denenecek |
| 6205 | Failed | Beklenmeyen hata; sunucu logu incelenmeli |
| 6206 | Cancelled | Host kapanışı aktif işe veya beklemeye iletildi |

6200/TestingEnvironment: otomatik testler için beklenen davranış.
6203: bekleyen bir iş kuyruğu oluşturulmaz; diğer runner/instance loguna bakın.
6204: DB yükünü ve RefreshTimeout ayarını inceleyin. Otomatik sık retry eklemeyin.
6205: PostgreSQL/Docker erişimini, bağlantı ayarını ve migration 0004'ü kontrol edin.
API 503: ilk başarılı yenileme henüz yok. Worker logu veya manuel komutla durumu inceleyin.
API 200/isStale=true: başarılı snapshot var ama eşik aşılmış; son başarılı zamanlara bakın.

Hata/timeout/caller iptali için atomik geri alma ve ortak DB kilidi #40'ta doğrulandı.
Worker'ın zamanlama/iptal ve gerçek işletim kontrolleri #42 tamamlanmadan ayrıca
yapılmalıdır; bu rehberin hazırlanmış olması çalışma kanıtı değildir.

## Teknik Dayanaklar

- https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/10.0/backgroundservice-executeasync-task
- https://learn.microsoft.com/en-us/dotnet/api/system.threading.tasks.task.delay?view=net-10.0
- docs/architecture/adr/0006-revenue-summary-freshness.md
