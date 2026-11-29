# Đề tài 13: Hệ thống Quản lý Tồn kho Đa dịch vụ

Monorepo triển khai hệ thống phân tán gồm **Order Service** và **Inventory Service** giao tiếp qua **gRPC** (mỗi dịch vụ sở hữu một CSDL PostgreSQL độc lập), tích hợp trọn bộ giám sát **Prometheus, Grafana, cAdvisor, Loki & Promtail**.

Dự án áp dụng thống nhất phương pháp từ 8 bài thực hành môn *Phát triển ứng dụng phân tán*: **.NET 10 (`net10.0`) ASP.NET Core Minimal API**, định dạng solution `.slnx`, bất biến `record` DTOs, cấu hình phân lớp (`appsettings.json` + biến môi trường `.env`), multi-stage `Dockerfile` kèm `HEALTHCHECK` thực thi nội bộ, và structured JSON logging xuyên suốt theo `trace_id`.

---

## 1. Cấu trúc Monorepo & Quy ước Git

```text
13-HeThongQuanLyTonKhoDaDichVu-Vinh/
├── inventory-service/          # Inventory Service (.NET 10 Minimal API + EF Core + Migrations V1/V2)
│   ├── db/migration/           # Script SQL chuẩn V1 (schema), V2 (seed 15 sản phẩm + tồn kho)
│   ├── src/Inventory.Api/      # Domain, Data, Repositories, Services, Endpoints, Middleware
│   ├── tests/Inventory.Tests/  # Unit Tests (SQLite) & Integration/API Tests (Testcontainers PostgreSQL)
│   └── Dockerfile              # Multi-stage .NET 10 Alpine + wget HEALTHCHECK
├── order-service/              # Order Service (Triển khai tại Sprint 3)
├── proto/                      # Hợp đồng Protocol Buffers dùng chung (Triển khai tại Sprint 2)
├── infra/                      # Hạ tầng giám sát Prometheus, Loki, Promtail, Grafana Provisioning
├── docs/                       # ERD, danh mục mã lỗi, Postman Collection, báo cáo Test & Demo
├── docker-compose.yml          # Tách profile `app` và `monitoring`, volume & healthcheck riêng cho từng DB
├── .env.example                # Mẫu cấu hình biến môi trường
└── InventorySystem.slnx        # Solution .NET 10
```

- **Quy ước nhánh Git**: `feature/S<sprint>-<ma-task>` hợp nhất vào `main`.
- **Quy ước Commit**: `feat(S<sprint>-<task>): <mô tả ngắn gọn>`.

---

## 2. Bảng Cổng Dịch vụ & Thông tin Truy cập

| Thành phần | Cổng Host | URL / Kết nối | Tài khoản / Ghi chú |
|---|---:|---|---|
| **Inventory Service (REST)** | `8081` | `http://localhost:8081` | Scalar API UI: `/docs`, OpenAPI: `/openapi/v1.json`, Metrics: `/metrics` |
| **Inventory Service (gRPC)** | `9090` | `localhost:9090` | Mở tại Sprint 2 |
| **Order Service (REST)** | `8080` | `http://localhost:8080` | Mở tại Sprint 3 |
| **Inventory DB (PostgreSQL 17)** | `5434` | `localhost:5434` (`inventory_db`) | `inventory_user` / xem `.env` |
| **Order DB (PostgreSQL 17)** | `5433` | `localhost:5433` (`order_db`) | `order_user` / xem `.env` |
| **Prometheus** | `9091` | `http://localhost:9091` | Scrape interval `15s` |
| **Grafana** | `3000` | `http://localhost:3000` | `admin` / mật khẩu trong `.env` (`GF_SECURITY_ADMIN_PASSWORD`) |
| **cAdvisor** | `8082` | `http://localhost:8082` | Thu thập CPU/RAM/Network/Disk container |
| **Loki** | `3100` | `http://localhost:3100` | Lưu trữ JSON log (retention `7 ngày`) |

---

## 3. Hướng dẫn Chạy Nhanh & Ghi chú Hệ điều hành (Windows / WSL2 / Linux)

```bash
# 1. Sao chép file biến môi trường (nếu chưa có .env)
cp .env.example .env

# 2. Khởi chạy toàn bộ ứng dụng + hạ tầng giám sát (mặc định COMPOSE_PROFILES=app,monitoring)
docker compose up -d --build

# Chỉ chạy riêng tầng ứng dụng hoặc tầng giám sát khi cần:
docker compose --profile app up -d
docker compose --profile monitoring up -d

# 3. Chạy toàn bộ Unit Test + Testcontainers Integration Test
dotnet test InventorySystem.slnx
```

> **Ghi chú vận hành trên Windows / WSL2 (Xử lý rủi ro Sprint 1):**
> - **cAdvisor & Promtail**: Cần mount `/var/run/docker.sock`, `/sys` và `/var/lib/docker/containers`. Trên Windows, chạy Docker Engine bên trong **WSL2** giúp các đường dẫn Linux này hoạt động nguyên bản 100%, thu đủ metric CPU/RAM/Network/Disk của từng container và đọc đúng JSON log mà không bị lỗi đường dẫn Windows.
> - **Testcontainers trên Windows + WSL2**: Cấu hình `~/.testcontainers.properties` với `docker.host=tcp://127.0.0.1:2375` và `ryuk.disabled=true` để `dotnet test` trên Windows gọi thẳng tới Docker daemon trong WSL2.

---

## 4. Báo cáo Hoàn thành Sprint 1 — Nền tảng hệ thống, Inventory cơ bản & Hạ tầng giám sát

### 4.1. Tổng kết 17 đầu việc (1.1 → 1.17)

| Mã | Công việc | Kết quả thực hiện | Sản phẩm bàn giao |
|---|---|---|---|
| **1.1** | Khởi tạo repo & cấu trúc | Dựng monorepo 5 thư mục chuẩn, `.gitignore`, `.editorconfig`, `InventorySystem.slnx` | Repo + `README.md` |
| **1.2** | Docker Compose nền | Mạng `inventory-net`, volume tách biệt từng DB, `.env`, `pg_isready` healthcheck, profile `app` & `monitoring` | `docker-compose.yml`, `.env.example` |
| **1.3** | Thiết kế CSDL Inventory | Bảng `products`, `inventory`, `stock_reservations`; `UNIQUE(sku)`, `CHECK >= 0`, index `product_id`/`order_id` | `docs/sprint1/erd-inventory.md` |
| **1.4** | Viết migration | Tự động chạy migration theo thứ tự phiên bản kèm bảng lịch sử `schema_migrations`, seed 15 sản phẩm mẫu | `V1__init_inventory_schema.sql`, `V2__seed_inventory_data.sql` |
| **1.5** | Product Entity & Repo | Ánh xạ EF Core, validate `sku`/`name` không rỗng & `price > 0`, tìm theo `id`/`sku`, phân trang | `Entities.cs`, `ProductRepository.cs` + Unit Test |
| **1.6** | API CRUD sản phẩm | `POST/GET/PUT/DELETE /products` trả `201/200/204/404/409`; chặn xóa khi có `reservation` (`409`); tích hợp OpenAPI & Scalar | `ApiEndpoints.cs`, `ProductService.cs` |
| **1.7** | Inventory Entity & Repo | Tích hợp cột `version` làm `ConcurrencyToken` (Optimistic Lock), truy vấn theo `product_id` & phân trang | `InventoryRepository.cs` + Unit Test |
| **1.8** | API xem tồn kho | `GET /inventory/{productId}` (trả `availableQty`, `reservedQty`, `totalQty`, `version`) và `GET /inventory` phân trang | Endpoint + Test |
| **1.9** | Cập nhật tồn kho | `PUT /inventory/{productId}` (đặt lại) & `POST /inventory/{productId}/adjust` (cộng/trừ kèm `reason`); chặn âm (`400`) & xung đột `version` (`409`) | `InventoryService.cs` + Test |
| **1.10** | Chuẩn hóa xử lý lỗi | Middleware bắt lỗi toàn cục trả `{code, message, details, trace_id}` đồng nhất | `TraceAndErrorMiddleware.cs`, `docs/sprint1/error-codes.md` |
| **1.11** | Prometheus & cAdvisor | Cấu hình `scrape_interval: 15s`; cả 3 job `prometheus`, `cadvisor`, `inventory-service` đều `UP` | `infra/prometheus/prometheus.yml` |
| **1.12** | Loki & Promtail | Loki lưu trữ filesystem (retention `168h` = 7 ngày); Promtail gắn nhãn `container`, `service`, `level` từ Docker socket | `infra/loki/`, `infra/promtail/` |
| **1.13** | Grafana & Provisioning | Tự nạp datasource Prometheus + Loki và dashboard **"Container Overview"**; mật khẩu cấu hình qua `.env` | `infra/grafana/` |
| **1.14** | Metric cho Inventory | Tích hợp `prometheus-net.AspNetCore` xuất `/metrics` (HTTP request rate/duration & process memory/CPU) | Endpoint `/metrics` |
| **1.15** | Logging có cấu trúc | Toàn bộ log xuất JSON 1 dòng chứa `timestamp`, `level`, `service`, `trace_id`, `order_id`; ẩn thông tin nhạy cảm | `JsonStructuredLogger.cs` |
| **1.16** | Kiểm thử Sprint 1 | **11/11 PASS** (8 Unit Test + 3 Testcontainers PostgreSQL E2E Test), `0 Warning`, kèm bộ Postman Collection | `docs/sprint1/test-report.md`, `docs/postman/` |
| **1.17** | Review & Demo Sprint 1 | Chạy trọn kịch bản tạo SP `SKU-DEMO-016`, chỉnh kho, chặn xóa SP đang giữ hàng, truy vết `trace_id` trên Loki & xem Grafana | `docs/sprint1/demo-report.md` |

### 4.2. Nhật ký Thao tác trên pgAdmin 4 (Ngắn gọn)

1. **Đăng ký Server tự động**: Đã thêm nhóm **`De Tai 13 - Quan Ly Ton Kho`** trong `pgAdmin 4` gồm 2 kết nối `Inventory DB (Port 5434)` và `Order DB (Port 5433)` (nạp mật khẩu qua `pgpass.conf`).
2. **Chỉnh sửa dữ liệu kiểm chứng trên `inventory_db` (`localhost:5434`)**:
   - **Bảng / Dòng**: `products` — `id = 1` (`sku = 'SKU-LAP-001'`).
   - **Nội dung chỉnh**: Cập nhật cột `description` thành `'Core i5-1335U, 16GB RAM, 512GB SSD [Kiem ke pgAdmin S1]'` và `updated_at = NOW()`.
   - **Xác nhận**: Gọi `GET http://localhost:8081/products/1` trả đúng giá trị mới.
