# Shopify raporlarını otomatik güncelleme

İlk Shopify raporunu inceleyip yayımladıktan sonra **Raporları otomatik güncelle**
düğmesini kullanabilirsin. Açmadan önce hangi raporların değişeceği açıklanır.
Onay verirsen sunucu yaklaşık saatte bir siparişleri alır ve doğrulanmış sonucu
yayımlar. Uygulamayı açık tutman veya her aktarımı tekrar onaylaman gerekmez.

## Kapsamı bil

Her kontrolde son 60 günde oluşturulmuş siparişler yeniden alınır. Başarıyla
onaylanan siparişler aynı Shopify mağazasının kalıcı geçmişinde birleştirilir.
Aynı sipariş çoğaltılmaz; yeni iade siparişin önceki halini günceller. Pencereden
çıkan eski kayıtlar saklanır. Rapor kopyalarının temizlenmesi bu geçmişi silmez.

Bu, tüm mağaza geçmişinin alındığı anlamına gelmez. `read_orders` izniyle 60 günden
eski siparişlerdeki yeni değişiklikler kontrol edilemez. İadeler özgün sipariş
tarihine yazılır; rapor kâr veya nakit akışı değildir. Kapsam ve geçiş kuralları
[Shopify geçmişi](shopify-history.md) belgesindedir.

İsteğe bağlı [hızlı güncelleme](shopify-webhooks.md), imzalı sipariş bildirimleriyle daha erken kontrol başlatır. Kesin anlık eşitleme garantisi yoktur. Kontroller arasında yeni siparişler
rapora henüz yansımamış olabilir. Sunucu kapalı kalırsa açıldığında güncel dönem
bir kez hazırlanır; kaçan her saat için ayrı iş üretilmez. Yeni alan eşlemesi,
API anahtarı girişi veya zamanlama formu yoktur.

## Güvenli durdurma

- **Otomatik güncellemeyi kapat** devam eden işi de geçersiz kılar. Geç gelen
  sağlayıcı yanıtı raporları değiştiremez.
- Bağlantıyı kesmek veya Shopify iznini yeniden almak otomatik güncelleme onayını
  kaldırır. Yeniden bağlanmak bu tercihi kendiliğinden açmaz.
- CSV veya elle hazırlanan başka bir aktarımı yayımlamak otomatiği durdurur.
  Böylece kullanıcı tarafından seçilen veri sonraki kontrolde ezilmez.
- Bekleyen bir önizleme varsa yeni otomatik iş beş dakika ertelenir. Önizleme
  süresi dolunca mevcut temizlik işçisi kaydı kapatır.
- Geçici ağ sorunları mevcut kuyruk kurallarıyla en fazla üç kez denenir.
  Kalıcı tutar hatası, boş sonuç veya tükenen deneme otomatiği durdurur.
  Son başarılı rapor korunur; sebep bağlantı kartında gösterilir.

Sorunu giderdikten sonra otomatiği tekrar açabilirsin. Sonraki kontrol saati ve
son başarılı güncelleme kartta görünür. Mağazanın aktarım geçmişinde otomatik
işler ayrıca işaretlenir.

## İş ve veri mimarisi

`commerce.automatic_refresh` tek mağaza için sürekli onayı, bağlantının yetki
neslini ve son sonucu tutar. FORCE RLS ve açık sahiplik filtreleri uygulanır.
Küresel zaman taraması `operations.shopify_shop_claims.refresh_due_at` üzerinden
yalnızca kimlik ve zaman okur; erişim anahtarı veya satış verisi içermez.

Tarama en fazla 20 mağaza seçer. Her mağaza, ayrı sahiplik işlemi içinde
`FOR UPDATE SKIP LOCKED` ile alınır. Zaman ve onay kilit altında yeniden
kontrol edilir. İki API örneği aynı mağaza için iki iş oluşturamaz. İş ile sonraki
kontrol zamanı aynı transaction içinde kaydedilir. Kontroller, yoğunluğu dağıtmak
için bir saatten sonra mağazaya sabit 0–299 saniye gecikmeyle planlanır.

Otomatik iş mevcut kalıcı aktarım kuyruğunu kullanır. Hazırlama sonunda aynı
transaction içinde yayımlama kuyruğuna geçer. Hazırlama, yayımlama ve durdurma
mağaza kilidini önce alır. Yayımlama; onay neslini, bağlantıyı, kilit kimliğini,
veri sürümünü ve tutarları yeniden kontrol eder. Satışlar, başarı kaydı ve sonraki
kontrol saati birlikte kaydedilir.

Otomatik kopyaların son üçü tutulur. Daha eski otomatik satış satırları yeni
rapor başarıyla yayımlanan transaction içinde silinir. Elle yayımlanan en fazla
20 kopya ayrıca korunur. Veri sürümü artmaya devam eder; sürüm numarası depolama
kotası olarak kullanılmaz. Rapor okuması `REPEATABLE READ` transaction kullanır;
temizlik sırasında başlamış bir raporun satırları veya kaynağı karışmaz.
Aktarım geçmişinin mevcut 50 kayıt/30 gün sınırı değişmez.

## Geçiş ve işletim

Migration `0015` dahil uygulanmalı. Yükseltme önceki 30 günlük otomatik onayı durdurur; kullanıcı yeni kapsamı inceleyerek yeniden açar. Ardından migration hesabıyla
`database/setup/0004_store_runtime_permissions.sql` dosyasını yeniden çalıştır.
Uygulama hesabı `NOSUPERUSER/NOBYPASSRLS` olmalı ve şemaların sahibi olmamalı.
Migration hesabı uygulama bağlantısında kullanılmaz.

Yeni işlerin `processing_version=5` değeri vardır. Eski okuyucu/işçiler bu işleri
RLS üzerinden göremez. Veritabanı tetikleyicisi otomatik onayı atlayan eski
yayımlayıcıyı da reddeder. Mevcut CSV ve elle hazırlanan Shopify işlerinin
işleme biçimi korunur. Özelliği açmadan önce istekleri yeni API sürümüne yönlendir.

`Shopify__Enabled=true` ve `StoreImportJobs__WorkerEnabled=true` gerekir.
Üretimde işçi zaten zorunludur. Mevcut HTTPS, CSRF, Strict/HttpOnly oturum çerezi,
telefon güvenli depolaması ve Shopify token şifrelemesi korunur. Yeni dış servis,
Shopify izni veya istemcide gizli anahtar gerekmez.

Testler gerçek API/PostgreSQL ve taklit Shopify yanıtları kullanır. Gerçek bir
mağazada kurulum, fiziksel telefon veya üretim yayını bu doğrulamanın parçası
değildir. Shopify'ın kayıt sınırları ve desteklenmeyen finansal durumları için
[sipariş aktarımı](shopify-order-import.md) ve [ürün vergileri](shopify-product-taxes.md)
belgelerine bak.

