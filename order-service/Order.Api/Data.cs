using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Order.Api;

public sealed class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<OrderEntity> Orders => Set<OrderEntity>();
    public DbSet<OrderItemEntity> OrderItems => Set<OrderItemEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderEntity>(e =>
        {
            e.ToTable("orders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.CustomerId).HasColumnName("customer_id").HasMaxLength(64).IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            e.Property(x => x.TotalAmount).HasColumnName("total_amount").HasPrecision(14, 2);
            e.Property(x => x.RejectReason).HasColumnName("reject_reason");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<OrderItemEntity>(e =>
        {
            e.ToTable("order_items");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.OrderId).HasColumnName("order_id");
            e.Property(x => x.ProductId).HasColumnName("product_id");
            e.Property(x => x.Quantity).HasColumnName("quantity");
            e.Property(x => x.UnitPrice).HasColumnName("unit_price").HasPrecision(14, 2);
            e.HasIndex(x => x.OrderId);
            e.HasOne(x => x.Order)
                .WithMany(o => o.Items)
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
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

// 3.8: Repository lưu Transaction orders + order_items chụp unit_price & tính total_amount
public sealed class OrderRepository(OrderDbContext db)
{
    public async Task<OrderEntity> CreatePendingOrderAsync(
        string customerId,
        IReadOnlyList<(long ProductId, int Quantity, decimal UnitPrice)> pricedItems,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var totalAmount = pricedItems.Sum(i => i.UnitPrice * i.Quantity);

        var order = new OrderEntity
        {
            CustomerId = customerId,
            Status = OrderStatus.PENDING.ToString(),
            TotalAmount = totalAmount,
            CreatedAt = now,
            UpdatedAt = now,
            Items = pricedItems.Select(i => new OrderItemEntity
            {
                ProductId = i.ProductId,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice
            }).ToList()
        };

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return order;
    }

    public async Task SaveTransitionAsync(OrderEntity order, CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
    }

    public Task<OrderEntity?> GetByIdWithItemsAsync(long id, CancellationToken ct = default) =>
        db.Orders
            .Include(o => o.Items.OrderBy(i => i.Id))
            .FirstOrDefaultAsync(o => o.Id == id, ct);

    public async Task<(IReadOnlyList<OrderEntity> Items, int Total)> GetPagedAsync(
        int page,
        int pageSize,
        string? status,
        string? customerId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken ct = default)
    {
        var query = db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToUpperInvariant();
            query = query.Where(o => o.Status == normalized);
        }

        if (!string.IsNullOrWhiteSpace(customerId))
        {
            var cid = customerId.Trim();
            query = query.Where(o => o.CustomerId == cid);
        }

        if (from.HasValue)
            query = query.Where(o => o.CreatedAt >= from.Value);

        if (to.HasValue)
            query = query.Where(o => o.CreatedAt <= to.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task<List<OrderEntity>> GetExpiredPendingAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        db.Orders
            .Include(o => o.Items)
            .Where(o => o.Status == "PENDING" && o.CreatedAt <= cutoff)
            .OrderBy(o => o.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

    public async Task<Dictionary<string, int>> GetStatusCountsAsync(CancellationToken ct = default) =>
        await db.Orders
            .AsNoTracking()
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);
}

