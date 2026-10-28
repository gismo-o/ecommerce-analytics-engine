# Gelir Özeti API Doğrulaması

M11 / Issue #41. Uygulama başlangıcı: a869df8a78bfa246f2fc18b3ff426706a313a3ca.
Branch: feat/revenue-summary-api.

## Elle Gözlenen Sonuç

Kullanıcının paylaştığı GET /api/analytics/revenue/summary yanıtı
manual-summary-response.json içinde anlamı korunarak biçimlendirildi.
Bu dosya yeni bir otomatik çalıştırmanın çıktısı değildir; kullanıcı tarafından
paylaşılan gerçek yanıtın kaydıdır.

2026-01-01 dahil / 2026-04-01 hariç monthly isteğinde gelirler 255, 265, 130 TRY;
sipariş sayıları 2, 2, 1. dataSource=materialized, snapshot sürümü 1.
Başlangıç zamanı 2026-10-28T16:07:27.447316Z, bitiş zamanı
2026-10-28T16:07:27.524198Z, ageSeconds=3869, isStale=true.
3869 saniye 900 saniyelik varsayılan eşiği aştığından eskilik bilgisi beklenen değerdedir.

## Uygulama

Endpoint, RevenueRequestParser ile aynı tarih ve gruplama kurallarını kullanır.
Başarılı snapshot yoksa doldurulmamış view'ın satırlarına dokunmadan 503 ve
code=revenue_summary_not_ready döner. Eksik veya tutarsız şema normal hazırlık
durumu sayılmaz; mevcut güvenli 500 yoluna gider.

Hazır verinin metadata'sı ve dönemleri tek SELECT içinde okunur. SQL,
database/queries/revenue_summary.sql dosyasından RevenueSummary.Read.sql adıyla
Infrastructure'a gömülür. Tarih filtresi günlük özetlere gruplamadan önce uygulanır;
takvim serisi sıfır satışlı dönemleri korur.

RevenueSummary:MaxSnapshotAge varsayılan 00:15:00; pozitif süre başlangıçta doğrulanır.
TimeProvider kullanılır; yaş yenileme başlangıcından hesaplanır, negatif yaş sıfır olur.
AgeSeconds aşağı yuvarlanır; isStale yuvarlanmamış sürenin eşiğe ulaşmasına göre belirlenir.
GET yenilemez. Worker sonraki #42 görevidir.

## Tek Komutla Hedefli Kontroller

API çalışıyorsa derleme kilidini önlemek için ilgili terminalde Ctrl+C ile durdurun.
PostgreSQL açık kalır. Proje kökünde, geçerli Analytics bağlantısının tanımlı olduğu
terminalde:

```powershell
.\scripts\test-revenue-summary-api.ps1
```

Çalıştırıcı test bağlantısını açıkça ecommerce_analytics_tests veritabanına yönlendirir;
AnalyticsDb ve AnalyticsTestDb değişkenlerinin önceki değerlerini finally ile geri yükler.
Kaynak testlerde de Npgsql üzerinden tam test veritabanı adı doğrulanır.
Hassas bağlantı metni kayıtlara yazılmaz.

| Grup | Vaka | Amaç |
| --- | ---: | --- |
| RevenueSummaryServiceTests | 6 | Negatif yaş, sıfır yaş, eşik altı/eşit/üstü ve olmayan snapshot |
| RevenueSummaryEndpointTests | 8 | Aylık sözleşme/canlı eşitlik, günlük sınır, kısmi ay, sıfır günler, 400/503, güvenli 500, gerçek doldurulmamış view, concurrent yayın |
| Mevcut RevenueEndpointTests içinden iki vaka | 2 | Canlı aylık yanıt ve sıfır satış günleri |
| Toplam | 16 | Hedefli kontrol seti |

Hedefli kontroller başarıyla tamamlandı. Sayımlar ve kayıt yolu aşağıdadır.

## Son Doğrulama Sonucu

Kayıt dizini: `docs/verification/revenue-summary-api/20261028T172644378Z-tests`.
Kaydedilen UTC zamanı: `2026-10-28T17:27:12.3256877Z`.
Test veritabanı: `ecommerce_analytics_tests`.

| Grup | Toplam | Başarılı | Başarısız | Çıkış |
| --- | ---: | ---: | ---: | ---: |
| Güncellik hesabı | 6 | 6 | 0 | 0 |
| Summary HTTP/PostgreSQL ve iki canlı gelir kontrolü | 10 | 10 | 0 | 0 |
| Toplam | 16 | 16 | 0 | 0 |

`summary.json` içinde AllChecksPassed=true. Grup console.txt kayıtları aynı
dizinde saklanır; TRX dosyaları yerel çalıştırmada üretilir. Test kaydı ile mevcut
test/SQL dosyalarının SHA256 değerleri commit hazırlığında karşılaştırıldı.
Son boş satır düzenlemesi varsa önceki/sonraki hash'ler eof-normalization.json
ile kaydedilir; asıl test sonucu ve test anındaki hash'ler değiştirilmez.
Bu sayımlar performans veya worker doğrulaması anlamına gelmez.

## PostgreSQL Kontrollerinin Temizliği

Yeni integration testleri #40'ın paralellik kapalı collection'ını kullanır.
Yenileme hazırlığı ve concurrent test temizliği başarılı snapshot sürümünü ilerletebilir.

Hazır değil testi, yalnızca test veritabanında session advisory lock tutarken
view'ı WITH NO DATA ve metadata'yı sürüm 0 durumuna geçirir. İstekten sonra kaynak
satırları değiştirmeden view'ı yeniden doldurur ve yakaladığı metadata'yı aynı
transaction'da geri yükler. Son olarak bütün günlük satırlar ve metadata karşılaştırılır.
Bu sıfırlama ve doğrudan REFRESH yalnızca kontrollü test fixture'ıdır; normal
işletim yolu #40'ın ortak yenileme servisidir.

Concurrent test kendine ait 2096 tarihli müşteri/kategori/ürün/sipariş/kalem oluşturur.
Metadata UPDATE kontrollü bir satır kilidinde beklerken HTTP eski sürümü ve eski
tutarı görmelidir. Commit sonrasında yeni sürüm ve yeni tutar birlikte görülmelidir.
Beklenen kilit pg_stat_activity üzerinden gözlenir; sabit uzun uyku kullanılmaz.
Finally bloğu kendi kaynak kayıtlarını siler ve özeti tekrar yenileyerek fixture'ı
saklanan veriden de kaldırır. Identity sayaçlarında boşluk oluşabilir.

Kontroller sırasında başka bir süreç test DB'sinin kaynak verisini değiştirmemelidir.
Süreç zorla sonlandırılırsa veya bağlantı temizliği engellerse finally tamamlanmayabilir.
Referans veri, migration 0004 ve yerel PostgreSQL hazırlığı gereklidir.

## Sınırlar

Bu set yük/performans, HTTP istemci iptali veya worker zamanlaması ölçümü değildir.
Program ve uygulama kaynağı bu pakette yeniden değiştirilmez.

Teknik kaynaklar:
- https://www.postgresql.org/docs/18/sql-refreshmaterializedview.html
- https://www.postgresql.org/docs/18/transaction-iso.html
