-- Issue #38. Compare every stored day with a live source aggregation.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;

DO $$
DECLARE
    mismatch_count bigint;
    annual_orders numeric;
    annual_revenue numeric;
    annual_months bigint;
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Only the benchmark database is allowed.';
    END IF;

    WITH live_days AS (
        SELECT
            (o.completed_at AT TIME ZONE 'Europe/Istanbul')::date AS sale_date,
            SUM(oi.quantity * oi.unit_price - oi.discount_amount) AS revenue,
            COUNT(DISTINCT o.order_id) AS order_count
        FROM analytics.orders o
        JOIN analytics.order_items oi ON oi.order_id = o.order_id
        WHERE o.status = 'completed'
        GROUP BY (o.completed_at AT TIME ZONE 'Europe/Istanbul')::date
    ), differences AS (
        (SELECT sale_date, revenue, order_count FROM live_days
         EXCEPT ALL
         SELECT sale_date, revenue, order_count FROM analytics.mv_daily_revenue)
        UNION ALL
        (SELECT sale_date, revenue, order_count FROM analytics.mv_daily_revenue
         EXCEPT ALL
         SELECT sale_date, revenue, order_count FROM live_days)
    )
    SELECT COUNT(*) INTO mismatch_count FROM differences;

    IF mismatch_count <> 0 THEN
        RAISE EXCEPTION 'Daily live/view results differ: % rows.', mismatch_count;
    END IF;
    RAISE NOTICE 'PASS: Every stored day matches live revenue and distinct order count.';

    SELECT
        SUM(order_count), SUM(revenue), COUNT(DISTINCT date_trunc('month', sale_date::timestamp))
    INTO annual_orders, annual_revenue, annual_months
    FROM analytics.mv_daily_revenue
    WHERE sale_date >= DATE '2025-01-01' AND sale_date < DATE '2026-01-01';

    IF annual_orders IS DISTINCT FROM 79995::numeric
        OR annual_revenue IS DISTINCT FROM 271610927.93::numeric
        OR annual_months IS DISTINCT FROM 12::bigint THEN
        RAISE EXCEPTION 'Unexpected 2025 totals: orders %, revenue %, months %.',
            annual_orders, annual_revenue, annual_months;
    END IF;
    RAISE NOTICE 'PASS: 2025 has 12 months, 79995 orders, 271610927.93 TRY.';
END;
$$;

-- The full-history totals include completed orders outside the 2025 local-year filter.
SELECT COUNT(*) AS stored_days, MIN(sale_date) AS first_day, MAX(sale_date) AS last_day,
    SUM(order_count) AS all_completed_orders, SUM(revenue) AS all_completed_revenue
FROM analytics.mv_daily_revenue;

SELECT date_trunc('month', sale_date::timestamp)::date AS month,
    SUM(revenue) AS revenue, SUM(order_count) AS order_count
FROM analytics.mv_daily_revenue
WHERE sale_date >= DATE '2025-01-01' AND sale_date < DATE '2026-01-01'
GROUP BY 1
ORDER BY 1;

ROLLBACK;
