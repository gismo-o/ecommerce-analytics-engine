# ADR-0002: SQL Veri Erişim Stratejisi

**Durum:** Kabul edildi  
**Tarih:** 2026-10-23

## Bağlam

Projenin temel amacı, büyük hacimli e-ticaret verileri üzerinde analitik sorgular geliştirmek ve sorgu performansını optimize etmek.

CTE, Window Functions ve PostgreSQL'e özgü özellikleri doğrudan kullanabileceğimiz bir veri erişim yöntemine ihtiyacımız var.

## Karar

Veritabanı erişiminde **Npgsql ve Dapper** kullanılacak.

- **Npgsql:** PostgreSQL bağlantılarını ve komutların çalıştırılmasını sağlayacak.
- **Dapper:** SQL sorgularından dönen verileri C# nesnelerine eşleyecek.
- **SQL:** Analitik sorgular açık ve parametreli olarak yazılacak.

Veritabanı işlemleri Infrastructure katmanında tutulacak.

## Gerekçe

- SQL sorguları üzerinde doğrudan kontrol sağlamak.
- PostgreSQL'in gelişmiş analitik özelliklerinden yararlanmak.
- Sorgu planlarını incelemeyi ve performans optimizasyonunu kolaylaştırmak.
- Gereksiz ORM soyutlamalarından kaçınmak.

## Alternatifler

**Entity Framework Core:** Veri modelleme ve CRUD işlemlerinde kolaylık sağlar. Ham SQL de destekler ancak bu projede sorguların doğrudan yönetilmesi öncelikli.

**Yalnızca Npgsql:** Ek kütüphane gerektirmez ancak sorgu sonuçlarının C# nesnelerine eşlenmesi için daha fazla kod yazılması gerekir.

## Sonuç

Dapper ve Npgsql birlikte kullanılarak SQL odaklı, hafif bir veri erişim yapısı oluşturulacak.

SQL sorgularının doğruluğu ve performansı testlerle değerlendirilecek.
