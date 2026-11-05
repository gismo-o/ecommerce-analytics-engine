# Dashboard Demo Akışı

Amaç, mevcut analitikleri 5–7 dakikalık bir sunumda gerçek uygulama üzerinden
göstermek. Yeni benchmark, yeni feature veya tam test paketini yeniden çalıştırma
adımı yoktur. [Kurulum rehberi](getting-started.md) API ve Dashboard'un birlikte
nasıl başlatılacağını açıklar.

## Veri ve Ortam

Bu beklenen değerler yalnızca [referans veri](database/reference-dataset.md)
üzerindedir. Dev DB'de referans dışı satışlar varsa API bunları da analiz eder;
demo sayılarına ulaşmak için bilinmeyen verileri silme. Önce veri kapsamını incele.
Referans veriyi yeniden yüklemek gerekirse rehberdeki açık seed adımını kullan.

- Dashboard: `http://localhost:5080`.
- API: `http://localhost:5156`; `/health/ready` HTTP 200/healthy.
- Yerel geliştirme DB'si: `ecommerce_analytics`.
- Raporlama saat dilimi: Europe/Istanbul; parasal analizler TRY.
- Bitiş tarihleri hariçtir; referans dönem 2026-01-01–2026-04-01.

## 1. Genel Bakış

`http://localhost:5080/` adresini aç. Başlangıç 01.01.2026, bitiş 01.04.2026
seçili olsun; Uygula düğmesine bas.

| Gösterge | Beklenen değer |
| --- | ---: |
| Toplam gelir | 650,00 TRY |
| Tamamlanmış sipariş | 5 |
| Ortalama sipariş tutarı | 130,00 TRY |

Günlük gelir çizgisi ve 7 günlük hareketli ortalamayı göster. Bir günün değerini
gösterip günlük veri tablosunu aç. Satış olmayan günlerin sıfırla seriye dahil
edilmesini açıkla. Ortalama penceresi ekranın sunduğu 7 gündür; aşağıdaki API
örneklerinde farklı pencere seçilebilir.

Anlatım: Gelir, güncel ürün fiyatından değil sipariş kalemindeki tarihsel fiyat
ve indirimden hesaplanır. Pending/cancelled siparişler dışarıda kalır.

## 2. Ürünler ve Kategoriler

`http://localhost:5080/products` adresinde aynı tarih aralığı, revenue metriği,
10 sonuç limiti ve boş kategori filtresi kullan.

| Ürün | Gelir (TRY) | Adet |
| --- | ---: | ---: |
| REF-P001 — Klavye | 280,00 | 3 |
| REF-P002 — Mouse | 150,00 | 3 |
| REF-P003 — Defter | 120,00 | 5 |
| REF-P004 — Kalem Seti | 100,00 | 3 |

Kategori gelirleri REF-CAT01 için 430,00 TRY; REF-CAT02 için 220,00 TRY.
Quantity metriğine geç: Defter 5 adetle öne çıkar, 3 adetli ürünler aynı
DENSE_RANK değerini paylaşır. Sonuç limiti satır sayısını sınırlar.
REF-CAT01 filtresiyle kategorinin ürünlerini göster; sonra filtreyi temizle.

Anlatım: Pasif Kalem Seti'nin geçmiş satışları korunur. Kategori başına Top-N
SQL deneyi bu genel sıralama ekranından ayrı bir sorgudur.

## 3. Müşteri RFM

`http://localhost:5080/customers` adresini aç. Analiz tarihi 01.04.2026,
isteğe bağlı başlangıç boş ve limit 100 olsun.

| Müşteri | Recency | Frequency | Monetary (TRY) | RFM kodu | Segment |
| --- | ---: | ---: | ---: | --- | --- |
| REF-C001 | 59 | 2 | 375,00 | 422 | promising |
| REF-C002 | 27 | 2 | 180,00 | 522 | promising |
| REF-C003 | 45 | 1 | 95,00 | 411 | promising |

Tablodaki sıra, yukarıdaki belgedeki satır sırasıyla aynı olmak zorunda değildir;
değerleri müşteri koduna göre karşılaştır. Dashboard segmenti Türkçe etiketle
gösterebilir. Siparişi olmayan REF-C004 listelenmez.

Anlatım: Recency son alışverişten geçen gün, frequency tamamlanmış sipariş
sayısıdır; aynı siparişin çok kalemi müşteriyi daha sık alışveriş yapmış göstermez.
fixed-v1 kuralları deterministiktir; bu sürümde eğitilmiş bir tahmin modeli yoktur.

## 4. Cohort Retention

`http://localhost:5080/cohorts` adresinde cohort başlangıcı 01.01.2026,
cohort bitişi 01.03.2026, gözlem bitişi 01.04.2026 olsun.

| Cohort | Büyüklük | Ay 0 | Ay 1 | Ay 2 |
| --- | ---: | ---: | ---: | --- |
| Ocak 2026 | 2 | %100 | %50 | %50 |
| Şubat 2026 | 1 | %100 | %0 | Gözlemlenmedi |

Anlatım: Cohort, müşterinin ilk tamamlanmış alışveriş ayıdır. Şubat Ay 2,
Nisan'a denk gelir ve gözlem sınırının dışında kalır; bu hücre %0 ile eş tutulmaz.
Masaüstünde ısı haritasını göster. Mobil görünümde dönem kartları kullanılır.

## 5. İsteğe Bağlı API Gösterimi

Summary'yi göstereceksen ortak CLI ile önceden doldur. Canlı ve materialized
yanıtların aynı dönemde aynı gelir/sipariş sonuçlarını verdiğini, snapshot
metadata'sının yalnızca summary yanıtında bulunduğunu açıkla.

```text
http://localhost:5156/api/analytics/revenue?startDate=2026-01-01&endDate=2026-04-01&interval=monthly
http://localhost:5156/api/analytics/revenue/summary?startDate=2026-01-01&endDate=2026-04-01&interval=monthly
```

Aylık gelirler Ocak 255, Şubat 265, Mart 130 TRY; sipariş sayıları 2, 2, 1.
Summary'nin bayatlık yaşı sorgu anına bağlıdır; belirli bir `isStale=false`
sonucu veya snapshot sürüm numarası ekran görüntüsü için sabit varsayılmaz.
Bu JSON örneği referans demodur, performans benchmark'ı değildir.

## Demo Görüntülerinin Kaydı

Yükleme tamamlandıktan sonra dört gerçek sayfanın ekran görüntüsünü al:

| Sayfa | Repository'deki hedef dosya |
| --- | --- |
| Genel Bakış | `docs/demo/screenshots/overview.png` |
| Ürünler ve Kategoriler | `docs/demo/screenshots/products.png` |
| Müşteri RFM | `docs/demo/screenshots/customers.png` |
| Cohort | `docs/demo/screenshots/cohorts.png` |

Filtre ve ilgili sonuçlar görünsün; uzun sayfalarda sonuç bölümüne odaklan.
Gerçek referans veri dışında kişisel müşteri bilgisi, terminal parolası veya
başka hesap sayfaları bu görüntülere dahil edilmez. Test/CI ekranları Dashboard
görüntülerinin yerine geçmez.

Genel Bakış, ürün/kategori, RFM ve cohort değerleri 5 Kasım 2026'da gözlendi ve
[ekran görüntüsü kaydına](demo/screenshots/README.md) eklendi. Referans değerler
yukarıdaki tablolarla eşleşiyor. Cohort'ta mobil kartları masaüstünde de gösteren
CSS media kapsamı düzeltildi; son görüntüde yalnızca masaüstü tablo gösterimi
ve doğru retention değerleri gözlendi.
Bu gerçek yerel demo gözlemidir;
bağımsız temiz kurulum kontrolü ve sürüm yayımlama son kapanış paketinde yapılır.
