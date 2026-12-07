-- Birden fazla e-ticaret platformu (Shopify, Trendyol, WooCommerce, ikas) için
-- commerce.store_connections kısıtlarını genişletir; FORCE RLS korunur.
ALTER TABLE commerce.store_connections DROP CONSTRAINT IF EXISTS store_connections_provider_check;
ALTER TABLE commerce.store_connections DROP CONSTRAINT IF EXISTS store_connections_shop_domain_check;
ALTER TABLE commerce.store_connections DROP CONSTRAINT IF EXISTS store_connections_check1;

ALTER TABLE commerce.store_connections
    ADD CONSTRAINT store_connections_provider_check
    CHECK (provider IN ('shopify', 'trendyol', 'woocommerce', 'ikas'));

ALTER TABLE commerce.store_connections
    ADD CONSTRAINT store_connections_shop_domain_check
    CHECK (
        (provider = 'shopify' AND shop_domain ~ '^[a-z0-9][a-z0-9-]{0,62}\.myshopify\.com$') OR
        (provider = 'trendyol' AND shop_domain ~ '^trendyol:[0-9]{1,20}$') OR
        (provider IN ('woocommerce', 'ikas') AND length(btrim(shop_domain)) BETWEEN 3 AND 253)
    );

ALTER TABLE commerce.store_connections
    ADD CONSTRAINT store_connections_connected_requirements_check
    CHECK (
        status <> 'connected' OR (
            remote_shop_id IS NOT NULL AND (
                provider <> 'shopify' OR (access_expires_at IS NOT NULL AND refresh_expires_at IS NOT NULL)
            )
        )
    );
