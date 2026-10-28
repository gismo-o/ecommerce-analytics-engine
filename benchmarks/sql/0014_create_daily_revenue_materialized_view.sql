-- Issue #38: create the benchmark daily summary without populating it.
BEGIN;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Only the benchmark database is allowed.';
    END IF;
END;
$$;

CREATE MATERIALIZED VIEW analytics.mv_daily_revenue AS
WITH order_totals AS (
    SELECT
        o.order_id,
        (o.completed_at AT TIME ZONE 'Europe/Istanbul')::date AS sale_date,
        SUM(oi.quantity * oi.unit_price - oi.discount_amount) AS revenue
    FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
    WHERE o.status = 'completed'
    GROUP BY o.order_id, o.completed_at
)
SELECT
    sale_date,
    SUM(revenue) AS revenue,
    COUNT(*) AS order_count
FROM order_totals
GROUP BY sale_date
WITH NO DATA;

CREATE UNIQUE INDEX ux_mv_daily_revenue_sale_date
    ON analytics.mv_daily_revenue (sale_date);

COMMIT;

-- Inspect metadata only; the view becomes queryable after its first refresh.
SELECT
    current_database() AS database_name,
    CURRENT_TIMESTAMP AS recorded_at,
    namespace.nspname AS schema_name,
    relation.relname AS view_name,
    relation.relispopulated AS is_populated,
    pg_relation_size(relation.oid) AS view_bytes,
    pg_total_relation_size(relation.oid) AS total_bytes
FROM pg_class relation
JOIN pg_namespace namespace ON namespace.oid = relation.relnamespace
WHERE relation.oid = 'analytics.mv_daily_revenue'::regclass;

SELECT
    index_relation.relname AS index_name,
    catalog.indisunique AS is_unique,
    catalog.indisvalid AS is_valid,
    pg_get_indexdef(catalog.indexrelid) AS index_definition
FROM pg_index catalog
JOIN pg_class index_relation ON index_relation.oid = catalog.indexrelid
WHERE catalog.indrelid = 'analytics.mv_daily_revenue'::regclass;
