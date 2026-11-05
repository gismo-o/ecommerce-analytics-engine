SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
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

-- Issue #43. Run after loading the PREPARE definition in the same psql session.
BEGIN;
SET LOCAL statement_timeout = '30s';

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'Top-N fixture checks require ecommerce_analytics_tests.';
    END IF;
END;
$$;

SELECT pg_advisory_xact_lock(71043, 1);

CREATE TEMP TABLE tn_fixture (
    customer_id bigint, category_a bigint, category_b bigint, category_empty bigint,
    a1 bigint, a2 bigint, a3 bigint, b1 bigint, b2 bigint, empty_product bigint
) ON COMMIT DROP;

DO $$
DECLARE
    suffix text := gen_random_uuid()::text;
    v_customer_id bigint;
    cat_a bigint; cat_b bigint; cat_empty bigint;
    a1 bigint; a2 bigint; a3 bigint; b1 bigint; b2 bigint; e1 bigint;
    completed_order bigint; pending_order bigint; cancelled_order bigint;
    prior_order bigint; end_order bigint;
BEGIN
    INSERT INTO analytics.customers(customer_code) VALUES ('TN-C-' || suffix)
        RETURNING customer_id INTO v_customer_id;
    INSERT INTO analytics.categories(category_code, category_name)
        VALUES ('TN-A-' || suffix, 'Top N category A') RETURNING category_id INTO cat_a;
    INSERT INTO analytics.categories(category_code, category_name)
        VALUES ('TN-B-' || suffix, 'Top N category B') RETURNING category_id INTO cat_b;
    INSERT INTO analytics.categories(category_code, category_name)
        VALUES ('TN-E-' || suffix, 'Top N empty category') RETURNING category_id INTO cat_empty;

    INSERT INTO analytics.products(category_id, sku, product_name, current_price)
        VALUES (cat_a, 'TN-A1-' || suffix, 'A1', 999) RETURNING product_id INTO a1;
    INSERT INTO analytics.products(category_id, sku, product_name, current_price, is_active)
        VALUES (cat_a, 'TN-A2-' || suffix, 'A2 inactive', 999, false) RETURNING product_id INTO a2;
    INSERT INTO analytics.products(category_id, sku, product_name, current_price)
        VALUES (cat_a, 'TN-A3-' || suffix, 'A3', 999) RETURNING product_id INTO a3;
    INSERT INTO analytics.products(category_id, sku, product_name, current_price)
        VALUES (cat_b, 'TN-B1-' || suffix, 'B1', 999) RETURNING product_id INTO b1;
    INSERT INTO analytics.products(category_id, sku, product_name, current_price)
        VALUES (cat_b, 'TN-B2-' || suffix, 'B2 zero revenue', 999) RETURNING product_id INTO b2;
    INSERT INTO analytics.products(category_id, sku, product_name, current_price)
        VALUES (cat_empty, 'TN-E1-' || suffix, 'No sales', 999) RETURNING product_id INTO e1;

    INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at, completed_at)
        VALUES ('TN-COMP-' || suffix, v_customer_id, 'completed',
            TIMESTAMPTZ '2097-01-14 23:30:00+03', TIMESTAMPTZ '2097-01-15 00:30:00+03')
        RETURNING order_id INTO completed_order;
    INSERT INTO analytics.order_items(order_id, line_number, product_id, quantity, unit_price, discount_amount)
        VALUES
            (completed_order, 1, a1, 2, 60, 20),
            (completed_order, 2, a2, 2, 50, 0),
            (completed_order, 3, a3, 5, 10, 0),
            (completed_order, 4, b1, 1, 200, 0),
            (completed_order, 5, b2, 4, 0, 0);

    INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at)
        VALUES ('TN-PEND-' || suffix, v_customer_id, 'pending', TIMESTAMPTZ '2097-01-15 10:00:00+03')
        RETURNING order_id INTO pending_order;
    INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at)
        VALUES ('TN-CANC-' || suffix, v_customer_id, 'cancelled', TIMESTAMPTZ '2097-01-15 10:00:00+03')
        RETURNING order_id INTO cancelled_order;
    INSERT INTO analytics.order_items(order_id, line_number, product_id, quantity, unit_price, discount_amount)
        VALUES (pending_order, 1, a3, 99, 999, 0), (cancelled_order, 1, b2, 99, 999, 0);

    INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at, completed_at)
        VALUES ('TN-PRIOR-' || suffix, v_customer_id, 'completed',
            TIMESTAMPTZ '2097-01-14 22:59:59+03', TIMESTAMPTZ '2097-01-14 23:59:59+03')
        RETURNING order_id INTO prior_order;
    INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at, completed_at)
        VALUES ('TN-END-' || suffix, v_customer_id, 'completed',
            TIMESTAMPTZ '2097-01-15 23:00:00+03', TIMESTAMPTZ '2097-01-16 00:00:00+03')
        RETURNING order_id INTO end_order;
    INSERT INTO analytics.order_items(order_id, line_number, product_id, quantity, unit_price, discount_amount)
        VALUES (prior_order, 1, b2, 99, 100, 0), (end_order, 1, a3, 100, 100, 0);

    INSERT INTO tn_fixture VALUES (v_customer_id, cat_a, cat_b, cat_empty, a1, a2, a3, b1, b2, e1);
END;
$$;

CREATE TEMP TABLE tn_revenue_one ON COMMIT DROP AS
EXECUTE analytics_top_products_per_category('2097-01-15', '2097-01-16', 'revenue', 1);
CREATE TEMP TABLE tn_quantity_one ON COMMIT DROP AS
EXECUTE analytics_top_products_per_category('2097-01-15', '2097-01-16', 'quantity', 1);
CREATE TEMP TABLE tn_revenue_two ON COMMIT DROP AS
EXECUTE analytics_top_products_per_category('2097-01-15', '2097-01-16', 'revenue', 2);
CREATE TEMP TABLE tn_empty ON COMMIT DROP AS
EXECUTE analytics_top_products_per_category('2097-02-01', '2097-02-02', 'revenue', 2);
CREATE TEMP TABLE tn_next_day ON COMMIT DROP AS
EXECUTE analytics_top_products_per_category('2097-01-16', '2097-01-17', 'revenue', 1);

DO $$
DECLARE f tn_fixture%ROWTYPE;
BEGIN
    SELECT * INTO STRICT f FROM tn_fixture;
    IF (SELECT COUNT(*) FROM tn_revenue_one
        WHERE category_id IN (f.category_a, f.category_b, f.category_empty)) <> 2
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_one WHERE category_id = f.category_a
           AND product_id = LEAST(f.a1, f.a2) AND revenue = 100 AND quantity_sold = 2
           AND category_rank = 1 AND category_position = 1)
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_one WHERE category_id = f.category_b
           AND product_id = f.b1 AND revenue = 200 AND quantity_sold = 1
           AND category_rank = 1 AND category_position = 1) THEN
        RAISE EXCEPTION 'FAIL: TOPN_01 category-local revenue Top-1 or historical/date/status rules.';
    END IF;
    RAISE NOTICE 'PASS: TOPN_01 revenue Top-1 is applied separately per category.';

    IF (SELECT COUNT(*) FROM tn_quantity_one
        WHERE category_id IN (f.category_a, f.category_b, f.category_empty)) <> 2
       OR NOT EXISTS (SELECT 1 FROM tn_quantity_one WHERE category_id = f.category_a
           AND product_id = f.a3 AND revenue = 50 AND quantity_sold = 5
           AND category_rank = 1 AND category_position = 1)
       OR NOT EXISTS (SELECT 1 FROM tn_quantity_one WHERE category_id = f.category_b
           AND product_id = f.b2 AND revenue = 0 AND quantity_sold = 4
           AND category_rank = 1 AND category_position = 1) THEN
        RAISE EXCEPTION 'FAIL: TOPN_02 quantity ranking or zero-revenue sales.';
    END IF;
    RAISE NOTICE 'PASS: TOPN_02 quantity Top-1 includes valid zero-revenue sales.';

    IF (SELECT COUNT(*) FROM tn_revenue_two
        WHERE category_id IN (f.category_a, f.category_b, f.category_empty)) <> 4
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_two WHERE category_id = f.category_a
           AND product_id = f.a1 AND revenue = 100 AND quantity_sold = 2 AND category_rank = 1
           AND category_position = CASE WHEN f.a1 < f.a2 THEN 1 ELSE 2 END)
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_two WHERE category_id = f.category_a
           AND product_id = f.a2 AND revenue = 100 AND quantity_sold = 2 AND category_rank = 1
           AND category_position = CASE WHEN f.a2 < f.a1 THEN 1 ELSE 2 END)
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_two WHERE category_id = f.category_b
           AND product_id = f.b1 AND category_rank = 1 AND category_position = 1)
       OR NOT EXISTS (SELECT 1 FROM tn_revenue_two WHERE category_id = f.category_b
           AND product_id = f.b2 AND category_rank = 2 AND category_position = 2) THEN
        RAISE EXCEPTION 'FAIL: TOPN_03 equal rank, deterministic order, strict N, or inactive history.';
    END IF;
    RAISE NOTICE 'PASS: TOPN_03 ties share rank; stable positions keep exactly N rows; inactive history remains.';

    IF EXISTS (SELECT 1 FROM tn_empty
        WHERE category_id IN (f.category_a, f.category_b, f.category_empty)) THEN
        RAISE EXCEPTION 'FAIL: TOPN_04 empty interval returned a fixture product.';
    END IF;
    RAISE NOTICE 'PASS: TOPN_04 no-sales interval returns no fixture products.';

    IF (SELECT COUNT(*) FROM tn_next_day
        WHERE category_id IN (f.category_a, f.category_b, f.category_empty)) <> 1
       OR NOT EXISTS (SELECT 1 FROM tn_next_day WHERE category_id = f.category_a
           AND product_id = f.a3 AND revenue = 10000 AND quantity_sold = 100
           AND category_rank = 1 AND category_position = 1) THEN
        RAISE EXCEPTION 'FAIL: TOPN_05 exclusive end or Istanbul completion date.';
    END IF;
    RAISE NOTICE 'PASS: TOPN_05 the excluded end-boundary sale belongs to the next local day.';
END;
$$;

ROLLBACK;
