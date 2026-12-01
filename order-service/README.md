# Dịch vụ Đơn hàng (`order-service/`) — Triển khai tại Sprint 3 & Sprint 4

Cấu trúc dự kiến thống nhất chuẩn VS Code giống hệt `inventory-service/`:

```text
order-service/
├── Order.Api/          # .NET 10 Minimal API (cổng 8080) + gRPC Client gọi Inventory + Migrations Order DB
├── Order.Tests/        # Unit Tests + Testcontainers Integration Tests cho Order Service
└── Dockerfile          # Multi-stage Dockerfile .NET 10 Alpine + HEALTHCHECK
```

