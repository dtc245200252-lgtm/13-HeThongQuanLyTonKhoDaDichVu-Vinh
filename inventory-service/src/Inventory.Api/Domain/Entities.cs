namespace Inventory.Api.Domain;

public sealed class Product
{
    public long Id { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public InventoryItem? Inventory { get; set; }
    public List<StockReservation> Reservations { get; set; } = [];
}

public sealed class InventoryItem
{
    public long ProductId { get; set; }
    public int AvailableQty { get; set; }
    public int ReservedQty { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Product? Product { get; set; }
}

public sealed class StockReservation
{
    public long Id { get; set; }
    public string OrderId { get; set; } = string.Empty;
    public long ProductId { get; set; }
    public int Qty { get; set; }
    public string Status { get; set; } = "RESERVED";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Product? Product { get; set; }
}

