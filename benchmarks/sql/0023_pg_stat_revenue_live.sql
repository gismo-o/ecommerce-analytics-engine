-- Issue #44. Fixed 2025 monthly observation; derived from benchmarks/sql/0017_revenue_live_read.sql.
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
    SELECT
        CAST(TIMESTAMP '2025-01-01' AS timestamp) AS start_local,
        CAST(TIMESTAMP '2026-01-01' AS timestamp) AS end_local
),
periods AS (
    SELECT series.period_start
    FROM parameters p
    CROSS JOIN LATERAL generate_series(
        date_trunc('month', p.start_local),
        date_trunc(
            'month',
            p.end_local - INTERVAL '1 day'
        ),
        CAST('1 month' AS interval)
    ) AS series(period_start)
),
order_totals AS (
    SELECT
        stat44_live_order_source.order_id,
        stat44_live_order_source.completed_at,
        SUM(
            oi.quantity * oi.unit_price - oi.discount_amount
        ) AS revenue
    FROM analytics.orders stat44_live_order_source
    JOIN analytics.order_items oi
        ON oi.order_id = stat44_live_order_source.order_id
    CROSS JOIN parameters p
    WHERE stat44_live_order_source.status = 'completed'
      AND stat44_live_order_source.completed_at >= (
          p.start_local AT TIME ZONE 'Europe/Istanbul'
      )
      AND stat44_live_order_source.completed_at < (
          p.end_local AT TIME ZONE 'Europe/Istanbul'
      )
    GROUP BY stat44_live_order_source.order_id, stat44_live_order_source.completed_at
),
revenue_by_period AS (
    SELECT
        date_trunc(
            'month',
            completed_at AT TIME ZONE 'Europe/Istanbul'
        ) AS period_start,
        SUM(revenue) AS revenue,
        COUNT(*) AS order_count
    FROM order_totals
    GROUP BY 1
)
SELECT
    p.period_start::date AS "PeriodStart",
    COALESCE(r.revenue, 0::numeric) AS "Revenue",
    COALESCE(r.order_count, 0::bigint) AS "OrderCount"
FROM periods p
LEFT JOIN revenue_by_period r
    ON r.period_start = p.period_start
ORDER BY p.period_start;

ROLLBACK;
