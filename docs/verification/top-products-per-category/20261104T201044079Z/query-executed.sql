BEGIN;
SET LOCAL statement_timeout = '30s';
-- Issue #43. Session-local prepared SELECT; CLI validates its arguments.
-- Arguments: start/end local timestamps, metric (revenue/quantity), TopN (1..100).
PREPARE analytics_top_products_per_category (timestamp, timestamp, text, integer) AS
WITH parameters AS NOT MATERIALIZED (
    SELECT
        $1 AT TIME ZONE 'Europe/Istanbul' AS start_at,
        $2 AT TIME ZONE 'Europe/Istanbul' AS end_at,
        $3 AS metric,
        $4 AS top_n
),
product_totals AS (
    SELECT
        c.category_id,
        c.category_code,
        c.category_name,
        p.product_id,
        p.sku,
        p.product_name,
        SUM(oi.quantity)::bigint AS quantity_sold,
        SUM(oi.quantity * oi.unit_price - oi.discount_amount) AS revenue
    FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
    JOIN analytics.products p ON p.product_id = oi.product_id
    JOIN analytics.categories c ON c.category_id = p.category_id
    CROSS JOIN parameters input
    WHERE o.status = 'completed'
      AND o.completed_at >= input.start_at
      AND o.completed_at < input.end_at
    GROUP BY c.category_id, c.category_code, c.category_name,
        p.product_id, p.sku, p.product_name
),
ranked AS (
    SELECT
        totals.*,
        DENSE_RANK() OVER (
            PARTITION BY category_id
            ORDER BY CASE WHEN input.metric = 'revenue'
                THEN revenue ELSE quantity_sold::numeric END DESC
        ) AS category_rank,
        ROW_NUMBER() OVER (
            PARTITION BY category_id
            ORDER BY CASE WHEN input.metric = 'revenue'
                THEN revenue ELSE quantity_sold::numeric END DESC,
                product_id ASC
        ) AS category_position
    FROM product_totals totals
    CROSS JOIN parameters input
)
SELECT
    category_id, category_code, category_name,
    product_id, sku, product_name,
    quantity_sold, revenue, category_rank, category_position
FROM ranked
WHERE category_position <= (SELECT top_n FROM parameters)
ORDER BY category_id, category_position;

CREATE TEMP TABLE tn_output ON COMMIT DROP AS EXECUTE analytics_top_products_per_category(TIMESTAMP '2026-01-01', TIMESTAMP '2026-04-01', 'revenue', 1);
SELECT COALESCE(json_agg(r ORDER BY category_id, category_position), '[]'::json) FROM tn_output r;
ROLLBACK;
