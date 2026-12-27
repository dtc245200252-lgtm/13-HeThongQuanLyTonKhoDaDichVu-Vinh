# Tổng hợp Tài liệu API — Đề tài 13 (Task 4.15)

## 1. REST API Phía Client — `Order Service` (`http://localhost:8080`)
- **Giao diện tương tác (Scalar UI)**: `http://localhost:8080/docs`
- **OpenAPI JSON**: `http://localhost:8080/openapi/v1.json`

| Phương thức | Đường dẫn | Mô tả | Mã phản hồi |
|---|---|---|---|
| `GET` | `/health` | Trạng thái dịch vụ | `200` |
| `GET` | `/metrics` | Metric Prometheus của `Order Service` | `200` |
| `GET` | `/products?page=&pageSize=&keyword=&inStock=&sort=` | Danh sách sản phẩm kèm `available_qty`, `reserved_qty` (gọi gRPC `ListProducts`) | `200`, `400`, `503` |
| `POST` | `/orders` | Tạo đơn hàng (gộp SP trùng, `CheckStock` → lưu `PENDING` → `ReserveStock` → `CONFIRMED`) | `201`, `400`, `404`, `422`, `503` |
| `GET` | `/orders?page=&pageSize=&status=&customerId=&from=&to=` | Danh sách đơn hàng phân trang, lọc, mới nhất trước | `200`, `400` |
| `GET` | `/orders/{id}` | Chi tiết đơn hàng, các dòng hàng, trạng thái, `reject_reason` | `200`, `404` |
| `POST` | `/orders/{id}/cancel` | Hủy đơn `CONFIRMED -> CANCELLED`, hoàn kho (gọi lặp idempotent) | `200`, `404`, `409`, `503` |

## 2. REST API Quản trị kho — `Inventory Service` (`http://localhost:8081`)
- **Giao diện tương tác (Scalar UI)**: `http://localhost:8081/docs`
- **OpenAPI JSON**: `http://localhost:8081/openapi/v1.json`
- Endpoints: `GET/POST/PUT/DELETE /products`, `GET/PUT /inventory/{productId}`, `POST /inventory/{productId}/adjust`, `GET /health`, `GET /metrics`.

## 3. Hợp đồng gRPC Nội bộ (`inventory-service:9090`)
- File gốc: `proto/inventory.proto` (`package inventory.v1`, đã pass `buf lint`).
- Các thủ tục RPC: `CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock`, `ListProducts`, `grpc.health.v1.Health/Check`.
- Ví dụ lệnh `grpcurl`: `docs/02-api-and-postman/grpc-examples.md`.

## 4. Bảng mã lỗi & Bộ Postman Collection cuối cùng
- **Bảng mã lỗi chuẩn REST + gRPC**: `docs/02-api-and-postman/error-codes.md`.
- **Postman Inventory (Sprint 1)**: `docs/02-api-and-postman/sprint1-inventory.postman_collection.json`.
- **Postman Order (Sprint 3–4)**: `docs/02-api-and-postman/sprint3-orders.postman_collection.json`.

