# Shopify sipariş aktarımı

Bu özellik, bağlı Shopify mağazasının son 60 günlük siparişlerini kontrol eder ve onaydan sonra kalıcı Shopify geçmişine işler. Dosya veya sütun eşleştirmesi gerekmez. İş sunucuda devam eder; kullanıcı ekranı kapatabilir.

## Kullanıcı akışı

1. **Veri ekle** alanından Shopify bağlantısını kur.
2. **Siparişleri getir** düğmesine bas.
3. İş hazır olunca **Siparişleri incele** düğmesini aç. Dönemi, satışları ve iadeleri kontrol et.
4. Shopify siparişlerinin kayıtlı Shopify geçmişiyle birleştirileceğini onayla. Ardından raporları oluştur.

Onaydan önce raporlar değişmez. Aktarımlar önceki CSV verisiyle birleştirilmez. Aynı Shopify mağazasının siparişleri kalıcı geçmişte birleştirilir; aynı sipariş ikinci kez eklenmez. Kontrol penceresinden çıkan kayıtlar silinmez. [Geçmiş modeli ve yükseltme](shopify-history.md). Bağlantının kurulması otomatik veri yayımlama izni vermez. İlk raporu onayladıktan sonra [otomatik güncellemeyi](shopify-automatic-refresh.md) ayrıca açabilirsin. Açmazsan yeni siparişler için tekrar aktarım gerekir.

## Dönem ve tutarlar

Başlangıç, iş oluşturulurken sunucu saatinden 60 gün geriye alınır. Bitiş işin oluşturulma anıdır ve aralığa dahil değildir. Bu aralıkta **oluşturulmuş** siparişler ve bu siparişlerin alınma anında görülen iadeleri kullanılır. 45 gün önce oluşturulmuş siparişe yeni iade bu kontrolde alınabilir. Mevcut `read_orders` izniyle 60 günden eski siparişlerdeki yeni değişiklikler alınamaz; kaydedilmiş eski tutarlar son gözlenen halleriyle korunur. İade, özgün sipariş tarihine yazılır; nakit akışı raporu üretilmez.

Ürün brüt satışı, özgün adet × özgün birim fiyat − satıra dağıtılmış tüm indirimlerdir. İadeden sonra kalan adet kullanılarak iade ikinci kez düşülmez. Ürünler, benzersiz olması gerekmeyen SKU yerine Shopify çeşit kimliğiyle ayrılır. Çeşit silinmişse satır kimliği kullanılır.

Yalnızca tamamlanmış iade işlemleri kabul edilir. İade satırlarının ürün ve vergi toplamı, başarılı para iadesi işlemleriyle eşleşmelidir. Kargo, vergi, bahşiş ve ek ücret ürün satışına eklenmez. Kargo veya dağıtılmamış düzeltme içeren iadeler bu sürümde aktarımı durdurabilir.

**Şu anki sınırlar:** sonradan düzenlenmiş siparişler, kısmi tahsilatlar, bekleyen/başarısız iadeler ve iki ondalıkla doğrulanamayan tutarlar desteklenmez. Para birimi ve saat dilimi yerel mağazayla aynı olmalıdır. Otomatik kur dönüşümü veya yaklaşık tutar hesabı yapılmaz. Desteklenmeyen tek kayıt bile varsa eksik rapor yayımlanmaz.

Ödenmiş ve tamamen/kısmen iade edilmiş siparişler satış ve iade hesabına girer. Sadece yetkilendirilmiş veya bekleyen siparişler satış sayılmaz. İptal edilmiş ama ödenmiş/iade edilmiş siparişin finansal geçmişi korunur. Test siparişleri sorguya dahil edilmez.

Kaynak adresi, başlangıç, bitiş ve alınma zamanı önizlemeye ve yayımlanan veri sürümüne kaydedilir. İlk alışveriş geçmişi tamamlanmadığı için bu kaynakta yeni/sadık müşteri sınıflaması ve cohort analizi gösterilmez.

## Sunucu yapısı

- GraphQL Admin API sürümü `2026-10` ve mevcut `read_orders` izni kullanılır. Normal izin eski geçmişin tamamını açmaz. Bu iş `read_all_orders` izni istemez.
- `commerce.import_jobs` hazırlama, önizleme ve yayımlama durumlarını tutar. Satış verisi FORCE RLS altındadır. `operations.import_dispatch` yalnızca iş kimlikleri, iş türü ve süreli kilit bilgilerini içerir.
- İşçi `SKIP LOCKED` ile iş alır. Kilit iki dakika, hazırlama bütçesi 90 saniyedir. İstek başına yanıt sınırı 1 MB, süre sınırı 10 saniyedir. Her aşama üç otomatik deneme ve kullanıcı isteğiyle toplam beş denemeyle sınırlıdır. Hazırlama bittiğinde yayımlama aşamasının sayacı sıfırdan başlar.
- Shopify sorgu maliyeti ve doldurma hızı dikkate alınır. Eksik GraphQL yanıtı, yinelenen kimlik veya imleç, değişen sipariş ve yarım sayfalama kabul edilmez.
- Bir aktarım en fazla 500 sipariş ve 10.000 satış satırı içerebilir. Sipariş başına 20 iade, iade başına 100 ürün satırı ve 20 işlem sınırı vardır. Daha büyük sonuç kırpılmaz; işlem durur. Büyük mağazalar için bulk aktarım sonraki adımdır.
- Hazırlama biterken mağazanın veri sürümü ve bağlantının yetki nesli yeniden kontrol edilir. Aynı kontrol yayımlama işleminde de yapılır. Token yenilemesi yeni bağlantı sayılmaz; bağlantıyı kesmek veya yeniden yetki vermek eski işi geçersiz kılar.
- Satışlar ve işin başarı kaydı tek veritabanı işleminde yayımlanır. Kaynak raporla birlikte saklanır. Önizleme 24 saat geçerlidir; tamamlanan, iptal edilen veya kalıcı hata alan işin satış yükü temizlenir.

Birden fazla API örneği aynı kuyruğu güvenle tüketebilir. Shopify tüm sayfalar için atomik bir veritabanı görüntüsü sağlamaz. Alınan siparişlerin güncellenme zamanları sonunda tekrar kontrol edilir; sonuç yine belirtilen alınma zamanına ait bir rapor kopyasıdır.

## Kurulum ve doğrulama

Önce [Shopify bağlantısını](shopify-connection.md) yapılandır. Migration `0015` dahil uygulanmalıdır. İzin scripti yeniden çalıştırılmalı; önceki otomatik güncelleme onayı yeni kapsam için yenilenmelidir. Yeni dış servis gerekmez; mevcut aktarım işçisi açık olmalıdır. Migration işlemini şema sahibiyle, uygulamayı ayrı çalışma rolüyle çalıştır.

Web oturumu HttpOnly ve SameSite=Strict olarak kalır. Yazma işlemleri CSRF doğrulaması ister. Telefonda özel hesap işlemleri HTTPS gerektirir. Token tarayıcıya, telefona veya hata günlüğüne gönderilmez. Ad, e-posta, telefon ve adres alanları Shopify'dan istenmez; müşteri raporu için yalnızca platform kimliği kullanılır.

Testlerde sağlayıcı yanıtları taklit edilir; gerçek PostgreSQL, API oturumu, RLS, kalıcı iş, token yenileme ve yayımlama yolu çalışır. Gerçek mağaza kurulumu, izin incelemesi ve HTTPS ortamındaki uçtan uca pilot ayrıca yapılmalıdır. İsteğe bağlı saatlik kontrol ve [imzalı sipariş bildirimleri](shopify-webhooks.md) vardır. Tüm mağaza geçmişinin tek siparişli artımlı eşitlemesi henüz yoktur. Kalıcı geçmiş yalnızca gerçekten alınan siparişleri biriktirir.

Resmî başvurular: [siparişler](https://shopify.dev/docs/api/admin-graphql/2026-10/queries/orders), [satır tutarları](https://shopify.dev/docs/api/admin-graphql/2026-10/objects/LineItem), [iade işlemleri](https://shopify.dev/docs/api/admin-graphql/2026-10/objects/Refund).

## Vergi dahil fiyatlar

Vergi dahil ve hariç fiyatlar [ürün vergisi kurallarıyla](shopify-product-taxes.md) aynı modele dönüştürülür. Ürün vergisi ayrı saklanır; eski CSV dosyalarından vergi tahmin edilmez. Tahmini vergiler ve fiyata dahil gümrük vergileri aktarımı durdurur.

