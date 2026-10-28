-- Issue #41. Embedded by Infrastructure as RevenueSummary.Read.sql.
-- Named parameters are supplied by RevenueSummaryRepository, not psql variables.
-- The readiness SELECT is separate; only this SELECT supplies response metadata.
WITH parameters AS NOT MATERIALIZED (
    SELECT
        CAST(@StartDate AS timestamp) AS start_local,
        CAST(@EndDate AS timestamp) AS end_local
),
periods AS (
    SELECT series.period_start
    FROM parameters p
    CROSS JOIN LATERAL generate_series(
        date_trunc(@Grouping, p.start_local),
        date_trunc(@Grouping, p.end_local - INTERVAL '1 day'),
        CAST(@Step AS interval)
    ) AS series(period_start)
),
revenue_by_period AS (
    SELECT
        date_trunc(@Grouping, daily.sale_date::timestamp) AS period_start,
        SUM(daily.revenue) AS revenue,
        SUM(daily.order_count)::bigint AS order_count
    FROM analytics.mv_daily_revenue daily
    CROSS JOIN parameters p
    WHERE daily.sale_date >= p.start_local::date
      AND daily.sale_date < p.end_local::date
    GROUP BY 1
)
SELECT
    state.snapshot_version,
    state.refresh_started_at,
    state.refreshed_at,
    p.period_start::date AS period_start,
    COALESCE(r.revenue, 0::numeric) AS revenue,
    COALESCE(r.order_count, 0::bigint) AS order_count
FROM analytics.revenue_summary_state state
CROSS JOIN periods p
LEFT JOIN revenue_by_period r ON r.period_start = p.period_start
WHERE state.state_id = 1 AND state.snapshot_version > 0
ORDER BY p.period_start;
