BEGIN READ ONLY;
SET LOCAL statement_timeout = '15s';
SELECT json_build_object(
    'orders', (SELECT COUNT(*) FROM analytics.orders),
    'orderItems', (SELECT COUNT(*) FROM analytics.order_items)
);
ROLLBACK;
