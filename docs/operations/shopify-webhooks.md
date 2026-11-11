# Shopify sipariş bildirimleri

Sipariş veya iade değiştiğinde Shopify uygulamaya bildirim gönderir. Kullanıcı
önce otomatik güncellemeyi, sonra **Hızlı güncelleme** seçeneğini açık onayla açar.
API anahtarı, webhook adresi veya zamanlama formu kullanıcıya sorulmaz.
Saatlik kontrol devam eder; hızlı güncelleme bunu tamamlar.

## Bildirim nasıl işlenir?

1. API HTTPS, içerik türü, tek değerli başlıklar ve 1 MiB gövde sınırını denetler.
2. `X-Shopify-Hmac-Sha256`, JSON dönüştürülmeden **ham baytlar** üzerinden mevcut
   Shopify uygulama sırrıyla, sabit zamanlı karşılaştırmayla doğrulanır.
3. Alan adı sunucudaki bağlantı kaydına yönlendirilir. Sahip, mağaza, bağlantı,
   yetkilendirme ve otomatik/hızlı güncelleme onayı transaction içinde yeniden denetlenir.
4. Kalıcı makbuz ve artan bildirim sırası birlikte yazılır. Sağlayıcıya başarı
   ancak commit sonrasında döner. Veritabanı kesintisi başarı gibi yanıtlanmaz.
5. Mevcut kalıcı aktarım kuyruğu Shopify'dan güncel kayıtları yeniden alır;
   mevcut finansal mutabakat ve yayımlama kontrollerini uygular.
6. Yayımlama yalnızca iş başlarken alınan bildirim sırasını onaylar. İş sırasında
   yeni bildirim geldiyse bir sonraki kontrol yakın zamana planlanır; saatlik
   zamanın yazılması yeni bildirimi kaybettirmez.

Bildirimdeki tutarlar veya müşteri alanları satış tablosuna uygulanmaz.
Shopify'ın imzası başlıkları kapsamadığı için alan adı ve konu başlığı,
yıkıcı işlem yetkisi olarak kullanılmaz. Değiştirilmiş veya sırası bozuk başlık
en fazla ilgili bağlantının **kendi güncel API verisinin** yeniden kontrolünü
tetikleyebilir. İade ikinci kez düşülmez; eski olay yeni satış halini ezemez.

## Tekrarlar, kesintiler ve sınırlar

- Tekrar anahtarı alan adı, konu ve ham gövde özetinden oluşur. Teslim kimliğini
  değiştirerek aynı bildirim ikinci kez iş üretmez.
- Bir mağazanın bildirimleri birleştirilir. Yeni canlı iş en sık yaklaşık dakikada
  bir planlanır; işçi, API gecikmesi ve bekleyen önizleme nedeniyle sonuç birkaç
  dakika sürebilir. Anlık teslim veya kesin süre garantisi verilmez.
- Son 2.000 makbuz saklanır. Makbuz temizliği bekleyen bildirim sırasını silmez.
  Daha eski tekrar yeniden kontrol doğurabilir; finansal kayıt çoğaltmaz.
- Ham gövde, tutar, müşteri adı/e-postası/adresi kalıcı kayda veya loga yazılmaz.
  Makbuz; sahip/mağaza/yetki kimliği, konu, teslim kimliği, özet ve zamanı içerir.
- Uç nokta en fazla 16 eşzamanlı isteği kabul eder. Okuma ve kalıcı kayıt için
  beş saniyelik bütçe vardır. Başarısız kayıtta 503, yoğunlukta 429 sağlayıcı
  tekrarına izin verir. Normal kabul yolu dış API çağrısı yapmaz.
- Hızlı güncelleme kapatılınca yeni bildirimler iş üretmez. Saatlik otomatik
  kontrol açık kalır. Otomatiği kapatma, CSV yayımlama veya yeniden yetkilendirme
  hızlı güncellemenin eski onayını da geçersiz kılar.
- Sunucu veya uygulama yeniden başlasa da makbuz ve bekleyen sıra korunur.
  Kaçırılmış bildirimler için saatlik kontrol yedek yoldur.

Mevcut `read_orders` izninin 60 günlük sınırı değişmez. 60 günden eski bir
siparişe yeni iade bildirimi gelmesi eski siparişe erişim sağlamaz. İlk paketin
500 sipariş/10.000 satır aktarım ve biriken rapor sınırları korunur.

## Kurulum ve güvenli geçiş

Bu dosya işletmeci içindir; mağaza sahibinin kurulumu değildir.

1. Eski API ve işçileri durdur. Ayrı migration hesabıyla `0015` dahil migration'ları
   uygula. Ardından `database/setup/0004_store_runtime_permissions.sql` dosyasını
   tekrar çalıştır. Yeni tablolar FORCE RLS altındadır; runtime hesabına sahiplik
   veya BYPASSRLS verme.
2. Yeni API ve işçileri birlikte başlat. İş biçimi 5'tir; eski işçiler yeni işleri
   göremez. Eski yayımlayıcı yeni bildirim sırasını atlayarak Shopify sonucu yazamaz.
3. `integrations/shopify/webhooks.toml.example` parçasını mevcut Shopify uygulama
   yapılandırmasına ekle. Gerçek HTTPS API adresini kullan. Mevcut diğer uygulama
   ayarlarını koru; bu dosya tam uygulama yapılandırması değildir.
4. Mevcut uygulama için Shopify CLI üzerinden yapılandırmayı dağıt; yalnızca
   örnek dosyayı commit etmek abonelik kurmaz. `Shopify__ClientSecret` aynı
   uygulamanın sunucudaki sırrı olmalıdır. Gizli değeri sohbete veya Git'e koyma.
5. Teslim adresini doğruladıktan sonra `Shopify__WebhooksEnabled=true` ayarla.
   `Shopify__Enabled=true`, özel hesaplar ve aktarım işçisi de açık olmalı.
   Varsayılan kapalıdır; yapılandırılmamış özellik kullanıcıya sunulmaz.
6. Kullanıcı ilk raporu ve otomatik güncellemeyi onayladıktan sonra hızlı
   güncellemeyi açar. İlk doğrulanmış bildirim ve başarılı kontrol zamanı panelde
   görünür. Gerçek bir test mağazasında sipariş/iade ile pilot yap.

Bağlantı kullanıcı arayüzünden kapatılmış veya mağaza tanınmıyorsa doğrulanmış
bildirime aynı 200 yanıtı verilir; veri kaydedilmez. Kapalı özellik 404 döner.
İmzasız istek 401, desteklenmeyen konu veya bozuk JSON 400 döner.

## Kapsam ve yayın sınırı

Desteklenen konular: `orders/create`, `orders/updated`, `orders/paid`,
`orders/cancelled`, `refunds/create`. Bildirimler Shopify API'siyle yeniden
doğrulama içindir; tek siparişli artımlı/bulk senkronizasyon değildir.

`app/uninstalled`, `customers/data_request`, `customers/redact` ve `shop/redact`
bu uçta **işlenmez veya tamamlanmış gibi onaylanmaz**. Genel kullanıma açık Shopify
uygulaması dağıtılmadan önce zorunlu gizlilik talepleri, veri silme/erişim ve
kaldırma yaşam döngüsü ayrı doğrulanmış akışlarla tamamlanmalıdır. Bu paket özel
beta sipariş bildirimlerini sağlar; Shopify uygulama onayı veya production yayını
iddiası taşımaz. Bu çalışmada dış uygulama yapılandırması dağıtılmaz.

## Doğrulama

Testler; ham bayt imzası, değişen teslim kimliğiyle tekrar, eşzamanlı teslim,
bildirim sürerken yeni olay, kapatılan onay, CSV ayrımı, HTTP/CSRF, bozuk/büyük
istekler, kayıt kesintisinde tekrar, RLS ve eski işçi engelini kapsar. Shopify
API yanıtları taklit edilir; API ve PostgreSQL gerçektir. Chromium kullanıcı
onayını, bekleyen değişiklik durumunu ve kapatmayı doğrular.

Ölçüm: `Commerce.ShopifyWebhooks` / `shopify_webhook_receipt`; yalnızca sınırlı
sonuç etiketleri kullanılır. Müşteri, mağaza veya ham konu değeri metrik etiketi değildir.
