# Shopify ürün vergileri

Shopify siparişleri vergi dahil veya hariç fiyat kullanabilir. Ürün satışı iki durumda da vergi hariç hesaplanır. Vergi oranı üzerinden yeni bir tutar üretilmez; Shopify'ın kaydettiği para tutarları kullanılır.

## Hesaplama

Satırın indirim sonrası tutarı, özgün adet × özgün birim fiyat − satıra dağıtılmış indirimlerdir. Fiyat vergi dahilse kaydedilen satır vergisi bu tutardan ayrılır. Vergi hariç fiyatlarda ayrıca vergi düşülmez.

Örneğin indirim sonrası 216 TL olan vergi dahil ürünlerde 36 TL vergi varsa ürün satışı 180 TL'dir. Müşteriye 108 TL dönmüş ve bunun 18 TL'si vergi ise ürün iadesi 90 TL'dir. Net ürün satışı 90 TL, kalan ürün vergisi 18 TL olur. Bu vergi net ürün satışına eklenmez.

Birim fiyat vergi hariç hale getirilmek için bölünmez. Üç adet ürünün toplam vergisi 5 TL olduğunda birim başına yuvarlama yapmak sonuçları değiştirebilir. Ayrı satır vergisi sayesinde özgün fiyat ve adet korunur.

## İade doğrulaması

Özgün/güncel sipariş ara toplamı, iade satırları ve başarılı para iadesi işlemleri birlikte karşılaştırılır. İade satırındaki ara toplamın vergi esası ancak bu tutarlar aynı sonucu veriyorsa kabul edilir. Birden fazla iade varsa her iade kendi başarılı işlem toplamıyla da eşleşmelidir.

İade miktarı özgün adedi, ürün iadesi vergi hariç ürün tutarını, iade vergisi de özgün vergiyi aşamaz. Eksik vergi alanı sıfır kabul edilmez. Tahmini vergiler, fiyata dahil gümrük vergileri ve mutabık olmayan ek ücretler aktarımı durdurur. Satır başına en fazla sekiz vergi kaydı alınır; sonuç kırpılmaz. Aktarımın ödenmiş ürün ve ürün vergisi toplamları ayrı ayrı en fazla 1 trilyon olabilir.

Kargo vergisi ürün vergisi değildir. Kargo ve dağıtılmamış düzeltme içeren iadeler bu sürümde desteklenmez. Sipariş düzenlemeleri ve kısmi tahsilat sınırları da devam eder.

## Mimari ve kayıt

`SalesFinancialRules`, HTTP, SQL ve arayüzden bağımsız hesaplama kurallarını içerir. Shopify okuyucusu yalnızca kaynağı doğrular, sınırlı sayfalama yapar ve tutarları bu kurallara verir. Diğer veri kaynakları da aynı para tutarı modelini kullanabilir.

`SalesLineTaxes` satır vergisini, iade vergisini ve verginin fiyata dahil olup olmadığını ayrı tutar. Bu alanlar hazır iş yükünde ve yayımlanan satış satırında birlikte saklanır. Veritabanı kısıtları da tutar sınırlarını korur. Satışlar mevcut sahiplik filtreleri ve FORCE RLS altında kalır; yeni tablo veya servis gerekmez.

Migration `0012` uygulanmalıdır. Eski CSV satırlarında vergi alanları `NULL` kalır; bilinmeyen vergi sıfır gibi gösterilmez. Önceden hazırlanmış iş yükleri okunabilir. Vergi bilgisi olmayan dosyaların parmak izi değişmez. Vergi bilgisi bulunan satırların parmak izi vergi tutarlarını ve fiyat esasını da kapsar.

## Ekranlar

Önizleme ve genel bakış, vergi biliniyorsa net ürün satışını vergi hariç olarak adlandırır. **Vergi ayrıntıları** isteğe bağlı açılır; satış vergisi, iade vergisi ve kalan ürün vergisi burada ayrı gösterilir. Kullanıcıdan vergi oranı veya yeni dosya sütunu istenmez.

Vergiler de iadeler gibi özgün sipariş tarihine yazılır. Bu ekran, banka hareketi veya vergi beyan dönemi raporu üretmez. Kaynağın son 30 günlük kapsamı değişmez.

Doğrulamalar taklit Shopify yanıtlarıyla yapılır; gerçek mağaza pilotu ayrıca gerekir. Kaynak alanlar: [satır vergileri](https://shopify.dev/docs/api/admin-graphql/2026-10/objects/LineItem), [sipariş tutarları](https://shopify.dev/docs/api/admin-graphql/2026-10/objects/Order), [iade satırları](https://shopify.dev/docs/api/admin-graphql/2026-10/objects/RefundLineItem).

## Farklı uygulama sürümleri

Vergi alanı taşıyan iş ve raporlar para biçimi sürümü 2 ile saklanır. İşçi ve API, desteklediği biçimi yalnızca veritabanı işlemi boyunca bildirir. İstemciden bu ayar alınmaz.

Eski işçiler sürüm 2 işlerini göremez. Eski okuyucular sürüm 2 satış satırlarını okuyup vergiyi tekrar satışa ekleyemez. Veritabanı tetikleyicileri, yeni bir işi eski para biçiminde yayımlamayı ve vergi bilgisini düşürmeyi ayrıca engeller. Eski CSV ve sürüm 1 işleri okunmaya devam eder.

Bu koruma, ayrı ve yetkisiz çalışma rolüyle kullanılır; uygulama süper kullanıcı veya BYPASSRLS rolüyle çalıştırılmaz. Şema sahibi yalnızca migration için kullanılır. Yeni akışa trafik vermeden önce migration'ı uygula ve yeni API/işçi örneklerini hazırla. Eski API'ye düşen yeni biçimli rapor isteği yanlış tutar göstermek yerine bulunamadı yanıtı verebilir; geçişte bu istekler yeni API'ye yönlendirilmelidir.
