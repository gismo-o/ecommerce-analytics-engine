-- Kaynak: RevenueRepository.RevenueSql (aylik API senaryosu).
-- psql parametreleri: -v start_date=2025-01-01 -v end_date=2025-02-01
-- Tarihler Istanbul takvimindedir; baslangic dahil, bitis haric.
-- PREPARE tek sorgu tanimi kullanir. EXPLAIN calismasi olculur;
-- ikinci EXECUTE yalnizca sonuc satirlarini kaydeder.
-- Her calistirma yeni psql baglantisinda yapilmalidir.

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
    SELECT
        CAST($1 AS timestamp) AS start_local,
        CAST($2 AS timestamp) AS end_local
),
periods AS (
    SELECT series.period_start
    FROM parameters p
    CROSS JOIN LATERAL generate_series(
        date_trunc($3, p.start_local),
        date_trunc(
            $3,
            p.end_local - INTERVAL '1 day'
        ),
        CAST($4 AS interval)
    ) AS series(period_start)
),
order_totals AS (
    SELECT
        o.order_id,
        o.completed_at,
        SUM(
            oi.quantity * oi.unit_price - oi.discount_amount
        ) AS revenue
    FROM analytics.orders o
    JOIN analytics.order_items oi
        ON oi.order_id = o.order_id
    CROSS JOIN parameters p
    WHERE o.status = 'completed'
      AND o.completed_at >= (
          p.start_local AT TIME ZONE $5
      )
      AND o.completed_at < (
          p.end_local AT TIME ZONE $5
      )
    GROUP BY o.order_id, o.completed_at
),
revenue_by_period AS (
    SELECT
        date_trunc(
            $3,
            completed_at AT TIME ZONE $5
        ) AS period_start,
        SUM(revenue) AS revenue,
        COUNT(*) AS order_count
    FROM order_totals
    GROUP BY 1
)
SELECT
    p.period_start AS "PeriodStart",
    COALESCE(r.revenue, 0::numeric) AS "Revenue",
    COALESCE(r.order_count, 0::bigint) AS "OrderCount"
FROM periods p
LEFT JOIN revenue_by_period r
    ON r.period_start = p.period_start
ORDER BY p.period_start;

EXPLAIN (ANALYZE, BUFFERS)
EXECUTE benchmark_revenue(
    CAST(:'start_date' AS timestamp),
    CAST(:'end_date' AS timestamp),
    'month', '1 month', 'Europe/Istanbul'
);

EXECUTE benchmark_revenue(
    CAST(:'start_date' AS timestamp),
    CAST(:'end_date' AS timestamp),
    'month', '1 month', 'Europe/Istanbul'
);

DEALLOCATE benchmark_revenue;
ROLLBACK;


