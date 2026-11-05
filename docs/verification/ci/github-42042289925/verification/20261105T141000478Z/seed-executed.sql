SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
BEGIN;

-- Aynı referans verinin eş zamanlı yüklenmesini engeller.
SELECT pg_advisory_xact_lock(71001, 1);

-- Önce önceki referans siparişlerinin kalemlerini kaldır.
DELETE FROM analytics.order_items
WHERE order_id IN (
    SELECT order_id
    FROM analytics.orders
    WHERE order_number IN (
        'REF-O001', 'REF-O002', 'REF-O003', 'REF-O004',
        'REF-O005', 'REF-O006', 'REF-O007'
    )
);

DELETE FROM analytics.orders
WHERE order_number IN (
    'REF-O001', 'REF-O002', 'REF-O003', 'REF-O004',
    'REF-O005', 'REF-O006', 'REF-O007'
);

DELETE FROM analytics.products
WHERE sku IN (
    'REF-P001', 'REF-P002', 'REF-P003', 'REF-P004'
);

DELETE FROM analytics.categories
WHERE category_code IN ('REF-CAT01', 'REF-CAT02');

DELETE FROM analytics.customers
WHERE customer_code IN (
    'REF-C001', 'REF-C002', 'REF-C003', 'REF-C004'
);

-- Müşteriler
INSERT INTO analytics.customers (customer_code, created_at)
VALUES
    ('REF-C001', '2025-12-01 00:00:00+03'),
    ('REF-C002', '2025-12-01 00:00:00+03'),
    ('REF-C003', '2025-12-01 00:00:00+03'),
    ('REF-C004', '2025-12-01 00:00:00+03');

-- Kategoriler
INSERT INTO analytics.categories (
    category_code,
    category_name,
    created_at
)
VALUES
    (
        'REF-CAT01',
        'Elektronik',
        '2025-12-01 00:00:00+03'
    ),
    (
        'REF-CAT02',
        'Kırtasiye',
        '2025-12-01 00:00:00+03'
    );

-- Ürünler: ilişkiler sabit identity değerleriyle değil kodlarla kurulur.
INSERT INTO analytics.products (
    category_id,
    sku,
    product_name,
    current_price,
    is_active,
    created_at
)
SELECT
    c.category_id,
    v.sku,
    v.product_name,
    v.current_price,
    v.is_active,
    TIMESTAMPTZ '2025-12-01 00:00:00+03'
FROM (
    VALUES
        ('REF-P001', 'Klavye',     'REF-CAT01', 120.00, true),
        ('REF-P002', 'Mouse',      'REF-CAT01',  60.00, true),
        ('REF-P003', 'Defter',     'REF-CAT02',  30.00, true),
        ('REF-P004', 'Kalem Seti', 'REF-CAT02',  40.00, false)
) AS v(sku, product_name, category_code, current_price, is_active)
JOIN analytics.categories c
    ON c.category_code = v.category_code;

-- Tamamlanmış siparişler
INSERT INTO analytics.orders (
    order_number,
    customer_id,
    status,
    currency_code,
    ordered_at,
    completed_at
)
SELECT
    v.order_number,
    c.customer_id,
    'completed',
    'TRY',
    v.completed_at - INTERVAL '1 hour',
    v.completed_at
FROM (
    VALUES
        (
            'REF-O001',
            'REF-C001',
            TIMESTAMPTZ '2026-01-10 12:00:00+03'
        ),
        (
            'REF-O002',
            'REF-C002',
            TIMESTAMPTZ '2026-01-31 23:30:00+03'
        ),
        (
            'REF-O003',
            'REF-C001',
            TIMESTAMPTZ '2026-02-01 00:30:00+03'
        ),
        (
            'REF-O004',
            'REF-C003',
            TIMESTAMPTZ '2026-02-15 14:00:00+03'
        ),
        (
            'REF-O005',
            'REF-C002',
            TIMESTAMPTZ '2026-03-05 16:00:00+03'
        )
) AS v(order_number, customer_code, completed_at)
JOIN analytics.customers c
    ON c.customer_code = v.customer_code;

-- Analizlere dahil edilmeyecek siparişler
INSERT INTO analytics.orders (
    order_number,
    customer_id,
    status,
    currency_code,
    ordered_at,
    completed_at
)
SELECT
    v.order_number,
    c.customer_id,
    v.status,
    'TRY',
    v.ordered_at,
    NULL
FROM (
    VALUES
        (
            'REF-O006',
            'REF-C001',
            'pending',
            TIMESTAMPTZ '2026-02-20 10:00:00+03'
        ),
        (
            'REF-O007',
            'REF-C003',
            'cancelled',
            TIMESTAMPTZ '2026-03-10 10:00:00+03'
        )
) AS v(order_number, customer_code, status, ordered_at)
JOIN analytics.customers c
    ON c.customer_code = v.customer_code;

-- Sipariş kalemleri
INSERT INTO analytics.order_items (
    order_id,
    line_number,
    product_id,
    quantity,
    unit_price,
    discount_amount
)
SELECT
    o.order_id,
    v.line_number,
    p.product_id,
    v.quantity,
    v.unit_price,
    v.discount_amount
FROM (
    VALUES
        ('REF-O001', 1, 'REF-P001', 2, 100.00, 20.00),
        ('REF-O001', 2, 'REF-P003', 1,  25.00,  0.00),
        ('REF-O002', 1, 'REF-P002', 1,  50.00,  0.00),
        ('REF-O003', 1, 'REF-P001', 1, 110.00, 10.00),
        ('REF-O003', 2, 'REF-P004', 2,  35.00,  0.00),
        ('REF-O004', 1, 'REF-P003', 3,  25.00,  5.00),
        ('REF-O004', 2, 'REF-P003', 1,  25.00,  0.00),
        ('REF-O005', 1, 'REF-P002', 2,  50.00,  0.00),
        ('REF-O005', 2, 'REF-P004', 1,  35.00,  5.00),
        ('REF-O006', 1, 'REF-P001', 1, 120.00,  0.00),
        ('REF-O007', 1, 'REF-P003', 2,  30.00,  0.00)
) AS v(
    order_number,
    line_number,
    sku,
    quantity,
    unit_price,
    discount_amount
)
JOIN analytics.orders o
    ON o.order_number = v.order_number
JOIN analytics.products p
    ON p.sku = v.sku;

-- Yüklemenin eksiksiz tamamlandığını kontrol et.
DO $$
DECLARE
    v_order_count bigint;
    v_item_count bigint;
    v_completed_count bigint;
    v_revenue numeric;
    v_quantity bigint;
BEGIN
    SELECT COUNT(*)
    INTO v_order_count
    FROM analytics.orders
    WHERE order_number IN (
        'REF-O001', 'REF-O002', 'REF-O003', 'REF-O004',
        'REF-O005', 'REF-O006', 'REF-O007'
    );

    SELECT COUNT(*)
    INTO v_item_count
    FROM analytics.order_items oi
    JOIN analytics.orders o ON o.order_id = oi.order_id
    WHERE o.order_number IN (
        'REF-O001', 'REF-O002', 'REF-O003', 'REF-O004',
        'REF-O005', 'REF-O006', 'REF-O007'
    );

    SELECT
        COUNT(DISTINCT o.order_id),
        COALESCE(SUM(oi.quantity * oi.unit_price - oi.discount_amount), 0),
        COALESCE(SUM(oi.quantity), 0)
    INTO v_completed_count, v_revenue, v_quantity
    FROM analytics.orders o
    JOIN analytics.order_items oi ON oi.order_id = o.order_id
    WHERE o.status = 'completed'
      AND o.order_number IN (
          'REF-O001', 'REF-O002', 'REF-O003', 'REF-O004',
          'REF-O005', 'REF-O006', 'REF-O007'
      );

    IF v_order_count <> 7
       OR v_item_count <> 11
       OR v_completed_count <> 5
       OR v_revenue <> 650.00
       OR v_quantity <> 14 THEN
        RAISE EXCEPTION
            'Referans veri hatali: orders=%, items=%, completed=%, revenue=%, quantity=%',
            v_order_count,
            v_item_count,
            v_completed_count,
            v_revenue,
            v_quantity;
    END IF;

    RAISE NOTICE
        'PASS: 7 orders, 11 items, 5 completed orders, 650 TRY, 14 units.';
END;
$$;

COMMIT;
