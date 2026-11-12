# Shopify ile kolay başlangıç

Ana yol: hesap → mağaza → Shopify izni → ilk raporun kontrolü → otomatik güncelleme. İşletme sahibinden uygulama anahtarı, terminal komutu veya webhook yapılandırması istenmez. CSV, başka kaynaklar için isteğe bağlı veri girişidir.

## Kullanıcı ekranı

Shopify kartı bağlantı/veri ekranının başında görünür. Yükleniyor, hizmet hazır değil, bağlantı duraklatıldı, izin bekleniyor, yeniden izin gerekiyor ve bağlı durumları açık gösterilir. Hizmet kapalıyken çalışırmış gibi davranan bir düğme yerine açıklama, devre dışı bağlanma düğmesi ve durum yenileme sunulur. Kayıtlı bağlantı kapalı hizmet yüzünden gizlenmez veya aktif eşitleme yapıyor gibi gösterilmez.

Hizmet hazır olduğunda kullanıcı yalnızca `myshopify.com` mağaza adresini girer ve Shopify izin ekranında onay verir. İlk sipariş önizlemesi sunucuda hazırlanır; kullanıcı tutarları bir kez kontrol edip yayımlar. Daha sonra otomatik güncellemeyi onaylayarak sürekli dosya yüklemeden devam eder. İlk önizleme finansal doğruluk ve kapsam onayıdır; her yeni sipariş için tekrar onay gerekmez.

Mevcut saatlik kontrol ve isteğe bağlı imzalı webhook akışı korunur. Webhook tutarı doğrudan rapora yazılmaz; Shopify API yeniden doğrulanır. Aynı sipariş tekrar eklenmez. Mevcut izin son 60 gündeki değişiklikleri doğrular; kaydedilmiş eski satışlar korunur. Daha önce alınmamış eski veriler tam geçmişmiş gibi gösterilmez.

Dosya bölümü **Dosyayla veri ekle** ile açılır. Devam eden dosya/eşleme taslağı varsa kendiliğinden açık kalır; gizlenerek kaybolmaz. Shopify önizlemesi dosya bölümünün dışında gösterilir. CSV yayımlamak otomatik Shopify güncellemesini durdurabilir; mevcut kapsam/onay kuralları değişmez.

## Sunucuyu işleten taraf

Uygulamanın Client ID/Secret bilgisi, callback adresi, webhook abonelikleri, Data Protection anahtarları ve gizlilik anahtarı sunucuda bir kez yönetilir. Her işletmenin mağaza kimliği, OAuth yetkisi ve erişim bilgisi kendi hesabına bağlıdır. İşletme sahibi bu sırları tarayıcıya girmez. Sahiplik kontrolü, FORCE RLS, CSRF, imza kontrolü ve kuyruk kiralamaları devam eder.

Bağlantı hizmeti kapalıysa bu sunucu kurulumunun durumudur. Kartı görünür yapmak servisi kendiliğinden açmaz veya OAuth güvenliğini atlamaz. Geliştirme başlatıcısında ayrı veritabanı açmak eski mağazayı taşımaz. Önceden bağlantısı olan geliştirici [mevcut bağlantıya dönüş](../operations/existing-shopify-recovery.md) akışını kullanır.

Yanlış uygulama kimliği/anahtar halkasıyla şifre çözülmezse erişim durur ve şifreli kayıt korunur. Ayar düzeltildiğinde aynı kayıt tekrar kullanılabilir. Gerçek sağlayıcı erişim reddi ve yenileme süresinin dolması ayrı nedenlerdir; yeniden izin gerekebilir.

## Kod sorumlulukları

`connectionPresentation` yalnızca sunucu durumunu kullanıcı görünümüne çevirir; ağ veya token işlemi yapmaz. Shopify kartı görünümü ve kullanıcı eylemlerini yönetir. `CsvUploadSection` yalnızca isteğe bağlı dosya bölümünün açılmasını ve taslak görünürlüğünü yönetir. Mevcut uygulama servisleri OAuth ve sahiplik kurallarını, repository kalıcı veriyi, gateway Shopify iletişimini, işçiler de tekrar/otomatik güncelleme yaşam döngüsünü yönetir. Bu ayrım mevcut arayüzleri ve SOLID sorumluluk sınırlarını korur.

Tarayıcı kontrolleri kapalı hizmetin görünmesini, hizmetin yenilemeyle açılmasını, bekleyen izinde ikinci bağlantının başlatılmamasını, yeniden izin durumunu, tek mağaza alanını ve CSV taslağının korunmasını kapsar. Gerçek Shopify kurulumu ve son kullanıcının bilgisayarındaki eski bağlantı, yalnızca bu testlerin geçmesiyle doğrulanmış sayılmaz.
