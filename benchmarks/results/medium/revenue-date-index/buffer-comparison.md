# Gelir Tarih Indeksi - Buffer Karsilastirmasi

Kaynak: her run-01 planinin ilk (ust dugum) Buffers satiri.
Sayaclar erisim sayisidir; benzersiz sayfa sayisi degildir.
Alt dugumlerin sayaclari ust dugume tekrar eklenmez.

| Aralik | Kosul | Ust dugum buffer kaydi |
| --- | --- | --- |
| month | before | Buffers: shared hit=27847 |
| month | after | Buffers: shared hit=26663 |
| year | before | Buffers: shared hit=322788, temp read=1166 written=2282 |
| year | after | Buffers: shared hit=321885, temp read=1165 written=2276 |

Ham planlar bu klasordeki before/after-month/year-run-01.txt dosyalaridir.
shared hit veri sayfasinin shared buffer icinden karsilandigini;
temp read/written gecici dosya I/O sayaclarini gosterir.
Bu tablo sorgulari yeniden calistirmadan uretilmistir.
