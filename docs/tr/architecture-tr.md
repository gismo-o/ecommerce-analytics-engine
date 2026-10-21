# E-Commerce Analytics Engine — Mimari Rehberi

## 1. Projenin Mimari Amacı

Projemizde C# ve ASP.NET Core kullanarak yüksek hacimli e-ticaret verilerini analiz edebilen bir backend sistemi geliştireceğiz.

Amacımız yalnızca çalışan API endpoint'leri oluşturmak değil; sorumlulukları ayrılmış, test edilebilir, sürdürülebilir ve performansı ölçülebilir bir yazılım geliştirmek.

Bu nedenle katmanlı mimari (Layered Architecture) kullanacağız.

## 2. Katmanlı Mimari Nedir?

Katmanlı mimari, bir yazılım sistemini farklı sorumluluklara sahip bölümlere ayıran tasarım yaklaşımıdır.

Projemizde dört temel katman bulunacak:

### 2.1 API Layer

**Proje:** `ECommerceAnalytics.Api`

API katmanı, dış dünyadan gelen HTTP isteklerini karşılar.

Görevleri:

- REST API endpoint'lerini tanımlamak.
- Kullanıcıdan gelen parametreleri almak ve doğrulamak.
- Application katmanındaki kullanım senaryolarını çağırmak.
- Sonuçları JSON formatında döndürmek.
- HTTP hata yanıtlarını yönetmek.

Örnek:

`GET /api/analytics/revenue?startDate=2026-01-01&endDate=2026-01-31`

Bu istek, belirtilen tarih aralığındaki satış gelirinin hesaplanmasını ister.

API katmanı SQL sorgusunu kendisi yazmaz. İlgili Application servisini çağırır.

### 2.2 Application Layer

**Proje:** `ECommerceAnalytics.Application`

Application katmanı, sistemin kullanım senaryolarını yönetir.

Görevleri:

- Gelir analizi gibi işlemleri koordine etmek.
- Uygulama seviyesindeki iş kurallarını uygulamak.
- Veri erişimi için arayüzler tanımlamak.
- API ile Infrastructure arasındaki bağımlılığı soyutlamak.

Örneğin `RevenueService`, istenen tarih aralığı için gelir analizi yapılmasını yönetebilir.

Bu katman doğrudan PostgreSQL bağlantısı açmak zorunda değildir.

### 2.3 Domain Layer

**Proje:** `ECommerceAnalytics.Domain`

Domain katmanı, sistemin temel iş kavramlarını ve kurallarını içerir.

Örnek kavramlar:

- Customer
- Product
- Order
- OrderItem
- Category

Örnek iş kuralları:

- Sipariş miktarı pozitif olmalıdır.
- Ürün fiyatı negatif olamaz.
- Gelir hesaplamalarında hangi sipariş durumlarının dikkate alınacağı açıkça belirlenmelidir.

Domain katmanı ASP.NET Core, Dapper veya PostgreSQL gibi teknolojilere bağımlı olmamalıdır.

### 2.4 Infrastructure Layer

**Proje:** `ECommerceAnalytics.Infrastructure`

Infrastructure katmanı, dış sistemlerle iletişimi gerçekleştirir.

Görevleri:

- PostgreSQL bağlantılarını yönetmek.
- Npgsql üzerinden veritabanına erişmek.
- Dapper ile parametreli SQL sorguları çalıştırmak.
- Application katmanındaki veri erişim arayüzlerini uygulamak.

Örneğin `RevenueRepository`, gelir analizi için gerekli SQL sorgusunu çalıştırabilir.

## 3. Katmanlar Nasıl Birlikte Çalışır?

Örnek senaryo: Günlük satış gelirinin hesaplanması.

1. İstemci API'ye HTTP isteği gönderir.
2. API, tarih parametrelerini doğrular.
3. Application katmanındaki gelir analizi servisi çağrılır.
4. Servis, bir repository arayüzü üzerinden veri ister.
5. Infrastructure katmanı PostgreSQL sorgusunu çalıştırır.
6. Sorgu sonucu Application katmanına iletilir.
7. API sonucu JSON formatında istemciye döndürür.

Burada önemli nokta, her katmanın yalnızca kendi sorumluluğunu yerine getirmesidir.

## 4. Dependency Injection Nedir?

Dependency Injection (DI), bir sınıfın ihtiyaç duyduğu bağımlılıkların dışarıdan verilmesidir.

Örneğin:

```csharp
public class RevenueService
{
    private readonly IRevenueRepository _repository;

    public RevenueService(IRevenueRepository repository)
    {
        _repository = repository;
    }
}
```

Burada `RevenueService`, somut bir PostgreSQL repository sınıfı oluşturmaz.

Bunun yerine `IRevenueRepository` arayüzünü kullanır.

Gerçek uygulamada bu arayüzün hangi sınıf tarafından uygulanacağı ASP.NET Core Dependency Injection sistemi üzerinden belirlenebilir.

### Avantajları

- Sınıflar arasındaki sıkı bağımlılığı azaltır.
- Unit test yazmayı kolaylaştırır.
- Veri erişim uygulamasını değiştirmeyi kolaylaştırır.
- Kodun bakımını ve geliştirilmesini destekler.

## 5. Dapper ve Npgsql Neden Kullanılıyor?

### Npgsql

Npgsql, .NET uygulamalarının PostgreSQL ile iletişim kurmasını sağlayan veri erişim sürücüsüdür.

Veritabanı bağlantılarını açmak, SQL komutlarını göndermek ve sonuçları almak için kullanılır.

### Dapper

Dapper, SQL sorgularının sonuçlarını C# nesnelerine eşlemeyi kolaylaştıran hafif bir veri erişim kütüphanesidir.

Örneğin:

```csharp
var result = await connection.QueryAsync<RevenueDto>(
    sql,
    new { StartDate = startDate, EndDate = endDate }
);
```

Bu örnekte Dapper, SQL sonucunu `RevenueDto` nesnelerine dönüştürür.

### Neden Entity Framework Core yerine Dapper?

Bu projenin ana hedeflerinden biri SQL sorgularını ayrıntılı şekilde öğrenmek ve optimize etmektir.

Dapper ile:

- SQL sorgularını doğrudan yazabiliriz.
- CTE ve Window Functions kullanabiliriz.
- PostgreSQL'e özgü analitik özelliklerden yararlanabiliriz.
- Sorgu planlarını inceleyebiliriz.

Entity Framework Core da SQL çalıştırabilir ve performanslı uygulamalar geliştirmek için kullanılabilir. Dapper tercihimiz, bu projede SQL üzerinde doğrudan kontrol sahibi olmak istememizden kaynaklanıyor.

## 6. DbUp Nedir?

DbUp, veritabanı şema değişikliklerini sürümlü SQL dosyalarıyla yönetmek için kullanılan bir .NET kütüphanesidir.

Örneğin:

```text
database/
  migrations/
    001_create_customers.sql
    002_create_products.sql
    003_create_orders.sql
```

Bu dosyalar belirlenen sırayla uygulanır.

DbUp, çalıştırılmış migration dosyalarını takip ederek aynı migration'ın tekrar uygulanmasını önlemeye yardımcı olur.

Bu sayede veritabanı yapısındaki değişiklikleri Git üzerinden izleyebiliriz.

## 7. Performans Optimizasyonu Yaklaşımı

Projede şu PostgreSQL tekniklerini kullanacağız:

### Indexing

Sorguların belirli verilere daha hızlı erişebilmesi için indeksler oluşturacağız.

Ancak indekslerin depolama ve yazma maliyeti olduğunu da ölçmemiz gerekecek.

### Partitioning

Büyük tabloları belirli kurallara göre daha küçük fiziksel bölümlere ayıracağız.

Örneğin sipariş verilerini tarihe göre aylık bölümlere ayırmayı değerlendirebiliriz.

Partitioning her sorguyu otomatik olarak hızlandırmaz; gerçek faydasını sorgu planları üzerinden inceleyeceğiz.

### Materialized Views

Maliyetli analitik sorguların önceden hesaplanmış sonuçlarını veritabanında saklayacağız.

Böylece belirli raporların daha hızlı sunulup sunulmadığını test edeceğiz.

### EXPLAIN ANALYZE

PostgreSQL'in sorguları nasıl çalıştırdığını ve ne kadar sürede tamamladığını inceleyeceğiz.

Örnek:

```sql
EXPLAIN (ANALYZE, BUFFERS)
SELECT *
FROM orders
WHERE order_date >= DATE '2026-01-01';
```

Bu komutun sonuçlarını ilerleyen aşamalarda ayrıntılı olarak yorumlayacağız.

## 8. Öğrenme Hedefleri

Bu mimariyi uyguladığımızda aşağıdaki konularda pratik deneyim kazanmayı hedefliyoruz:

- C# ile katmanlı backend geliştirme.
- ASP.NET Core REST API tasarımı.
- Dependency Injection ve Dependency Inversion.
- PostgreSQL ile veri erişimi.
- Dapper ve Npgsql kullanımı.
- SQL migration yönetimi.
- Analitik SQL sorguları.
- Veritabanı performans ölçümü ve optimizasyonu.
- Unit ve integration testleri.

Bu doküman, proje geliştikçe yeni örnekler ve teknik açıklamalarla güncellenecektir.
