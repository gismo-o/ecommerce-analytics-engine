-- Issue #38: read the fixed Europe/Istanbul daily materialized view.
BEGIN READ ONLY;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Yalnizca benchmark veritabaninda calistirilabilir.';
    END IF;

END;
$$;

SET LOCAL work_mem = '4MB';
SHOW work_mem;
SHOW plan_cache_mode;

SELECT
    current_database() AS database_name,
    CURRENT_TIMESTAMP AS recorded_at,
    CAST(:'start_date' AS date) AS start_date,
    CAST(:'end_date' AS date) AS end_date;

PREPARE benchmark_revenue(timestamp, timestamp, text, text, text) AS
WITH parameters AS NOT MATERIALIZED (
    SELECT CAST($1 AS timestamp) AS start_local, CAST($2 AS timestamp) AS end_local
),
periods AS (
    SELECT series.period_start
    FROM parameters p
    CROSS JOIN LATERAL generate_series(
        date_trunc($3, p.start_local),
        date_trunc($3, p.end_local - INTERVAL '1 day'),
        CAST($4 AS interval)
    ) AS series(period_start)
),
revenue_by_period AS (
    SELECT
        date_trunc($3, daily.sale_date::timestamp) AS period_start,
        SUM(daily.revenue) AS revenue,
        SUM(daily.order_count)::bigint AS order_count
    FROM analytics.mv_daily_revenue daily
    CROSS JOIN parameters p
    WHERE daily.sale_date >= p.start_local::date
      AND daily.sale_date < p.end_local::date
    GROUP BY 1
)
SELECT
    p.period_start AS "PeriodStart",
    COALESCE(r.revenue, 0::numeric) AS "Revenue",
    COALESCE(r.order_count, 0::bigint) AS "OrderCount"
FROM periods p
LEFT JOIN revenue_by_period r ON r.period_start = p.period_start
ORDER BY p.period_start;

EXPLAIN (ANALYZE, BUFFERS)
EXECUTE benchmark_revenue(
    CAST(:'start_date' AS timestamp),
    CAST(:'end_date' AS timestamp),
    :'grouping', :'step', 'Europe/Istanbul'
);

EXECUTE benchmark_revenue(
    CAST(:'start_date' AS timestamp),
    CAST(:'end_date' AS timestamp),
    :'grouping', :'step', 'Europe/Istanbul'
);

DEALLOCATE benchmark_revenue;
ROLLBACK;
