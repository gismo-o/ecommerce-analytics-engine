-- Hepsiburada ve Etsy platformlarını commerce.store_connections kısıtlarına ekler; FORCE RLS korunur.
ALTER TABLE commerce.store_connections DROP CONSTRAINT IF EXISTS store_connections_provider_check;
ALTER TABLE commerce.store_connections DROP CONSTRAINT IF EXISTS store_connections_shop_domain_check;

ALTER TABLE commerce.store_connections
    ADD CONSTRAINT store_connections_provider_check
    CHECK (provider IN ('shopify', 'trendyol', 'woocommerce', 'ikas', 'hepsiburada', 'etsy'));

ALTER TABLE commerce.store_connections
    ADD CONSTRAINT store_connections_shop_domain_check
    CHECK (
        (provider = 'shopify' AND shop_domain ~ '^[a-z0-9][a-z0-9-]{0,62}\.myshopify\.com$') OR
        (provider = 'trendyol' AND shop_domain ~ '^trendyol:[0-9]{1,20}$') OR
        (provider = 'hepsiburada' AND shop_domain ~ '^hepsiburada:[a-z0-9-]{4,64}$') OR
        (provider = 'etsy' AND shop_domain ~ '^etsy:[0-9]{1,20}$') OR
        (provider IN ('woocommerce', 'ikas') AND length(btrim(shop_domain)) BETWEEN 3 AND 253)
    );
