# Gelir Tarih İndeksi Migration Doğrulaması

Milestone: M10 — SQL Query & Index Optimization
Issue: #37
Migration kaynağı: `Migrations.0003_add_completed_orders_date_index.sql`

## Kapsam

İndeksin geliştirme, test ve benchmark veritabanlarına DbUp üzerinden
uygulanması ve katalog/journal kayıtlarının doğrulanması.

Geliştirme ve test için paylaşılan runner çıktısı, her iki hedefte de
`Before=2, Applied=True, After=0` sonucunu gösterdi.
Bu çalıştırmanın log dizini: `20261026T155610509Z/`.
Benchmark'taki deneysel indeks kaldırılıp migration ile yeniden oluşturuldu;
benchmark adımının başarıyla tamamlandığı kullanıcı tarafından bildirildi.
Kesin zaman ve komut çıktıları ilgili runner log dizininde saklanır.

Başlangıçtaki `2`, bekleyen migration olduğunu; son kontroldeki `0`,
migration durumunun güncel olduğunu belirtir. Son durum kontrolü migration
uygulamaz. Katalog scripti ayrıca aynı kaynağın journal'da tam bir kez
bulunmasını doğrular.

## Çalıştırma

Proje kökünde, bağlantı değişkeni tanımlı PowerShell terminalinde:

```powershell
# Geliştirme ve test hedefleri.
.\scripts\apply-revenue-index-migration.ps1

# Yalnızca ilk geçişte, benchmark'taki deney indeksini migration'a alır.
.\scripts\apply-revenue-index-migration.ps1 -Targets Benchmark

# Yerel Docker PostgreSQL üzerinde üç hedefi salt okunur inceler.
.\scripts\verify-revenue-index-migration.ps1
```

Uygulama scripti, ön kontrol güncelse indeksi kaldırmaz veya yeniden uygulamaz.
Katalog scripti bağlantı değişkeni gerektirmez; Docker Compose içindeki
`postgres` servisini `ecommerce_dev` kullanıcısıyla sorgular.

## Katalog Kontrolleri ve Kanıt

- İndeks `analytics.orders` tablosunda, B-tree türünde ve geçerli/hazır olmalı.
- Tek arama anahtarı `completed_at`, ek sütunu `order_id` olmalı.
- Koşulu yalnızca `status = 'completed'` olmalı.
- Journal'da `0003` kaynağı tam bir kez bulunmalı.

Başarılı katalog çalıştırması, `<UTC-zamanı>-catalog/` altında üç JSON
belgesi ve `summary.json` oluşturur; `latest-verification.md` dosyasını
son başarılı sonuca göre üretir. Bu belgeler oluşmadan katalog kontrolü
başarılı sayılmaz. İndeks boyutlarının veri hacmine göre farklılaşması normaldir.

Katalog adımı yalnızca SELECT çalıştırır. Yeni performans ölçümü veya
işlevsel test paketi başlatılmaz. Önceki başarısız yardımcı-script denemeleri
başarı kanıtı olarak kullanılmaz. Bağlantı metinleri Git'e eklenmez.

Karar ve ölçüm sınırları: `docs/architecture/adr/0005-revenue-date-index.md`.
