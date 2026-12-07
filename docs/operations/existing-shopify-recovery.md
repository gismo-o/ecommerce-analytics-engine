# Önceden bağlanmış yerel Shopify mağazasına dönme

Ücretsiz başlatıcının PostgreSQL'i `commerce-local-free-postgres-1` ve portu `55433` olur. Eski geliştirme ortamı `ecommerce-analytics-engine-postgres-1` üzerinden `5432` kullanır. Yeni ortamda aynı e-posta ile hesap oluşturmak eski hesaba veya bağlantıya veri taşımaz.

Bu rehber, eski Compose veritabanı ve aynı Windows kullanıcısının `%LOCALAPPDATA%\ASP.NET\DataProtection-Keys` klasörü korunmuşsa mevcut bağlantıya dönmek içindir. Eski Shopify uygulamasını, hesap/mağaza sahipliğini ve varsayılan anahtar halkasını kullanır. Mağaza, token veya anahtar XML dosyaları veritabanları arasında kopyalanmaz; yeni Shopify uygulaması veya mağazası oluşturulmaz.

## Önce tek komutla tanıla

Proje klasöründe `node scripts/run-local.mjs doctor` çalıştır. Bu komut iki standart yerel ortamın Shopify bağlantı sayılarını, özel ayar durumunu ve anahtar dosyalarının varlığını sırları göstermeden kontrol eder. Veritabanını veya dosyaları değiştirmez; duran konteyneri başlatmaz. Çıktıda eski ortam için kayıt bulunduysa aşağıdaki mevcut ortam akışıyla devam et. Yeni ücretsiz ortamı açarak kayıt taşımaya çalışma.

Eski veritabanı duruyorsa bu komut onu boş saymaz. Önce yerel Docker üzerinde eski Compose projesinin PostgreSQL'ini açıp tanılamayı yeniden çalıştır. Farklı Compose proje adı veya özel anahtar konumu kullandıysan aşağıdaki elle kontrol bu düzen için uyarlanmalıdır. Ayrıntılar: [yerel tanılama](local-development.md#shopify-bağlantısı-görünmüyorsa).

## Gerektiğinde kaydı elle kontrol et

Yeni PowerShell penceresinde proje klasöründen çalıştır:

```powershell
$databaseUser = . .\scripts\set-local-dev-connection.ps1
$sql = 'SELECT provider, status, count(*) AS connections, count(protected_credentials) AS saved_credentials FROM commerce.store_connections GROUP BY provider, status;'
docker compose exec -T postgres psql -X -U "$databaseUser" -d ecommerce_analytics -c "$sql"
$oldKeys = Join-Path $env:LOCALAPPDATA 'ASP.NET\DataProtection-Keys'
[pscustomobject]@{ KeyFolderExists = (Test-Path $oldKeys); KeyCount = @(Get-ChildItem $oldKeys -Filter 'key-*.xml' -File -ErrorAction SilentlyContinue).Count }
```

Bu sorgular yalnızca durum ve sayı gösterir. `connected` ve `saved_credentials > 0`, kaydın hâlâ bulunduğunu gösterir; sağlayıcının erişimi hâlâ kabul ettiğini kanıtlamaz. Eski veritabanı veya anahtar halkası yoksa bu akışla devam etme; mevcut yedeği incele.

## Eski API'yi aynı uygulamayla aç

1. Yeni `run-local.mjs start` terminalinde `Ctrl+C` kullan. PostgreSQL volume'larını veya `.store-keys` klasörünü silme. Diğer çalışan servisler korunur.
2. Shopify geliştirici panelinde **daha önce kullandığın aynı uygulamanın** Client ID ve Client Secret bilgilerini hazırla. Değerleri sohbete, Git'e veya komut satırı geçmişine yazma. Aşağıdaki `Read-Host` girişleri yalnızca kendi terminalinde alınır; gizli alan ekranda gösterilmez.
3. Eski veritabanını kontrol ettiğin PowerShell penceresinde:

```powershell
. .\scripts\set-local-dev-connection.ps1 | Out-Null
$env:Shopify__ClientId = Read-Host 'Mevcut Shopify uygulamasının Client ID bilgisi'
$privateSecret = Read-Host 'Aynı uygulamanın Client Secret bilgisi' -AsSecureString
try {
    $env:Shopify__ClientSecret = ([pscredential]::new('shopify', $privateSecret)).GetNetworkCredential().Password
} finally { $privateSecret.Dispose() }
$env:Shopify__CallbackUrl = Read-Host 'Aynı uygulamada kayıtlı callback URL adresi'
$env:Shopify__Enabled = 'true'
$env:Shopify__WebhooksEnabled = 'false'
$env:Shopify__PrivacyEnabled = 'false'
$env:Shopify__PrivacyWorkerEnabled = 'false'
$env:Shopify__MaintenanceEnabled = 'false'
Remove-Item Env:StoreAccounts__KeyRingPath -ErrorAction SilentlyContinue
.\scripts\run-store-beta.ps1
```

Bu yerel kurtarma denemesinde webhook/gizlilik ve bakım işçisi duraklatılır. Bu ayarlar üretim veya halka açık çalışma için kullanılmaz. Önceden bir `Shopify__PrivacyHashKey` kullandıysan aynı anahtarı koru; yenisini üretme. Aktarımda `privacy_key` hatası alınırsa önce eski gizlilik anahtarını geri getir. Doğrulanmamış veriyi yeni anahtarla içeri alma.

`run-store-beta.ps1` gerekli migration'ları eski yerel veritabanına uygular ve mevcut API'yi açar. Migration'lar hesap veya token'ı başka veritabanına taşımaz. Yeni başlatıcıyı tekrar açma; onun ayrı veritabanı ve anahtar halkası bu kurtarma adımının yerine geçmez.

## Web ekranını ve eski hesabı aç

İkinci PowerShell penceresinde proje klasöründen:

```powershell
node .\scripts\run-local-web.mjs
```

`http://localhost:8081` adresinde oturumdan çıkıp **eski veritabanında kullandığın hesapla** giriş yap. Ücretsiz ortamda yeni oluşturduğun hesabın parolası veya mağazaları farklı olabilir. Eski mağazanı seç; kayıtlı Shopify bağlantısını kontrol et. Bu ortamın test posta kutusu `http://localhost:8025` olur.

Eski test siparişi önizlemesini kullanıyorsan API terminalini durdur, aynı terminalde `Shopify__TestPreviewDomain` değişkenini bağlı geliştirme mağazasının tam `myshopify.com` adresine ayarla ve `run-store-beta.ps1` ile tekrar aç. Bu alan adı uygulama sırrı değildir. Diğer terminaldeki web ekranı açık kalabilir.

Şifreli bağlantı bu anahtarlarla okunamazsa API artık `503 shopify_protection` döndürür ve kaydı korur. Bu hata tek başına Shopify'ın izni kaldırdığı anlamına gelmez. Aynı uygulama kimliğini, aynı Windows kullanıcısını ve eski anahtar halkasını doğrula. Gerçek erişim reddi veya yenileme süresinin dolması ayrıca yeniden bağlanma gerektirebilir.

PowerShell'deki `$env:` değerleri yalnızca o oturumda kalır. Terminal kapanınca kalıcı bir gizli bilgi deposundan tekrar yüklenmelidir. Bu kurtarma adımı sırları otomatik olarak dosyaya kaydetmez; tek seferlik yerel dönüş içindir. Sonrasında eski kurulumu kalıcı ve güvenli ayarlarla düzenleyebilirsin.
