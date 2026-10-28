# v1.0 Tamamlama Planı

Tarih: 28 Ekim 2026.

Kaynaklar: docs/requirements.md, mevcut repository ve başlangıç stratejik planı.
Bu belge, sonraki GitHub milestone/issue'larının açılmış olduğunu iddia etmez.
Kontrolde açık kalan mevcut görev #42'dir; sonraki paketler sırayla açılacaktır.

## Mevcut Çıktı

Gelir, ürün/kategori, RFM, cohort ve trend analitik API'leri; Blazor Dashboard;
referans ve benchmark veri üretimi; gelir indeksi/CTE/materialized view deneyleri;
snapshot metadata'sı ve summary API'si mevcuttur.

#42 worker kaynakları derlenmiş, yerel otomatik yenilemede sürüm 2'den 3'e çıkmış,
650 TRY ve 5 sipariş korunmuştur. Hedefli kapanış kontrolleri ve commit beklenir.

## Kapanış Paketleri

1. #42: Worker'ın gerekli zamanlama/hata/iptal kontrollerini, raporunu ve main birleştirmesini tamamla.
2. SQL/performans: Başlangıç planındaki kategori başına Top-N sorgusunu tamamla; pg_stat_statements ile sorgu istatistiklerini aç; benchmark DB'de sınırlı bir partitioning deneyi yap. Başlangıç/indeks/CTE/materialized sonuçlarını ve maliyetlerini son raporda birleştir.
3. İşletim: API canlılık ve DB hazır olma endpoint'lerini ekle ve gerekli hata durumlarını doğrula.
4. Tekrarlanabilirlik/CI: Temiz test DB oluşturma, migration ve referans veri hazırlığını otomatikleştir; GitHub Actions'ta build/unit/PostgreSQL kontrollerini çalıştır.
5. Dokümantasyon/demo: README, gerçek mevcut kapsam, SQL/mimari belgeleri, kurulum/çalıştırma/test komutları ve demo ekran görüntülerini güncelle. Başlangıç gereksinimlerindeki Dashboard kapsamı satırını mevcut ürünle uyumlu hale getir.
6. Yayın: Temiz kurulum ve CI sonuçlarını kontrol et; bilinen sınırlamaları kaydet; v1.0.0 etiketi ve sürüm açıklamasını yayımla.

Partitioning önce deney olarak değerlendirilir; canlı şema dönüşümü için ölçüme dayalı
ayrı karar gerekir. Kazanç yoksa bu sonuç da raporlanır. Bütün sorguları yeniden
optimize etme veya yeni genel test kampanyası bu kapanış planına eklenmez.
Mevcut doğru testleri kopyalamak yerine değişen davranışın gerekli kontrolleri kullanılır.

## Bitiş Ölçütü ve Tahmin

v1.0: temel analitikler ve Dashboard çalışır; temiz kurulum tekrarlanabilir;
gerekli testler ve CI başarılıdır; ölçümler gerçek kayıtlara dayanır; rehber ve
sürüm etiketi hazırdır.

Kalan altı paket için yaklaşık 20–35 saatlik planlama tahmini verildi.
Bu bir tarih veya süre garantisi değildir; CI/yerel ortam sorunları süreyi etkiler.
Mevcut kapsam sabit tutulacaktır. SaaS dönüşümü ayrı bir sonraki sürüm planıdır.
