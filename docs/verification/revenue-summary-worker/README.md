# Gelir Özeti Worker Doğrulaması

M11 / Issue #42.
Kaynak başlangıcı: c36c0931aa55e66ad4234fa6ef6399ae53334982.
Branch: feat/revenue-summary-worker.

## Gerçek Yerel Gözlem

Kullanıcı, API ve worker derlemesinin --no-incremental ile başarılı olduğunu bildirdi.
Ardından gerçek geliştirme veritabanına bağlı worker etkinleştirilip iki summary
isteği karşılaştırıldı. Paylaşılan terminal sonucu manual-observation.json içinde
aynen kaydedildi; yeni otomatik ölçüm veya ham API yanıtı gibi sunulmadı.

| Alan | Gözlenen |
| --- | --- |
| Önceki sürüm | 2 |
| Sonraki sürüm | 3 |
| VersionAdvanced | true |
| IsStale | false |
| Toplam gelir | 650 TRY |
| Tamamlanmış sipariş | 5 |

Bu gözlem otomatik başarılı yenilemeyi ve değişmeyen analitik toplamları gösterir;
timeout/hata/kapanış davranışlarını tek başına doğrulamaz.

## Hedefli Kontroller

İşletim rehberi: docs/operations/revenue-summary-refresh.md.

API çalışıyorsa Ctrl+C ile durdurun. Geçerli bağlantı değişkeninin tanımlı olduğu
terminalde proje kökünden:

```powershell
.\scripts\test-revenue-summary-worker.ps1
```

| Grup | Vaka | Amaç |
| --- | ---: | --- |
| Worker devre dışı / Testing ortamı | 2 | Refresh ve timer başlamaz |
| Başlangıç / tamamlanma sonrası aralık / yeni scope | 1 | İlk çağrı startup'ı bekletmez; sonraki deneme yalnızca timer sonrası başlar |
| Skip / timeout / hata / toparlanma | 1 | Her sonuçtan sonra beklenir ve sonraki deneme yapılabilir |
| Aktif çağrıda host iptali | 1 | Token iletilir, scope temizlenir, worker durur |
| Geçersiz süreler | 5 | Sıfır süreler ve timer sınırını aşan interval/timeout reddedilir |
| Varsayılan politika | 1 | false, 5 dakika, 15 dakika, 2 dakika |
| Gerçek Testing API host'u | 1 | Ayar true olsa da worker çağrı yapmaz |
| Mevcut summary aylık HTTP vakası | 1 | Metadata ve referans sonuçları korunur |
| Toplam | 13 | Dar kapsamlı kapanış kontrolü |

Worker kontrolleri sahte refresher ve elle tetiklenen TimeProvider timer'ları
kullanır. Gerçek beş dakikalık bekleme veya uzun Sleep yoktur; yalnızca takılmış
testi sonlandırmak için beş saniyelik gözlem sınırları bulunur. Testler worker'ın
orkestrasyonunu doğrular; gerçek SQL atomikliği ve DB advisory lock davranışı
#40 kayıtlarıyla birlikte değerlendirilir.

Yalnızca mevcut summary HTTP regresyon vakası gerçek PostgreSQL kullanır.
Çalıştırıcı hedefi ecommerce_analytics_tests olarak seçer, worker ayarını geçici
olarak kapatır ve önceki bağlantı/ayar değerlerini finally ile geri yükler.
Regresyon testi özeti yenilediği için test DB snapshot sürümü ilerleyebilir;
kaynak referans satışlarını değiştirmez.

Sonuçlar zaman damgalı *-tests/ dizininde console.txt, yerel results.trx ve
summary.json olarak kaydedilir. Kod/test SHA256 değerleri summary içine eklenir.
Hedefli kontrol seti başarıyla tamamlandı; kayıt bilgileri aşağıdadır.

## Derleme Notu

ZIP'ten gelen kaynakların eski zaman damgaları nedeniyle eski çıktılar
kullanılıyorsa API kapalıyken:

```powershell
dotnet build src/ECommerceAnalytics.Api/ECommerceAnalytics.Api.csproj -c Release --no-incremental
```

Bu seçenek bağımlılıkları yeniden derler. Geçmiş CS1061 hataları bu yeniden
derlemenin ardından kaybolmuştur; daha geniş bir kaynak değişikliği yapılmamıştır.

## Kapsam Sınırları

Bu görev yeni yük testi/benchmark kampanyası, dağıtık kuyruk, erişim denetimi
veya SaaS dönüşümü içermez. Gerçek gözlem tek yerel örneğe aittir; worker
zamanlama ve hata davranışı yukarıdaki hedefli kontrollerden sonra tamamlanmış sayılır.

## Sonuç Kaydı

Kayıt dizini: `docs/verification/revenue-summary-worker/20261028T181951409Z-tests`.
Kaydedilen UTC zamanı: `2026-10-28T18:20:23.2492224Z`.
Hedef: `ecommerce_analytics_tests`.

| Kontrol | Toplam | Başarılı | Başarısız |
| --- | ---: | ---: | ---: |
| Worker/ayar senaryoları | 12 | 12 | 0 |
| Mevcut summary HTTP regresyonu | 1 | 1 | 0 |
| Toplam | 13 | 13 | 0 |

Çıkış kodu 0; AllChecksPassed=true. Console ve summary bu dizindedir; TRX yerel
çalıştırmada üretilir. Test ve worker/validator/options/Program kaynaklarının
SHA256 değerleri commit hazırlığında test kaydıyla karşılaştırıldı.

Gerçek geliştirme DB gözlemi ayrı manual-observation.json dosyasındadır:
sürüm 2 → 3, IsStale=false, 650 TRY ve 5 sipariş.
Bu kayıtlar yeni bir performans veya çok instance yük testi iddiası değildir.
