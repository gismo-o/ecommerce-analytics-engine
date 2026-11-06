CREATE SCHEMA operations;
REVOKE ALL ON SCHEMA operations FROM PUBLIC;

CREATE TABLE commerce.import_jobs (
    id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    status text NOT NULL DEFAULT 'ready' CHECK (status IN ('ready','queued','succeeded','failed','cancelled','expired')),
    base_version bigint NOT NULL CHECK (base_version>=0),
    content_sha256 varchar(64) NOT NULL CHECK (content_sha256 ~ '^[0-9A-F]{64}$'),
    request_sha256 varchar(64) NOT NULL CHECK (request_sha256 ~ '^[0-9A-F]{64}$'),
    summary jsonb NOT NULL CHECK (jsonb_typeof(summary)='object' AND octet_length(summary::text)<=8192),
    payload jsonb CHECK (payload IS NULL OR (jsonb_typeof(payload)='object' AND jsonb_typeof(payload->'lines')='array' AND octet_length(payload::text)<=8388608)),
    has_mapping boolean NOT NULL,
    remember_mapping boolean NOT NULL DEFAULT false,
    result jsonb CHECK (result IS NULL OR jsonb_typeof(result)='object'),
    error_code varchar(40),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at timestamptz NOT NULL DEFAULT (clock_timestamp()+interval '24 hours'),
    confirmed_at timestamptz,
    UNIQUE(id,store_id,owner_id),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE,
    CHECK (status NOT IN ('ready','queued') OR payload IS NOT NULL),
    CHECK (status<>'succeeded' OR (result IS NOT NULL AND payload IS NULL))
);
CREATE UNIQUE INDEX ux_import_job_active_request ON commerce.import_jobs(store_id,request_sha256)
    WHERE status IN ('ready','queued');
CREATE INDEX ix_import_job_owner_store ON commerce.import_jobs(owner_id,store_id,created_at DESC);
ALTER TABLE commerce.import_jobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.import_jobs FORCE ROW LEVEL SECURITY;
CREATE POLICY own_import_job ON commerce.import_jobs
    USING (owner_id=current_setting('app.user_id',true))
    WITH CHECK (owner_id=current_setting('app.user_id',true));

-- İşçiler bu tabloda yalnızca iş kimliklerini ve kiralama bilgisini görür.
-- Satışlar, özetler ve eşlemeler sahiplik korumalı commerce.import_jobs tablosundadır.
CREATE TABLE operations.import_dispatch (
    job_id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    created_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    due_at timestamptz,
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts BETWEEN 0 AND 5),
    lease_id uuid,
    lease_until timestamptz,
    cleaned_at timestamptz,
    FOREIGN KEY(job_id,store_id,owner_id) REFERENCES commerce.import_jobs(id,store_id,owner_id) ON DELETE CASCADE,
    CHECK ((lease_id IS NULL)=(lease_until IS NULL))
);
CREATE INDEX ix_import_dispatch_due ON operations.import_dispatch(due_at,created_at) WHERE due_at IS NOT NULL;
CREATE INDEX ix_import_dispatch_expiry ON operations.import_dispatch(expires_at) WHERE cleaned_at IS NULL;
CREATE INDEX ix_import_dispatch_retention ON operations.import_dispatch(created_at);
