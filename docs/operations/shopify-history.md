# Kalıcı Shopify sipariş geçmişi

Shopify aktarımı, aynı mağazanın doğrulanmış siparişlerini biriktirir. Aynı sipariş
tekrar geldiğinde eski hali güncellenir; satış veya iade ikinci kez eklenmez.
Kontrolde görünmeyen eski siparişler silinmez. CSV verileri Shopify geçmişine
eklenmez. CSV yayımlanınca CSV raporu, Shopify yayımlanınca o Shopify mağazasının
biriken geçmişi gösterilir. Mağazayı silmek geçmişi de kalıcı olarak siler.

## Kapsam ve kullanıcıya verilen bilgi

- İlk aktarım ve sonraki kontroller son 60 günde oluşturulmuş siparişleri alır.
- Mevcut `read_orders` izniyle 60 günden eski siparişlerdeki yeni iadeler veya
  değişiklikler kontrol edilemez. Daha önce alınan kayıtların son gözlenen hali
  korunur. Tam geçmiş veya tam güncellik iddiası yapılmaz.
- Raporda `source.historyStart` kaydedilen kontrol kapsamının başlangıcıdır;
  mağazanın ilk açıldığı tarih değildir. `windowStart/windowEnd` son kontrol
  aralığını, `fetchedAt` sağlayıcıdan alınma zamanını gösterir.
- Ürün satışları vergi ve kargodan ayrıdır. İade özgün sipariş gününe yazılır.
  Kâr ve nakit akışı hesaplanmaz. Eksik geçmişten yeni/sadık müşteri türetilmez.
- Test siparişleri ayrı, 30 günlük pilot önizlemesinde kalır; geçmişe yazılmaz.

## Güvenlik ve veri bütünlüğü

`commerce.shopify_order_history` anahtarı mağaza, Shopify alan adı ve platform
sipariş kimliğidir. Satırlar doğrulanmış, tam siparişin JSON temsilidir; ham API
yanıtı veya müşteri adresi saklanmaz. Bir siparişin satırları birlikte değiştirilir.
Kaybolan satır numaraları eski tutarları geride bırakmaz.

Tablo FORCE RLS, açık sahiplik filtreleri ve birleşik sahiplik foreign key'iyle
korunur. Geçmişin birleştirilmesi; bağlantı/onay/sürüm kontrollerinden sonra,
rapor yayımlama ve işi tamamlama ile aynı transaction içindedir. Daha eski kontrol
sonucu yeni gözlemi ezemez. Rapor, REPEATABLE READ altında kaynak ve geçmişi aynı
görüntüden okur. Kapatılan onay ve koparılan bağlantının geç işi yayımlanamaz.

İş biçimi 4'tür. Yeni Shopify işleri eski işçilere görünmez. Veritabanı tetikleyicisi
eski yazıcının geçmişi atlayarak yeni Shopify kopyası oluşturmasını reddeder.

## Kaynak sınırları

Bir aktarımın 500 sipariş / 10.000 satır / süre ve yanıt boyutu sınırları korunur.
İki kat uzun pencere bu sınıra daha erken ulaşabilir; sonuç sessizce kırpılmaz.
Bellekte hesaplanan beta raporu mağaza ve Shopify alan adı başına 100.000 satır,
beş yıllık kapsam ve mevcut para toplamı sınırlarıyla korunur. Sınırda transaction
geri alınır, otomatik güncelleme durur ve son başarılı rapor korunur. Eski veri
kendiliğinden silinmez. Daha büyük ölçek için SQL rapor toplulaştırma/sayfalama ve
Bulk Operations ayrı geliştirmedir.

## Güvenli yükseltme

1. Veritabanının yedeğini al ve geri yükleme yolunu doğrula. Eski API/işçi örneklerini
   durdur. Bu adım canlı ortamda otomatik çalıştırılmaz.
2. Ayrı migration hesabıyla `0015` dahil bekleyen migration'ları uygula.
3. `database/setup/0004_store_runtime_permissions.sql` dosyasını yeniden çalıştır.
   Runtime hesabının yeni geçmiş tablosunda DML izni olmalı; SUPERUSER/BYPASSRLS veya
   özel şemalarda/tablolarda sahiplik verilmez. Başlangıç kontrolü yeni tabloyu da denetler.
4. Yeni API ve işçileri birlikte başlat. Eski API yeni biriken raporu okuyamaz; yalnızca son kopyayı göstererek eksik toplam üretmesi de RLS ile engellenir. Eski uygulamaya dönmek Shopify yazımını
   engeller; migration dosyasını veya tetikleyiciyi silerek bu engeli kaldırma.
5. Önceki otomatik güncelleme onayı migration sırasında kapatılır. Yeni kapsam
   açıklandıktan sonra kullanıcı yeniden açar; eski kapsamla bekleyen Shopify önizlemeleri iptal edilir ve yeniden hazırlanır. CSV önizlemeleri korunur.

Migration elde kalan Shopify rapor kopyalarından her siparişin en son gözlemini
geri doldurur. FORCE RLS altında her hesap için transaction içi sahiplik bağlamı
kullanılır. Daha önce temizlenen kopyalar ve hiç alınmamış siparişler geri üretilemez.
Eski aktif rapor ilk başarılı yeni yayıma kadar aynı kopyayı göstermeye devam eder.

## Doğrulama ve sonraki adım

Entegrasyon testleri; tekrar aktarım, eksik sonraki pencere, 45 günlük siparişe
yeni iade, rapor kopyası temizliği, CSV ayrımı, mağaza silme, çapraz hesap/RLS,
CSRF, eski yazıcı ve FORCE RLS ile migration geri doldurmasını kapsar.
Chromium testi kapsam açıklamasını ve ayarları tek işlemle kullanmayı doğrular.

İmzalı [sipariş bildirimleri](shopify-webhooks.md) ayrı onayla mevcut kuyruğu uyandırabilir. `read_all_orders` izni istenmez. Bildirimde gelen tutar doğrudan yazılmaz; güncel API yeniden doğrulanır. Daha geniş geçmiş izni, zorunlu gizlilik/silme ve kaldırma olayları ayrıca tamamlanmalıdır. Canlı Shopify ve fiziksel cihaz pilotu ayrıca yapılmalıdır.
