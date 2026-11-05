# API Liveness and Readiness

Issue #47. Milestone: M13 — Operational Readiness (#14).
Branch: feat/api-health-readiness.
Base: main 501d506f2d777e10d9264a60995630bc609ae9d7.

## Endpoints

| Endpoint | Check | Healthy | Unhealthy/degraded/timeout |
| --- | --- | --- | --- |
| GET /health/live | Uygulama HTTP isteğine yanıt verebiliyor; DB probe çalışmaz | 200 / healthy | Süreç/HTTP erişilemiyorsa yanıt alınamayabilir |
| GET /health/ready | Aynı paylaşılan bağlantı havuzundan PostgreSQL bağlantısı ve SELECT 1 | 200 / healthy | 503 / unhealthy |

Yanıt application/json, yalnızca bir status alanıdır:

```json
{"status":"healthy"}
```

Başarısız readiness yanıtı:

```json
{"status":"unhealthy"}
```

HTTP durum kodu izleme sistemi tarafından kullanılabilir. Yanıtta SQL, exception,
hostname, kullanıcı, bağlantı dizesi veya parola bulunmaz. Teknik hata ayrıntıları
sunucu logları üzerinden incelenir. Cache-Control/Pragma/Expires başlıkları health
middleware tarafından cache'i önleyecek şekilde ayarlanır.

## Semantics

Liveness DB'ye bağlı değildir. PostgreSQL kapalı olduğunda API süreci yanıt
verebiliyorsa live=200, ready=503 beklenir. Readiness burada bağlantı kontrolüdür;
migration sürümü, analitik tabloların varlığı veya summary snapshot güncelliği
kontrol edilmez. İlk snapshot henüz oluşmadığı için summary=503 olması, DB
bağlantısı sağlıklıysa readiness'i başarısız yapmaz.

Bu probe yeni bağlantı havuzu oluşturmaz. DatabaseConnectionFactory singleton'u
üzerinden bağlantı açar, SELECT 1 çalıştırır ve await dispose ile havuza bırakır.
Health-check kayıt timeout'u 5 saniye, command timeout 3 saniyedir. Açma/komut
çağrıları framework'ün cancellation token'ını kullanır. Timeout kooperatiftir;
sağlayıcının iptali işlemesi gerekir, tam duvar saati üst sınırı garantisi değildir.
Her readiness isteği kontrolü çalıştırır; ayrı bir arka plan timer'ı eklenmez.

Endpoint'ler Development/Testing/Production ortamlarında map edilir. Mevcut HTTPS
redirection politikası korunur; izleme adresi aktif deployment şeması/portuyla
uyumlu olmalıdır. Örneğin http profiliyle yerel API 5156 üzerinde çalışır; HTTPS
yönlendirmesi yapılandırılmış deployment'ta HTTP isteği yönlendirilebilir.
Bu paket TLS, auth veya ağ erişim politikasını değiştirmez.

## Apply and Check

API çalışıyorsa kendi terminalinde Ctrl+C ile durdur. Proje kökünde:

```powershell
.\scripts\apply-api-health.ps1
.\scripts\test-api-health.ps1
```

Apply betiği Program.cs'nin bilinen başlangıç hash'ini kontrol eder; yalnızca bir
using, service registration ve endpoint mapping ekler. Başka yerel Program.cs
değişikliği varsa üzerine yazmak yerine durur. İkinci çalıştırma idempotenttir.
Yeni NuGet paketi veya migration gerekmez; ASP.NET Core shared framework kullanılır.

Kontroller yalnızca HealthEndpointTests sınıfını çalıştırır; yedi vaka beklenir.
Test bağlantısı ecommerce_analytics_tests olmalıdır. Değişken mevcutsa kullanılır;
eksikse script yerel Compose config/port üzerinden geçici bağlantı dizesi kurar.
Parola/Compose config konsola veya rapora yazılmaz. Önceki process environment değeri
işlem sonunda geri yüklenir. Test DB bu paket tarafından oluşturulmaz veya seed edilmez.

## Manual Probe

API'yi normal bağlantı ayarının tanımlı olduğu terminalde başlat:

```powershell
dotnet run --project src/ECommerceAnalytics.Api -c Release --no-build --launch-profile http
```

Başka terminalden, http profili kullanılıyorsa:

```powershell
Invoke-RestMethod "http://localhost:5156/health/live"
Invoke-RestMethod "http://localhost:5156/health/ready"
```

İkisi de status=healthy döndürmelidir. Gerçek başarısız DB davranışı otomatik
kontrolde var olmayan benzersiz DB adıyla doğrulanır; Docker servisinin durdurulması
veya geliştirme veritabanının değiştirilmesi gerekmez.

Sources:
- https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks?view=aspnetcore-10.0
