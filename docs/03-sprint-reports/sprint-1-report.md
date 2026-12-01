# Báo cáo Kiểm thử & Biên bản Demo Sprint 1 (Tasks 1.1 – 1.17)

- **Trạng thái Sprint 1**: **HOÀN THÀNH (17/17 đầu việc)**
- **Kết quả Build & Test (`dotnet test InventorySystem.slnx`)**: **11/11 PASS** (`0 Warning`, `0 Error`)

---

## 1. Kết quả Kiểm thử Tự động (Task 1.16)

| Nhóm kiểm thử | Nội dung kiểm chứng | Kết quả |
|---|---|---|
| **Unit Test (`UnitTests.cs`)** | Tạo SP tự động sinh dòng `inventory(available=0, reserved=0, version=1)` & `Trim` dữ liệu | PASS |
| **Unit Test (`Validation` - 4 cases)** | Chặn `sku` rỗng, `name` rỗng, `price <= 0` trả `400 VALIDATION_ERROR` | PASS |
| **Unit Test (`Duplicate SKU`)** | Chặn trùng `sku` trả `409 DUPLICATE_SKU` | PASS |
| **Unit Test (`Reservation Guard`)** | Chặn xóa SP đang có `RESERVED` trả `409 PRODUCT_HAS_RESERVATION` | PASS |
| **Unit Test (`Optimistic Lock`)** | `Set` + `Adjust` tăng `version` (`1 -> 2 -> 3`), bắt lỗi sai `version` (`409`) và âm kho (`400`) | PASS |
| **Integration (`Testcontainers`)** | Nạp tự động Migration `V1` + `V2` trên `postgres:17-alpine` thật (15 sản phẩm mẫu + phân trang) | PASS |
| **API E2E (`Products`)** | `POST` (`201` + `Location` + `X-Trace-Id`), `PUT` (`200`), chặn `DELETE` SP có reservation (`409`), xóa SP mới (`204`) | PASS |
| **API E2E (`Inventory & Metrics`)** | `GET/PUT/POST adjust`, kiểm tra `/metrics` Prometheus và `/openapi/v1.json` | PASS |

---

## 2. Biên bản Demo Thực tế & Hạ tầng Giám sát (Task 1.17)

1. **Tạo sản phẩm & Điều chỉnh kho (`X-Trace-Id: sprint1-demo-2026`)**:
   - `POST /products`: Tạo `SKU-DEMO-016` (`Tai nghe Sony WH-1000XM5`, giá `6,990,000`) -> `id = 16`, `201 Created`.
   - `PUT /inventory/16`: Đặt kho `availableQty = 25` (`version: 1 -> 2`).
   - `POST /inventory/16/adjust`: Xuất kho `delta = -3` kèm lý do `"Xuat kho demo Sprint 1"` -> còn `22` (`version = 3`).
   - `DELETE /products/15`: Thử xóa `SKU-CAM-015` đang giữ hàng -> bị chặn đúng mã `409 PRODUCT_HAS_RESERVATION`.
2. **Giám sát**:
   - **Prometheus (`http://localhost:9091/targets`)**: 3/3 job (`prometheus`, `cadvisor`, `inventory-service`) trạng thái `UP`.
   - **Grafana (`http://localhost:3000`)**: Provision thành công datasource Prometheus + Loki và dashboard **"Container Overview"** (`uid: sprint1-container-overview`).
   - **Loki (`http://localhost:3100`)**: Truy vấn `{service="inventory-service"} |= "sprint1-demo-2026"` hiển thị đầy đủ JSON log.

---

## 3. Nhật ký Thao tác trên pgAdmin 4 (Ngắn gọn)

- **Kết nối đã tạo**: Nhóm `De Tai 13 - Quan Ly Ton Kho` gồm `Inventory DB (Port 5434)` và `Order DB (Port 5433)`.
- **Dữ liệu đã chỉnh**: Bảng `products`, dòng `id = 1` (`SKU-LAP-001`) -> sửa cột `description` thành `'Core i5-1335U, 16GB RAM, 512GB SSD [Kiem ke pgAdmin S1]'` và đối chiếu khớp qua `GET /products/1`.

