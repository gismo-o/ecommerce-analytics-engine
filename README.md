# E-Commerce Analytics Engine

C# ve ASP.NET Core ile geliştirilen, yüksek hacimli e-ticaret verileri üzerinde analitik sorgular ve performans optimizasyonları gerçekleştirmeyi hedefleyen backend projesi.

## Teknolojiler

- **Backend:** C#, .NET 10, ASP.NET Core Web API
- **Veritabanı:** PostgreSQL 18
- **Veri erişimi:** Dapper + Npgsql
- **Migration:** DbUp
- **Test:** xUnit
- **Altyapı:** Docker Compose; planlanan GitHub Actions

## Planlanan Özellikler

- Gelir ve satış analizleri
- Ürün ve kategori performansı
- RFM müşteri segmentasyonu
- Cohort analizi
- SQL Window Functions ve CTE
- Indexing, Partitioning ve Materialized Views
- Performans karşılaştırmaları ve benchmark testleri

## Proje Yapısı

| Klasör        | Açıklama                           |
| ------------- | ---------------------------------- |
| `src/`        | Backend uygulaması ve katmanlar    |
| `tests/`      | Unit ve integration test projeleri |
| `database/`   | SQL migration, seed ve sorgular    |
| `benchmarks/` | Performans testleri                |
| `docs/`       | Gereksinimler ve mimari kararlar   |

## Dokümantasyon

- [Gereksinimler](docs/requirements.md)
- [Mimari Genel Bakış](docs/architecture/overview.md)
- [Türkçe Mimari Rehberi](docs/tr/architecture-guide.md)
- [Mimari Kararlar](docs/architecture/adr/)
- [Veri Modeli ve Analitik Kurallar](docs/database/data-model.md)
- [Temel Veritabanı Doğrulaması](docs/verification/core-database-tables.md)
- [Referans Veri Kümesi](docs/database/reference-dataset.md)
- [Gelir Analizi API Sözleşmesi](docs/api/revenue-analytics.md)
- [Gelir Veri Erişimi Doğrulaması](docs/verification/revenue-data-access.md)
- [Gelir Analizi API Doğrulaması](docs/verification/revenue-api.md)
- [Ürün ve Kategori Analizi API Sözleşmeleri](docs/api/product-category-analytics.md)
- [Ürün ve Kategori Veri Erişimi Doğrulaması](docs/verification/product-category-data-access.md)
- [Ürün ve Kategori API Doğrulaması](docs/verification/product-category-api.md)
- [Müşteri RFM Analizi API Sözleşmesi](docs/api/customer-rfm-analytics.md)
- [Müşteri RFM Analizi Doğrulaması](docs/verification/customer-rfm-api.md)
- [Müşteri Cohort Analizi API Sözleşmesi](docs/api/customer-cohort-analytics.md)
- [Müşteri Cohort Analizi Doğrulaması](docs/verification/customer-cohort-api.md)

## Mevcut Durum

Proje geliştirme aşamasındadır.

Tamamlanan çalışmalar:

- Gereksinimler ve temel mimari kararlar belgelendi.
- Katmanlı .NET solution yapısı oluşturuldu.
- PostgreSQL 18, Docker Compose ile çalıştırıldı.
- Kalıcı volume ve PostgreSQL healthcheck yapılandırıldı.
- Container yeniden oluşturulduğunda verilerin korunduğu doğrulandı.
- API'nin environment variable üzerinden bağlantı ayarını okuması sağlandı.
- Eksik bağlantı ayarında açıklayıcı başlangıç hatası eklendi.
- Npgsql bağlantı altyapısı oluşturuldu.
- API üzerinden PostgreSQL'e bağlanılarak `SELECT 1` sorgusu doğrulandı.
- DbUp ile sürümlü SQL migration altyapısı oluşturuldu.
- Temel veri modeli ve beş ilişkisel tablo oluşturuldu. Seçili veri bütünlüğü kontrolleri ve yerel ortam smoke testi doğrulandı. Analitik API'ler ve performans optimizasyonları sonraki aşamalarda geliştirilecektir.
- Tekrarlanabilir referans veri kümesi oluşturuldu; kayıt sayıları ve aylık gelirler doğrulandı.
- Günlük ve aylık gelir API'si, parametre doğrulaması ve güvenli hata yanıtlarıyla uygulandı; 21 HTTP test vakasıyla doğrulandı.
- Ürün sıralaması ve kategori performansı API'leri uygulandı; 54 HTTP test vakasıyla doğrulandı.
- Müşteri RFM API'si ve fixed-v1 segmentasyonu uygulandı; 63 unit/integration test vakasıyla doğrulandı.
- Aylık müşteri cohort ve retention API'si uygulandı; 35 unit/integration test vakasıyla doğrulandı.

## Ön Gereksinimler

- .NET 10 SDK
- Docker Desktop ve Docker Compose
- Git

Aşağıdaki komutlar proje kök klasöründe PowerShell üzerinden çalıştırılmalıdır.

## Yerel Veritabanı Kurulumu

1. Docker Desktop'ı başlat.

2. Örnek environment dosyasını kopyala:

   ```powershell
   Copy-Item .env.example .env
   ```

   Mevcut bir `.env` dosyan varsa bu adımı atla.

3. `.env` dosyasındaki `POSTGRES_PASSWORD` değerini kendi yerel parolanla değiştir.

4. PostgreSQL'i başlat:

   ```powershell
   docker compose up -d --wait
   docker compose ps
   ```

   PostgreSQL servisinin `healthy` durumda olması beklenir.

### Varsayılan Bağlantı Ayarları

| Ayar     | Değer                              |
| -------- | ---------------------------------- |
| Host     | `localhost`                        |
| Port     | `5432`                             |
| Database | `ecommerce_analytics`              |
| User     | `ecommerce_dev`                    |
| Password | Yerel `.env` dosyasında tanımlanır |

### Veritabanını Durdurma

```powershell
docker compose down
```

Veriler kalıcı Docker volume içinde saklanır ve container yeniden oluşturulduğunda korunur.

**Dikkat:** `docker compose down -v` komutu volume'ü ve içindeki verileri de siler.

### Doğrulanan Kontroller

- PostgreSQL container'ı `healthy` durumuna geçti.
- SQL bağlantısı ve kayıt ekleme/okuma işlemleri başarılı oldu.
- Test kaydı, container kaldırılıp yeniden oluşturulduktan sonra korundu.
- Kontrol sonrasında geçici test tablosu kaldırıldı.

## API Yapılandırması

API, bağlantı dizesini `ConnectionStrings__AnalyticsDb` environment değişkeninden okur.

Docker Compose `.env` dosyasını otomatik okur; API ise bu dosyayı kendiliğinden okumaz. API için bağlantı ayarı ayrıca tanımlanmalıdır.

### API'yi Çalıştırma

Önce PostgreSQL'i başlat:

```powershell
docker compose up -d --wait
```

Aşağıdaki `YOUR_LOCAL_PASSWORD` değerini `.env` dosyandaki parolayla değiştir:

```powershell
$env:ConnectionStrings__AnalyticsDb = 'Host=localhost;Port=5432;Database=ecommerce_analytics;Username=ecommerce_dev;Password=YOUR_LOCAL_PASSWORD'
dotnet run --project src/ECommerceAnalytics.Api
```

Varsayılan kullanıcı, veritabanı veya port değerlerini değiştirdiysen bağlantı dizesini de buna göre düzenle.

Environment değişkeni mevcut terminal oturumu için geçerlidir. Yeni terminal açıldığında yeniden tanımlanmalıdır.

Gerçek parolaları ve bağlantı dizelerini kaynak koduna veya GitHub'a ekleme. `.env` Git takibinin dışında tutulur; `.env.example` yalnızca örnek değerleri içerir.

### Veritabanı Bağlantısını Doğrulama

API çalışırken terminalde gösterilen adres üzerinden `/dev/database-check` endpoint'ini aç.

Örnek:

```text
http://localhost:5156/dev/database-check
```

Port farklıysa terminaldeki `Now listening on` adresini kullan.

Beklenen yanıt:

```json
{
  "databaseConnected": true
}
```

Bu endpoint, Npgsql üzerinden PostgreSQL üzerinde `SELECT 1` sorgusunu çalıştırır. Yalnızca `Development` ortamında kullanılabilir.

Bağlantı altyapısı, uygulama boyunca paylaşılan bir `NpgsqlDataSource` üzerinden bağlantı havuzunu yönetir. Kullanılan bağlantılar işlem sonunda serbest bırakılır.

### Eksik Yapılandırma Kontrolü

API'yi `Ctrl+C` ile durdur. Ardından aynı terminalde:

```powershell
Remove-Item Env:\ConnectionStrings__AnalyticsDb
dotnet run --project src/ECommerceAnalytics.Api
```

Başka bir yapılandırma kaynağında da bağlantı ayarı tanımlı değilse uygulama şu hatayla durur:

```text
Veritabanı bağlantı ayarı eksik. ConnectionStrings__AnalyticsDb environment değişkenini tanımlayın.
```

Başlangıç kontrolü yalnızca bağlantı ayarının boş olmadığını doğrular. Gerçek veritabanı bağlantısı `/dev/database-check` çağrısında doğrulanır.

API'yi yeniden çalıştırmadan önce environment değişkenini tekrar tanımla.

## Derleme

```powershell
dotnet build
```

## SQL Migration Yönetimi

PostgreSQL şema değişiklikleri, API'den ayrı çalışan
`ECommerceAnalytics.Migrations` console projesiyle uygulanır.

### Migration Çalıştırma

Proje kök klasöründe PostgreSQL'i başlat:

```powershell
docker compose up -d --wait
```

Aynı terminalde bağlantı değişkenini tanımla.
`YOUR_LOCAL_PASSWORD` yerine yerel `.env` dosyandaki parolayı yaz:

```powershell
$env:ConnectionStrings__AnalyticsDb = 'Host=localhost;Port=5432;Database=ecommerce_analytics;Username=ecommerce_dev;Password=YOUR_LOCAL_PASSWORD'
```

Migration'ları çalıştır ve çıkış kodunu kontrol et:

```powershell
dotnet run --project src/ECommerceAnalytics.Migrations
$LASTEXITCODE
```

- `0`: İşlem başarılı; bekleyen migration'lar uygulandı veya yeni migration bulunmadı.
- `1`: Yapılandırma eksik ya da migration işlemi başarısız.

Migration çalıştırıcısı `.env` dosyasını otomatik okumaz.
Bağlantı değişkeni mevcut terminal oturumunda tanımlanmalıdır.

### SQL Dosyaları

Migration dosyaları `database/migrations/` klasöründe tutulur
ve derleme sırasında çalıştırıcıya embedded resource olarak eklenir.

Dosyalar sıralamayı koruyacak şekilde adlandırılır:

```text
0001_create_analytics_schema.sql
0002_describe_next_change.sql
```

İkinci dosya adı yalnızca adlandırma örneğidir.

Kurallar:

- Yeni değişiklik için sıradaki numarayla yeni SQL dosyası oluştur.
- Uygulanmış migration dosyalarını değiştirme veya yeniden adlandırma.
- DbUp, dosya adlarını `public.schema_versions` tablosunda kaydeder.
- Kayıtlı migration'lar sonraki çalıştırmalarda atlanır.
- Her migration ayrı transaction içinde çalışır.
- Bir migration hata verirse o dosyanın transaction kapsamındaki
  değişiklikleri geri alınır; önceki başarılı migration'lar korunur.
- `CREATE INDEX CONCURRENTLY` gibi transaction içinde çalışamayan
  komutlar mevcut çalıştırıcıya doğrudan eklenmemelidir.

### Migration Kayıtlarını Görüntüleme

```powershell
docker compose exec postgres psql -P pager=off -U ecommerce_dev -d ecommerce_analytics -c "SELECT * FROM public.schema_versions ORDER BY schemaversionsid;"
```

## Yerel Ortam Smoke Testi

### Ön koşullar

- .NET 10 SDK kurulu olmalı.
- PostgreSQL çalışıyor olmalı: `docker compose up -d --wait`
- `ConnectionStrings__AnalyticsDb` ortam değişkeni aynı terminalde tanımlı olmalı.
- Bekleyen migration'lar önceden uygulanmış olmalı.

Script `.env` dosyasını otomatik okumaz.

### Çalıştırma

Proje kökünde PowerShell ile:

```powershell
.\scripts\smoke-test.ps1
$LASTEXITCODE
```

Varsayılan `5187` portu kullanımdaysa farklı bir port seçilebilir:

```powershell
.\scripts\smoke-test.ps1 -Port 5188
```

Script:

- Migration ve API projelerini derler.
- Bekleyen migration'ları `--check` ile kontrol eder; uygulamaz.
- API'yi Development ortamında başlatır.
- `/dev/database-check` üzerinden gerçek PostgreSQL bağlantısını doğrular.
- Başlattığı API sürecini test sonunda kapatır.

Çıkış kodları:

- `0`: Tüm kontroller başarılı.
- `1`: En az bir kontrol başarısız.

API kontrolü başarısız olursa log klasörünün yolu terminale yazılır.
Başarılı çalışmada geçici loglar temizlenir.

### Migration Durumunu Ayrı Kontrol Etme

```powershell
dotnet run --project src/ECommerceAnalytics.Migrations -- --check
$LASTEXITCODE
```

Bu komut migration uygulamaz.

- `0`: Bekleyen migration yok.
- `1`: Yapılandırma, bağlantı veya kontrol hatası.
- `2`: Bekleyen migration var.

Bekleyen migration'ları uygulamak için:

```powershell
dotnet run --project src/ECommerceAnalytics.Migrations
```

Windows PowerShell 5.1'de Türkçe karakterlerin doğru görünmesi için
`scripts/smoke-test.ps1` dosyası UTF-8 with BOM olarak kaydedilmelidir.

Doğrulama sonuçları: [Smoke test raporu](docs/verification/local-environment-smoke-tests.md)

## Veritabanı Testleri

Migration'lar uygulanmış ve referans veri yüklenmişken:

```powershell
.\scripts\test-database.ps1
$LASTEXITCODE
```

Başarıda 0, hatada 1 döner. Script migration veya seed çalıştırmaz.

[Doğrulama raporu](docs/verification/database-reference-tests.md)

## Blazor Dashboard

Dashboard, .NET 10 Blazor Web App ve Interactive Server kullanır.
Verileri ayrı çalışan REST API üzerinden alır.

### Çalıştırma

PostgreSQL'i başlat:

```powershell
docker compose up -d --wait
```

Geliştirme bağlantısının tanımlı olduğu terminalde API'yi başlat:

```powershell
dotnet run --project src/ECommerceAnalytics.Api --launch-profile http
```

Ayrı terminalde dashboard'u başlat:

```powershell
dotnet run --project src/ECommerceAnalytics.Dashboard --launch-profile http
```

Tarayıcıda dashboard terminalindeki `Now listening on` adresini aç.
Her iki uygulama da çalışır durumda kalmalıdır.

API adresi Dashboard projesinin `appsettings.json` dosyasındaki
`AnalyticsApi:BaseUrl` ayarından okunur.

### Mevcut Özellikler

- Başlangıç/bitiş tarihi filtresi.
- Toplam gelir, sipariş sayısı ve ortalama sipariş tutarı.
- Günlük gelir ve 7 günlük hareketli ortalama grafiği.
- Grafikte gün üzerine gelindiğinde değer gösterimi.
- Açılır günlük veri tablosu.
- Yükleniyor, boş sonuç ve hata durumları.
- Ürün ve kategori performansı tabloları.
- Gelir/adet sıralaması, kategori kodu filtresi ve sonuç limiti.
- Müşteri RFM tablosu ve Türkçe segment etiketleri.
- Analiz tarihi, isteğe bağlı gözlem başlangıcı ve müşteri limiti.
- Gösterilen müşteriler için harcama ve sipariş özetleri.
- Aylık cohort retention ısı haritası.
- Cohort aralığı ve gözlem bitişi filtreleri.
- Gözlemlenmiş sıfır aktivite ile gözlemlenmeyen dönemlerin ayrı gösterimi.
- Mobilde açılıp kapanan, sayfa seçiminde otomatik kapanan navigasyon.
- Masaüstünde cohort tablosu, mobilde dönem kartları.
