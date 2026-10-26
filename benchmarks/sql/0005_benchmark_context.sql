SELECT CURRENT_TIMESTAMP AS recorded_at,
    current_database() AS database_name,
    version() AS postgres_version;
SELECT name,
    setting,
    unit
FROM pg_settings
WHERE name IN (
        'work_mem',
        'hash_mem_multiplier',
        'shared_buffers',
        'max_parallel_workers_per_gather'
    )
ORDER BY name;
SELECT relname AS table_name,
    pg_size_pretty(pg_table_size(relid)) AS table_size,
    pg_size_pretty(pg_indexes_size(relid)) AS indexes_size,
    pg_size_pretty(pg_total_relation_size(relid)) AS total_size
FROM pg_catalog.pg_statio_user_tables
WHERE schemaname = 'analytics'
ORDER BY relname;
SELECT COUNT(DISTINCT o.order_id) AS completed_orders,
    COUNT(*) AS completed_order_items,
    SUM(oi.quantity) AS quantity_sold,
    SUM(oi.quantity * oi.unit_price - oi.discount_amount) AS completed_revenue
FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
WHERE o.status = 'completed';