using Inventory.Api.Data;
using Inventory.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Repositories;

public sealed class ProductRepository(InventoryDbContext db)
{
    public Task<Product?> GetByIdAsync(long id, CancellationToken ct = default) =>
        db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<Product?> GetBySkuAsync(string sku, CancellationToken ct = default) =>
        db.Products.FirstOrDefaultAsync(p => p.Sku == sku, ct);

    public async Task<(IReadOnlyList<Product> Items, int Total)> GetPagedAsync(
        int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.Products.AsNoTracking().OrderBy(p => p.Id);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> HasReservationsAsync(long productId, CancellationToken ct = default) =>
        db.StockReservations.AnyAsync(r => r.ProductId == productId && r.Status == "RESERVED", ct);

    public Task<bool> HasAnyReservationHistoryAsync(long productId, CancellationToken ct = default) =>
        db.StockReservations.AnyAsync(r => r.ProductId == productId, ct);

    public async Task<Product> AddWithZeroInventoryAsync(Product product, CancellationToken ct = default)
    {
        db.Products.Add(product);
        await db.SaveChangesAsync(ct);

        db.Inventories.Add(new InventoryItem
        {
            ProductId = product.Id,
            AvailableQty = 0,
            ReservedQty = 0,
            Version = 1,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return product;
    }

    public async Task UpdateAsync(Product product, CancellationToken ct = default)
    {
        product.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Product product, CancellationToken ct = default)
    {
        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
    }
}

