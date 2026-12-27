using System.Diagnostics;
using System.Text.Json;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Inventory.Grpc.V1;
using Microsoft.EntityFrameworkCore;
using Prometheus;

namespace Inventory.Api;

// 2.12: Định nghĩa đầy đủ bộ Prometheus Metrics cho gRPC & Nghiệp vụ Tồn kho
public static class InventoryMetrics
{
    public static readonly Counter GrpcHandledTotal = Metrics.CreateCounter(
        "grpc_server_handled_total",
        "Tong so loi goi gRPC da xu ly theo method va trang thai.",
        new CounterConfiguration { LabelNames = ["method", "code"] });

    public static readonly Histogram GrpcHandlingSeconds = Metrics.CreateHistogram(
        "grpc_server_handling_seconds",
        "Thoi gian xu ly gRPC server tinh bang giay.",
        new HistogramConfiguration
        {
            LabelNames = ["method"],
            Buckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1.0, 2.5]
        });

    public static readonly Counter StockReserveTotal = Metrics.CreateCounter(
        "stock_reserve_total",
        "Tong so lan goi ReserveStock phan loai theo ket qua.",
        new CounterConfiguration { LabelNames = ["result"] });

    public static readonly Gauge ActiveReservationsGauge = Metrics.CreateGauge(
        "stock_active_reservations",
        "So luong ban ghi stock_reservations dang o trang thai RESERVED.");
}

// 2.11: gRPC Server Interceptor gắn trace_id, ghi JSON log và bắt lỗi ngoài dự kiến
public sealed class GrpcObservabilityInterceptor(IConfiguration config) : Interceptor
{
    private readonly string _serviceName = config["Service:Name"] ?? "inventory-service";

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        var traceId = context.RequestHeaders.GetValue("x-trace-id")
            ?? context.RequestHeaders.GetValue("trace-id")
            ?? Activity.Current?.TraceId.ToString()[..16]
            ?? Guid.NewGuid().ToString("N")[..16];

        var orderId = ExtractOrderId(request) ?? context.RequestHeaders.GetValue("x-order-id") ?? string.Empty;
        TraceContext.TraceId = traceId;
        TraceContext.OrderId = orderId;
        context.ResponseTrailers.Add("x-trace-id", traceId);

        var shortMethod = context.Method.Split('/').LastOrDefault() ?? context.Method;
        var sw = Stopwatch.StartNew();

        try
        {
            var response = await continuation(request, context);
            sw.Stop();
            RecordAndLog(context.Method, shortMethod, "OK", sw.Elapsed, traceId, orderId, null);
            return response;
        }
        catch (RpcException rpcEx)
        {
            sw.Stop();
            var code = rpcEx.StatusCode.ToString();
            RecordAndLog(context.Method, shortMethod, code, sw.Elapsed, traceId, orderId, rpcEx.Status.Detail);
            throw;
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            RecordAndLog(context.Method, shortMethod, StatusCode.Cancelled.ToString(), sw.Elapsed, traceId, orderId, "Request cancelled or deadline exceeded.");
            throw new RpcException(new Status(StatusCode.Cancelled, "Yeu cau gRPC da bi huy hoac het thoi gian cho."));
        }
        catch (Exception ex)
        {
            sw.Stop();
            RecordAndLog(context.Method, shortMethod, StatusCode.Internal.ToString(), sw.Elapsed, traceId, orderId, $"{ex.GetType().Name}: {ex.Message}", forceError: true);
            throw new RpcException(new Status(StatusCode.Internal, "Loi he thong gRPC noi bo."));
        }
    }

    private static string? ExtractOrderId<TRequest>(TRequest request) => request switch
    {
        CheckStockRequest r => r.OrderId,
        ReserveStockRequest r => r.OrderId,
        ReleaseStockRequest r => r.OrderId,
        CommitStockRequest r => r.OrderId,
        _ => null
    };

    private void RecordAndLog(
        string fullMethod,
        string shortMethod,
        string code,
        TimeSpan elapsed,
        string traceId,
        string orderId,
        string? errorDetail,
        bool forceError = false)
    {
        InventoryMetrics.GrpcHandledTotal.WithLabels(shortMethod, code).Inc();
        InventoryMetrics.GrpcHandlingSeconds.WithLabels(shortMethod).Observe(elapsed.TotalSeconds);

        if (errorDetail is null && fullMethod.Contains("grpc.health.v1.Health", StringComparison.Ordinal))
            return;

        var durationMs = (long)elapsed.TotalMilliseconds;
        var level = forceError || code is "Internal" or "Unavailable"
            ? "ERROR"
            : code == "OK" ? "INFO" : "WARN";

        var entry = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"),
            ["level"] = level,
            ["service"] = _serviceName,
            ["trace_id"] = traceId,
            ["order_id"] = orderId,
            ["grpc_method"] = fullMethod,
            ["grpc_code"] = code,
            ["duration_ms"] = durationMs,
            ["message"] = errorDetail is null
                ? $"gRPC {shortMethod} -> {code} ({durationMs}ms)"
                : $"gRPC {shortMethod} -> {code}: {errorDetail}"
        };

        Console.WriteLine(JsonSerializer.Serialize(entry));
    }
}

public sealed class InventoryGrpcService(InventoryDbContext db, ILogger<InventoryGrpcService> logger)
    : Inventory.Grpc.V1.InventoryService.InventoryServiceBase
{
    private const int MaxQuantityPerItem = 10_000;

    public override async Task<CheckStockResponse> CheckStock(CheckStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        ValidateItems(request.Items);

        // Hỗ trợ kiểm thử timeout/deadline có kiểm soát khi truyền metadata x-simulate-delay-ms ở môi trường test/demo
        await SimulateDelayIfRequestedAsync(context, ct);

        var ids = request.Items.Select(x => x.ProductId).OrderBy(id => id).ToArray();
        var inventories = await db.Inventories
            .AsNoTracking()
            .Include(i => i.Product)
            .Where(i => ids.Contains(i.ProductId))
            .ToDictionaryAsync(i => i.ProductId, ct);

        EnsureAllProductsExist(ids, inventories.Keys);

        var response = new CheckStockResponse();
        foreach (var reqItem in request.Items)
        {
            var inv = inventories[reqItem.ProductId];
            var sku = inv.Product?.Sku ?? string.Empty;
            var name = inv.Product?.Name ?? string.Empty;
            var price = (double)(inv.Product?.Price ?? 0m);

            response.Quotes.Add(new ItemQuote
            {
                ProductId = inv.ProductId,
                Sku = sku,
                ProductName = name,
                UnitPrice = price,
                AvailableQty = inv.AvailableQty
            });

            if (inv.AvailableQty < reqItem.Quantity)
            {
                response.Shortages.Add(new StockShortage
                {
                    ProductId = inv.ProductId,
                    Sku = sku,
                    RequestedQty = reqItem.Quantity,
                    AvailableQty = inv.AvailableQty
                });
            }
        }

        response.Success = response.Shortages.Count == 0;
        response.Reason = response.Success ? "OK" : "INSUFFICIENT_STOCK";
        return response;
    }

    public override async Task<ReserveStockResponse> ReserveStock(ReserveStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        string orderId;
        try
        {
            orderId = ValidateOrderId(request.OrderId);
            ValidateItems(request.Items);
        }
        catch
        {
            InventoryMetrics.StockReserveTotal.WithLabels("invalid").Inc();
            throw;
        }

        // Sắp xếp product_id tăng dần để tránh deadlock khi khóa nhiều dòng (Rủi ro Sprint 2)
        var sortedItems = request.Items.OrderBy(x => x.ProductId).ToList();
        var sortedIds = sortedItems.Select(x => x.ProductId).ToArray();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 2.6: Khóa dòng SELECT ... FOR UPDATE theo thứ tự product_id tăng dần TRƯỚC để serialize các request đồng thời
        var lockedInventories = await LoadAndLockInventoriesAsync(sortedIds, ct);

        // 2.7: Kiểm tra tính Idempotent theo order_id sau khi giữ khóa
        var existing = await db.StockReservations
            .Where(r => r.OrderId == orderId)
            .OrderBy(r => r.ProductId)
            .ToListAsync(ct);

        if (existing.Count > 0)
        {
            var sameItems = existing.Count == sortedItems.Count
                && existing.All(r => r.Status == "RESERVED")
                && existing.Zip(sortedItems).All(pair =>
                    pair.First.ProductId == pair.Second.ProductId && pair.First.Qty == pair.Second.Quantity);

            if (sameItems)
            {
                await tx.CommitAsync(ct);
                InventoryMetrics.StockReserveTotal.WithLabels("idempotent").Inc();
                logger.LogInformation("ReserveStock idempotent orderId={OrderId}", orderId);
                return new ReserveStockResponse
                {
                    Success = true,
                    IsIdempotent = true,
                    Reason = "ALREADY_RESERVED_IDEMPOTENT"
                };
            }

            InventoryMetrics.StockReserveTotal.WithLabels("conflict").Inc();
            throw new RpcException(new Status(StatusCode.AlreadyExists,
                $"Order '{orderId}' da co ban ghi reservation khong tuong thich (status={existing[0].Status})."));
        }

        EnsureAllProductsExist(sortedIds, lockedInventories.Keys);

        var shortages = new List<StockShortage>();
        foreach (var item in sortedItems)
        {
            var inv = lockedInventories[item.ProductId];
            if (inv.AvailableQty < item.Quantity)
            {
                shortages.Add(new StockShortage
                {
                    ProductId = inv.ProductId,
                    Sku = inv.Product?.Sku ?? string.Empty,
                    RequestedQty = item.Quantity,
                    AvailableQty = inv.AvailableQty
                });
            }
        }

        if (shortages.Count > 0)
        {
            await tx.RollbackAsync(ct);
            InventoryMetrics.StockReserveTotal.WithLabels("insufficient_stock").Inc();
            var metadata = new Metadata
            {
                { "shortages-json", JsonSerializer.Serialize(shortages) }
            };
            throw new RpcException(new Status(StatusCode.FailedPrecondition,
                $"Khong du hang ton kho cho don '{orderId}'."), metadata);
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in sortedItems)
        {
            var inv = lockedInventories[item.ProductId];
            inv.AvailableQty -= item.Quantity;
            inv.ReservedQty += item.Quantity;
            inv.Version += 1;
            inv.UpdatedAt = now;

            db.StockReservations.Add(new StockReservation
            {
                OrderId = orderId,
                ProductId = item.ProductId,
                Qty = item.Quantity,
                Status = "RESERVED",
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        InventoryMetrics.StockReserveTotal.WithLabels("reserved").Inc();
        await RefreshActiveReservationsGaugeAsync(ct);
        logger.LogInformation("ReserveStock RESERVED orderId={OrderId} items={Count}", orderId, sortedItems.Count);

        return new ReserveStockResponse
        {
            Success = true,
            IsIdempotent = false,
            Reason = "RESERVED"
        };
    }

    public override async Task<ReleaseStockResponse> ReleaseStock(ReleaseStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var orderId = ValidateOrderId(request.OrderId);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var reservations = await db.StockReservations
            .Where(r => r.OrderId == orderId)
            .OrderBy(r => r.ProductId)
            .ToListAsync(ct);

        var active = reservations.Where(r => r.Status == "RESERVED").ToList();
        if (active.Count == 0)
        {
            await tx.CommitAsync(ct);
            var msg = reservations.Count > 0 ? "ALREADY_RELEASED" : "NO_RESERVATION_FOUND";
            return new ReleaseStockResponse
            {
                Success = true,
                ReleasedItems = 0,
                Reason = msg
            };
        }

        var productIds = active.Select(r => r.ProductId).OrderBy(id => id).ToArray();
        var lockedInventories = await LoadAndLockInventoriesAsync(productIds, ct);
        var now = DateTimeOffset.UtcNow;

        foreach (var res in active)
        {
            if (lockedInventories.TryGetValue(res.ProductId, out var inv))
            {
                inv.AvailableQty += res.Qty;
                inv.ReservedQty = Math.Max(0, inv.ReservedQty - res.Qty);
                inv.Version += 1;
                inv.UpdatedAt = now;
            }
            res.Status = "RELEASED";
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await RefreshActiveReservationsGaugeAsync(ct);
        logger.LogInformation("ReleaseStock RELEASED orderId={OrderId} count={Count} reason={Reason}",
            orderId, active.Count, request.Reason);

        return new ReleaseStockResponse
        {
            Success = true,
            ReleasedItems = active.Count,
            Reason = "RELEASED"
        };
    }

    public override async Task<CommitStockResponse> CommitStock(CommitStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var orderId = ValidateOrderId(request.OrderId);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var reservations = await db.StockReservations
            .Where(r => r.OrderId == orderId)
            .OrderBy(r => r.ProductId)
            .ToListAsync(ct);

        var active = reservations.Where(r => r.Status == "RESERVED").ToList();
        if (active.Count == 0)
        {
            await tx.CommitAsync(ct);
            var msg = reservations.Any(r => r.Status == "COMMITTED") ? "ALREADY_COMMITTED" : "NO_ACTIVE_RESERVATION";
            return new CommitStockResponse { Success = true, CommittedItems = 0, Reason = msg };
        }

        var productIds = active.Select(r => r.ProductId).OrderBy(id => id).ToArray();
        var lockedInventories = await LoadAndLockInventoriesAsync(productIds, ct);
        var now = DateTimeOffset.UtcNow;

        foreach (var res in active)
        {
            if (lockedInventories.TryGetValue(res.ProductId, out var inv))
            {
                inv.ReservedQty = Math.Max(0, inv.ReservedQty - res.Qty);
                inv.Version += 1;
                inv.UpdatedAt = now;
            }
            res.Status = "COMMITTED";
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await RefreshActiveReservationsGaugeAsync(ct);
        logger.LogInformation("CommitStock COMMITTED orderId={OrderId} count={Count}", orderId, active.Count);

        return new CommitStockResponse
        {
            Success = true,
            CommittedItems = active.Count,
            Reason = "COMMITTED"
        };
    }

    // Chỉ đọc: danh sách sản phẩm kèm tồn kho hiện tại, có phân trang, tìm theo tên/sku, lọc còn hàng
    public override async Task<ListProductsResponse> ListProducts(ListProductsRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var page = request.Page == 0 ? 1 : request.Page;
        var pageSize = request.PageSize == 0 ? 20 : request.PageSize;
        if (page < 1 || pageSize is < 1 or > 100)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "page phai >= 1 va page_size trong khoang 1..100."));

        var query = db.Inventories.AsNoTracking().Include(i => i.Product).AsQueryable();
        var keyword = request.Keyword.Trim().ToLowerInvariant();
        if (keyword.Length > 0)
            query = query.Where(i => i.Product!.Name.ToLower().Contains(keyword) || i.Product!.Sku.ToLower().Contains(keyword));
        if (request.InStockOnly)
            query = query.Where(i => i.AvailableQty > 0);

        var total = await query.CountAsync(ct);
        query = request.Sort.Trim().ToLowerInvariant() switch
        {
            "name" or "name_asc" => query.OrderBy(i => i.Product!.Name),
            "name_desc" => query.OrderByDescending(i => i.Product!.Name),
            "price_asc" => query.OrderBy(i => i.Product!.Price),
            "price_desc" => query.OrderByDescending(i => i.Product!.Price),
            "stock_asc" => query.OrderBy(i => i.AvailableQty),
            "stock_desc" => query.OrderByDescending(i => i.AvailableQty),
            _ => query.OrderBy(i => i.ProductId)
        };
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var response = new ListProductsResponse
        {
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize)
        };
        response.Items.AddRange(rows.Select(i => new ProductStock
        {
            ProductId = i.ProductId,
            Sku = i.Product?.Sku ?? string.Empty,
            Name = i.Product?.Name ?? string.Empty,
            Price = (double)(i.Product?.Price ?? 0m),
            Description = i.Product?.Description ?? string.Empty,
            AvailableQty = i.AvailableQty,
            ReservedQty = i.ReservedQty
        }));
        return response;
    }

    private async Task RefreshActiveReservationsGaugeAsync(CancellationToken ct)
    {
        var count = await db.StockReservations.CountAsync(r => r.Status == "RESERVED", ct);
        InventoryMetrics.ActiveReservationsGauge.Set(count);
    }

    private async Task<Dictionary<long, InventoryItem>> LoadAndLockInventoriesAsync(long[] sortedIds, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM inventory WHERE product_id = ANY({sortedIds}) ORDER BY product_id FOR UPDATE;", ct);
        }

        return await db.Inventories
            .Include(i => i.Product)
            .Where(i => sortedIds.Contains(i.ProductId))
            .OrderBy(i => i.ProductId)
            .ToDictionaryAsync(i => i.ProductId, ct);
    }

    private static async Task SimulateDelayIfRequestedAsync(ServerCallContext context, CancellationToken ct)
    {
        var delayRaw = context.RequestHeaders.GetValue("x-simulate-delay-ms");
        if (int.TryParse(delayRaw, out var ms) && ms is > 0 and <= 5000)
        {
            await Task.Delay(ms, ct);
        }
    }

    private static string ValidateOrderId(string? rawOrderId)
    {
        var orderId = rawOrderId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(orderId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Truong order_id khong duoc de trong."));
        if (orderId.Length > 64)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Truong order_id toi da 64 ky tu."));
        return orderId;
    }

    private static void ValidateItems(IReadOnlyCollection<StockItem> items)
    {
        if (items is null || items.Count == 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Danh sach items khong duoc de trong."));

        var seen = new HashSet<long>();
        foreach (var item in items)
        {
            if (item.ProductId <= 0)
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"product_id={item.ProductId} khong hop le."));
            if (item.Quantity <= 0)
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"So luong cho product_id={item.ProductId} phai > 0."));
            if (item.Quantity > MaxQuantityPerItem)
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"So luong cho product_id={item.ProductId} vuot gioi han toi da ({MaxQuantityPerItem})."));
            if (!seen.Add(item.ProductId))
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"Trung product_id={item.ProductId} trong cung mot yeu cau."));
        }
    }

    private static void EnsureAllProductsExist(IEnumerable<long> requestedIds, IEnumerable<long> foundIds)
    {
        var found = foundIds.ToHashSet();
        var missing = requestedIds.Where(id => !found.Contains(id)).ToList();
        if (missing.Count > 0)
            throw new RpcException(new Status(StatusCode.NotFound,
                $"Khong tim thay san pham voi product_id: {string.Join(", ", missing)}."));
    }
}
