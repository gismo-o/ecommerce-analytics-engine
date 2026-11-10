-- Hazırlama ve yayımlama aynı kalıcı kuyruğu kullanır; satış verisi RLS altında kalır.
ALTER TABLE commerce.import_jobs DROP CONSTRAINT import_jobs_status_check;
ALTER TABLE commerce.import_jobs ADD CONSTRAINT import_jobs_status_check
    CHECK (status IN ('preparing','ready','queued','succeeded','failed','cancelled','expired'));
ALTER TABLE commerce.import_jobs ADD COLUMN fetch_spec jsonb
    CHECK (fetch_spec IS NULL OR (jsonb_typeof(fetch_spec)='object' AND octet_length(fetch_spec::text)<=4096));
ALTER TABLE commerce.import_jobs ADD CONSTRAINT import_job_preparing_spec
    CHECK (status<>'preparing' OR (fetch_spec IS NOT NULL AND payload IS NULL));
ALTER TABLE commerce.imports ADD COLUMN source_meta jsonb
    CHECK (source_meta IS NULL OR (jsonb_typeof(source_meta)='object' AND octet_length(source_meta::text)<=4096));
ALTER TABLE operations.import_dispatch ADD COLUMN work_kind text NOT NULL DEFAULT 'publish'
    CHECK (work_kind IN ('publish','shopify'));
CREATE UNIQUE INDEX ux_import_job_shopify_preparing ON commerce.import_jobs(store_id)
    WHERE status='preparing';
