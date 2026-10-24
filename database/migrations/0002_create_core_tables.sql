-- Müşteriler
CREATE TABLE analytics.customers (
    customer_id bigint GENERATED ALWAYS AS IDENTITY,
    customer_code varchar(50) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT pk_customers PRIMARY KEY (customer_id),
    CONSTRAINT uq_customers_customer_code UNIQUE (customer_code),
    CONSTRAINT ck_customers_customer_code_not_blank CHECK (btrim(customer_code) <> '')
);
-- Kategoriler
CREATE TABLE analytics.categories (
    category_id bigint GENERATED ALWAYS AS IDENTITY,
    category_code varchar(50) NOT NULL,
    category_name varchar(150) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT pk_categories PRIMARY KEY (category_id),
    CONSTRAINT uq_categories_category_code UNIQUE (category_code),
    CONSTRAINT ck_categories_category_code_not_blank CHECK (btrim(category_code) <> ''),
    CONSTRAINT ck_categories_category_name_not_blank CHECK (btrim(category_name) <> '')
);
-- Ürünler
CREATE TABLE analytics.products (
    product_id bigint GENERATED ALWAYS AS IDENTITY,
    category_id bigint NOT NULL,
    sku varchar(64) NOT NULL,
    product_name varchar(200) NOT NULL,
    current_price numeric(18, 2) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT pk_products PRIMARY KEY (product_id),
    CONSTRAINT uq_products_sku UNIQUE (sku),
    CONSTRAINT fk_products_category FOREIGN KEY (category_id) REFERENCES analytics.categories (category_id) ON DELETE RESTRICT,
    CONSTRAINT ck_products_sku_not_blank CHECK (btrim(sku) <> ''),
    CONSTRAINT ck_products_product_name_not_blank CHECK (btrim(product_name) <> ''),
    CONSTRAINT ck_products_current_price_valid CHECK (
        current_price >= 0
        AND current_price <> 'NaN'::numeric
    )
);
-- Siparişler
CREATE TABLE analytics.orders (
    order_id bigint GENERATED ALWAYS AS IDENTITY,
    order_number varchar(50) NOT NULL,
    customer_id bigint NOT NULL,
    status varchar(20) NOT NULL,
    currency_code varchar(3) NOT NULL DEFAULT 'TRY',
    ordered_at timestamptz NOT NULL,
    completed_at timestamptz,
    CONSTRAINT pk_orders PRIMARY KEY (order_id),
    CONSTRAINT uq_orders_order_number UNIQUE (order_number),
    CONSTRAINT fk_orders_customer FOREIGN KEY (customer_id) REFERENCES analytics.customers (customer_id) ON DELETE RESTRICT,
    CONSTRAINT ck_orders_order_number_not_blank CHECK (btrim(order_number) <> ''),
    CONSTRAINT ck_orders_status_valid CHECK (status IN ('pending', 'completed', 'cancelled')),
    CONSTRAINT ck_orders_currency_code_valid CHECK (currency_code = 'TRY'),
    CONSTRAINT ck_orders_completion_consistent CHECK (
        (
            status = 'completed'
            AND completed_at IS NOT NULL
            AND completed_at >= ordered_at
        )
        OR (
            status IN ('pending', 'cancelled')
            AND completed_at IS NULL
        )
    )
);
-- Sipariş kalemleri
CREATE TABLE analytics.order_items (
    order_item_id bigint GENERATED ALWAYS AS IDENTITY,
    order_id bigint NOT NULL,
    line_number integer NOT NULL,
    product_id bigint NOT NULL,
    quantity integer NOT NULL,
    unit_price numeric(18, 2) NOT NULL,
    discount_amount numeric(18, 2) NOT NULL DEFAULT 0,
    CONSTRAINT pk_order_items PRIMARY KEY (order_item_id),
    CONSTRAINT uq_order_items_order_line UNIQUE (order_id, line_number),
    CONSTRAINT fk_order_items_order FOREIGN KEY (order_id) REFERENCES analytics.orders (order_id) ON DELETE RESTRICT,
    CONSTRAINT fk_order_items_product FOREIGN KEY (product_id) REFERENCES analytics.products (product_id) ON DELETE RESTRICT,
    CONSTRAINT ck_order_items_line_number_positive CHECK (line_number > 0),
    CONSTRAINT ck_order_items_quantity_positive CHECK (quantity > 0),
    CONSTRAINT ck_order_items_unit_price_valid CHECK (
        unit_price >= 0
        AND unit_price <> 'NaN'::numeric
    ),
    CONSTRAINT ck_order_items_discount_amount_valid CHECK (
        discount_amount >= 0
        AND discount_amount <> 'NaN'::numeric
        AND discount_amount <= quantity * unit_price
    )
);