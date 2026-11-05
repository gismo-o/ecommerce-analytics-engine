SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
BEGIN;
-- Yalnızca referans veri kapsamını kullan.
CREATE TEMP TABLE ref_customers ON COMMIT DROP AS
SELECT customer_id,
    customer_code
FROM analytics.customers
WHERE customer_code IN (
        'REF-C001',
        'REF-C002',
        'REF-C003',
        'REF-C004'
    );
CREATE TEMP TABLE ref_categories ON COMMIT DROP AS
SELECT category_id,
    category_code
FROM analytics.categories
WHERE category_code IN ('REF-CAT01', 'REF-CAT02');
CREATE TEMP TABLE ref_products ON COMMIT DROP AS
SELECT product_id,
    sku
FROM analytics.products
WHERE sku IN (
        'REF-P001',
        'REF-P002',
        'REF-P003',
        'REF-P004'
    );
CREATE TEMP TABLE ref_orders ON COMMIT DROP AS
SELECT order_id,
    order_number,
    status,
    completed_at
FROM analytics.orders
WHERE order_number IN (
        'REF-O001',
        'REF-O002',
        'REF-O003',
        'REF-O004',
        'REF-O005',
        'REF-O006',
        'REF-O007'
    );
CREATE TEMP TABLE ref_items ON COMMIT DROP AS
SELECT oi.*
FROM analytics.order_items oi
    JOIN ref_orders o ON o.order_id = oi.order_id;
-- Her tamamlanmış siparişi tek satıra indir.
CREATE TEMP TABLE ref_order_totals ON COMMIT DROP AS
SELECT o.order_id,
    o.order_number,
    (o.completed_at AT TIME ZONE 'Europe/Istanbul')::date AS sale_date,
    SUM(oi.quantity) AS quantity,
    SUM(
        oi.quantity * oi.unit_price - oi.discount_amount
    ) AS revenue
FROM ref_orders o
    JOIN ref_items oi ON oi.order_id = o.order_id
WHERE o.status = 'completed'
GROUP BY o.order_id,
    o.order_number,
    o.completed_at;
DO $$ BEGIN -- 1. Referans kayıt sayıları
IF (
    SELECT COUNT(*)
    FROM ref_customers
) <> 4
OR (
    SELECT COUNT(*)
    FROM ref_categories
) <> 2
OR (
    SELECT COUNT(*)
    FROM ref_products
) <> 4
OR (
    SELECT COUNT(*)
    FROM ref_orders
) <> 7
OR (
    SELECT COUNT(*)
    FROM ref_items
) <> 11 THEN RAISE EXCEPTION 'FAIL: Referans kayit sayilari beklenen degerlerle uyusmuyor.';
END IF;
RAISE NOTICE 'PASS: Referans kayit sayilari dogru.';
-- 2. Tamamlanmış siparişlerin toplamları
IF (
    SELECT COUNT(*)
    FROM ref_order_totals
) <> 5
OR (
    SELECT COALESCE(SUM(quantity), 0)
    FROM ref_order_totals
) <> 14
OR (
    SELECT COALESCE(SUM(revenue), 0)
    FROM ref_order_totals
) <> 650.00 THEN RAISE EXCEPTION 'FAIL: Tamamlanmis siparis toplamlari hatali.';
END IF;
RAISE NOTICE 'PASS: 5 tamamlanmis siparis, 14 adet, 650 TRY.';
-- 3. Analiz kapsamına girmemesi gereken siparişler
IF NOT EXISTS (
    SELECT 1
    FROM ref_orders
    WHERE order_number = 'REF-O006'
        AND status = 'pending'
        AND completed_at IS NULL
)
OR NOT EXISTS (
    SELECT 1
    FROM ref_orders
    WHERE order_number = 'REF-O007'
        AND status = 'cancelled'
        AND completed_at IS NULL
) THEN RAISE EXCEPTION 'FAIL: Pending/cancelled referans siparisleri hatali.';
END IF;
IF EXISTS (
    SELECT 1
    FROM ref_order_totals
    WHERE order_number IN ('REF-O006', 'REF-O007')
) THEN RAISE EXCEPTION 'FAIL: Pending/cancelled siparisler gelire dahil edildi.';
END IF;
RAISE NOTICE 'PASS: Pending/cancelled siparisler gelir disinda.';
-- 4. Günlük sonuçları iki yönde karşılaştır.
-- Eksik, fazla veya farklı değer içeren satırlar hata üretir.
IF EXISTS (
    WITH actual AS (
        SELECT sale_date,
            COUNT(*) AS order_count,
            SUM(quantity) AS quantity,
            SUM(revenue) AS revenue
        FROM ref_order_totals
        GROUP BY sale_date
    ),
    expected (
        sale_date,
        order_count,
        quantity,
        revenue
    ) AS (
        VALUES (DATE '2026-01-10', 1, 3, 205.00),
            (DATE '2026-01-31', 1, 1, 50.00),
            (DATE '2026-02-01', 1, 3, 170.00),
            (DATE '2026-02-15', 1, 4, 95.00),
            (DATE '2026-03-05', 1, 3, 130.00)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Gunluk gelir sonuclari hatali.';
END IF;
RAISE NOTICE 'PASS: Gunluk gelir, adet ve siparis sayilari dogru.';
-- 5. Aylık sonuçları iki yönde karşılaştır.
IF EXISTS (
    WITH actual AS (
        SELECT date_trunc('month', sale_date::timestamp)::date AS month,
            COUNT(*) AS order_count,
            SUM(quantity) AS quantity,
            SUM(revenue) AS revenue
        FROM ref_order_totals
        GROUP BY 1
    ),
    expected (
        month,
        order_count,
        quantity,
        revenue
    ) AS (
        VALUES (DATE '2026-01-01', 2, 4, 255.00),
            (DATE '2026-02-01', 2, 7, 265.00),
            (DATE '2026-03-01', 1, 3, 130.00)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Aylik gelir sonuclari hatali.';
END IF;
RAISE NOTICE 'PASS: Aylik gelir, adet ve siparis sayilari dogru.';
-- 6. İstanbul saatindeki ay sınırı
IF NOT EXISTS (
    SELECT 1
    FROM ref_order_totals
    WHERE order_number = 'REF-O003'
        AND sale_date = DATE '2026-02-01'
        AND revenue = 170.00
) THEN RAISE EXCEPTION 'FAIL: Istanbul saat dilimi siniri hatali.';
END IF;
RAISE NOTICE 'PASS: Ay sinirindaki siparis subat ayina dahil edildi.';
END;
$$;
DO $$ BEGIN -- 7. Ürün adetleri, gelirleri ve adede göre sıralama
IF EXISTS (
    WITH product_totals AS (
        SELECT p.sku,
            SUM(oi.quantity) AS quantity,
            SUM(
                oi.quantity * oi.unit_price - oi.discount_amount
            ) AS revenue
        FROM ref_orders o
            JOIN ref_items oi ON oi.order_id = o.order_id
            JOIN analytics.products p ON p.product_id = oi.product_id
        WHERE o.status = 'completed'
        GROUP BY p.sku
    ),
    actual AS (
        SELECT sku,
            quantity,
            revenue,
            DENSE_RANK() OVER (
                ORDER BY quantity DESC
            ) AS quantity_rank
        FROM product_totals
    ),
    expected (
        sku,
        quantity,
        revenue,
        quantity_rank
    ) AS (
        VALUES ('REF-P001', 3, 280.00, 2),
            ('REF-P002', 3, 150.00, 2),
            ('REF-P003', 5, 120.00, 1),
            ('REF-P004', 3, 100.00, 2)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Urun gelir, adet veya siralama sonuclari hatali.';
END IF;
RAISE NOTICE 'PASS: Urun gelirleri, adetleri ve DENSE_RANK sonuclari dogru.';
-- 8. Kategori performansı
IF EXISTS (
    WITH actual AS (
        SELECT c.category_code,
            SUM(oi.quantity) AS quantity,
            SUM(
                oi.quantity * oi.unit_price - oi.discount_amount
            ) AS revenue
        FROM ref_orders o
            JOIN ref_items oi ON oi.order_id = o.order_id
            JOIN analytics.products p ON p.product_id = oi.product_id
            JOIN analytics.categories c ON c.category_id = p.category_id
        WHERE o.status = 'completed'
        GROUP BY c.category_code
    ),
    expected (
        category_code,
        quantity,
        revenue
    ) AS (
        VALUES ('REF-CAT01', 6, 430.00),
            ('REF-CAT02', 8, 220.00)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Kategori gelir veya adet sonuclari hatali.';
END IF;
RAISE NOTICE 'PASS: Kategori gelirleri ve adetleri dogru.';
-- 9. Pasif ürünün geçmiş satışları korunmalı.
IF NOT EXISTS (
    SELECT 1
    FROM analytics.products p
        JOIN ref_items oi ON oi.product_id = p.product_id
        JOIN ref_orders o ON o.order_id = oi.order_id
    WHERE p.sku = 'REF-P004'
        AND p.is_active = false
        AND o.status = 'completed'
    GROUP BY p.product_id
    HAVING SUM(oi.quantity) = 3
        AND SUM(
            oi.quantity * oi.unit_price - oi.discount_amount
        ) = 100.00
) THEN RAISE EXCEPTION 'FAIL: Pasif urunun gecmis satis kontrolu hatali.';
END IF;
RAISE NOTICE 'PASS: Pasif urunun gecmis satislari analize dahil.';
END;
$$;
DO $$ BEGIN -- 10. RFM: analiz anı 1 Nisan 2026, İstanbul saati.
IF EXISTS (
    WITH customer_orders AS (
        SELECT c.customer_code,
            o.order_id,
            o.completed_at,
            SUM(
                oi.quantity * oi.unit_price - oi.discount_amount
            ) AS revenue
        FROM analytics.customers c
            JOIN analytics.orders o ON o.customer_id = c.customer_id
            JOIN ref_orders ro ON ro.order_id = o.order_id
            JOIN ref_items oi ON oi.order_id = o.order_id
        WHERE c.customer_code IN (
                'REF-C001',
                'REF-C002',
                'REF-C003',
                'REF-C004'
            )
            AND o.status = 'completed'
            AND o.completed_at < TIMESTAMPTZ '2026-04-01 00:00:00+03'
        GROUP BY c.customer_code,
            o.order_id,
            o.completed_at
    ),
    actual AS (
        SELECT customer_code,
            DATE '2026-04-01' - (
                MAX(completed_at) AT TIME ZONE 'Europe/Istanbul'
            )::date AS recency,
            COUNT(*) AS frequency,
            SUM(revenue) AS monetary
        FROM customer_orders
        GROUP BY customer_code
    ),
    expected (
        customer_code,
        recency,
        frequency,
        monetary
    ) AS (
        VALUES ('REF-C001', 59, 2, 375.00),
            ('REF-C002', 27, 2, 180.00),
            ('REF-C003', 45, 1, 95.00)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: RFM ham metrikleri hatali.';
END IF;
RAISE NOTICE 'PASS: RFM recency, frequency ve monetary degerleri dogru.';
END;
$$;
DO $$ BEGIN -- 11. Mart 2026 sonuna kadar aylık cohort sonuçları
IF EXISTS (
    WITH purchases AS (
        SELECT DISTINCT o.customer_id,
            date_trunc(
                'month',
                o.completed_at AT TIME ZONE 'Europe/Istanbul'
            )::date AS purchase_month
        FROM analytics.orders o
            JOIN ref_orders ro ON ro.order_id = o.order_id
        WHERE o.status = 'completed'
            AND o.completed_at < TIMESTAMPTZ '2026-04-01 00:00:00+03'
    ),
    customer_cohorts AS (
        SELECT customer_id,
            MIN(purchase_month) AS cohort_month
        FROM purchases
        GROUP BY customer_id
    ),
    cohort_sizes AS (
        SELECT cohort_month,
            COUNT(*) AS cohort_size
        FROM customer_cohorts
        GROUP BY cohort_month
    ),
    observed_periods AS (
        -- Yalnızca raporda tamamlanmış ayları üret.
        SELECT cs.cohort_month,
            cs.cohort_size,
            m.activity_month::date AS activity_month
        FROM cohort_sizes cs
            CROSS JOIN LATERAL generate_series(
                cs.cohort_month::timestamp,
                TIMESTAMP '2026-03-01 00:00:00',
                INTERVAL '1 month'
            ) AS m(activity_month)
    ),
    actual AS (
        SELECT op.cohort_month,
            (
                (
                    EXTRACT(
                        YEAR
                        FROM op.activity_month
                    )::integer - EXTRACT(
                        YEAR
                        FROM op.cohort_month
                    )::integer
                ) * 12 + EXTRACT(
                    MONTH
                    FROM op.activity_month
                )::integer - EXTRACT(
                    MONTH
                    FROM op.cohort_month
                )::integer
            ) AS month_index,
            op.cohort_size,
            COUNT(p.customer_id) AS active_customers,
            ROUND(
                100.0 * COUNT(p.customer_id) / op.cohort_size,
                2
            ) AS retention_percent
        FROM observed_periods op
            JOIN customer_cohorts cc ON cc.cohort_month = op.cohort_month
            LEFT JOIN purchases p ON p.customer_id = cc.customer_id
            AND p.purchase_month = op.activity_month
        GROUP BY op.cohort_month,
            op.activity_month,
            op.cohort_size
    ),
    expected (
        cohort_month,
        month_index,
        cohort_size,
        active_customers,
        retention_percent
    ) AS (
        VALUES (DATE '2026-01-01', 0, 2, 2, 100.00),
            (DATE '2026-01-01', 1, 2, 1, 50.00),
            (DATE '2026-01-01', 2, 2, 1, 50.00),
            (DATE '2026-02-01', 0, 1, 1, 100.00),
            (DATE '2026-02-01', 1, 1, 0, 0.00)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Cohort veya retention sonuclari hatali.';
END IF;
RAISE NOTICE 'PASS: Cohort boyutlari, aktif musteriler ve retention dogru.';
END;
$$;
DO $$ BEGIN -- 12. Sıfır satışlı günler, kümülatif gelir ve hareketli ortalama
IF EXISTS (
    WITH calendar AS (
        SELECT d.sale_date::date AS sale_date
        FROM generate_series(
                TIMESTAMP '2026-01-30 00:00:00',
                TIMESTAMP '2026-02-02 00:00:00',
                INTERVAL '1 day'
            ) AS d(sale_date)
    ),
    daily_revenue AS (
        SELECT c.sale_date,
            COALESCE(SUM(t.revenue), 0) AS revenue
        FROM calendar c
            LEFT JOIN ref_order_totals t ON t.sale_date = c.sale_date
        GROUP BY c.sale_date
    ),
    actual AS (
        SELECT sale_date,
            revenue,
            SUM(revenue) OVER (
                ORDER BY sale_date ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
            ) AS cumulative_revenue,
            ROUND(
                AVG(revenue) OVER (
                    ORDER BY sale_date ROWS BETWEEN 2 PRECEDING AND CURRENT ROW
                ),
                2
            ) AS moving_average
        FROM daily_revenue
    ),
    expected (
        sale_date,
        revenue,
        cumulative_revenue,
        moving_average
    ) AS (
        VALUES (DATE '2026-01-30', 0.00, 0.00, 0.00),
            (DATE '2026-01-31', 50.00, 50.00, 25.00),
            (DATE '2026-02-01', 170.00, 220.00, 73.33),
            (DATE '2026-02-02', 0.00, 220.00, 73.33)
    )
    SELECT *
    FROM (
            (
                SELECT *
                FROM actual
                EXCEPT ALL
                SELECT *
                FROM expected
            )
            UNION ALL
            (
                SELECT *
                FROM expected
                EXCEPT ALL
                SELECT *
                FROM actual
            )
        ) AS differences
) THEN RAISE EXCEPTION 'FAIL: Gunluk seri, kumulatif gelir veya hareketli ortalama hatali.';
END IF;
RAISE NOTICE 'PASS: Sifir satisli gunler, kumulatif gelir ve hareketli ortalama dogru.';
END;
$$;
ROLLBACK;
