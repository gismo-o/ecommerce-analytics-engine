-- Issue #37: read-only catalog and DbUp journal inspection.
-- Run with psql -X -q -A -t -v ON_ERROR_STOP=1 for one JSON document.
SELECT jsonb_build_object(
    'database', current_database(),
    'recordedAt', CURRENT_TIMESTAMP,
    'index', (
        SELECT jsonb_build_object(
            'name', index_relation.relname,
            'tableSchema', table_namespace.nspname,
            'tableName', table_relation.relname,
            'method', access_method.amname,
            'valid', catalog.indisvalid,
            'ready', catalog.indisready,
            'unique', catalog.indisunique,
            'keyCount', catalog.indnkeyatts,
            'columnCount', catalog.indnatts,
            'columns', (
                SELECT jsonb_agg(attribute.attname ORDER BY key_position.ordinality)
                FROM unnest(catalog.indkey::smallint[]) WITH ORDINALITY
                    AS key_position(attribute_number, ordinality)
                JOIN pg_attribute attribute
                    ON attribute.attrelid = catalog.indrelid
                    AND attribute.attnum = key_position.attribute_number
            ),
            'predicate', pg_get_expr(catalog.indpred, catalog.indrelid),
            'definition', pg_get_indexdef(catalog.indexrelid),
            'sizeBytes', pg_relation_size(catalog.indexrelid)
        )
        FROM pg_index catalog
        JOIN pg_class index_relation ON index_relation.oid = catalog.indexrelid
        JOIN pg_class table_relation ON table_relation.oid = catalog.indrelid
        JOIN pg_namespace table_namespace ON table_namespace.oid = table_relation.relnamespace
        JOIN pg_am access_method ON access_method.oid = index_relation.relam
        WHERE catalog.indexrelid = to_regclass('analytics.ix_orders_completed_at_completed')
    ),
    'migrationRows', (
        -- Inspect the small journal without assuming its column-name casing.
        SELECT COALESCE(jsonb_agg(to_jsonb(journal)), '[]'::jsonb)
        FROM public.schema_versions journal
        WHERE EXISTS (
            SELECT 1
            FROM jsonb_each_text(to_jsonb(journal)) AS field(field_name, field_value)
            WHERE field.field_value = 'Migrations.0003_add_completed_orders_date_index.sql'
        )
    )
);
