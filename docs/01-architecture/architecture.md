# Kiến trúc & Đối chiếu với Đề tài 13

## 1. Kiến trúc theo đề

```mermaid
flowchart LR
    C["Client"] -->|"REST: POST /orders, GET /orders/{id}, GET /products"| OA["Order API\n(Order.Api :8080)"]
    OA --> OS["Order Service\n(OrderService + StateMachine)"]
    OS -->|SQL| ODB[("Order DB :5433")]
    OS -->|"gRPC :9090\nCheckStock / ReserveStock / ReleaseStock / ListProducts"| IS["Inventory Service\n(Inventory.Api)"]
    IS -->|SQL| IDB[("Inventory DB :5434")]
    AD["Quản trị kho"] -->|"REST :8081 /products, /inventory"| IS
```

- **Order API** (lớp endpoint) và **Order Service** (lớp nghiệp vụ `OrderService`) nằm trong cùng project `Order.Api`, nhưng tách bạch về trách nhiệm.
- **Order Service chỉ biết Inventory qua gRPC**; không có chuỗi kết nối nào tới `inventory_db` trong `order-service/`.
- REST `:8081` của Inventory là API **quản trị kho** (chức năng 1 của đề), không phải đường đi của client mua hàng.

## 2. Đối chiếu 8 chức năng của đề

| # | Chức năng theo đề | Hiện thực | Bằng chứng kiểm chứng |
|---|---|---|---|
| 1 | Quản lý danh sách sản phẩm và số lượng tồn kho | CRUD `/products`, `/inventory`, `/inventory/{id}/adjust` (Inventory `:8081`) | Sprint 1, 11 test |
| 2 | Tạo đơn hàng từ client | `POST /orders` (Order `:8080`) → `201` | Đơn `ORD-2` `CONFIRMED` |
| 3 | Order Service gọi Inventory qua gRPC để kiểm tra tồn kho | gRPC `CheckStock` trước khi lưu đơn | Test + log `grpc_method` |
| 4 | Giữ/trừ số lượng khi đơn được chấp nhận | gRPC `ReserveStock` (khóa idempotent `ORD-{id}`): `available −`, `reserved +` | SP9: `45/0` → `44/1` |
| 5 | Từ chối đơn khi không đủ hàng | `422 INSUFFICIENT_STOCK` + danh sách thiếu; đơn lưu `REJECTED`, không để lại reservation | `ORD-3` `REJECTED`, không có `ORD-3` trong `stock_reservations` |
| 6 | Tra cứu trạng thái đơn hàng | `GET /orders/{id}` (`404` nếu không có) | Đã gọi thực tế |
| 7 | Tra cứu số lượng tồn kho hiện tại | `GET /products` qua Order API (kèm `available_qty`, `reserved_qty`) + `GET /inventory/{id}` phía quản trị | Test `GetProducts_ViaOrderApi…` |
| 8 | Tách dữ liệu đơn hàng và tồn kho theo service | Hai PostgreSQL riêng (`order_db`, `inventory_db`), không join chéo | `\dt` mỗi DB chỉ có bảng của service đó |

## 3. API tối thiểu của đề

| Loại | Yêu cầu | Trạng thái |
|---|---|---|
| REST client | `POST /orders` | Có |
| REST client | `GET /orders/{id}` | Có |
| REST client | `GET /products` | **Đã bổ sung** (trước đó chỉ có ở Inventory `:8081`, không có ở Order API) |
| gRPC | Kiểm tra tồn kho | `CheckStock` |
| gRPC | Giữ/trừ tồn kho | `ReserveStock` (+ `ReleaseStock`, `CommitStock`) |
| gRPC | Tra cứu tồn kho | `ListProducts` (mới) |
| Dữ liệu tối thiểu | Sản phẩm, số lượng tồn, đơn hàng, trạng thái xử lý | `products`, `inventory`, `stock_reservations`, `orders`, `order_items` |

## 4. Quyết định thiết kế đáng nêu khi bảo vệ

- **"Giữ hoặc trừ"**: chọn *giữ* (`ReserveStock`) khi đặt đơn; `CommitStock` có sẵn ở Inventory để chốt trừ hẳn nếu cần mở rộng (ví dụ khi giao hàng).
- **Idempotent**: khóa `ORD-{id}` nên Order Service gọi lại (retry/bù trừ) không trừ kho hai lần.
- **Đơn bị từ chối vẫn được lưu** với `reject_reason` để tra cứu lại bằng `GET /orders/{id}`.

