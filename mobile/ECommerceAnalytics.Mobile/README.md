# Commerce Analytics Mobile

Gerçek UCI Online Retail verisinden hesaplanan raporları gösteren React Native / Expo uygulaması.
Issue #51 tarihsel demo; issue #53 özel mağaza/CSV betası. Mevcut .NET API'ye bağlanabilir.

**Kendi mağazanı denemek için:** [hesap, mağaza ve CSV aktarımı yönergesi](../../docs/operations/store-onboarding.md).
Uygulamadaki **Mağazam** düğmesi bu akışı açar. HTTPS telefon hesabı, web çerez oturumu,
önizleme/onay ve mağaza bazında para birimi desteklenir. Otomatik pazaryeri entegrasyonu yoktur.

## İlk Çalıştırma

Node.js 24 LTS ve telefonda güncel Expo Go (SDK 58) kullan.

```powershell
cd mobile/ECommerceAnalytics.Mobile
npm ci
npm run start:phone
```

Bilgisayar ve telefon aynı Wi-Fi ağında olsun. Android'de Expo Go ile, iPhone'da
kamera ile terminaldeki QR kodunu aç. İlk indirme tamamlanınca dahil edilen tarihsel
raporlar API/veritabanı kurmadan görüntülenir. Expo Go geliştirici istemcisidir;
bu adım APK veya mağaza yayını oluşturmaz.
Geliştirme sırasında Expo Go, uygulama kodunu bilgisayardaki Metro sunucusundan
alır. Dahil edilen rapor modu ayrıca bir backend API'ye istek göndermez.
`start:phone` Expo Go için LAN bağlantısını seçer. Web komutundaki `--localhost`
telefon için kullanılmaz. [Bağlantı sorunu ve SDK kontrolü](../../docs/operations/account-email.md#telefonda-expo-go-ile-açma)
adımlarını gerektiğinde uygula.

Tarayıcı önizlemesi için `npm run web`. Arayüzün dört bölümü:

- Genel bakış: brüt/net ürün satışları, iptal/kredi notları, günlük grafik, faturalar ve ülkeler.
- Ürünler: net satışta ilk 100 ürün içinde arama/sıralama ve ayrıntı.
- Müşteriler: dönem bazlı RFM ham metrikleri, kurallı gruplar ve ilk altı aylık cohort haritası.
- Veri: gerçek kaynak, kalite sayıları, hesaplama kuralları ve API bağlantısı.

Dönem seçicisi yalnızca kaynakta bulunan 13 ayı ve tüm dönemi sunar. Aralık 2011
1–9 Aralık ile sınırlıdır. Kaynak 2010–2011'e aittir; güncel mağaza satışları değildir.

## Kendi .NET Backend'ine Bağlanma

Önce proje kökünde mevcut yerel PostgreSQL'i başlat, API/Dashboard build süreçlerini
durdur ve aynı PowerShell terminalinde çalıştır:

```powershell
docker compose up -d --wait postgres
.\scripts\set-local-dev-connection.ps1
.\scripts\import-online-retail.ps1
dotnet run --project src/ECommerceAnalytics.Api --no-launch-profile --urls http://0.0.0.0:5156
```

Aktarım migration 0005 ile ayrı `retail` şemasını kullanır. Mevcut TRY tablolarını
silmez/doldurmaz. Orijinal 22.6 MB Excel dosyası yalnızca ilk sefer indirilir ve
SHA-256 doğrulanır. Aynı dosya tekrar çalıştırıldığında satırlar çoğalmaz.

Mobilde Veri > Bağlantı alanına bilgisayarın yerel IP adresini yaz:
`http://192.168.1.10:5156`. Bu adresi kendi bilgisayarının IP'siyle değiştir.
Telefonda `localhost` telefonun kendisidir. Android emülatöründe `http://10.0.2.2:5156`
kullanılabilir. Yerel ağ bağlantısı işletim sisteminin güvenlik duvarı iznine bağlıdır.
API internet üzerinde kullanılacaksa HTTPS adresi gerekir.

API başarısız olursa ekranda hata gösterilir. Uygulama sessizce yerel veriye geçmez.
Veri ekranından dahil edilen raporlara açıkça dönülebilir. Bağlantı adresi ilk sürümde
yalnızca uygulama oturumu boyunca tutulur; bu tarihsel UCI bağlantısında şifre veya API anahtarı istenmez.
Mağazam akışı ayrı kimlik doğrulama ve HTTPS kuralları kullanır.
Tarayıcı önizlemesi için yalnızca `http://localhost:8081` ve `http://127.0.0.1:8081`
origin'lerine perakende GET yanıtlarını okuma izni verilir.

## Veri Anlamı

- Para birimi GBP; TRY'ye kur dönüşümü yapılmaz.
- Satırlar, fatura kalemleridir. Bir fatura birden fazla satır içerebilir.
- Satış faturaları tamamlanmış teslimat kanıtı olarak yorumlanmaz.
- Net ürün satışı = uygun pozitif ürün satışları − uygun negatif C-prefiksli kredi notları.
- Maliyet/kâr, stok ve gerçek iade teslimi bu kaynaktan bilinmez.
- Tutarlar satır başına kuruşa (GBP pence) yuvarlanır. Birim fiyat dört ondalıkta tutulur.
- Birebir tekrarlar, ücretler/kargo, hediye çeki ve gelir dışı hareketler metriklerden ayrılır.
- Müşteri kodu olmayan satışlar gelire girer; RFM ve cohort'a girmez.
- Kaynak saat dilimini belirtmez; tarihleri İstanbul'a/UTC'ye dönüştürmeyiz.
- Cohort'ta boş hücre henüz gözlemlenmeyen ay, %0 gözlemlenen ayda geri dönüş olmamasıdır.
- Müşteri grupları tahmin modeli değildir. Gün farkları seçilen dönemin hariç bitişine göredir.

## Kontroller

```powershell
npm run typecheck
npm test
npm run export:web
```

PostgreSQL 18.6'ya gerçek dosya aktarımı, tekrar aktarım, bağımsız 14 dönem
mutabakatı ve API yanıtları kontrol edildi. Web export ve beş mobil veri testi
çalıştırıldı. Bu çalışma ortamının tarayıcısı yerel önizleme portuna erişemedi;
Android/iOS cihazda görsel, dokunma ve güvenli alan incelemesi ayrıca gereklidir.
İmzalı APK/IPA, mağaza yayını veya canlı hosting bu commit tarafından yapılmaz.

## Kaynak ve Lisans

Chen, D. (2015). Online Retail [Dataset]. UCI Machine Learning Repository.
DOI: https://doi.org/10.24432/C5BW33
Kaynak: https://archive.ics.uci.edu/dataset/352/online+retail
Lisans: CC BY 4.0, https://creativecommons.org/licenses/by/4.0/

Dahil edilen `src/data/snapshots.json`, bu kaynaktan türetilmiş ve yukarıdaki kurallarla
işlenmiş toplu raporlardır. Kaynak Excel Git'e eklenmez. Yeniden üretmek için
`scripts/import-online-retail.ps1 -UpdateBundledSnapshot` kullanılır.

## E-posta doğrulama ve parola yenileme

Giriş için e-posta doğrulaması gerekir. Unutulan parola e-posta bağlantısıyla yenilenebilir.
[Yerel posta kutusu, bağlantı sorunları ve telefon kurulumu](../../docs/operations/account-email.md)
aynı belgede anlatılır. Geliştirici bağlantı ayarları yayın paketinde gösterilmez.

## Kendi CSV dosyanla deneme

Dosyanı seç; tanınan sütunlar, tarih ve sayı biçimiyle önizleme otomatik hazırlanır.
Yalnızca belirsiz veya eksik alanlar için seçim istenir. Ayrıntılı eşleme formu kapalı
başlar. Onaydan sonra dosya düzeni mağazana özel hatırlanır; tekrar seçmen gerekmez.
Kurulum ve üç eşdeğer deneme dosyası için [aktarım rehberini](../../docs/operations/flexible-csv-import.md) kullan.
