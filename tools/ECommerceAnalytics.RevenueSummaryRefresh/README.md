# Revenue Summary Refresh Runner

M11 / Issue #40. Migration 0004 uygulandıktan sonra günlük gelir özetini
ortak C# servisi üzerinden doldurur ve başarılı snapshot metadata'sını yayımlar.

## Derleme

```powershell
dotnet sln ECommerceAnalytics.slnx add tools/ECommerceAnalytics.RevenueSummaryRefresh/ECommerceAnalytics.RevenueSummaryRefresh.csproj --solution-folder tools
dotnet build tools/ECommerceAnalytics.RevenueSummaryRefresh -c Release
```

## Çalıştırma

`ConnectionStrings__AnalyticsDb` aynı terminalde tanımlı olmalıdır.
Uygulama host/port/kullanıcı/parolayı bu değerden alır; Database alanını
zorunlu --database parametresiyle açıkça seçer. Bağlantı metni yazdırılmaz.

```powershell
dotnet run --project tools/ECommerceAnalytics.RevenueSummaryRefresh -c Release --no-build -- --database ecommerce_analytics_benchmark
$LASTEXITCODE
```

İlk başarı `mode=InitialFill`, sürüm 1 üretir. Sonraki başarı
`mode=Concurrent` ile sürümü bir artırır. Geliştirme ve test hedefleri de
aynı komutun database parametresiyle ayrı seçilir. Bu araç yerel projenin
bu üç hedef adıyla sınırlıdır; ortak servis veritabanı adını sınırlamaz.

| Çıkış kodu | Anlam |
| --- | --- |
| 0 | Yenileme commit edildi; JSON sonuç yazıldı |
| 2 | Başka yenileyici kilidi tutuyor; işlem atlandı |
| 1 | Geçersiz ayar, timeout veya işlem hatası |
| 130 | Ctrl+C ile iptal |

`--timeout-seconds` varsayılan 120; CLI'da 1–86400 aralığı kabul edilir.
Bağlantı açma ve SQL işlemlerine ortak cancellation token iletilir.
Npgsql komut timeout'u 0'dır; toplam deneme süresini bu token sınırlar.
Npgsql bağlantısının kendi bağlantı kurma sınırı ayrıca geçerlidir.

`operationElapsedMs`, bağlantı açma, kilit/durum okuma, REFRESH, metadata yazımı
ve commit dahil istemci işlem süresidir. #38'in yalnızca sunucu içi REFRESH
veya EXPLAIN Execution Time değerleriyle doğrudan aynı ölçü değildir.

## Transaction ve Kilit

Servis her çağrıda bir bağlantı/transaction kullanır. Sabit iki-int advisory
transaction lock anahtarı: `(0x45415253, 1)`; RevenueSummaryRefresher sabitlerinde
tanımlıdır. Manuel runner ve gelecekteki worker aynı servisi kullanır.
Kilidi alamayan çağrı REFRESH veya başarılı metadata güncellemesi yapmaz.

İlk doldurma normal, hazır görünümde sonraki yenileme CONCURRENTLY yolunu
kullanır. REFRESH ile durum tablosunun sürüm/zaman güncellemesi aynı
transaction'da commit edilir. Commit edilmemiş transaction, async dispose
sırasında geri alınır. Hata sonrası saklama durumu SQL 0004 doğrulamasıyla
incelenebilir; doğrudan REFRESH başarılı metadata'yı güncellemez.

Bu paket servis ve runner kaynağıdır. İlk/ikinci çalıştırma, iptal/timeout,
rollback ve kilit davranışlarının gerçek PostgreSQL doğrulaması tamamlanmadan
Issue #40 tamamlanmış sayılmaz. API endpoint'i ve worker sonraki görevlerdir.

Kaynaklar:
[Npgsql işlemler](https://www.npgsql.org/doc/basic-usage.html),
[Npgsql transaction](https://www.npgsql.org/doc/api/Npgsql.NpgsqlTransaction.html),
[PostgreSQL REFRESH](https://www.postgresql.org/docs/18/sql-refreshmaterializedview.html).
