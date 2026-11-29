using Inventory.Api.Data;
using Inventory.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Repositories;

public sealed class InventoryRepository(InventoryDbContext db)
{
    public Task<InventoryItem?> GetByProductIdAsync(long productId, CancellationToken ct = default) =>
        db.Inventories.Include(i => i.Product).FirstOrDefaultAsync(i => i.ProductId == productId, ct);

    public async Task<(IReadOnlyList<InventoryItem> Items, int Total)> GetPagedAsync(
        int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.Inventories.AsNoTracking().Include(i => i.Product).OrderBy(i => i.ProductId);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return (items, total);
    }

    public async Task SaveWithOptimisticLockAsync(InventoryItem item, int? expectedVersion, CancellationToken ct = default)
    {
        if (expectedVersion.HasValue && expectedVersion.Value != item.Version)
            throw new DbUpdateConcurrencyException("Version mismatch.");

        db.Entry(item).Property(x => x.Version).OriginalValue = expectedVersion ?? item.Version;
        item.Version += 1;
        item.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}

