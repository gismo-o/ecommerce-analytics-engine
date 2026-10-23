# ADR-0004: Performans Ölçüm Stratejisi

**Durum:** Kabul edildi  
**Tarih:** 2026-10-23

## Bağlam

Projenin temel hedeflerinden biri, yüksek hacimli e-ticaret verileri üzerinde çalışan analitik sorguların performansını iyileştirmek.

Optimizasyonların etkisini değerlendirebilmek için karşılaştırılabilir ve tekrarlanabilir ölçümlere ihtiyaç var.

## Karar

Performans testleri, optimizasyon öncesi (baseline) ve sonrası olmak üzere iki aşamada gerçekleştirilecek.

Ölçümlerde şu metrikler kullanılacak:

- **Execution Time:** SQL sorgusunun çalışma süresi.
- **API Latency:** API yanıt süresi (p50, p95, p99).
- **Throughput:** Saniyede işlenen istek sayısı.
- **Buffer Usage:** PostgreSQL bellek ve disk sayfası erişimleri.
- **Storage Size:** Tablo ve indekslerin kapladığı alan.

SQL sorguları `EXPLAIN (ANALYZE, BUFFERS)` ile incelenecek.

Testler aynı veri kümesi, sorgu parametreleri ve belgelenmiş ortam koşullarıyla tekrarlanacak. Her senaryo birden fazla kez çalıştırılacak.

## Optimizasyon Süreci

1. Başlangıç sorgusunun doğruluğunu kontrol et.
2. Sorgu planını ve performans değerlerini kaydet.
3. İndeksleme, partitioning veya materialized view gibi bir optimizasyon uygula.
4. Aynı koşullarda yeniden ölçüm yap.
5. Sonuçları ve olası maliyetleri karşılaştır.

## Gerekçe

- Performans iyileştirmelerini ölçülebilir verilerle göstermek.
- Sorgulardaki darboğazları belirlemek.
- Farklı optimizasyon yöntemlerini karşılaştırmak.
- Gereksiz indeks ve yapılandırmalardan kaçınmak.

## Sınırlamalar

Test sonuçları kullanılan donanım, veri dağılımı, önbellek durumu ve eşzamanlı yükten etkilenebilir.

Milyarlarca kayıt desteği, gerçek testlerle doğrulanmadıkça sağlanmış bir özellik olarak sunulmayacak.

## Sonuç

Performans kararları varsayımlara değil, tekrarlanabilir test sonuçlarına dayanacak. Elde edilen ölçümler proje dokümantasyonunda raporlanacak.
