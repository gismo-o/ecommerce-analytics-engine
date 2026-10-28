-- Read-only storage inspection, usable before and after a successful refresh.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;

DO $$
DECLARE
    summary_state record;
    populated boolean;
    state_rows bigint;
BEGIN
    IF to_regclass('analytics.revenue_summary_state') IS NULL THEN
        RAISE EXCEPTION 'Revenue summary state table is missing.';
    END IF;

    SELECT COUNT(*) INTO state_rows FROM analytics.revenue_summary_state;
    IF state_rows <> 1 THEN
        RAISE EXCEPTION 'Expected one summary state row, found %.', state_rows;
    END IF;
    SELECT * INTO STRICT summary_state
    FROM analytics.revenue_summary_state WHERE state_id = 1;

    SELECT relispopulated INTO populated FROM pg_class
    WHERE oid = to_regclass('analytics.mv_daily_revenue') AND relkind = 'm';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Daily revenue materialized view is missing.';
    END IF;
    IF populated IS DISTINCT FROM (summary_state.snapshot_version > 0) THEN
        RAISE EXCEPTION 'View population and successful snapshot state disagree.';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_index
        WHERE indexrelid = to_regclass('analytics.ux_mv_daily_revenue_sale_date')
          AND indrelid = 'analytics.mv_daily_revenue'::regclass
          AND indisunique AND indisvalid AND indisready
          AND indpred IS NULL AND indexprs IS NULL
          AND indnkeyatts = 1 AND indnatts = 1
          AND pg_get_indexdef(indexrelid, 1, true) = 'sale_date'
    ) THEN
        RAISE EXCEPTION 'The unique daily summary index is missing or invalid.';
    END IF;
    RAISE NOTICE 'PASS: Summary storage and successful snapshot state are consistent.';
END;
$$;

SELECT current_database() AS database_name,
    state.state_id, state.snapshot_version, state.refresh_started_at, state.refreshed_at,
    relation.relispopulated AS is_populated
FROM analytics.revenue_summary_state state
CROSS JOIN pg_class relation
WHERE state.state_id = 1 AND relation.oid = 'analytics.mv_daily_revenue'::regclass;

SELECT conname AS constraint_name, pg_get_constraintdef(oid) AS definition
FROM pg_constraint
WHERE conrelid = 'analytics.revenue_summary_state'::regclass
ORDER BY conname;

SELECT to_jsonb(journal) AS migration_record
FROM public.schema_versions journal
WHERE EXISTS (
    SELECT 1 FROM jsonb_each_text(to_jsonb(journal)) AS field(field_name, field_value)
    WHERE field.field_value = 'Migrations.0004_create_revenue_summary.sql'
);

ROLLBACK;
