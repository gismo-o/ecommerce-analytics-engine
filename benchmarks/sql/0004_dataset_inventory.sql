SELECT 'customers' AS entity,
    COUNT(*) AS records
FROM analytics.customers
UNION ALL
SELECT 'categories',
    COUNT(*)
FROM analytics.categories
UNION ALL
SELECT 'products',
    COUNT(*)
FROM analytics.products
UNION ALL
SELECT 'orders',
    COUNT(*)
FROM analytics.orders
UNION ALL
SELECT 'order_items',
    COUNT(*)
FROM analytics.order_items;
SELECT status,
    COUNT(*) AS order_count
FROM analytics.orders
GROUP BY status
ORDER BY status;