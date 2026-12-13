# Bộ Ví dụ Lệnh Kiểm thử gRPC với `grpcurl` — Sprint 2 (Task 2.14)

`Inventory Service` mở gRPC HTTP/2 (`h2c`) tại cổng **`9090`** và bật sẵn **Server Reflection** cùng **`grpc.health.v1`**.

> **Mẹo chạy không cần cài `grpcurl` trên máy:** Có thể dùng trực tiếp image `fullstorydev/grpcurl` qua Docker:
> ```bash
> alias grpcurl-inv='docker run --rm -i --network container:inventory-service fullstorydev/grpcurl'
> ```
> *(Trên Windows PowerShell, thay `localhost:9090` bằng lệnh `docker run --rm -i --network container:inventory-service fullstorydev/grpcurl ... 127.0.0.1:9090 ...` truyền JSON qua stdin `-d '@'`).*

---

## 1. Kiểm tra Danh sách Service (Reflection) & Health Check

```bash
# Liệt kê tất cả gRPC services đang mở trên cổng 9090
grpcurl -plaintext localhost:9090 list

# Kiểm tra sức khỏe chuẩn grpc.health.v1
grpcurl -plaintext localhost:9090 grpc.health.v1.Health/Check
```

---

## 2. Kiểm tra Tồn kho (`CheckStock` — Chỉ đọc, không trừ kho)

```bash
# 2.1. Trường hợp đủ hàng (trả success=true kèm báo giá unitPrice)
grpcurl -plaintext \
  -H "x-trace-id: trace-check-ok-01" \
  -d '{"order_id":"ORD-DEMO-CHK","items":[{"product_id":1,"quantity":2},{"product_id":4,"quantity":1}]}' \
  localhost:9090 inventory.v1.InventoryService/CheckStock

# 2.2. Trường hợp thiếu hàng (trả success=false kèm danh sách shortages)
grpcurl -plaintext \
  -H "x-trace-id: trace-check-short-01" \
  -d '{"order_id":"ORD-DEMO-SHORT","items":[{"product_id":3,"quantity":999}]}' \
  localhost:9090 inventory.v1.InventoryService/CheckStock
```

---

## 3. Giữ hàng (`ReserveStock`) & Kiểm chứng Idempotent

```bash
# 3.1. Lần gọi đầu tiên -> Giữ hàng thành công (isIdempotent = false, trừ available_qty, tăng reserved_qty)
grpcurl -plaintext \
  -H "x-trace-id: trace-reserve-01" \
  -d '{"order_id":"ORD-DEMO-S2-01","items":[{"product_id":2,"quantity":2}]}' \
  localhost:9090 inventory.v1.InventoryService/ReserveStock

# 3.2. Gọi lặp lần 2 với CÙNG order_id -> Idempotent (isIdempotent = true, KHÔNG trừ kho lần hai)
grpcurl -plaintext \
  -H "x-trace-id: trace-reserve-02" \
  -d '{"order_id":"ORD-DEMO-S2-01","items":[{"product_id":2,"quantity":2}]}' \
  localhost:9090 inventory.v1.InventoryService/ReserveStock
```

---

## 4. Giải phóng hàng (`ReleaseStock`) & Chốt xuất kho (`CommitStock`)

```bash
# 4.1. Giải phóng hàng đang RESERVED về lại available_qty (lần 1 trả releasedItems = 1)
grpcurl -plaintext \
  -H "x-trace-id: trace-release-01" \
  -d '{"order_id":"ORD-DEMO-S2-01","reason":"Khach huy don demo Sprint 2"}' \
  localhost:9090 inventory.v1.InventoryService/ReleaseStock

# 4.2. Gọi lặp ReleaseStock lần 2 -> An toàn, không báo lỗi (releasedItems = 0, reason = ALREADY_RELEASED)
grpcurl -plaintext \
  -H "x-trace-id: trace-release-02" \
  -d '{"order_id":"ORD-DEMO-S2-01","reason":"Goi lap idempotent"}' \
  localhost:9090 inventory.v1.InventoryService/ReleaseStock
```

---

## 5. Kiểm thử Mã lỗi Biên & Timeout / Deadline

```bash
# 5.1. Số lượng <= 0 -> Code: InvalidArgument
grpcurl -plaintext \
  -d '{"order_id":"ORD-ERR-01","items":[{"product_id":1,"quantity":0}]}' \
  localhost:9090 inventory.v1.InventoryService/ReserveStock

# 5.2. Sản phẩm không tồn tại -> Code: NotFound
grpcurl -plaintext \
  -d '{"order_id":"ORD-ERR-02","items":[{"product_id":99999,"quantity":1}]}' \
  localhost:9090 inventory.v1.InventoryService/CheckStock

# 5.3. Không đủ hàng khi Reserve -> Code: FailedPrecondition (kèm trailer shortages-json)
grpcurl -plaintext \
  -d '{"order_id":"ORD-ERR-03","items":[{"product_id":3,"quantity":500}]}' \
  localhost:9090 inventory.v1.InventoryService/ReserveStock

# 5.4. Kiểm thử vượt Deadline (-max-time 0.05s khi server xử lý 300ms) -> Code: DeadlineExceeded
grpcurl -plaintext -max-time 0.05 \
  -H "x-simulate-delay-ms: 300" \
  -d '{"order_id":"ORD-TIMEOUT","items":[{"product_id":1,"quantity":1}]}' \
  localhost:9090 inventory.v1.InventoryService/CheckStock
```

