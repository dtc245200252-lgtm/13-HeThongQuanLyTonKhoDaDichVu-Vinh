using System.Text.Json.Serialization;

namespace Order.Api;

// --- ENUM & MÁY TRẠNG THÁI ĐƠN HÀNG (Task 3.2 & 3.3) ---

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OrderStatus
{
    PENDING,
    CONFIRMED,
    REJECTED,
    CANCELLED
}

public static class OrderStateMachine
{
    public static bool CanTransition(OrderStatus from, OrderStatus to) => (from, to) switch
    {
        (OrderStatus.PENDING, OrderStatus.CONFIRMED) => true,
        (OrderStatus.PENDING, OrderStatus.REJECTED) => true,
        (OrderStatus.CONFIRMED, OrderStatus.CANCELLED) => true,
        _ => false
    };

    public static void Transition(OrderEntity order, OrderStatus targetStatus, string? rejectReason = null)
    {
        var current = Enum.Parse<OrderStatus>(order.Status, ignoreCase: true);
        if (!CanTransition(current, targetStatus))
        {
            throw new AppException(
                409,
                OrderErrorCodes.InvalidStateTransition,
                $"Khong cho phep chuyen trang thai don hang tu {current} sang {targetStatus}.",
                new { orderId = order.Id, currentStatus = current.ToString(), targetStatus = targetStatus.ToString() });
        }

        order.Status = targetStatus.ToString();
        if (!string.IsNullOrWhiteSpace(rejectReason))
            order.RejectReason = rejectReason;
        order.UpdatedAt = DateTimeOffset.UtcNow;
    }
}

// --- ENTITIES (Ánh xạ bảng orders & order_items) ---

public sealed class OrderEntity
{
    public long Id { get; set; }
    public string CustomerId { get; set; } = string.Empty;
    public string Status { get; set; } = OrderStatus.PENDING.ToString();
    public decimal TotalAmount { get; set; }
    public string? RejectReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<OrderItemEntity> Items { get; set; } = [];
}

public sealed class OrderItemEntity
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public long ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    public OrderEntity? Order { get; set; }
}

// --- DTOs (Hợp đồng REST API) ---

public sealed record CreateOrderRequest(
    [property: JsonPropertyName("customer_id")] string? CustomerId,
    [property: JsonPropertyName("items")] IReadOnlyList<CreateOrderItemRequest>? Items);

public sealed record CreateOrderItemRequest(
    [property: JsonPropertyName("product_id")] long ProductId,
    [property: JsonPropertyName("quantity")] int Quantity);

public sealed record CancelOrderRequest(
    [property: JsonPropertyName("reason")] string? Reason = null);

public sealed record OrderResponse(
    [property: JsonPropertyName("order_id")] long OrderId,
    [property: JsonPropertyName("reservation_key")] string ReservationKey,
    [property: JsonPropertyName("customer_id")] string CustomerId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("total_amount")] decimal TotalAmount,
    [property: JsonPropertyName("reject_reason")] string? RejectReason,
    [property: JsonPropertyName("items")] IReadOnlyList<OrderItemResponse> Items,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("updated_at")] DateTimeOffset UpdatedAt);

public sealed record OrderItemResponse(
    [property: JsonPropertyName("product_id")] long ProductId,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("unit_price")] decimal UnitPrice,
    [property: JsonPropertyName("line_total")] decimal LineTotal);

public sealed record ShortageItemDto(
    [property: JsonPropertyName("product_id")] long ProductId,
    [property: JsonPropertyName("sku")] string Sku,
    [property: JsonPropertyName("requested_qty")] int RequestedQty,
    [property: JsonPropertyName("available_qty")] int AvailableQty);

public sealed record ErrorResponse(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] object? Details,
    [property: JsonPropertyName("trace_id")] string TraceId);


// --- DTO cho GET /products (dữ liệu lấy qua gRPC từ Inventory Service) ---

public sealed record ProductStockResponse(
    [property: JsonPropertyName("product_id")] long ProductId,
    [property: JsonPropertyName("sku")] string Sku,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("price")] decimal Price,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("available_qty")] int AvailableQty,
    [property: JsonPropertyName("reserved_qty")] int ReservedQty);

public sealed record ProductListResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<ProductStockResponse> Items,
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("page_size")] int PageSize,
    [property: JsonPropertyName("total_items")] int TotalItems,
    [property: JsonPropertyName("total_pages")] int TotalPages);

public sealed record OrderListResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<OrderResponse> Items,
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("page_size")] int PageSize,
    [property: JsonPropertyName("total_items")] int TotalItems,
    [property: JsonPropertyName("total_pages")] int TotalPages);
