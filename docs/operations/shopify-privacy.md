# Shopify gizlilik talepleri

Migration `0016` ve güncel çalışma hesabı izinleri gerekir. Eski API/işçi süreçlerini durdur; migration ve `database/setup/0004_store_runtime_permissions.sql` uygulandıktan sonra güncel sürümü başlat. Yeni Shopify işleri ve yayınları sürüm 6 ister. CSV akışı korunur.

Gizli bilgi yöneticisinde uygulamaya özel, kriptografik rastgele, en az 32 karakterlik `Shopify__PrivacyHashKey` oluştur. Örneğin 32 rastgele baytın Base64 çıktısını kullan. Bu anahtarı OAuth istemci sırrından ayrı tut ve tüm API/işçilere aynı değeri ver. Anahtar kalıcıdır; değiştirilirse silme engelleri doğrulanamaz ve Shopify aktarımı durur. Anahtarın SHA-256 özeti veritabanında sabitlenir. Üretimde mevcut Data Protection sertifikası ve anahtar halkası da zorunludur; talep seçicileri hesap/mağaza/talep amacıyla şifrelenir.

`Shopify__PrivacyEnabled=true` alıcıyı ve işçiyi açar; varsayılan kapalıdır. `Shopify__PrivacyWorkerEnabled` üretimde açık olmalıdır. `Shopify__ClientId` ve `Shopify__ClientSecret` aynı doğrulanmış Shopify uygulamasının bilgileri olmalıdır; yeni bağlantıları kapatırken bu bilgileri kaldırma. Normal sipariş bildirimi/hızlı güncelleme izni bağımsızdır: bağlantı ve hızlı güncelleme kapansa da gizlilik alıcısı çalışabilir. Shopify bağlantı özelliğini kapatırken bekleyen gizlilik talepleri için alıcıyı ve işçiyi açık tut.

[Örnek TOML](../../integrations/shopify/webhooks.toml.example) içindeki ayrı kaldırma ve üç compliance aboneliğini mevcut uygulama tanımına ekle. Gerçek API alan adını kullan. Bu belge Shopify yapılandırmasını yayımlamaz ve gerçek mağaza kurulumu/onayı yapıldığını iddia etmez.

## Alma ve işleme

Alıcı HTTPS, ham gövde HMAC-SHA256 doğrulaması, sabit süreli karşılaştırma, 1 MiB ve 5 saniye sınırı uygular. Kalıcı işlem tamamlanmadan 200 dönmez; geçici hatada 503 ve yeniden deneme bilgisi döner. Başlıktaki konu ve alan adı tek başına silme yetkisi vermez: imzalanmış gövdedeki mağaza kimliği/alan adı ve talebe özel gövde biçimi de doğrulanır. Tanınmayan mağazalara aynı başarı yanıtı verilir. Müşterinin webhook ile gönderdiği e-posta ve telefon saklanmaz veya bu adreslere mesaj gönderilmez.

Tekilleştirme veri dosyası talebinin `data_request.id` değerini, müşteri silmesinde seçicinin anahtarlı özetini kullanır; kaldırma/mağaza silmesinde teslim kimliği kullanılır. Bilinen her geçmiş kaynak için RLS ile korunan özel talep ve kalıcı kuyruk oluşturulur. İşçi iki dakikalık kiralama, en çok beş deneme ve gecikmeli tekrar kullanır; ardından talep kontrol bekler. Sunucu yeniden başlasa da kuyruk kaybolmaz. Kuyrukta ham müşteri kimlikleri tutulmaz. Yeni bildirim alınırken en yeni 5.000 kapalı olay korunur; açık talepler sessizce düşürülmez.

Müşteri silmesi ilgili siparişleri kalıcı Shopify geçmişinden kaldırır. Aynı Shopify kaynağının rapor kopyaları ve bekleyen aktarım içerikleri temizlenir; otomatik güncelleme durur ve veri sürümü artar. Diğer müşterilerin geçmişi korunur; raporu yeniden hazırlayabilirsin. CSV verileri ve hesap silinmez. Müşteri/sipariş kimliklerinin anahtarlı özetleri yeniden içe almayı engeller; hem hazırlama hem yayımlama aşamasında kontrol edilir. Bu engeller yalnızca özellik düğmesi kapatılarak aşılamaz.

Kaldırma bildiriminden sonra güncel Shopify erişimi hâlâ geçerliyse yeni bağlantı korunur. Sağlayıcı erişimi kesin olarak reddederse bağlantı sırrı temizlenir ve kanıtlanan yetki dönemi kaydedilir. Mağaza silmesi yalnızca bu dönemle eşleştiğinde otomatik tamamlanır. Yerel bağlantı kesilmişse veya eski kaynağın kimliği doğrulanamıyorsa körlemesine silinmez: mağaza sahibinin kontrolü gerekir. Yeniden bağlanma sırasında değişen yetki dönemi tekrar kontrol edilir. İnsan onaylı mağaza silmesi güncel hesap parolası ister ve yeni bir bağlantı dönemine uygulanamaz.

## Mağaza sahibinin ekranı

**Veri ekle → Gizlilik talepleri** altında durum ve son tarih görünür. Veri dosyası için aynı Shopify mağazasının güncel bağlantısı doğrulanır; hesap parolası yeniden istenir. Dosya yalnızca oturum açmış mağaza sahibine verilir. İlgili müşterinin kayıtlı geçmişi, saklanan rapor kopyaları ve bekleyen aktarım satırları kaynak sınırıyla taranır; Shopify token'ı veya başka hesabın verisi dışa verilmez. Kimliği/eşleşen siparişi bulunmayan talep boş dosya üretir; tüm müşterileri seçmez. Geçmişte saklanan farklı rapor kopyaları dosyada aynı siparişin birden fazla sürümünü içerebilir. Dosyanın kapsamı uygulamanın gerçekten sakladığı verilerdir; 60 günlük API erişimi dışındaki bilinmeyen veriler bulunmuş gibi gösterilmez.

Başarılı indirme talebi otomatik tamamlamaz. Sahip dosyayı güvenle sakladığını kontrol eder, gerekirse müşteriye güvenli kanaldan iletir ve **Dosyayı aldım, talebi tamamla** işlemini yeniden parola girerek yapar. Bu, sahibin beyanıdır; müşteriye otomatik teslimat kanıtı değildir. Mobil paylaşımın geçici önbellek dosyası işlem sonunda silinir. İndirdiğin dosyanın ve cihaz yedeklerinin güvenliği sahibin sorumluluğundadır.

Shopify taleplerini 30 gün içinde tamamlamayı ister. İşletim ekibi açık/yeniden denenen/kontrol isteyen talepleri her gün izlemeli; uzun bekleme veya beşinci denemeden sonra desteğe düşen talep için müdahale etmelidir. Bu sürümde dış bildirim/e-posta uyarısı yoktur; ekran takibi ve operasyon sorumlusu gereklidir. Bağlantısı doğrulanamayan eski müşteri silme talepleri otomatik tamamlanmış görünmez; kaynak incelemesi gerekir. Yasal saklama istisnası gerekiyorsa onaysız otomatik silme açılmadan önce ürünün veri saklama kapsamı yeniden değerlendirilmelidir.

## Yedekten dönüş

Silme engelleri, sabit HMAC anahtarı ve Data Protection anahtarları güvenli biçimde yedeklenmelidir. Eski yedeği doğrudan trafiğe açma: yedek tarihinden sonraki silme günlüğünü ve engelleri güvenilir güncel kaynaktan tekrar uygula, bekleyen talepleri tamamla, sonra aktarımı aç. Eski yedek kendi başına sonraki silmeleri bilemez. Kapalı talebin şifreli müşteri seçicisi temizlenir; yeniden toplamayı önleyen asgari anahtarlı özetler kalır.

Resmi kaynaklar: [gizlilik uyumluluğu ve konu örnekleri](https://shopify.dev/docs/apps/build/privacy-law-compliance), [webhook HTTPS doğrulaması](https://shopify.dev/docs/apps/build/webhooks/subscribe/https).
