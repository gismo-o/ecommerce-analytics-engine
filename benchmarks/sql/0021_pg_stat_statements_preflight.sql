-- Issue #44. Read-only inventory; no extension creation, restart or statistics reset.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '15s';

DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_benchmark' THEN
        RAISE EXCEPTION 'Preflight requires ecommerce_analytics_benchmark.';
    END IF;
END;
$$;

SELECT json_build_object(
    'recordedAtUtc', clock_timestamp(),
    'database', current_database(),
    'postgresVersion', version(),
    'serverStartedAt', pg_postmaster_start_time(),
    'currentUser', current_user,
    'isSuperuser', (SELECT rolsuper FROM pg_roles WHERE rolname = current_user),
    'sharedPreloadLibraries', current_setting('shared_preload_libraries'),
    'computeQueryId', current_setting('compute_query_id'),
    'extensionAvailable', EXISTS (
        SELECT 1 FROM pg_available_extensions WHERE name = 'pg_stat_statements'
    ),
    'availableVersion', (
        SELECT default_version FROM pg_available_extensions WHERE name = 'pg_stat_statements'
    ),
    'installedExtension', (
        SELECT json_build_object('version', e.extversion, 'schema', n.nspname)
        FROM pg_extension e JOIN pg_namespace n ON n.oid = e.extnamespace
        WHERE e.extname = 'pg_stat_statements'
    ),
    'settings', (
        SELECT json_agg(json_build_object(
            'name', name, 'setting', setting, 'unit', unit,
            'source', source, 'pendingRestart', pending_restart
        ) ORDER BY name)
        FROM pg_settings
        WHERE name IN (
            'shared_preload_libraries', 'compute_query_id', 'work_mem',
            'shared_buffers', 'track_io_timing', 'max_parallel_workers_per_gather',
            'pg_stat_statements.max', 'pg_stat_statements.track',
            'pg_stat_statements.track_planning', 'pg_stat_statements.track_utility',
            'pg_stat_statements.save'
        )
    )
);

ROLLBACK;
