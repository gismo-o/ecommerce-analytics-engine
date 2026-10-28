# Gelir Özeti Yenileme Doğrulaması

M11 / Issue #40. Kaynak: migration 0004 ve RevenueSummaryRefresher.

## Manuel Akış

`scripts/run-revenue-summary-refresh.ps1`, üç hedefte ilk doldurmayı ve
benchmark'ta ikinci çağrıyı çalıştırır. İlk kurulumda InitialFill/sürüm 1,
sonraki başarıda Concurrent/sürüm 2 beklenir. Tekrar çalıştırmalar sürümü
ilerletir; veri ve metadata birlikte yayımlanmalıdır.

Çalıştırma JSON'ları, katalog kontrolleri, benchmark günlük kaynak
karşılaştırması ve summary.json zaman damgalı alt dizinlerde saklanır.
Bu akışın başarılı olduğu kullanıcı tarafından bildirildi; kesin zamanlar
ve sürümler ham JSON belgelerinden incelenir.

## Hedefli Transaction Kontrolleri

`scripts/test-revenue-summary-refresh.ps1`, yalnızca dört testi çalıştırır:

| Test | Doğrulanan davranış |
| --- | --- |
| Held_refresh_lock_skips_without_advancing_snapshot | Başka bağlantının kilidi varken atlama; snapshot ve zamanlar değişmez |
| Metadata_failure_rolls_back_refreshed_rows_and_snapshot | Yeni satış eklenip metadata hatası üretildiğinde view içeriği ve metadata birlikte geri alınır |
| Caller_cancellation_rolls_back_a_blocked_refresh | Aktif SQL metadata kilidinde beklerken caller iptali eski snapshot'ı korur |
| Deadline_rolls_back_a_blocked_refresh | Aynı kontrollü beklemede süre sınırı TimeoutException üretir; eski snapshot korunur |

Testler sadece ecommerce_analytics_tests üzerinde çalışır. Çalıştırıcı
mevcut yerel bağlantıdan açıkça bu hedefi seçer ve önceki test değişkenini
işlem sonunda geri yükler. xUnit collection bu testleri diğer collection'larla
paralel çalıştırmaz. Sabit uzun uyku yerine pg_stat_activity ile beklenen
SQL kilit durumu gözlenir; timeout testi gerçek beş saniyelik süreyi kullanır.

Test hazırlığı başarılı snapshot ürettiğinden sürüm ilerleyebilir.
Rollback testi kendine ait müşteri/kategori/ürün/sipariş/kalem ve geçici
trigger/function oluşturur; finally bloğunda bunları kaldırır. Kaynak referans
kayıtlar değiştirilmez. Süreç zorla sonlandırılırsa temizlik tamamlanmayabilir;
identity sayaçlarında boşluk oluşması normaldir.

Başarı, ilgili zaman damgalı `*-tests/` alt dizinindeki TRX ve summary.json ile
doğrulanır. Test paketi hazırlanmış olması testlerin geçtiği anlamına gelmez.

```powershell
.\scripts\test-revenue-summary-refresh.ps1
```

Bu kontroller worker zamanlamasını, HTTP summary endpoint'ini veya üretim
ölçeğini doğrulamaz; bunlar sonraki M11 görevlerinin kapsamıdır.
