SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
BEGIN READ ONLY;
SET LOCAL statement_timeout = '30s';

DO $$
DECLARE
    stored_orders numeric;
    stored_revenue numeric;
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'Summary verification requires ecommerce_analytics_tests.';
    END IF;
    IF NOT (SELECT relispopulated FROM pg_class WHERE oid = 'analytics.mv_daily_revenue'::regclass)
       OR NOT EXISTS (
           SELECT 1 FROM analytics.revenue_summary_state
           WHERE state_id = 1 AND snapshot_version > 0
             AND refresh_started_at IS NOT NULL AND refreshed_at IS NOT NULL
       ) THEN
        RAISE EXCEPTION 'Expected a populated revenue snapshot and initialized metadata.';
    END IF;
    SELECT SUM(order_count), SUM(revenue) INTO stored_orders, stored_revenue
    FROM analytics.mv_daily_revenue;
    IF stored_orders IS DISTINCT FROM 5::numeric OR stored_revenue IS DISTINCT FROM 650.00::numeric THEN
        RAISE EXCEPTION 'Stored summary totals differ from the test reference fixture.';
    END IF;
END;
$$;

SELECT jsonb_build_object(
    'database', current_database(),
    'snapshotVersion', (SELECT snapshot_version FROM analytics.revenue_summary_state WHERE state_id = 1),
    'orderCount', (SELECT SUM(order_count) FROM analytics.mv_daily_revenue),
    'revenue', (SELECT SUM(revenue) FROM analytics.mv_daily_revenue)
);
ROLLBACK;
