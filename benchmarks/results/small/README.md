# Small Veri Seti — Aylık Gelir Başlangıç Ölçümü

## Veri Seti

- Üretici sürümü: v1
- Profil: small
- Seed: 42
- Müşteri: 1.000
- Kategori: 10
- Ürün: 100
- Sipariş: 10.000
- Sipariş kalemi: 30.011
- Tamamlanmış sipariş: 7.995

## Sorgu

Dosya: ../../sql/0002_monthly_revenue_baseline.sql

Tamamlanmış siparişlerin aylık gelirini ve sipariş sayısını hesaplar.

- Başlangıç: 2025-01-01, dahil
- Bitiş: 2026-01-01, hariç
- Saat dilimi: Europe/Istanbul
- Ölçüm: EXPLAIN (ANALYZE, BUFFERS)

## Sonuçlar

| Çalıştırma | Execution Time |
| ---------- | -------------: |
| 01         |      46.447 ms |
| 02         |      46.081 ms |

İlk keşif çalıştırmasında 79.378 ms gözlemlendi.

Her iki kayıtlı çalıştırmada:

- 12 aylık sonuç üretildi.
- Tarih filtresine 7.988 tamamlanmış sipariş girdi.
- Join sonucunda 23.953 sipariş kalemi işlendi.
- Üst plan düğümünde 443 shared buffer hit görüldü.
- Sıralama quicksort ile bellekte yapıldı; 2.062 kB kullanıldı.
- Orders ve order_items tablolarında sequential scan kullanıldı.

## Değerlendirme

Bu ölçümler yerel ortamda, bellekte bulunan veriyle alınmıştır.
Execution Time, PostgreSQL sorgu çalıştırma süresidir;
HTTP isteğinin veya dashboard yüklemesinin süresi değildir.

İki çalıştırma arasındaki süre farkı bir optimizasyon sonucu değildir.
Sonuçlar small veri setine aittir; büyük veri ve eşzamanlı yük
performansını göstermez.
