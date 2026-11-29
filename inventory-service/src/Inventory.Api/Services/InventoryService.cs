using Inventory.Api.Common;
using Inventory.Api.Contracts;
using Inventory.Api.Domain;
using Inventory.Api.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Services;

public sealed class InventoryService(InventoryRepository repo, ILogger<InventoryService> logger)
{
    public async Task<PagedResponse<InventoryResponse>> GetPagedAsync(int page, int pageSize, CancellationToken ct = default)
    {
        ProductService.ValidatePaging(page, pageSize);
        var (items, total) = await repo.GetPagedAsync(page, pageSize, ct);
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        return new PagedResponse<InventoryResponse>(items.Select(Map).ToList(), page, pageSize, total, totalPages);
    }

    public async Task<InventoryResponse> GetByProductIdAsync(long productId, CancellationToken ct = default)
    {
        var item = await repo.GetByProductIdAsync(productId, ct)
            ?? throw new AppException(404, ErrorCodes.InventoryNotFound, $"Khong tim thay ton kho cho productId={productId}.");
        return Map(item);
    }

    public async Task<InventoryResponse> SetQuantityAsync(long productId, SetInventoryRequest req, CancellationToken ct = default)
    {
        if (req.AvailableQty < 0)
            throw new AppException(400, ErrorCodes.NegativeStock, "So luong ton kho khong duoc am.",
                new { availableQty = req.AvailableQty });

        var item = await repo.GetByProductIdAsync(productId, ct)
            ?? throw new AppException(404, ErrorCodes.InventoryNotFound, $"Khong tim thay ton kho cho productId={productId}.");

        var oldQty = item.AvailableQty;
        item.AvailableQty = req.AvailableQty;

        try
        {
            await repo.SaveWithOptimisticLockAsync(item, req.Version, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AppException(409, ErrorCodes.VersionConflict,
                "Xung dot phien ban ton kho (optimistic lock).",
                new { productId, expectedVersion = req.Version });
        }

        logger.LogInformation("Set inventory productId={ProductId} from {OldQty} to {NewQty} version={Version}",
            productId, oldQty, item.AvailableQty, item.Version);
        return Map(item);
    }

    public async Task<InventoryResponse> AdjustQuantityAsync(long productId, AdjustInventoryRequest req, CancellationToken ct = default)
    {
        var reason = req.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException(400, ErrorCodes.ValidationError, "Ly do dieu chinh ton kho (reason) la bat buoc.",
                new { reason = "Reason khong duoc de trong." });

        if (req.Delta == 0)
            throw new AppException(400, ErrorCodes.ValidationError, "Gia tri dieu chinh (delta) phai khac 0.",
                new { delta = req.Delta });

        var item = await repo.GetByProductIdAsync(productId, ct)
            ?? throw new AppException(404, ErrorCodes.InventoryNotFound, $"Khong tim thay ton kho cho productId={productId}.");

        var newQty = item.AvailableQty + req.Delta;
        if (newQty < 0)
            throw new AppException(400, ErrorCodes.NegativeStock,
                $"Khong du ton kho de tru (hien co {item.AvailableQty}, dieu chinh {req.Delta}).",
                new { currentAvailable = item.AvailableQty, delta = req.Delta });

        item.AvailableQty = newQty;

        try
        {
            await repo.SaveWithOptimisticLockAsync(item, req.Version, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AppException(409, ErrorCodes.VersionConflict,
                "Xung dot phien ban ton kho (optimistic lock).",
                new { productId, expectedVersion = req.Version });
        }

        logger.LogInformation("Adjusted inventory productId={ProductId} delta={Delta} newAvailable={AvailableQty} version={Version} reason={Reason}",
            productId, req.Delta, item.AvailableQty, item.Version, reason);
        return Map(item);
    }

    private static InventoryResponse Map(InventoryItem i) =>
        new(
            i.ProductId,
            i.Product?.Sku ?? string.Empty,
            i.Product?.Name ?? string.Empty,
            i.AvailableQty,
            i.ReservedQty,
            i.AvailableQty + i.ReservedQty,
            i.Version,
            i.UpdatedAt);
}

