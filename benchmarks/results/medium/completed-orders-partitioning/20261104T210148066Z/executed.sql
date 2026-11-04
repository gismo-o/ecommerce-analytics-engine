-- Issue #45. Disposable benchmark copies; source business tables are read only.
BEGIN ISOLATION LEVEL REPEATABLE READ;
SET LOCAL statement_timeout = '30s';
SET LOCAL lock_timeout = '5s';
SET LOCAL work_mem = '4MB';
SET LOCAL plan_cache_mode = force_custom_plan;
SET LOCAL enable_partition_pruning = on;
SET LOCAL client_min_messages = warning;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Partition experiment requires ecommerce_analytics_benchmark.';
    END IF;
    IF to_regnamespace('benchmark_partitioning_45') IS NOT NULL THEN
        RAISE EXCEPTION 'Experiment schema already exists; inspect it instead of dropping existing objects.';
    END IF;
    IF NOT pg_try_advisory_xact_lock(7145, 1) THEN
        RAISE EXCEPTION 'Another partition experiment is running.';
    END IF;
    IF (SELECT COUNT(*) FROM analytics.orders) <> 100000
       OR (SELECT COUNT(*) FROM analytics.order_items) <> 300070
       OR (SELECT COUNT(*) FROM analytics.orders WHERE status = 'completed') <> 80114 THEN
        RAISE EXCEPTION 'Expected the existing medium dataset: 100000 orders, 300070 items, 80114 completed orders.';
    END IF;
END;
$$;

CREATE TEMP TABLE partition_experiment_clock(started_at timestamptz NOT NULL) ON COMMIT DROP;
INSERT INTO partition_experiment_clock VALUES (clock_timestamp());
CREATE SCHEMA benchmark_partitioning_45;
CREATE TABLE benchmark_partitioning_45.orders_heap (
    order_id bigint NOT NULL,
    completed_at timestamptz NOT NULL
);
CREATE TABLE benchmark_partitioning_45.orders_monthly (
    order_id bigint NOT NULL,
    completed_at timestamptz NOT NULL
) PARTITION BY RANGE (completed_at);

DO $$
DECLARE
    month_index integer;
    local_start timestamp;
    local_end timestamp;
BEGIN
    FOR month_index IN 0..11 LOOP
        local_start := TIMESTAMP '2025-01-01' + make_interval(months => month_index);
        local_end := local_start + INTERVAL '1 month';
        EXECUTE format(
            'CREATE TABLE benchmark_partitioning_45.%I PARTITION OF benchmark_partitioning_45.orders_monthly FOR VALUES FROM (%L) TO (%L)',
            'orders_monthly_' || to_char(local_start, 'YYYYMM'),
            local_start AT TIME ZONE 'Europe/Istanbul',
            local_end AT TIME ZONE 'Europe/Istanbul'
        );
    END LOOP;
END;
$$;
CREATE TABLE benchmark_partitioning_45.orders_monthly_other
    PARTITION OF benchmark_partitioning_45.orders_monthly DEFAULT;

INSERT INTO benchmark_partitioning_45.orders_heap(order_id, completed_at)
SELECT order_id, completed_at FROM analytics.orders
WHERE status = 'completed' ORDER BY order_id;
INSERT INTO benchmark_partitioning_45.orders_monthly(order_id, completed_at)
SELECT order_id, completed_at FROM benchmark_partitioning_45.orders_heap ORDER BY order_id;

CREATE INDEX ix_heap_completed_at ON benchmark_partitioning_45.orders_heap(completed_at) INCLUDE (order_id);
CREATE INDEX ix_monthly_completed_at ON benchmark_partitioning_45.orders_monthly(completed_at) INCLUDE (order_id);
ANALYZE benchmark_partitioning_45.orders_heap;
ANALYZE benchmark_partitioning_45.orders_monthly;

SELECT 'CONTEXT|' || jsonb_build_object(
    'recordedAt', clock_timestamp(),
    'database', current_database(),
    'postgresVersion', version(),
    'workMem', current_setting('work_mem'),
    'planCacheMode', current_setting('plan_cache_mode'),
    'partitionPruning', current_setting('enable_partition_pruning'),
    'trackIoTiming', current_setting('track_io_timing'),
    'sharedPreloadLibraries', current_setting('shared_preload_libraries'),
    'setupElapsedMs', (EXTRACT(EPOCH FROM (clock_timestamp() - (SELECT started_at FROM partition_experiment_clock))) * 1000),
    'sourceOrders', (SELECT COUNT(*) FROM analytics.orders),
    'sourceOrderItems', (SELECT COUNT(*) FROM analytics.order_items),
    'copiedCompletedOrders', (SELECT COUNT(*) FROM benchmark_partitioning_45.orders_heap),
    'heapStorage', jsonb_build_object(
        'tableBytes', pg_relation_size('benchmark_partitioning_45.orders_heap'),
        'indexBytes', pg_indexes_size('benchmark_partitioning_45.orders_heap'),
        'totalBytes', pg_total_relation_size('benchmark_partitioning_45.orders_heap')
    ),
    'partitionedStorage', (
        SELECT jsonb_build_object(
            'leafCount', COUNT(*),
            'tableBytes', SUM(pg_relation_size(relid)),
            'indexBytes', SUM(pg_indexes_size(relid)),
            'totalBytes', SUM(pg_total_relation_size(relid))
        ) FROM pg_partition_tree('benchmark_partitioning_45.orders_monthly') WHERE isleaf
    ),
    'partitionRows', (
        SELECT jsonb_agg(jsonb_build_object('relation', relation, 'rows', row_count) ORDER BY relation)
        FROM (
            SELECT tableoid::regclass::text AS relation, COUNT(*) AS row_count
            FROM benchmark_partitioning_45.orders_monthly GROUP BY tableoid
        ) counted
    )
)::text;

DO $$
DECLARE
    table_name text;
    expected record;
    actual_orders bigint;
    actual_revenue numeric;
BEGIN
    IF (SELECT COUNT(*) FROM benchmark_partitioning_45.orders_heap) <> 80114
       OR (SELECT COUNT(*) FROM benchmark_partitioning_45.orders_monthly) <> 80114
       OR EXISTS (
           (SELECT order_id, completed_at FROM benchmark_partitioning_45.orders_heap
            EXCEPT ALL SELECT order_id, completed_at FROM benchmark_partitioning_45.orders_monthly)
           UNION ALL
           (SELECT order_id, completed_at FROM benchmark_partitioning_45.orders_monthly
            EXCEPT ALL SELECT order_id, completed_at FROM benchmark_partitioning_45.orders_heap)
       ) THEN
        RAISE EXCEPTION 'Completed-order copies differ.';
    END IF;
    FOREACH table_name IN ARRAY ARRAY['orders_heap', 'orders_monthly'] LOOP
        FOR expected IN
            SELECT * FROM (VALUES
                ('month', TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03', 6624::bigint, 22675606.92::numeric),
                ('year', TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03', 79995::bigint, 271610927.93::numeric)
            ) AS checks(scenario, start_at, end_at, order_count, revenue)
        LOOP
            EXECUTE format(
                'SELECT COUNT(DISTINCT copied.order_id), COALESCE(SUM(items.quantity * items.unit_price - items.discount_amount), 0) FROM benchmark_partitioning_45.%I copied JOIN analytics.order_items items ON items.order_id = copied.order_id WHERE copied.completed_at >= $1 AND copied.completed_at < $2', table_name
            ) INTO actual_orders, actual_revenue USING expected.start_at, expected.end_at;
            IF actual_orders IS DISTINCT FROM expected.order_count OR actual_revenue IS DISTINCT FROM expected.revenue THEN
                RAISE EXCEPTION 'Result mismatch: % / %', table_name, expected.scenario;
            END IF;
        END LOOP;
    END LOOP;
END;
$$;
SELECT 'VALIDATION|' || jsonb_build_object('copiesMatch', true, 'copiedRows', 80114, 'rangeChecksPassed', 4)::text;

PREPARE partition45_heap(timestamptz, timestamptz) AS
SELECT
    COUNT(DISTINCT copied.order_id) AS order_count,
    COALESCE(SUM(items.quantity * items.unit_price - items.discount_amount), 0) AS revenue
FROM benchmark_partitioning_45.orders_heap copied
JOIN analytics.order_items items ON items.order_id = copied.order_id
WHERE copied.completed_at >= $1 AND copied.completed_at < $2;

PREPARE partition45_partitioned(timestamptz, timestamptz) AS
SELECT
    COUNT(DISTINCT copied.order_id) AS order_count,
    COALESCE(SUM(items.quantity * items.unit_price - items.discount_amount), 0) AS revenue
FROM benchmark_partitioning_45.orders_monthly copied
JOIN analytics.order_items items ON items.order_id = copied.order_id
WHERE copied.completed_at >= $1 AND copied.completed_at < $2;

SELECT 'PLAN_BEGIN|month-heap-warmup';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-heap-warmup';

SELECT 'PLAN_BEGIN|month-partitioned-warmup';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-partitioned-warmup';

SELECT 'PLAN_BEGIN|year-heap-warmup';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-heap-warmup';

SELECT 'PLAN_BEGIN|year-partitioned-warmup';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-partitioned-warmup';

SELECT 'PLAN_BEGIN|month-heap-run-01';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-heap-run-01';

SELECT 'PLAN_BEGIN|month-partitioned-run-01';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-partitioned-run-01';

SELECT 'PLAN_BEGIN|year-heap-run-01';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-heap-run-01';

SELECT 'PLAN_BEGIN|year-partitioned-run-01';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-partitioned-run-01';

SELECT 'PLAN_BEGIN|month-partitioned-run-02';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-partitioned-run-02';

SELECT 'PLAN_BEGIN|month-heap-run-02';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2025-02-01 00:00:00+03');
SELECT 'PLAN_END|month-heap-run-02';

SELECT 'PLAN_BEGIN|year-partitioned-run-02';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_partitioned(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-partitioned-run-02';

SELECT 'PLAN_BEGIN|year-heap-run-02';
EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
EXECUTE partition45_heap(TIMESTAMPTZ '2025-01-01 00:00:00+03', TIMESTAMPTZ '2026-01-01 00:00:00+03');
SELECT 'PLAN_END|year-heap-run-02';

DEALLOCATE partition45_heap;
DEALLOCATE partition45_partitioned;
ROLLBACK;
SELECT 'CLEANUP|' || jsonb_build_object(
    'experimentSchemaRemoved', to_regnamespace('benchmark_partitioning_45') IS NULL,
    'sourceOrders', (SELECT COUNT(*) FROM analytics.orders),
    'sourceOrderItems', (SELECT COUNT(*) FROM analytics.order_items)
)::text;
