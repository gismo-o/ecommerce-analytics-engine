-- Gelir sorgusunda kullanılan tabloların mevcut indekslerini kaydeder.
BEGIN READ ONLY;
DO $$ BEGIN IF current_database() <> 'ecommerce_analytics_benchmark' THEN RAISE EXCEPTION 'Bu script yalnızca benchmark veritabanında çalıştırılabilir.';
END IF;
END;
$$;
SELECT current_database() AS database_name,
    CURRENT_TIMESTAMP AS recorded_at;
SHOW work_mem;
SELECT table_relation.relname AS table_name,
    index_relation.relname AS index_name,
    i.indisprimary AS is_primary,
    i.indisunique AS is_unique,
    i.indisvalid AS is_valid,
    pg_relation_size(index_relation.oid) AS index_bytes,
    pg_size_pretty(
        pg_relation_size(index_relation.oid)
    ) AS index_size,
    pg_get_indexdef(index_relation.oid) AS index_definition
FROM pg_catalog.pg_index i
    JOIN pg_catalog.pg_class table_relation ON table_relation.oid = i.indrelid
    JOIN pg_catalog.pg_class index_relation ON index_relation.oid = i.indexrelid
    JOIN pg_catalog.pg_namespace schema_namespace ON schema_namespace.oid = table_relation.relnamespace
WHERE schema_namespace.nspname = 'analytics'
    AND table_relation.relname IN ('orders', 'order_items')
ORDER BY table_relation.relname,
    index_relation.relname;
ROLLBACK;