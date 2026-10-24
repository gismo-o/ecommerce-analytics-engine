# Yerel Ortam Smoke Testi Doğrulaması

Tarih: 2026-10-24
Ortam: Windows, PowerShell, .NET 10, PostgreSQL (Docker Compose)

## Sonuçlar

| Senaryo                                | Beklenen sonuç                                                                   | Gözlenen sonuç  |
| -------------------------------------- | -------------------------------------------------------------------------------- | --------------- |
| Çalışan ortam                          | Migration'lar güncel, API açılır, PostgreSQL bağlantısı doğrulanır; çıkış kodu 0 | Başarılı, kod 0 |
| Bağlantı değişkeni eksik               | Anlaşılır hata mesajı; çıkış kodu 1                                              | Başarılı, kod 1 |
| Bekleyen migration var                 | Migration listelenir, uygulanmaz; smoke testi 1 döndürür                         | Başarılı, kod 1 |
| Bekleyen migration'ın journal kontrolü | Geçici migration için kayıt sayısı 0                                             | Kayıt sayısı 0  |
| Geçici dosya kaldırıldıktan sonra      | Ortam kontrolü yeniden başarılı; çıkış kodu 0                                    | Başarılı, kod 0 |

## Kapsam

Bu kontroller yerel ortamın temel çalışabilirliğini doğrular.
İş kuralları, yük ve performans testlerini kapsamaz.

## Temizlik

Geçici migration dosyası kaldırıldı ve smoke testi yeniden çalıştırıldı.

## Tekrar Çalıştırma

Ön koşullar ve komutlar için README'deki
“Yerel Ortam Smoke Testi” bölümüne bakın.
