-- Issue #38. Measure REFRESH inside PostgreSQL, excluding COMMIT and ANALYZE.
BEGIN;
SET LOCAL work_mem = '4MB';

DO $$
DECLARE
    was_populated boolean;
    started_at timestamptz;
    elapsed_ms numeric;
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Only the benchmark database is allowed.';
    END IF;

    SELECT relispopulated INTO was_populated
    FROM pg_class
    WHERE oid = to_regclass('analytics.mv_daily_revenue') AND relkind = 'm';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Create analytics.mv_daily_revenue with SQL 0014 first.';
    END IF;

    started_at := clock_timestamp();
    EXECUTE 'REFRESH MATERIALIZED VIEW analytics.mv_daily_revenue';
    elapsed_ms := round(EXTRACT(epoch FROM (clock_timestamp() - started_at)) * 1000, 3);

    RAISE NOTICE 'REFRESH_MEASUREMENT %', json_build_object(
        'phase', CASE WHEN was_populated THEN 'repeat_refresh' ELSE 'initial_fill' END,
        'elapsedMs', elapsed_ms,
        'database', current_database(),
        'recordedAt', clock_timestamp(),
        'workMem', current_setting('work_mem')
    );
END;
$$;

COMMIT;

-- Statistics maintenance is outside the measured refresh interval.
ANALYZE analytics.mv_daily_revenue;

SELECT
    relation.relispopulated AS is_populated,
    pg_relation_size(relation.oid) AS view_bytes,
    pg_indexes_size(relation.oid) AS index_bytes,
    pg_total_relation_size(relation.oid) AS total_bytes
FROM pg_class relation
WHERE relation.oid = 'analytics.mv_daily_revenue'::regclass;
