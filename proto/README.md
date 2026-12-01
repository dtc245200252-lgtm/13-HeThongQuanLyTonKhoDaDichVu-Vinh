# Hợp đồng Protocol Buffers dùng chung (`proto/`)

Thư mục lưu trữ các tệp `.proto` dùng chung giữa **Inventory Service** (gRPC Server - cổng `9090`) và **Order Service** (gRPC Client):

- **Sprint 2 (Task 2.1 – 2.3)**: Khai báo `inventory.proto` (`package inventory.v1` gồm `CheckStock`, `ReserveStock`, `ReleaseStock`, `CommitStock`) và sinh mã stub tự động qua `Grpc.Tools` theo phương pháp Bài thực hành 5.2.

