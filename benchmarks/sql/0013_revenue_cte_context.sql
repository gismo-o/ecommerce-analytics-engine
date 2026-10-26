-- Sabit kosul: #35'in deney indeksi kurulu ve gecerli olmalidir.
BEGIN READ ONLY;
SET LOCAL work_mem = '4MB';

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Yalnizca benchmark veritabaninda calistirilabilir.';
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM pg_catalog.pg_index i
        JOIN pg_catalog.pg_class c ON c.oid = i.indexrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'analytics'
          AND c.relname = 'ix_orders_completed_at_completed'
          AND i.indrelid = 'analytics.orders'::regclass
          AND i.indisvalid AND i.indisready
    ) THEN
        RAISE EXCEPTION '#35 deney indeksi kurulu ve gecerli olmali.';
    END IF;
END;
$$;

SELECT
    current_database() AS database_name,
    CURRENT_TIMESTAMP AS recorded_at,
    version() AS postgres_version,
    current_setting('work_mem') AS work_mem,
    current_setting('plan_cache_mode') AS plan_cache_mode;

SELECT
    pg_get_indexdef('analytics.ix_orders_completed_at_completed'::regclass)
        AS index_definition,
    pg_relation_size('analytics.ix_orders_completed_at_completed'::regclass)
        AS index_bytes;

SELECT
    (SELECT COUNT(*) FROM analytics.orders) AS order_count,
    (SELECT COUNT(*) FROM analytics.order_items) AS order_item_count;

ROLLBACK;
