-- V1: Initialize Inventory Database Schema
CREATE TABLE IF NOT EXISTS products (
    id BIGSERIAL PRIMARY KEY,
    sku VARCHAR(64) NOT NULL CONSTRAINT uq_products_sku UNIQUE,
    name VARCHAR(200) NOT NULL CONSTRAINT chk_products_name CHECK (btrim(name) <> ''),
    price NUMERIC(14, 2) NOT NULL CONSTRAINT chk_products_price CHECK (price > 0),
    description TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS inventory (
    product_id BIGINT PRIMARY KEY CONSTRAINT fk_inventory_product REFERENCES products(id) ON DELETE CASCADE,
    available_qty INT NOT NULL DEFAULT 0 CONSTRAINT chk_inventory_available_non_neg CHECK (available_qty >= 0),
    reserved_qty INT NOT NULL DEFAULT 0 CONSTRAINT chk_inventory_reserved_non_neg CHECK (reserved_qty >= 0),
    version INT NOT NULL DEFAULT 1,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS stock_reservations (
    id BIGSERIAL PRIMARY KEY,
    order_id VARCHAR(64) NOT NULL,
    product_id BIGINT NOT NULL CONSTRAINT fk_reservations_product REFERENCES products(id) ON DELETE RESTRICT,
    qty INT NOT NULL CONSTRAINT chk_reservations_qty_pos CHECK (qty > 0),
    status VARCHAR(20) NOT NULL CONSTRAINT chk_reservations_status CHECK (status IN ('RESERVED', 'RELEASED', 'COMMITTED')),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_reservations_order_product UNIQUE (order_id, product_id)
);

CREATE INDEX IF NOT EXISTS idx_reservations_product_id ON stock_reservations(product_id);
CREATE INDEX IF NOT EXISTS idx_reservations_order_id ON stock_reservations(order_id);

