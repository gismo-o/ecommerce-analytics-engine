# PostgreSQL Sorgu İstatistikleri

Issue #44. Branch: feat/pg-stat-statements.
Başlangıç: main 1c60472fa53c12ffa0b65622bd8f1a37efcc747e.

## Amaç

pg_stat_statements ile sunucudaki normalize edilmiş analitik sorguların çağrı
sayısını, toplam/ortalama execution süresini ve buffer/temp sayaçlarını kaydetmek.
Bu adım yeni bir yük testi veya optimizasyon kampanyası değildir.

## İlk Adım: Ön Kontrol

Docker Desktop ve mevcut PostgreSQL servisi açıkken proje kökünde:

```powershell
.\benchmarks\scripts\check-pg-stat-statements.ps1
```

Çalıştırıcı mevcut Docker Compose PostgreSQL servisine bağlanır. API bağlantı
değişkeni gerekmez. Varsayılan kullanıcı ecommerce_dev; farklıysa -DatabaseUser.

benchmarks/sql/0021_pg_stat_statements_preflight.sql yalnızca benchmark DB'de
BEGIN READ ONLY içinde çalışır ve sunucu/extension ayarlarını okur. pg_stat_statements
henüz yüklenmemiş veya kurulmamış olsa da envanter alınabilir. Extension'a ait
ayarların listede bulunmaması ve installedExtension=null bu durumda beklenebilir.
Ön kontrol PASS mesajı modülün etkin olduğunu değil, envanterin alındığını belirtir.

Bu betik ayar değiştirmez; extension kurmaz; veri üretmez; sayaç sıfırlamaz;
PostgreSQL'i yeniden başlatmaz. Başarılı çalışma sonunda transaction ROLLBACK olur.

## Kurulum ve Gözlem İçin Sonraki Adım

PostgreSQL 18 modülü shared_preload_libraries içinde yüklemeyi ve compute_query_id
değerinin auto/on olmasını gerektirir. Preload değişikliği gerekiyorsa sunucu
yeniden başlatılır; bu, aynı PostgreSQL sunucusunu kullanan tüm DB bağlantılarını
etkiler. Mevcut preload girdileri korunarak Docker Compose ayarı hazırlanacaktır.
CREATE EXTENSION yalnızca ecommerce_analytics_benchmark hedefinde uygulanacaktır.
Kurulum bu ön kontrol paketinin parçası değildir.

Sonraki gözlem mevcut analitik sorgularla sınırlı tutulacak; yalnızca benchmark
DB istatistikleri raporlanacaktır. Ortak sunucunun tüm istatistikleri resetlenmez.
pg_stat_statements çağrıları normalize edilmiş sorgu yapısına göre birleştirir;
sabit değerleri farklı olan eşdeğer sorgular aynı kayıtta bulunabilir.
Execution süreleri HTTP gecikmesi veya p95/p99 yüzdelikleri değildir.
Planning ölçümü kapalıysa planning alanlarından performans sonucu çıkarılmaz.

## Dosyalar ve Kanıt

Her çalışma `<UTC>-preflight/` altında preflight.json, preflight-console.txt ve
summary.json oluşturur. Summary çıkış kodunu, başarı durumunu, kaynak commit'ini
ve SQL/betik SHA-256 değerlerini içerir. JSON biçimlendirilerek kaydedilir.
Ham konsol çıktısı korunur; bu TXT dosyalarında doğal satır sonu boşlukları olabilir.
Compose config ve bağlantı parolaları kayıtlara yazdırılmaz.

2026-11-04 yerel ön kontrol çıktısı kaydedildi:
`20261104T202838710Z-preflight`. Kullanıcı ecommerce_dev, superuser=true;
module available=true, availableVersion=1.12, shared_preload_libraries boş,
compute_query_id=auto ve extension henüz kurulu değil. Ayarlar değiştirilmedi.
Bu kayıt kullanıcının paylaştığı konsol çıktısına dayanır; Git kaynak/kayıt
hash doğrulaması commit incelemesinde yapılacaktır.

2026-11-04 yerel kurulum çıktısı da başarılıdır:
`20261104T203645711Z-setup`. shared_preload_libraries=pg_stat_statements,
compute_query_id=auto, extensionVersion=1.12, track=top, track_planning=off.
Sunucu başlangıcı 2026-11-04T20:36:51.313853+00:00 olarak raporlandı.
Benchmark DB'de 100000 orders / 300070 order_items sayıları korunmuştur.
Bu kayıt paylaşılan konsol çıktısına dayanır; kaynak/kayıt hash incelemesi commit
sonrasında yapılacaktır. Gözlem sonucu aşağıda ayrı kayıtla belgelenmiştir. Burada PostgreSQL/PowerShell
çalıştırılmadı; kaynak paket statik olarak kontrol edildi.

Teknik kaynak: https://www.postgresql.org/docs/18/pgstatstatements.html

## Setup

API/Dashboard çalışıyorsa kendi terminallerinde Ctrl+C ile durdur.

```powershell
.\benchmarks\scripts\enable-pg-stat-statements.ps1
```

Betik mevcut compose.yaml dosyasını Git'teki başlangıç sürümüyle karşılaştırır;
başka yerel değişiklik varsa durur. Yapılandırmaya yalnızca şu PostgreSQL
başlangıç komutu eklenir:

```yaml
command:
  - postgres
  - -c
  - shared_preload_libraries=pg_stat_statements
```

Sürüm kontrolündeki referans dosyası
benchmarks/config/compose-before-pg-stat-statements.yaml yalnızca karşılaştırma
ve geri dönüş rehberidir; ikinci bir Compose projesi olarak çalıştırılmaz.
Canlı shared_preload_libraries içinde başka modüller varsa betik bunları
silmek yerine durur ve korunmalarını ister. compute_query_id auto/on olmalıdır.

Betik `docker compose up -d --wait --no-deps --pull never postgres` ile aynı
projedeki PostgreSQL servisini günceller. İlk komut değişikliği konteyneri yeniden
oluşturur ve mevcut bağlantıları keser. Proje adı, image etiketi, port, environment,
healthcheck ve postgres_data volume eşlemesi korunur. Volume silme komutu yoktur.
Yeni image çekilmez. Aynı yapılandırmayla tekrar çalıştırmak gereksiz bir zorunlu
restart istemez; gerçekleşen restart sunucu başlangıç zamanı ile kaydedilir.

benchmarks/sql/0022_enable_pg_stat_statements.sql tam benchmark DB adı/preload/
query-id koşullarını denetler ve yalnızca bu DB içinde CREATE EXTENSION çalıştırır.
Extension tekrar kurulmaz; IF NOT EXISTS kullanılır. public.pg_stat_statements
okunarak shared-memory modülünün etkin olduğu doğrulanır.

pg_stat_statements sunucu genelindeki DB'lerin sorgularını izler; extension'ın
sadece benchmark DB içinde kurulması bu izlemeyi benchmark ile sınırlandırmaz.
Sonraki raporlar dbid filtresiyle yalnızca benchmark DB kayıtlarını kullanacaktır.
Sayaç resetlenmez; track_planning ve track_io_timing varsayılanları değiştirilmez.
Bu izleme ek yük getirebilir; gözlem sırasında elde edilen süreler bu ayarla ölçülür.

Kurulum öncesi/sonrası benchmark orders ve order_items satır sayıları karşılaştırılır.
Bunların eşitliği tam veri checksum'u değildir. Uygulamalar durdurulmalı; kurulum
sırasında veri üretimi veya manuel veri değişikliği çalıştırılmamalıdır.

Her `<UTC>-setup/` dizini çalıştırılan SQL, JSON sonuçları, konsol çıktıları,
compose-before.yaml ve summary.json içerir. Summary source hash'leri, Docker ve
SQL çıkış kodları, yeniden başlatma ve satır sayısı kontrolünü kaydeder. Extension
CREATE işlemi başarılı olduktan sonra daha sonraki kontrol başarısız olursa kurulum
uygulanmış olabilir; logları incelemeden yeni bir ayar tahmin edilmemelidir.

## Rollback

Başlangıçta preload listesi boştu. Geri almak gerekirse mevcut compose.yaml içinden
yalnızca yukarıdaki command bloğunu kaldır ve aynı Compose up komutunu çalıştır.
Başka sonradan yapılmış değişikliklerin üzerine referans dosyasını kopyalama.
Bu da sunucuyu yeniden başlatır; veriler aynı named volume üzerinde kalır.
Extension tanımı DB içinde kalabilir; preload kapalıyken istatistik görünümü
okunamaz. Bu ön kontrol/kurulum paketi otomatik rollback veya extension silme yapmaz.

## Bounded Observation

API/Dashboard ve veri üreticisini bu kısa gözlem boyunca kapalı tut.
PostgreSQL açık kalmalı; yeni branch veya restart gerekmez.

```powershell
.\benchmarks\scripts\observe-pg-stat-statements.ps1
```

Sabit veri: medium / v1 / seed 42; 100000 sipariş, 300070 kalem.
Aralık: [2025-01-01, 2026-01-01), Europe/Istanbul, monthly, work_mem=4MB.
Canlı sorgu 0017_revenue_live_read.sql, materialized sorgu 0018 kaynağından
üretilmiştir. Eski dosyalar değiştirilmez. Yeni 0023/0024 kaynaklarında parametreler
bu sabit tarihlere bağlanır, izleme için tablo alias'ları ayrılır ve çıktı tarihi
ISO date olarak gösterilir. Bu, HTTP endpoint veya Npgsql prepared-plan ölçümü değildir.

Her varyant beş kez çalışır; sıra dönüşümlüdür: live/materialized, ardından
materialized/live. Özel bir warmup çalışması yapılmaz; ilk çağrılar da toplamda
kalır. Yeni psql oturumları açılır. Bağlantı açma/HTTP süresi pg_stat_statements
execution sayaçlarına dahil edilmez. Bu küçük gözlem performans için anlamlı
örneklem büyüklüğü veya üretim kapasitesi iddiası sağlamaz.

Her çağrı 12 aylık satırın tamamını daha önce doğrulanan sabit sonuçlarla
karşılaştırır: toplam 79995 sipariş ve 271610927.93 TRY. Canlı/materialized
sonuçları aynı beklenen satırlara göre ayrı ayrı kontrol edilir. Eski snapshot veya
farklı veri halinde otomatik refresh/veri üretimi yapılmaz; çalışma hata ile durur.

0025_pg_stat_statements_snapshot.sql önce/sonra kümülatif sayaçları alır.
Yalnızca benchmark dbid, mevcut kullanıcı userid, toplevel ve iki iş yükünün ayırt
edici tablo alias'ları seçilir. Query ID metin olarak saklanır; JSON sayı hassasiyeti
kaybı önlenir. Önceden aynı sorgu kaydı varsa başlangıç değerleri düşülür; yoksa
başlangıç sıfır kabul edilir. Aynı alias için birden fazla kayıt varsa çalışma
belirsiz sonuç üretmek yerine durur.

Sayaç farkları:

- calls farkı her varyantta tam 5 olmalı.
- rows farkı her varyantta tam 60 olmalı: 5 çağrı x 12 aylık satır.
- total execution farkı after.total_exec_time - before.total_exec_time.
- Ortalama execution süresi bu toplam farkın 5'e bölümüdür; kümülatif mean
  değerleri birbirinden çıkarılmaz.
- Shared hit/read ve temp read/write sayaçları da fark olarak raporlanır.

Sunucu başlangıcı, global stats_reset, dealloc ve mevcut kayıtların stats_since
alanları kontrol edilir. Gözlem sırasında reset/restart/entry deallocation veya
beklenmeyen ek çağrı görülürse başarı raporlanmaz. Betik sayaç sıfırlamaz ve kaynak
veriye yazmaz. READ ONLY sorgular ROLLBACK ile kapansa da istatistikler birikir.
Başka süreçlerin aynı sorguyu çağırması ölçümü etkiler; bu nedenle uygulamalar durur.

Buffer sayaçları erişim sayılarıdır; benzersiz veri sayfası sayıları değildir.
Shared read tek başına fiziksel diskten okuma kanıtı değildir. Block boyutu snapshot
kaydında bulunur. track_io_timing=off iken I/O sürelerinden yorum çıkarılmaz.
track_planning=off iken planning süresi ölçülmüş sayılmaz. p95/p99 veya HTTP
istek/saniye değerleri bu toplamlardan türetilmez.

Her `<UTC>-observation/` dizininde üç çalıştırılan SQL kaynağı, before/after
JSON ve konsol kayıtları, on çağrının sonuçları, counter-deltas.json ve summary.json
saklanır. Summary kaynak hash'leri, bütün çağrıların çıkış kodları, sonuç ve çağrı
kontrol durumlarını içerir. İlk iki kurulum/gözlem kaydı farklı amaçlıdır; yalnızca
observation dizinindeki counter-deltas bu on çağrı için kullanılır.

Beklenen bitiş:

```text
PASS: Both variants returned matching results; 5 calls and 60 rows each; counter deltas saved without resetting statistics.
```

## Observed Results — 2026-11-04

Kullanıcının yerel çalışma çıktısı: `20261104T204356464Z-observation`.
On çağrının tamamında 12 aylık sonuçlar kayıtlı referansla eşleşti. Son PASS,
her varyantta 5 çağrı / 60 sonuç satırını ve sayaç farklarının reset olmadan
kaydedildiğini doğruladı.

| Variant | Calls | Result rows | Total execution (ms) | Mean execution (ms) |
| --- | ---: | ---: | ---: | ---: |
| live | 5 | 60 | 1940.958043 | 388.191609 |
| materialized | 5 | 60 | 4.038707 | 0.807741 |

Değerler konsolda paylaşılan toplamların gösterim için yuvarlanmış biçimidir;
ortalama toplam/5 ile hesaplanmıştır. Tam sayaç/buffer değerleri counter-deltas.json
ve before/after.json içinde tutulur. Konsol tablosunda görünmeyen buffer sayaçları
bu belgeye tahmin edilerek eklenmemiştir. Örneklem beş çağrıdır, ilk çağrı dahildir;
HTTP veya üretim yükü sonucu olarak sunulmaz.

## Commit Preparation

```powershell
.\benchmarks\scripts\prepare-pg-stat-statements-commit.ps1
```

Varsayılan kayıt dizinleri:

- `20261104T202838710Z-preflight`
- `20261104T203645711Z-setup`
- `20261104T204356464Z-observation`

Hazırlık betiği başarılı üç koşunun özetlerini, çağrı/satır sayılarını ve çalıştırılan
SQL/betik/Compose kaynak hash'lerini kontrol eder. Yeni sorgu veya .NET derlemesi
çalıştırmaz. Yalnızca issue #44 kaynaklarını ve bu üç kayıt dizinini Git index'e alır;
ZIP paketleri ve ilgisiz eski başarısız kayıtlar eklenmez. Ham TXT çıktıları
korunur; whitespace kontrolü kaynak, JSON, YAML ve Markdown dosyalarına uygulanır.

GitHub commit/main ve kaynak-kayıt hash incelemesi tamamlanmadan issue #44 kapatılmaz.
