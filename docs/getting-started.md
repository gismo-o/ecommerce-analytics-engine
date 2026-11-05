# Yerel Kurulum ve Çalıştırma

Komutlar Windows PowerShell 5.1 veya PowerShell 7 için, proje kökünden verilmiştir.
Uygulamalar .NET 10; PostgreSQL Docker Compose üzerinden çalışır. Bu rehber
yerel geliştirme içindir; production deployment veya HTTPS yapılandırması değildir.

## 1. Ön Gereksinimler ve Kaynak

- Git.
- Docker Desktop, Linux containers ve Docker Compose.
- .NET SDK 10.0.402 veya `global.json` tarafından kabul edilen 10.0.4xx patch.
  `dotnet --info` ile seçilen SDK'yı görebilirsin.

Yeni klon için:

```powershell
git clone https://github.com/gismo-o/ecommerce-analytics-engine.git
cd ecommerce-analytics-engine
```

Repository private olduğu sürece klonlama için erişim gerekir.
Zaten klonladıysan mevcut proje klasörünü kullan; ikinci kez klonlama.

## 2. PostgreSQL

Docker Desktop'ı başlat. `.env` yoksa oluştur:

```powershell
if (-not (Test-Path -LiteralPath .env)) {
    Copy-Item .env.example .env
}
```

`.env` içindeki `POSTGRES_PASSWORD` örnek değerini yerel parolanla değiştir.
Varsayılan DB `ecommerce_analytics`, kullanıcı `ecommerce_dev`, port `5432`.
Gerçek `.env` dosyası Git dışında kalır.

```powershell
docker compose up -d --wait postgres
if ($LASTEXITCODE -ne 0) { throw "PostgreSQL baslatilamadi." }
docker compose ps
```

Compose portu yalnızca `127.0.0.1` üzerinde yayımlar. Veri `postgres_data`
volume'ünde kalır. Mevcut volume'ün kullanıcı/parolası, `.env` dosyasını sonradan
değiştirmekle güncellenmez; böyle bir uyuşmazlıkta verileri silmeden önce mevcut
yapılandırmayı incele.

## 3. API Terminalinde Bağlantı ve Build

API, Compose'un `.env` dosyasını kendiliğinden okumaz. Yardımcı komut çalışan
yerel Compose servisinden kullanıcı/parola/portu özel olarak okuyup yalnızca
bu terminalin `ConnectionStrings__AnalyticsDb` değişkenini ayarlar.
Bağlantı dizesini yazdırmaz, dosyaya kaydetmez ve SQL çalıştırmaz.
Hedefi sabit olarak `ecommerce_analytics`tir; test/benchmark hedefi kabul etmez.
Çıktısındaki kullanıcı adı sonraki yerel psql komutları içindir.

```powershell
$postgresUser = .\scripts\set-local-dev-connection.ps1

dotnet build ECommerceAnalytics.slnx -c Release
if ($LASTEXITCODE -ne 0) { throw "Build basarisiz." }
```

Çalışan API veya Dashboard dosyaları Windows'ta kilitleyebilir. Yeniden build
gerekiyorsa ilgili terminalde önce Ctrl+C kullan. Yeni API terminali açtığında
bağlantı komutunu tekrar çalıştır; kullanıcı/makine environment'ı değişmez.

## 4. Migration

Aynı terminalde:

```powershell
& {
    $ErrorActionPreference = "Stop"
    dotnet run --project src/ECommerceAnalytics.Migrations -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Migration basarisiz." }

    dotnet run --project src/ECommerceAnalytics.Migrations -c Release --no-build -- --check
    if ($LASTEXITCODE -ne 0) { throw "Migration kontrolu basarisiz." }
}
```

Runner `database/migrations/` altındaki gömülü SQL dosyalarını uygular; kayıtlar
`public.schema_versions` tablosundadır. Uygulanmış migration'ları değiştirme.
`--check` yazma yapmaz: 0 güncel, 2 bekleyen migration, 1 hata anlamına gelir.
Bu rehberin baseline'ında 0001–0004 migration'ları bulunur.

## 5. İsteğe Bağlı Referans Demo Verisi

Demo sayılarının görünmesi için referans veri gerekir. Bu adım mevcut REF
kayıtlarını transaction içinde silip yeniden oluşturur; kimlikler değişebilir.
Diğer verileri topluca silmez. REF kayıtlarına dışarıdan ilişki eklenmişse seed
kısıt hatasıyla geri alınır. Hedef yalnızca yerel `ecommerce_analytics`tir.

Aşağıdaki bloğu **referans demoyu yüklemek istediğinde** çalıştır:

```powershell
& {
    $ErrorActionPreference = "Stop"
    $savedConsole = [Console]::OutputEncoding
    $savedOutput = $OutputEncoding
    try {
        $OutputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = $OutputEncoding
        $seed = Get-Content -LiteralPath database/seeds/0001_reference_dataset.sql `
            -Raw -Encoding UTF8 -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace($seed)) { throw "Seed dosyasi bos." }
        $guard = @'
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics' THEN
        RAISE EXCEPTION 'Local demo seed requires ecommerce_analytics.';
    END IF;
END;
$$;
'@
        ($guard + "`n" + $seed) | docker compose exec -T postgres psql `
            -X -v ON_ERROR_STOP=1 -P pager=off -U $postgresUser -d ecommerce_analytics
        if ($LASTEXITCODE -ne 0) { throw "Referans seed basarisiz." }
    }
    finally {
        [Console]::OutputEncoding = $savedConsole
        $OutputEncoding = $savedOutput
    }
}
```

Beklenen sonuç: `7 orders, 11 items, 5 completed orders, 650 TRY, 14 units`,
COMMIT ve hata olmaması. Analitikler yalnızca REF kayıtlarını filtrelemez;
başka verilerin varsa ekrandaki toplamlar demo tablosundan farklı olabilir.

## 6. Materialized Gelir Özetini Doldurma

Dashboard'un canlı gelir ekranı bu adımı gerektirmez; summary endpoint'ini
göstermek için aynı terminalde ortak refresh CLI'sını kullan:

```powershell
dotnet run --project tools/ECommerceAnalytics.RevenueSummaryRefresh `
    -c Release --no-build -- --database ecommerce_analytics --timeout-seconds 30
if ($LASTEXITCODE -ne 0) { throw "Summary refresh basarisiz veya atlandi." }
```

İlk doldurmada InitialFill, sonraki başarılı yenilemede Concurrent modu görülebilir.
Doğrudan SQL REFRESH, snapshot metadata akışının yerine kullanılmaz.
Worker varsayılan olarak kapalı; normal demo için açmak zorunlu değildir.

## 7. API'yi Başlatma — Terminal 1

Bağlantı ayarladığın terminalde:

```powershell
dotnet run --project src/ECommerceAnalytics.Api -c Release --no-build --launch-profile http
```

Bu terminal açık kalmalı. Beklenen adres `http://localhost:5156`.
Başka bir terminal/tarayıcıdan `http://localhost:5156/health/ready` adresini aç:
HTTP 200 ve `{"status":"healthy"}` beklenir. `/health/live`, veritabanını
doğrulayan readiness kontrolünden ayrı olarak API canlılığını bildirir.

## 8. Dashboard'u Başlatma — Terminal 2

Aynı proje kökünde ikinci terminal aç:

```powershell
$env:AnalyticsApi__BaseUrl = "http://localhost:5156/"
dotnet run --project src/ECommerceAnalytics.Dashboard -c Release --no-build --launch-profile http
```

`http://localhost:5080` adresini aç. Dashboard veritabanına doğrudan bağlanmaz;
sunucu tarafındaki HTTP istemcisiyle API'yi çağırır. API, Dashboard ve PostgreSQL
birlikte çalışır durumda kalmalıdır. `--no-build`, 3. adımda tamamlanan Release
build'i kullanır; kaynak değiştiyse uygulamaları durdurup yeniden build et.

## 9. Testler

Demo sırasında tam test paketini yeniden çalıştırmak gerekmez. Kod değişikliği
doğrulaması gerektiğinde uygulamaları durdurup:

```powershell
.\scripts\verify-project.ps1
```

Bu komut yalnızca `ecommerce_analytics_tests` veritabanını hazırlar ve kullanır.
Test DB bağlantısını kendisi bulur; dev AnalyticsDb ayarını işlem sonunda geri
yükler. SQL kontrolleri, unit ve integration testleri ile TRX/özet üretir.
[Test/CI rehberi](operations/test-and-ci.md) ayrıntıları ve prepare-only modunu açıklar.
Eski `scripts/test-database.ps1` geliştirme DB'sine bağlı ayrı bir yardımcıdır;
yeni test DB/CI komutunun yerine kullanılmaz.

| Veritabanı | Kullanım |
| --- | --- |
| `ecommerce_analytics` | Yerel API/Dashboard ve isteğe bağlı REF demo |
| `ecommerce_analytics_tests` | Otomatik SQL/.NET testleri; sadece test verisi |
| `ecommerce_analytics_benchmark` | Sentetik performans deneyleri; normal demo için gerekli değil |

## Sorun Giderme ve Durdurma

| Belirti | İlk kontrol |
| --- | --- |
| Eksik AnalyticsDb ayarı | API terminalinde `set-local-dev-connection.ps1` çalıştı mı? |
| Veriler alınamadı / HTTP 500 | API terminalindeki hata ve `/health/ready`; Dashboard logu tek başına SQL nedenini göstermez |
| API'ye bağlantı kurulamıyor | API çalışıyor mu; BaseUrl, port ve protokol eşleşiyor mu? |
| MSB3021 / MSB3027 | Çalışan API/Dashboard'u Ctrl+C ile durdurup build et |
| Summary HTTP 503 | Migration 0004 ve başarılı ortak refresh; canlı gelir endpoint'i ayrıdır |
| Snapshot `isStale=true` | Son refresh zamanı ve MaxSnapshotAge; gerekirse CLI ile yenile |
| HTTP profilde HTTPS port uyarısı | Yerel HTTP profilinin adresini kullan; bu uyarı tek başına DB hatası değildir |
| Demo sayıları farklı | Tarih/filtreler ve dev DB'deki referans dışı veriler |

Uygulama terminallerinde Ctrl+C ile API/Dashboard'u durdur.
`docker compose down`, container'ı durdurur/kaldırır; named volume korunur.
`down -v` veriyi siler ve bu rehberin normal adımı değildir.
