# Báo cáo Hoàn thành Sprint 4 — Tra cứu, Giám sát hoàn chỉnh, Chịu tải & Bảo vệ (Tasks 4.1 – 4.17)

- **Trạng thái Sprint 4**: **HOÀN THÀNH (17/17 đầu việc)** — **Toàn dự án: 65/65 đầu việc**
- **Kết quả Build & Kiểm thử (`dotnet test InventorySystem.slnx`)**: **35/35 PASS** (`17` Inventory + `18` Order, `0 Warning`, `0 Error`)

---

## 1. Tổng kết 17 Đầu việc Sprint 4 (4.1 → 4.17)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **4.1** | API danh sách đơn hàng | `GET /orders` phân trang, lọc `status`, `customerId`, `from`, `to`, sắp xếp mới nhất trước | `Program.cs`, `Data.cs`, `Services.cs` + Test |
| **4.2** | API chi tiết đơn hàng | `GET /orders/{id}` trả đơn, dòng hàng, trạng thái, `reject_reason`; `404` khi không có | Đã kiểm chứng |
| **4.3** | API tra cứu tồn kho hiện tại | `GET /inventory/{productId}` (quản trị `:8081`) & `GET /products` kèm tồn kho qua gRPC (`:8080`), không đọc chéo DB | Đã kiểm chứng |
| **4.4** | Hoàn thiện API sản phẩm | Phân trang, tìm `keyword` (tên/sku), lọc `inStock`, sắp xếp `sort` (`price_asc`, `price_desc`, `name`, `stock_*`) | `inventory.proto`, `GrpcService.cs`, `Order.Api` |
| **4.5** | Job dọn đơn `PENDING` quá hạn | `PendingOrderCleanupJob` (`BackgroundService`) quét đơn `PENDING > 5 phút`, gọi `ReleaseStock`, chuyển `REJECTED (PENDING_TIMEOUT)`, metric `orders_expired_cleaned_total` | `PendingOrderCleanupJob.cs` + Test |
| **4.6** | Kiểm tra luồng 2 service | 4 sơ đồ tuần tự (thành công, thiếu hàng `422`, lỗi `503`/bù trừ, hủy đơn idempotent) | `docs/01-architecture/sequence-flows.md` |
| **4.7** | Test đặt hàng thành công | E2E `POST /orders` → `201 CONFIRMED`, trừ `available_qty`, tăng `reserved_qty`, tạo `RESERVED` | `IntegrationTests.cs` |
| **4.8** | Test đặt hàng thất bại | Thiếu hàng (`422`), SP không tồn tại (`404`), sai dữ liệu (`400`), Inventory tắt (`503`), timeout; không rò rỉ reservation | `IntegrationTests.cs` |
| **4.9** | Test tích hợp Order + Inventory | Testcontainers PostgreSQL 17 + Mock gRPC + Live Docker E2E (idempotent, hủy đơn, bù trừ) | **35/35 PASS** |
| **4.10** | Kiểm thử tải & đồng thời (`k6`) | **150 VUs** đặt cùng SP `SKU-K6-LOAD` (tồn kho = `20`) → đúng **`20` đơn `201`**, **`130` đơn `422`**, **`0` lỗi 5xx**, `p95 = 4.88s`, `29.6 req/s`, **`0` bán lố** | `infra/loadtest/k6-oversell-test.js` |
| **4.11** | Dashboard `"System Overview"` | Màn hình tổng hợp: UP/DOWN, đơn/phút, tỷ lệ lỗi 5xx, p95 end-to-end, CPU/RAM container, active reservations & Loki logs | `infra/grafana/dashboards/system-overview.json` |
| **4.12** | Cảnh báo Prometheus | 5 rule: `ServiceDown`, `HighHttp5xxErrorRate`, `HighOrderLatencyP95`, `HighContainerMemoryUsage`, `OrderRejectionSpike` | `infra/prometheus/alert-rules.yml` |
| **4.13** | Kiểm thử hệ thống giám sát | Tắt `inventory-service` → xác nhận `ServiceDown` chuyển **`state = pending`** trên Prometheus & log hiển thị trên Loki | Biên bản dưới đây |
| **4.14** | Bảo mật & cấu hình | Tách `.env`, đổi mật khẩu Grafana, retention 7 ngày, không log secret | `docs/04-defense-ictu/security-checklist.md` |
| **4.15** | Tài liệu API | Tổng hợp OpenAPI/Scalar, `.proto`, `grpcurl`, bảng mã lỗi, Postman Collections | `docs/02-api-and-postman/README.md` |
| **4.16** | Hướng dẫn triển khai | Yêu cầu hệ thống, lệnh chạy 1 bước, cổng dịch vụ, tài khoản, xem dashboard/log, xử lý sự cố | `docs/04-defense-ictu/deploy.md` |
| **4.17** | Báo cáo & Demo cuối | **Slide bảo vệ 12 trang**, **Báo cáo Word chuẩn form ICTU**, **Kịch bản Demo 10 phút** | `docs/04-defense-ictu/` |

---

## 2. Số liệu Kiểm thử tải `k6` Thực tế (Task 4.10)

- **Sản phẩm kiểm thử**: `id = 17` (`SKU-K6-LOAD`), tồn kho ban đầu = **`20`**.
- **Kịch bản**: `150` Virtual Users đồng thời (`grafana/k6:latest` trong mạng Docker `inventory-net`).
- **Kết quả**:
  - `checks_succeeded`: **`150 / 150 (100.00%)`** (tất cả đều trả `201` hoặc `422`, **0 lỗi 5xx**).
  - `orders_confirmed` (`201`): **`20`**.
  - `orders_rejected_422` (`422`): **`130`**.
  - Độ trễ: `avg = 4.16s`, `min = 3.51s`, `med = 4.26s`, **`p(95) = 4.88s`**, `max = 5.03s` (trong tổng `5.1s`, `29.64 req/s`).
  - Đối chiếu trực tiếp `inventory_db` (`localhost:5434`): `available_qty = 0`, `reserved_qty = 20`, `total_qty = 20`, số dòng `RESERVED` trong `stock_reservations` = **`20`** (**không bán lố**).

## 3. Sản phẩm Bảo vệ Cuối kỳ (Task 4.17)

- **Slide thuyết trình (12 trang, 16:9):** `docs/04-defense-ictu/Slide_BaoVe_DeTai13.pptx`
- **Báo cáo Word chuẩn form ICTU:** `docs/04-defense-ictu/BaoCao_DeTai13_ICTU.docx`
- **Kịch bản Demo 10 phút:** `docs/04-defense-ictu/kich-ban-demo-10-phut.md`
- **Thao tác pgAdmin 4:** Không chỉnh sửa tay dữ liệu nào trong Sprint 4; chỉ tạo thêm SP kiểm thử tải `SKU-K6-LOAD` qua REST API (`:8081`) và đối chiếu kết quả `20` dòng `RESERVED` trên `inventory_db`.
