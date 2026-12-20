# Báo cáo Sprint 3 — Order Service & Tích hợp với Inventory qua gRPC

- **Trạng thái hiện tại**: **ĐÃ HOÀN THÀNH NỬA ĐẦU SPRINT 3 (8/16 đầu việc: 3.1 → 3.8)**
- **Kết quả Build & Kiểm thử (`dotnet test InventorySystem.slnx`)**: **30/30 PASS** (`17` Inventory Tests + `13` Order Tests, `0 Warning`, `0 Error`)

---

## 1. Bảng Tiến độ Nửa đầu Sprint 3 (Tasks 3.1 → 3.8)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **3.1** | Khởi tạo Order Service | Dựng `order-service/` chuẩn VS Code (`Order.Api`, `Order.Tests`), multi-stage `Dockerfile` + `HEALTHCHECK`, đưa vào `docker-compose.yml` cổng `8080` nối `order-db` (`5433`) | `order-service/`, `docker-compose.yml` |
| **3.2** | Thiết kế Order Entity & DB | Bảng `orders` & `order_items`, enum `PENDING / CONFIRMED / REJECTED / CANCELLED`, index `customer_id`, `status`, `created_at` | `docs/01-architecture/order-erd.md`, `V1__init_order_schema.sql` |
| **3.3** | Máy trạng thái đơn hàng | `OrderStateMachine` chỉ cho phép `PENDING->CONFIRMED`, `PENDING->REJECTED`, `CONFIRMED->CANCELLED`; chặn chuyển sai bằng lỗi `409` | `Models.cs` + 9 ca Unit Test |
| **3.4** | API tạo đơn hàng | `POST /orders` nhận `customer_id` và `items`, validate đầu vào, tự động **gộp dòng trùng `product_id`**, trả `201 Created` kèm `order_id` & `status`; mở OpenAPI & Scalar `/docs` | `Program.cs`, `Services.cs` + Test |
| **3.5** | gRPC Client tới Inventory | Tái sử dụng HTTP/2 channel qua biến môi trường `InventoryGrpc__Address`, deadline `2.5s`, tự động retry tối đa 3 lần cho lỗi `UNAVAILABLE`, `TracePropagationGrpcInterceptor` truyền `x-trace-id` | `GrpcInventoryClient.cs` + Test với Mock gRPC Server |
| **3.6** | Kiểm tra tồn kho khi đặt | Gọi `CheckStock` trước khi giữ hàng để lấy đơn giá và kiểm tra danh sách sản phẩm thiếu (`shortages`) | `Services.cs` + Test |
| **3.7** | Giữ hàng khi chấp nhận | Lưu đơn `PENDING` -> gọi `ReserveStock` với khóa idempotent cố định `ORD-{id}` -> chuyển `CONFIRMED` | `Services.cs` + Test |
| **3.8** | Lưu đơn vào Order DB | Transaction lưu `orders` + `order_items`, chụp `unit_price` tại thời điểm đặt và tính `total_amount` chính xác | `Data.cs` + Testcontainers Test |

---

## 2. Phần việc Nửa sau Sprint 3 (Tasks 3.9 → 3.16 — Chờ thực hiện tiếp)

- **3.9 & 3.10**: Kiểm thử chuyên sâu từ chối đơn thiếu hàng (`422` kèm danh sách thiếu, không rò rỉ reservation) & lỗi hạ tầng/bù trừ `ReleaseStock` khi lỗi DB (`503 INVENTORY_UNAVAILABLE`).
- **3.11**: API hủy đơn hàng `POST /orders/{id}/cancel` (gọi `ReleaseStock`, cập nhật `CANCELLED`, gọi lặp không lỗi).
- **3.12**: Prometheus Metrics cho `Order Service` (`orders_created_total{status}`, histogram tạo đơn, `inventory_grpc_client_errors_total`, gauge đơn theo trạng thái) & thêm scrape job `order-service`.
- **3.13 & 3.14**: Log nghiệp vụ truy vết xuyên suốt 2 service qua cùng `trace_id` trên Loki & Dashboard Grafana `"Order Service"`.
- **3.15 & 3.16**: Bộ Postman Collection đặt/hủy đơn, Demo thực tế (đơn thành công, thiếu hàng, tắt Inventory thấy `503`, hủy đơn hoàn kho) & chốt Push Sprint 3.
