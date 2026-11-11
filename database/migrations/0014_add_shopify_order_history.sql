-- Rapor kopyalarının temizlenmesi mağazanın biriken siparişlerini silemez.
CREATE TABLE commerce.shopify_order_history (
    store_id uuid NOT NULL,
    owner_id text NOT NULL,
    shop_domain varchar(253) NOT NULL,
    order_number varchar(80) NOT NULL,
    lines jsonb NOT NULL CHECK (jsonb_typeof(lines)='array' AND jsonb_array_length(lines) BETWEEN 1 AND 10000 AND octet_length(lines::text)<=8388608),
    coverage_start timestamptz NOT NULL,
    observed_until timestamptz NOT NULL CHECK (observed_until>coverage_start),
    PRIMARY KEY(store_id,shop_domain,order_number),
    FOREIGN KEY(store_id,owner_id) REFERENCES commerce.stores(id,owner_id) ON DELETE CASCADE
);
CREATE INDEX ix_shopify_history_owner ON commerce.shopify_order_history(owner_id,store_id,shop_domain);
ALTER TABLE commerce.shopify_order_history ENABLE ROW LEVEL SECURITY;
ALTER TABLE commerce.shopify_order_history FORCE ROW LEVEL SECURITY;
CREATE POLICY own_shopify_history ON commerce.shopify_order_history
    USING(owner_id=current_setting('app.user_id',true)) WITH CHECK(owner_id=current_setting('app.user_id',true));

-- Elde kalan kopyalarda her siparişin son doğrulanmış hali korunur.
-- Daha önce temizlenen kopyalar veya hiç alınmamış geçmiş tahmin edilmez.
DO $$
DECLARE account text; previous_owner text := current_setting('app.user_id',true); previous_version text := current_setting('app.import_payload_version',true);
BEGIN
PERFORM set_config('app.import_payload_version','4',true);
FOR account IN SELECT "Id" FROM accounts."AspNetUsers" LOOP
PERFORM set_config('app.user_id',account,true);
WITH observations AS (
    SELECT i.store_id,i.owner_id,i.source_meta->>'shopDomain' AS shop_domain,l.order_number,
        (i.source_meta->>'windowStart')::timestamptz AS coverage_start,
        (i.source_meta->>'windowEnd')::timestamptz AS observed_until,i.created_at,i.id,
        jsonb_agg(jsonb_build_object(
            'orderNumber',l.order_number,'lineNumber',l.line_number,'orderedAt',l.ordered_at,
            'customerCode',l.customer_code,'sku',l.sku,'productName',l.product_name,'quantity',l.quantity,
            'unitPrice',l.unit_price,'discountAmount',l.discount_amount,'status',l.status,'refundAmount',l.refund_amount,
            'taxes',CASE WHEN l.tax_amount IS NULL THEN NULL ELSE jsonb_build_object(
                'amount',l.tax_amount,'refundedAmount',l.refunded_tax_amount,'includedInPrice',l.taxes_included) END
        ) ORDER BY l.line_number) AS lines
    FROM commerce.imports i JOIN commerce.sales_lines l ON l.import_id=i.id AND l.store_id=i.store_id AND l.owner_id=i.owner_id
    WHERE i.source_meta->>'kind'='shopify'
    GROUP BY i.id,i.store_id,i.owner_id,i.source_meta,l.order_number
), ranked AS (
    SELECT *,min(coverage_start) OVER(PARTITION BY store_id,shop_domain) AS first_coverage,
        row_number() OVER(PARTITION BY store_id,shop_domain,order_number ORDER BY observed_until DESC,created_at DESC,id DESC) AS rank
    FROM observations
)
INSERT INTO commerce.shopify_order_history(store_id,owner_id,shop_domain,order_number,lines,coverage_start,observed_until)
SELECT store_id,owner_id,shop_domain,order_number,lines,first_coverage,observed_until FROM ranked WHERE rank=1;
-- Önceki onay kayan 30 günlük rapor içindi. Yeni kapsam için yeniden onay gerekir.
UPDATE commerce.automatic_refresh SET enabled=false,generation=gen_random_uuid(),error_code='history_upgrade'
    WHERE owner_id=account AND enabled;
UPDATE operations.shopify_shop_claims SET refresh_due_at=NULL WHERE owner_id=account;
UPDATE commerce.import_jobs SET status='cancelled',payload=NULL,fetch_spec=NULL,error_code='automatic_stopped',updated_at=clock_timestamp()
    WHERE owner_id=account AND auto_refresh_generation IS NOT NULL AND status IN ('preparing','queued');
UPDATE commerce.import_jobs SET status='cancelled',payload=NULL,fetch_spec=NULL,error_code='history_upgrade',updated_at=clock_timestamp()
    WHERE owner_id=account AND status IN ('preparing','ready','queued')
      AND (fetch_spec IS NOT NULL OR summary->'source'->>'kind'='shopify');
UPDATE operations.import_dispatch d SET due_at=NULL,lease_id=NULL,lease_until=NULL,cleaned_at=clock_timestamp()
    FROM commerce.import_jobs j WHERE j.id=d.job_id AND j.owner_id=account AND j.status='cancelled' AND (j.auto_refresh_generation IS NOT NULL OR j.error_code='history_upgrade');
END LOOP;
PERFORM set_config('app.user_id',coalesce(previous_owner,''),true);
PERFORM set_config('app.import_payload_version',coalesce(previous_version,''),true);
END $$;

ALTER TABLE commerce.import_jobs DROP CONSTRAINT job_automatic_refresh_format;
ALTER TABLE commerce.import_jobs ADD CONSTRAINT job_automatic_refresh_format CHECK (
    (auto_refresh_generation IS NULL AND processing_version IN (1,4)) OR
    (auto_refresh_generation IS NOT NULL AND processing_version IN (3,4) AND financial_version=2)
);
ALTER TABLE operations.import_dispatch DROP CONSTRAINT import_dispatch_min_reader_version_check;
ALTER TABLE operations.import_dispatch ADD CONSTRAINT import_dispatch_min_reader_version_check CHECK(min_reader_version IN (1,2,3,4));

-- Eski API biriken raporu yalnızca son aktarım gibi okuyup eksik toplam gösteremez.
CREATE POLICY import_history_format ON commerce.imports AS RESTRICTIVE
    USING (source_meta->>'historyStart' IS NULL OR coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer>=4)
    WITH CHECK (source_meta->>'historyStart' IS NULL OR coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer>=4);

-- Eski işçiler biriken geçmişi güncellemeden yeni Shopify raporu yayımlayamaz.
CREATE FUNCTION commerce.guard_shopify_history_writer() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.source_meta->>'kind'='shopify' AND (
        coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer<4
        OR NEW.source_meta->>'historyStart' IS NULL
    ) THEN
        RAISE EXCEPTION 'Shopify geçmişi için güncel yazıcı gerekiyor.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER enforce_shopify_history_writer BEFORE INSERT ON commerce.imports
    FOR EACH ROW EXECUTE FUNCTION commerce.guard_shopify_history_writer();
