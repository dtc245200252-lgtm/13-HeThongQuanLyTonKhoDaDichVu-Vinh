# Báo cáo Sprint 3 — Order Service & Tích hợp gRPC (Tasks 3.1 – 3.16)

> **Trạng thái**: *Chờ triển khai sau Sprint 2.*

## Các hạng mục sẽ ghi nhận tại đây:
- `Order.Api` (`.NET 10 Minimal API`, cổng `8080`) + `Order DB` (`5433`) + Máy trạng thái đơn hàng (`PENDING -> CONFIRMED / REJECTED / CANCELLED`).
- Luồng đặt hàng qua gRPC Client (deadline, retry, truyền `trace_id` xuyên suốt 2 service) & logic bù trừ `ReleaseStock`.
- Metric + Dashboard Grafana `"Order Service"` và kết quả kiểm thử tích hợp Testcontainers.

