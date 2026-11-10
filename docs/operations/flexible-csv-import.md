# Farklı satış dosyalarını içe aktarma

Kullanıcı CSV dosyasını seçer, hazırlanan rapor önizlemesini kontrol eder ve onaylar.
Sistem sütunları, tarihleri, sayıları ve bilinen ödeme durumlarını kendisi tanır.
Başlıkların şablondaki adlarla veya sırayla gelmesi gerekmez.
Bu akış #57 kapsamında geliştirilmiştir.

## Yerel deneme

Çalışan API ve Expo terminallerinde `Ctrl+C` yap. Docker Desktop açık olsun.
İlk PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine
git fetch origin
git switch feat/durable-import-jobs
git pull --ff-only origin feat/durable-import-jobs
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

Script API'yi derler, migration 0009 dahil bekleyen migration'ları uygular ve
kontrol eder. Mevcut mağazalar ve satışlar korunur. API terminalini açık tut.
Çalışan API'nin çıktısına yeniden derleme yapma; Windows dosyaları kilitler.

İkinci PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine\mobile\ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
$env:EXPO_PUBLIC_ACCOUNT_WEB_URL = "http://localhost:8081"
npx expo start --web --localhost --port 8081 --clear
```

`http://localhost:8081` adresinde **Mağazam** bölümüne gir. Mevcut deneme hesabını
kullanabilirsin. Yeni hesap doğrulama e-postası yerel Mailpit'te görünür:
`http://localhost:8025`. Bu denemede dışarıya e-posta gönderilmez.

## Dosya seçimi ve önizleme

1. Mağazayı aç, **Veri ekle → CSV dosyamı seç** yolunu izle.
2. Tanınan bir dosyada önizleme kendiliğinden hazırlanır. Uzun bir eşleme formu
   açılmaz. Aşağıdaki tutarları kontrol et.
3. Belirsiz veya eksik bir alan varsa yalnızca o seçim gösterilir. Örneğin
   `03/04/2026` için **Gün önce — 3 Nisan 2026** veya **Ay önce — 4 Mart 2026** seçilir.
   Seçimden sonra **Önizlemeyi hazırla** düğmesine basılır.
4. Dosyanın tam satış geçmişi olduğunu onayla ve raporları oluştur.

Tanınan alanları tekrar seçmek gerekmez. Sütunlar, ilk beş ham satır, kullanılan
ayırıcı ve bütün biçim seçenekleri **Dosya ayarlarını incele veya değiştir** bölümündedir.
Bir seçim değişirse önceki önizleme ve yayımlama onayı iptal olur.

Biçim tespiti yalnızca önizlemedeki beş satıra dayanmaz; dosyanın tamamını kontrol eder.
Gün ve ay sırası belirsizse tahmin yapılmaz. Sadece `1,234` gibi binlik veya üç ondalık
olarak anlaşılabilecek değerler varsa sayı biçimi ayrıca sorulur. Eksik indirim/iade
bilgisi kendiliğinden sıfıra çevrilmez. Bilinmeyen ödeme durumu ödenmiş sayılmaz.

Saat dilimi içermeyen tarihler mağazanın saat diliminde yorumlanır. Yaz saati
geçişindeki belirsiz/geçersiz saatler reddedilir; bu kayıtlar için saat dilimli ISO tarih kullan.
Hatalar her satır için aynı metni tekrar etmek yerine alan başına özetlenir.
İsteyen kullanıcı **Satır ayrıntılarını göster** bölümünde ilk 50 alan hatasını inceleyebilir.
Hatalı dosya mevcut raporları değiştirmez.

**Birim fiyat** tek ürünün fiyatıdır. Sipariş toplamını bu alana eşleme.
İndirim ve iade tutarları bütün satış satırına aittir. Bunların ürün başına veya
sipariş başına verildiği dışa aktarımlar önce bu sözleşmeye dönüştürülmelidir.
Bu sürüm platforma özel bütün hesaplama biçimlerini otomatik tanımaz.

Sipariş numarası, tarih, ürün kodu, ürün adı, adet ve birim fiyat zorunludur.
Müşteri kodu isteğe bağlıdır. Kod eksikse satış gelire girer, müşteri sayısına girmez. Müşteriler ekranında seçili dönemin müşteri kodu eksik ödenmiş sipariş sayısını ve iadeler düşüldükten sonraki satış tutarını görebilirsin. Bir sipariş birden fazla ürün içerse de bir kez sayılır.

Müşteriler ekranında Tümü seçiliyken net satışı en yüksek 100 müşteri görünür. Bir grup seçtiğinde sıralama o grubun tüm müşterileri arasından yapılır. Net satış eşitse müşteri kodu sıralamayı belirler.
Müşteri adı, e-posta, adres veya kart bilgisi yükleme. Kullanılmayan sütunlar satış
kayıtlarına aktarılmaz. Ham dosya ve kullanılmayan sütunlar saklanmaz. Doğrulanmış satışlar onay için 24 saatlik geçici iş kaydında tutulur.

Satır numarası eksikse sipariş içindeki dosya sırasına göre numaralandırmayı
onaylayabilirsin. Bu numara platformun kalıcı satır kimliği yerine geçmez.
İndirim veya iade sütunu yoksa sıfır varsayımı ayrıca onay ister. Durum sütunu yoksa
tüm dosya için durumu kendin seçmelisin. Bu seçimler önizlemede yeniden doğrulanır.

| Biçim | Destek |
| --- | --- |
| Kodlama | UTF-8; baştaki BOM kabul edilir |
| Ayırıcı | Virgül veya noktalı virgül; belirsizse kullanıcı seçer |
| Sayı | `1234.56`, `1,234.56` veya seçilen Türkçe biçimde `1234,56`, `1.234,56` |
| Tarih | Saat dilimli ISO; noktalı gün/ay/yıl, yıl-ay-gün ve `/` ile gün/ay/yıl veya ay/gün/yıl; yerel tarihlerde isteğe bağlı `HH:mm:ss` |
| Tutar | Negatif olmayan, en fazla iki ondalık; parasal alan başına en fazla 1.000.000 |
| Dosya | En fazla 2 MiB, 10.000 veri satırı, 40 benzersiz başlık |
| Başlık | En fazla 80 karakter; dış boşluklar temizlenir, Unicode NFC uygulanır |
| Kayıt | En fazla 16.384 karakter; ürün adı en fazla 200 karakter |

Tarih biçimi gün içeriyorsa saat gece yarısı kabul edilir. Ondalık virgül içeren
bir değeri virgülle ayrılmış CSV'de tırnak içine al. Bozuk gruplama ve fazla ondalık
reddedilir; noktalama işaretleri gelişigüzel silinmez. Sütun başlıkları, temizleme
sonrasında büyük/küçük harfe duyarlıdır.

## Dosya düzenini hatırlama

**Bu mağaza için dosya düzenini hatırla** seçeneği açıktır; istersen kapatabilirsin.
Profil adı yazmak veya ayrı bir kaydetme düğmesine basmak gerekmez. Sistem düzeni
raporlar başarıyla yayımlandığında `CSV düzeni 1` gibi bir adla saklar. Yalnızca
önizleme yapmak veya iptal etmek yeni düzen kaydetmez.

Satışlar ve hatırlama tercihi aynı veritabanı işlemi içinde sonuçlanır. İstemcinin
ayrıca ikinci bir kayıt isteği göndermesi gerekmez. Sayfayı kapatmak, sunucunun
başarıyla tamamladığı bir yayımlamanın düzenini kaybettirmez. Eşleme bilgisi istemcinin
yayımlama gövdesinden alınmaz; doğrulanmış sunucu önizlemesinden alınır.

Sonraki dosyada mağazaya ait uygun tek düzen varsa otomatik uygulanır ve yeniden
doğrulanır. Başlıkların sırası değişebilir. Farklı fiyat veya tarih yorumları olan
birden fazla uygun düzen varsa bir kez seçim istenir; ilk profil gelişigüzel seçilmez.
Dosyanın sayı/tarih biçimi açıkça değişmişse eski biçimle okumakta ısrar edilmez.

Mağaza başına on düzen tutulur. Aynı eşleme yeni adlarla tekrar oluşturulmaz.
Sınır dolduğunda satışlar yine yayımlanır; yeni düzenin hatırlanamadığı bildirilir.
Dosya ayarlarından seçili düzen unutulabilir. Düzeni unutmak satışları silmez.
Mağaza silinince ona ait düzenler de silinir.

Düzende yalnızca başlıklar, eşlemeler ve biçim seçimleri tutulur. Ham CSV ve örnek
satırlar kalıcı kayda girmez. Önceden elle kaydedilmiş profiller de kullanılabilir.

## Aynı sonucu üreten üç deneme dosyası

Bunlar kurgu verilerdir; gerçek bir mağazanın kayıtları değildir.
Mağazayı `TRY` ve `Europe/Istanbul` ile oluştur.

| Dosya | Sayı biçimi | Tarih biçimi |
| --- | --- | --- |
| `database/imports/sample-store-sales.csv` | Nokta ondalık | ISO |
| `database/imports/sample-store-sales-turkish.csv` | Virgül ondalık | `dd.MM.yyyy HH:mm:ss` |
| `database/imports/sample-store-sales-reordered.csv` | Nokta ondalık | ISO |

Üç dosyada da normal akışta sütun veya biçim seçmek gerekmez. Türkçe dosya noktalı
virgül, Türkçe başlık ve durumlar içerir. Yeniden sıralanmış
İngilizce dosyada hem sütunlar hem satırlar farklı sıradadır. Üçünün beklenen sonucu:
**8 satır, 1.220 TL brüt, 50 TL iade, 1.170 TL net, 5 ödenmiş sipariş, 2 bilinen müşteri**.

Eşlenmiş aktarımlarda tekrar kontrolü dosyanın ham baytlarından değil, doğrulanmış
satış kayıtlarından hesaplanır. Aynı satışları üreten biçim farkları yeni sürüm
oluşturmaz. Aynı dosyada birim fiyatı başka sütundan almak sonucu değiştiriyorsa yeni
sürüm oluşur. Eski şablon uç noktası ham dosya parmak izini korur; o yolla aktarılmış
bir dosya ilk kez eşleme yolundan gönderilirse bir ek veri sürümü oluşabilir.
Bu durum satışları toplamaz; aktif rapor tam dosyayla değiştirilir.

## Mimari ve güvenlik

API yalnızca isteği ve sahipliği yönetir. Infrastructure katmanı sınırlı CSV okuma,
dosyanın tamamından biçim tespiti, biçim dönüşümü ve profil veritabanı erişimini yapar. Application katmanı eşleme
sözleşmesini, ortak finansal doğrulamayı ve önizleme akışını yönetir. Hem şablon hem
eşlenmiş CSV aynı tutar, iade, sipariş tutarlılığı ve benzersiz satır kurallarından geçer.

Profil sorgularında sahip ve mağaza filtresi vardır. PostgreSQL zorunlu satır
politikası ve bileşik yabancı anahtar ikinci korumayı sağlar. Sahip bilgisi oturumdan
alınır; CSV'den veya istemcinin eşleme alanından alınmaz. Kaynak SQL, betik veya özel
regex çalıştırılmaz. Profil kotası mağaza satırı kilidiyle eşzamanlı isteklerde de korunur. Otomatik hatırlama
yayımlama transaction'ını kullanır; satışın onaylanması ile düzenin öğrenilmesi birbirinden kopmaz.

Web çerez/CSRF, telefonda HTTPS, hesap doğrulama, hız sınırları ve gövde sınırları
korunur. Yalnızca eşlenmiş önizleme uç noktasının JSON sınırı base64 taşımaya göre
artırılmıştır; çözülen dosya hâlâ 2 MiB sınırındadır. Diğer JSON uç noktaları 16 KiB kalır.

Migration hesabı ile uygulama çalışma hesabı ayrı tutulur. Gerçek ortamda 0009'dan
sonra `database/setup/0004_store_runtime_permissions.sql` dosyasını migration hesabıyla
yeniden çalıştır. API çalışma hesabı tablo sahibi, superuser veya BYPASSRLS olamaz.

## Sınırlar ve sonraki aşama

Bu akış tam geçmiş dosyasını yayımlar. Artımlı senkronizasyon veya webhook değildir.
Yeni uygulamada önizleme 24 saatlik kalıcı iş kaydında tutulur. Sayfa veya sunucu
kapanınca mağazaya dönerek devam edebilirsin. Onaylanan iş sunucuda yürür; durum ve
sonuç **Aktarım geçmişi** bölümünden izlenir. İptal, tekrar deneme ve saklama sınırları
[kalıcı aktarım rehberinde](import-jobs.md) açıklanmıştır.

Platform API'leriyle ilk senkronizasyon ve imza doğrulamalı webhook'lar bunun üstüne
ayrı entegrasyonlar olarak kurulmalıdır. Mağaza kayıtlarının tek bir ortak satış
modelinde doğrulanması bu geçişi kolaylaştırır.

## Doğrulama

Birim testleri biçim dönüşümünü, dosyanın tamamından tespiti, belirsiz gün/ay sırasını,
binlik/ondalık riskini, açık varsayımları ve belirsiz saatleri kontrol eder.
API testleri üç eşdeğer dosyayı, farklı eşlemenin değişen sonucunu, profil saklamayı,
çapraz hesap erişimini, veritabanı satır politikasını ve eşzamanlı profil kotasını sınar.
Chromium akışı gerçek API, PostgreSQL ve yerel Mailpit ile hesap oluşturma,
e-posta doğrulama, dosya seçimi, otomatik önizleme, düzeni hatırlama/yeniden kullanma ve yayımlamayı sınar.
Ayrı tarayıcı kontrolleri tanınan dosyada formun kapalı kalmasını, belirsizlikte tek
seçim gösterilmesini ve tekrarlayan satır hatalarının tek kartta özetlenmesini sınar.
Fiziksel telefonda Expo Go ile etkileşim bu otomatik testin kapsamına girmez.

## Gerçek mağaza bağlantısının hedefi

Mağaza platformu destekleniyorsa ürünün hedef akışı **mağazanı bağla → erişimi onayla
→ raporları gör** olmalıdır. İlk geçmiş kayıtları platform API'sinden alınır.
Yeni sipariş ve iade değişiklikleri webhook ile gelir. Kaçan veya tekrarlanan olaylar
için kalıcı iş kuyruğu, yinelenme kontrolü ve düzenli API karşılaştırması gerekir.
Kullanıcıdan her siparişi veya CSV sütununu tekrar girmesi beklenmez.

Bu proje şu anda CSV yolunu sunar. Platform hesabı bağlantısı eklenmeden çalışan bir
bağlantı düğmesi gösterilmez. CSV, platform bağlantısı olmayan mağazalar ve ilk veri
aktarımı için kullanılabilir. Canlı bağlantı, CSV'den bağımsız bir adaptör olarak aynı
satış modeline ve doğrulama katmanına bağlanmalıdır.

İncelenen resmi kaynaklar: [Flatfile otomatik eşleme akışı](https://support.flatfile.com/articles/8569925090-mapping-data),
[Shopify webhook rehberi](https://shopify.dev/docs/apps/build/webhooks),
[Shopify teslim doğrulama ve yinelenme kuralları](https://shopify.dev/docs/apps/build/webhooks/verify-deliveries).
