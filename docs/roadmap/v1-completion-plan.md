# v1.0 Completion Plan

Updated: 2026-11-05 (Europe/Istanbul).
Current evidence baseline: main eff018dcdb2fb08fbc309ad683992bbc34e355aa.

## Completed Scope

Gelir, ürün/kategori, RFM, cohort ve trend API'leri; Blazor Dashboard; referans ve
benchmark veri üretimi; DbUp migration'ları; hedefli işlevsel kontroller mevcut.
Revenue summary storage/refresher/API/worker (#39–#42) tamamlandı. Worker'ın yerel
gözleminde sürüm 2'den 3'e ilerlerken 650 TRY / 5 sipariş korunmuştu; bu geliştirme
referans verisidir ve benchmark sayılarıyla karıştırılmaz.

M12 — SQL & Performance Finalization (GitHub milestone #13):

| Issue | Deliverable | Status |
| --- | --- | --- |
| #43 | Top-N products per category | Main üzerinde doğrulandı; kapalı |
| #44 | pg_stat_statements setup/observation | Main üzerinde doğrulandı; kapalı |
| #45 | Bounded range-partitioning experiment | Main üzerinde doğrulandı; kapalı |
| #46 | Consolidated performance report | Rapor hazır; commit/main doğrulaması beklenir |

[Performance report](../performance/final-performance-report.md), eski benchmark
kayıtlarını ve sonraki uygulama kararlarını birlikte açıklar. M12'nin iş kapsamı
#46 main'e alındığında tamamlanır. GitHub milestone'unun açık/kapalı UI durumu,
issue'ların tamamlanmasından ayrı olarak kontrol edilir.

## Remaining Packages

| Package | Bounded work | Completion evidence |
| --- | --- | --- |
| SQL closure | #46 raporu, evidence manifest ve main doğrulaması | Referans/hash kontrolleri, commit; yeni benchmark gerekmez |
| Health and readiness | API canlılık ve PostgreSQL hazır olma endpoint'leri | Başarılı/başarısız DB durumlarında gerekli hedefli kontroller |
| Reproducible tests and CI | Test DB oluşturma, migration/seed hazırlığı; GitHub Actions build/unit/PostgreSQL kontrolleri | Temiz ortamda yeşil CI ve belgelenmiş yerel komut |
| Documentation and demo | README, gerçek kapsam, kurulum/çalıştırma/test rehberi, demo ekran görüntüleri | Yeni kullanıcının adımları takip edebilmesi; requirements Dashboard kapsamının güncellenmesi |
| v1.0.0 release | Temiz kurulum kontrolü, bilinen sınırlamalar, sürüm etiketi ve açıklaması | Tekrarlanabilir demo, yeşil CI ve yayımlanmış v1.0.0 |

#46 sonrası görevler sırayla açılacaktır; bu tablo onların GitHub issue/milestone
olarak şimdiden oluşturulduğunu iddia etmez. İlk sonraki teknik paket health/readiness'tir.

## Scope Decisions

Partitioning deneyi tamamlandı; iki koşuluk örneklem kararlı hız kazancı göstermedi.
Uygulama orders şeması için partition migration yapılmayacak. Deney kopyaları geri
alındı. Yeni genel optimizasyon veya tekrar benchmark kampanyası kapanışa eklenmez.
Mevcut testler CI'a taşınır; yeni davranışın gerektirdiği kontrollerle sınırlı ilerlenir.

SaaS/multi-tenant dönüşümü, mağaza entegrasyonları ve yeni ürün özellikleri v1.0
kapanışından sonraki ayrı planın konusudur.

## Finish Line and Estimate

v1.0 tamamlanma ölçütü: temel analitikler ve Dashboard çalışır; temiz kurulum ve
test hazırlığı tekrarlanabilir; gerekli CI başarılıdır; rehber/demo ve bilinen
sınırlamalar hazırdır; v1.0.0 etiketi ve sürüm açıklaması yayımlanmıştır.

5 Kasım'da kalan paketler için paylaşılan planlama tahmini 12–20 saatti;
günde 3 saat ayrılırsa yaklaşık 4–7 çalışma günü. #46 bu bütçenin içindedir.
Bu bir teslim tarihi garantisi değildir; kurulum/CI sorunları süreyi etkileyebilir.
Kapsam yukarıdaki kapanış paketleriyle sabit tutulur.
