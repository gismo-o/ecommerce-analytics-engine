# Sistem Mimarisi

E-Commerce Analytics Engine; ayrı çalışan ASP.NET Core API, Blazor Interactive
Server Dashboard, PostgreSQL ve bakım CLI'larından oluşur. Kod dört backend
katmanına ayrılır. Dashboard ve migration runner bağımsız entry point'lerdir.

## Bileşenler ve Sorumluluklar

| Bileşen | Sorumluluk |
| --- | --- |
| Dashboard | Filtreler, grafik/tablolar, durum yönetimi; sunucu tarafından API çağrısı |
| API | HTTP endpoint'leri, parser/doğrulama, DI, güvenli hata yanıtları, health |
| Application | Analitik servisler/sözleşmeler, fixed-v1 RFM kuralları ve summary bayatlık davranışı |
| Domain | Backend'in bağımsız domain katmanı; altyapı/HTTP bağımlılığı taşımaz |
| Infrastructure | Dapper sorguları, NpgsqlDataSource havuzu ve ortak summary refresher |
| Migrations | Gömülü, sürümlü SQL'i DbUp ile uygulayan ayrı console runner |
| Refresh CLI | Ortak refresher'ı açıkça seçilen DB için çağırır |
| PostgreSQL | İlişkisel tablolar/constraint'ler, indeksler, analitik SQL, materialized view ve metadata |

API → Application ve Infrastructure'a; Infrastructure → Application ve Domain'e;
Application → Domain'e bağımlıdır. API'nin Infrastructure referansı DI seçimleri
içindir; Application doğrudan Infrastructure'a bağımlı değildir.
Dashboard, veritabanı bağlantısı yerine AnalyticsApiClient kullanır.

## İstek ve Yenileme Akışı

API parser'ı tarihleri/parametreleri doğrular; servis repository sözleşmesini
çağırır. Infrastructure SQL'i parametrelerle çalıştırır ve sonuç JSON'a dönüşür.
CancellationToken veri erişimine aktarılır. Uygulama boyunca paylaşılan
DatabaseConnectionFactory tek NpgsqlDataSource bağlantı havuzunu yönetir;
çağrılar bağlantılarını dispose eder, havuzun ömrünü DI yönetir.

Canlı gelir/trend akışı ile materialized summary ayrı endpoint'lerdir. Summary
repository'si view ve snapshot metadata'sını tutarlı biçimde okur; servis sürüm,
yaş ve bayatlık bilgisini üretir. İlk doldurma yapılmamışsa 503, bayat bir
snapshot varsa açıkça işaretlenmiş 200 yanıtı vardır; sessiz fallback yoktur.

CLI ve isteğe bağlı API background worker aynı refresher'ı kullanır. Refresher
advisory lock, transaction, timeout ve cancellation sınırlarıyla view yenilemesini
ve metadata güncellemesini birlikte yönetir. İlk doldurma ile concurrent
yenileme farklı modlardır. Worker varsayılan kapalıdır; Testing ortamında çalışmaz.

## Migration, Doğrulama ve Operasyon

DbUp, gömülü migration'ları sıralar ve public.schema_versions journal'ında izler.
Her script ayrı transaction içindedir. Referans seed, uygulama migration'larından
ayrıdır. Dev, test ve benchmark DB'leri farklı amaçlar için kullanılır.

verify-project.ps1 aynı Release build/SQL/unit/integration akışını Windows
geliştirme ortamında ve Ubuntu GitHub Actions'ta çalıştırır. Test verisi yalnızca
ecommerce_analytics_tests'e hazırlanır. PostgreSQL readiness kontrolü, DB
bağımlılığı olmayan liveness kontrolünden ayrıdır.

## Performans Kararları

Parameters CTE planlaması, tamamlanmış sipariş tarih indeksi ve günlük
materialized gelir özeti ölçülerek değerlendirildi; sonuç ve trade-off'lar
[performans raporundadır](../performance/final-performance-report.md).
Partitioning ve daha yüksek global work_mem kararlı kazanç göstermediği için
genel uygulama ayarı/şeması olarak benimsenmedi. Gözlenen sınırlı örneklem,
üretim ölçeği veya milyar satır garantisi değildir.

[ADR kayıtları](adr/), seçimin yapıldığı bağlamı korur. [Gereksinimler](../requirements.md)
mevcut Dashboard ve v1 sınırlarını, [kurulum rehberi](../getting-started.md)
çalıştırma adımlarını açıklar.
