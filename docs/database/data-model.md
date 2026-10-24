# Temel Veri Modeli ve Analitik Kurallar

## 1. Amaç

Gelir, ürün sıralaması, kategori performansı, RFM, cohort ve gelir
eğilimi analizlerini destekleyen ilişkisel veri modelini tanımlamak.

Bu belge tasarımı açıklar. Tablolar ayrı SQL migration ile oluşturulacaktır.

## 2. Temel Kararlar

- Tablolar `analytics` şemasında tutulur.
- Tablo ve kolon adları `snake_case` kullanır.
- Kimlikler `bigint GENERATED ALWAYS AS IDENTITY` olarak tanımlanır.
- Parasal değerler `numeric(18,2)` kullanır.
- İlk sürüm yalnızca TRY para birimini destekler.
- Olay zamanları `timestamptz` olarak saklanır.
- Raporlama saat dilimi `Europe/Istanbul` olur.
- Tarih aralıklarında başlangıç dahil, bitiş hariç tutulur.
- Kimlik ve ilişkiler için primary key ve foreign key kullanılır.
- Performans indeksleri ölçümler sonucunda ayrı çalışmalarda eklenir.
- Primary key ve unique kısıtlarının oluşturduğu indeksler
  başlangıç modelinin bir parçasıdır.

## 3. İlişkiler

| Üst tablo  | Alt tablo   | İlişki                                              |
| ---------- | ----------- | --------------------------------------------------- |
| customers  | orders      | Bir müşterinin birden fazla siparişi olabilir       |
| categories | products    | Bir kategorinin birden fazla ürünü olabilir         |
| orders     | order_items | Bir siparişin birden fazla kalemi olabilir          |
| products   | order_items | Bir ürün birden fazla sipariş kaleminde bulunabilir |

Her sipariş bir müşteriye, her ürün bir kategoriye bağlıdır.
Her sipariş kalemi bir siparişe ve bir ürüne bağlıdır.

## 4. Tablolar

Aksi belirtilmedikçe bütün kolonlar NOT NULL olacaktır.

### 4.1. customers

Analizlerde kullanılacak sentetik müşteri kayıtlarını tutar.
İlk sürümde ad, telefon ve adres gibi kişisel bilgiler saklanmaz.

| Kolon         | Tip             | Kural                        |
| ------------- | --------------- | ---------------------------- |
| customer_id   | bigint identity | Primary key                  |
| customer_code | varchar(50)     | Unique, boş olamaz           |
| created_at    | timestamptz     | Varsayılan CURRENT_TIMESTAMP |

### 4.2. categories

Ürün kategorilerini tutar. İlk sürümde kategori hiyerarşisi yoktur.

| Kolon         | Tip             | Kural                        |
| ------------- | --------------- | ---------------------------- |
| category_id   | bigint identity | Primary key                  |
| category_code | varchar(50)     | Unique, boş olamaz           |
| category_name | varchar(150)    | Boş olamaz                   |
| created_at    | timestamptz     | Varsayılan CURRENT_TIMESTAMP |

### 4.3. products

Ürünlerin güncel bilgilerini tutar.

| Kolon         | Tip             | Kural                        |
| ------------- | --------------- | ---------------------------- |
| product_id    | bigint identity | Primary key                  |
| category_id   | bigint          | Foreign key → categories     |
| sku           | varchar(64)     | Unique, boş olamaz           |
| product_name  | varchar(200)    | Boş olamaz                   |
| current_price | numeric(18,2)   | Sıfır veya pozitif           |
| is_active     | boolean         | Varsayılan true              |
| created_at    | timestamptz     | Varsayılan CURRENT_TIMESTAMP |

`current_price`, geçmiş satış gelirlerini hesaplamak için kullanılmaz.

İlk sürümde ürünün kategorisi satış geçmişi oluştuktan sonra
değiştirilmez. Geçmiş kategori değişikliklerinin izlenmesi kapsam dışıdır.

### 4.4. orders

Siparişin müşterisini, durumunu ve zamanlarını tutar.

| Kolon         | Tip             | Kural                                     |
| ------------- | --------------- | ----------------------------------------- |
| order_id      | bigint identity | Primary key                               |
| order_number  | varchar(50)     | Unique, boş olamaz                        |
| customer_id   | bigint          | Foreign key → customers                   |
| status        | varchar(20)     | pending, completed veya cancelled         |
| currency_code | varchar(3)      | Varsayılan TRY; yalnızca TRY kabul edilir |
| ordered_at    | timestamptz     | Sipariş oluşturulma zamanı                |
| completed_at  | timestamptz     | Nullable; tamamlanma zamanı               |

Durum ve zaman kuralları:

- `completed` siparişlerde `completed_at` dolu olmalıdır.
- `pending` ve `cancelled` siparişlerde `completed_at` NULL olmalıdır.
- `completed_at`, `ordered_at` değerinden önce olamaz.
- Bu kurallar CHECK kısıtlarıyla korunur.

Sipariş toplamı ayrı bir kolonda saklanmaz.
Toplam, sipariş kalemlerinden hesaplanır.

### 4.5. order_items

Satış anındaki fiyatı ve indirimi saklar.

| Kolon           | Tip             | Kural                            |
| --------------- | --------------- | -------------------------------- |
| order_item_id   | bigint identity | Primary key                      |
| order_id        | bigint          | Foreign key → orders             |
| line_number     | integer         | Sıfırdan büyük                   |
| product_id      | bigint          | Foreign key → products           |
| quantity        | integer         | Sıfırdan büyük                   |
| unit_price      | numeric(18,2)   | Sıfır veya pozitif               |
| discount_amount | numeric(18,2)   | Varsayılan 0; sıfır veya pozitif |

Ek kısıtlar:

- `(order_id, line_number)` birlikte unique olmalıdır.
- `discount_amount`, `quantity * unit_price` değerini aşamaz.
- Aynı ürün bir siparişte farklı kalemlerde bulunabilir.
- `unit_price`, satış anındaki fiyatın kopyasıdır.
- Ürünün güncel fiyatının değişmesi geçmiş kalemleri değiştirmez.
- Kalem geliri ayrı bir kolonda tutulmaz; hesaplanır.

## 5. Veri Bütünlüğü ve Silme Politikası

- Bütün foreign key ilişkileri ON DELETE RESTRICT kullanır.
- Bağlı siparişleri olan müşteri silinemez.
- Bağlı ürünleri olan kategori silinemez.
- Siparişlerde kullanılan ürün silinemez.
- Kalemleri olan sipariş doğrudan silinemez.
- Satıştan kaldırılan ürünler `is_active = false` ile işaretlenir.
- Metin alanlarında yalnızca boşluk içeren değerler CHECK ile engellenir.
- Kodlar ve SKU değerleri veri üretiminde standart büyük harfle oluşturulur.

Bir siparişin en az bir kalem içermesi, basit foreign key veya
satır CHECK kısıtıyla garanti edilmez.

Tamamlanmış siparişin en az bir kalemi bulunması ve müşteri/sipariş
zamanlarının tutarlılığı veri üretimi veya uygulama işlem akışında
sağlanacak; integration testleriyle doğrulanacaktır.

İlk sürümde bunlar için trigger eklenmez.

## 6. Gelir Hesaplama Kuralları

Kalem geliri:

```text
quantity * unit_price - discount_amount
```

Sipariş geliri, siparişin bütün kalemlerinin gelir toplamıdır.

- Yalnızca `completed` siparişler analize dahil edilir.
- Analitik tarih filtresi `completed_at` üzerinden uygulanır.
- İndirim, birim başına değil kalemin tamamı için tutulan değerdir.
- Vergi ve kargo ayrı modellenmez.
- Hesaplanan metrik ürün satış geliridir; muhasebe kârı değildir.
- İade, kısmi iade ve çoklu para birimi ilk sürüm kapsamı dışındadır.
- Tamamlanmış siparişler ve kalemleri değişmez kabul edilir.

Sipariş sayıları hesaplanırken kalemlerle yapılan JOIN nedeniyle
aynı siparişin birden fazla kez sayılması engellenmelidir.

## 7. Analitik Senaryolar

### 7.1. Günlük ve Aylık Gelir

- Tamamlanma zamanı raporlama saat dilimine dönüştürülür.
- Gelir gün veya ay bazında gruplanır.
- Gelir, sipariş sayısı ve dönem bilgisi döndürülür.
- Veri olmayan dönemler sıfır gelir ve sıfır siparişle gösterilir.

### 7.2. Ürün Sıralaması

- Yalnızca tamamlanmış sipariş kalemleri kullanılır.
- Sıralama metriği toplam adet veya kalem geliri olabilir.
- Eşit metrik değerlerinde aynı sıralama için DENSE_RANK kullanılır.
- Sonuçların gösterim sırası metrik azalan, product_id artan olur.
- Sonuç limiti satır sayısını sınırlar; eşitlikler limiti genişletmez.
- Pasif ürünlerin geçmiş satışları analize dahil edilir.

### 7.3. Kategori Performansı

- Ürünlerin kategori ilişkisi üzerinden hesaplanır.
- Kalem geliri ve satılan adet kategori bazında toplanır.
- İlk sürümde ürün kategorilerinin değişmediği varsayılır.

### 7.4. RFM

Analiz anı hariç olmak üzere, önceki tamamlanmış siparişler kullanılır.

- Recency: Son alışverişin yerel tarihi ile analiz anının
  yerel tarihi arasındaki gün farkı.
- Frequency: Farklı tamamlanmış sipariş sayısı.
- Monetary: İlgili siparişlerin toplam ürün satış geliri.
- Hiç tamamlanmış siparişi olmayan müşteriler RFM sonucuna alınmaz.
- İsteğe bağlı başlangıç tarihi verilirse üç metrik de aynı
  gözlem aralığındaki siparişlerden hesaplanır.
- Skor eşikleri, segment adları ve eşit değerlerin ele alınışı
  RFM geliştirme görevinde ayrıca belgelenecektir.

### 7.5. Cohort

- Cohort, müşterinin ilk tamamlanmış siparişinin yerel ayıdır.
- İlk satın alma, yalnızca rapor aralığından değil tüm geçmişten bulunur.
- Dönemler arasındaki fark takvim ayı olarak hesaplanır.
- Her müşteri bir etkinlik ayında yalnızca bir kez sayılır.
- Retention = aktif müşteri sayısı / cohort müşteri sayısı.
- Sıfırıncı ayın retention değeri %100 olur.
- Henüz tamamlanmamış gelecek dönemler sıfır retention olarak gösterilmez.

### 7.6. Gelir Eğilimleri

- Günlük gelir serisi, satış olmayan günleri de içerir.
- Kümülatif gelir rapor başlangıcından itibaren hesaplanır.
- Hareketli ortalama penceresi takvim günü sayısıyla belirlenir.
- Pencereye satış olmayan günler sıfır gelirle dahil edilir.
- Pencere tamamlanana kadar mevcut günlerin ortalaması kullanılır.
- Pencere, seçilen rapor aralığının dışına taşmaz.

## 8. Doğrulama Planı

SQL migration uygulandıktan sonra:

- Tablolar, kolonlar ve kısıtlar kontrol edilir.
- Geçersiz foreign key değerlerinin reddedildiği doğrulanır.
- Tekrarlanan kodların ve kalem numaralarının reddedildiği doğrulanır.
- Negatif fiyat, geçersiz adet ve aşırı indirimin reddedildiği doğrulanır.
- Sipariş durumu ile tamamlanma zamanının tutarlılığı kontrol edilir.
- Geçmiş satış gelirinin güncel ürün fiyatından etkilenmediği doğrulanır.
- Küçük ve sonucu bilinen veri kümesiyle analitik sonuçlar test edilir.

## 9. Sonraki Adım

Bu tasarıma göre aşağıdaki migration hazırlanacaktır:

`database/migrations/0002_create_core_tables.sql`

Mevcut `0001_create_analytics_schema.sql` dosyası değiştirilmeyecektir.
