# Danh mục mã lỗi REST chuẩn hóa — Task 1.10

Mọi phản hồi lỗi đều tuân theo cấu trúc JSON thống nhất:

```json
{
  "code": "VALIDATION_ERROR",
  "message": "Du lieu dau vao khong hop le.",
  "details": { "price": "Gia san pham phai lon hon 0." },
  "trace_id": "8f3a1c2e9b4d7011"
}
```

| Mã lỗi (`code`) | HTTP Status | Mô tả nghiệp vụ |
|---|---:|---|
| `VALIDATION_ERROR` | `400` | Dữ liệu đầu vào rỗng, sai kiểu, hoặc vi phạm điều kiện biên (`price <= 0`, `page < 1`, thiếu `reason`). |
| `INVALID_JSON` | `400` | Payload JSON sai cú pháp hoặc sai kiểu dữ liệu. |
| `NEGATIVE_STOCK` | `400` | Đặt lại hoặc điều chỉnh (`adjust`) làm tồn kho khả dụng `< 0`. |
| `PRODUCT_NOT_FOUND` | `404` | Không tìm thấy sản phẩm theo `id`. |
| `INVENTORY_NOT_FOUND` | `404` | Không tìm thấy bản ghi tồn kho theo `productId`. |
| `DUPLICATE_SKU` | `409` | Mã `sku` đã tồn tại ở sản phẩm khác. |
| `PRODUCT_HAS_RESERVATION` | `409` | Không cho phép xóa sản phẩm đang có bản ghi giữ hàng (`stock_reservations`). |
| `VERSION_CONFLICT` | `409` | Xung đột khóa lạc quan (`version`) khi cập nhật tồn kho đồng thời. |
| `INTERNAL_ERROR` | `500` | Lỗi hệ thống không mong đợi (đã ẩn chi tiết nhạy cảm, tra cứu qua `trace_id`). |

