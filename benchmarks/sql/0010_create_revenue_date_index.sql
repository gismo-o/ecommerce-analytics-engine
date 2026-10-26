-- Deneysel indeks: yalnizca benchmark veritabaninda olusturulur.
-- Ayni isimli mevcut indeks varsa hata verir; tanimini sessizce kabul etmez.
BEGIN;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Yalnizca benchmark veritabaninda calistirilabilir.';
    END IF;
END;
$$;

CREATE INDEX ix_orders_completed_at_completed
    ON analytics.orders (completed_at)
    INCLUDE (order_id)
    WHERE status = 'completed';

COMMIT;

SELECT
    pg_relation_size('analytics.ix_orders_completed_at_completed'::regclass)
        AS index_bytes,
    pg_size_pretty(
        pg_relation_size('analytics.ix_orders_completed_at_completed'::regclass)
    ) AS index_size,
    pg_get_indexdef('analytics.ix_orders_completed_at_completed'::regclass)
        AS index_definition;
