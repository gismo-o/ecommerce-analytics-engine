# ADR-0001: Katmanlı Mimari

**Durum:** Kabul edildi  
**Tarih:** 2026-10-23

## Bağlam

Proje; analitik API'ler, iş kuralları ve PostgreSQL sorgularından oluşuyor. Bu bileşenlerin birbirine sıkı bağımlı olması, geliştirme ve test süreçlerini zorlaştırabilir.

## Karar

Backend, dört katmandan oluşacak:

- **API:** HTTP istekleri, parametre doğrulama ve yanıtlar.
- **Application:** Analitik kullanım senaryoları ve servis arayüzleri.
- **Domain:** İş modelleri ve temel iş kuralları.
- **Infrastructure:** PostgreSQL erişimi ve SQL sorguları.

Katmanlar arasındaki bağımlılıklar arayüzler üzerinden yönetilecek. Domain katmanı diğer katmanlardan bağımsız kalacak.

## Gerekçe

- Sorumlulukları birbirinden ayırmak.
- Veritabanı işlemlerini iş mantığından bağımsız tutmak.
- Birim ve entegrasyon testlerini kolaylaştırmak.
- Yeni analitik özellikler eklerken mevcut kod üzerindeki değişiklikleri azaltmak.

## Alternatifler

**Tek projeli yapı:** Başlangıçta daha basit ancak proje büyüdükçe sorumlulukların karışma riski bulunuyor.

**Clean Architecture:** Benzer bağımlılık ilkelerini daha kapsamlı bir yapıyla uygulayabilir. Mevcut proje için gereksiz soyutlamalardan kaçınılacak.

## Sonuç

Katmanlı yapı bakım ve test kolaylığı sağlayacak. Bunun karşılığında proje referanslarının ve bağımlılıkların doğru yönetilmesi gerekecek.
