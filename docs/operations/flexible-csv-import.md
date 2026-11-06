# Farklı satış dosyalarını içe aktarma

Kullanıcı kendi CSV dosyasını seçer, sütunların karşılıklarını kontrol eder ve
önizlemeyi onaylar. Başlıkların şablondaki adlarla veya sırayla gelmesi gerekmez.
Bu akış #57 kapsamında geliştirilmiştir.

## Yerel deneme

Çalışan API ve Expo terminallerinde `Ctrl+C` yap. Docker Desktop açık olsun.
İlk PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine
git fetch origin
git switch feat/flexible-csv-import
git pull --ff-only origin feat/flexible-csv-import
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

Script API'yi derler, migration 0008 dahil bekleyen migration'ları uygular ve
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

## Dosya seçimi ve eşleme

1. Mağazayı aç, **Veri ekle → CSV dosyamı seç** yolunu izle.
2. Başlık önerilerini ve ilk beş satırı kontrol et. Gerekirse sütunları değiştir.
3. Sayı ve tarih biçimini açıkça seç. Saat dilimi içermeyen tarihler mağazanın
   saat diliminde yorumlanır. Yaz saati geçişinde belirsiz veya geçersiz saatler
   reddedilir; böyle kayıtlar için saat dilimi içeren ISO tarih kullan.
4. Dosyadaki ödeme durumlarını ödenmiş, bekleyen veya iptal durumuna eşleştir.
   Bilinmeyen bir durum kendiliğinden ödenmiş sayılmaz.
5. **Eşlemeyi doğrula ve önizle** düğmesine bas. Hata varsa hiçbir satır yayımlanmaz.
6. Tutarları kontrol et. Dosyanın tam geçmiş olduğunu onaylayıp raporları oluştur.

**Birim fiyat** tek ürünün fiyatıdır. Sipariş toplamını bu alana eşleme.
İndirim ve iade tutarları bütün satış satırına aittir. Bunların ürün başına veya
sipariş başına verildiği dışa aktarımlar önce bu sözleşmeye dönüştürülmelidir.
Bu sürüm platforma özel bütün hesaplama biçimlerini otomatik tanımaz.

Sipariş numarası, tarih, ürün kodu, ürün adı, adet ve birim fiyat zorunludur.
Müşteri kodu isteğe bağlıdır. Kod eksikse satış gelire girer, müşteri sayısına girmez.
Müşteri adı, e-posta, adres veya kart bilgisi yükleme. Kullanılmayan sütunlar satış
kayıtlarına aktarılmaz. Dosya ve örnek satırlar sunucuda kalıcı olarak saklanmaz.

Satır numarası eksikse sipariş içindeki dosya sırasına göre numaralandırmayı
onaylayabilirsin. Bu numara platformun kalıcı satır kimliği yerine geçmez.
İndirim veya iade sütunu yoksa sıfır varsayımı ayrıca onay ister. Durum sütunu yoksa
tüm dosya için durumu kendin seçmelisin. Bu seçimler önizlemede yeniden doğrulanır.

| Biçim | Destek |
| --- | --- |
| Kodlama | UTF-8; baştaki BOM kabul edilir |
| Ayırıcı | Virgül veya noktalı virgül; belirsizse kullanıcı seçer |
| Sayı | `1234.56`, `1,234.56` veya seçilen Türkçe biçimde `1234,56`, `1.234,56` |
| Tarih | Saat dilimli ISO, `dd.MM.yyyy`, `dd.MM.yyyy HH:mm:ss`, `yyyy-MM-dd`, `yyyy-MM-dd HH:mm:ss` |
| Tutar | Negatif olmayan, en fazla iki ondalık; parasal alan başına en fazla 1.000.000 |
| Dosya | En fazla 2 MiB, 10.000 veri satırı, 40 benzersiz başlık |
| Başlık | En fazla 80 karakter; dış boşluklar temizlenir, Unicode NFC uygulanır |
| Kayıt | En fazla 16.384 karakter; ürün adı en fazla 200 karakter |

Tarih biçimi gün içeriyorsa saat gece yarısı kabul edilir. Ondalık virgül içeren
bir değeri virgülle ayrılmış CSV'de tırnak içine al. Bozuk gruplama ve fazla ondalık
reddedilir; noktalama işaretleri gelişigüzel silinmez. Sütun başlıkları, temizleme
sonrasında büyük/küçük harfe duyarlıdır.

## Eşleme profilleri

Geçerli önizlemeden sonra bir ad verip **Eşlemeyi kaydet** düğmesine bas.
Sonraki dosyada aynı mağazanın kayıtlı profilini seçebilirsin. Başlıkların sırası
değişebilir; başlık kümesi ve ayırıcı aynı olmalıdır. Farklı şemanın profili seçilemez.
Profili uygulamak dosyayı doğrulamanın yerine geçmez. Her aktarım yeniden incelenir.

Her mağazada en fazla on profil tutulur. Profil yalnızca başlıkları, eşlemeyi ve
biçim seçimlerini içerir. Ham CSV, örnek satırlar ve hesap parolaları profile girmez.
Profili silmek satışları silmez. Mağaza silinince ona ait profiller de silinir.
Eşleme değişince önceki önizleme ve yayımlama onayı arayüzde iptal olur.

## Aynı sonucu üreten üç deneme dosyası

Bunlar kurgu verilerdir; gerçek bir mağazanın kayıtları değildir.
Mağazayı `TRY` ve `Europe/Istanbul` ile oluştur.

| Dosya | Sayı biçimi | Tarih biçimi |
| --- | --- | --- |
| `database/imports/sample-store-sales.csv` | Nokta ondalık | ISO |
| `database/imports/sample-store-sales-turkish.csv` | Virgül ondalık | `dd.MM.yyyy HH:mm:ss` |
| `database/imports/sample-store-sales-reordered.csv` | Nokta ondalık | ISO |

Türkçe dosya noktalı virgül, Türkçe başlık ve durumlar içerir. Yeniden sıralanmış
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
biçim dönüşümü ve profil veritabanı erişimini yapar. Application katmanı eşleme
sözleşmesini, ortak finansal doğrulamayı ve önizleme akışını yönetir. Hem şablon hem
eşlenmiş CSV aynı tutar, iade, sipariş tutarlılığı ve benzersiz satır kurallarından geçer.

Profil sorgularında sahip ve mağaza filtresi vardır. PostgreSQL zorunlu satır
politikası ve bileşik yabancı anahtar ikinci korumayı sağlar. Sahip bilgisi oturumdan
alınır; CSV'den veya istemcinin eşleme alanından alınmaz. Kaynak SQL, betik veya özel
regex çalıştırılmaz. Profil kotası mağaza satırı kilidiyle eşzamanlı isteklerde de korunur.

Web çerez/CSRF, telefonda HTTPS, hesap doğrulama, hız sınırları ve gövde sınırları
korunur. Yalnızca eşlenmiş önizleme uç noktasının JSON sınırı base64 taşımaya göre
artırılmıştır; çözülen dosya hâlâ 2 MiB sınırındadır. Diğer JSON uç noktaları 16 KiB kalır.

Migration hesabı ile uygulama çalışma hesabı ayrı tutulur. Gerçek ortamda 0008'den
sonra `database/setup/0004_store_runtime_permissions.sql` dosyasını migration hesabıyla
yeniden çalıştır. API çalışma hesabı tablo sahibi, superuser veya BYPASSRLS olamaz.

## Sınırlar ve sonraki aşama

Bu akış tam geçmiş dosyasını yayımlar. Artımlı senkronizasyon veya webhook değildir.
Önizleme 15 dakika boyunca sınırlı süreç belleğinde tutulur; API yeniden başlarsa
tekrar hazırlanır. Profiller PostgreSQL'de kalıcıdır. Çok örnekli sunucu yayını için
önizlemelerin kalıcı iş kaydına taşınması gerekir. Bu çalışma yatay ölçekli üretim
ortamı kurulduğu anlamına gelmez.

Bir sonraki aşama kalıcı aktarım işleri, iş durumları ve güvenli yeniden denemedir.
Platform API'leriyle ilk senkronizasyon ve imza doğrulamalı webhook'lar bunun üstüne
ayrı entegrasyonlar olarak kurulmalıdır. Mağaza kayıtlarının tek bir ortak satış
modelinde doğrulanması bu geçişi kolaylaştırır.

## Doğrulama

Birim testleri biçim dönüşümünü, açık varsayımları ve belirsiz saatleri kontrol eder.
API testleri üç eşdeğer dosyayı, farklı eşlemenin değişen sonucunu, profil saklamayı,
çapraz hesap erişimini, veritabanı satır politikasını ve eşzamanlı profil kotasını sınar.
Chromium akışı gerçek API, PostgreSQL ve yerel Mailpit ile hesap oluşturma,
e-posta doğrulama, dosya seçimi, profil kaydetme/yeniden kullanma ve yayımlamayı sınar.
Fiziksel telefonda Expo Go ile etkileşim bu otomatik testin kapsamına girmez.
