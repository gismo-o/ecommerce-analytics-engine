-- Benchmark verisi yüklendikten sonra istatistikleri günceller.
-- Ölçüm tekrarlarının arasında çalıştırılması gerekmez.
ANALYZE analytics.customers;
ANALYZE analytics.categories;
ANALYZE analytics.products;
ANALYZE analytics.orders;
ANALYZE analytics.order_items;