-- Hesap bazlı SaaS abonelik ve plan/kota tablosu.
-- FORCE RLS ile her kullanıcı yalnızca kendi abonelik kaydını görür.
CREATE TABLE commerce.account_subscriptions (
    owner_id text PRIMARY KEY,
    plan_code text NOT NULL DEFAULT 'free' CHECK (plan_code IN ('free', 'pro', 'business')),
    status text NOT NULL DEFAULT 'active' CHECK (status IN ('active', 'trialing', 'past_due', 'cancelled')),
    provider text CHECK (provider IS NULL OR provider IN ('paddle', 'lemonsqueezy', 'iyzico', 'shopify_billing', 'manual')),
    external_customer_id varchar(128),
    external_subscription_id varchar(128),
    current_period_end timestamptz,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

ALTER TABLE commerce.account_subscriptions ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.account_subscriptions FORCE ROW LEVEL SECURITY;

CREATE POLICY own_account_subscription ON commerce.account_subscriptions
    USING (owner_id = current_setting('app.user_id', true))
    WITH CHECK (owner_id = current_setting('app.user_id', true));
