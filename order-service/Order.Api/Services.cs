using System.Text.Json;
using Grpc.Core;
using Inventory.Grpc.V1;

namespace Order.Api;

public sealed class OrderService(
    OrderRepository repo,
    IInventoryGateway inventoryGateway,
    ILogger<OrderService> logger)
{
    private const int MaxQuantityPerProduct = 10_000;

    // 3.4: Validate đầu vào & gộp các dòng trùng product_id
    public static (string CustomerId, List<(long ProductId, int Quantity)> MergedItems) ValidateAndMergeInput(CreateOrderRequest req)
    {
        var errors = new Dictionary<string, string>();
        var customerId = req.CustomerId?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(customerId))
            errors["customer_id"] = "Ma khach hang (customer_id) khong duoc de trong.";
        else if (customerId.Length > 64)
            errors["customer_id"] = "Ma khach hang toi da 64 ky tu.";

        if (req.Items is null || req.Items.Count == 0)
        {
            errors["items"] = "Danh sach san pham (items) khong duoc de trong.";
        }
        else
        {
            for (var i = 0; i < req.Items.Count; i++)
            {
                var item = req.Items[i];
                if (item.ProductId <= 0)
                    errors[$"items[{i}].product_id"] = "product_id phai > 0.";
                if (item.Quantity <= 0)
                    errors[$"items[{i}].quantity"] = "quantity phai > 0.";
            }
        }

        if (errors.Count > 0)
            throw new AppException(400, OrderErrorCodes.ValidationError, "Du lieu dat hang khong hop le.", errors);

        var merged = req.Items!
            .GroupBy(i => i.ProductId)
            .OrderBy(g => g.Key)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .ToList();

        foreach (var item in merged)
        {
            if (item.Quantity > MaxQuantityPerProduct)
            {
                throw new AppException(400, OrderErrorCodes.ValidationError,
                    $"Tong so luong dat cho product_id={item.ProductId} vuot gioi han ({MaxQuantityPerProduct}).",
                    new { product_id = item.ProductId, quantity = item.Quantity });
            }
        }

        return (customerId, merged);
    }

    // 3.6 -> 3.7 -> 3.8: Kiểm tra tồn kho -> Lưu PENDING chụp unit_price -> ReserveStock với khóa idempotent -> CONFIRMED
    public async Task<OrderResponse> CreateOrderAsync(CreateOrderRequest req, CancellationToken ct = default)
    {
        var (customerId, mergedItems) = ValidateAndMergeInput(req);
        logger.LogInformation("Received CreateOrder customerId={CustomerId} distinctItems={Count}", customerId, mergedItems.Count);

        // 3.6: Gọi CheckStock trước để lấy báo giá chụp unit_price và kiểm tra danh sách hàng thiếu
        CheckStockResponse checkResp;
        try
        {
            checkResp = await inventoryGateway.CheckStockAsync($"PRECHK-{TraceContext.TraceId}", mergedItems, ct);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            throw new AppException(404, OrderErrorCodes.ProductNotFound, ex.Status.Detail);
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            throw new AppException(503, OrderErrorCodes.InventoryUnavailable,
                "Dich vu ton kho tam thoi khong phan hoi khi kiem tra hang.",
                new { grpc_status = ex.StatusCode.ToString() });
        }

        var priceMap = checkResp.Quotes.ToDictionary(
            q => q.ProductId,
            q => Math.Round((decimal)q.UnitPrice, 2));

        var pricedItems = mergedItems
            .Select(i => (i.ProductId, i.Quantity, UnitPrice: priceMap.GetValueOrDefault(i.ProductId, 0m)))
            .ToList();

        // 3.8: Lưu đơn PENDING + order_items (chụp unit_price, tính total_amount) trong 1 transaction
        var order = await repo.CreatePendingOrderAsync(customerId, pricedItems, ct);
        var reservationKey = $"ORD-{order.Id}";
        TraceContext.OrderId = reservationKey;

        // Nếu CheckStock đã phát hiện thiếu hàng -> từ chối đơn ngay, không gọi ReserveStock
        if (!checkResp.Success && checkResp.Shortages.Count > 0)
        {
            var shortages = checkResp.Shortages
                .Select(s => new ShortageItemDto(s.ProductId, s.Sku, s.RequestedQty, s.AvailableQty))
                .ToList();

            OrderStateMachine.Transition(order, OrderStatus.REJECTED, $"INSUFFICIENT_STOCK: {JsonSerializer.Serialize(shortages)}");
            await repo.SaveTransitionAsync(order, ct);
            logger.LogWarning("Order REJECTED at CheckStock orderId={OrderId} shortages={Count}", reservationKey, shortages.Count);

            throw new AppException(422, OrderErrorCodes.InsufficientStock,
                "Khong du hang ton kho de dat don.",
                new { order_id = order.Id, status = order.Status, shortages });
        }

        // 3.7: Gọi ReserveStock với reservationKey cố định làm khóa idempotent
        try
        {
            await inventoryGateway.ReserveStockAsync(reservationKey, mergedItems, ct);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.FailedPrecondition)
        {
            var shortages = ParseShortagesFromTrailers(ex.Trailers);
            OrderStateMachine.Transition(order, OrderStatus.REJECTED, "INSUFFICIENT_STOCK");
            await repo.SaveTransitionAsync(order, ct);
            logger.LogWarning("Order REJECTED at ReserveStock orderId={OrderId}", reservationKey);

            throw new AppException(422, OrderErrorCodes.InsufficientStock,
                "Khong du hang ton kho khi giu hang.",
                new { order_id = order.Id, status = order.Status, shortages });
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            OrderStateMachine.Transition(order, OrderStatus.REJECTED, OrderErrorCodes.InventoryUnavailable);
            await repo.SaveTransitionAsync(order, ct);
            logger.LogError("Order REJECTED due to Inventory infra error orderId={OrderId} grpcCode={Code}",
                reservationKey, ex.StatusCode);

            throw new AppException(503, OrderErrorCodes.InventoryUnavailable,
                "Dich vu ton kho ngung hoat dong hoac qua thoi gian cho.",
                new { order_id = order.Id, status = order.Status, reject_reason = order.RejectReason });
        }

        // Reserve thành công -> chuyển PENDING -> CONFIRMED (nếu lưu DB lỗi thì gọi ReleaseStock bù trừ)
        try
        {
            OrderStateMachine.Transition(order, OrderStatus.CONFIRMED);
            await repo.SaveTransitionAsync(order, ct);
        }
        catch (Exception dbEx)
        {
            logger.LogError(dbEx, "Failed saving CONFIRMED status for {OrderId}, compensating with ReleaseStock", reservationKey);
            await TryCompensateReleaseAsync(reservationKey, "Compensate after Order DB failure");
            throw;
        }

        logger.LogInformation("Order CONFIRMED orderId={OrderId} totalAmount={TotalAmount}", reservationKey, order.TotalAmount);
        return Map(order);
    }

    // GET /products: Order API lấy danh sách sản phẩm + tồn kho qua gRPC (không đọc trực tiếp Inventory DB)
    public async Task<ProductListResponse> ListProductsAsync(
        int page, int pageSize, string? keyword, bool inStockOnly, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            throw new AppException(400, OrderErrorCodes.ValidationError, "Tham so phan trang khong hop le.",
                new { page = "page phai >= 1", page_size = "page_size phai trong khoang 1..100" });

        try
        {
            var resp = await inventoryGateway.ListProductsAsync(page, pageSize, keyword, inStockOnly, ct);
            var items = resp.Items.Select(p => new ProductStockResponse(
                p.ProductId, p.Sku, p.Name, Math.Round((decimal)p.Price, 2),
                string.IsNullOrEmpty(p.Description) ? null : p.Description,
                p.AvailableQty, p.ReservedQty)).ToList();
            return new ProductListResponse(items, resp.Page, resp.PageSize, resp.TotalItems, resp.TotalPages);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            throw new AppException(400, OrderErrorCodes.ValidationError, ex.Status.Detail);
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            throw new AppException(503, OrderErrorCodes.InventoryUnavailable,
                "Dich vu ton kho tam thoi khong phan hoi.",
                new { grpc_status = ex.StatusCode.ToString() });
        }
    }

    public async Task<OrderResponse> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var order = await repo.GetByIdWithItemsAsync(id, ct)
            ?? throw new AppException(404, OrderErrorCodes.OrderNotFound, $"Khong tim thay don hang id={id}.");
        TraceContext.OrderId = $"ORD-{order.Id}";
        return Map(order);
    }

    private async Task TryCompensateReleaseAsync(string reservationKey, string reason)
    {
        try
        {
            await inventoryGateway.ReleaseStockAsync(reservationKey, reason, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Compensation ReleaseStock failed for {OrderId}", reservationKey);
        }
    }

    private static bool IsInfraError(StatusCode code) =>
        code is StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.Cancelled or StatusCode.Internal;

    private static IReadOnlyList<ShortageItemDto> ParseShortagesFromTrailers(Metadata trailers)
    {
        var raw = trailers.GetValue("shortages-json");
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try
        {
            var protoItems = JsonSerializer.Deserialize<List<ShortageWire>>(raw,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return protoItems?.Select(s => new ShortageItemDto(s.ProductId, s.Sku ?? string.Empty, s.RequestedQty, s.AvailableQty)).ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    private sealed record ShortageWire(long ProductId, string? Sku, int RequestedQty, int AvailableQty);

    public static OrderResponse Map(OrderEntity o) =>
        new(
            o.Id,
            $"ORD-{o.Id}",
            o.CustomerId,
            o.Status,
            o.TotalAmount,
            o.RejectReason,
            o.Items.Select(i => new OrderItemResponse(i.ProductId, i.Quantity, i.UnitPrice, i.UnitPrice * i.Quantity)).ToList(),
            o.CreatedAt,
            o.UpdatedAt);
}

