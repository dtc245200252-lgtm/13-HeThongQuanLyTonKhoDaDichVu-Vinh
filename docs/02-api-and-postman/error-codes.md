# Danh mục Mã lỗi Chuẩn hóa (REST & gRPC) — Task 1.10 & Task 2.2

## 1. Mã lỗi REST API (`Inventory Service` & `Order Service`)

Mọi phản hồi lỗi REST đều tuân theo cấu trúc JSON thống nhất:

```json
{
  "code": "VALIDATION_ERROR",
  "message": "Du lieu san pham khong hop le.",
  "details": { "price": "Gia san pham phai lon hon 0." },
  "trace_id": "sprint1-demo-2026"
}
```

| Mã lỗi (`code`) | HTTP Status | Mô tả nghiệp vụ |
|---|---:|---|
| `VALIDATION_ERROR` | `400` | Dữ liệu đầu vào rỗng, sai kiểu hoặc vi phạm điều kiện biên (`price <= 0`, thiếu `reason`). |
| `INVALID_JSON` | `400` | Payload JSON sai cú pháp hoặc sai kiểu dữ liệu. |
| `NEGATIVE_STOCK` | `400` | Đặt lại hoặc điều chỉnh (`adjust`) làm tồn kho khả dụng `< 0`. |
| `PRODUCT_NOT_FOUND` | `404` | Không tìm thấy sản phẩm theo `id`. |
| `INVENTORY_NOT_FOUND` | `404` | Không tìm thấy bản ghi tồn kho theo `productId`. |
| `DUPLICATE_SKU` | `409` | Mã `sku` đã tồn tại ở sản phẩm khác. |
| `PRODUCT_HAS_RESERVATION` | `409` | Không cho phép xóa sản phẩm đang có bản ghi giữ hàng (`stock_reservations`). |
| `VERSION_CONFLICT` | `409` | Xung đột khóa lạc quan (`version`) khi cập nhật tồn kho đồng thời. |
| `INTERNAL_ERROR` | `500` | Lỗi hệ thống nội bộ (tra cứu chi tiết qua `trace_id` trên Loki). |

---

## 2. Quy ước Ánh xạ Mã lỗi gRPC (`inventory.v1.InventoryService` — Task 2.2)

| gRPC `StatusCode` | Tình huống kích hoạt | Hành vi phía Client (`Order Service`) |
|---|---|---|
| `INVALID_ARGUMENT` (`3`) | `order_id` rỗng, danh sách `items` rỗng, `quantity <= 0`, trùng `product_id` trong cùng yêu cầu, hoặc `quantity > 10000`. | Không retry; từ chối yêu cầu đầu vào (`400 Bad Request`). |
| `NOT_FOUND` (`5`) | Có ít nhất một `product_id` không tồn tại trong bảng `products` / `inventory`. | Không retry; trả lỗi không tìm thấy sản phẩm (`404`/`422`). |
| `FAILED_PRECONDITION` (`9`) | `ReserveStock` thất bại do không đủ `available_qty` (kèm chi tiết mặt hàng thiếu trong `Status.Detail` / trailer `shortages-json`). | Không retry; chuyển đơn sang `REJECTED` (`422 Unprocessable Entity`). |
| `ALREADY_EXISTS` (`6`) / **Idempotent** | Nếu cùng `order_id` đang `RESERVED` khớp đúng danh sách hàng: trả `OK` (`is_idempotent = true`, không trừ kho lần 2). Nếu cùng `order_id` nhưng khác danh sách hàng hoặc đã `RELEASED`/`COMMITTED`: trả `ALREADY_EXISTS`. | Chống trừ kho 2 lần khi mạng retry. |
| `DEADLINE_EXCEEDED` (`4`) | Thời gian xử lý vượt quá deadline của client (2–3 giây). | Chuyển đơn `REJECTED` (`INVENTORY_UNAVAILABLE`, `503`) & bù trừ nếu cần. |
| `UNAVAILABLE` (`14`) | `Inventory Service` tạm ngừng hoặc lỗi kết nối mạng/DB tạm thời. | Retry tối đa có giới hạn với exponential backoff; nếu vẫn lỗi trả `503`. |
