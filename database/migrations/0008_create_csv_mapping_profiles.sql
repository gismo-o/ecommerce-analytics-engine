CREATE TABLE commerce.import_mapping_profiles (
    id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    name varchar(60) NOT NULL CHECK (length(btrim(name)) > 0),
    settings jsonb NOT NULL CHECK (jsonb_typeof(settings) = 'object' AND length(settings::text) <= 16000 AND coalesce(settings->>'version' = '1', false)),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    FOREIGN KEY (store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
CREATE UNIQUE INDEX ux_import_mapping_profile_name ON commerce.import_mapping_profiles(store_id,lower(name));
CREATE INDEX ix_import_mapping_profile_owner ON commerce.import_mapping_profiles(owner_id,store_id);
ALTER TABLE commerce.import_mapping_profiles ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.import_mapping_profiles FORCE ROW LEVEL SECURITY;
CREATE POLICY own_mapping_profile ON commerce.import_mapping_profiles
    USING (owner_id=current_setting('app.user_id',true))
    WITH CHECK (owner_id=current_setting('app.user_id',true));
