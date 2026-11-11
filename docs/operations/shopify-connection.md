# Shopify mağaza bağlantısı

Bağlantı akışı Shopify iznini alır, mağaza kimliğini doğrular ve erişim bilgisini sunucuda
saklar. Bağlanmak raporları değiştirmez. Siparişleri almak için ayrıca son bölümdeki aktarım akışını kullan.
Bağlantı kurulması, geçmiş satışların eşitlendiği anlamına gelmez.

## Kullanıcının gördüğü akış

1. Mağazanda **Veri ekle** bölümünü aç.
2. `ornek.myshopify.com` adresini yaz ve **Shopify ile bağlan** düğmesine bas.
3. Shopify'ın kendi ekranında izni incele ve onayla.
4. Uygulamaya dönünce bağlı mağazanın adını, para birimini ve saat dilimini gör.

API anahtarı veya Shopify parolası uygulamaya yazılmaz. Bağlantı ayarlarından
bağlantıyı kontrol edebilir veya kesebilirsin. Erişim yeniden onay isterse bu durum
ayrıca gösterilir. Bağlantı yönetimi bu aşamada web panelinden başlatılır;
telefondaki aynı hesap bağlantı durumunu görebilir. Fiziksel telefonda OAuth akışı
sınanmadı.

**Bağlantıyı kes** sunucudaki erişim ve yenileme anahtarlarını siler. Raporları silmez.
Shopify tarafındaki izni tamamen kaldırmak için Shopify yönetiminden uygulamayı da
kaldır. Bu sürüm Shopify'daki uygulamayı kendiliğinden kaldırmaz.

## Sunucu ayarları

Özellik varsayılan olarak kapalıdır. Yapılandırılmayan sunucuda bağlantı düğmesi
gösterilmez. Gerçek deneme için Shopify Dev Dashboard'da bir uygulama ve izin
verebileceğin bir geliştirme mağazası gerekir. Bu çalışmada gerçek mağazaya kurulum
yapılmadı ve gerçek erişim anahtarı kullanılmadı.

| Ayar | Anlamı |
| --- | --- |
| `Shopify__Enabled` | Bağlantıyı açmak için `true` |
| `Shopify__ClientId` | Shopify uygulamasının istemci kimliği |
| `Shopify__ClientSecret` | Yalnızca sunucunun gizli bilgi deposunda tutulan uygulama sırrı |
| `Shopify__CallbackUrl` | `https://API-ADRESI/api/integrations/shopify/callback` |
| `AccountMail__LinkBaseUrl` | Kullanıcının döneceği güvenilir web panelinin kök adresi |
| `Shopify__MaintenanceEnabled` | Süresi dolan bilgileri temizleyen işçi; varsayılan `true` |

Callback adresini Shopify uygulamasının izin verilen dönüş adreslerine aynen ekle.
İstenen kapsam `read_orders` olur. Para birimi, saat dilimi, mağaza kimliği ve verilen
izinler GraphQL Admin API `2026-10` ile doğrulanır. Müşteri adı, e-posta, adres veya
sipariş satırı bağlantı doğrulaması sırasında sorgulanmaz.

Gerçek bağlantıda API ve panel HTTPS üzerinden erişilebilir olmalı. Panelin kullandığı
API adresiyle callback'in kök adresi aynı olmalı; doğrulama çerezi başka sunucuya
aktarılamaz. CORS listesine yalnızca kendi panelinin kök adresini ekle. Üretimdeki
anahtar halkası, sertifika, ayrı veritabanı çalışma hesabı ve hesap ayarları için
[mağaza kurulum rehberini](store-onboarding.md) uygula. İnternete açık ortamı
`Development` olarak yayımlama.

`ClientSecret`, token veya yenileme anahtarı Git'e, Expo'nun `EXPO_PUBLIC_*`
değişkenlerine ya da istemci depolamasına yazılmaz. API kullanıcıya token döndürmez.
Callback URL sorgusunu proxy veya erişim günlüklerine kaydetme. Uygulama bu yolun
otomatik tam URL kaydını kapatır; HTTP istemcisi başlıkları da maskelenir.

## Yerel kodu güncelleme

Çalışan API ve Expo terminallerinde önce `Ctrl+C` yap. İlk PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine
git fetch origin
git switch feat/shopify-store-connection
git pull --ff-only origin feat/shopify-store-connection
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

Script migration 0010 dahil bekleyen migration'ları uygular. Shopify ayarlarını
vermediğinde CSV akışı aynı şekilde kullanılabilir. Yerel HTTP başlangıcı gerçek
Shopify kurulumu değildir. Canlı OAuth denemesi için yukarıdaki HTTPS ortamı gerekir.

İkinci PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine\mobile\ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
$env:EXPO_PUBLIC_ACCOUNT_WEB_URL = "http://localhost:8081"
npx expo start --web --localhost --port 8081 --clear
```

Üretimde migration 0010'dan sonra migration hesabıyla çalışma izinlerini güncelle:

```sh
psql --set=runtime_role=commerce_runtime --file=database/setup/0004_store_runtime_permissions.sql
```

## Mimari ve erişim sınırı

| Katman | Sorumluluk |
| --- | --- |
| Application | Sahiplik kontrolü, bağlantı sözleşmesi ve kullanıcı işlemleri |
| Infrastructure | Shopify protokolü, şifreleme, SQL, token yenileme ve temizlik |
| API | Çerez, callback, CSRF, HTTPS ve hız sınırı |
| Mobil/web | Tek alanlı başlangıç, güvenilir yönlendirme ve bağlantı durumu |

`commerce.store_connections` ve `commerce.connection_authorizations` zorunlu sahiplik
satır politikasıyla korunur. Sorgular ayrıca kullanıcı ve mağaza filtresi taşır.
`operations.shopify_shop_claims` yalnızca mağaza bağlantısının kimliğini ve kilit
zamanlarını tutar; token veya satış içermez. Bir Shopify mağazası için en fazla bir yerel bağlantı kabul edilir.
Yenileme ve edinim istekleri aynı bağlantı üzerinden yönetilir. Alan adı yanında değişmeyen Shopify mağaza kimliği
üzerinden de benzersizlik aranır.

OAuth girişimi on dakika geçerlidir ve mağaza başına bir tane tutulur. State ve tarayıcı
sırrının kendisi veritabanına yazılmaz; özetleri saklanır. State ayrıca sunucunun
Data Protection anahtarıyla korunur. Callback, HMAC-SHA256 imzasını, kısa timestamp
penceresini, tarayıcı çerezini, mağazayı ve hesabın oturum iptal kaydını doğrular.
Yinelenmiş sorgu alanları reddedilir. Girişim token isteğinden önce tek kullanımlık
olarak tüketilir. Oturum callback sürerken iptal edilirse yeni erişim bilgisi kaydedilmez.

Ana oturum çerezinin `SameSite=Strict` kuralı değişmez. Shopify dönüşü için ayrı,
HttpOnly, kısa ömürlü `SameSite=Lax` çerezi vardır. Bu çerez HTTPS ortamında Secure ve
`__Host-` öneki kullanır. Bearer token ile giriş yapan telefon istemcisi bu tarayıcı
başlangıcını taklit edemez. Bağlantıyı kontrol etme ve yerel bağlantıyı kesme işlemleri
telefon hesabından da sahiplik kapsamında yapılabilir.

Dış HTTP istekleri yalnızca doğrulanmış `*.myshopify.com` adreslerine ve sabit yollara
gider. Özel port, kullanıcı bilgisi, keyfi URL ve HTTP yönlendirmesi kabul edilmez.
Her istek on saniyeyle, yanıt 64 KiB ile sınırlıdır. Kısmi GraphQL yanıtındaki hatalar
başarı sayılmaz. Genel sağlayıcı hata ayrıntısı veya anahtar günlükte gösterilmez.

## Anahtar yenileme ve kesinti

Süreli offline erişim istenir. Erişim ve yenileme anahtarı aynı şifreli kayıtta,
kullanıcı/mağaza/Shopify alanına bağlı olarak tutulur. Başka mağazaya kopyalanmış
şifreli kayıt açılamaz. Üretimde Data Protection anahtar halkası da şifreli ve kalıcı
olmalıdır.

Erişim süresi yaklaşınca bağlantı kontrolü yenileme yapar. Aynı mağazanın yenilemeleri
veritabanı kilidiyle sıralanır. Yeni anahtar çifti Shopify'a başka istek gönderilmeden
önce birlikte kaydedilir. Erken `401` yanıtında bir kez yenileme denenir; yeni erişim
de reddedilirse kayıt yeniden onay ister. Geçici ağ veya hız sınırı hatasında mevcut
şifreli kayıt silinmez.

OAuth edinimi sırasında kısa bir mağaza rezervasyonu tutulur. Kesinti veya belirsiz
sonuçta aynı mağaza için yeni edinim yaklaşık iki dakika bekleyebilir. Bağlantı bu
sırada kesilirse geç gelen callback erişimi geri açamaz. Dış Shopify işlemiyle yerel
veritabanı tek bir transaction değildir; belirsiz edinim sonucu kullanıcıdan yeni
OAuth onayı isteyebilir.

Yenileme süresi dolan anahtarlar bakım işçisi tarafından en geç sonraki taramada
kaldırılır; tarama aralığı bir dakikadır. İşçi kapalıysa fiziksel temizlik sonraki
açılışta yapılır. Süresi dolan bilgi kullanım sırasında da reddedilir. Bağlantı özelliği
duraklatıldığında bakım devam eder. Üretimde bakım kapatılamaz.
Mağazayı veya hesabı silmek bağlantı kayıtlarını da siler.

## Doğrulama ve sonraki adım

Birim testleri Shopify HTTP sözleşmesini, imzayı, adres kısıtlarını, hata durumlarını
ve yanıt sınırlarını sınar. Entegrasyon testleri gerçek PostgreSQL ve ASP.NET Core
üzerinde çalışır; Shopify yanıtını test içindeki sağlayıcı taklit eder. Gerçek uygulama
kodunda deneme token'ı veya sahte bağlantı modu yoktur.

Tarayıcı testi tek alanlı girişi, doğru durumu, yerel bağlantıyı kesme onayını ve
özellik kapalıyken düğmenin gizlenmesini kontrol eder. Mevcut gerçek API/CSV tarayıcı
akışı da çalışmaya devam eder. Bu kontroller gerçek Shopify mağazası kurulumu veya
Shopify inceleme onayı yerine geçmez.

Siparişleri almak için [sipariş aktarımı](shopify-order-import.md) belgesini kullan. Tutar ve iadeler ortak satış modeliyle doğrulanır. `read_orders` varsayılan olarak son
60 günlük siparişleri kapsar; daha eski geçmiş ayrı `read_all_orders` izni gerektirir.
Bu nedenle erişilebilir dönem tam satış geçmişiymiş gibi raporlanmamalıdır. Uygulama kaldırma ve zorunlu gizlilik bildirimleri için [gizlilik akışını](shopify-privacy.md) yapılandır. İmzalı sipariş/iade bildirimleri ile saatlik karşılaştırma [hızlı güncelleme](shopify-webhooks.md) kapsamında kullanılabilir.

Resmi kaynaklar: [standalone OAuth](https://shopify.dev/docs/apps/build/authentication-authorization/authenticate-standalone-apps),
[erişim anahtarları](https://shopify.dev/docs/apps/build/authentication-authorization/access-tokens),
[yenileme dayanıklılığı](https://shopify.dev/changelog/posts/more-resilient-refreshes-for-expiring-offline-access-tokens),
[erişim kapsamları](https://shopify.dev/docs/api/usage/access-scopes).

## Siparişleri alma

Bağlantı tamamlandıktan sonra [sipariş aktarımı](shopify-order-import.md) ile son 30 günü hazırlayabilirsin. Yeni akış migration 0011 gerektirir; mevcut raporların kullanıcı onayı gelmeden değişmez.

İlk raporu yayımladıktan sonra [otomatik güncellemeyi](shopify-automatic-refresh.md)
ayrıca açabilirsin. Bu seçenek migration `0013` gerektirir. Açık onaydan sonra
doğrulanan son 30 günlük raporlar yaklaşık saatte bir yenilenir.

## Geliştirme mağazasında test siparişlerini önizleme

API'yi başlattığın PowerShell penceresinde `Shopify__TestPreviewDomain` değişkenini
geliştirme mağazasının tam `myshopify.com` adresine ayarla. API'yi yeniden başlat
ve güncel web panelinde **Veri ekle → Test siparişlerini önizle** düğmesine bas.
Önizleme son 30 gündeki ödenmiş test siparişlerinin sayısını, ürün adedini ve
net ürün satışını gösterir. Kargo ürün tutarına dahil edilmez. Sonuç raporlara yazılmaz.
Üretim ortamında bu seçenek kapalıdır.


## İlk mağazanın ayarları

Bağlı mağazanın para birimi veya saat dilimi farklıysa **Shopify ayarlarını kullan** düğmesi açılır. Ayarlar sunucudaki doğrulanmış bağlantıdan alınır; istemci keyfi değer göndermez. Yalnızca veri sürümü sıfır olan, raporu, geçmişi veya bekleyen aktarımı bulunmayan mağaza değiştirilebilir. Sahiplik, CSRF ve mağaza kilidi korunur. Mevcut verinin para birimi yeniden etiketlenmez.

[Kalıcı sipariş geçmişi ve migration 0014](shopify-history.md).

Sipariş/iade değişiklikleri için [imzalı bildirimler ve hızlı güncelleme](shopify-webhooks.md) kullanılabilir. Bildirimdeki tutar doğrudan kaydedilmez; Shopify API yeniden doğrulanır. Kaldırma ve zorunlu gizlilik talepleri [ayrı uç noktalarda](shopify-privacy.md) işlenir.
