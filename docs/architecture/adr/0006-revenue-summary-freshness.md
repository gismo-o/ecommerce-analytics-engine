# ADR 0006: Gelir Özetinin Güncelliği ve Yenilenmesi

Tarih: 28 Ekim 2026

Durum: Kabul edildi; uygulama sonraki M11 görevlerinde yapılacak.

Milestone: M11 — Materialized Revenue API & Refresh; Issue #39.

## Bağlam

#38, günlük materialized view üzerinden gelir okumasının medium veride
sonuçları koruduğunu ve SQL okuma maliyetini azalttığını gösterdi.
Görünüm son yenilemenin verisini taşır. Bunu canlı hesaplama yapan gelir
endpoint'ine sessizce bağlamak, kullanıcıya sunulan güncellik anlamını değiştirir.

## API Kararı

Canlı hesaplama `/api/analytics/revenue` üzerinden sürer. Özet okuması için
ayrı `GET /api/analytics/revenue/summary` sözleşmesi kullanılır.
İstek tarihleri, günlük/aylık gruplama, İstanbul saat dilimi, TRY para birimi,
başlangıç dahil/bitiş hariç sınırlar ve sıfır satışlı dönemler aynı kuralları taşır.

Özet yanıtında `dataSource="materialized"` ve `snapshot` metadata'sı bulunur.
Son başarılı özet eskimişse HTTP 200 ve `isStale=true` ile sunulur.
Henüz başarılı snapshot yoksa HTTP 503 ProblemDetails döner.
Bir GET isteği yenileme başlatmaz ve kaynak sorguya otomatik geçiş yapmaz.
Alanlar ve durum kodları `docs/api/revenue-summary.md` belgesindedir.

## Başlangıç Yapılandırması

| Ayar | Varsayılan | Amaç |
| --- | --- | --- |
| RevenueSummary:RefreshEnabled | false | Arka plan yenilemeyi açıkça etkinleştirmek |
| RevenueSummary:RefreshInterval | 00:05:00 | Yenileme denemeleri arasındaki bekleme |
| RevenueSummary:MaxSnapshotAge | 00:15:00 | Snapshot'ın eskimiş sayılacağı eşik |
| RevenueSummary:RefreshTimeout | 00:02:00 | Bir yenileme denemesinin süre sınırı |

Bu değerler yerel başlangıç politikasıdır; iş gereksiniminden türetilmiş bir
SLA değildir. Pozitif süreler başlangıçta doğrulanır. Maksimum yaş,
zamanlayıcı kapalı olsa da API'nin eskilik hesabında kullanılır.
Test ortamında worker devre dışı tutulur.

`ageSeconds`, API'nin UTC saatinden başarılı yenilemenin başlangıç zamanına
kadar geçen sürenin aşağı yuvarlanmış, negatif olmayan tam saniye değeridir.
`isStale`, yuvarlanmamış sürenin MaxSnapshotAge değerine eşit veya büyük
olmasıyla hesaplanır. Başlangıç zamanı, REFRESH'in kendi süresini de yaşa
dahil eder. Bu alan kaynak sistemin veri gecikmesini ölçmez.

## Saklama ve Atomik Yayın

Yeni bir uygulama migration'ı günlük view'ı, unique gün indeksini ve
`analytics.revenue_summary_state` metadata tablosunu oluşturacak.
Tek durum satırında başarılı snapshot sürümü ve yenileme başlangıç/bitiş
zamanları tutulacak. Başlangıç sürümü 0 ve zamanlar NULL; ilk başarı sürüm 1.
Sürüm yalnızca başarılı commit ile artar.

REFRESH ve başarılı durum satırının güncellenmesi tek veritabanı transaction'ında
yapılır. İptal, timeout veya hata transaction'ı geri alır; önceki başarılı
özet ve metadata korunur. Başarısız deneme başarılı yenileme zamanını ilerletmez.
`refreshedAtUtc`, REFRESH sonrasında aynı transaction'a yazılan bitiş zamanıdır;
kesin transaction commit zamanı veya kaynak verinin kesin kesim anı değildir.

Worker ve manuel runner aynı yenileme servisini kullanır. Sabit, belgelenmiş
bir advisory transaction lock anahtarıyla aynı veritabanında yalnızca bir
yenileyici çalışır. Kilidi alamayan deneme atlanır; kuyrukta birikmez.
Tüm yenilemeler bu servis üzerinden yapılır; doğrudan REFRESH desteklenen
işletim yolu değildir, çünkü başarılı metadata kaydını güncellemez.

## İlk Doldurma ve Sonraki Yenilemeler

İlk doldurma normal REFRESH kullanır. Hazır snapshot oluşana kadar özet API'si
metadata üzerinden 503 döndürür; henüz doldurulmamış view'ı sorgulamaz.
Sonraki yenilemeler `REFRESH MATERIALIZED VIEW CONCURRENTLY` kullanır.
Gün sütunundaki, tüm satırları kapsayan unique indeks bu yolun ön koşuludur.

Hazır veri okumasında metadata ve dönemler tek SELECT içinde alınır.
İlk hazırlık kontrolünün sonucu yanıt metadata'sı olarak yeniden kullanılmaz.
Concurrent yenilemenin transaction'ı ile bu okuma modeli, veri ve metadata'nın
aynı snapshot sürümünden gelmesini hedefler. Eşzamanlı okuma/yenileme ve
rollback davranışı uygulama görevinde gerçek PostgreSQL üzerinde doğrulanır.
Hazır bir view'ın normal REFRESH ile yeniden kurulması bu işletim yolunun
parçası değildir. #38'in süreleri normal REFRESH'e aittir; concurrent yolun
aynı sürede tamamlanacağı varsayılmaz.

## Çalıştırma ve Hata Davranışı

Önce manuel ilk doldurma komutu sağlanır. Worker etkinleştirildiğinde ilk
denemesini başlangıçta yapar; her deneme tamamlandıktan sonra RefreshInterval
kadar bekler. Aynı süreçte üst üste yenileme başlatılmaz.
Worker hatayı loglar ve sonraki aralıkta tekrar dener; API başlangıcı yenilemenin
tamamlanmasını beklemez. Host iptali ve timeout servise iletilir.

API boş veya henüz hazırlanmamış özeti mevcut satırlarla aynı şey saymaz:
başarılı fakat sıfır satışlı dönem HTTP 200 ve sıfır dönem tutarlarıdır.
Veritabanı erişim hataları güvenli HTTP 500 üretir; bağlantı veya SQL ayrıntısı
istemciye verilmez. Yenileme hatası mevcut snapshot'ı silmez.

## Uygulama Sırası

1. Issue #40: Yeni migration, başarılı durum kaydı, ortak yenileme servisi ve manuel runner.
2. Issue #41: Özet repository/service, yanıt metadata'sı ve ayrı HTTP endpoint.
3. Issue #42: Yapılandırılabilir worker, iptal/hata davranışı ve işletim rehberi.

Her uygulama görevi değişen davranışın gerekli kontrollerini içerir; ayrı bir
genel test veya benchmark aşaması açılmaz. Benchmark'ta elle kurulu view,
yeni migration uygulanmadan önce yalnızca hedefli SQL 0020 ile kaldırılacak.
Geliştirme/test hedeflerine uygulama migration'ı normal yoldan uygulanacak.
Eski migration ve tarihsel ölçümler değiştirilmeyecek.

## Kaynaklar ve Sınırlar

- `benchmarks/results/medium/revenue-materialized-view/README.md`: mevcut deney.
- [PostgreSQL 18: REFRESH MATERIALIZED VIEW](https://www.postgresql.org/docs/18/sql-refreshmaterializedview.html).
- [PostgreSQL 18: Read Committed](https://www.postgresql.org/docs/18/transaction-iso.html#XACT-READ-COMMITTED).

Bu belge tasarım kararıdır. Henüz özet endpoint'i, metadata migration'ı veya
worker uygulanmış ve doğrulanmış sayılmaz. Üretim erişim denetimi, çok kiracılı
SaaS, dağıtık kuyruk ve Dashboard geçişi bu kararın kapsamı dışındadır.
