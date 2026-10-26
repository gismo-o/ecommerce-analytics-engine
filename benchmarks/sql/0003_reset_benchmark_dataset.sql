-- Yalnızca benchmark veritabanındaki sentetik verileri temizler.
-- Identity sayaçlarını yeniden başlatır.
BEGIN;
DO $$ BEGIN IF current_database() <> 'ecommerce_analytics_benchmark' THEN RAISE EXCEPTION 'Bu script yalnızca ecommerce_analytics_benchmark veritabanında çalıştırılabilir.';
END IF;
END;
$$;
TRUNCATE TABLE analytics.order_items,
analytics.orders,
analytics.products,
analytics.categories,
analytics.customers RESTART IDENTITY;
COMMIT;