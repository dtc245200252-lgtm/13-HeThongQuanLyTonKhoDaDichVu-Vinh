# Báo cáo Sprint 2 — Inventory Service độc lập & Giao tiếp gRPC

- **Trạng thái hiện tại**: **ĐÃ HOÀN THÀNH NỬA ĐẦU SPRINT 2 (8/15 đầu việc: 2.1 → 2.8)**
- **Kết quả Build & Kiểm thử (`dotnet test InventorySystem.slnx`)**: **13/13 PASS** (`0 Warning`, `0 Error`)

---

## 1. Bảng Tiến độ Nửa đầu Sprint 2 (Tasks 2.1 → 2.8)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **2.1** | Thiết kế file `.proto` | Định nghĩa `package inventory.v1`, `InventoryService` (`CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock`) kèm báo giá & danh sách thiếu hàng | `proto/inventory.proto` |
| **2.2** | Quy ước lỗi gRPC | Ánh xạ đầy đủ `INVALID_ARGUMENT`, `NOT_FOUND`, `FAILED_PRECONDITION`, `ALREADY_EXISTS` / Idempotent, `DEADLINE_EXCEEDED`, `UNAVAILABLE` | `docs/02-api-and-postman/error-codes.md` |
| **2.3** | Sinh code từ `proto` | Cấu hình `Grpc.Tools` sinh stub C# tự động từ `proto/inventory.proto` và cấu hình `proto/buf.yaml` kiểm tra chuẩn `buf lint` | `Inventory.Api.csproj`, `proto/buf.yaml` |
| **2.4** | Dựng gRPC Server | Mở song song cổng **`9090` (HTTP/2 gRPC)** và **`8081` (HTTP/1.1 REST)** trên Kestrel; tích hợp chuẩn `grpc.health.v1` & Server Reflection | `Program.cs`, `docker-compose.yml` |
| **2.5** | Kiểm tra tồn kho (`CheckStock`) | Truy vấn `AsNoTracking()` đối chiếu `available_qty`, trả báo giá `quotes` và mặt hàng thiếu `shortages`, không biến đổi DB | `GrpcService.cs` + Test |
| **2.6** | Giữ hàng (`ReserveStock`) | Khóa dòng `SELECT ... FOR UPDATE` sắp xếp theo `product_id` tăng dần chống deadlock; transaction tất cả hoặc không gì cả | `GrpcService.cs` + Test |
| **2.7** | Tính Idempotent cho `Reserve` | Cùng `order_id` đang `RESERVED` khớp danh sách hàng trả kết quả thành công cũ (`is_idempotent = true`), không trừ kho lần hai | `GrpcService.cs` + Test |
| **2.8** | Giải phóng hàng (`ReleaseStock`) | Hoàn `available_qty`, giảm `reserved_qty`, chuyển trạng thái `RELEASED`; gọi lặp an toàn không sinh lỗi (`released_items = 0`) | `GrpcService.cs` + Test |

---

## 2. Phần việc Nửa sau Sprint 2 (Tasks 2.9 → 2.15 — Chờ thực hiện tiếp)

- **2.9**: Bộ kiểm thử biên số lượng không hợp lệ (âm, 0, trùng `product_id`, vượt trần, SP không tồn tại).
- **2.10**: Kiểm thử đồng thời 50–100 luồng cùng giữ hàng cho tồn kho = 10 (đúng 10 thành công, không bán lố).
- **2.11**: gRPC Server Interceptor ghi JSON log (`method`, `order_id`, `trace_id`, thời gian xử lý, `StatusCode`).
- **2.12**: Metric gRPC cho Prometheus (`grpc_server_handled_total`, histogram latency, `stock_reserve_total`, gauge số reservation đang giữ).
- **2.13**: Dashboard Grafana `"Inventory Service"` (request rate, error rate, p95 latency, thiếu hàng, Loki log lỗi).
- **2.14 & 2.15**: Kiểm thử với `grpcurl`/deadline, tài liệu `docs/02-api-and-postman/grpc-examples.md`, Demo & chốt Push Sprint 2.
