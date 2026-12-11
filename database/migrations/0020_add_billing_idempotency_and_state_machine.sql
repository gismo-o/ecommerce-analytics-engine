-- Ödeme niyetleri (payment_intents), istemci Idempotency-Key kayıtları,
-- webhook olay tekilleştirme (billing_webhook_events) ve abonelik durum makinesi sütunları.

CREATE TABLE commerce.idempotency_keys (
    owner_id text NOT NULL,
    idempotency_key varchar(128) NOT NULL,
    endpoint varchar(100) NOT NULL,
    request_hash char(64) NOT NULL,
    status text NOT NULL DEFAULT 'in_progress'
        CHECK (status IN ('in_progress', 'completed', 'failed')),
    response_status int,
    response_body jsonb,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at timestamptz NOT NULL,
    PRIMARY KEY (owner_id, idempotency_key)
);

CREATE INDEX ix_idempotency_keys_expires_at
    ON commerce.idempotency_keys (expires_at);

ALTER TABLE commerce.idempotency_keys ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.idempotency_keys FORCE ROW LEVEL SECURITY;

CREATE POLICY own_idempotency_keys ON commerce.idempotency_keys
    USING (owner_id = current_setting('app.user_id', true))
    WITH CHECK (owner_id = current_setting('app.user_id', true));

CREATE TABLE commerce.payment_intents (
    id uuid PRIMARY KEY,
    owner_id text NOT NULL,
    idempotency_key varchar(128) NOT NULL,
    plan_code text NOT NULL CHECK (plan_code IN ('pro', 'business')),
    amount_minor bigint NOT NULL CHECK (amount_minor > 0),
    currency char(3) NOT NULL CHECK (currency ~ '^[A-Z]{3}$'),
    status text NOT NULL DEFAULT 'created'
        CHECK (status IN ('created', 'pending', 'processing', 'succeeded', 'failed', 'cancelled', 'expired')),
    provider text NOT NULL DEFAULT 'paddle'
        CHECK (provider IN ('paddle', 'lemonsqueezy', 'iyzico', 'shopify_billing', 'manual')),
    external_checkout_url text,
    external_transaction_id varchar(128),
    failure_reason text,
    version int NOT NULL DEFAULT 1 CHECK (version >= 1),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at timestamptz NOT NULL,
    CONSTRAINT uq_payment_intents_owner_idempotency UNIQUE (owner_id, idempotency_key)
);

CREATE INDEX ix_payment_intents_owner_status
    ON commerce.payment_intents (owner_id, status, created_at DESC);

ALTER TABLE commerce.payment_intents ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.payment_intents FORCE ROW LEVEL SECURITY;

CREATE POLICY own_payment_intents ON commerce.payment_intents
    USING (owner_id = current_setting('app.user_id', true))
    WITH CHECK (owner_id = current_setting('app.user_id', true));

-- Webhook sağlayıcı bildirimlerinin event_id bazlı kalıcı tekilleştirme ve denetim kaydı.
CREATE TABLE commerce.billing_webhook_events (
    provider text NOT NULL CHECK (provider IN ('paddle', 'lemonsqueezy', 'iyzico', 'shopify_billing')),
    event_id varchar(128) NOT NULL,
    event_type varchar(80) NOT NULL,
    owner_id text,
    occurred_at timestamptz NOT NULL,
    payload_hash char(64) NOT NULL,
    outcome text NOT NULL
        CHECK (outcome IN ('processed', 'ignored_out_of_order', 'ignored_invalid_transition', 'ignored_unhandled')),
    received_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (provider, event_id)
);

CREATE INDEX ix_billing_webhook_events_owner_occurred
    ON commerce.billing_webhook_events (owner_id, occurred_at DESC);

ALTER TABLE commerce.account_subscriptions
    ADD COLUMN IF NOT EXISTS last_event_occurred_at timestamptz,
    ADD COLUMN IF NOT EXISTS version int NOT NULL DEFAULT 1 CHECK (version >= 1);
