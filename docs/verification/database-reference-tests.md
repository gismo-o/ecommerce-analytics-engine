# Veritabanı ve Referans Veri Testleri

## Çalıştırma

Ön koşullar:

- PostgreSQL çalışıyor olmalı.
- Migration'lar uygulanmış olmalı.
- Referans veri kümesi yüklenmiş olmalı.
- Komut proje kökünde PowerShell üzerinden çalıştırılmalı.

```powershell
.\scripts\test-database.ps1
$LASTEXITCODE
```

Script migration veya seed çalıştırmaz.

Çıkış kodları:

- 0: Bütün SQL test dosyaları başarılı.
- 1: Dosya okuma, Docker veya SQL testi hatası.

## Doğrulanan Sonuçlar

| Test dosyası                      | Kontrol grubu sayısı | Sonuç               |
| --------------------------------- | -------------------: | ------------------- |
| 0002_core_tables_checks.sql       |                   18 | Başarılı            |
| 0003_reference_dataset_checks.sql |                   12 | Başarılı            |
| Toplam                            |                   30 | Script çıkış kodu 0 |

### Tablo Kısıtları

Geçerli kayıt oluşturma; yinelenen müşteri kodu ve kalem numarası;
boş müşteri kodu; negatif fiyat ve indirim; geçersiz adet ve kalem
numarası; aşırı indirim; geçersiz ürün bağlantısı; ürün silme kısıtı;
sipariş durumu, para birimi ve tamamlanma zamanı kuralları kontrol edildi.

Güncel ürün fiyatının geçmiş satış gelirini değiştirmediği doğrulandı.

### Referans Veri ve Analitik Sonuçlar

- Referans kayıt sayıları.
- Tamamlanmış sipariş toplamları: 5 sipariş, 14 adet, 650 TRY.
- Pending ve cancelled siparişlerin gelir dışında tutulması.
- Günlük ve aylık gelir, adet ve sipariş sayıları.
- Europe/Istanbul saat diliminde ay sınırı.
- Ürün gelirleri, adetleri ve DENSE_RANK sonuçları.
- Kategori performansı.
- Pasif ürünün geçmiş satışları.
- RFM ham metrikleri.
- Cohort boyutları, aktif müşteriler ve retention.
- Sıfır satışlı günler, kümülatif gelir ve hareketli ortalama.

## Negatif Test

SQL dosyası değiştirilmeden, bellekte beklenen toplam gelir
650 yerine 651 olarak değiştirildi.

- SQL kontrolü beklenen hatayı üretti.
- psql çıkış kodu 3 oldu.
- Orijinal içerik yeniden çalıştırıldığında bütün kontroller geçti
  ve psql çıkış kodu 0 oldu.

Bu kontrol SQL testinin hata yakaladığını doğrular.
PowerShell çalıştırıcısı üzerinden yapılan negatif testte SQL hatası
yakalandı ve script 1 döndürdü. Orijinal dosya geri yüklendikten sonra
30 kontrol yeniden geçti ve script 0 döndürdü.

## Veri Temizliği ve Sınırlamalar

Testler transaction içinde çalışır ve ROLLBACK ile tamamlanır.
SQL hatasında bağlantı kapanınca açık transaction geri alınır.

Test kayıtları kalıcı değildir; identity sayaçlarında boşluk oluşabilir.

Bu kontroller seçili kuralları ve referans veri sonuçlarını kapsar.
API, performans ve bütün olası sınır durumlarını kapsamaz.
