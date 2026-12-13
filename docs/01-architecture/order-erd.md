# Thiết kế CSDL Đơn hàng (`order_db`) — Sprint 3 (Task 3.2)

## 1. Sơ đồ Quan hệ Thực thể (ERD)

```mermaid
erDiagram
    orders ||--|{ order_items : "1-N dòng hàng"

    orders {
        bigserial id PK
        varchar(64) customer_id "NOT NULL"
        varchar(20) status "PENDING | CONFIRMED | REJECTED | CANCELLED"
        numeric(14_2) total_amount "NOT NULL, CHECK >= 0"
        text reject_reason "Lý do từ chối đơn (nếu có)"
        timestamptz created_at "NOT NULL, DEFAULT now()"
        timestamptz updated_at "NOT NULL, DEFAULT now()"
    }

    order_items {
        bigserial id PK
        bigint order_id FK "NOT NULL, REFERENCES orders(id) ON DELETE CASCADE"
        bigint product_id "Mã SP bên Inventory (không FK chéo DB)"
        int quantity "NOT NULL, CHECK > 0"
        numeric(14_2) unit_price "Đơn giá chụp tại thời điểm đặt, CHECK >= 0"
    }
```

## 2. Quy tắc Kiến trúc, Trạng thái & Chỉ mục

- **Tách biệt CSDL**: `order_db` (cổng `5433`) hoàn toàn độc lập với `inventory_db` (cổng `5434`), tuyệt đối không join chéo DB. `Order Service` chỉ lấy thông tin tồn kho & đơn giá sản phẩm qua gRPC `CheckStock` / `ReserveStock`.
- **Máy trạng thái đơn hàng (`OrderStatus`)**:
  - `PENDING -> CONFIRMED` (khi giữ hàng `ReserveStock` thành công)
  - `PENDING -> REJECTED` (khi thiếu hàng hoặc lỗi hạ tầng gọi Inventory)
  - `CONFIRMED -> CANCELLED` (khi khách hủy đơn và `ReleaseStock` thành công)
  - Mọi chuyển trạng thái khác bị chặn bằng mã lỗi `409 INVALID_ORDER_STATE_TRANSITION`.
- **Chỉ mục tối ưu truy vấn (`Indexes`)**:
  - `idx_orders_customer_id` trên `orders(customer_id)`
  - `idx_orders_status` trên `orders(status)`
  - `idx_orders_created_at` trên `orders(created_at DESC)`
  - `idx_order_items_order_id` trên `order_items(order_id)`

