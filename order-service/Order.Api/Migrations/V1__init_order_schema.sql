-- V1: Initialize Order Database Schema
CREATE TABLE IF NOT EXISTS orders (
    id BIGSERIAL PRIMARY KEY,
    customer_id VARCHAR(64) NOT NULL CONSTRAINT chk_orders_customer CHECK (btrim(customer_id) <> ''),
    status VARCHAR(20) NOT NULL CONSTRAINT chk_orders_status CHECK (status IN ('PENDING', 'CONFIRMED', 'REJECTED', 'CANCELLED')),
    total_amount NUMERIC(14, 2) NOT NULL DEFAULT 0 CONSTRAINT chk_orders_total_non_neg CHECK (total_amount >= 0),
    reject_reason TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS order_items (
    id BIGSERIAL PRIMARY KEY,
    order_id BIGINT NOT NULL CONSTRAINT fk_order_items_order REFERENCES orders(id) ON DELETE CASCADE,
    product_id BIGINT NOT NULL CONSTRAINT chk_order_items_product_pos CHECK (product_id > 0),
    quantity INT NOT NULL CONSTRAINT chk_order_items_qty_pos CHECK (quantity > 0),
    unit_price NUMERIC(14, 2) NOT NULL CONSTRAINT chk_order_items_price_non_neg CHECK (unit_price >= 0)
);

CREATE INDEX IF NOT EXISTS idx_orders_customer_id ON orders(customer_id);
CREATE INDEX IF NOT EXISTS idx_orders_status ON orders(status);
CREATE INDEX IF NOT EXISTS idx_orders_created_at ON orders(created_at DESC);
CREATE INDEX IF NOT EXISTS idx_order_items_order_id ON order_items(order_id);

