# E-posta doğrulama ve parola yenileme

Giriş için e-posta adresinin doğrulanması gerekir. Kullanıcı doğrulama e-postasını
tekrar isteyebilir veya unuttuğu parolasını yenileyebilir. Parola yenilenince önceki
oturumlar geçersiz olur. Bu özellik #55 kapsamında eklenmiştir.

E-posta gönderimi SMTP/MailKit yerine **Resend REST API** ve veritabanı tabanlı şifreli outbox kuyruğu ile çalışır. Her mesaj outbox kimliğiyle (`Idempotency-Key`) gönderilir.

## Bilgisayarda çalıştırma

Çalışan API ve Expo terminallerini `Ctrl+C` ile durdur. Proje kökünde yeni bir
PowerShell terminali aç:

```powershell
git fetch origin
git switch feat/account-email-recovery
git pull --ff-only origin feat/account-email-recovery
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

Bu terminali açık tut. API hazır olduğunda `http://localhost:5156` adresini
dinlediğini görürsün. Script hata verirse önce o hatayı gider. Arayüzün açılması,
API'nin de çalıştığı anlamına gelmez.

Script yalnızca yerel `ecommerce_analytics` veritabanını kabul eder. Mailpit'i
başlatır, migration'ları uygular ve API'yi çalıştırır. SMTP ayarlarını bu süreç için
yerel posta kutusuna yönlendirir; çıkarken önceki ayarları geri yükler.

İkinci PowerShell terminalinde, yine proje kökünden:

```powershell
cd mobile/ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
$env:EXPO_PUBLIC_ACCOUNT_WEB_URL = "http://localhost:8081"
npx expo start --web --localhost --port 8081
```

Uygulama: **http://localhost:8081**. Posta kutusu: **http://localhost:8025**.
`EXPO_PUBLIC_` değişkenlerine yalnızca herkese açık adresler yazılır; parola konulmaz.

### Derlemede dosya kilidi: MSB3027 / MSB3021

Çalışan API, kendi DLL dosyalarını Windows'ta kilitler. Aynı çıktı klasörüne yeniden
derleme yapılınca bu hatalar görülebilir. API'nin açık olduğu terminalde `Ctrl+C`
yap; Visual Studio hata ayıklayıcısıyla çalışıyorsa hata ayıklamayı durdur.
Ardından `run-store-beta.ps1` dosyasını tekrar çalıştır.

Script, bu projenin açık Release API sürecini derlemeden önce kontrol eder.
Bulursa PID değerini göstererek durur; süreci kendiliğinden kapatmaz.
Gerekirse açık API süreçlerinin yolunu görmek için:

```powershell
Get-Process -Name "ECommerceAnalytics.Api" -ErrorAction SilentlyContinue |
    Select-Object Id, ProcessName, Path
```

Listede bu projeye ait süreci durdur. Çalışan API'yi kapatmak için `bin` veya `obj`
klasörünü silmek gerekmez.

## “Sunucuya ulaşılamadı” hatası

Bu mesaj API'den yanıt alınamadığını gösterir. API kapalı, adres yanlış veya
tarayıcının erişim izni eksik olabilir. İnternetin kesildiği anlamına gelmeyebilir.

API terminali açıkken üçüncü bir PowerShell terminalinde kontrol et:

```powershell
Invoke-RestMethod "http://localhost:5156/health/live"
Invoke-RestMethod "http://localhost:5156/health/ready"
(Invoke-WebRequest -UseBasicParsing "http://localhost:5156/api/account/csrf").StatusCode
```

İlk iki istekte `status: healthy`, son istekte `200` beklenir.

| Sonuç | Yapılacak işlem |
| --- | --- |
| İlk istek bağlanamıyor | API terminalini kontrol et. Script tamamlanıp API dinlemeye geçmiş olmalı. |
| `live` sağlıklı, `ready` başarısız | Docker Desktop, PostgreSQL ve veritabanı bağlantısını kontrol et. |
| Sağlık kontrolleri geçiyor, hesap adresi 404 | API'yi hesap özelliğini açan `run-store-beta.ps1` ile başlat. |
| Üç kontrol geçiyor, web hâlâ bağlanamıyor | Tarayıcıda `http://localhost:8081` kullan. Expo'yu yukarıdaki ortam değişkenleriyle yeniden başlat. |

Web için varsayılan izinli adresler `http://localhost:8081` ve
`http://127.0.0.1:8081` olur. Ortam değişkeni değişince Expo'yu yeniden başlat;
gerekirse komuta `--clear` ekle.

API sağlıklı olduğu halde eski istemci aynı mesajı gösterebilir. Tarayıcının `fetch`
işlevi önceki sürümde yanlış bağlamda çağrılıyordu. İstek sunucuya ulaşmadan oluşan
hata, bağlantı hatası gibi gösteriliyordu. Bu çağrı düzeltildi. Güncel kodu aldıktan
sonra API terminalini açık bırakıp yalnızca Expo'yu yeniden başlat.

## Telefonda Expo Go ile açma

Web komutundaki `--localhost` yalnızca bilgisayardan erişilebilir. Telefon ve
bilgisayar aynı Wi-Fi ağında olmalı. Önce API gerektirmeyen örnek raporları dene.
Proje kökünden, ayrı bir PowerShell terminalinde:

```powershell
cd mobile/ECommerceAnalytics.Mobile
npm ci
Remove-Item Env:EXPO_PUBLIC_STORE_API_URL -ErrorAction SilentlyContinue
Remove-Item Env:EXPO_PUBLIC_RETAIL_API_URL -ErrorAction SilentlyContinue
npm run start:phone
```

Bu komut Expo Go için LAN bağlantısı açar ve Metro önbelleğini temizler. Yeni QR
kodunu kullan. `.env` veya `.env.local` içinde eski API adresi varsa örnek rapor
denemesi için kaldır.

- QR adresi `localhost` veya `127.0.0.1` ise telefon bilgisayara ulaşamaz.
- Windows güvenlik duvarında Node.js'e kendi özel ağın için izin ver. Güvenlik duvarını kapatma.
- “Project is incompatible” hatasında Expo Go ile projenin SDK sürümü eşleşmelidir. Proje SDK 58 kullanır; [uygun Expo Go sürümünü](https://expo.dev/go) kontrol et.
- iPhone'da Expo hesap hatası varsa bilgisayarda `npx expo login` çalıştır. Telefonda aynı Expo hesabıyla oturum aç.
- LAN bağlantısı kurulamıyorsa `npx expo start --go --tunnel` denenebilir. Bu seçenek geliştirme sunucusunu geçici, herkese açık bir adres üzerinden sunar.

**Expo bağlantısı ve API bağlantısı ayrıdır.** Telefonda `localhost`, telefonun
kendisidir. Expo tüneli .NET API'yi kendiliğinden dışarı açmaz.

Telefonda **Mağazam** için cihazın erişebildiği, geçerli sertifikalı bir HTTPS API
adresi gerekir. Adres `EXPO_PUBLIC_STORE_API_URL` ile verilir. Yerel script API'yi
yalnızca bilgisayarda açar. Parolaların LAN üzerinden düz HTTP ile gönderilmesine
izin verilmez. Örnek raporların telefonda açılması, yerel hesap API'sine de
ulaşılabildiğini göstermez.

## Hesap akışını deneme

1. Web uygulamasında **Mağazam → Hesap oluştur** bölümünü aç. `owner@example.test` gibi bir deneme adresi kullan.
2. Yerel posta kutusundaki doğrulama bağlantısını aç. **E-postamı doğrula** düğmesine bas.
3. Uygulamaya dön ve giriş yap. Ardından mağaza ve CSV yükleme akışını kullan.
4. **Parolamı unuttum** ile bağlantı iste. Posta kutusundaki bağlantıyı aç, yeni parolayı iki kez yaz ve onayla.
5. Eski parola ve oturumun reddedildiğini kontrol et. Aynı bağlantı ikinci kez kullanılamaz.

Bağlantıyı açmak tek başına işlem yapmaz; kullanıcı onayı gerekir. İstenirse tam
bağlantı **E-postadaki bağlantıyı bu uygulamada aç** alanına yapıştırılabilir.
Doğrulama ve parola yenileme sonrasında otomatik giriş yapılmaz.

E-posta bağlantıları web ekranını açar. Yüklü telefon uygulamasını doğrudan açmak
için gerçek alan adı ve imzalı uygulama ile ayrıca kurulum gerekir.

Mailpit doğrulama, parola yenileme ve parola değişikliği bildirimlerini tutar.
Gerçek müşteri bilgilerini bu kutuya koyma. Posta kutusunu kapatmak için:

```powershell
docker compose -f compose.email.yaml down
```

## Mevcut hesaplar

Migration 0007 yalnızca e-posta kuyruğunu ekler. Eski hesapları otomatik doğrulamaz;
mağaza verilerini ve parola özetlerini değiştirmez. Bu hesaplarda
**Doğrulama e-postasını tekrar iste** ile adres doğrulanmalıdır.

Parola yenilemeden sonra eski tarayıcı çerezi korumalı isteklerde reddedilir.
Giriş ekranına dönüldüğünde temizlenir; elle çerez silmek gerekmez.

## API davranışı ve sınırlar

| İstek | Sonuç |
| --- | --- |
| POST `/api/account/register` | Hesabı ve e-postayı aynı işlemde kaydeder. Yinelenen kayıt dahil genel `202` döner. |
| POST `/api/account/resend-confirmation` | Uygun, doğrulanmamış hesap için bağlantı hazırlar. Genel `202` döner. |
| POST `/api/account/forgot-password` | Uygun, doğrulanmış hesap için bağlantı hazırlar. Genel `202` döner. |
| POST `/api/account/confirm-email` | `userId` ve `code` alır. Başarıda `200`, geçersiz bağlantıda genel `400` döner. |
| POST `/api/account/reset-password` | `userId`, `code` ve `newPassword` alır. Başarıda `200`, geçersiz istekte genel `400` döner. |

Parola 12–128 karakter, JSON gövdesi en fazla 16 KiB olabilir. E-posta isteme uçları
IP başına dakikada dört istek kabul eder. Alıcı başına, her bağlantı türü için
dakikada bir ve günde on sınırı veritabanında tutulur. Tarayıcıda CSRF kontrolü sürer.
Genel yanıtlar hesap varlığını açıklamaz. En az 200 ms yanıt süresi uygulanır;
bu, her ağ koşulunda aynı süre garantisi değildir.

## Mimari ve güvenlik

**Application** hesap kurallarını yürütür. **Infrastructure** Identity, şifreli outbox kuyruğu ve
Resend HTTP API istemcisini uygular. **API** HTTP uçlarını ve arka plan göndericisini çalıştırır.
**Mobile** hesap ekranlarını ve güvenilir bağlantı ayrıştırmasını içerir.

Identity doğrulama bağlantısını 24 saat, parola yenileme bağlantısını 30 dakika
geçerli üretir. Bağlantılar amaca, kullanıcıya ve güvenlik damgasına bağlıdır.
Kullanıcı satırındaki kilit, eşzamanlı tüketimde yalnızca bir işlemin başarılı
olmasını sağlar. Parola yenileme eski oturumları iptal eder ve bildirim hazırlar.

Hesap değişikliği ve e-postanın kuyruğa yazılması aynı veritabanı işlemindedir.
Kuyruğa yazma başarısız olursa değişiklik geri alınır. SMTP gönderimi daha sonra yapılır.

Alıcı, gövde ve bağlantı Data Protection ile şifrelenir. Göndericiler
`FOR UPDATE SKIP LOCKED` ve iki dakikalık sahiplenme süresi kullanır. Geçici hatalarda (408, 429, 5xx, zaman aşımı) en fazla sekiz
deneme yapılır; bekleme artarak beş dakikaya ulaşır. Kalıcı API hatalarında (400, 401, 403, 422) kayıt doğrudan `dead` olarak kapatılır. HTTP isteği en fazla 30 saniyedir.

Gönderilen, süresi dolan veya son denemesi başarısız olan kaydın içeriği silinir.
Tamamlanan kayıtların işlem bilgileri yedi gün sonra kaldırılır. Sunucu gönderimden
hemen sonra kapanırsa aynı outbox kimliği `Idempotency-Key` başlığıyla tekrar gönderildiği için sağlayıcı çift gönderimi engeller.

Loglarda alıcı, parola, gövde veya kod bulunmaz. Mesaj kimliği, deneme sayısı ve
hata türü tutulur. `Commerce.AccountMail` metriği alıcı etiketi kullanmaz.
Bağlantı adresi yapılandırmadan gelir; istek başlığından alınmaz. Kod URL'nin `#`
sonrasındadır ve okununca adres çubuğundan kaldırılır. Bağlantı API adresini seçemez;
kodlar ve parolalar kalıcı olarak saklanmaz.

## Canlı ortam ayarları

Migration 0007'yi migration hesabıyla çalıştır. Ardından
`database/setup/0004_store_runtime_permissions.sql` ile yeni tablo izinlerini güncelle.
Canlı ortam başlangıcında bu izinler kontrol edilir.

| Ayar | Açıklama |
| --- | --- |
| `AccountMail__Provider` | API sağlayıcı adı; varsayılan `Resend` |
| `AccountMail__ApiBaseUrl` | Sağlayıcı HTTPS kökü; varsayılan `https://api.resend.com` |
| `AccountMail__ApiKey` | Resend API anahtarı; yalnızca gizli ayarlarda tutulur |
| `AccountMail__From` | Sağlayıcıda doğrulanmış gönderen adresi (`Commerce Analytics <noreply@alanadin.com>`) |
| `AccountMail__LinkBaseUrl` | Tam HTTPS web kökeni; örneğin `https://app.example.com` |
| `AccountMail__WorkerEnabled` | Canlı ortamda `true` olmalı |
| `EXPO_PUBLIC_ACCOUNT_WEB_URL` | Mobil paketin güvenilir web kökeni |
| `EXPO_PUBLIC_STORE_API_URL` | Mobil paketin HTTPS API kökeni |

HTTPS, davet kodu, izinli web kökenleri ve sınırlı veritabanı hesabı gereklilikleri
sürer. Anahtar deposunu kalıcı ve şifreli tut. Birden fazla sunucuda aynı koruma
anahtarlarını kullan. Anahtarları ve sertifikayı veritabanıyla birlikte yedekle.

Sertifika doğrulaması kapatılmaz. Canlı ortamda `ApiBaseUrl` ve `LinkBaseUrl` için `https://` zorunludur.
Gönderen alan adı için SPF, DKIM ve DMARC kayıtları canlıya geçmeden önce doğrulanmalıdır.
Web sunucusunda hesap sayfaları için `Referrer-Policy: no-referrer` ve
`Cache-Control: no-store` kullan. E-postalardaki güvenlik bağlantıları için tıklama
takibini kapat. Başarısız gönderimleri ve uzun bekleyen kuyruğu izle.

## Doğrulama kapsamı

Testler doğrulamayı, süre aşımını, tekrar kullanımı, eşzamanlı istekleri, oturum
iptalini, CSRF'yi, işlem geri almayı ve kuyruk tekrarlarını kapsar. Mobil testler
güvenilir adresi ve kodların kalıcı saklanmamasını kontrol eder. Yerel SMTP denemesinde
üç e-posta Mailpit'te yakalanmıştır. Gerçek cihazda görsel/dokunma testi ve canlı
e-posta sağlayıcısı doğrulaması yapılmamıştır.

Chromium testi gerçek tarayıcının `fetch` işleviyle anonim `401` yanıtını, CORS ön
isteğini ve çerezli girişi doğrular. Bu test küçük bir HTTP test sunucusu kullanır;
Identity davranışı .NET entegrasyon testlerinde ayrıca kontrol edilir. Tarayıcı
testi GitHub CI'da `npm run test:browser` ile otomatik çalışır.

## Kaynaklar

- [ASP.NET Core hesap doğrulama ve parola yenileme](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/accconfirm?view=aspnetcore-10.0)
- [OWASP parola yenileme rehberi](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html)
- [Expo bağlantı seçenekleri](https://docs.expo.dev/more/expo-cli/)
- [Expo Go sürüm uyumsuzluğu](https://docs.expo.dev/troubleshooting/expo-go-version-mismatch/)
- [MailKit](https://github.com/jstedfast/MailKit) ve [Mailpit](https://mailpit.axllent.org/docs/)
