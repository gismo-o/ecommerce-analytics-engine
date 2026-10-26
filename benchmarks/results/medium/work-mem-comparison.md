# Aylık Gelir Sorgusu — work_mem Karşılaştırması

Issue: #33
Tarih: 2026-10-26
Veri seti: medium, generator v1, seed 42
Hacim: 100.000 sipariş, 300.070 sipariş kalemi

## Yöntem

Aynı veri, sorgu ve indekslerle yalnızca work_mem değiştirildi.

Ayar SET LOCAL ile salt okunur transaction içinde uygulandı.
Transaction sonunda önceki değere döndü.

Çalıştırma sırası: 4 MB → 32 MB → 32 MB → 4 MB.

## Ölçümler

| Sıra | work_mem | Execution Time | Sıralama                       |
| ---- | -------- | -------------: | ------------------------------ |
| 1    | 4 MB     |     520.922 ms | external merge, Disk: 10288 kB |
| 2    | 32 MB    |     540.359 ms | quicksort, Memory: 19138 kB    |
| 3    | 32 MB    |     511.912 ms | quicksort, Memory: 19138 kB    |
| 4    | 4 MB     |     455.063 ms | external merge, Disk: 10288 kB |

| Ayar  | İki ölçümün ortalaması |
| ----- | ---------------------: |
| 4 MB  |             487.993 ms |
| 32 MB |             526.136 ms |

İlk keşif çalıştırmasındaki 496.498 ms bu ortalamalara dahil edilmedi.

## Bulgular

32 MB ayarı sıralamanın bellekte tamamlanmasını sağladı.
İlk keşif planında geçici buffer okuma/yazması görülmedi.

Karşılaştırmalı ölçümlerde tutarlı bir hızlanma gözlenmedi.
32 MB ortalaması bu örneklerde yaklaşık %7,8 daha yüksek çıktı.

İki tekrar, kalıcı bir performans farkını veya farkın nedenini
belirlemek için yeterli değildir. Disk sıralamasının kaldırılması,
bu sorguda toplam sürenin azalmasını garanti etmedi.

## Karar ve Bellek Maliyeti

Bu deney kalıcı work_mem artışını desteklemiyor.
Sunucu ve uygulama yapılandırması değiştirilmedi.

work_mem sorgunun tamamı için tek bir bellek sınırı değildir.
Birden fazla sıralama/hash işlemi, paralel çalışanlar ve eşzamanlı
sorgular toplam bellek tüketimini artırabilir.

## Dosyalar

- ../../sql/0006_monthly_revenue_work_mem_32mb.sql
- ../../sql/0007_monthly_revenue_work_mem_4mb.sql
- work-mem-32mb-initial.txt
- work-mem-4mb-run-01.txt
- work-mem-4mb-run-02.txt
- work-mem-32mb-run-01.txt
- work-mem-32mb-run-02.txt
