-- Amaç: Optimizasyon öncesi aylık gelir sorgusunun planını ölçmek.
-- Veri profili: small, generator v1, seed 42.
-- Aralık: İstanbul takviminde 2025 yılı.
-- Bu dosya migration değildir; veri değiştirmez.
EXPLAIN (ANALYZE, BUFFERS)
SELECT date_trunc(
        'month',
        o.completed_at AT TIME ZONE 'Europe/Istanbul'
    )::date AS month,
    COUNT(DISTINCT o.order_id) AS order_count,
    SUM(
        oi.quantity * oi.unit_price - oi.discount_amount
    ) AS revenue
FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
WHERE o.status = 'completed'
    AND o.completed_at >= TIMESTAMPTZ '2025-01-01 00:00:00+03'
    AND o.completed_at < TIMESTAMPTZ '2026-01-01 00:00:00+03'
GROUP BY 1
ORDER BY 1;