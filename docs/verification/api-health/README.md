# API Health Verification

Issue #47. Milestone: M13 — Operational Readiness (#14).
Source base: 501d506f2d777e10d9264a60995630bc609ae9d7.

## Scope

GET /health/live ve GET /health/ready. ASP.NET Core health-check filtering,
status code/JSON/cache davranışı ve PostgreSQL bağlantısı.

## Targeted Cases

| Case | Count | Evidence |
| --- | ---: | --- |
| Liveness Development/Testing/Production | 3 | Başarısız olacak kontrollü ready check hiç çağrılmaz; 200/healthy |
| Real PostgreSQL readiness | 1 | ecommerce_analytics_tests bağlantısı/SELECT 1 ile 200/healthy |
| Missing database | 1 | Rastgele, oluşturulmayan DB adına gerçek bağlantı hatasında ready=503; live=200; ayrıntı sızmaz |
| Degraded mapping | 1 | Kontrollü degraded check, 503/unhealthy; özel description sızmaz |
| Cooperative timeout | 1 | Beş saniyelik kayıt süresinde bekleyen kontrollü check iptal token'ını görür; 503 |
| Total | 7 | Her yanıtta minimal JSON ve no-store kontrolü |

Fake check kullanılan factory'ler yalnızca post-configure ile ilgili health-check
registration'ını değiştirir. Aynı production mapping/response writer kullanılır.
Gerçek PostgreSQL vakaları yeni DatabaseConnectionFactory ile belirtilen bağlantıya
gider. Bütün factory'lerde RevenueSummary worker devre dışıdır; mevcut analytics
servislerinin kayıtları korunur. Testler veri eklemez/güncellemez/silmez.

## Execution and Evidence

```powershell
.\scripts\apply-api-health.ps1
.\scripts\test-api-health.ps1
```

Release entegrasyon projesi bir kez --no-incremental ile build edilir; ardından
--no-build --no-restore ve tam sınıf filtresiyle yedi vaka çalışır. Bu derleme,
ZIP'ten gelen dosya timestamp'leri nedeniyle eski assembly kullanımını önler.

Her UTC dizini build-console.txt, test-console.txt, health.trx ve summary.json
saklar. Özet build/test exit kodlarını, TRX test sayılarını ve Program/health
uygulaması/test/helper kaynak SHA-256 değerlerini içerir. Sayaçlar yerel dildeki
konsol metninden değil TRX XML'den okunur. Loglar UTF-8 olarak kaydedilir.

Başarılı sayılmak için build/test çıkış kodları 0, toplam/başarılı 7, failed/skipped
0 olmalıdır. Script parolayı veya bağlantı dizesini loglamaz. API çalışıyorsa
Windows DLL kilidine takılmamak için build öncesi durdurulması istenir.

## Limits and Status

Kooperatif timeout framework/filter sınırında kontrollü check ile doğrulanır;
gerçek ağ kesintisi altında kesin maksimum gecikme, HTTP client cancellation,
yük testi ve deployment orchestrator davranışı kapsam dışıdır. Readiness yalnızca
DB bağlantısıdır; migration ve snapshot freshness ayrı konulardır.

Kaynak paket statik olarak incelendi; bu ortamda .NET/PowerShell yoktur.
Gerçek build ve yedi vaka için durum, en yeni koşunun summary.json ve health.trx
kayıtlarından doğrulanır. Aşağıdaki hazırlık betiği bu kayıtlar başarılı olmadan
commit hazırlamaz. Bu dosya tek başına çalışma başarısı kanıtı değildir.

## Commit Preparation

```powershell
.\scripts\prepare-api-health-commit.ps1
```

Betik en yeni UTC koşusunu seçer; başarısız koşuyu sessizce atlayıp eski bir
başarıyı seçmez. İstenen koşu -Run <UTC> ile belirtilebilir. Build/test çıkışları,
7/7/0/0 sayaçları, orijinal TRX sonuçları ve altı kaynak hash'i doğrulanır.
Başarılı kontrolden sonra latest-run.md gerçek koşu bilgileriyle üretilir.

Yalnızca health kaynakları, yardımcı betikler, rehberler ve seçili koşu stage edilir.
Özgün konsol/TRX kanıtı korunur; native TXT ve üretilmiş TRX whitespace kontrolünden
hariç tutulur. C#/PowerShell/Markdown/JSON dosyaları normal kontrole tabidir.
Sorgu veya test tekrar çalıştırılmaz. Commit/main incelemesi bitene kadar #47 açık kalır.
M13 ataması GitHub üzerinden doğrulanmıştır.

## Retaining TRX Evidence

Repository'nin standart `*.trx` ignore kuralı nedeniyle ilk kaynak commit'i
012fdc5 içine yerel olarak doğrulanmış health.trx eklenmemiştir. Build/test konsolu
ve summary.json o commit'te 7/7 başarıyı kaydeder; orijinal TRX yerelde bulunur.

Hazırlık betiği artık yedi sonucu doğruladıktan sonra yalnızca seçili koşunun
health.trx dosyasını `git add -f -- <exact-path>` ile açıkça ekler ve Git index'te
bulunduğunu kontrol eder. Genel ignore kuralı korunur; diğer TRX'ler zorla eklenmez.
Bu düzeltme test veya probe çalıştırmaz ve orijinal TRX içeriğini değiştirmez.
