CREATE TABLE operations.shopify_privacy_key (
    id integer PRIMARY KEY CHECK(id=1),
    key_digest varchar(64) NOT NULL CHECK(key_digest ~ '^[0-9A-F]{64}$')
);
CREATE TABLE operations.shopify_privacy_locations (
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    shop_domain varchar(253) NOT NULL,
    remote_shop_id varchar(100),
    connection_id uuid,
    authorization_id uuid,
    revoked_authorization_id uuid,
    verified_at timestamptz,
    PRIMARY KEY(store_id,shop_domain),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
CREATE INDEX ix_shopify_privacy_location ON operations.shopify_privacy_locations(shop_domain,remote_shop_id);
CREATE TABLE operations.shopify_privacy_events (
    id uuid PRIMARY KEY,
    event_key varchar(64) NOT NULL UNIQUE,
    shop_tag varchar(64) NOT NULL,
    kind text NOT NULL CHECK(kind IN ('data_request','customer_redact','shop_redact','uninstalled')),
    delivery_id uuid NOT NULL,
    target_count integer NOT NULL CHECK(target_count>=0),
    closed_count integer NOT NULL DEFAULT 0 CHECK(closed_count BETWEEN 0 AND target_count),
    received_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    due_at timestamptz NOT NULL DEFAULT (clock_timestamp()+interval '30 days')
);
CREATE INDEX ix_shopify_privacy_event_retention ON operations.shopify_privacy_events(shop_tag,received_at);
-- Yeniden içe aktarmayı engelleyen kalıcı, anahtarlı özetler; ham müşteri/sipariş kimliği tutulmaz.
CREATE TABLE operations.shopify_erasure_guards (
    shop_tag varchar(64) NOT NULL,
    resource_tag varchar(64) NOT NULL,
    kind text NOT NULL CHECK(kind IN ('customer','order','installation')),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY(shop_tag,kind,resource_tag)
);
CREATE TABLE commerce.shopify_privacy_requests (
    id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    event_id uuid NOT NULL REFERENCES operations.shopify_privacy_events(id) ON DELETE CASCADE,
    kind text NOT NULL CHECK(kind IN ('data_request','customer_redact','shop_redact','uninstalled')),
    status text NOT NULL DEFAULT 'queued' CHECK(status IN ('queued','retry','ready','review','completed','superseded')),
    protected_selector text CHECK(protected_selector IS NULL OR octet_length(protected_selector)<=1048576),
    expected_connection_id uuid,
    expected_authorization_id uuid,
    verified_route boolean NOT NULL,
    resolution varchar(80),
    received_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    due_at timestamptz NOT NULL DEFAULT (clock_timestamp()+interval '30 days'),
    completed_at timestamptz,
    owner_confirmed boolean NOT NULL DEFAULT false,
    UNIQUE(id,store_id,owner_id),
    UNIQUE(event_id,store_id),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE,
    CHECK(status NOT IN ('completed','superseded') OR protected_selector IS NULL)
);
ALTER TABLE commerce.shopify_privacy_requests ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.shopify_privacy_requests FORCE ROW LEVEL SECURITY;
CREATE POLICY own_privacy_request ON commerce.shopify_privacy_requests
    USING(owner_id=current_setting('app.user_id',true)) WITH CHECK(owner_id=current_setting('app.user_id',true));
CREATE INDEX ix_shopify_privacy_request_owner ON commerce.shopify_privacy_requests(owner_id,store_id,received_at);
CREATE TABLE operations.shopify_privacy_dispatch (
    request_id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    due_at timestamptz,
    attempts integer NOT NULL DEFAULT 0 CHECK(attempts BETWEEN 0 AND 5),
    lease_id uuid,
    lease_until timestamptz,
    FOREIGN KEY(request_id,store_id,owner_id) REFERENCES commerce.shopify_privacy_requests(id,store_id,owner_id) ON DELETE CASCADE,
    CHECK((lease_id IS NULL)=(lease_until IS NULL))
);
CREATE INDEX ix_shopify_privacy_dispatch_due ON operations.shopify_privacy_dispatch(due_at) WHERE due_at IS NOT NULL;

-- Geçmişi bilinen kaynaklar korunur. Mağaza kimliği kanıtlanamayan eski kaynaklar otomatik silinmez.
DO $$
DECLARE account text; previous_owner text:=current_setting('app.user_id',true); previous_version text:=current_setting('app.import_payload_version',true);
BEGIN
PERFORM set_config('app.import_payload_version','6',true);
FOR account IN SELECT "Id" FROM accounts."AspNetUsers" LOOP
PERFORM set_config('app.user_id',account,true);
INSERT INTO operations.shopify_privacy_locations(store_id,owner_id,shop_domain,remote_shop_id,connection_id,authorization_id,verified_at)
SELECT store_id,owner_id,shop_domain,remote_shop_id,id,authorization_id,verified_at FROM commerce.store_connections WHERE owner_id=account;
INSERT INTO operations.shopify_privacy_locations(store_id,owner_id,shop_domain)
SELECT DISTINCT store_id,owner_id,shop_domain FROM commerce.shopify_order_history WHERE owner_id=account
ON CONFLICT(store_id,shop_domain) DO NOTHING;
INSERT INTO operations.shopify_privacy_locations(store_id,owner_id,shop_domain)
SELECT DISTINCT store_id,owner_id,source_meta->>'shopDomain' FROM commerce.imports
WHERE owner_id=account AND source_meta->>'kind'='shopify' AND source_meta->>'shopDomain' IS NOT NULL
ON CONFLICT(store_id,shop_domain) DO NOTHING;
INSERT INTO operations.shopify_privacy_locations(store_id,owner_id,shop_domain)
SELECT DISTINCT store_id,owner_id,coalesce(summary->'source'->>'shopDomain',fetch_spec->'source'->>'shopDomain',payload->'source'->>'shopDomain')
FROM commerce.import_jobs WHERE owner_id=account
AND coalesce(summary->'source'->>'kind',fetch_spec->'source'->>'kind',payload->'source'->>'kind')='shopify'
AND coalesce(summary->'source'->>'shopDomain',fetch_spec->'source'->>'shopDomain',payload->'source'->>'shopDomain') IS NOT NULL
ON CONFLICT(store_id,shop_domain) DO NOTHING;
END LOOP;
PERFORM set_config('app.user_id',coalesce(previous_owner,''),true);
PERFORM set_config('app.import_payload_version',coalesce(previous_version,''),true);
END $$;

ALTER TABLE commerce.import_jobs DROP CONSTRAINT job_automatic_refresh_format;
ALTER TABLE commerce.import_jobs ADD CONSTRAINT job_automatic_refresh_format CHECK (
    (auto_refresh_generation IS NULL AND processing_version IN (1,4,5,6)) OR
    (auto_refresh_generation IS NOT NULL AND processing_version IN (3,4,5,6) AND financial_version=2)
);
ALTER TABLE operations.import_dispatch DROP CONSTRAINT import_dispatch_min_reader_version_check;
ALTER TABLE operations.import_dispatch ADD CONSTRAINT import_dispatch_min_reader_version_check CHECK(min_reader_version IN (1,2,3,4,5,6));
CREATE OR REPLACE FUNCTION commerce.guard_shopify_history_writer() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.source_meta->>'kind'='shopify' AND (
        coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer<6 OR NEW.source_meta->>'historyStart' IS NULL
    ) THEN RAISE EXCEPTION 'Shopify gizlilik kuralları için güncel yazıcı gerekiyor.' USING ERRCODE='23514'; END IF;
    RETURN NEW;
END $$;
CREATE FUNCTION commerce.guard_shopify_privacy_job_writer() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF coalesce(NEW.summary->'source'->>'kind',NEW.fetch_spec->'source'->>'kind',NEW.payload->'source'->>'kind')='shopify'
       AND coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer<6 THEN
        RAISE EXCEPTION 'Silinen Shopify verisi eski işçiyle yeniden yazılamaz.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER enforce_shopify_privacy_job_writer BEFORE INSERT OR UPDATE ON commerce.import_jobs
    FOR EACH ROW EXECUTE FUNCTION commerce.guard_shopify_privacy_job_writer();

-- Mağaza silinince kuyruk sayacı açık hedef bırakmaz.
CREATE FUNCTION commerce.close_deleted_privacy_target() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.status NOT IN ('completed','superseded') THEN
        UPDATE operations.shopify_privacy_events SET closed_count=closed_count+1 WHERE id=OLD.event_id;
    END IF;
    RETURN OLD;
END $$;
CREATE TRIGGER close_deleted_privacy_target BEFORE DELETE ON commerce.shopify_privacy_requests
    FOR EACH ROW EXECUTE FUNCTION commerce.close_deleted_privacy_target();
