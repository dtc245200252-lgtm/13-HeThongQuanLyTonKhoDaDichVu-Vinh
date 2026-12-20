# Báo cáo Kiểm thử & Biên bản Demo Sprint 3 (Tasks 3.1 – 3.16)

- **Trạng thái Sprint 3**: **HOÀN THÀNH (16/16 đầu việc)**
- **Kết quả Build & Kiểm thử (`dotnet test InventorySystem.slnx`)**: **33/33 PASS** (`17` Inventory Tests + `16` Order Tests, `0 Warning`, `0 Error`)

---

## 1. Tổng kết 16 Đầu việc Sprint 3 (3.1 → 3.16)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **3.1** | Khởi tạo Order Service | Dựng `order-service/` chuẩn VS Code (`Order.Api`, `Order.Tests`), multi-stage `Dockerfile` + `HEALTHCHECK`, đưa vào `docker-compose.yml` cổng `8080` nối `order-db` (`5433`) | `order-service/`, `docker-compose.yml` |
| **3.2** | Thiết kế Order Entity & DB | Bảng `orders` & `order_items`, enum `PENDING / CONFIRMED / REJECTED / CANCELLED`, index `customer_id`, `status`, `created_at` | `docs/01-architecture/order-erd.md`, `V1__init_order_schema.sql` |
| **3.3** | Máy trạng thái đơn hàng | `OrderStateMachine` chỉ cho phép `PENDING->CONFIRMED`, `PENDING->REJECTED`, `CONFIRMED->CANCELLED`; chặn chuyển sai bằng `409` | `Models.cs` + 9 ca Unit Test |
| **3.4** | API tạo đơn hàng | `POST /orders` validate, tự động **gộp dòng trùng `product_id`**, trả `201 Created` kèm `order_id` & `status`; mở OpenAPI & Scalar `/docs` | `Program.cs`, `Services.cs` + Test |
| **3.5** | gRPC Client tới Inventory | HTTP/2 channel qua `InventoryGrpc__Address`, deadline `2.5s`, retry tối đa 3 lần cho `UNAVAILABLE`, `TracePropagationGrpcInterceptor` truyền `x-trace-id` | `GrpcInventoryClient.cs` + Mock gRPC Test |
| **3.6** | Kiểm tra tồn kho khi đặt | Gọi `CheckStock` lấy đơn giá và danh sách sản phẩm thiếu (`shortages`) trước khi giữ hàng | `Services.cs` + Test |
| **3.7** | Giữ hàng khi chấp nhận | Lưu đơn `PENDING` -> gọi `ReserveStock` với khóa idempotent `ORD-{id}` -> chuyển `CONFIRMED` | `Services.cs` + Test |
| **3.8** | Lưu đơn vào Order DB | Transaction lưu `orders` + `order_items`, chụp `unit_price` tại thời điểm đặt và tính `total_amount` chính xác | `Data.cs` + Testcontainers Test |
| **3.9** | Từ chối đơn khi thiếu hàng | Trả `422 INSUFFICIENT_STOCK` kèm danh sách thiếu, lưu đơn `REJECTED` kèm `reject_reason`, không để lại reservation | `Services.cs` + Test |
| **3.10** | Xử lý lỗi hạ tầng & bù trừ | Inventory ngừng/timeout trả `503 INVENTORY_UNAVAILABLE`, đơn chuyển `REJECTED`; nếu `Reserve` xong mà lưu DB lỗi thì gọi `ReleaseStock` bù trừ | `Services.cs` + Test |
| **3.11** | Hủy đơn hàng | `POST /orders/{id}/cancel` (`CONFIRMED -> CANCELLED`), gọi `ReleaseStock`, gọi lặp idempotent `200 OK`, chặn hủy đơn `REJECTED` (`409`) | `Program.cs`, `Services.cs` + Test |
| **3.12** | Giá trị đo cho Order Service | Xuất `orders_created_total{status}`, `order_create_duration_seconds`, `inventory_grpc_client_errors_total{method,code}`, `orders_by_status{status}`; thêm scrape job `order-service` | `infra/prometheus/prometheus.yml` |
| **3.13** | Log nghiệp vụ và truy vết | Log từng bước (Step 1/4 -> 4/4: nhận đơn, check, reserve, kết quả) kèm `order_id`, `trace_id` xuyên suốt 2 service trên Loki | `Services.cs`, `Middleware.cs` |
| **3.14** | Dashboard `"Order Service"` | Provision tự động dashboard: đơn/phút theo trạng thái, tỷ lệ từ chối, p95 tạo đơn, lỗi gRPC client, số đơn hiện tại & Loki error logs | `infra/grafana/dashboards/order-service.json` |
| **3.15** | Kiểm thử Sprint 3 | **16/16 Order Tests PASS** (Unit + Mock gRPC + Testcontainers PostgreSQL) + **17/17 Inventory Tests PASS**; kèm Postman Collection | `docs/02-api-and-postman/sprint3-orders.postman_collection.json` |
| **3.16** | Review & Demo Sprint 3 | Demo trọn luồng: đặt thành công `201`, thiếu hàng `422`, hủy đơn hoàn kho idempotent, tắt Inventory thấy `503` & bật lại bình thường | Biên bản dưới đây |

---

## 2. Biên bản Demo Thực tế Sprint 3 (Task 3.16)

1. **Đặt đơn thành công (`X-Trace-Id: sprint3-demo-2026`):**
   - Sản phẩm `id = 10` trước đặt: `available = 60, reserved = 0`.
   - `POST /orders` (`DEMO-S3-OK`, SP10 x 2) -> `201 Created`, `order_id = 4`, `ORD-4`, `status = CONFIRMED`, `total_amount = 5,700,000`.
   - Sản phẩm `id = 10` sau đặt: `available = 58, reserved = 2`.
2. **Đặt đơn thiếu hàng:**
   - `POST /orders` (`DEMO-S3-SHORT`, SP3 x 999) -> `422 Unprocessable Entity`, `code = INSUFFICIENT_STOCK`, `order_id = 5`, `status = REJECTED`, `shortages: [{product_id:3, sku:SKU-LAP-003, requested_qty:999, available_qty:8}]`.
3. **Hủy đơn hoàn hàng (idempotent):**
   - `POST /orders/4/cancel` lần 1 -> `200 OK`, `status = CANCELLED`.
   - `POST /orders/4/cancel` lần 2 -> `200 OK`, `status = CANCELLED` (không lỗi).
   - Sản phẩm `id = 10` sau hủy: hoàn về đúng `available = 60, reserved = 0`.
4. **Tắt `Inventory Service` kiểm thử lỗi hạ tầng:**
   - Chạy `docker compose stop inventory-service`.
   - `POST /orders` (`DEMO-S3-OUTAGE`) -> `503 Service Unavailable`, `code = INVENTORY_UNAVAILABLE`, `grpc_status = Unavailable`.
   - Chạy `docker compose start inventory-service` -> dịch vụ tự phục hồi `healthy`.
5. **Đối chiếu Giám sát (Prometheus, Grafana & Loki):**
   - **Prometheus (`http://localhost:9091/targets`)**: **4/4 targets `UP`** (`prometheus`, `cadvisor`, `inventory-service`, `order-service`).
   - Ghi nhận metric thật: `orders_created_total{CONFIRMED}=1`, `orders_created_total{REJECTED}=1`, `orders_by_status{PENDING=0, CONFIRMED=2, REJECTED=2, CANCELLED=1}`, `inventory_grpc_client_errors_total{CheckStock,Unavailable}=1`.
   - **Grafana (`http://localhost:3000/d/sprint3-order-service`)**: Dashboard **`"Order Service"`** hiển thị đủ 6 panel.
   - **Loki (`http://localhost:3100`)**: Truy vấn `{service=~"order-service|inventory-service"} |= "sprint3-demo-2026"` trả về chuỗi log JSON xuyên suốt hai service.

---

## 3. Đối chiếu với Đề tài (đã rà soát & bổ sung)

- Đã bổ sung RPC `ListProducts` (`proto/inventory.proto`) và `GET /products` trên **Order API (`:8080`)** kèm `available_qty`, `reserved_qty` để khớp 100% 3 REST tối thiểu của đề. Chi tiết tại `docs/01-architecture/architecture.md`.
- **Thao tác pgAdmin 4**: Không chỉnh sửa tay dữ liệu nào trong Sprint 3; toàn bộ dữ liệu `orders` (`id=1..5`) và `stock_reservations` sinh từ luồng API/gRPC thực tế.
