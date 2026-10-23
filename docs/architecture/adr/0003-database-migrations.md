# ADR-0003: Veritabanı Migration Stratejisi

**Durum:** Kabul edildi  
**Tarih:** 2026-10-23

## Bağlam

Proje geliştikçe PostgreSQL tabloları, indeksler ve diğer veritabanı nesneleri değişecek.

Bu değişikliklerin sürüm kontrollü, takip edilebilir ve farklı ortamlarda tekrarlanabilir olması gerekiyor.

## Karar

Veritabanı migration işlemleri için **DbUp** kullanılacak.

- Migration dosyaları SQL formatında yazılacak.
- Dosyalar `database/migrations/` dizininde tutulacak.
- Migration'lar numaralandırılarak sıralı şekilde çalıştırılacak.
- Uygulanan migration'lar DbUp tarafından takip edilecek.
- Daha önce uygulanmış migration dosyaları değiştirilmeyecek; yeni değişiklikler için yeni dosyalar oluşturulacak.

Örnek dosya yapısı:

```text
database/
└── migrations/
    ├── 001_create_customers.sql
    ├── 002_create_products.sql
    └── 003_create_orders.sql
```

## Gerekçe

- Veritabanı değişikliklerini Git üzerinden takip etmek.
- Ortamlar arasında tutarlı bir şema oluşturmak.
- SQL üzerinde doğrudan kontrol sağlamak.
- Migration geçmişini kayıt altında tutmak.

## Alternatifler

**EF Core Migrations:** Entity Framework Core ile entegre çalışır ancak projede EF Core kullanılmayacak.

**Manuel SQL çalıştırma:** Basit bir yöntemdir fakat değişikliklerin takibi ve tekrar uygulanması daha fazla manuel kontrol gerektirir.

## Sonuç

DbUp ile veritabanı değişiklikleri kontrollü şekilde yönetilecek.

Migration dosyalarının sıralaması, uygulanma durumu ve hata senaryoları entegrasyon testleriyle doğrulanacak.
