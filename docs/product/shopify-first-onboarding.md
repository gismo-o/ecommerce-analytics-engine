# Shopify ile kolay başlangıç

Ana yol: hesap → mağaza → satış platformu seçimi → sağlayıcı izni → ilk raporun kontrolü → otomatik güncelleme. İşletme sahibinden uygulama anahtarı, terminal komutu veya webhook yapılandırması istenmez. CSV, başka kaynaklar için isteğe bağlı veri girişidir.

## Kullanıcı ekranı

Yeni mağazada önce **Nerede satış yapıyorsun?** seçimi görünür. Shopify ve isteğe bağlı satış dosyası kullanılabilir akışlardır. WooCommerce, Trendyol, Hepsiburada ve Amazon yalnızca **Planlanıyor** olarak gösterilir; bağlanma başlatamazlar. Kayıtlı Shopify bağlantısı varsa bağlantı kartı doğrudan açılır. **Başka platform seç** mevcut yetkiyi veya raporları silmez.

Shopify seçildiğinde bağlantı kartı görünür. Yükleniyor, hizmet hazır değil, bağlantı duraklatıldı, izin bekleniyor, yeniden izin gerekiyor ve bağlı durumları açık gösterilir. Hizmet kapalıyken çalışırmış gibi davranan bir düğme yerine açıklama, devre dışı bağlanma düğmesi ve durum yenileme sunulur. Kayıtlı bağlantı kapalı hizmet yüzünden gizlenmez veya aktif eşitleme yapıyor gibi gösterilmez.

Hizmet hazır olduğunda kullanıcı yalnızca `myshopify.com` mağaza adresini girer ve Shopify izin ekranında onay verir. **İlk raporumu hazırla** tek işlemiyle, boş mağazanın doğrulanmış para birimi/saat dilimi alınır ve kalıcı hazırlık işi oluşturulur. Ayar ve iş aynı transaction içinde hazırlanır; hata olursa ikisi de geri alınır. Veri, kayıtlı sipariş geçmişi veya bekleyen aktarım varken ayarlar değiştirilmez. Tekrarlanan istek aynı bağlantı nesli ve mağaza sürümüne ait devam eden/hazır işi kullanır. Bu istek Shopify API çağrısı yapmaz; siparişleri mevcut sunucu işçisi alır.

Kullanıcının başlattığı Shopify önizlemesi hazır olduğunda, aynı mağaza ve Shopify ekranı hâlâ açıksa kendiliğinden gösterilir. Başka platforma geçildiyse veya dosya/önizleme üzerinde çalışılıyorsa ekran devralınmaz; aktarım geçmişinden devam edilebilir. Kullanıcı tutarları bir kez kontrol edip yayımlar. Yayımlamadan sonra rapor ekranında otomatik takip kartı görünür. Kullanıcı kapsamı okuyup açıkça onaylayarak sürekli dosya yüklemeden devam eder. Başarısız veya kapalı bağlantı aktif güncelleme gibi sunulmaz. İlk önizleme finansal doğruluk ve kapsam onayıdır; her yeni sipariş için tekrar onay gerekmez.

Mevcut saatlik kontrol ve isteğe bağlı imzalı webhook akışı korunur. Webhook tutarı doğrudan rapora yazılmaz; Shopify API yeniden doğrulanır. Aynı sipariş tekrar eklenmez. Mevcut izin son 60 gündeki değişiklikleri doğrular; kaydedilmiş eski satışlar korunur. Daha önce alınmamış eski veriler tam geçmişmiş gibi gösterilmez.

Dosya bölümü **Satış dosyası** seçimiyle açılır. Devam eden dosya/eşleme taslağı veya önizleme varsa ilgili kaynak kendiliğinden seçilir; tamamlanana veya iptal edilene kadar platform değiştirme kapalıdır. Shopify önizlemesi dosya bölümünün dışında gösterilir. CSV yayımlamak otomatik Shopify güncellemesini durdurabilir; mevcut kapsam/onay kuralları değişmez.

## Yeni platform ekleme

Platform kataloğunda görünmek entegrasyonun hazır olduğu anlamına gelmez. Yeni sağlayıcı için gerçek yetkilendirme, sipariş/vergi/iade eşlemesi, kota ve tekrar politikası, güvenli kimlik bilgisi saklama, otomatik güncelleme ve sahiplik testleri tamamlanmalıdır. Sağlayıcıya özgü gateway ve uygulama servisi mevcut veri alma/yayımlama kurallarına bağlanır; rapor hesaplamasına sağlayıcı koşulları eklenmez. Başlangıçta yalnızca Shopify ve CSV uygulanmıştır. Seçim ekranı başka platformları çalışırmış gibi sunmaz.

## Sunucuyu işleten taraf

Uygulamanın Client ID/Secret bilgisi, callback adresi, webhook abonelikleri, Data Protection anahtarları ve gizlilik anahtarı sunucuda bir kez yönetilir. Her işletmenin mağaza kimliği, OAuth yetkisi ve erişim bilgisi kendi hesabına bağlıdır. İşletme sahibi bu sırları tarayıcıya girmez. Sahiplik kontrolü, FORCE RLS, CSRF, imza kontrolü ve kuyruk kiralamaları devam eder.

Bağlantı hizmeti kapalıysa bu sunucu kurulumunun durumudur. Kartı görünür yapmak servisi kendiliğinden açmaz veya OAuth güvenliğini atlamaz. Geliştirme başlatıcısında ayrı veritabanı açmak eski mağazayı taşımaz. Önceden bağlantısı olan geliştirici [mevcut bağlantıya dönüş](../operations/existing-shopify-recovery.md) akışını kullanır.

Yanlış uygulama kimliği/anahtar halkasıyla şifre çözülmezse erişim durur ve şifreli kayıt korunur. Ayar düzeltildiğinde aynı kayıt tekrar kullanılabilir. Gerçek sağlayıcı erişim reddi ve yenileme süresinin dolması ayrı nedenlerdir; yeniden izin gerekebilir.

## Kod sorumlulukları

`IShopifyReportPreparation` yalnızca ilk rapor hazırlama işlemini tanımlar; mevcut iş repository uygulaması, ortak ayar kuralı ve mağaza kilidiyle veritabanı tutarlılığını sağlar. Eski ayar ve sipariş uçları uyumluluk için korunur.

`connectionPresentation` yalnızca sunucu durumunu kullanıcı görünümüne çevirir; ağ veya token işlemi yapmaz. Shopify kartı görünümü ve kullanıcı eylemlerini yönetir. `SalesPlatformPicker` platform seçimini ve yükleme/hata görünümünü yönetir. `ISalesPlatformCatalog` sahiplik kontrolünden sonra sunucunun destek/kurulum durumunu ve kayıtlı kanal bilgisini döndürür; token çözmez, sağlayıcıya istek göndermez ve kayıt değiştirmez. Seçim, OAuth veya aktarım başlatmaz. Mevcut uygulama servisleri OAuth ve sahiplik kurallarını, repository kalıcı veriyi, gateway Shopify iletişimini, işçiler de tekrar/otomatik güncelleme yaşam döngüsünü yönetir. Bu ayrım mevcut arayüzleri ve SOLID sorumluluk sınırlarını korur.

Tarayıcı kontrolleri kapalı hizmetin görünmesini, hizmetin yenilemeyle açılmasını, bekleyen izinde ikinci bağlantının başlatılmamasını, yeniden izin durumunu, tek mağaza alanını ve CSV taslağının korunmasını kapsar. Gerçek Shopify kurulumu ve son kullanıcının bilgisayarındaki eski bağlantı, yalnızca bu testlerin geçmesiyle doğrulanmış sayılmaz.
