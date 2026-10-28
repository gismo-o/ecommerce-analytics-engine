BEGIN READ ONLY;
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Only the benchmark database is allowed.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_class
        WHERE oid = to_regclass('analytics.mv_daily_revenue')
          AND relkind = 'm' AND relispopulated
    ) THEN
        RAISE EXCEPTION 'The daily revenue materialized view must be populated first.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_index
        WHERE indexrelid = to_regclass('analytics.ix_orders_completed_at_completed')
          AND indisvalid AND indisready
    ) THEN
        RAISE EXCEPTION 'The completed-order date index must remain installed.';
    END IF;
END;
$$;
SELECT current_database() AS database_name, CURRENT_TIMESTAMP AS recorded_at, version();
SELECT name, setting, unit FROM pg_settings
WHERE name IN ('work_mem', 'plan_cache_mode', 'shared_buffers',
    'hash_mem_multiplier', 'max_parallel_workers_per_gather') ORDER BY name;
SELECT pg_get_viewdef('analytics.mv_daily_revenue'::regclass, true) AS view_definition;
SELECT COUNT(*) AS stored_days, MIN(sale_date) AS first_day, MAX(sale_date) AS last_day,
    SUM(revenue) AS full_history_revenue, SUM(order_count) AS full_history_orders
FROM analytics.mv_daily_revenue;
SELECT pg_relation_size('analytics.mv_daily_revenue') AS view_bytes,
    pg_indexes_size('analytics.mv_daily_revenue') AS indexes_bytes,
    pg_total_relation_size('analytics.mv_daily_revenue') AS total_bytes;
SELECT pg_get_indexdef(indexrelid) AS index_definition, indisvalid, indisready
FROM pg_index WHERE indrelid IN ('analytics.orders'::regclass, 'analytics.mv_daily_revenue'::regclass)
ORDER BY indexrelid::regclass::text;
ROLLBACK;
