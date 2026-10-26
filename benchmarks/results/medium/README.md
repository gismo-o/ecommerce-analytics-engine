# Medium Veri Seti — Aylık Gelir Başlangıç Ölçümü

## Veri Seti

- Ölçüm tarihi: 2026-10-26
- Üretici: v1
- Profil: medium
- Seed: 42
- Veritabanı: ecommerce_analytics_benchmark
- Yükleme ve doğrulama süresi: 13,3999013 saniye

| Kayıt             |    Sayı |
| ----------------- | ------: |
| Müşteri           |  10.000 |
| Kategori          |      20 |
| Ürün              |   1.000 |
| Sipariş           | 100.000 |
| Sipariş kalemi    | 300.070 |
| Completed sipariş |  80.114 |
| Pending sipariş   |   9.897 |
| Cancelled sipariş |   9.989 |

Tüm tamamlanmış siparişlerin toplamları:

- Sipariş kalemi: 240.421
- Satılan adet: 721.041
- Gelir: 272.000.636,41 TRY

## Ölçüm Ortamı

- PostgreSQL: 18.6, Debian, x86_64
- work_mem: 4 MiB
- hash_mem_multiplier: 2
- shared_buffers: 128 MiB
- max_parallel_workers_per_gather: 2

PostgreSQL bilgileri ve tablo boyutları: database-context.txt
Makine ve Docker kaynak bilgileri: machine-context.txt

## Sorgu ve Yöntem

Sorgu: ../../sql/0002_monthly_revenue_baseline.sql

- Başlangıç: 2025-01-01, dahil
- Bitiş: 2026-01-01, hariç
- Saat dilimi: Europe/Istanbul
- Ölçüm: EXPLAIN (ANALYZE, BUFFERS)
- Ölçümden önce tablo istatistikleri ANALYZE ile yenilendi.
- Bir ısınma ve iki kayıtlı ölçüm çalıştırıldı.

## Süreler

| Çalıştırma             |     Small |     Medium |
| ---------------------- | --------: | ---------: |
| 01                     | 46.447 ms | 555.098 ms |
| 02                     | 46.081 ms | 538.971 ms |
| İki ölçümün ortalaması | 46.264 ms | 547.035 ms |

Medium ısınma çalıştırması: 575.474 ms.
Isınma süresi ortalamaya dahil edilmedi.

Sipariş sayısı 10 kat artarken gözlenen ortalama sorgu süresi
yaklaşık 11,8 kat arttı. Profillerde müşteri, kategori ve ürün
sayıları da değiştiğinden bu karşılaştırma yalnızca sipariş
sayısının etkisini izole eden bir deney değildir.

## Sorgu Planı Bulguları

İlk medium ölçümünde:

- 12 aylık sonuç üretildi.
- Tarih filtresine 79.995 tamamlanmış sipariş girdi.
- Join sonucunda 240.043 sipariş kalemi işlendi.
- Orders ve order_items tablolarında sequential scan kullanıldı.
- Üst plan düğümünde 4.302 shared buffer hit görüldü.
- Sıralama external merge ile yapıldı.
- Sıralama için 10.288 kB geçici disk alanı kullanıldı.
- Üst plan düğümünde temp read=1286, written=1290 görüldü.

Small ölçümünde sıralama bellekte quicksort ile yapılmıştı.

Üreticinin UTC tarih aralığı ile sorgunun İstanbul tarih sınırları
farklı olduğundan sorguya giren tamamlanmış sipariş sayısı,
veri setindeki toplam completed sipariş sayısından farklıdır.

## Değerlendirme ve Sınırlamalar

Bu sonuçlar optimizasyon öncesi yerel başlangıç ölçümleridir.
Small ve medium ölçümleri arasında sorgu ve indeks yapısı
değiştirilmedi.

Tablo okumaları önbellekten karşılanırken medium sıralaması
geçici disk kullanmıştır. Toplam süre artışının ne kadarının
sıralamadan kaynaklandığı ayrıca ölçülmemiştir.

İki tekrar, gözlenen süreleri belgelemek içindir; p95 veya
eşzamanlı yük kapasitesi hakkında sonuç çıkarılmaz.

Execution Time PostgreSQL sorgu süresidir; HTTP gecikmesini
ve dashboard yükleme süresini kapsamaz.
