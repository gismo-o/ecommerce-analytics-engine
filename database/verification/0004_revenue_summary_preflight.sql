-- Read-only deployment inspection for the local migration helper.
SELECT jsonb_build_object(
    'database', current_database(),
    'viewPresent', to_regclass('analytics.mv_daily_revenue') IS NOT NULL,
    'viewKind', (
        SELECT relkind FROM pg_class WHERE oid = to_regclass('analytics.mv_daily_revenue')
    ),
    'stateTablePresent', to_regclass('analytics.revenue_summary_state') IS NOT NULL,
    'migrationRecords', (
        SELECT COUNT(*) FROM public.schema_versions journal
        WHERE EXISTS (
            SELECT 1 FROM jsonb_each_text(to_jsonb(journal)) AS field(field_name, field_value)
            WHERE field.field_value = 'Migrations.0004_create_revenue_summary.sql'
        )
    )
);
