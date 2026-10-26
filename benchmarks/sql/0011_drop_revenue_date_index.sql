-- Yalnizca bu deneyin indeksini kaldirir.
BEGIN;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Yalnizca benchmark veritabaninda calistirilabilir.';
    END IF;
END;
$$;

DROP INDEX analytics.ix_orders_completed_at_completed;

COMMIT;

SELECT to_regclass('analytics.ix_orders_completed_at_completed')
    AS remaining_index;
