-- Issue #44. Fixed 2025 monthly observation; derived from benchmarks/sql/0018_revenue_materialized_view_read.sql.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '30s';
SET LOCAL work_mem = '4MB';
SET LOCAL DateStyle = 'ISO, YMD';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Observation requires ecommerce_analytics_benchmark.';
    END IF;
END;
$$;

WITH parameters AS NOT MATERIALIZED (
    SELECT CAST(TIMESTAMP '2025-01-01' AS timestamp) AS start_local, CAST(TIMESTAMP '2026-01-01' AS timestamp) AS end_local
),
periods AS (
    SELECT series.period_start
    FROM parameters p
    CROSS JOIN LATERAL generate_series(
        date_trunc('month', p.start_local),
        date_trunc('month', p.end_local - INTERVAL '1 day'),
        CAST('1 month' AS interval)
    ) AS series(period_start)
),
revenue_by_period AS (
    SELECT
        date_trunc('month', stat44_materialized_daily_source.sale_date::timestamp) AS period_start,
        SUM(stat44_materialized_daily_source.revenue) AS revenue,
        SUM(stat44_materialized_daily_source.order_count)::bigint AS order_count
    FROM analytics.mv_daily_revenue stat44_materialized_daily_source
    CROSS JOIN parameters p
    WHERE stat44_materialized_daily_source.sale_date >= p.start_local::date
      AND stat44_materialized_daily_source.sale_date < p.end_local::date
    GROUP BY 1
)
SELECT
    p.period_start::date AS "PeriodStart",
    COALESCE(r.revenue, 0::numeric) AS "Revenue",
    COALESCE(r.order_count, 0::bigint) AS "OrderCount"
FROM periods p
LEFT JOIN revenue_by_period r ON r.period_start = p.period_start
ORDER BY p.period_start;

ROLLBACK;
