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
    completed_orders bigint;
    sold_units bigint;
    sales_revenue numeric;
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'Fixture verification requires ecommerce_analytics_tests.';
    END IF;
    IF (SELECT COUNT(*) FROM analytics.customers) <> 4
       OR (SELECT COUNT(*) FROM analytics.categories) <> 2
       OR (SELECT COUNT(*) FROM analytics.products) <> 4
       OR (SELECT COUNT(*) FROM analytics.orders) <> 7
       OR (SELECT COUNT(*) FROM analytics.order_items) <> 11 THEN
        RAISE EXCEPTION 'Expected the isolated reference fixture (4/2/4/7/11). Inspect unrelated test DB leftovers; no reset was performed.';
    END IF;
    SELECT COUNT(DISTINCT o.order_id), SUM(oi.quantity),
        SUM(oi.quantity * oi.unit_price - oi.discount_amount)
    INTO completed_orders, sold_units, sales_revenue
    FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
    WHERE o.status = 'completed';
    IF completed_orders IS DISTINCT FROM 5::bigint
       OR sold_units IS DISTINCT FROM 14::bigint
       OR sales_revenue IS DISTINCT FROM 650.00::numeric THEN
        RAISE EXCEPTION 'Reference completed-order totals differ from 5 orders / 14 units / 650 TRY.';
    END IF;
END;
$$;

SELECT jsonb_build_object(
    'database', current_database(),
    'postgresVersion', version(),
    'customers', (SELECT COUNT(*) FROM analytics.customers),
    'categories', (SELECT COUNT(*) FROM analytics.categories),
    'products', (SELECT COUNT(*) FROM analytics.products),
    'orders', (SELECT COUNT(*) FROM analytics.orders),
    'orderItems', (SELECT COUNT(*) FROM analytics.order_items),
    'completedOrders', 5, 'quantitySold', 14, 'revenue', 650.00
);
ROLLBACK;
