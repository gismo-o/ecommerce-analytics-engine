WITH selected AS MATERIALIZED (
    SELECT * FROM retail.eligible_lines
    WHERE invoice_date >= @StartDate::date AND invoice_date < @EndDate::date
), totals AS (
    SELECT coalesce(sum(amount) FILTER (WHERE classification='sale'),0) AS gross,
        -coalesce(sum(amount) FILTER (WHERE classification='credit'),0) AS credits,
        coalesce(sum(amount),0) AS net,
        count(DISTINCT invoice_no) FILTER (WHERE classification='sale') AS invoices,
        count(DISTINCT customer_id) FILTER (WHERE classification='sale') AS customers,
        coalesce(sum(quantity) FILTER (WHERE classification='sale'),0) AS units,
        count(*) FILTER (WHERE customer_id IS NULL AND classification='sale') AS anonymous_lines
    FROM selected
), days AS (
    SELECT s::date AS day FROM generate_series(@StartDate::date, @EndDate::date - 1, interval '1 day') s
), daily AS (
    SELECT d.day, coalesce(sum(l.amount),0) AS net,
        coalesce(sum(l.amount) FILTER (WHERE l.classification='sale'),0) AS gross
    FROM days d LEFT JOIN selected l ON l.invoice_date::date=d.day GROUP BY d.day
), products AS (
    SELECT stock_code AS sku, (array_agg(description ORDER BY invoice_date DESC,source_row DESC))[1] AS name, sum(amount) AS net,
        coalesce(sum(quantity) FILTER (WHERE classification='sale'),0) AS units,
        -coalesce(sum(quantity) FILTER (WHERE classification='credit'),0) AS returned_units
    FROM selected GROUP BY stock_code
    ORDER BY net DESC, stock_code LIMIT 100
), buyer AS (
    SELECT customer_id AS id, CASE WHEN count(DISTINCT country)>1 THEN 'Birden fazla ülke' ELSE min(country) END AS country,
        @EndDate::date - max(invoice_date::date) FILTER (WHERE classification='sale') AS recency,
        count(DISTINCT invoice_no) FILTER (WHERE classification='sale') AS frequency,
        sum(amount) AS monetary
    FROM selected WHERE customer_id IS NOT NULL GROUP BY customer_id
    HAVING count(*) FILTER (WHERE classification='sale') > 0
), segmented AS (
    SELECT *, CASE WHEN recency > 90 THEN 'at_risk'
        WHEN frequency >= 3 AND recency <= 60 THEN 'loyal'
        WHEN frequency=1 AND recency <= 30 THEN 'new' ELSE 'active' END AS segment FROM buyer
), countries AS (
    SELECT country, sum(amount) AS net FROM selected GROUP BY country ORDER BY net DESC, country LIMIT 8
), first_purchase AS (
    SELECT customer_id, date_trunc('month',min(invoice_date))::date AS cohort
    FROM retail.eligible_lines
    WHERE classification='sale' AND customer_id IS NOT NULL AND invoice_date < @EndDate::date
    GROUP BY customer_id
), sizes AS (
    SELECT cohort, count(*) AS size FROM first_purchase
    WHERE cohort >= date_trunc('month',@StartDate::date)::date GROUP BY cohort
), active AS (
    SELECT f.cohort,
        (extract(year FROM l.invoice_date)::int-extract(year FROM f.cohort)::int)*12
        + extract(month FROM l.invoice_date)::int-extract(month FROM f.cohort)::int AS month_index,
        count(DISTINCT l.customer_id) AS customers
    FROM first_purchase f JOIN retail.eligible_lines l ON l.customer_id=f.customer_id
    WHERE l.classification='sale' AND l.invoice_date < @EndDate::date
    GROUP BY f.cohort, month_index
), cohort_rows AS (
    SELECT s.cohort, s.size, jsonb_agg(CASE
        WHEN s.cohort + make_interval(months=>i) >= @EndDate::date THEN NULL
        ELSE jsonb_build_object('active',coalesce(a.customers,0),'rate',round(100.0*coalesce(a.customers,0)/s.size,2)) END ORDER BY i) AS cells
    FROM sizes s CROSS JOIN generate_series(0,5) i
    LEFT JOIN active a ON a.cohort=s.cohort AND a.month_index=i
    GROUP BY s.cohort,s.size
)
SELECT jsonb_build_object(
    'period', @Period::text, 'startDate', @StartDate::date, 'endDate', @EndDate::date,
    'currency','GBP','dateBasis','source-local-unspecified','rulesVersion','uci-retail-v1',
    'summary',(SELECT jsonb_build_object('grossSales',gross,'credits',credits,'netSales',net,
        'invoiceCount',invoices,'customerCount',customers,'unitsSold',units,
        'averageInvoice',CASE WHEN invoices=0 THEN 0 ELSE round(gross/invoices,2) END,
        'creditRate',CASE WHEN gross=0 THEN 0 ELSE round(100*credits/gross,2) END,
        'anonymousSaleLines',anonymous_lines) FROM totals),
    'daily',(SELECT coalesce(jsonb_agg(jsonb_build_object('date',day,'netSales',net,'grossSales',gross) ORDER BY day),'[]') FROM daily),
    'products',(SELECT coalesce(jsonb_agg(jsonb_build_object('sku',sku,'name',name,'netSales',net,'unitsSold',units,'creditedUnits',returned_units) ORDER BY net DESC,sku),'[]') FROM products),
    'customers',(SELECT coalesce(jsonb_agg(jsonb_build_object('id',id,'country',country,'recencyDays',recency,'frequency',frequency,'netSales',monetary,'segment',segment) ORDER BY monetary DESC,id),'[]')
        FROM (SELECT * FROM segmented ORDER BY monetary DESC,id LIMIT 100) b),
    'segments',(SELECT coalesce(jsonb_agg(jsonb_build_object('key',segment,'count',n) ORDER BY segment),'[]') FROM (SELECT segment,count(*) n FROM segmented GROUP BY segment) a),
    'countries',(SELECT coalesce(jsonb_agg(jsonb_build_object('name',country,'netSales',net) ORDER BY net DESC,country),'[]') FROM countries),
    'cohorts',(SELECT coalesce(jsonb_agg(jsonb_build_object('month',cohort,'size',size,'cells',cells) ORDER BY cohort),'[]') FROM cohort_rows)
)::text;
