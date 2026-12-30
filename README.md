# Đề tài 13: Hệ thống quản lý hàng tồn kho đa dịch vụ

- **Tên:** Thào Quang Vinh
- **MSV:** DTC245200252

Hệ thống phân tán gồm **Order Service** và **Inventory Service** giao tiếp qua **gRPC** (mỗi dịch vụ một CSDL PostgreSQL độc lập), tích hợp giám sát toàn diện bằng **Prometheus, Grafana, cAdvisor, Loki & Promtail**.

 Triển khai theo đúng phương pháp 8 bài thực hành môn *Phát triển ứng dụng phân tán*: **.NET 10 (`net10.0`) ASP.NET Core Minimal API**, solution `.slnx`, `record` DTOs ngắn gọn, cấu hình phân lớp, multi-stage `Dockerfile` có `HEALTHCHECK`, và JSON logging xuyên suốt theo `trace_id`.

---

## 1. Bản đồ Tra cứu Nhanh Dự án (Muốn kiểm tra gì → Mở đâu?)

| Nhu cầu tra cứu | Nơi mở xem ngay | Sprint cập nhật |
|---|---|---|
| **Chạy toàn bộ hệ thống & xem biến môi trường** | `docker-compose.yml`, `.env.example` | Sprint 1 → 4 |
| **Code API & Nghiệp vụ Tồn kho (REST + gRPC)** | `inventory-service/Inventory.Api/Program.cs`, `GrpcService.cs`, `Services.cs`, `Data.cs` | Sprint 1, 2, 4 |
| **Script tạo bảng & dữ liệu mẫu Inventory DB** | `inventory-service/Inventory.Api/Migrations/` (`V1`, `V2`) | Sprint 1 |
| **Kiểm thử tự động Inventory (Unit + Testcontainers)** | `inventory-service/Inventory.Tests/` (`UnitTests.cs`, `IntegrationTests.cs`) | Sprint 1, 2 |
| **Hợp đồng giao tiếp `.proto` giữa 2 dịch vụ** | `proto/` (`inventory.proto`) | Sprint 2, 3 |
| **Code API & Nghiệp vụ Đơn hàng + gRPC Client** | `order-service/` (`Order.Api`, `Order.Tests`) | Sprint 3, 4 |
| **Cấu hình Prometheus, Grafana Dashboard, Loki** | `infra/prometheus/`, `infra/grafana/`, `infra/loki/`, `infra/promtail/` | Sprint 1 → 4 |
| **Sơ đồ kiến trúc & Đối chiếu 8 chức năng của đề** | `docs/01-architecture/architecture.md` | Sprint 1 → 4 |
| **Sơ đồ thiết kế CSDL (ERD) & Luồng Sequence** | `docs/01-architecture/` (`inventory-erd.md`, `order-erd.md`, ...) | Sprint 1, 3, 4 |
| **Bảng mã lỗi chuẩn & Bộ test Postman / grpcurl** | `docs/02-api-and-postman/` (`error-codes.md`, `grpc-examples.md`, `*.postman_collection.json`) | Sprint 1 → 4 |
| **Báo cáo Kiểm thử, Biên bản Demo & pgAdmin từng Sprint** | `docs/03-sprint-reports/` (`sprint-1-report.md` → `sprint-4-report.md`) | Sprint 1 → 4 |
| **Hướng dẫn vận hành, Báo cáo Word ICTU & Slide bảo vệ** | `docs/04-defense-ictu/` (`deploy.md`, Word ICTU, Slide `.pptx`) | Sprint 4 (4.16 – 4.17) |

---

## 2. Cấu trúc Cây Thư mục Chuẩn VS Code (Xuyên suốt 4 Sprint)

```text
13-HeThongQuanLyTonKhoDaDichVu-Vinh/
├── .vscode/
│   └── settings.json                  # Tắt Open Editors lộn xộn, hiển thị cây thư mục chuẩn VS Code
├── docs/
│   ├── 01-architecture/               # 1. Thiết kế kiến trúc, ERD Inventory DB (S1), Order DB (S3), Sequence (S4)
│   ├── 02-api-and-postman/            # 2. Mã lỗi chuẩn, Postman Collection, ví dụ lệnh grpcurl
│   ├── 03-sprint-reports/             # 3. Báo cáo kết quả Test, Demo & nhật ký pgAdmin của Sprint 1 -> 4
│   └── 04-defense-ictu/               # 4. Tài liệu triển khai, Báo cáo Word mẫu ICTU & Slide bảo vệ (S4)
├── proto/                             # Hợp đồng gRPC inventory.proto dùng chung (Sprint 2 & 3)
├── inventory-service/                 # DỊCH VỤ TỒN KHO (REST 8081 / gRPC 9090)
│   ├── Inventory.Api/                 # Project phẳng chuẩn VS Code Lab
│   │   ├── Migrations/                # V1__init_inventory_schema.sql, V2__seed_inventory_data.sql
│   │   ├── Models.cs                  # Entities + record DTOs
│   │   ├── Data.cs                    # InventoryDbContext + SqlMigrator + Repositories
│   │   ├── Services.cs                # ProductService + InventoryService (Optimistic Lock)
│   │   ├── GrpcService.cs             # InventoryGrpcService + Interceptor + Prometheus gRPC Metrics
│   │   ├── Middleware.cs              # Chuẩn hóa lỗi {code, message, details, trace_id} + JSON Log
│   │   ├── Program.cs                 # Hosting + Minimal API Endpoints + Metrics + Scalar /docs
│   │   ├── appsettings.json
│   │   └── Inventory.Api.csproj
│   ├── Inventory.Tests/               # UnitTests.cs + IntegrationTests.cs (Testcontainers PostgreSQL)
│   └── Dockerfile
├── order-service/                     # DỊCH VỤ ĐƠN HÀNG (REST 8080 -> gọi gRPC Inventory 9090)
│   ├── Order.Api/                     # Models.cs (StateMachine), Data.cs, GrpcInventoryClient.cs, Services.cs, Program.cs
│   ├── Order.Tests/                   # UnitTests.cs (StateMachine + Mock gRPC) & IntegrationTests.cs (Testcontainers)
│   └── Dockerfile
├── infra/                             # Hạ tầng giám sát: prometheus/, grafana/, loki/, promtail/
├── docker-compose.yml                 # Tách profile `app` và `monitoring`, healthcheck riêng cho từng DB
├── .env.example                       # Mẫu biến môi trường
├── InventorySystem.slnx               # Solution .NET 10
└── README.md                          # Trang chủ chỉ dẫn & tổng hợp báo cáo các Sprint
```

---

## 3. Bảng Cổng Dịch vụ & Trang Web Kiểm thử Trực tiếp

| Thành phần | Cổng | Đường dẫn Web / Kết nối | Tài khoản / Ghi chú |
|---|---:|---|---|
| **Inventory API & Giao diện Test** | `8081` | `http://localhost:8081/docs` | Giao diện Scalar bấm nút gửi Request trực tiếp; `/products`, `/inventory`, `/metrics` |
| **Inventory gRPC** | `9090` | `localhost:9090` (`inventory.v1.InventoryService`) | Đã mở Health Check `grpc.health.v1` & Server Reflection (`grpcurl`) |
| **Order Service (REST)** | `8080` | `http://localhost:8080/docs` | Giao diện Scalar đặt hàng `POST /orders`, `/health`, `/metrics` |
| **Inventory DB (PostgreSQL 17)** | `5434` | `localhost:5434` (`inventory_db`) | `inventory_user` / `inventory_pass_2026` (Đã gắn vào `pgAdmin 4`) |
| **Order DB (PostgreSQL 17)** | `5433` | `localhost:5433` (`order_db`) | `order_user` / `order_pass_2026` (Đã gắn vào `pgAdmin 4`) |
| **Grafana Dashboard & Log** | `3000` | `http://localhost:3000` | `admin` / `ictu_inventory_2026` (4 Dashboards: chốt tại `/d/sprint4-system-overview`) |
| **Prometheus Targets** | `9091` | `http://localhost:9091/targets` | Kiểm tra các scrape jobs `UP` |
| **cAdvisor** | `8082` | `http://localhost:8082` | Theo dõi CPU/RAM/Network/Disk container |
| **Loki** | `3100` | `http://localhost:3100` | Lưu trữ JSON log 7 ngày |

---

## 4. Lệnh Chạy Nhanh & Ghi chú Vận hành

```bash
# 1. Khởi chạy toàn bộ ứng dụng + bộ giám sát bằng 1 lệnh
docker compose up -d --build

# 2. Chạy toàn bộ Unit Test + Testcontainers Integration Test
dotnet test InventorySystem.slnx
```

> **Ghi chú hệ điều hành (Xử lý rủi ro Sprint 1 trên Windows/WSL2):** `cAdvisor` và `Promtail` mount trực tiếp `/var/run/docker.sock`, `/sys`, `/var/lib/docker/containers` bên trong Docker Engine của **WSL2**, đảm bảo thu đủ 100% metric container và đọc đúng JSON log. `Testcontainers` kết nối qua `~/.testcontainers.properties` (`docker.host=tcp://127.0.0.1:2375`).

---

## 5. Báo cáo Tổng hợp theo từng Sprint

### Sprint 1 — Nền tảng hệ thống, Inventory cơ bản & Hạ tầng giám sát *(HOÀN THÀNH 17/17)*
- **Chi tiết báo cáo kiểm thử & demo:** Xem tại `docs/03-sprint-reports/sprint-1-report.md`.
- **Kết quả chính:**
  - **1.1 – 1.4 (Nền tảng & CSDL):** Monorepo chuẩn VS Code, `docker-compose.yml` tách profile `app`/`monitoring` + volume & healthcheck từng DB; ERD (`docs/01-architecture/inventory-erd.md`) và Migration tự động `V1`, `V2` (15 sản phẩm mẫu + 1 bản ghi giữ hàng mẫu `ORD-SEED-001`).
  - **1.5 – 1.10 (Inventory REST API):** CRUD `/products` (chặn xóa SP có reservation với `409 PRODUCT_HAS_RESERVATION`), `/inventory` & `/inventory/{id}/adjust` (Optimistic Lock qua `version` trả `409 VERSION_CONFLICT`, chặn âm kho `400 NEGATIVE_STOCK`), chuẩn hóa lỗi `{code, message, details, trace_id}`.
  - **1.11 – 1.15 (Giám sát & JSON Log):** Prometheus (`9091`) thấy cả 3 job `UP`; Loki + Promtail thu JSON log theo `trace_id`; Grafana (`3000`) tự động nạp datasource và dashboard **"Container Overview"**; Inventory xuất `/metrics`.
  - **1.16 – 1.17 (Kiểm thử & Demo):** `11/11 PASS` (`0 Warning, 0 Error`), bộ Postman tại `docs/02-api-and-postman/sprint1-inventory.postman_collection.json`.
- **Nhật ký chỉnh sửa dữ liệu trên pgAdmin 4 (Ngắn gọn):**
  - Đã tạo nhóm **`De Tai 13 - Quan Ly Ton Kho`** trong `pgAdmin 4` (`Inventory DB 5434`, `Order DB 5433`).
  - Thao tác trên `inventory_db`: Tạo SP demo `id = 16` (`SKU-DEMO-016`, tồn kho sau điều chỉnh = `22`, `version = 3`); sửa trực tiếp bảng `products` dòng `id = 1` (`SKU-LAP-001`) cột `description` thành `'Core i5-1335U, 16GB RAM, 512GB SSD [Kiem ke pgAdmin S1]'` và đối chiếu khớp qua `GET /products/1`.

### Sprint 2 — Inventory Service độc lập & Giao tiếp gRPC *(HOÀN THÀNH 15/15)*
- **Chi tiết báo cáo kiểm thử & demo:** Xem tại `docs/03-sprint-reports/sprint-2-report.md` và bộ lệnh mẫu tại `docs/02-api-and-postman/grpc-examples.md`.
- **Kết quả chính:**
  - **2.1 – 2.4 (Hợp đồng & gRPC Server 9090):** Khai báo `proto/inventory.proto` (`CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock`), vượt qua `buf lint` (`0 issues`), mở cổng `9090` HTTP/2 song song REST `8081` kèm `grpc.health.v1` & Reflection.
  - **2.5 – 2.10 (Giữ/Giải phóng hàng, Idempotent & Chống bán lố):** Khóa dòng `SELECT ... FOR UPDATE` theo `product_id` tăng dần chống deadlock; transaction tất cả hoặc không gì cả; gọi lặp `ReserveStock` cùng `order_id` không trừ kho lần hai. Vượt qua bài **kiểm thử đồng thời 80 luồng** tranh giữ hàng trên tồn kho = `10` (đúng `10` thành công, `70` `FailedPrecondition`, `available = 0, reserved = 10`, không bán lố). Tổng cộng **`16/16 PASS`** (`0 Warning, 0 Error`).
  - **2.11 – 2.15 (Quan sát gRPC & Demo):** `GrpcObservabilityInterceptor` gắn `x-trace-id` & ghi JSON log theo `order_id`; xuất đủ 4 metric gRPC lên Prometheus; tự động nạp Dashboard Grafana **`"Inventory Service"`** (`/d/sprint2-inventory-service`); hoàn thành Demo `grpcurl` và đối chiếu bảng `stock_reservations` trên `pgAdmin 4` (`ORD-DEMO-S2` chuyển `RESERVED -> RELEASED`, không sửa tay dữ liệu).

### Sprint 3 — Order Service & Tích hợp gRPC *(HOÀN THÀNH 16/16)*
- **Chi tiết báo cáo kiểm thử & demo:** Xem tại `docs/03-sprint-reports/sprint-3-report.md`, ERD tại `docs/01-architecture/order-erd.md`, Postman tại `docs/02-api-and-postman/sprint3-orders.postman_collection.json`.
- **Kết quả chính:**
  - **3.1 – 3.8 (Order Service & luồng `POST /orders`):** Dựng `order-service/` chuẩn VS Code (cổng `8080`, `Order DB` `5433` + Migration `V1`), `OrderStateMachine`, `GrpcInventoryClient` (connection reuse, deadline `2.5s`, retry `UNAVAILABLE`, truyền `x-trace-id`), luồng `POST /orders` (gộp SP trùng -> `CheckStock` -> lưu `PENDING` chụp `unit_price` -> `ReserveStock` khóa `ORD-{id}` -> `CONFIRMED`), và bổ sung `GET /products` qua gRPC `ListProducts` đúng đề bài.
  - **3.9 – 3.11 (Từ chối `422`, Bù trừ `503` & Hủy đơn):** Trả `422 INSUFFICIENT_STOCK` kèm danh sách thiếu (không rò rỉ reservation); trả `503 INVENTORY_UNAVAILABLE` khi Inventory tắt/timeout (bù trừ `ReleaseStock` nếu lưu DB lỗi); `POST /orders/{id}/cancel` (`CONFIRMED -> CANCELLED`, hoàn kho, gọi lặp idempotent).
  - **3.12 – 3.16 (Giám sát, Kiểm thử & Demo):** Prometheus **4/4 targets `UP`** (thêm scrape job `order-service`, `orders_created_total`, `order_create_duration_seconds`, `inventory_grpc_client_errors_total`, `orders_by_status`); Dashboard Grafana **`"Order Service"`** (`/d/sprint3-order-service`); **`33/33 PASS`** (`17` Inventory + `16` Order); hoàn thành Demo thực tế (đặt `201`, thiếu hàng `422`, hủy đơn hoàn kho, tắt Inventory thấy `503`).
- **Thao tác pgAdmin 4:** Không chỉnh sửa tay dữ liệu nào trong Sprint 3 (dữ liệu sinh tự động qua luồng API/gRPC).

### Sprint 4 — Tra cứu, Giám sát hoàn chỉnh, Chịu tải & Hồ sơ Bảo vệ *(HOÀN THÀNH 17/17 — TỔNG DỰ ÁN: 65/65)*
- **Chi tiết báo cáo:** Xem tại `docs/03-sprint-reports/sprint-4-report.md`.
- **Kết quả chính:**
  - **4.1 – 4.6 (Hoàn thiện API & Dọn đơn quá hạn):** `GET /orders` (phân trang, lọc `status`/`customerId`/`from`/`to`, mới nhất trước); `GET /products` hỗ trợ `sort`; `PendingOrderCleanupJob` quét dọn đơn `PENDING` quá 5 phút (`orders_expired_cleaned_total`); 4 sơ đồ tuần tự tại `docs/01-architecture/sequence-flows.md`.
  - **4.7 – 4.10 (Kiểm thử E2E & Chịu tải `k6` 150 VUs):** **`35/35 PASS`** (`17` Inventory + `18` Order). Chạy **`k6` 150 VUs đồng thời** trên `SKU-K6-LOAD` (tồn kho = `20`) → đúng **`20` đơn `201`**, **`130` đơn `422`**, **`0` lỗi 5xx**, `p95 = 4.88s`, `DB: available=0, reserved=20` (**không bán lố**).
  - **4.11 – 4.13 (Dashboard tổng hợp & Cảnh báo):** Dashboard **`"System Overview"`** (`/d/sprint4-system-overview`); **5 Prometheus Alert Rules** (`infra/prometheus/alert-rules.yml`), đã kiểm chứng tắt `inventory-service` kích hoạt `ServiceDown [state=pending]`.
  - **4.14 – 4.17 (Tài liệu, Word ICTU & Slide bảo vệ):** Hoàn tất tại `docs/04-defense-ictu/`:
    - Slide bảo vệ 12 trang: **`Slide_BaoVe_DeTai13.pptx`**
    - Báo cáo Word chuẩn form ICTU: **`BaoCao_DeTai13_ICTU.docx`**
    - Kịch bản Demo 10 phút: `kich-ban-demo-10-phut.md`, `deploy.md`, `security-checklist.md`.
- **Thao tác pgAdmin 4:** Không chỉnh sửa tay dữ liệu; tạo SP `SKU-K6-LOAD` qua API `:8081` và đối chiếu `20` dòng `RESERVED` trong `inventory_db`.
