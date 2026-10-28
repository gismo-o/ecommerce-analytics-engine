-- Issue #40. Transaction management belongs to DbUp.
-- Same daily calculation as benchmark SQL 0014; metadata starts uninitialized.
CREATE MATERIALIZED VIEW analytics.mv_daily_revenue AS
WITH order_totals AS (
    SELECT
        o.order_id,
        (o.completed_at AT TIME ZONE 'Europe/Istanbul')::date AS sale_date,
        SUM(oi.quantity * oi.unit_price - oi.discount_amount) AS revenue
    FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
    WHERE o.status = 'completed'
    GROUP BY o.order_id, o.completed_at
)
SELECT
    sale_date,
    SUM(revenue) AS revenue,
    COUNT(*) AS order_count
FROM order_totals
GROUP BY sale_date
WITH NO DATA;

CREATE UNIQUE INDEX ux_mv_daily_revenue_sale_date
    ON analytics.mv_daily_revenue (sale_date);

CREATE TABLE analytics.revenue_summary_state (
    state_id smallint NOT NULL DEFAULT 1,
    snapshot_version bigint NOT NULL DEFAULT 0,
    refresh_started_at timestamptz,
    refreshed_at timestamptz,
    CONSTRAINT pk_revenue_summary_state PRIMARY KEY (state_id),
    CONSTRAINT ck_revenue_summary_state_singleton CHECK (state_id = 1),
    CONSTRAINT ck_revenue_summary_state_version CHECK (snapshot_version >= 0),
    CONSTRAINT ck_revenue_summary_state_consistent CHECK (
        (
            snapshot_version = 0
            AND refresh_started_at IS NULL
            AND refreshed_at IS NULL
        )
        OR (
            snapshot_version > 0
            AND refresh_started_at IS NOT NULL
            AND refreshed_at IS NOT NULL
            AND refreshed_at >= refresh_started_at
        )
    )
);

INSERT INTO analytics.revenue_summary_state (state_id) VALUES (1);
