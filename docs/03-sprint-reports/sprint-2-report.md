# Báo cáo Kiểm thử & Biên bản Demo Sprint 2 (Tasks 2.1 – 2.15)

- **Trạng thái Sprint 2**: **HOÀN THÀNH (15/15 đầu việc)**
- **Kết quả Build, `buf lint` & Kiểm thử (`dotnet test InventorySystem.slnx`)**: **`buf lint` 0 lỗi**, **`16/16 PASS`** (`0 Warning`, `0 Error`)

---

## 1. Tổng kết 15 Đầu việc Sprint 2 (2.1 → 2.15)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **2.1** | Thiết kế file `.proto` | `package inventory.v1`, service `InventoryService` gồm `CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock` | `proto/inventory.proto` |
| **2.2** | Quy ước lỗi gRPC | Ánh xạ chuẩn `INVALID_ARGUMENT`, `NOT_FOUND`, `FAILED_PRECONDITION`, `ALREADY_EXISTS` / Idempotent, `DEADLINE_EXCEEDED`, `UNAVAILABLE` | `docs/02-api-and-postman/error-codes.md` |
| **2.3** | Sinh code từ `proto` | Cấu hình `Grpc.Tools` sinh stub C# dùng chung & kiểm chứng tương thích bằng `buf lint` (`0 issues`) | `Inventory.Api.csproj`, `proto/buf.yaml` |
| **2.4** | Dựng gRPC Server | Mở song song cổng **`9090` (HTTP/2 h2c)** và **`8081` (HTTP/1.1 REST)**; bật `grpc.health.v1` & Server Reflection | `Program.cs`, `docker-compose.yml` |
| **2.5** | Kiểm tra tồn kho (`CheckStock`) | Truy vấn chỉ đọc `AsNoTracking()`, trả báo giá `quotes` và mặt hàng thiếu `shortages`, không đổi dữ liệu | `GrpcService.cs` + Test |
| **2.6** | Giữ hàng (`ReserveStock`) | Khóa dòng `SELECT ... FOR UPDATE` sắp xếp `product_id` tăng dần chống deadlock; transaction tất cả hoặc không gì cả | `GrpcService.cs` + Test |
| **2.7** | Tính Idempotent cho `Reserve` | Gọi lặp cùng `order_id` đang `RESERVED` trả kết quả cũ (`is_idempotent = true`), không trừ kho lần hai; `UNIQUE(order_id, product_id)` | `GrpcService.cs` + Test |
| **2.8** | Giải phóng hàng (`ReleaseStock`) | Hoàn `available_qty`, giảm `reserved_qty`, chuyển `RELEASED`; gọi lặp không gây lỗi (`released_items = 0`) | `GrpcService.cs` + Test |
| **2.9** | Xử lý số lượng không hợp lệ | Chặn `quantity <= 0`, `> 10000`, danh sách rỗng, `order_id` rỗng, trùng `product_id` (`INVALID_ARGUMENT`), SP không tồn tại (`NOT_FOUND`) | `IntegrationTests.cs` (6 ca biên) |
| **2.10** | Kiểm thử đồng thời | Chạy **80 luồng đồng thời** giữ hàng trên sản phẩm tồn kho = `10` -> đúng **`10` thành công**, **`70` `FailedPrecondition`**, `available=0, reserved=10, total=10` (không bán lố, không âm) | `IntegrationTests.cs` |
| **2.11** | Interceptor cho gRPC | `GrpcObservabilityInterceptor` gắn `x-trace-id` từ metadata, trích `order_id`, xuất JSON log, bắt lỗi ngoài dự kiến | `GrpcService.cs` + Test |
| **2.12** | Metric gRPC cho Prometheus | Xuất đủ `grpc_server_handled_total{method,code}`, `grpc_server_handling_seconds`, `stock_reserve_total{result}`, `stock_active_reservations` | `/metrics` -> Prometheus |
| **2.13** | Dashboard `"Inventory Service"` | Provision tự động dashboard gồm request rate, error rate, p95 latency theo method, thiếu hàng, .NET heap & Loki error logs | `infra/grafana/dashboards/inventory-service.json` |
| **2.14** | Kiểm thử gRPC & Tài liệu | Test `DeadlineExceeded` (quá khứ & giữa chừng), `CancellationToken`, test thực tế với `grpcurl` và viết bộ lệnh mẫu | `docs/02-api-and-postman/grpc-examples.md` |
| **2.15** | Review & Demo Sprint 2 | Demo `Check -> Reserve -> Reserve lặp Idempotent -> Release -> Insufficient Stock` qua `grpcurl`, đối chiếu DB, Prometheus p95, Grafana & Loki | Biên bản dưới đây |

---

## 2. Biên bản Demo Thực tế Sprint 2 (`x-trace-id: sprint2-demo-2026`)

1. **Thực thi chuỗi lệnh `grpcurl` trực tiếp vào cổng `9090`:**
   - `CheckStock` (`ORD-DEMO-S2`, `product_id = 2, qty = 2`): trả `success = true`, `sku = SKU-LAP-002`, `available_qty = 10`.
   - `ReserveStock` lần 1 (`ORD-DEMO-S2`): trả `success = true, reason = "RESERVED"`.
   - `ReserveStock` lần 2 (`ORD-DEMO-S2` gọi lặp): trả `success = true, is_idempotent = true, reason = "ALREADY_RESERVED_IDEMPOTENT"` (tồn kho không bị trừ lần 2).
   - `ReleaseStock` (`ORD-DEMO-S2`): trả `success = true, released_items = 1, reason = "RELEASED"` (tồn kho `SKU-LAP-002` hoàn về đủ `10`).
   - `ReserveStock` thiếu hàng (`ORD-DEMO-S2-SHORT`, `product_id = 3, qty = 999`): trả `Code: FailedPrecondition`.
2. **Đối chiếu CSDL qua kết nối pgAdmin / PostgreSQL (`localhost:5434`):**
   - Bảng `stock_reservations` ghi nhận bản ghi `id = 2 | order_id = ORD-DEMO-S2 | product_id = 2 | qty = 2 | status = RELEASED` bên cạnh `ORD-SEED-001` (`RESERVED`). *(Không chỉnh sửa tay dữ liệu nào trong Sprint 2 — toàn bộ sinh từ luồng nghiệp vụ gRPC).*
3. **Đối chiếu Prometheus, Grafana & Loki:**
   - **Prometheus (`http://localhost:9091`)**: Ghi nhận đủ `grpc_server_handled_total`, `stock_reserve_total{result="reserved"|"idempotent"|"insufficient_stock"}`, `stock_active_reservations = 1`.
   - **Grafana (`http://localhost:3000/d/sprint2-inventory-service`)**: Hiển thị trực quan Dashboard **`"Inventory Service"`** với p95 latency, request rate và tỉ lệ thiếu hàng.
   - **Loki (`http://localhost:3100`)**: Truy vấn `{service="inventory-service"} |= "sprint2-demo-2026"` hiển thị đầy đủ chuỗi JSON log gRPC kèm `order_id` và `grpc_code`.
