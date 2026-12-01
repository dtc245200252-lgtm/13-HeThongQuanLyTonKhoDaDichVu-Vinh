# Báo cáo Sprint 2 — Inventory Service độc lập & Giao tiếp gRPC (Tasks 2.1 – 2.15)

> **Trạng thái**: *Chờ triển khai sau khi chốt Sprint 1.*

## Các hạng mục sẽ ghi nhận tại đây:
- Hợp đồng `proto/inventory.proto` (`CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock`).
- Kết quả kiểm thử đồng thời 50–100 luồng chống bán lố hàng & tính Idempotent theo `(order_id, product_id)`.
- Metric gRPC trên Prometheus & Dashboard Grafana `"Inventory Service"`.
- Biên bản Demo với `grpcurl` và nhật ký kiểm tra dữ liệu `stock_reservations` trên `pgAdmin 4`.
