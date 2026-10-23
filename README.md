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
