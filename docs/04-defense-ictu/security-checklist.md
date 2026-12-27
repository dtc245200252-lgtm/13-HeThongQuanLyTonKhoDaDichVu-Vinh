# Checklist Bảo mật & Cấu hình Hệ thống — Task 4.14

| Hạng mục | Trạng thái | Chi tiết thực hiện |
|---|---|---|
| **Tách secret ra `.env`, không commit** | ✅ Đạt | Toàn bộ mật khẩu DB & Grafana nằm trong `.env` (được loại trừ trong `.gitignore`); chỉ commit mẫu `.env.example`. |
| **Đổi mật khẩu mặc định Grafana** | ✅ Đạt | Đổi `admin/admin` sang `GRAFANA_ADMIN_PASSWORD` cấu hình qua `.env` (`ictu_inventory_2026`). Tắt đăng ký tự do (`GF_USERS_ALLOW_SIGN_UP=false`). |
| **Giới hạn cổng công khai** | ✅ Đạt | Hướng dẫn triển khai production chỉ công bố reverse proxy / `Order API (:8080)` và `Grafana (:3000)`; các cổng nội bộ DB (`5433`, `5434`), gRPC (`9090`), Prometheus (`9091`), Loki (`3100`) chỉ giao tiếp trong mạng `inventory-net`. |
| **Cấu hình retention cho Prometheus & Loki** | ✅ Đạt | Prometheus: `--storage.tsdb.retention.time=7d`; Loki: `retention_period: 168h` (7 ngày) kèm compactor tự dọn. |
| **Không ghi log dữ liệu nhạy cảm** | ✅ Đạt | `JsonConsoleLoggerProvider` và Interceptor chỉ ghi `service`, `trace_id`, `order_id`, `method`, `path`, `status`, `duration_ms`; không ghi mật khẩu hay connection string. |
| **Khóa dữ liệu bằng ràng buộc DB** | ✅ Đạt | `CHECK (available_qty >= 0)`, `CHECK (reserved_qty >= 0)`, `UNIQUE(order_id, product_id)`, `ON DELETE RESTRICT` trên `stock_reservations`. |
| **Phân quyền Docker Compose trên Windows/WSL2** | ✅ Đạt | Mount `/var/run/docker.sock` và `/var/lib/docker/containers` dạng chỉ đọc (`:ro`) cho Promtail & cAdvisor. |

