-- Issue #44. Cumulative counters: never reset; filter by DB, role and workload aliases.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '15s';

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Snapshot requires ecommerce_analytics_benchmark.';
    END IF;
END;
$$;

SELECT json_build_object(
    'recordedAt', clock_timestamp(),
    'database', current_database(),
    'postgresVersion', version(),
    'serverStartedAt', pg_postmaster_start_time(),
    'track', current_setting('pg_stat_statements.track'),
    'trackPlanning', current_setting('pg_stat_statements.track_planning'),
    'trackIoTiming', current_setting('track_io_timing'),
    'workMem', current_setting('work_mem'),
    'blockSizeBytes', current_setting('block_size')::integer,
    'statsInfo', (
        SELECT json_build_object('statsReset', stats_reset, 'dealloc', dealloc)
        FROM public.pg_stat_statements_info
    ),
    'dataset', json_build_object(
        'orders', (SELECT COUNT(*) FROM analytics.orders),
        'orderItems', (SELECT COUNT(*) FROM analytics.order_items)
    ),
    'entries', COALESCE((
        SELECT json_agg(json_build_object(
            'variant', CASE WHEN strpos(s.query, 'analytics.orders stat44_live_order_source') > 0
                THEN 'live' ELSE 'materialized' END,
            'queryId', s.queryid::text,
            'statsSince', s.stats_since,
            'calls', s.calls,
            'rows', s.rows,
            'totalExecMs', s.total_exec_time,
            'sharedHits', s.shared_blks_hit,
            'sharedReads', s.shared_blks_read,
            'tempReads', s.temp_blks_read,
            'tempWrites', s.temp_blks_written,
            'query', s.query
        ) ORDER BY s.queryid)
        FROM public.pg_stat_statements s
        WHERE s.dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
          AND s.userid = (SELECT oid FROM pg_roles WHERE rolname = current_user)
          AND s.toplevel
          AND strpos(s.query, 'public.pg_stat_statements') = 0
          AND (
              strpos(s.query, 'analytics.orders stat44_live_order_source') > 0
              OR strpos(s.query, 'analytics.mv_daily_revenue stat44_materialized_daily_source') > 0
          )
    ), '[]'::json)
);

ROLLBACK;
