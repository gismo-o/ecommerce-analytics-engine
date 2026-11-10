CREATE TABLE commerce.store_connections (
    id uuid PRIMARY KEY,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    provider text NOT NULL CHECK (provider='shopify'),
    shop_domain varchar(253) NOT NULL CHECK (shop_domain ~ '^[a-z0-9][a-z0-9-]{0,62}\.myshopify\.com$'),
    status text NOT NULL CHECK (status IN ('connecting','connected','reconnect_required','disconnected')),
    authorization_id uuid,
    remote_shop_id varchar(100),
    shop_name varchar(200),
    currency varchar(3),
    time_zone varchar(100),
    scopes jsonb NOT NULL DEFAULT '[]' CHECK (jsonb_typeof(scopes)='array' AND octet_length(scopes::text)<=8192),
    protected_credentials text CHECK (protected_credentials IS NULL OR octet_length(protected_credentials)<=16384),
    access_expires_at timestamptz,
    refresh_expires_at timestamptz,
    version bigint NOT NULL DEFAULT 1 CHECK (version>0),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    verified_at timestamptz,
    UNIQUE(store_id,provider),
    UNIQUE(id,store_id,owner_id),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE,
    CHECK ((status='connected')=(protected_credentials IS NOT NULL)),
    CHECK (status<>'connected' OR (remote_shop_id IS NOT NULL AND access_expires_at IS NOT NULL AND refresh_expires_at IS NOT NULL))
);
ALTER TABLE commerce.store_connections ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.store_connections FORCE ROW LEVEL SECURITY;
CREATE POLICY own_store_connection ON commerce.store_connections
    USING (owner_id=current_setting('app.user_id',true)) WITH CHECK (owner_id=current_setting('app.user_id',true));

CREATE TABLE commerce.connection_authorizations (
    id uuid PRIMARY KEY,
    store_id uuid NOT NULL UNIQUE,
    owner_id text NOT NULL,
    shop_domain varchar(253) NOT NULL,
    state_hash varchar(64) NOT NULL CHECK (state_hash ~ '^[0-9A-F]{64}$'),
    security_stamp_hash varchar(64) NOT NULL,
    browser_hash varchar(64) NOT NULL CHECK (browser_hash ~ '^[0-9A-F]{64}$'),
    expires_at timestamptz NOT NULL DEFAULT (clock_timestamp()+interval '10 minutes'),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
ALTER TABLE commerce.connection_authorizations ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.connection_authorizations FORCE ROW LEVEL SECURITY;
CREATE POLICY own_connection_authorization ON commerce.connection_authorizations
    USING (owner_id=current_setting('app.user_id',true)) WITH CHECK (owner_id=current_setting('app.user_id',true));

-- Bu kayıt aynı Shopify mağazasının iki hesapta ayrı token ailesi oluşturmasını önler.
-- Erişim anahtarları veya mağaza satışları içermez.
CREATE TABLE operations.shopify_shop_claims (
    shop_domain varchar(253) PRIMARY KEY,
    connection_id uuid NOT NULL UNIQUE,
    remote_shop_id varchar(100) UNIQUE,
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    claim_until timestamptz,
    acquiring_until timestamptz,
    cleanup_at timestamptz,
    FOREIGN KEY(connection_id,store_id,owner_id) REFERENCES commerce.store_connections(id,store_id,owner_id) ON DELETE CASCADE
);
CREATE INDEX ix_shopify_claim_cleanup ON operations.shopify_shop_claims(cleanup_at) WHERE cleanup_at IS NOT NULL;
