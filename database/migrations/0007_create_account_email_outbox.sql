-- DbUp owns transactions; no email delivery occurs inside a database transaction.
CREATE TABLE accounts.email_outbox (
    id uuid PRIMARY KEY,
    user_id text NOT NULL REFERENCES accounts."AspNetUsers"("Id") ON DELETE CASCADE,
    kind text NOT NULL CHECK (kind IN ('confirm','reset','changed')),
    protected_payload text,
    status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','sent','dead','expired')),
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at timestamptz NOT NULL,
    available_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts BETWEEN 0 AND 8),
    lease_id uuid,
    locked_until timestamptz,
    sent_at timestamptz,
    last_error_code varchar(80),
    CHECK ((status='pending' AND protected_payload IS NOT NULL) OR
           (status<>'pending' AND protected_payload IS NULL))
);
CREATE INDEX ix_account_mail_ready ON accounts.email_outbox(available_at,created_at)
    WHERE status='pending';
CREATE INDEX ix_account_mail_recipient ON accounts.email_outbox(user_id,created_at DESC);
