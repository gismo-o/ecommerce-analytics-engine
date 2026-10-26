-- Aynı gelir sorgusunu geçici olarak 32 MB work_mem ile ölçer.
-- Ayar transaction sonunda eski değerine döner.
SHOW work_mem;
BEGIN READ ONLY;
DO $$ BEGIN IF current_database() <> 'ecommerce_analytics_benchmark' THEN RAISE EXCEPTION 'Bu script yalnızca benchmark veritabanında çalıştırılabilir.';
END IF;
END;
$$;
SET LOCAL work_mem = '32MB';
SHOW work_mem;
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
ROLLBACK;
SHOW work_mem;