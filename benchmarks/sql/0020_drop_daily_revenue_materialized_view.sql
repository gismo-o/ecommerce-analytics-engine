-- Issue #38: optional rollback of the benchmark summary only.
-- Run deliberately when the experiment is no longer needed.
BEGIN;
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Only the benchmark database is allowed.';
    END IF;
END;
$$;

DROP MATERIALIZED VIEW analytics.mv_daily_revenue;
COMMIT;

SELECT to_regclass('analytics.mv_daily_revenue') AS remaining_view;
