# Hướng dẫn Triển khai và Vận hành Hệ thống — Task 4.16

## 1. Yêu cầu Hệ thống

- **OS**: Windows 10/11 (kèm WSL2) hoặc Linux (Ubuntu 22.04+).
- **Phần mềm**: Docker Engine + Docker Compose v2+, Git, trình duyệt web. (Tùy chọn phát triển local: `.NET SDK 10.0`, `pgAdmin 4`, `Postman`, `grpcurl`).
- **Tài nguyên tối thiểu**: 4 CPU cores, 6 GB RAM trống, 10 GB ổ cứng.

---

## 2. Lệnh Khởi chạy Nhanh (1 Lệnh)

```bash
# 1. Sao chép cấu hình môi trường (nếu chưa có .env)
cp .env.example .env

# 2. Khởi chạy toàn bộ 9 container (2 service, 2 DB, Prometheus, Grafana, cAdvisor, Loki, Promtail)
docker compose up -d --build

# 3. Kiểm tra trạng thái sức khỏe container
docker compose ps

# 4. Chạy toàn bộ kiểm thử tự động (Unit + Mock gRPC + Testcontainers PostgreSQL)
dotnet test InventorySystem.slnx
```

---

## 3. Bảng Cổng Dịch vụ & Tài khoản Truy cập

| Thành phần | Cổng | Đường dẫn | Tài khoản / Ghi chú |
|---|---:|---|---|
| **Order API (Client)** | `8080` | `http://localhost:8080/docs` | Scalar UI test `GET /products`, `POST /orders`, `GET /orders`, `POST /orders/{id}/cancel` |
| **Inventory API (Admin)** | `8081` | `http://localhost:8081/docs` | Quản trị CRUD `/products`, `/inventory`, `/inventory/{id}/adjust` |
| **Inventory gRPC** | `9090` | `localhost:9090` | `inventory.v1.InventoryService` (`grpc.health.v1` + Reflection) |
| **Order DB (PostgreSQL 17)** | `5433` | `localhost:5433` / `order_db` | `order_user` / `order_pass_2026` (xem `.env`) |
| **Inventory DB (PostgreSQL 17)** | `5434` | `localhost:5434` / `inventory_db` | `inventory_user` / `inventory_pass_2026` (xem `.env`) |
| **Grafana** | `3000` | `http://localhost:3000` | `admin` / `ictu_inventory_2026` |
| **Prometheus** | `9091` | `http://localhost:9091` | `/targets`, `/alerts`, `/rules` |
| **cAdvisor** | `8082` | `http://localhost:8082` | Metric tài nguyên container thời gian thực |
| **Loki** | `3100` | `http://localhost:3100` | Lưu trữ JSON log (retention 7 ngày) |

---

## 4. Cách Xem Dashboard & Truy vết Log

1. Đăng nhập **Grafana** (`http://localhost:3000`, `admin` / `ictu_inventory_2026`) → **Dashboards → Inventory System**:
   - `Container Overview` (`uid: sprint1-container-overview`)
   - `Inventory Service` (`uid: sprint2-inventory-service`)
   - `Order Service` (`uid: sprint3-order-service`)
   - `System Overview` (`uid: sprint4-system-overview`) — màn hình tổng hợp chốt.
2. Truy vết xuyên suốt 2 service: vào **Explore → Loki**, nhập:
   ```logql
   {service=~"order-service|inventory-service"} |= "<trace_id>"
   ```

---

## 5. Xử lý Sự cố Thường gặp

| Triệu chứng | Nguyên nhân | Cách khắc phục |
|---|---|---|
| `POST /orders` trả `503 INVENTORY_UNAVAILABLE` | Container `inventory-service` đang dừng hoặc lỗi mạng | Chạy `docker compose start inventory-service && docker compose ps` kiểm tra `healthy`. |
| `pgAdmin` báo dấu `x` đỏ hoặc hỏi mật khẩu | Chưa mở kết nối server hoặc chưa lưu `pgpass` | Nhấp đúp server, nhập mật khẩu trong `.env` và tích **Save password**. |
| Grafana không hiện biểu đồ trong khung 15 phút | Chưa có traffic mới | Bấm **Last 1 hour** hoặc gửi vài request mẫu tại `http://localhost:8080/docs`. |
| `Testcontainers` báo lỗi kết nối Docker trên Windows | Docker daemon chạy trong WSL2 | Đảm bảo WSL2 đang chạy và `~/.testcontainers.properties` trỏ `docker.host=tcp://127.0.0.1:2375`. |

