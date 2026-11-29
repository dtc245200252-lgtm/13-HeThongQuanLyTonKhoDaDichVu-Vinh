# Biên bản Review & Demo Sprint 1 — Task 1.17

- **Thời gian thực hiện**: 30/11/2026
- **Trạng thái container (`docker compose ps`)**: 8/8 container hoạt động ổn định (`inventory-service`, `inventory-db`, `order-db`, `cadvisor` ở trạng thái `healthy`; `prometheus`, `loki`, `promtail`, `grafana` ở trạng thái `Up`).

## 1. Kịch bản Demo Nghiệp vụ (`X-Trace-Id: sprint1-demo-2026`)

1. **Tạo sản phẩm mới (`POST /products`)**:
   - Payload: `sku = SKU-DEMO-016`, `name = Tai nghe Sony WH-1000XM5`, `price = 6990000`.
   - Kết quả: `201 Created`, sinh `id = 16`, tự khởi tạo tồn kho `available = 0, reserved = 0, version = 1`.
2. **Đặt lại & Điều chỉnh tồn kho (`PUT /inventory/16` & `POST /inventory/16/adjust`)**:
   - Đặt lại `availableQty = 25` (`version: 1 -> 2`).
   - Xuất kho `delta = -3` kèm lý do `"Xuat kho demo Sprint 1"` (`version: 2 -> 3`, còn `available = 22, total = 22`).
3. **Kiểm chứng bảo vệ sản phẩm đang giữ hàng (`DELETE /products/15`)**:
   - Gọi xóa sản phẩm `id = 15` (`SKU-CAM-015` đang có bản ghi `RESERVED` mã `ORD-SEED-001`).
   - Kết quả: Chặn xóa với mã `409 Conflict` (`code = PRODUCT_HAS_RESERVATION`, `trace_id = sprint1-demo-2026`).

## 2. Nhật ký thao tác qua pgAdmin 4 / PostgreSQL (`localhost:5434`)

- **Cấu hình kết nối pgAdmin 4**: Đã thêm nhóm server `De Tai 13 - Quan Ly Ton Kho` gồm `Inventory DB (Port 5434)` và `Order DB (Port 5433)` vào `pgAdmin 4` (tự động nạp mật khẩu qua `%APPDATA%\postgresql\pgpass.conf`).
- **Thao tác chỉnh sửa dữ liệu**:
  - Bảng: `products`, bản ghi `id = 1` (`sku = 'SKU-LAP-001'`).
  - Cột sửa: `description` đổi từ `'Core i5-1335U, 16GB RAM, 512GB SSD'` sang `'Core i5-1335U, 16GB RAM, 512GB SSD [Kiem ke pgAdmin S1]'`, cập nhật `updated_at = NOW()`.
  - Kiểm chứng qua `GET http://localhost:8081/products/1`: phản hồi đúng dữ liệu vừa cập nhật.

## 3. Kiểm chứng Hạ tầng Giám sát & Truy vết Log

- **Prometheus (`http://localhost:9091/targets`)**: Cả 3 scrape jobs (`prometheus`, `cadvisor`, `inventory-service`) đều báo **`UP`**.
- **Grafana (`http://localhost:3000`)**: Tự động nạp 2 datasource (`Prometheus`, `Loki`) và dashboard **`Container Overview`** (`uid: sprint1-container-overview`) hiển thị CPU, RAM, Network RX/TX, Disk I/O từng container và HTTP request rate.
- **Loki (`http://localhost:3100`)**: Truy vấn LogQL `{service="inventory-service"} |= "sprint1-demo-2026"` trả về đầy đủ chuỗi JSON log tạo sản phẩm, điều chỉnh kho và cảnh báo `409 PRODUCT_HAS_RESERVATION` theo đúng `trace_id`.
