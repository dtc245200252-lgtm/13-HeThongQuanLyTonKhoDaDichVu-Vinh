# Báo cáo Kiểm thử Sprint 1 — Task 1.16

## 1. Tổng hợp kết quả thực thi (`dotnet test InventorySystem.slnx`)

- **Framework**: `.NET 10.0` (`xUnit 2.9.3`, `WebApplicationFactory`, `Testcontainers.PostgreSql 4.17.0` với `postgres:17-alpine`)
- **Tổng số bài kiểm thử**: **11 / 11 PASSED** (`0 Failed`, `0 Skipped`, `0 Build Warnings`)

## 2. Danh sách kịch bản đã kiểm chứng

| Nhóm | Kịch bản test | Kết quả |
|---|---|---|
| **Unit Test (`Repository` + `Service`)** | Tạo sản phẩm tự động khởi tạo `inventory(available=0, reserved=0, version=1)` và chuẩn hóa khoảng trắng (`Trim`) | PASS |
| **Unit Test (`Validation` - 4 cases)** | Từ chối `sku` rỗng, `name` rỗng/trắng, `price = 0`, `price < 0` với mã `400 VALIDATION_ERROR` | PASS |
| **Unit Test (`Duplicate SKU`)** | Chặn tạo trùng `sku` với mã `409 DUPLICATE_SKU` | PASS |
| **Unit Test (`Reservation Guard`)** | Chặn xóa sản phẩm đang có bản ghi `RESERVED` với mã `409 PRODUCT_HAS_RESERVATION` | PASS |
| **Unit Test (`Optimistic Lock & Stock`)** | `Set` + `Adjust` tăng `version` (`1 -> 2 -> 3`), bắt lỗi sai `version` (`409 VERSION_CONFLICT`) và trừ âm kho (`400 NEGATIVE_STOCK`) | PASS |
| **Testcontainers Integration** | Chạy tự động migration `V1` + `V2` trên PostgreSQL 17 thật, nạp đúng 15 sản phẩm mẫu & phân trang (`page=1&pageSize=10`) | PASS |
| **API End-to-End (`Products`)** | `POST /products` (`201` + `Location` + `X-Trace-Id`), `PUT /products/{id}` (`200`), chặn `DELETE /products/15` có reservation (`409`), cho phép `DELETE` sản phẩm mới (`204` -> `404`) | PASS |
| **API End-to-End (`Inventory & Monitoring`)** | `GET /inventory/1`, `PUT /inventory/1`, `POST /inventory/1/adjust`, kiểm tra xung đột `version` (`409`), xác minh `/metrics` Prometheus và `/openapi/v1.json` | PASS |

## 3. Bộ sưu tập Postman

- Đường dẫn: `docs/postman/sprint1-inventory.postman_collection.json`
- Bao gồm 3 nhóm: `1. Health & Metrics`, `2. Products CRUD`, `3. Inventory Management` (có sẵn biến `{{baseUrl}}` = `http://localhost:8081` và header `X-Trace-Id`).

