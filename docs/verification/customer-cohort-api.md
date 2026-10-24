# Müşteri Cohort Analizi Doğrulaması

## Kapsam

GET /api/analytics/customers/cohorts

İlk tamamlanmış alışveriş ayına göre cohort oluşturulur.
Aylık aktif müşteri sayıları ve retention yüzdeleri hesaplanır.

## Test Ortamı

- PostgreSQL, `ecommerce_analytics_tests` veritabanı
- Uygulanmış migration'lar ve yüklenmiş referans veri
- `ConnectionStrings__AnalyticsTestDb` ortam değişkeni
- xUnit ve WebApplicationFactory
- Testlerde sabitlenen TimeProvider

## Çalıştırma

Proje kökünde, test bağlantısının tanımlı olduğu PowerShell terminalinde:

```powershell
dotnet test --filter "FullyQualifiedName~CohortQueryValidatorTests|FullyQualifiedName~CohortAnalyticsTests|FullyQualifiedName~CohortEdgeCaseTests"
$LASTEXITCODE
```

## Sonuçlar

| Test grubu                | Test vakası | Sonuç        |
| ------------------------- | ----------: | ------------ |
| CohortQueryValidatorTests |          11 | Başarılı     |
| CohortAnalyticsTests      |          23 | Başarılı     |
| CohortEdgeCaseTests       |           1 | Başarılı     |
| Toplam                    |          35 | Çıkış kodu 0 |

## Doğrulanan Davranışlar

- Referans cohort büyüklükleri ve retention sonuçları.
- Cohort seçiminden önceki alışveriş geçmişinin korunması.
- Aynı müşterinin aynı aydaki siparişlerinin tek aktivite sayılması.
- Çok kalemli siparişlerin müşteri sayısını artırmaması.
- Pending ve cancelled siparişlerin dışlanması.
- Sıfır gelirli tamamlanmış siparişlerin dahil edilmesi.
- Referans kodu taşımayan müşteriler.
- İstanbul saat diliminde ay sınırı.
- Gözlemlenen boş ayların sıfırla gösterilmesi.
- Gözlemlenmeyen dönemlerin üretilmemesi.
- Cohort ve dönem sıralaması.
- Boş cohort aralığı.
- Tam 24 aylık sınırın kabulü ve aşılmasının reddi.
- Mevcut kısmi ayın dışlanması.
- UTC ve İstanbul ay başlangıcı farkı.
- Retention değerlerinin 33.33 ve 66.67 olarak yuvarlanması.
- Eksik, boş, geçersiz ve yinelenen parametrelerde HTTP 400.
- Bilinmeyen parametrelerin sonucu değiştirmemesi.
- Sahte repository hatasında güvenli HTTP 500.
- Önceden iptal edilmiş token ile repository çağrısının iptali.

## Referans Sonuçlar

cohortStart=2026-01-01
cohortEnd=2026-03-01
observationEnd=2026-04-01

| Cohort     | Büyüklük | Ay 0 | Ay 1 |          Ay 2 |
| ---------- | -------: | ---: | ---: | ------------: |
| Ocak 2026  |        2 | %100 |  %50 |           %50 |
| Şubat 2026 |        1 | %100 |   %0 | Gözlemlenmedi |

## Test Verisi ve Temizlik

Temel testler veri değiştirmez.

Edge-case testi 2090 yılına ait geçici siparişler ve ilişkili
müşteri, kategori, ürün ve kalem kayıtları oluşturur.

Kurulum transaction içinde yapılır ve API çağrılarından önce
commit edilir. Normal tamamlanmada veya assertion hatasında
kayıtlar finally bloğunda ayrı transaction ile temizlenir.

Süreç zorla sonlandırılırsa veya temizlik sırasında bağlantı
hatası oluşursa temizlik tamamlanmayabilir.
Identity sayaçlarında boşluk oluşabilir.

## Kapsam Sınırları

- HTTP üzerinden istemci iptali ayrıca doğrulanmadı.
- İptal testi çalışan uzun SQL sorgusunun iptalini kapsamaz.
- Yük ve performans ölçümü yapılmadı.
- Test veritabanı hazırlığı manuel migration ve seed adımlarına bağlıdır.
