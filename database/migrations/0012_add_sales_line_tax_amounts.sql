-- NULL, önceki dosya ve aktarım kayıtlarında verginin bilinmediğini korur.
ALTER TABLE commerce.sales_lines
    ADD COLUMN tax_amount numeric(18,2),
    ADD COLUMN refunded_tax_amount numeric(18,2),
    ADD COLUMN taxes_included boolean;
ALTER TABLE commerce.sales_lines ADD CONSTRAINT sales_line_tax_details CHECK (
    (tax_amount IS NULL AND refunded_tax_amount IS NULL AND taxes_included IS NULL)
    OR (tax_amount IS NOT NULL AND refunded_tax_amount IS NOT NULL AND taxes_included IS NOT NULL
        AND tax_amount BETWEEN 0 AND 1000000000000
        AND refunded_tax_amount BETWEEN 0 AND tax_amount)
);
ALTER TABLE commerce.sales_lines ADD CONSTRAINT sales_line_included_tax_bound CHECK (
    tax_amount IS NULL OR NOT taxes_included OR tax_amount<=quantity*unit_price-discount_amount
);
ALTER TABLE commerce.sales_lines ADD CONSTRAINT sales_line_tax_exclusive_refund_bound CHECK (
    tax_amount IS NULL OR refund_amount<=quantity*unit_price-discount_amount-CASE WHEN taxes_included THEN tax_amount ELSE 0 END
);
ALTER TABLE commerce.sales_lines ADD CONSTRAINT sales_line_paid_refunded_tax CHECK (
    status='paid' OR coalesce(refunded_tax_amount,0)=0
);

-- Eski uygulamalar yeni para biçimini sessizce yorumlayamaz.
ALTER TABLE commerce.imports ADD COLUMN financial_version smallint NOT NULL DEFAULT 1 CHECK(financial_version IN (1,2));
ALTER TABLE commerce.import_jobs ADD COLUMN financial_version smallint NOT NULL DEFAULT 1 CHECK(financial_version IN (1,2));
ALTER TABLE operations.import_dispatch ADD COLUMN min_reader_version smallint NOT NULL DEFAULT 1 CHECK(min_reader_version IN (1,2));
CREATE POLICY import_financial_format ON commerce.imports AS RESTRICTIVE
    USING(financial_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer)
    WITH CHECK(financial_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer);
CREATE POLICY job_financial_format ON commerce.import_jobs AS RESTRICTIVE
    USING(financial_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer)
    WITH CHECK(financial_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer);
CREATE POLICY line_financial_format ON commerce.sales_lines AS RESTRICTIVE
    USING(EXISTS(SELECT 1 FROM commerce.imports i WHERE i.id=import_id AND i.store_id=sales_lines.store_id AND i.owner_id=sales_lines.owner_id))
    WITH CHECK(EXISTS(SELECT 1 FROM commerce.imports i WHERE i.id=import_id AND i.store_id=sales_lines.store_id AND i.owner_id=sales_lines.owner_id));
ALTER TABLE operations.import_dispatch ENABLE ROW LEVEL SECURITY;
ALTER TABLE operations.import_dispatch FORCE ROW LEVEL SECURITY;
CREATE POLICY dispatch_reader_format ON operations.import_dispatch
    USING(min_reader_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer)
    WITH CHECK(min_reader_version<=coalesce(nullif(current_setting('app.import_payload_version',true),''),'1')::integer);

CREATE FUNCTION commerce.guard_import_financial_format() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE expected smallint;
BEGIN
    SELECT financial_version INTO expected FROM commerce.import_jobs
    WHERE id=NEW.preview_id AND store_id=NEW.store_id AND owner_id=NEW.owner_id;
    IF coalesce(expected,1)>NEW.financial_version THEN
        RAISE EXCEPTION 'Aktarımın para biçimi bu yazıcı tarafından desteklenmiyor.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER enforce_import_financial_format BEFORE INSERT OR UPDATE ON commerce.imports
    FOR EACH ROW EXECUTE FUNCTION commerce.guard_import_financial_format();
CREATE FUNCTION commerce.guard_line_financial_format() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE expected smallint;
BEGIN
    SELECT financial_version INTO expected FROM commerce.imports
    WHERE id=NEW.import_id AND store_id=NEW.store_id AND owner_id=NEW.owner_id;
    IF (expected=2 AND NEW.tax_amount IS NULL) OR (expected=1 AND NEW.tax_amount IS NOT NULL) THEN
        RAISE EXCEPTION 'Satırın vergi bilgisi aktarımın para biçimiyle uyuşmuyor.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER enforce_line_financial_format BEFORE INSERT OR UPDATE ON commerce.sales_lines
    FOR EACH ROW EXECUTE FUNCTION commerce.guard_line_financial_format();
