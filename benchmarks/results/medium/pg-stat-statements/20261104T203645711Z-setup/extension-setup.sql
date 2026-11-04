-- Issue #44. Server preload must already be active. Install only in benchmark DB.
BEGIN;
SET LOCAL statement_timeout = '15s';
SET LOCAL client_min_messages = warning;

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Extension setup requires ecommerce_analytics_benchmark.';
    END IF;
    IF NOT ('pg_stat_statements' = ANY (
        regexp_split_to_array(current_setting('shared_preload_libraries'), '\s*,\s*')
    )) THEN
        RAISE EXCEPTION 'pg_stat_statements is not preloaded. Restart with the Compose setting first.';
    END IF;
    IF current_setting('compute_query_id') NOT IN ('auto', 'on') THEN
        RAISE EXCEPTION 'compute_query_id must be auto or on.';
    END IF;
END;
$$;

CREATE EXTENSION IF NOT EXISTS pg_stat_statements WITH SCHEMA public;

-- Accessing the view verifies that the shared-memory module is active.
SELECT json_build_object(
    'database', current_database(),
    'sharedPreloadLibraries', current_setting('shared_preload_libraries'),
    'computeQueryId', current_setting('compute_query_id'),
    'extensionVersion', (
        SELECT extversion FROM pg_extension
        WHERE extname = 'pg_stat_statements'
          AND extnamespace = 'public'::regnamespace
    ),
    'track', current_setting('pg_stat_statements.track'),
    'trackPlanning', current_setting('pg_stat_statements.track_planning'),
    'benchmarkStatementEntries', (
        SELECT COUNT(*) FROM public.pg_stat_statements
        WHERE dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
    ),
    'serverStartedAt', pg_postmaster_start_time()
);

COMMIT;
