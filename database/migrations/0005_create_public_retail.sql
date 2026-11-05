-- Public historical UCI data is isolated from the existing TRY analytics schema.
CREATE SCHEMA retail;

CREATE TABLE retail.dataset (
    dataset_id text PRIMARY KEY CHECK (dataset_id = 'uci-online-retail'),
    source_sha256 text NOT NULL CHECK (length(source_sha256) = 64),
    rules_version text NOT NULL,
    imported_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
    metadata jsonb NOT NULL
);

CREATE TABLE retail.lines (
    source_row integer PRIMARY KEY CHECK (source_row >= 2),
    invoice_no text NOT NULL,
    stock_code text NOT NULL,
    description text,
    quantity integer NOT NULL,
    invoice_date timestamp without time zone NOT NULL,
    unit_price numeric(18, 4) NOT NULL,
    customer_id text,
    country text NOT NULL,
    classification text NOT NULL CHECK (classification IN
        ('sale', 'credit', 'duplicate', 'adjustment', 'non_revenue', 'non_merchandise'))
);

CREATE INDEX ix_retail_lines_date ON retail.lines(invoice_date)
    WHERE classification IN ('sale', 'credit');
CREATE INDEX ix_retail_lines_customer ON retail.lines(customer_id, invoice_date)
    WHERE classification = 'sale' AND customer_id IS NOT NULL;

CREATE TABLE retail.report_snapshots (
    period text PRIMARY KEY,
    report jsonb NOT NULL
);

CREATE VIEW retail.eligible_lines AS
SELECT *, round(quantity::numeric * unit_price, 2) AS amount
FROM retail.lines WHERE classification IN ('sale', 'credit');
