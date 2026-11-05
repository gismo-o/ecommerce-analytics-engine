# Dashboard Ekran Görüntüleri

Issue #49 kapsamında gerçek çalışan uygulamadan alınan görüntülerin kaydı.
Genel Bakış 5 Kasım 2026'da gözlendi: filtreler 01.01.2026 dahil–01.04.2026 hariç;
650,00 TRY gelir, 5 sipariş, 130,00 TRY ortalama ve günlük/7 günlük ortalama grafiği.
Kullanıcının sağladığı PNG'ler değiştirilmeden saklandı.

| Dosya adı | İçerik | Durum |
| --- | --- | --- |
| `overview.png` | Genel Bakış'ın tüm sayfa görünümü | Alındı; beklenen değerler görünüyor |
| `overview-detail.png` | 650 TRY / 5 sipariş / 130 TRY ortalama ve grafiğin yakın görünümü | Alındı; özgün ek görüntü |
| `products.png` | Referans ürün/kategori gelir ve adet tabloları | Alındı; gelir, adet ve sıralama değerleri eşleşiyor |
| `customers.png` | 01.04.2026 analizi; üç referans müşterinin RFM sonuçları | Alındı; ham metrikler, skorlar ve segmentler eşleşiyor |
| `cohorts.png` | Ocak/Şubat cohort'ları; %0 ve gözlemlenmeyen dönem ayrımı | Alındı; CSS düzeltmesinden sonra yalnız masaüstü tablo görünümü ve doğru değerler gözlendi |

[Demo rehberi](../../demo.md) filtreleri ve beklenen değerleri açıklar.
Dört gerekli sayfanın değerleri ve Cohort'un düzeltilmiş masaüstü görünümü gözlendi.
Genel Bakış için ek bir yakın görünüm de saklandı.
Identity değerlerinin değişmesi demo hatası değildir; kodlar ve analitik
değerler karşılaştırılır. Görüntülerdeki değerlerin gözlenmesi, bütün filtre ve
responsive davranışların bu oturumda yeniden test edildiği anlamına gelmez.

Cohort CSS'inde varsayılan mobil kart gizleme kuralı media bloğunun dışına
alındı; 650 px altı tablo/kart geçiş kuralı kaynak üzerinde kontrol edildi.
Bu kayıt masaüstü düzeltmesinden sonraki gerçek görüntüyü içerir; yeni bir dar
ekran görüntüsü veya bu oturumda yapılmış mobil etkileşim testi iddia etmez.

![Genel Bakış](overview.png)

![Genel Bakış yakın görünüm](overview-detail.png)

![Ürünler ve Kategoriler](products.png)

![Müşteri RFM Analizi](customers.png)

![Cohort Analizi](cohorts.png)
