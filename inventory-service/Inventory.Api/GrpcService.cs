using System.Text.Json;
using Grpc.Core;
using Inventory.Grpc.V1;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api;

public sealed class InventoryGrpcService(InventoryDbContext db, ILogger<InventoryGrpcService> logger)
    : Inventory.Grpc.V1.InventoryService.InventoryServiceBase
{
    private const int MaxQuantityPerItem = 10_000;

    public override async Task<CheckStockResponse> CheckStock(CheckStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        TraceContext.OrderId = request.OrderId;
        ValidateItems(request.Items);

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
        logger.LogInformation("gRPC CheckStock orderId={OrderId} items={Count} success={Success}",
            request.OrderId, request.Items.Count, response.Success);
        return response;
    }

    public override async Task<ReserveStockResponse> ReserveStock(ReserveStockRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var orderId = ValidateOrderId(request.OrderId);
        TraceContext.OrderId = orderId;
        ValidateItems(request.Items);

        // Sắp xếp product_id tăng dần để tránh deadlock khi khóa nhiều dòng (Rủi ro Sprint 2)
        var sortedItems = request.Items.OrderBy(x => x.ProductId).ToList();
        var sortedIds = sortedItems.Select(x => x.ProductId).ToArray();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 2.7: Kiểm tra tính Idempotent theo order_id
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
                logger.LogInformation("gRPC ReserveStock idempotent hit orderId={OrderId}", orderId);
                return new ReserveStockResponse
                {
                    Success = true,
                    IsIdempotent = true,
                    Reason = "ALREADY_RESERVED_IDEMPOTENT"
                };
            }

            throw new RpcException(new Status(StatusCode.AlreadyExists,
                $"Order '{orderId}' da co ban ghi reservation khong tuong thich (status={existing[0].Status})."));
        }

        // 2.6: Khóa dòng SELECT ... FOR UPDATE theo thứ tự product_id tăng dần trên PostgreSQL
        var lockedInventories = await LoadAndLockInventoriesAsync(sortedIds, ct);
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
            var metadata = new Metadata
            {
                { "shortages-json", JsonSerializer.Serialize(shortages) }
            };
            logger.LogWarning("gRPC ReserveStock insufficient stock orderId={OrderId} shortages={Count}", orderId, shortages.Count);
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

        logger.LogInformation("gRPC ReserveStock RESERVED orderId={OrderId} items={Count}", orderId, sortedItems.Count);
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
        TraceContext.OrderId = orderId;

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
            logger.LogInformation("gRPC ReleaseStock no-op orderId={OrderId} reason={Reason}", orderId, msg);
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

        logger.LogInformation("gRPC ReleaseStock RELEASED orderId={OrderId} count={Count} reason={Reason}",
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
        TraceContext.OrderId = orderId;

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

        logger.LogInformation("gRPC CommitStock COMMITTED orderId={OrderId} count={Count}", orderId, active.Count);
        return new CommitStockResponse
        {
            Success = true,
            CommittedItems = active.Count,
            Reason = "COMMITTED"
        };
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
