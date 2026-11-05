SET statement_timeout = '30s';
DO $$
BEGIN
    IF current_database() <> 'ecommerce_analytics_tests' THEN
        RAISE EXCEPTION 'This verification operation requires ecommerce_analytics_tests.';
    END IF;
END;
$$;
BEGIN;
DO $$
DECLARE v_customer_id bigint;
v_category_id bigint;
v_product_id bigint;
v_order_id bigint;
v_suffix text := gen_random_uuid()::text;
BEGIN -- Geçerli test verilerini oluştur.
INSERT INTO analytics.customers (customer_code)
VALUES ('TEST-' || v_suffix)
RETURNING customer_id INTO v_customer_id;
INSERT INTO analytics.categories (
        category_code,
        category_name
    )
VALUES (
        'TEST-' || v_suffix,
        'Test kategorisi'
    )
RETURNING category_id INTO v_category_id;
INSERT INTO analytics.products (
        category_id,
        sku,
        product_name,
        current_price
    )
VALUES (
        v_category_id,
        'TEST-' || v_suffix,
        'Test ürünü',
        100.00
    )
RETURNING product_id INTO v_product_id;
INSERT INTO analytics.orders (
        order_number,
        customer_id,
        status,
        ordered_at,
        completed_at
    )
VALUES (
        'TEST-' || v_suffix,
        v_customer_id,
        'completed',
        '2026-10-01 10:00:00+03',
        '2026-10-01 11:00:00+03'
    )
RETURNING order_id INTO v_order_id;
INSERT INTO analytics.order_items (
        order_id,
        line_number,
        product_id,
        quantity,
        unit_price,
        discount_amount
    )
VALUES (
        v_order_id,
        1,
        v_product_id,
        2,
        100.00,
        20.00
    );
RAISE NOTICE 'PASS: Geçerli kayıtlar oluşturuldu.';
-- Yinelenen müşteri kodu reddedilmeli.
BEGIN
INSERT INTO analytics.customers (customer_code)
VALUES ('TEST-' || v_suffix);
RAISE EXCEPTION 'FAIL: Yinelenen müşteri kodu kabul edildi.';
EXCEPTION
WHEN unique_violation THEN RAISE NOTICE 'PASS: Yinelenen müşteri kodu reddedildi.';
END;
-- Boş müşteri kodu reddedilmeli.
BEGIN
INSERT INTO analytics.customers (customer_code)
VALUES ('   ');
RAISE EXCEPTION 'FAIL: Boş müşteri kodu kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Boş müşteri kodu reddedildi.';
END;
-- Negatif ürün fiyatı reddedilmeli.
BEGIN
UPDATE analytics.products
SET current_price = -1
WHERE product_id = v_product_id;
RAISE EXCEPTION 'FAIL: Negatif fiyat kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Negatif fiyat reddedildi.';
END;
-- Tamamlanma zamanı olmayan completed sipariş reddedilmeli.
BEGIN
UPDATE analytics.orders
SET completed_at = NULL
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Tutarsız tamamlanma zamanı kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Tutarsız tamamlanma zamanı reddedildi.';
END;
-- Sıfır adet reddedilmeli.
BEGIN
UPDATE analytics.order_items
SET quantity = 0
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Sıfır adet kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Sıfır adet reddedildi.';
END;
-- Kalem tutarını aşan indirim reddedilmeli.
BEGIN
UPDATE analytics.order_items
SET discount_amount = 201.00
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Aşırı indirim kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Aşırı indirim reddedildi.';
END;
-- Olmayan bir ürüne bağlantı reddedilmeli.
BEGIN
UPDATE analytics.order_items
SET product_id = -1
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Geçersiz ürün bağlantısı kabul edildi.';
EXCEPTION
WHEN foreign_key_violation THEN RAISE NOTICE 'PASS: Geçersiz ürün bağlantısı reddedildi.';
END;
-- Siparişte kullanılan ürün silinememeli.
BEGIN
DELETE FROM analytics.products
WHERE product_id = v_product_id;
RAISE EXCEPTION 'FAIL: Siparişte kullanılan ürün silindi.';
EXCEPTION
WHEN foreign_key_violation
OR restrict_violation THEN RAISE NOTICE 'PASS: Siparişte kullanılan ürünün silinmesi engellendi.';
END;
-- Güncel ürün fiyatı geçmiş satış gelirini değiştirmemeli.
UPDATE analytics.products
SET current_price = 150.00
WHERE product_id = v_product_id;
IF (
    SELECT SUM(quantity * unit_price - discount_amount)
    FROM analytics.order_items
    WHERE order_id = v_order_id
) IS DISTINCT
FROM 180.00::numeric THEN RAISE EXCEPTION 'FAIL: Geçmiş satış geliri beklenen değerde değil.';
END IF;
RAISE NOTICE 'PASS: Güncel fiyat değişti; geçmiş satış geliri 180 TRY kaldı.';
-- Aynı siparişte aynı kalem numarası tekrar edemez.
BEGIN
INSERT INTO analytics.order_items (
        order_id,
        line_number,
        product_id,
        quantity,
        unit_price,
        discount_amount
    )
VALUES (
        v_order_id,
        1,
        v_product_id,
        1,
        100.00,
        0.00
    );
RAISE EXCEPTION 'FAIL: Yinelenen kalem numarasi kabul edildi.';
EXCEPTION
WHEN unique_violation THEN RAISE NOTICE 'PASS: Yinelenen kalem numarasi reddedildi.';
END;
-- Geçersiz sipariş durumu reddedilmeli.
BEGIN
UPDATE analytics.orders
SET status = 'unknown'
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Gecersiz siparis durumu kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Gecersiz siparis durumu reddedildi.';
END;
-- İlk sürüm yalnızca TRY destekler.
BEGIN
UPDATE analytics.orders
SET currency_code = 'USD'
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Desteklenmeyen para birimi kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Desteklenmeyen para birimi reddedildi.';
END;
-- Tamamlanma, sipariş zamanından önce olamaz.
BEGIN
UPDATE analytics.orders
SET completed_at = ordered_at - INTERVAL '1 second'
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Erken tamamlanma zamani kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Erken tamamlanma zamani reddedildi.';
END;
-- Pending siparişin tamamlanma zamanı olamaz.
BEGIN
UPDATE analytics.orders
SET status = 'pending'
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Tamamlanma zamani olan pending siparis kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Pending siparisin tamamlanma zamani reddedildi.';
END;
-- Kalem numarası pozitif olmalı.
BEGIN
UPDATE analytics.order_items
SET line_number = 0
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Sifir kalem numarasi kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Sifir kalem numarasi reddedildi.';
END;
-- Birim fiyat negatif olamaz.
BEGIN
UPDATE analytics.order_items
SET unit_price = -1,
    discount_amount = 0
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Negatif birim fiyat kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Negatif birim fiyat reddedildi.';
END;
-- İndirim negatif olamaz.
BEGIN
UPDATE analytics.order_items
SET discount_amount = -1
WHERE order_id = v_order_id;
RAISE EXCEPTION 'FAIL: Negatif indirim kabul edildi.';
EXCEPTION
WHEN check_violation THEN RAISE NOTICE 'PASS: Negatif indirim reddedildi.';
END;
END;
$$;
ROLLBACK;
