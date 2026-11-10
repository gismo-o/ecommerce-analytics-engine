CREATE TABLE commerce.automatic_refresh (
    store_id uuid PRIMARY KEY,
    owner_id text NOT NULL,
    enabled boolean NOT NULL DEFAULT false,
    generation uuid NOT NULL,
    connection_id uuid,
    authorization_id uuid,
    shop_domain varchar(253),
    enabled_at timestamptz,
    last_succeeded_at timestamptz,
    error_code varchar(40),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE,
    CHECK (NOT enabled OR (connection_id IS NOT NULL AND authorization_id IS NOT NULL AND shop_domain IS NOT NULL AND enabled_at IS NOT NULL))
);
ALTER TABLE commerce.automatic_refresh ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.automatic_refresh FORCE ROW LEVEL SECURITY;
CREATE POLICY own_automatic_refresh ON commerce.automatic_refresh
    USING(owner_id=current_setting('app.user_id',true)) WITH CHECK(owner_id=current_setting('app.user_id',true));

-- Küresel tarama yalnızca kimlikleri ve zamanı görür. Özel ayar commerce içindedir.
ALTER TABLE operations.shopify_shop_claims ADD COLUMN refresh_due_at timestamptz;
CREATE INDEX ix_shopify_refresh_due ON operations.shopify_shop_claims(refresh_due_at) WHERE refresh_due_at IS NOT NULL;
ALTER TABLE commerce.import_jobs ADD COLUMN auto_refresh_generation uuid,
    ADD COLUMN processing_version smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT job_automatic_refresh_format CHECK (
        (auto_refresh_generation IS NULL AND processing_version=1) OR
        (auto_refresh_generation IS NOT NULL AND processing_version=3 AND financial_version=2)
    );
ALTER TABLE commerce.imports ADD COLUMN auto_refresh_generation uuid;
ALTER TABLE operations.import_dispatch DROP CONSTRAINT import_dispatch_min_reader_version_check;
ALTER TABLE operations.import_dispatch ADD CONSTRAINT import_dispatch_min_reader_version_check CHECK(min_reader_version IN (1,2,3));
CREATE POLICY job_processing_format ON commerce.import_jobs AS RESTRICTIVE
    USING(processing_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer)
    WITH CHECK(processing_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer);

-- Eski bir yazıcı, yeni işin sürekli güncelleme onayını atlayamaz.
CREATE FUNCTION commerce.guard_automatic_refresh_publish() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE expected uuid;
BEGIN
    SELECT auto_refresh_generation INTO expected FROM commerce.import_jobs
      WHERE id=NEW.preview_id AND store_id=NEW.store_id AND owner_id=NEW.owner_id;
    IF expected IS DISTINCT FROM NEW.auto_refresh_generation THEN
        RAISE EXCEPTION 'Aktarımın otomatik güncelleme onayı uyuşmuyor.' USING ERRCODE='23514';
    END IF;
    IF expected IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM commerce.automatic_refresh r JOIN commerce.store_connections c
          ON c.id=r.connection_id AND c.store_id=r.store_id AND c.owner_id=r.owner_id
        WHERE r.store_id=NEW.store_id AND r.owner_id=NEW.owner_id AND r.enabled AND r.generation=expected
          AND c.authorization_id=r.authorization_id AND c.status='connected' AND c.refresh_expires_at>clock_timestamp()
    ) THEN
        RAISE EXCEPTION 'Otomatik güncelleme onayı artık geçerli değil.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER enforce_automatic_refresh_publish BEFORE INSERT ON commerce.imports
    FOR EACH ROW EXECUTE FUNCTION commerce.guard_automatic_refresh_publish();
