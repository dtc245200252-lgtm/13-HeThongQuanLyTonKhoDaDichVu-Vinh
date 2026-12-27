using System.Diagnostics;
using System.Text.Json;
using Grpc.Core;
using Inventory.Grpc.V1;
using Prometheus;

namespace Order.Api;

// 3.12: Bộ Prometheus Metrics cho Order Service
public static class OrderMetrics
{
    public static readonly Counter OrdersCreatedTotal = Metrics.CreateCounter(
        "orders_created_total",
        "Tong so don hang duoc xu ly theo trang thai.",
        new CounterConfiguration { LabelNames = ["status"] });

    public static readonly Histogram OrderCreateDurationSeconds = Metrics.CreateHistogram(
        "order_create_duration_seconds",
        "Thoi gian xu ly tao don hang tinh bang giay.",
        new HistogramConfiguration
        {
            Buckets = [0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1.0, 2.5, 5.0]
        });

    public static readonly Counter InventoryGrpcClientErrorsTotal = Metrics.CreateCounter(
        "inventory_grpc_client_errors_total",
        "Tong so loi khi Order Service goi Inventory qua gRPC.",
        new CounterConfiguration { LabelNames = ["method", "code"] });

    public static readonly Counter OrdersExpiredCleanedTotal = Metrics.CreateCounter(
        "orders_expired_cleaned_total",
        "Tong so don hang PENDING qua han da duoc job tu dong don dep.");

    public static readonly Gauge OrdersByStatusGauge = Metrics.CreateGauge(
        "orders_by_status",
        "So luong don hang hien tai theo trang thai.",
        new GaugeConfiguration { LabelNames = ["status"] });

    public static void SetAllStatusCounts(IReadOnlyDictionary<string, int> counts)
    {
        foreach (var status in Enum.GetNames<OrderStatus>())
        {
            OrdersByStatusGauge.WithLabels(status).Set(counts.GetValueOrDefault(status, 0));
        }
    }
}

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

    // 3.6 -> 3.10: Kiểm tra tồn kho -> Lưu PENDING chụp unit_price -> ReserveStock -> CONFIRMED / REJECTED + bù trừ
    public async Task<OrderResponse> CreateOrderAsync(CreateOrderRequest req, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (customerId, mergedItems) = ValidateAndMergeInput(req);
        logger.LogInformation("Step 1/4: Received CreateOrder customerId={CustomerId} distinctItems={Count}",
            customerId, mergedItems.Count);

        // 3.6: Gọi CheckStock trước để lấy báo giá chụp unit_price và kiểm tra danh sách hàng thiếu
        CheckStockResponse checkResp;
        try
        {
            checkResp = await inventoryGateway.CheckStockAsync($"PRECHK-{TraceContext.TraceId}", mergedItems, ct);
            logger.LogInformation("Step 2/4: CheckStock completed success={Success} shortages={Count}",
                checkResp.Success, checkResp.Shortages.Count);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("CheckStock", ex.StatusCode.ToString()).Inc();
            throw new AppException(404, OrderErrorCodes.ProductNotFound, ex.Status.Detail);
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("CheckStock", ex.StatusCode.ToString()).Inc();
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

        // 3.9: Nếu CheckStock đã phát hiện thiếu hàng -> từ chối đơn ngay, không gọi ReserveStock
        if (!checkResp.Success && checkResp.Shortages.Count > 0)
        {
            var shortages = checkResp.Shortages
                .Select(s => new ShortageItemDto(s.ProductId, s.Sku, s.RequestedQty, s.AvailableQty))
                .ToList();

            OrderStateMachine.Transition(order, OrderStatus.REJECTED, $"INSUFFICIENT_STOCK: {JsonSerializer.Serialize(shortages)}");
            await repo.SaveTransitionAsync(order, ct);
            await RecordOrderOutcomeAsync(order.Status, sw.Elapsed, ct);
            logger.LogWarning("Step 4/4: Order REJECTED at CheckStock orderId={OrderId} shortages={Count}",
                reservationKey, shortages.Count);

            throw new AppException(422, OrderErrorCodes.InsufficientStock,
                "Khong du hang ton kho de dat don.",
                new { order_id = order.Id, status = order.Status, shortages });
        }

        // 3.7: Gọi ReserveStock với reservationKey cố định làm khóa idempotent
        try
        {
            await inventoryGateway.ReserveStockAsync(reservationKey, mergedItems, ct);
            logger.LogInformation("Step 3/4: ReserveStock succeeded orderId={OrderId}", reservationKey);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.FailedPrecondition)
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ReserveStock", ex.StatusCode.ToString()).Inc();
            var shortages = ParseShortagesFromTrailers(ex.Trailers);
            OrderStateMachine.Transition(order, OrderStatus.REJECTED, "INSUFFICIENT_STOCK");
            await repo.SaveTransitionAsync(order, ct);
            await RecordOrderOutcomeAsync(order.Status, sw.Elapsed, ct);
            logger.LogWarning("Step 4/4: Order REJECTED at ReserveStock orderId={OrderId}", reservationKey);

            throw new AppException(422, OrderErrorCodes.InsufficientStock,
                "Khong du hang ton kho khi giu hang.",
                new { order_id = order.Id, status = order.Status, shortages });
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ReserveStock", ex.StatusCode.ToString()).Inc();
            OrderStateMachine.Transition(order, OrderStatus.REJECTED, OrderErrorCodes.InventoryUnavailable);
            await repo.SaveTransitionAsync(order, ct);
            await RecordOrderOutcomeAsync(order.Status, sw.Elapsed, ct);
            logger.LogError("Step 4/4: Order REJECTED due to Inventory infra error orderId={OrderId} grpcCode={Code}",
                reservationKey, ex.StatusCode);

            throw new AppException(503, OrderErrorCodes.InventoryUnavailable,
                "Dich vu ton kho ngung hoat dong hoac qua thoi gian cho.",
                new { order_id = order.Id, status = order.Status, reject_reason = order.RejectReason });
        }

        // 3.10: Reserve thành công -> chuyển PENDING -> CONFIRMED (nếu lưu DB lỗi thì gọi ReleaseStock bù trừ)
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

        await RecordOrderOutcomeAsync(order.Status, sw.Elapsed, ct);
        logger.LogInformation("Step 4/4: Order CONFIRMED orderId={OrderId} totalAmount={TotalAmount}",
            reservationKey, order.TotalAmount);
        return Map(order);
    }

    // 3.11: Hủy đơn hàng POST /orders/{id}/cancel (CONFIRMED -> CANCELLED, ReleaseStock, idempotent)
    public async Task<OrderResponse> CancelOrderAsync(long id, string? reason, CancellationToken ct = default)
    {
        var order = await repo.GetByIdWithItemsAsync(id, ct)
            ?? throw new AppException(404, OrderErrorCodes.OrderNotFound, $"Khong tim thay don hang id={id}.");

        var reservationKey = $"ORD-{order.Id}";
        TraceContext.OrderId = reservationKey;

        var current = Enum.Parse<OrderStatus>(order.Status, ignoreCase: true);
        if (current == OrderStatus.CANCELLED)
        {
            logger.LogInformation("CancelOrder idempotent no-op orderId={OrderId}", reservationKey);
            return Map(order);
        }

        if (!OrderStateMachine.CanTransition(current, OrderStatus.CANCELLED))
        {
            throw new AppException(
                409,
                OrderErrorCodes.InvalidStateTransition,
                $"Khong cho phep huy don hang o trang thai {current}.",
                new { orderId = order.Id, currentStatus = current.ToString() });
        }

        var cancelReason = string.IsNullOrWhiteSpace(reason) ? "Customer cancelled order" : reason.Trim();
        try
        {
            await inventoryGateway.ReleaseStockAsync(reservationKey, cancelReason, ct);
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ReleaseStock", ex.StatusCode.ToString()).Inc();
            throw new AppException(503, OrderErrorCodes.InventoryUnavailable,
                "Khong the giai phong ton kho do dich vu Inventory khong phan hoi.",
                new { order_id = order.Id, grpc_status = ex.StatusCode.ToString() });
        }

        OrderStateMachine.Transition(order, OrderStatus.CANCELLED);
        await repo.SaveTransitionAsync(order, ct);
        await RefreshStatusGaugeAsync(ct);

        logger.LogInformation("Order CANCELLED orderId={OrderId} reason={Reason}", reservationKey, cancelReason);
        return Map(order);
    }

    // 4.1: API danh sách đơn hàng có phân trang, lọc status/customer_id/khoảng ngày, mới nhất trước
    public async Task<OrderListResponse> ListOrdersAsync(
        int page,
        int pageSize,
        string? status,
        string? customerId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            throw new AppException(400, OrderErrorCodes.ValidationError, "Tham so phan trang khong hop le.",
                new { page = "page phai >= 1", page_size = "page_size phai trong khoang 1..100" });

        if (!string.IsNullOrWhiteSpace(status) && !Enum.TryParse<OrderStatus>(status.Trim(), true, out _))
            throw new AppException(400, OrderErrorCodes.ValidationError,
                $"Trang thai '{status}' khong hop le (PENDING|CONFIRMED|REJECTED|CANCELLED).");

        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new AppException(400, OrderErrorCodes.ValidationError, "Khoang ngay khong hop le (from > to).");

        var (items, total) = await repo.GetPagedAsync(page, pageSize, status, customerId, from, to, ct);
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        return new OrderListResponse(items.Select(Map).ToList(), page, pageSize, total, totalPages);
    }

    // 4.5: Dọn các đơn PENDING quá hạn: gọi ReleaseStock & chuyển REJECTED (PENDING_TIMEOUT)
    public async Task<int> CleanupExpiredPendingOrdersAsync(TimeSpan olderThan, CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow.Subtract(olderThan);
        var expired = await repo.GetExpiredPendingAsync(cutoff, ct);
        if (expired.Count == 0) return 0;

        var cleaned = 0;
        foreach (var order in expired)
        {
            var reservationKey = $"ORD-{order.Id}";
            try
            {
                await inventoryGateway.ReleaseStockAsync(reservationKey, "PENDING_TIMEOUT", ct);
            }
            catch (RpcException ex) when (IsInfraError(ex.StatusCode))
            {
                OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ReleaseStock", ex.StatusCode.ToString()).Inc();
                logger.LogWarning("Skip cleaning {OrderId}: Inventory unavailable ({Code})", reservationKey, ex.StatusCode);
                continue;
            }

            OrderStateMachine.Transition(order, OrderStatus.REJECTED, "PENDING_TIMEOUT");
            await repo.SaveTransitionAsync(order, ct);
            OrderMetrics.OrdersExpiredCleanedTotal.Inc();
            cleaned++;
        }

        if (cleaned > 0)
            await RefreshStatusGaugeAsync(ct);

        return cleaned;
    }

    // GET /products: Order API lấy danh sách sản phẩm + tồn kho qua gRPC (không đọc trực tiếp Inventory DB)
    public async Task<ProductListResponse> ListProductsAsync(
        int page, int pageSize, string? keyword, bool inStockOnly, string? sort = null, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            throw new AppException(400, OrderErrorCodes.ValidationError, "Tham so phan trang khong hop le.",
                new { page = "page phai >= 1", page_size = "page_size phai trong khoang 1..100" });

        try
        {
            var resp = await inventoryGateway.ListProductsAsync(page, pageSize, keyword, inStockOnly, sort, ct);
            var items = resp.Items.Select(p => new ProductStockResponse(
                p.ProductId, p.Sku, p.Name, Math.Round((decimal)p.Price, 2),
                string.IsNullOrEmpty(p.Description) ? null : p.Description,
                p.AvailableQty, p.ReservedQty)).ToList();
            return new ProductListResponse(items, resp.Page, resp.PageSize, resp.TotalItems, resp.TotalPages);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ListProducts", ex.StatusCode.ToString()).Inc();
            throw new AppException(400, OrderErrorCodes.ValidationError, ex.Status.Detail);
        }
        catch (RpcException ex) when (IsInfraError(ex.StatusCode))
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ListProducts", ex.StatusCode.ToString()).Inc();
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

    private async Task RecordOrderOutcomeAsync(string status, TimeSpan elapsed, CancellationToken ct)
    {
        OrderMetrics.OrdersCreatedTotal.WithLabels(status).Inc();
        OrderMetrics.OrderCreateDurationSeconds.Observe(elapsed.TotalSeconds);
        await RefreshStatusGaugeAsync(ct);
    }

    private async Task RefreshStatusGaugeAsync(CancellationToken ct)
    {
        try
        {
            var counts = await repo.GetStatusCountsAsync(ct);
            OrderMetrics.SetAllStatusCounts(counts);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed refreshing orders_by_status gauge");
        }
    }

    private async Task TryCompensateReleaseAsync(string reservationKey, string reason)
    {
        try
        {
            await inventoryGateway.ReleaseStockAsync(reservationKey, reason, CancellationToken.None);
        }
        catch (Exception ex)
        {
            OrderMetrics.InventoryGrpcClientErrorsTotal.WithLabels("ReleaseStock", "COMPENSATION_FAILED").Inc();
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

