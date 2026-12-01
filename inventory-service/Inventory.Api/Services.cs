using Microsoft.EntityFrameworkCore;

namespace Inventory.Api;

public sealed class ProductService(ProductRepository repo, ILogger<ProductService> logger)
{
    public async Task<PagedResponse<ProductResponse>> GetPagedAsync(int page, int pageSize, CancellationToken ct = default)
    {
        ValidatePaging(page, pageSize);
        var (items, total) = await repo.GetPagedAsync(page, pageSize, ct);
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        return new PagedResponse<ProductResponse>(items.Select(Map).ToList(), page, pageSize, total, totalPages);
    }

    public async Task<ProductResponse> GetByIdAsync(long id, CancellationToken ct = default)
    {
        var product = await repo.GetByIdAsync(id, ct)
            ?? throw new AppException(404, ErrorCodes.ProductNotFound, $"Khong tim thay san pham id={id}.");
        return Map(product);
    }

    public async Task<ProductResponse> CreateAsync(CreateProductRequest req, CancellationToken ct = default)
    {
        var (sku, name, desc) = ValidateProductInput(req.Sku, req.Name, req.Price, req.Description);

        if (await repo.GetBySkuAsync(sku, ct) is not null)
            throw new AppException(409, ErrorCodes.DuplicateSku, $"Ma SKU '{sku}' da ton tai.");

        var now = DateTimeOffset.UtcNow;
        var product = new Product
        {
            Sku = sku,
            Name = name,
            Price = req.Price,
            Description = desc,
            CreatedAt = now,
            UpdatedAt = now
        };

        await repo.AddWithZeroInventoryAsync(product, ct);
        logger.LogInformation("Created product id={ProductId} sku={Sku}", product.Id, product.Sku);
        return Map(product);
    }

    public async Task<ProductResponse> UpdateAsync(long id, UpdateProductRequest req, CancellationToken ct = default)
    {
        var (sku, name, desc) = ValidateProductInput(req.Sku, req.Name, req.Price, req.Description);

        var product = await repo.GetByIdAsync(id, ct)
            ?? throw new AppException(404, ErrorCodes.ProductNotFound, $"Khong tim thay san pham id={id}.");

        if (!string.Equals(product.Sku, sku, StringComparison.Ordinal))
        {
            var conflict = await repo.GetBySkuAsync(sku, ct);
            if (conflict is not null && conflict.Id != id)
                throw new AppException(409, ErrorCodes.DuplicateSku, $"Ma SKU '{sku}' da ton tai.");
        }

        product.Sku = sku;
        product.Name = name;
        product.Price = req.Price;
        product.Description = desc;
        await repo.UpdateAsync(product, ct);

        logger.LogInformation("Updated product id={ProductId} sku={Sku}", product.Id, product.Sku);
        return Map(product);
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        var product = await repo.GetByIdAsync(id, ct)
            ?? throw new AppException(404, ErrorCodes.ProductNotFound, $"Khong tim thay san pham id={id}.");

        if (await repo.HasAnyReservationAsync(id, ct))
            throw new AppException(409, ErrorCodes.ProductHasReservation,
                $"Khong the xoa san pham id={id} vi dang co ban ghi reservation.");

        await repo.DeleteAsync(product, ct);
        logger.LogInformation("Deleted product id={ProductId} sku={Sku}", id, product.Sku);
    }

    private static (string Sku, string Name, string? Description) ValidateProductInput(
        string? rawSku, string? rawName, decimal price, string? rawDescription)
    {
        var errors = new Dictionary<string, string>();
        var sku = rawSku?.Trim() ?? string.Empty;
        var name = rawName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(sku)) errors["sku"] = "Ma SKU khong duoc de trong.";
        else if (sku.Length > 64) errors["sku"] = "Ma SKU toi da 64 ky tu.";

        if (string.IsNullOrWhiteSpace(name)) errors["name"] = "Ten san pham khong duoc de trong.";
        else if (name.Length > 200) errors["name"] = "Ten san pham toi da 200 ky tu.";

        if (price <= 0) errors["price"] = "Gia san pham phai lon hon 0.";

        if (errors.Count > 0)
            throw new AppException(400, ErrorCodes.ValidationError, "Du lieu san pham khong hop le.", errors);

        return (sku, name, string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription.Trim());
    }

    public static void ValidatePaging(int page, int pageSize)
    {
        var errors = new Dictionary<string, string>();
        if (page < 1) errors["page"] = "Tham so page phai >= 1.";
        if (pageSize is < 1 or > 100) errors["pageSize"] = "Tham so pageSize phai trong khoang 1..100.";
        if (errors.Count > 0)
            throw new AppException(400, ErrorCodes.ValidationError, "Tham so phan trang khong hop le.", errors);
    }

    private static ProductResponse Map(Product p) =>
        new(p.Id, p.Sku, p.Name, p.Price, p.Description, p.CreatedAt, p.UpdatedAt);
}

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

