# Sistem Mimarisi

## Genel Bakış

E-Commerce Analytics Engine, ASP.NET Core ve PostgreSQL kullanılarak geliştirilecek bir analitik backend projesidir.

Kodun bakımını ve test edilmesini kolaylaştırmak için dört katmanlı mimari kullanılacak.

## Katmanlar

| Katman | Sorumluluk |
|---|---|
| API | HTTP istekleri, parametre doğrulama ve yanıtlar |
| Application | Analitik işlemler ve kullanım senaryoları |
| Domain | İş modelleri ve temel iş kuralları |
| Infrastructure | PostgreSQL bağlantıları ve SQL sorguları |

## Bağımlılıklar

- API → Application
- API → Infrastructure (Dependency Injection yapılandırması)
- Application → Domain
- Infrastructure → Application
- Infrastructure → Domain

Domain katmanı diğer katmanlardan bağımsız olacak. Application katmanı doğrudan Infrastructure'a bağımlı olmayacak.

## İstek Akışı

1. API, HTTP isteğini karşılar ve parametreleri doğrular.
2. Application, ilgili analitik işlemi başlatır.
3. Infrastructure, Dapper ve Npgsql ile SQL sorgusunu çalıştırır.
4. Sonuç Application üzerinden API'ye iletilir.
5. API, sonucu JSON olarak döndürür.

## Teknoloji Seçimleri

- **ASP.NET Core / .NET 10 LTS:** REST API geliştirme, Dependency Injection ve uzun süreli destek.
- **PostgreSQL 18:** İlişkisel veri yönetimi ve gelişmiş analitik SQL.
- **Dapper + Npgsql:** SQL sorgularını doğrudan yönetme ve C# ile PostgreSQL bağlantısı.
- **DbUp:** SQL migration yönetimi.
- **Docker Compose:** Yerel veritabanı ortamı.
- **xUnit:** Otomatik testler.
- **GitHub Actions:** CI süreçleri.

## Performans Yaklaşımı

Önce analitik sorguların başlangıç performansı ölçülecek. Ardından indeksleme, partitioning ve materialized view teknikleri uygulanarak sonuçlar karşılaştırılacak.

Optimizasyon kararları gerçek ölçümlere dayanacak.
