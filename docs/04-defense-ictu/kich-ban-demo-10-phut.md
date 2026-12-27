# Kịch bản Demo Bảo vệ Đồ án (10 Phút) — Đề tài 13

| Thời lượng | Bước trình diễn | Thao tác thực hiện trực tiếp | Điểm cần nhấn mạnh với Hội đồng |
|---|---|---|---|
| **0:00 – 1:30** | **1. Tổng quan Kiến trúc** | Chiếu Slide 2–3, mở `docker compose ps` (9/9 container `Up/healthy`) | Hai service độc lập, hai PostgreSQL riêng biệt (`order_db:5433`, `inventory_db:5434`), giao tiếp nội bộ qua gRPC (`:9090`). |
| **1:30 – 3:00** | **2. Tra cứu sản phẩm qua Order API** | Mở `http://localhost:8080/docs` → gọi `GET /products?keyword=webcam&inStock=true` | Client **chỉ gọi Order API**, dữ liệu tồn kho lấy qua gRPC `ListProducts` (không đọc chéo DB). |
| **3:00 – 5:00** | **3. Đặt hàng thành công & Từ chối thiếu hàng** | `POST /orders` (`X-Trace-Id: demo-bv-01`, SP10 x2) → `201 CONFIRMED`; `POST /orders` (SP3 x999) → `422 INSUFFICIENT_STOCK` | Chụp giá `unit_price`, gộp dòng trùng, khóa dòng `SELECT ... FOR UPDATE` chống bán lố (đã kiểm chứng **k6 150 VUs**), đơn lỗi lưu `REJECTED` không rò rỉ reservation. |
| **5:00 – 6:30** | **4. Hủy đơn & Xử lý sự cố `503`** | `POST /orders/{id}/cancel` 2 lần (`200 CANCELLED`, hoàn kho idempotent). Chạy `docker compose stop inventory-service` → gọi `POST /orders` thấy `503 INVENTORY_UNAVAILABLE`, bật lại dịch vụ | Chịu lỗi bằng Retry + Deadline 2.5s + Bù trừ `ReleaseStock` + Job dọn đơn `PENDING` quá hạn. |
| **6:30 – 8:30** | **5. Giám sát Grafana, Prometheus & Loki** | Mở Dashboard **`System Overview`** (`http://localhost:3000/d/sprint4-system-overview`), Prometheus `/alerts`, và Loki lọc `trace_id = demo-bv-01` | Truy vết 1 đơn hàng xuyên suốt 2 service bằng `trace_id`, cảnh báo tự động `ServiceDown`, `HighOrderLatencyP95`, `OrderRejectionSpike`. |
| **8:30 – 10:00** | **6. Kết quả Kiểm thử & Hỏi đáp** | Chiếu Slide kết quả **35/35 tests** + báo cáo tải **k6 150 VUs** (0 bán lố, 0 lỗi 5xx) | Sẵn sàng trả lời câu hỏi về deadlock, idempotency, và mở rộng (CommitStock / RabbitMQ). |

