# Ücretli servis olmadan yerel geliştirme

Bu yol geliştirme ve deneme içindir. Sunucu, alan adı, gerçek e-posta gönderimi, ödeme sağlayıcısı veya uygulama mağazası hesabı satın almayı gerektirmez. Mevcut bilgisayarın ve internet bağlantın kullanılır. Gerçek müşterilere sürekli hizmet verme kapasitesi bu kurulumun kapsamı dışındadır.

## Daha önce Shopify bağladıysan

Bu başlatıcı ayrı bir geliştirme veritabanı kullanır ve önceki PowerShell ayarlarını devralmaz. Eski bağlantının kaybolmuş gibi görünmemesi için önce [mevcut Shopify bağlantısına dönüş](existing-shopify-recovery.md) adımlarını uygula. Aynı Shopify uygulamasını ve eski anahtar halkasını kullan; yeniden hesap/mağaza oluşturarak eski veriyi taşımaya çalışma.

## Shopify bağlantısı görünmüyorsa

Proje klasöründe, uygulama açıkken veya kapalıyken çalıştır:

```sh
node scripts/run-local.mjs doctor
```

Komut araçları, özel ayar dosyalarının biçimini, eski/ayrılmış anahtar klasörlerindeki XML dosyalarının sayısını ve iki standart yerel PostgreSQL ortamındaki Shopify bağlantı sayılarını kontrol eder. Parola, token, anahtar XML içeriği, Client ID/Secret, tünel URL'si, mağaza alan adı veya hesap e-postası çıktıya yazılmaz. Özel ayar dosyaları yalnızca biçim kontrolü için okunur; anahtar XML içeriği hiç okunmaz. Docker inspect çıktısına PostgreSQL parolası alınmaz. Alt süreçlere yalnızca araçların ihtiyaç duyduğu ortam değişkenleri verilir.

Tanılama ayar/anahtar üretmez, ACL veya dosya izinlerini düzeltmez, migration çalıştırmaz, konteyner başlatmaz/durdurmaz ve Shopify'a bağlanmaz. PostgreSQL sorguları `default_transaction_read_only=on`, bağlantı ve sorgu zaman aşımıyla çalışır. Duran, erişilemeyen veya farklı Compose kimliği taşıyan veritabanı boş sayılmaz. Docker'ın terminaldeki uzak endpoint/context/TLS ayarları bu komutta kullanılmaz.

- Eski ortamda erişim kaydı varsa **mevcut bağlantıya dönüş** rehberini izletir.
- İki ortamda kayıt varsa hesabı/ortamı belirlemeni ister; kayıtları birleştirmez.
- Kayıt varken anahtar veya özel dosya eksikse yedeği geri getirmeyi önerir; yeni sır üretmez.
- Ayarlar yalnızca PowerShell terminalindeyse ücretsiz başlatıcının bunları devralmadığını açıklar.

Makine tarafından okunabilir, yine yalnızca özet içeren çıktı için:

```sh
node scripts/run-local.mjs doctor --json
```

Araç önkoşullarından biri hazır değilse çıkış kodu `1` olur; Shopify'ın isteğe bağlı kapalı olması tek başına hata kodu oluşturmaz. Çıktıdaki `valid`, ayar dosyasının biçiminin okunabildiğini belirtir; özellikle Windows ACL güvenliğine veya gerçek sağlayıcı erişimine ilişkin garanti değildir. Başlatıcının normal izin kontrolleri devam eder.

Kapsam standart `commerce-local-free` ve `ecommerce-analytics-engine` Compose projeleriyle standart anahtar klasörleridir. Farklı proje adı veya özel anahtar yolu kullanıyorsan ayrıca incelenmelidir. “Bulunamadı” verinin silindiği anlamına gelmez. Kayıt/anahtar sayısı token'ın çözülebildiğini veya hâlâ geçerli olduğunu kanıtlamaz. Native Windows tanılaması geliştiricinin bilgisayarında ayrıca doğrulanmalıdır.

## İlk açılış

Gerekenler: Node.js 24, `global.json` ile eşleşen .NET 10 SDK ve Compose eklentisiyle çalışan yerel Docker. Docker Engine ücretsiz kullanılabilir; Docker Desktop kullanıyorsan kendi kullanım koşullarına uygunluğunu kontrol et. Yeni paket indirmeleri npm/NuGet ve Docker'ın olağan ücretsiz kaynaklarını kullanır; araç ücretli bir plana geçmez.

Projenin ana klasöründe çalıştır:

```sh
node scripts/run-local.mjs doctor
node scripts/run-local.mjs start
```

İlk çalıştırma yerel PostgreSQL veritabanını hazırlar, migration'ları uygular, sınırlı çalışma hesabını oluşturur, API ve web ekranını derleyip açar. İlk indirme/derleme birkaç dakika sürebilir.

- Mağazam: **http://localhost:8081**
- Yerel API: `http://127.0.0.1:5156`
- Ayrılmış PostgreSQL: `127.0.0.1:55433`

Gerçek e-posta doğrulama ve parola sıfırlama için `.store-keys/local-development/mail.json` dosyasına Resend API anahtarını ekle ([kurulum adımları](account-email.md)). Ardından **Kendi mağazamı aç → Hesap oluştur** ile devam et, gelen kutundaki doğrulama bağlantısını aç, mağazanı oluştur ve örnek CSV dosyasıyla raporu dene. Shopify bu ilk denemede kapalıdır.

`Ctrl+C` API ve web ekranını kapatır. Veritabanını durdurmak için:

```sh
node scripts/run-local.mjs stop
```

Veriler silinmez. Sonraki açılışta aynı `start` komutunu kullan. Araç başka bir Compose projesindeki veritabanına, uzak Docker bağlantısına veya üretim ortamı değişkenlerine bağlanmaz. Dolu portları kendiliğinden boşaltmaz; ilgili uygulamayı kendi terminalinden durdurmalısın. `5156`, `8081` ve `55433` portlarını bu kurulum kullanır.

## Yerel Resend API ayarı

E-posta gönderimi Mailpit/SMTP yerine **Resend HTTP API** üzerinden çalışır. Resend'in ücretsiz katmanı aylık 3.000 e-posta (günde 100) sunar.

`.store-keys/local-development/mail.json` dosyasını oluştur:

```json
{
  "apiKey": "re_...",
  "from": "Commerce Analytics <onboarding@resend.dev>"
}
```

Kendi alan adını Resend'de doğrulamadığın sürece `onboarding@resend.dev` yalnızca kendi Resend hesap adresine gönderim yapar. Canlı ortamda doğrulanmış alan adındaki gönderici adresini kullan. `mail.json` Git dışında kalır ve başlatıcı tarafından kısıtlı dosya izinleriyle korunur.

## Yerel verilerin güvenliği

Parolalar ve sabit gizlilik anahtarı ilk açılışta `.store-keys/local-development/settings.json` içine rastgele üretilir. Sonraki açılışlarda yenilenmez. Data Protection anahtarları aynı özel klasördeki `keyring` altına yazılır. Bu klasör Git dışında kalır. Linux/macOS üzerinde klasör `0700`, ayar dosyaları `0600` olur; Windows'ta kullanıcı ve SYSTEM için özel ACL uygulanır. Windows ACL akışı bu pakette Linux üzerinde uçtan uca çalıştırılamamıştır; Windows pilotunda ayrıca doğrulanmalıdır.

Bu dosyaları sohbet, ekran görüntüsü veya Git'e koyma. Veritabanı yedeğiyle birlikte anahtarları ve ayarları güvenli biçimde koru. Mevcut Docker volume'u varken ayar dosyası kaybolursa araç yeni parola üretip devam etmez. Eski dosyanı geri yüklemelisin. Araç volume silmez veya mevcut veriyi kendiliğinden sıfırlamaz.

Migration için yönetici hesabı kullanılır; çalışan API yalnızca `commerce_local_runtime` hesabını alır. Bu hesap SUPERUSER, BYPASSRLS, CREATEDB ve CREATEROLE yetkileri taşımaz. npm derlemesine ve paket kurulumuna veritabanı/e-posta/Shopify sırları verilmez. Web, veritabanı ve API yalnızca loopback üzerinde dinler. Yerel geliştirme anahtar dosyaları üretim için sertifikayla şifrelenen anahtar halkasının yerine geçmez.

## Ücretsiz Shopify ve webhook denemesi

Shopify'ın geliştirme mağazasını ve test siparişlerini kullan. Gerçek ödeme alma veya ücretli mağaza/eklenti satın alma adımı yoktur. Hesap ve geliştirme mağazasını kendin açmalısın; gerçek uygulama kimlik bilgileri bu depoda bulunmaz.

1. Yerel ortamı `start` komutuyla aç.
2. İkinci terminalde yalnızca Shopify geçidini aç:

   ```sh
   node scripts/run-shopify-relay.mjs
   ```

3. Resmi `cloudflared` aracını bilgisayarına kurduktan sonra üçüncü terminalde ücretsiz geçici tüneli aç:

   ```sh
   cloudflared tunnel --url http://127.0.0.1:5157
   ```

   Tüneli **5157 geçit portuna** yönlendir. Tam API, web, veritabanı veya test posta kutusunu tünele bağlama. Tüneli açmak izin verilen Shopify yollarını internete erişilebilir yapar; uygulamanın ham gövde HMAC doğrulaması devam eder. Quick Tunnel kalıcı adres veya kesintisiz çalışma garantisi sunmaz.

4. `.store-keys/local-development` klasöründe `shopify.json` oluştur. Şablon: [local-settings.example.json](../../integrations/shopify/local-settings.example.json). Gerçek `clientId`, `clientSecret` ve Cloudflare'ın verdiği tam `https://...trycloudflare.com` adresini yalnızca özel dosyaya yaz. Dosya tam olarak bu üç alanı içermeli. Anahtar değerlerini paylaşma.
5. API/web terminalinde `Ctrl+C` kullanıp `node scripts/run-local.mjs start` ile yeniden aç. Özel dosya varsa Shopify bağlantısı, bildirimler ve gizlilik işçisi açılır. Test posta kutusu yerel kalır.
6. Shopify uygulamasında callback adresini `https://<tünel>.trycloudflare.com/api/integrations/shopify/callback` olarak ayarla. [Abonelik örneğindeki](../../integrations/shopify/webhooks.toml.example) API alan adlarını aynı tünel adresiyle değiştir. Bu örnek mevcut Shopify uygulaması tanımına eklenir; tek başına uygulama tanımı değildir.
7. Web ekranında mağazanı bağla; test siparişi, iade, kaldırma ve gizlilik taleplerini dene. Hızlı güncelleme için ekrandaki kullanıcı onayı hâlâ gerekir.

Geçit sadece beş kesin webhook POST yolunu taşır. Hesap, mağaza ve sağlık uçlarını dışarı açmaz. OAuth dönüşündeki imzalı sorguyu değiştirmeden sabit `http://localhost:5156` callback'ine 303 ile yönlendirir; tarayıcı bağlama çerezi localhost'ta kalır. API'nin JSON hata ayrıntıları, çerezleri ve yönlendirmeleri dışarı taşınmaz. Geçit, tünel adresini, gövdeyi veya OAuth sorgusunu günlüğe yazmaz.

Tarayıcı ile API aynı bilgisayarda olmalı. Geçit yalnızca bu geliştirme düzeni için hazırlanmıştır. Tünel adresi değiştiğinde özel dosyayı, Shopify callback'ini ve abonelik adreslerini birlikte güncelle. Sabit gizlilik anahtarını değiştirme. Deneme bitince tünel ve geçit terminallerini kapat. Shopify'ı tekrar kapatmak için özel `shopify.json` dosyasını güvenli biçimde kaldırıp API/web'i yeniden başlat.

Resmi bilgiler: [Cloudflare Quick Tunnels](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/), [Shopify geliştirme mağazaları](https://shopify.dev/docs/apps/build/dev-dashboard/development-stores).

## Test ve ücretsiz kota

Bağımlılık gerektirmeyen yerel araç testleri:

```sh
node --test scripts/test/*.test.mjs
```

Gerçek API, sınırlı veritabanı hesabı, test e-postası, CSV ve güvenlik başlıklarıyla tarayıcı denemesi için `start` açıkken:

```sh
cd mobile/ECommerceAnalytics.Mobile
npx playwright install --only-shell chromium
cd ../..
node scripts/test/local-browser.mjs
```

Bu deneme yalnızca localhost'u kullanır ve `example.test` adresli deneme hesabı oluşturur. Görüntü `artifacts/local-development/local-store-report.png` içine kaydedilir. Gerçek Shopify kurulumu veya Windows doğrulaması yapılmış sayılmaz.

GitHub Actions bu pakette yalnızca elle başlatılır; push ve PR açılışı otomatik dakika tüketmez. Otomatik kontroller yerine yerel test sonuçları PR'da belirtilir. Elle workflow başlatmadan önce GitHub hesabındaki kalan ücretsiz kotayı ve ücretli harcama sınırını kontrol et. Bu araç hesap faturalandırma ayarlarını okuyamaz veya değiştirmez; ücret oluşmayacağına ilişkin hesap düzeyinde garanti vermez. Zorunlu dal kontrolleri olan depolarda birleştirme için kontrol politikası sahibiyle ayrıca değerlendirme gerekir; araç dal güvenlik kurallarını gevşetmez.
