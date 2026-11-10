# Kalıcı satış aktarımları

Dosya hazırlandıktan sonra sayfa kapansa veya API yeniden başlasa da işlem kaybolmaz.
Mağazaya dönünce **Kaldığım yerden devam et** ile önizleme açılır. Dosyanın tam satış
geçmişi olduğu yeniden onaylanır. **Onayla ve raporları oluştur** işlemi sıraya alır.
İşlem sürerken eski raporlar korunur. Sonuç hazır olduğunda ekran güncellenir.

**Aktarım geçmişi** son 20 işlemi gösterir. Geçici sorunda sistem önce kendisi dener.
Otomatik denemeler biterse uygun işte **Yeniden dene** görünür. Dosyayı tekrar yüklemek
gerekmez. Mağazanın verisi başka işlemle değişmişse güncel dosyayla yeni önizleme gerekir.

## Yerel deneme

Önce çalışan API ve Expo terminallerinde `Ctrl+C` yap. Docker Desktop açık olsun.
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

Script migration 0009 dahil bekleyen migration'ları uygular. Mevcut mağaza ve satışlar
korunur. API terminalini açık tut. Çalışan API üzerine yeniden derleme yapma.

İkinci PowerShell terminalinde:

```powershell
Set-Location C:\Users\USER\ecommerce-analytics-engine\mobile\ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
$env:EXPO_PUBLIC_ACCOUNT_WEB_URL = "http://localhost:8081"
npx expo start --web --localhost --port 8081 --clear
```

`http://localhost:8081` üzerinden mevcut deneme hesabınla giriş yap. Mailpit yerel
posta kutusudur: `http://localhost:8025`. Dışarıya e-posta gönderilmez.
Telefondaki hesap işlemleri için cihazın erişebildiği HTTPS API gerekir;
telefondaki `localhost` bilgisayarını göstermez.

Denemek için `database/imports/sample-store-sales-turkish.csv` dosyasını seç.
Önizleme hazırken sayfayı yenile. Mağazaya dönüp kaldığın yerden devam et.
Onayla ve raporları oluştur. Beklenen sonuç: **8 satır, 1.170 TL net, 5 ödenmiş sipariş**.
Geçmişi açıp tamamlanan işlemi gör. Aynı satışları yeniden aktarınca sürüm artmaz.

## İş akışı ve sorumluluklar

Application katmanı dosyayı doğrular ve özetini hazırlar. Infrastructure katmanı
sahiplik kapsamındaki iş kaydını ve işçi kuyruğunu PostgreSQL'de tutar. API yalnızca
sahipliği, HTTP sözleşmesini ve işçinin yaşam döngüsünü yönetir. Mobil istemci işin
sonucunu takip eder; satış kayıtlarını kendisi yayımlamaz.

| Durum | Anlamı |
| --- | --- |
| `ready` | Doğrulandı; kullanıcı onayı bekleniyor |
| `queued` | Onaylandı; işçi bekleniyor veya geçici sorundan sonra tekrar denenecek |
| `processing` | Bir işçinin geçerli kiralaması var |
| `succeeded` | Satışlar ve sonuç kaydı birlikte kaydedildi |
| `failed` | Denemeler durdu; uygun iş tekrar denenebilir |
| `cancelled` | Yayımlanmamış işlem iptal edildi |
| `expired` | Önizlemenin süresi doldu |

`processing` ayrı bir kalıcı durum değildir; kuyruktaki geçerli kiralamadan hesaplanır.
İşçi `FOR UPDATE SKIP LOCKED` ile bir iş alır. Kiralama iki dakika, işlem zaman sınırı
60 saniyedir. Her kiralamada yeni kimlik üretilir. Süresi biten eski işçi, işi başka
bir işçi aldıktan sonra sonucu kaydedemez. API'ler aynı veritabanını kullanarak iş
alabilir; bunun için uygulamaya SUPERUSER veya BYPASSRLS verilmez.

Yayımlama, dosya düzeninin öğrenilmesi, işin tamamlanması ve kuyruğun temizlenmesi
aynı transaction içindedir. Herhangi biri başarısızsa hepsi geri alınır. Onay isteği
tekrarlanırsa aynı iş döner. Başarılı iş tekrar onaylanınca saklanan sonuç döner.
Aynı satışların parmak izi yeni veri sürümü oluşturulmasını da önler.

Kilit sırası mağaza, iş, kuyruk şeklindedir. İş alma yalnızca kuyruk satırını kilitler.
İptal yayımlamadan önce kaydedilirse eski işçi satış yayımlayamaz. Yayımlama önce
biterse iptal isteği başarılı sonucu döndürür; tamamlanmış raporu geri almaz.

## Sınırlar, saklama ve izinler

Ham CSV ve kullanılmayan sütunlar kaydedilmez. Doğrulanmış satış satırları ile eşleme
24 saatlik geçici iş verisi olarak tutulur. İş verisi en fazla 8 MiB'dir. Mağaza
başına en fazla iki tamamlanmamış veya tekrar denenebilir dosya saklanır.
Dosyanın kendisi hâlâ 2 MiB ve 10.000 satırla sınırlıdır.

Başarı, iptal veya tekrar denenemeyen hatada geçici satırlar hemen kaldırılır.
Süresi dolan kayıtlar işçinin 30 saniyelik taramasıyla temizlenir. İşçi kapalıysa
fiziksel temizlik sonraki açılışta yapılır; süresi dolan dosya onaylanamaz.
Özet geçmişi en fazla 30 gün ve mağaza başına 50 kayıttır. Ekran son 20 kaydı gösterir.
Mağazayı silmek satışları, işleri, kuyruk kayıtlarını ve dosya düzenlerini de siler.
Veritabanı yedeklerinin saklama politikası ayrıca yönetilmelidir.

`commerce.import_jobs` zorunlu sahiplik satır politikasıyla korunur. Sorgular ayrıca
hesap ve mağaza filtresi kullanır. `operations.import_dispatch` işçilerin hesaplar
arasında iş bulması için yalnızca kimlik, zaman ve kiralama bilgisi taşır. Satış,
eşleme veya özet içermez. Dış API'de bu tabloyu listeleyen uç nokta yoktur.

Üretimde migration 0009'dan sonra migration hesabıyla çalışma izinlerini güncelle:

```sh
psql --set=runtime_role=commerce_runtime --file=database/setup/0004_store_runtime_permissions.sql
```

Çalışma hesabı özel şema/tablo sahibi veya ayrıcalıklı rol üyesi olamaz. Başlangıç
kontrolü yeni tabloların izinlerini de doğrular. Web çerezi, CSRF, HTTPS, hız sınırları
ve e-posta doğrulaması korunur. Günlüklere dosya satırı veya SQL hata ayrıntısı yazılmaz.
`Commerce.ImportJobs` ölçümü yalnızca sınırlı sonuç etiketleri içerir.

Geçici hatada ilk üç deneme otomatiktir; toplam üst sınır beştir. Otomatik denemeler
arasında 5 ve 10 saniye beklenir. Süre, mağaza sürümü veya tekrar sınırı aşılırsa
geçici veri bırakılmaz. `StoreImportJobs__WorkerEnabled` varsayılan olarak açıktır.
`Testing` ortamında testler işi elle yürütür; üretimde bu seçenek kapatılamaz.

Eski `/previews` ve `/previews/mapped` yolları uyumluluk için korunur; 15 dakikalık
süreç belleğini kullanırlar. Yeni uygulama `/import-jobs` yollarını kullanır.
Eski bir önizleme yeni sürümde kendiliğinden kalıcı işe dönüşmez.

## Doğrulama ve sonraki adım

Testler yeni sunucudan devam etmeyi, iki işçinin yarışını, eski kiralamanın
reddedilmesini, transaction geri almayı, iptali, tekrar bütçesini, süreyi ve temizliği
kontrol eder. Ayrıcalıksız gerçek PostgreSQL rolüyle kuyruk alma ve sahiplik koruması
sınanır. Tarayıcı akışı gerçek API, PostgreSQL ve yerel Mailpit kullanır.

Bu değişiklik canlı mağaza bağlantısı veya üretim yayını değildir. Aktarım hâlâ tam
geçmiş dosyasını değiştirir. Sonraki aşama tek bir mağaza platformunun API adaptörü,
ilk geçmiş aktarımı, imzalı webhook kabulü ve kaçan olayların API ile karşılaştırılmasıdır.
Platform olayları için kalıcı olay kimliği ve artımlı güncelleme sözleşmesi ayrıca
kurulmalıdır; tam dosya kuyruğuna tek sipariş gönderilmemelidir.

Shopify bağlantı ve erişim yaşam döngüsünün ilk adımı [bağlantı rehberinde](shopify-connection.md)
açıklanır. Sipariş aktarımı henüz bu bağlantının kapsamına dahil değildir.
