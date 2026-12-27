# Sơ đồ Tuần tự (Sequence Flows) giữa Order Service và Inventory Service — Task 4.6

Đối chiếu trực tiếp với mã nguồn tại `order-service/Order.Api/Services.cs` và `inventory-service/Inventory.Api/GrpcService.cs`.

## 1. Luồng Đặt hàng Thành công (`201 CONFIRMED`)

```mermaid
sequenceDiagram
    participant C as Client
    participant OA as Order Service (:8080)
    participant ODB as Order DB (:5433)
    participant IS as Inventory Service (:9090)
    participant IDB as Inventory DB (:5434)

    C->>OA: POST /orders (X-Trace-Id)
    OA->>OA: Validate & gộp dòng trùng product_id
    OA->>IS: gRPC CheckStock (metadata: x-trace-id)
    IS->>IDB: SELECT inventory (AsNoTracking)
    IDB-->>IS: available_qty, price
    IS-->>OA: success=true, quotes[]
    OA->>ODB: TX BEGIN -> INSERT orders(PENDING) + order_items(unit_price) -> COMMIT
    OA->>IS: gRPC ReserveStock (order_id="ORD-{id}")
    IS->>IDB: TX BEGIN -> SELECT ... FOR UPDATE (ORDER BY product_id)
    IS->>IDB: Kiểm tra đủ hàng, available-=qty, reserved+=qty, INSERT stock_reservations(RESERVED)
    IS->>IDB: COMMIT
    IS-->>OA: success=true, reason="RESERVED"
    OA->>ODB: UPDATE orders SET status='CONFIRMED'
    OA-->>C: 201 Created (order_id, ORD-{id}, CONFIRMED)
```

## 2. Luồng Từ chối do Thiếu hàng (`422 REJECTED`)

```mermaid
sequenceDiagram
    participant C as Client
    participant OA as Order Service (:8080)
    participant ODB as Order DB (:5433)
    participant IS as Inventory Service (:9090)

    C->>OA: POST /orders
    OA->>IS: gRPC CheckStock
    IS-->>OA: success=false, shortages[]
    OA->>ODB: INSERT orders(PENDING) -> UPDATE orders(REJECTED, reject_reason)
    Note over OA,IS: Không gọi ReserveStock -> không để lại reservation
    OA-->>C: 422 INSUFFICIENT_STOCK + shortages[]
```

## 3. Luồng Lỗi Hạ tầng (`503`) & Bù trừ (`ReleaseStock`)

```mermaid
sequenceDiagram
    participant C as Client
    participant OA as Order Service (:8080)
    participant ODB as Order DB (:5433)
    participant IS as Inventory Service (:9090)

    C->>OA: POST /orders
    OA->>IS: gRPC CheckStock / ReserveStock (deadline 2.5s, retry 3x UNAVAILABLE)
    IS--xOA: UNAVAILABLE / DEADLINE_EXCEEDED
    OA->>ODB: UPDATE orders(REJECTED, 'INVENTORY_UNAVAILABLE')
    OA-->>C: 503 INVENTORY_UNAVAILABLE
    Note over OA,IS: Trường hợp ReserveStock đã OK nhưng ghi CONFIRMED vào Order DB lỗi -> gọi ReleaseStock bù trừ
```

## 4. Luồng Hủy đơn Hoàn hàng (`POST /orders/{id}/cancel` — Idempotent)

```mermaid
sequenceDiagram
    participant C as Client
    participant OA as Order Service (:8080)
    participant ODB as Order DB (:5433)
    participant IS as Inventory Service (:9090)
    participant IDB as Inventory DB (:5434)

    C->>OA: POST /orders/{id}/cancel
    OA->>ODB: SELECT orders WHERE id={id}
    alt Đã CANCELLED
        OA-->>C: 200 OK (no-op idempotent)
    else Đang CONFIRMED
        OA->>IS: gRPC ReleaseStock (order_id="ORD-{id}")
        IS->>IDB: TX BEGIN -> available+=qty, reserved-=qty, status='RELEASED' -> COMMIT
        IS-->>OA: success=true
        OA->>ODB: UPDATE orders SET status='CANCELLED'
        OA-->>C: 200 OK (CANCELLED)
    else REJECTED / PENDING
        OA-->>C: 409 INVALID_ORDER_STATE_TRANSITION
    end
```

