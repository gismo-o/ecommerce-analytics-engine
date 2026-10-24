# E-Commerce Analytics Engine

C# ve ASP.NET Core ile geliştirilen, yüksek hacimli e-ticaret verileri üzerinde analitik sorgular ve performans optimizasyonları gerçekleştirmeyi hedefleyen backend projesi.

## Teknolojiler

- **Backend:** C#, .NET 10, ASP.NET Core Web API
- **Veritabanı:** PostgreSQL 18
- **Veri Erişimi:** Dapper, Npgsql
- **Migration:** DbUp
- **Test:** xUnit
- **Altyapı:** Docker, GitHub Actions

## Özellikler

- Gelir ve satış analizleri
- Ürün ve kategori performansı
- RFM müşteri segmentasyonu
- Cohort analizi
- SQL Window Functions ve CTE
- Indexing, Partitioning ve Materialized Views
- Performans karşılaştırmaları ve benchmark testleri

## Proje Yapısı

| Klasör        | Açıklama                         |
| ------------- | -------------------------------- |
| `src/`        | Backend uygulaması ve katmanlar  |
| `tests/`      | Unit ve integration testleri     |
| `database/`   | SQL migration, seed ve sorgular  |
| `benchmarks/` | Performans testleri              |
| `docs/`       | Gereksinimler ve mimari kararlar |

## Dokümantasyon

- [Gereksinimler](docs/requirements.md)
- [Mimari Rehberi](docs/architecture/architecture-guide.md)
- [Mimari Kararlar](docs/architecture/adr/)

## Durum

Proje geliştirme aşamasındadır. İlk olarak altyapı ve veritabanı kurulumu tamamlanacak, ardından analitik API'ler ve performans optimizasyonları geliştirilecektir.

## Local Database Setup

1. Install and start Docker Desktop.
2. Copy the example environment file:

   ```powershell
   Copy-Item .env.example .env
   ```

3. Set your local database password in `.env`.
4. Start PostgreSQL:

   ```powershell
   docker compose up -d --wait
   docker compose ps
   ```

Default connection settings:

- Host: `localhost`
- Port: `5432`
- Database: `ecommerce_analytics`
- User: `ecommerce_dev`
- Password: configured in `.env`

Stop and remove the containers:

```powershell
docker compose down
```

Database data persists in a named volume. Running `docker compose down -v`
also deletes that volume and its data.

### Verification

- PostgreSQL container reached healthy status.
- SQL connection and insert/select operations succeeded.
- A test record survived container removal and recreation.
- The temporary verification table was removed afterward.
