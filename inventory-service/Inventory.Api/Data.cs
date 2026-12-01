using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Inventory.Api;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<InventoryItem> Inventories => Set<InventoryItem>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(e =>
        {
            e.ToTable("products");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Sku).HasColumnName("sku").HasMaxLength(64).IsRequired();
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            e.Property(x => x.Price).HasColumnName("price").HasPrecision(14, 2).IsRequired();
            e.Property(x => x.Description).HasColumnName("description");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.Sku).IsUnique();
        });

        modelBuilder.Entity<InventoryItem>(e =>
        {
            e.ToTable("inventory");
            e.HasKey(x => x.ProductId);
            e.Property(x => x.ProductId).HasColumnName("product_id").ValueGeneratedNever();
            e.Property(x => x.AvailableQty).HasColumnName("available_qty");
            e.Property(x => x.ReservedQty).HasColumnName("reserved_qty");
            e.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasOne(x => x.Product)
                .WithOne(p => p.Inventory)
                .HasForeignKey<InventoryItem>(x => x.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockReservation>(e =>
        {
            e.ToTable("stock_reservations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.OrderId).HasColumnName("order_id").HasMaxLength(64).IsRequired();
            e.Property(x => x.ProductId).HasColumnName("product_id");
            e.Property(x => x.Qty).HasColumnName("qty");
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasIndex(x => x.ProductId);
            e.HasIndex(x => x.OrderId);
            e.HasIndex(x => new { x.OrderId, x.ProductId }).IsUnique();
            e.HasOne(x => x.Product)
                .WithMany(p => p.Reservations)
                .HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public static class SqlMigrator
{
    public static async Task RunAsync(string connectionString, string migrationFolder, ILogger logger)
    {
        if (!Directory.Exists(migrationFolder))
            throw new DirectoryNotFoundException($"Khong tim thay thu muc migration: {migrationFolder}");

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();

        const string createHistorySql = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version VARCHAR(64) PRIMARY KEY,
                script VARCHAR(255) NOT NULL,
                applied_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );
            """;
        await using (var cmd = new NpgsqlCommand(createHistorySql, conn))
            await cmd.ExecuteNonQueryAsync();

        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new NpgsqlCommand("SELECT version FROM schema_migrations;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                applied.Add(reader.GetString(0));
        }

        var files = Directory.GetFiles(migrationFolder, "V*__*.sql")
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var version = fileName.Split("__", 2)[0];
            if (applied.Contains(version))
                continue;

            var sql = await File.ReadAllTextAsync(file);
            await using var tx = await conn.BeginTransactionAsync();
            await using (var execCmd = new NpgsqlCommand(sql, conn, tx))
                await execCmd.ExecuteNonQueryAsync();

            await using (var logCmd = new NpgsqlCommand(
                "INSERT INTO schema_migrations(version, script) VALUES (@v, @s);", conn, tx))
            {
                logCmd.Parameters.AddWithValue("v", version);
                logCmd.Parameters.AddWithValue("s", fileName);
                await logCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            logger.LogInformation("Applied SQL migration {Script}", fileName);
        }
    }
}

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

    public Task<bool> HasAnyReservationAsync(long productId, CancellationToken ct = default) =>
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

