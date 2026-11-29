# Thiết kế CSDL Inventory (`inventory_db`) — Task 1.3

## 1. Sơ đồ quan hệ thực thể (ERD)

```mermaid
erDiagram
    products ||--|| inventory : "1-1 tồn kho"
    products ||--o{ stock_reservations : "1-N giữ hàng"

    products {
        bigserial id PK
        varchar(64) sku UK "NOT NULL, UNIQUE"
        varchar(200) name "NOT NULL, btrim <> ''"
        numeric(14_2) price "NOT NULL, CHECK > 0"
        text description
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    inventory {
        bigint product_id PK,FK "REFERENCES products(id) ON DELETE CASCADE"
        int available_qty "NOT NULL, CHECK >= 0"
        int reserved_qty "NOT NULL, CHECK >= 0"
        int version "NOT NULL, DEFAULT 1 (Optimistic Lock)"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    stock_reservations {
        bigserial id PK
        varchar(64) order_id "NOT NULL"
        bigint product_id FK "NOT NULL, REFERENCES products(id) ON DELETE RESTRICT"
        int qty "NOT NULL, CHECK > 0"
        varchar(20) status "RESERVED | RELEASED | COMMITTED"
        timestamptz created_at "NOT NULL, DEFAULT now()"
    }
```

## 2. Ràng buộc toàn vẹn & Chỉ mục (Constraints & Indexes)

| Bảng | Ràng buộc / Index | Mục đích nghiệp vụ |
|---|---|---|
| `products` | `uq_products_sku UNIQUE (sku)` | Chống trùng mã sản phẩm SKU (`409 Conflict`). |
| `products` | `chk_products_price CHECK (price > 0)` | Giá bán luôn dương. |
| `inventory` | `chk_inventory_available_non_neg CHECK (available_qty >= 0)` | Không cho phép bán âm kho. |
| `inventory` | `chk_inventory_reserved_non_neg CHECK (reserved_qty >= 0)` | Số lượng đang giữ không âm. |
| `inventory` | `version INT NOT NULL DEFAULT 1` | Khóa lạc quan (Optimistic Locking) xử lý xung đột cập nhật đồng thời (`409 Conflict`). |
| `stock_reservations` | `fk_reservations_product ON DELETE RESTRICT` | Chặn xóa cứng sản phẩm đang có bản ghi reservation. |
| `stock_reservations` | `uq_reservations_order_product UNIQUE (order_id, product_id)` | Đảm bảo tính **idempotent** khi cùng `order_id` gọi lặp. |
| `stock_reservations` | `idx_reservations_product_id`, `idx_reservations_order_id` | Tối ưu truy vấn kiểm tra reservation theo sản phẩm và theo đơn hàng. |

