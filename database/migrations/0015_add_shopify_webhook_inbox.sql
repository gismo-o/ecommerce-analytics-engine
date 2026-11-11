CREATE TABLE commerce.shopify_webhook_state (
    store_id uuid PRIMARY KEY,
    owner_id text NOT NULL,
    connection_id uuid NOT NULL,
    authorization_id uuid NOT NULL,
    consent_generation uuid NOT NULL,
    enabled boolean NOT NULL DEFAULT false,
    version bigint NOT NULL DEFAULT 0 CHECK(version>=0),
    applied_version bigint NOT NULL DEFAULT 0 CHECK(applied_version>=0 AND applied_version<=version),
    last_received_at timestamptz,
    last_applied_at timestamptz,
    last_dispatched_at timestamptz,
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
CREATE TABLE commerce.shopify_webhook_receipts (
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    authorization_id uuid NOT NULL,
    fingerprint varchar(64) NOT NULL CHECK(fingerprint ~ '^[0-9A-F]{64}$'),
    delivery_id uuid NOT NULL,
    topic text NOT NULL CHECK(topic IN ('orders/create','orders/updated','orders/paid','orders/cancelled','refunds/create')),
    received_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(store_id,authorization_id,fingerprint),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
CREATE INDEX ix_shopify_webhook_retention ON commerce.shopify_webhook_receipts(owner_id,store_id,received_at);
ALTER TABLE commerce.shopify_webhook_state ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.shopify_webhook_state FORCE ROW LEVEL SECURITY;
ALTER TABLE commerce.shopify_webhook_receipts ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.shopify_webhook_receipts FORCE ROW LEVEL SECURITY;
CREATE POLICY own_webhook_state ON commerce.shopify_webhook_state
    USING(owner_id=current_setting('app.user_id',true)) WITH CHECK(owner_id=current_setting('app.user_id',true));
CREATE POLICY own_webhook_receipt ON commerce.shopify_webhook_receipts
    USING(owner_id=current_setting('app.user_id',true)) WITH CHECK(owner_id=current_setting('app.user_id',true));

ALTER TABLE commerce.import_jobs ADD COLUMN webhook_version bigint NOT NULL DEFAULT 0 CHECK(webhook_version>=0);
ALTER TABLE commerce.import_jobs DROP CONSTRAINT job_automatic_refresh_format;
ALTER TABLE commerce.import_jobs ADD CONSTRAINT job_automatic_refresh_format CHECK (
    (auto_refresh_generation IS NULL AND processing_version IN (1,4,5)) OR
    (auto_refresh_generation IS NOT NULL AND processing_version IN (3,4,5) AND financial_version=2)
);
ALTER TABLE operations.import_dispatch DROP CONSTRAINT import_dispatch_min_reader_version_check;
ALTER TABLE operations.import_dispatch ADD CONSTRAINT import_dispatch_min_reader_version_check CHECK(min_reader_version IN (1,2,3,4,5));

-- Eski yayımlayıcı yeni bildirim sırasını onaylamadan sonraki kontrolü erteleyemez.
CREATE OR REPLACE FUNCTION commerce.guard_shopify_history_writer() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.source_meta->>'kind'='shopify' AND (
        coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer<5
        OR NEW.source_meta->>'historyStart' IS NULL
    ) THEN
        RAISE EXCEPTION 'Shopify bildirimleri için güncel yazıcı gerekiyor.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
