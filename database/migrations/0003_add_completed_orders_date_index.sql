-- Tamamlanmış siparişlerin tarih aralığı sorguları için indeks.
-- Transaction yönetimi DbUp tarafından yapılır.
CREATE INDEX ix_orders_completed_at_completed ON analytics.orders (completed_at) INCLUDE (order_id)
WHERE status = 'completed';